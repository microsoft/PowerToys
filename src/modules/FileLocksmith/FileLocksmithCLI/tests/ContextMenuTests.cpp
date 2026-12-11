#include "pch.h"
#include "CppUnitTest.h"

#include <ShObjIdl_core.h>
#include <wrl/client.h>

#include <atomic>
#include <filesystem>
#include <optional>
#include <string>
#include <utility>
#include <vector>

#include <common/SettingsAPI/settings_helpers.h>
#include <common/utils/gpo.h>
#include <common/utils/json.h>

#include "FileLocksmithLib/Constants.h"

using namespace Microsoft::VisualStudio::CppUnitTestFramework;
using Microsoft::WRL::ComPtr;

namespace FileLocksmithCLIUnitTests
{
    namespace
    {
        // CLSID of FileLocksmithContextMenuCommand (PowerToys.FileLocksmithContextMenu.dll)
        constexpr CLSID CLSID_FileLocksmithContextMenuCommand = {
            0xAAF1E27D, 0x4976, 0x49C2, { 0x88, 0x95, 0xAA, 0xFA, 0x74, 0x3C, 0x0A, 0x7E }
        };

        // CLSID of ExplorerCommand (PowerToys.FileLocksmithExt.dll)
        constexpr CLSID CLSID_FileLocksmithExplorerCommand = {
            0x84D68575, 0xE186, 0x46AD, { 0xB0, 0xCB, 0xBA, 0xEB, 0x45, 0xEE, 0x29, 0xC0 }
        };

        using DllGetClassObjectFn = HRESULT(STDAPICALLTYPE*)(REFCLSID, REFIID, LPVOID*);
        using DllCanUnloadNowFn = HRESULT(STDAPICALLTYPE*)();

        std::filesystem::path GetWinUI3AppsDir()
        {
            HMODULE selfModule = nullptr;
            Assert::IsTrue(GetModuleHandleExW(
                               GET_MODULE_HANDLE_EX_FLAG_FROM_ADDRESS | GET_MODULE_HANDLE_EX_FLAG_UNCHANGED_REFCOUNT,
                               reinterpret_cast<LPCWSTR>(&GetWinUI3AppsDir),
                               &selfModule) == TRUE);

            wchar_t modulePath[MAX_PATH + 1]{};
            const DWORD len = GetModuleFileNameW(selfModule, modulePath, ARRAYSIZE(modulePath));
            Assert::IsTrue(len > 0 && len < ARRAYSIZE(modulePath));

            // Output layout: <RepoRoot>\<Platform>\<Configuration>\tests\FileLocksmithCLI\FileLocksmithCLI.UnitTests.dll
            const std::filesystem::path testDir = std::filesystem::path(modulePath).parent_path();
            return testDir.parent_path().parent_path() / L"WinUI3Apps";
        }

        DWORD GetCurrentGdiObjectCount()
        {
            SetLastError(ERROR_SUCCESS);
            const DWORD count = GetGuiResources(GetCurrentProcess(), GR_GDIOBJECTS);
            Assert::AreEqual(static_cast<DWORD>(ERROR_SUCCESS), GetLastError());
            return count;
        }

        struct ScopedFileHandle
        {
            HANDLE handle = INVALID_HANDLE_VALUE;

            explicit ScopedFileHandle(HANDLE value) noexcept :
                handle(value)
            {
            }

            ~ScopedFileHandle() noexcept
            {
                Reset();
            }

            ScopedFileHandle(const ScopedFileHandle&) = delete;
            ScopedFileHandle& operator=(const ScopedFileHandle&) = delete;

            bool IsValid() const noexcept
            {
                return handle != INVALID_HANDLE_VALUE && handle != nullptr;
            }

            void Reset() noexcept
            {
                if (IsValid())
                {
                    CloseHandle(handle);
                    handle = INVALID_HANDLE_VALUE;
                }
            }
        };

        bool TrySetFileWriteTime(const std::wstring& path, const FILETIME& writeTime) noexcept
        {
            ScopedFileHandle file(CreateFileW(
                path.c_str(),
                FILE_WRITE_ATTRIBUTES,
                FILE_SHARE_READ | FILE_SHARE_WRITE | FILE_SHARE_DELETE,
                nullptr,
                OPEN_EXISTING,
                FILE_ATTRIBUTE_NORMAL,
                nullptr));
            if (!file.IsValid())
            {
                return false;
            }
            return SetFileTime(file.handle, nullptr, nullptr, &writeTime) == TRUE;
        }

        void SetFileWriteTime(const std::wstring& path, const FILETIME& writeTime)
        {
            Assert::IsTrue(TrySetFileWriteTime(path, writeTime));
        }

        struct FileBackup
        {
            std::wstring path;
            bool existed = false;
            bool backupReady = false;
            std::vector<char> bytes;
            FILETIME lastWriteTime{};

            explicit FileBackup(std::wstring filePath) :
                path(std::move(filePath))
            {
                WIN32_FILE_ATTRIBUTE_DATA attr{};
                if (!GetFileAttributesExW(path.c_str(), GetFileExInfoStandard, &attr))
                {
                    const DWORD err = GetLastError();
                    Assert::IsTrue(
                        err == ERROR_FILE_NOT_FOUND || err == ERROR_PATH_NOT_FOUND,
                        L"Failed to query existing settings file attributes.");
                    existed = false;
                    backupReady = true;
                    return;
                }

                ScopedFileHandle file(CreateFileW(
                    path.c_str(),
                    GENERIC_READ,
                    FILE_SHARE_READ | FILE_SHARE_WRITE | FILE_SHARE_DELETE,
                    nullptr,
                    OPEN_EXISTING,
                    FILE_ATTRIBUTE_NORMAL,
                    nullptr));
                Assert::IsTrue(file.IsValid(), L"Failed to open existing settings file for backup.");

                BY_HANDLE_FILE_INFORMATION info{};
                Assert::IsTrue(
                    GetFileInformationByHandle(file.handle, &info) == TRUE,
                    L"Failed to query existing settings file metadata.");
                lastWriteTime = info.ftLastWriteTime;

                ULARGE_INTEGER fileSize{};
                fileSize.HighPart = info.nFileSizeHigh;
                fileSize.LowPart = info.nFileSizeLow;
                constexpr ULONGLONG kMaxBackupSize = 64ULL * 1024ULL * 1024ULL;
                Assert::IsTrue(fileSize.QuadPart <= kMaxBackupSize, L"Unexpectedly large settings file.");

                const auto expectedSize = static_cast<size_t>(fileSize.QuadPart);
                bytes.resize(expectedSize);
                constexpr size_t kChunkSize = 1024U * 1024U;
                size_t totalRead = 0;
                while (totalRead < expectedSize)
                {
                    const size_t remaining = expectedSize - totalRead;
                    const DWORD chunk = static_cast<DWORD>(remaining > kChunkSize ? kChunkSize : remaining);
                    DWORD bytesRead = 0;
                    Assert::IsTrue(
                        ReadFile(file.handle, bytes.data() + totalRead, chunk, &bytesRead, nullptr) == TRUE,
                        L"Failed to read existing settings file for backup.");
                    Assert::IsTrue(bytesRead > 0, L"Unexpected EOF while reading existing settings file for backup.");
                    totalRead += bytesRead;
                }
                Assert::AreEqual(expectedSize, totalRead);

                existed = true;
                backupReady = true;
            }

            void Restore() const noexcept
            {
                if (!backupReady)
                {
                    return;
                }

                if (existed)
                {
                    ScopedFileHandle file(CreateFileW(
                        path.c_str(),
                        GENERIC_WRITE,
                        FILE_SHARE_READ | FILE_SHARE_WRITE | FILE_SHARE_DELETE,
                        nullptr,
                        CREATE_ALWAYS,
                        FILE_ATTRIBUTE_NORMAL,
                        nullptr));
                    if (file.IsValid())
                    {
                        constexpr size_t kChunkSize = 1024U * 1024U;
                        size_t totalWritten = 0;
                        bool writeOk = true;
                        while (totalWritten < bytes.size())
                        {
                            const size_t remaining = bytes.size() - totalWritten;
                            const DWORD chunk = static_cast<DWORD>(remaining > kChunkSize ? kChunkSize : remaining);
                            DWORD bytesWritten = 0;
                            if (!WriteFile(file.handle, bytes.data() + totalWritten, chunk, &bytesWritten, nullptr) || bytesWritten == 0)
                            {
                                writeOk = false;
                                break;
                            }
                            totalWritten += bytesWritten;
                        }
                        file.Reset();
                        if (writeOk)
                        {
                            TrySetFileWriteTime(path, lastWriteTime);
                        }
                    }
                }
                else
                {
                    DeleteFileW(path.c_str());
                }
            }
        };

        class ScopedFileLocksmithSettings
        {
        public:
            ScopedFileLocksmithSettings() :
                m_generalBackup(PTSettingsHelper::get_powertoys_general_save_file_location()),
                m_moduleBackup(
                    PTSettingsHelper::get_module_save_folder_location(constants::nonlocalizable::PowerToyKey) +
                    constants::nonlocalizable::DataFilePath)
            {
                if (m_generalBackup.existed)
                {
                    m_originalGeneralJson = json::from_file(m_generalBackup.path);
                }
            }

            ~ScopedFileLocksmithSettings() noexcept
            {
                m_moduleBackup.Restore();
                m_generalBackup.Restore();
            }

            ScopedFileLocksmithSettings(const ScopedFileLocksmithSettings&) = delete;
            ScopedFileLocksmithSettings& operator=(const ScopedFileLocksmithSettings&) = delete;

            void Write(bool enabled, bool showInExtendedContextMenu)
            {
                Assert::IsTrue(m_generalBackup.backupReady && m_moduleBackup.backupReady);

                json::JsonObject generalJson;
                if (m_originalGeneralJson.has_value())
                {
                    generalJson = json::JsonObject::Parse(m_originalGeneralJson->Stringify());
                }

                json::JsonObject enabledModules;
                if (json::has(generalJson, L"enabled", json::JsonValueType::Object))
                {
                    enabledModules = generalJson.GetNamedObject(L"enabled");
                }
                enabledModules.SetNamedValue(L"File Locksmith", json::value(enabled));
                generalJson.SetNamedValue(L"enabled", enabledModules);
                json::to_file(m_generalBackup.path, generalJson);

                json::JsonObject moduleJson;
                moduleJson.SetNamedValue(
                    constants::nonlocalizable::JsonKeyShowInExtendedContextMenu,
                    json::value(showInExtendedContextMenu));
                json::to_file(m_moduleBackup.path, moduleJson);

                const FILETIME nextStamp = NextMonotonicFileTime();
                SetFileWriteTime(m_generalBackup.path, nextStamp);
                SetFileWriteTime(m_moduleBackup.path, nextStamp);
            }

        private:
            FILETIME NextMonotonicFileTime()
            {
                FILETIME now{};
                GetSystemTimeAsFileTime(&now);
                ULARGE_INTEGER current{};
                current.LowPart = now.dwLowDateTime;
                current.HighPart = now.dwHighDateTime;

                // Ensure strictly greater than both GetSystemTimeAsFileTime() (used by ParseJson)
                // and any previous write timestamp (used by RefreshEnabledState).
                constexpr ULONGLONG kStepIn100Ns = 20'000'000ULL;
                if (current.QuadPart <= m_lastStamp)
                {
                    current.QuadPart = m_lastStamp + kStepIn100Ns;
                }
                else
                {
                    current.QuadPart += kStepIn100Ns;
                }
                m_lastStamp = current.QuadPart;

                FILETIME result{};
                result.dwLowDateTime = current.LowPart;
                result.dwHighDateTime = current.HighPart;
                return result;
            }

            FileBackup m_generalBackup;
            FileBackup m_moduleBackup;
            std::optional<json::JsonObject> m_originalGeneralJson;
            ULONGLONG m_lastStamp = 0;
        };

        class ScopedComDll
        {
        public:
            explicit ScopedComDll(const std::filesystem::path& dllPath)
            {
                Assert::IsTrue(std::filesystem::exists(dllPath), dllPath.c_str());
                HMODULE module = LoadLibraryW(dllPath.c_str());
                Assert::IsNotNull(module, dllPath.c_str());

                const auto getClassObject = reinterpret_cast<DllGetClassObjectFn>(GetProcAddress(module, "DllGetClassObject"));
                const auto canUnloadNow = reinterpret_cast<DllCanUnloadNowFn>(GetProcAddress(module, "DllCanUnloadNow"));
                if (!getClassObject || !canUnloadNow)
                {
                    FreeLibrary(module);
                    Assert::Fail(L"Failed to resolve COM exports from DLL.");
                }

                m_module = module;
                m_getClassObject = getClassObject;
                m_canUnloadNow = canUnloadNow;
            }

            ~ScopedComDll() noexcept
            {
                TryUnload();
            }

            ScopedComDll(const ScopedComDll&) = delete;
            ScopedComDll& operator=(const ScopedComDll&) = delete;

            ComPtr<IClassFactory> GetClassFactory(REFCLSID clsid) const
            {
                ComPtr<IClassFactory> factory;
                Assert::AreEqual(S_OK, m_getClassObject(clsid, IID_PPV_ARGS(&factory)));
                Assert::IsNotNull(factory.Get());
                return factory;
            }

            HRESULT CanUnloadNow() const noexcept
            {
                return m_canUnloadNow();
            }

            bool TryUnload() noexcept
            {
                if (!m_module)
                {
                    return true;
                }
                const HMODULE module = std::exchange(m_module, nullptr);
                return FreeLibrary(module) == TRUE;
            }

            void Unload()
            {
                Assert::IsTrue(TryUnload());
            }

        private:
            HMODULE m_module = nullptr;
            DllGetClassObjectFn m_getClassObject = nullptr;
            DllCanUnloadNowFn m_canUnloadNow = nullptr;
        };

        struct ScopedMenu
        {
            HMENU handle = nullptr;

            ScopedMenu() :
                handle(CreatePopupMenu())
            {
                Assert::IsNotNull(handle);
            }

            ~ScopedMenu()
            {
                if (handle)
                {
                    DestroyMenu(handle);
                }
            }

            ScopedMenu(const ScopedMenu&) = delete;
            ScopedMenu& operator=(const ScopedMenu&) = delete;
        };

        struct ScopedCoTaskMemString
        {
            PWSTR value = nullptr;

            ~ScopedCoTaskMemString()
            {
                if (value)
                {
                    CoTaskMemFree(value);
                }
            }

            PWSTR* Put()
            {
                if (value)
                {
                    CoTaskMemFree(value);
                    value = nullptr;
                }
                return &value;
            }
        };

        class MockDataObject final : public IDataObject
        {
        public:
            IFACEMETHODIMP QueryInterface(REFIID riid, void** ppv) override
            {
                if (!ppv)
                {
                    return E_POINTER;
                }
                if (riid == IID_IUnknown || riid == IID_IDataObject)
                {
                    *ppv = static_cast<IDataObject*>(this);
                    AddRef();
                    return S_OK;
                }
                *ppv = nullptr;
                return E_NOINTERFACE;
            }

            IFACEMETHODIMP_(ULONG) AddRef() override { return ++m_refCount; }

            IFACEMETHODIMP_(ULONG) Release() override
            {
                const ULONG count = --m_refCount;
                if (count == 0)
                {
                    delete this;
                }
                return count;
            }

            IFACEMETHODIMP GetData(FORMATETC*, STGMEDIUM*) override { return E_NOTIMPL; }
            IFACEMETHODIMP GetDataHere(FORMATETC*, STGMEDIUM*) override { return E_NOTIMPL; }
            IFACEMETHODIMP QueryGetData(FORMATETC*) override { return E_NOTIMPL; }
            IFACEMETHODIMP GetCanonicalFormatEtc(FORMATETC*, FORMATETC*) override { return E_NOTIMPL; }
            IFACEMETHODIMP SetData(FORMATETC*, STGMEDIUM*, BOOL) override { return E_NOTIMPL; }
            IFACEMETHODIMP EnumFormatEtc(DWORD, IEnumFORMATETC**) override { return E_NOTIMPL; }
            IFACEMETHODIMP DAdvise(FORMATETC*, DWORD, IAdviseSink*, DWORD*) override { return E_NOTIMPL; }
            IFACEMETHODIMP DUnadvise(DWORD) override { return E_NOTIMPL; }
            IFACEMETHODIMP EnumDAdvise(IEnumSTATDATA**) override { return E_NOTIMPL; }

        private:
            std::atomic<ULONG> m_refCount{ 1 };
        };

        bool EndsWithInsensitive(const std::wstring& value, const std::wstring& suffix)
        {
            if (value.size() < suffix.size())
            {
                return false;
            }
            return _wcsicmp(value.c_str() + (value.size() - suffix.size()), suffix.c_str()) == 0;
        }
    }

    TEST_CLASS(ContextMenuTests)
    {
    public:
        TEST_METHOD(ContextMenuDll_GetState_ReflectsEnabledAndExtendedSettings)
        {
            const auto gpo = powertoys_gpo::getConfiguredFileLocksmithEnabledValue();
            ScopedFileLocksmithSettings settingsGuard;
            settingsGuard.Write(/*enabled*/ false, /*showInExtendedContextMenu*/ false);

            ScopedComDll dll(GetWinUI3AppsDir() / L"PowerToys.FileLocksmithContextMenu.dll");
            {
                ComPtr<IClassFactory> factory = dll.GetClassFactory(CLSID_FileLocksmithContextMenuCommand);
                ComPtr<IExplorerCommand> command;
                Assert::AreEqual(S_OK, factory->CreateInstance(nullptr, IID_PPV_ARGS(&command)));

                EXPCMDSTATE state = ECS_DISABLED;
                Assert::AreEqual(S_OK, command->GetState(nullptr, FALSE, &state));
                if (gpo == powertoys_gpo::gpo_rule_configured_not_configured)
                {
                    Assert::AreEqual(static_cast<DWORD>(ECS_HIDDEN), static_cast<DWORD>(state));

                    // Disabled + extended-only must also short-circuit to hidden.
                    settingsGuard.Write(/*enabled*/ false, /*showInExtendedContextMenu*/ true);
                    Assert::AreEqual(S_OK, command->GetState(nullptr, FALSE, &state));
                    Assert::AreEqual(static_cast<DWORD>(ECS_HIDDEN), static_cast<DWORD>(state));

                    // Enabled + extended-only hides from modern Win11 top-level menu.
                    settingsGuard.Write(/*enabled*/ true, /*showInExtendedContextMenu*/ true);
                    Assert::AreEqual(S_OK, command->GetState(nullptr, FALSE, &state));
                    Assert::AreEqual(static_cast<DWORD>(ECS_HIDDEN), static_cast<DWORD>(state));

                    // Enabled + not extended-only shows in modern Win11 top-level menu.
                    settingsGuard.Write(/*enabled*/ true, /*showInExtendedContextMenu*/ false);
                    Assert::AreEqual(S_OK, command->GetState(nullptr, FALSE, &state));
                    Assert::AreEqual(static_cast<DWORD>(ECS_ENABLED), static_cast<DWORD>(state));
                }
                else if (gpo == powertoys_gpo::gpo_rule_configured_disabled)
                {
                    Assert::AreEqual(static_cast<DWORD>(ECS_HIDDEN), static_cast<DWORD>(state));
                }
            }

            Assert::AreEqual(S_OK, dll.CanUnloadNow());
            dll.Unload();
        }

        TEST_METHOD(ContextMenuDll_GetTitleAndGetIcon_LazyAndConsistentAcrossInstances)
        {
            ScopedFileLocksmithSettings settingsGuard;
            settingsGuard.Write(/*enabled*/ false, /*showInExtendedContextMenu*/ false);

            ScopedComDll dll(GetWinUI3AppsDir() / L"PowerToys.FileLocksmithContextMenu.dll");
            {
                ComPtr<IClassFactory> factory = dll.GetClassFactory(CLSID_FileLocksmithContextMenuCommand);

                // Creating and querying hidden state should succeed cleanly without loading title/icon.
                for (int i = 0; i < 20; ++i)
                {
                    ComPtr<IExplorerCommand> hiddenCmd;
                    Assert::AreEqual(S_OK, factory->CreateInstance(nullptr, IID_PPV_ARGS(&hiddenCmd)));
                    EXPCMDSTATE state = ECS_DISABLED;
                    Assert::AreEqual(S_OK, hiddenCmd->GetState(nullptr, FALSE, &state));
                }

                // Now query GetTitle and GetIcon across distinct COM instances (cold + warm cache).
                ComPtr<IExplorerCommand> cmd1;
                ComPtr<IExplorerCommand> cmd2;
                Assert::AreEqual(S_OK, factory->CreateInstance(nullptr, IID_PPV_ARGS(&cmd1)));
                Assert::AreEqual(S_OK, factory->CreateInstance(nullptr, IID_PPV_ARGS(&cmd2)));

                ScopedCoTaskMemString title1;
                ScopedCoTaskMemString title2;
                Assert::AreEqual(S_OK, cmd1->GetTitle(nullptr, title1.Put()));
                Assert::AreEqual(S_OK, cmd2->GetTitle(nullptr, title2.Put()));
                Assert::IsNotNull(title1.value);
                Assert::IsNotNull(title2.value);
                Assert::IsTrue(wcslen(title1.value) > 0);
                Assert::AreEqual(std::wstring(title1.value), std::wstring(title2.value));

                ScopedCoTaskMemString icon1;
                ScopedCoTaskMemString icon2;
                Assert::AreEqual(S_OK, cmd1->GetIcon(nullptr, icon1.Put()));
                Assert::AreEqual(S_OK, cmd2->GetIcon(nullptr, icon2.Put()));
                Assert::IsNotNull(icon1.value);
                Assert::IsNotNull(icon2.value);
                Assert::AreEqual(std::wstring(icon1.value), std::wstring(icon2.value));
                Assert::IsTrue(EndsWithInsensitive(icon1.value, L"\\Assets\\FileLocksmith\\FileLocksmith.ico"));
            }

            Assert::AreEqual(S_OK, dll.CanUnloadNow());
            dll.Unload();
        }

        TEST_METHOD(ExtDll_QueryContextMenu_FastPathBailoutSkipsSettingsAndGdiWork)
        {
            const auto gpo = powertoys_gpo::getConfiguredFileLocksmithEnabledValue();
            ScopedFileLocksmithSettings settingsGuard;
            settingsGuard.Write(/*enabled*/ false, /*showInExtendedContextMenu*/ false);

            // Settle process GDI/USER lazy initialization before baselining handle counts.
            {
                ScopedMenu warmupMenu;
                if (HDC dc = CreateCompatibleDC(nullptr))
                {
                    DeleteDC(dc);
                }
            }

            ScopedComDll dll(GetWinUI3AppsDir() / L"PowerToys.FileLocksmithExt.dll");
            const DWORD gdiBeforeBailouts = GetCurrentGdiObjectCount();
            {
                ComPtr<IClassFactory> factory = dll.GetClassFactory(CLSID_FileLocksmithExplorerCommand);
                ComPtr<IDataObject> mockData;
                mockData.Attach(new MockDataObject());

                ComPtr<IShellExtInit> shellExtInit;
                Assert::AreEqual(S_OK, factory->CreateInstance(nullptr, IID_PPV_ARGS(&shellExtInit)));
                ComPtr<IContextMenu> contextMenu;
                Assert::AreEqual(S_OK, shellExtInit.As(&contextMenu));

                // Initialize stays fast and defers settings validation to QueryContextMenu.
                Assert::AreEqual(S_OK, shellExtInit->Initialize(nullptr, nullptr, nullptr));
                {
                    ScopedMenu menu;
                    Assert::AreEqual(E_UNEXPECTED, contextMenu->QueryContextMenu(menu.handle, 0, 1, 100, CMF_NORMAL));
                    Assert::AreEqual(0, GetMenuItemCount(menu.handle));
                }

                // Even while disabled, fast-path flag checks run BEFORE GetEnabled(), returning E_UNEXPECTED rather than E_FAIL.
                Assert::AreEqual(S_OK, shellExtInit->Initialize(nullptr, mockData.Get(), nullptr));
                for (UINT skippedFlag : { CMF_DEFAULTONLY, CMF_VERBSONLY, CMF_OPTIMIZEFORINVOKE })
                {
                    ScopedMenu menu;
                    Assert::AreEqual(E_UNEXPECTED, contextMenu->QueryContextMenu(menu.handle, 0, 1, 100, skippedFlag));
                    Assert::AreEqual(0, GetMenuItemCount(menu.handle));
                }

                // None of the bailout paths should have allocated any GDI bitmap handles.
                Assert::AreEqual(gdiBeforeBailouts, GetCurrentGdiObjectCount());

                if (gpo == powertoys_gpo::gpo_rule_configured_not_configured)
                {
                    // Normal query while disabled returns E_FAIL without inserting any item.
                    {
                        ScopedMenu menu;
                        Assert::AreEqual(E_FAIL, contextMenu->QueryContextMenu(menu.handle, 0, 1, 100, CMF_NORMAL));
                        Assert::AreEqual(0, GetMenuItemCount(menu.handle));
                    }

                    // Extended-only mode hides on CMF_NORMAL and inserts on CMF_EXTENDEDVERBS.
                    settingsGuard.Write(/*enabled*/ true, /*showInExtendedContextMenu*/ true);
                    {
                        ScopedMenu menu;
                        Assert::AreEqual(E_FAIL, contextMenu->QueryContextMenu(menu.handle, 0, 1, 100, CMF_NORMAL));
                        Assert::AreEqual(0, GetMenuItemCount(menu.handle));
                    }
                    {
                        ScopedMenu menu;
                        const HRESULT hr = contextMenu->QueryContextMenu(menu.handle, 0, 1, 100, CMF_EXTENDEDVERBS);
                        Assert::AreEqual(MAKE_HRESULT(SEVERITY_SUCCESS, FACILITY_NULL, 1), hr);
                        Assert::AreEqual(1, GetMenuItemCount(menu.handle));
                    }
                }
            }

            Assert::AreEqual(S_OK, dll.CanUnloadNow());
            dll.Unload();
        }

        TEST_METHOD(ExtDll_QueryContextMenu_ZeroGdiHandleLeakAcross100Cycles)
        {
            if (powertoys_gpo::getConfiguredFileLocksmithEnabledValue() == powertoys_gpo::gpo_rule_configured_disabled)
            {
                Logger::WriteMessage(L"Skipping GDI leak check because File Locksmith is force-disabled by GPO.");
                return;
            }

            ScopedFileLocksmithSettings settingsGuard;
            settingsGuard.Write(/*enabled*/ true, /*showInExtendedContextMenu*/ false);

            const auto runMenuCycle = [](IClassFactory* factory, IDataObject* dataObj) {
                ComPtr<IShellExtInit> shellExtInit;
                Assert::AreEqual(S_OK, factory->CreateInstance(nullptr, IID_PPV_ARGS(&shellExtInit)));
                Assert::AreEqual(S_OK, shellExtInit->Initialize(nullptr, dataObj, nullptr));

                ComPtr<IContextMenu> contextMenu;
                Assert::AreEqual(S_OK, shellExtInit.As(&contextMenu));

                ScopedMenu menu;
                const HRESULT hr = contextMenu->QueryContextMenu(menu.handle, 0, 1, 100, CMF_NORMAL);
                Assert::AreEqual(MAKE_HRESULT(SEVERITY_SUCCESS, FACILITY_NULL, 1), hr);
                Assert::AreEqual(1, GetMenuItemCount(menu.handle));

                wchar_t captionBuffer[128]{};
                MENUITEMINFOW mii{};
                mii.cbSize = sizeof(mii);
                mii.fMask = MIIM_BITMAP | MIIM_STRING;
                mii.dwTypeData = captionBuffer;
                mii.cch = ARRAYSIZE(captionBuffer);
                Assert::IsTrue(GetMenuItemInfoW(menu.handle, 0, TRUE, &mii) == TRUE);
                Assert::IsNotNull(mii.hbmpItem);
                Assert::IsTrue(wcslen(captionBuffer) > 0);
            };

            DWORD gdiBeforeCycles = 0;
            DWORD gdiAfter100Cycles = 0;
            {
                ScopedComDll dll(GetWinUI3AppsDir() / L"PowerToys.FileLocksmithExt.dll");
                {
                    ComPtr<IClassFactory> factory = dll.GetClassFactory(CLSID_FileLocksmithExplorerCommand);
                    ComPtr<IDataObject> mockData;
                    mockData.Attach(new MockDataObject());

                    // Warm-up cycle settles any one-time OS GDI/USER32 subsystem allocations (e.g., DrawIconEx/GetDC).
                    runMenuCycle(factory.Get(), mockData.Get());

                    // Baseline while DLL stays loaded after the warm-up ExplorerCommand has been released.
                    gdiBeforeCycles = GetCurrentGdiObjectCount();

                    // 100 CreateInstance + Initialize + QueryContextMenu + Release cycles must leak 0 GDI handles
                    // because ~ExplorerCommand() frees its per-instance m_hbmpIcon.
                    for (int i = 0; i < 100; ++i)
                    {
                        runMenuCycle(factory.Get(), mockData.Get());
                    }

                    gdiAfter100Cycles = GetCurrentGdiObjectCount();
                    Assert::AreEqual(gdiBeforeCycles, gdiAfter100Cycles);
                }

                Assert::AreEqual(S_OK, dll.CanUnloadNow());
                dll.Unload();
            }

            // Verify DLL actually detached and no GDI handles were leaked.
            Assert::IsNull(GetModuleHandleW(L"PowerToys.FileLocksmithExt.dll"));

            const DWORD gdiAfterUnload = GetCurrentGdiObjectCount();
            Assert::AreEqual(gdiBeforeCycles, gdiAfterUnload);

            std::wstring msg = L"GDI counts: beforeCycles=" + std::to_wstring(gdiBeforeCycles) +
                L", after100Cycles=" + std::to_wstring(gdiAfter100Cycles) +
                L", afterUnload=" + std::to_wstring(gdiAfterUnload);
            Logger::WriteMessage(msg.c_str());
        }

        TEST_METHOD(ExtDll_GetTitleAndGetIcon_CachedAcrossInstances)
        {
            ScopedComDll dll(GetWinUI3AppsDir() / L"PowerToys.FileLocksmithExt.dll");
            {
                ComPtr<IClassFactory> factory = dll.GetClassFactory(CLSID_FileLocksmithExplorerCommand);
                ComPtr<IExplorerCommand> cmd1;
                ComPtr<IExplorerCommand> cmd2;
                Assert::AreEqual(S_OK, factory->CreateInstance(nullptr, IID_PPV_ARGS(&cmd1)));
                Assert::AreEqual(S_OK, factory->CreateInstance(nullptr, IID_PPV_ARGS(&cmd2)));

                ScopedCoTaskMemString title1;
                ScopedCoTaskMemString title2;
                Assert::AreEqual(S_OK, cmd1->GetTitle(nullptr, title1.Put()));
                Assert::AreEqual(S_OK, cmd2->GetTitle(nullptr, title2.Put()));
                Assert::IsNotNull(title1.value);
                Assert::IsNotNull(title2.value);
                Assert::IsTrue(wcslen(title1.value) > 0);
                Assert::AreEqual(std::wstring(title1.value), std::wstring(title2.value));

                ScopedCoTaskMemString icon1;
                ScopedCoTaskMemString icon2;
                Assert::AreEqual(S_OK, cmd1->GetIcon(nullptr, icon1.Put()));
                Assert::AreEqual(S_OK, cmd2->GetIcon(nullptr, icon2.Put()));
                Assert::IsNotNull(icon1.value);
                Assert::IsNotNull(icon2.value);
                Assert::AreEqual(std::wstring(icon1.value), std::wstring(icon2.value));
                Assert::IsTrue(EndsWithInsensitive(icon1.value, L"\\PowerToys.FileLocksmithExt.dll,-1001"));
            }

            Assert::AreEqual(S_OK, dll.CanUnloadNow());
            dll.Unload();
        }
    };
}
