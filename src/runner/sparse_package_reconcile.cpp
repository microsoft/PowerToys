// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

#include "pch.h"
#include "sparse_package_reconcile.h"

#include <filesystem>
#include <map>
#include <optional>
#include <thread>
#include <vector>

#include <wil/resource.h>
#include <winrt/Windows.Management.Deployment.h>

#include <common/logger/logger.h>
#include <common/utils/package.h>
#include <common/utils/process_path.h>

namespace
{
    using winrt::Windows::Management::Deployment::PackageManager;

    struct Request
    {
        std::wstring packageName;
        std::wstring msixRelativePath;
        bool enabled = false;
    };

    struct Worker
    {
        std::mutex lifecycleMutex;
        std::mutex mutex;
        std::condition_variable wake;
        std::map<std::wstring, Request> pending; // latest request per module wins
        std::thread thread;
        bool allowed = false;
    };

    Worker& worker()
    {
        static Worker instance;
        return instance;
    }

    bool same_version(const winrt::Windows::ApplicationModel::PackageVersion& registered, const package::PACKAGE_VERSION& msix)
    {
        return registered.Major == msix.Major && registered.Minor == msix.Minor && registered.Build == msix.Build && registered.Revision == msix.Revision;
    }

    void remove_package(PackageManager& packageManager, const std::wstring& fullName)
    {
        // get() throws on failure; the worker logs it.
        packageManager.RemovePackageAsync(fullName).get();
        Logger::info(L"Sparse package {} removed", fullName);
    }

    void reconcile(const std::wstring& moduleKey, const Request& request)
    {
        const std::filesystem::path msixPath = std::filesystem::path{ get_module_folderpath() } / request.msixRelativePath;

        std::optional<package::PACKAGE_VERSION> msixVersion;
        if (request.enabled)
        {
            std::wstring msixName;
            package::PACKAGE_VERSION version{};
            if (!std::filesystem::exists(msixPath) || !package::GetPackageNameAndVersionFromAppx(msixPath.wstring(), msixName, version))
            {
                Logger::warn(L"Module {} is enabled but its sparse package {} can't be read; not registering", moduleKey, msixPath.wstring());
                return;
            }
            if (msixName != request.packageName)
            {
                Logger::error(L"Module {} sparse package {} is named {}, expected {}", moduleKey, msixPath.wstring(), msixName, request.packageName);
                return;
            }
            msixVersion = version;
        }

        PackageManager packageManager;
        std::vector<std::wstring> registered;
        auto state = SparsePackageState::Absent;
        for (const auto& installed : packageManager.FindPackagesForUser({}))
        {
            const auto id = installed.Id();
            if (std::wstring_view{ id.Name() } != request.packageName)
            {
                continue;
            }
            registered.emplace_back(id.FullName());
            if (msixVersion && same_version(id.Version(), *msixVersion))
            {
                state = SparsePackageState::Current;
            }
            else if (state == SparsePackageState::Absent)
            {
                state = SparsePackageState::OtherVersion;
            }
        }

        switch (decide_sparse_package_action(request.enabled, state))
        {
        case SparsePackageAction::Register:
        {
            const auto externalLocation = std::filesystem::path{ get_module_folderpath() } / L"WinUI3Apps";
            Logger::info(L"Registering sparse package {} for module {}", request.packageName, moduleKey);
            package::RegisterSparsePackage(externalLocation.wstring(), msixPath.wstring());
            break;
        }
        case SparsePackageAction::Remove:
            Logger::info(L"Removing sparse package {} for disabled module {}", request.packageName, moduleKey);
            for (const auto& fullName : registered)
            {
                remove_package(packageManager, fullName);
            }
            break;
        case SparsePackageAction::None:
            break;
        }
    }

    void run_worker()
    {
        winrt::init_apartment(winrt::apartment_type::multi_threaded);
        auto uninitializeApartment = wil::scope_exit([] { winrt::uninit_apartment(); });
        auto& state = worker();
        for (;;)
        {
            std::map<std::wstring, Request> batch;
            {
                std::unique_lock lock{ state.mutex };
                state.wake.wait(lock, [&state] { return !state.allowed || !state.pending.empty(); });
                if (!state.allowed)
                {
                    return;
                }
                batch.swap(state.pending);
            }

            for (const auto& [moduleKey, request] : batch)
            {
                {
                    std::lock_guard lock{ state.mutex };
                    if (!state.allowed)
                    {
                        return;
                    }
                }
                try
                {
                    reconcile(moduleKey, request);
                }
                catch (const winrt::hresult_error& error)
                {
                    Logger::error(L"Sparse package reconcile for {} failed: {:#x} {}", moduleKey, static_cast<uint32_t>(error.code()), error.message());
                }
                catch (const std::exception& error)
                {
                    Logger::error("Sparse package reconcile failed: {}", error.what());
                }
            }
        }
    }
}

void set_sparse_package_reconcile_allowed(bool allowed)
{
    auto& state = worker();
    // Serialize gate changes so enabling cannot restart the worker before shutdown has joined it.
    std::lock_guard lifecycleLock{ state.lifecycleMutex };
    {
        std::lock_guard lock{ state.mutex };
        state.allowed = allowed;
        if (!allowed)
        {
            state.pending.clear();
        }
    }
    if (!allowed)
    {
        state.wake.notify_one();
        if (state.thread.joinable())
        {
            state.thread.join();
        }
    }
}

#ifdef UNIT_TEST
bool sparse_package_reconcile_worker_joinable()
{
    auto& state = worker();
    std::lock_guard lifecycleLock{ state.lifecycleMutex };
    std::lock_guard lock{ state.mutex };
    return state.thread.joinable();
}
#endif

bool request_sparse_package_reconcile(const ModuleRegistration& registration, bool effectiveEnabled)
{
    if (!registration.has_sparse_package())
    {
        return false;
    }

    auto& state = worker();
    {
        std::lock_guard lock{ state.mutex };
        if (!state.allowed || !package::IsWin11OrGreater())
        {
            return false;
        }
        state.pending[std::wstring{ registration.key }] = Request{ std::wstring{ registration.sparsePackageName }, std::wstring{ registration.sparsePackageMsix }, effectiveEnabled };
        if (!state.thread.joinable())
        {
            state.thread = std::thread{ run_worker };
        }
    }
    state.wake.notify_one();
    return true;
}
