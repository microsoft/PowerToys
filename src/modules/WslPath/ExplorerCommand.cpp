#include <Windows.h>
#include <ShlObj.h>
#include <Shlwapi.h>
#include <wrl/module.h>
#include <wil/resource.h>
#include <wil/result.h>

#include <algorithm>
#include <cstring>
#include <vector>

#include <common/utils/context_menu_lifecycle.h>
#include <common/utils/gpo.h>
#include <common/utils/resources.h>

#include "DistributionQuery.h"
#include "Generated Files/resource.h"
#include "PathConversion.h"
#include "WslPathResources.h"

using namespace Microsoft::WRL;

extern "C" IMAGE_DOS_HEADER __ImageBase;

HMODULE wsl_path::module_handle() noexcept
{
    return reinterpret_cast<HMODULE>(&__ImageBase);
}

const std::wstring& wsl_path::command_title()
{
    static const std::wstring title = GET_RESOURCE_STRING_FALLBACK(IDS_WSL_PATH_COMMAND, L"Copy as WSL path");
    return title;
}

namespace
{
    bool blocked_by_policy()
    {
        return powertoys_gpo::getConfiguredWslPathEnabledValue() == powertoys_gpo::gpo_rule_configured_disabled;
    }

    HRESULT get_path(IShellItem* item, std::vector<std::wstring>& paths)
    {
        wil::unique_cotaskmem_string path;
        RETURN_IF_FAILED(item->GetDisplayName(SIGDN_FILESYSPATH, path.put()));
        RETURN_HR_IF(E_UNEXPECTED, !path);
        RETURN_HR_IF(HRESULT_FROM_WIN32(ERROR_NOT_SUPPORTED), !wsl_path::convert(path.get()));
        paths.emplace_back(path.get());
        return S_OK;
    }

    HRESULT get_current_folder(IUnknown* site, IShellItem** item)
    {
        if (!site)
        {
            return E_NOINTERFACE;
        }

        ComPtr<IFolderView> view;
        RETURN_IF_FAILED(IUnknown_QueryService(site, __uuidof(IFolderView), IID_PPV_ARGS(&view)));

        ComPtr<IPersistFolder2> folder;
        RETURN_IF_FAILED(view->GetFolder(IID_PPV_ARGS(&folder)));

        PIDLIST_ABSOLUTE currentFolder = nullptr;
        const auto hr = folder->GetCurFolder(&currentFolder);
        const auto freeFolder = wil::scope_exit([&] { ILFree(currentFolder); });
        RETURN_IF_FAILED(hr);
        RETURN_HR_IF(E_UNEXPECTED, !currentFolder);
        return SHCreateItemFromIDList(currentFolder, IID_PPV_ARGS(item));
    }

    // Collects the selected paths, or the current folder for a background click. Fails if any path is unsupported.
    HRESULT collect_paths(IShellItemArray* selection, IUnknown* site, std::vector<std::wstring>& paths)
    {
        DWORD count = 0;
        if (selection)
        {
            RETURN_IF_FAILED(selection->GetCount(&count));
        }
        if (count == 0)
        {
            ComPtr<IShellItem> folder;
            RETURN_IF_FAILED(get_current_folder(site, &folder));
            return get_path(folder.Get(), paths);
        }
        for (DWORD i = 0; i < count; ++i)
        {
            ComPtr<IShellItem> item;
            RETURN_IF_FAILED(selection->GetItemAt(i, &item));
            RETURN_IF_FAILED(get_path(item.Get(), paths));
        }
        return S_OK;
    }

    HRESULT write_clipboard(const std::wstring& text)
    {
        const size_t bytes = (text.size() + 1) * sizeof(wchar_t);
        wil::unique_hglobal memory{ GlobalAlloc(GMEM_MOVEABLE, bytes) };
        RETURN_LAST_ERROR_IF_NULL(memory.get());

        auto* buffer = static_cast<wchar_t*>(GlobalLock(memory.get()));
        RETURN_LAST_ERROR_IF_NULL(buffer);
        std::memcpy(buffer, text.c_str(), bytes);
        GlobalUnlock(memory.get());

        // The clipboard needs a real owner, including when invoked from a COM surrogate.
        wil::unique_hwnd owner{ CreateWindowExW(0, L"Static", nullptr, 0, 0, 0, 0, 0, HWND_MESSAGE, nullptr, nullptr, nullptr) };
        RETURN_LAST_ERROR_IF_NULL(owner.get());
        RETURN_IF_WIN32_BOOL_FALSE(OpenClipboard(owner.get()));
        const auto closeClipboard = wil::scope_exit([] { CloseClipboard(); });
        RETURN_IF_WIN32_BOOL_FALSE(EmptyClipboard());
        RETURN_LAST_ERROR_IF_NULL(SetClipboardData(CF_UNICODETEXT, memory.get()));
        memory.release();
        return S_OK;
    }

    // Converts every path before touching the clipboard, so a failed lookup leaves it unchanged.
    HRESULT copy_paths(const std::vector<std::wstring>& paths, const wsl_path::drive_root_resolver& drive_root)
    {
        std::wstring text;
        for (const auto& path : paths)
        {
            const auto converted = drive_root ? wsl_path::convert(path, drive_root) : wsl_path::convert(path);
            RETURN_HR_IF(HRESULT_FROM_WIN32(ERROR_NOT_SUPPORTED), !converted);
            if (!text.empty())
            {
                text.append(L"\r\n");
            }
            text.append(*converted);
        }
        return write_clipboard(text);
    }

    class CommandBase : public RuntimeClass<RuntimeClassFlags<ClassicCom>, IExplorerCommand, IObjectWithSite>
    {
    public:
        IFACEMETHODIMP GetIcon(IShellItemArray*, PWSTR* icon) noexcept override
        {
            *icon = nullptr;
            return E_NOTIMPL;
        }

        IFACEMETHODIMP GetToolTip(IShellItemArray*, PWSTR* tooltip) noexcept override
        {
            *tooltip = nullptr;
            return E_NOTIMPL;
        }

        IFACEMETHODIMP SetSite(IUnknown* site) noexcept override
        {
            m_site = site;
            return S_OK;
        }

        IFACEMETHODIMP GetSite(REFIID iid, void** site) noexcept override
        {
            if (!m_site)
            {
                *site = nullptr;
                return E_FAIL;
            }
            return m_site.CopyTo(iid, site);
        }

    protected:
        ComPtr<IUnknown> m_site;
    };

    // Copies paths using the drive mounts of one WSL distribution.
    class DistributionCommand final : public CommandBase
    {
    public:
        DistributionCommand(std::wstring distribution, IUnknown* site) :
            m_distribution(std::move(distribution))
        {
            m_site = site;
        }

        IFACEMETHODIMP GetTitle(IShellItemArray*, PWSTR* title) noexcept override
        {
            *title = nullptr;
            return SHStrDupW(m_distribution.c_str(), title);
        }

        IFACEMETHODIMP GetCanonicalName(GUID* name) noexcept override
        {
            *name = GUID_NULL;
            return S_OK;
        }

        IFACEMETHODIMP GetState(IShellItemArray*, BOOL, EXPCMDSTATE* state) noexcept override
        {
            *state = ECS_ENABLED;
            return S_OK;
        }

        IFACEMETHODIMP Invoke(IShellItemArray* selection, IBindCtx*) noexcept override
        try
        {
            const context_menu_lifecycle::activity_guard activity;
            if (!activity)
            {
                return HRESULT_FROM_WIN32(ERROR_SHUTDOWN_IN_PROGRESS);
            }
            if (blocked_by_policy())
            {
                return E_ACCESSDENIED;
            }

            std::vector<std::wstring> paths;
            RETURN_IF_FAILED(collect_paths(selection, m_site.Get(), paths));

            wsl_path::distribution_drive_roots roots{ m_distribution, wsl_path::start_stopped_distributions_enabled() };
            return copy_paths(paths, [&roots](wchar_t drive) { return roots(drive); });
        }
        CATCH_RETURN()

        IFACEMETHODIMP GetFlags(EXPCMDFLAGS* flags) noexcept override
        {
            *flags = ECF_DEFAULT;
            return S_OK;
        }

        IFACEMETHODIMP EnumSubCommands(IEnumExplorerCommand** commands) noexcept override
        {
            *commands = nullptr;
            return E_NOTIMPL;
        }

    private:
        std::wstring m_distribution;
    };

    class CommandEnumerator final : public RuntimeClass<RuntimeClassFlags<ClassicCom>, IEnumExplorerCommand>
    {
    public:
        explicit CommandEnumerator(std::vector<ComPtr<IExplorerCommand>> commands) :
            m_commands(std::move(commands))
        {
        }

        IFACEMETHODIMP Next(ULONG count, IExplorerCommand** commands, ULONG* fetched) noexcept override
        {
            ULONG copied = 0;
            for (; copied < count && m_next < m_commands.size(); ++copied, ++m_next)
            {
                m_commands[m_next].CopyTo(&commands[copied]);
            }
            if (fetched)
            {
                *fetched = copied;
            }
            return copied == count ? S_OK : S_FALSE;
        }

        IFACEMETHODIMP Skip(ULONG count) noexcept override
        {
            m_next = (std::min)(m_commands.size(), m_next + count);
            return m_next < m_commands.size() ? S_OK : S_FALSE;
        }

        IFACEMETHODIMP Reset() noexcept override
        {
            m_next = 0;
            return S_OK;
        }

        IFACEMETHODIMP Clone(IEnumExplorerCommand** clone) noexcept override
        {
            *clone = nullptr;
            return E_NOTIMPL;
        }

    private:
        std::vector<ComPtr<IExplorerCommand>> m_commands;
        size_t m_next = 0;
    };
}

// Shows one subcommand per installed distribution. Without any, it copies directly using /mnt.
class __declspec(uuid("EB90D805-6197-484D-8F9D-A16148D901F7")) WslPathCommand final : public CommandBase
{
public:
    IFACEMETHODIMP GetTitle(IShellItemArray*, PWSTR* title) noexcept override
    try
    {
        *title = nullptr;
        return SHStrDupW(wsl_path::command_title().c_str(), title);
    }
    CATCH_RETURN()

    IFACEMETHODIMP GetCanonicalName(GUID* name) noexcept override
    {
        *name = __uuidof(WslPathCommand);
        return S_OK;
    }

    IFACEMETHODIMP GetState(IShellItemArray* selection, BOOL okToBeSlow, EXPCMDSTATE* state) noexcept override
    try
    {
        *state = ECS_HIDDEN;
        if (blocked_by_policy())
        {
            return S_OK;
        }
        if (!okToBeSlow)
        {
            return E_PENDING;
        }

        std::vector<std::wstring> paths;
        if (SUCCEEDED(collect_paths(selection, m_site.Get(), paths)))
        {
            *state = ECS_ENABLED;
        }
        return S_OK;
    }
    CATCH_RETURN()

    IFACEMETHODIMP Invoke(IShellItemArray* selection, IBindCtx*) noexcept override
    try
    {
        const context_menu_lifecycle::activity_guard activity;
        if (!activity)
        {
            return HRESULT_FROM_WIN32(ERROR_SHUTDOWN_IN_PROGRESS);
        }
        if (blocked_by_policy())
        {
            return E_ACCESSDENIED;
        }

        std::vector<std::wstring> paths;
        RETURN_IF_FAILED(collect_paths(selection, m_site.Get(), paths));
        return copy_paths(paths, nullptr);
    }
    CATCH_RETURN()

    IFACEMETHODIMP GetFlags(EXPCMDFLAGS* flags) noexcept override
    try
    {
        // Read on every menu so newly installed distributions appear without restarting anything.
        *flags = wsl_path::registered_distributions().empty() ? ECF_DEFAULT : ECF_HASSUBCOMMANDS;
        return S_OK;
    }
    CATCH_RETURN()

    IFACEMETHODIMP EnumSubCommands(IEnumExplorerCommand** commands) noexcept override
    try
    {
        *commands = nullptr;
        std::vector<ComPtr<IExplorerCommand>> children;
        for (auto& distribution : wsl_path::registered_distributions())
        {
            children.push_back(Make<DistributionCommand>(std::move(distribution), m_site.Get()));
            RETURN_IF_NULL_ALLOC(children.back());
        }
        auto enumerator = Make<CommandEnumerator>(std::move(children));
        RETURN_IF_NULL_ALLOC(enumerator);
        return enumerator.CopyTo(commands);
    }
    CATCH_RETURN()
};

CoCreatableClass(WslPathCommand)
CoCreatableClassWrlCreatorMapInclude(WslPathCommand)

STDAPI DllGetClassObject(REFCLSID clsid, REFIID iid, void** result)
{
    context_menu_lifecycle::ensure_servicing_window(
        &__ImageBase, L"Microsoft.PowerToys.WslPathContextMenu_", L"PowerToys.WslPath.ServicingWindow", 5000, nullptr);
    return Module<InProc>::GetModule().GetClassObject(clsid, iid, result);
}

STDAPI DllCanUnloadNow()
{
    return Module<InProc>::GetModule().GetObjectCount() == 0 ? S_OK : S_FALSE;
}

STDAPI DllGetActivationFactory(HSTRING classId, IActivationFactory** factory)
{
    return Module<InProc>::GetModule().GetActivationFactory(classId, factory);
}
