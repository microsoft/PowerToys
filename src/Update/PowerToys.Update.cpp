// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

#define WIN32_LEAN_AND_MEAN
#include "Generated Files/resource.h"

#include <Windows.h>
#include <shellapi.h>

#include <filesystem>
#include <string_view>

#include <common/updating/updating.h>
#include <common/updating/updateState.h>
#include <common/updating/installer.h>
#include <common/updating/configBackup.h>
#include <common/updating/updateLifecycle.h>

#include <common/utils/elevation.h>
#include <common/utils/HttpClient.h>
#include <common/utils/process_path.h>
#include <common/utils/resources.h>
#include <common/utils/timeutil.h>

#include <wil/resource.h>

#include <common/SettingsAPI/settings_helpers.h>

#include <common/logger/logger.h>

#include <winrt/Windows.ApplicationModel.h>
#include <winrt/Windows.Storage.h>
#include <Msi.h>

#include "../runner/tray_icon.h"
#include "../runner/UpdateUtils.h"

using namespace cmdArg;

namespace fs = std::filesystem;

void CleanupStaleTempUpdaters()
{
    // Remove orphaned PowerToys.Update.*.exe files from previous runs
    try
    {
        std::error_code ec;
        const auto tempDir = fs::temp_directory_path();
        for (const auto& entry : fs::directory_iterator(tempDir, ec))
        {
            if (ec)
            {
                break;
            }

            if (!entry.is_regular_file())
            {
                continue;
            }

            const auto filename = entry.path().filename().wstring();
            if (filename.starts_with(L"PowerToys.Update.") && filename.ends_with(L".exe"))
            {
                // Skip our own file (current PID)
                const auto ownFilename = L"PowerToys.Update." + std::to_wstring(GetCurrentProcessId()) + L".exe";
                if (filename == ownFilename)
                {
                    continue;
                }

                fs::remove(entry.path(), ec);
                // Failure to delete is expected if another updater is still running
            }
        }
    }
    catch (...)
    {
        // Best-effort cleanup; don't block the update
    }
}

std::optional<fs::path> CopySelfToTempDir()
{
    CleanupStaleTempUpdaters();

    std::error_code error;
    auto dst_path = fs::temp_directory_path() / (L"PowerToys.Update." + std::to_wstring(GetCurrentProcessId()) + L".exe");
    fs::copy_file(get_module_filename(), dst_path, fs::copy_options::overwrite_existing, error);
    if (error)
    {
        return std::nullopt;
    }

    return dst_path;
}

// The installer filename read from UpdateState.json is validated by
// updating::IsSafeDownloadedInstallerFilename (common/updating/updateLifecycle.h)
// so it can be unit-tested. See ObtainInstaller below for how it's used.
std::optional<fs::path> ObtainInstaller(bool& isUpToDate)
{
    using namespace updating;

    isUpToDate = false;

    auto state = UpdateState::read();

    // Handle readyToInstall first — the installer is already on disk,
    // so we don't need a GitHub API call (which may fail if offline).
    if (state.state == UpdateState::readyToInstall)
    {
        if (!IsSafeDownloadedInstallerFilename(state.downloadedInstallerFilename))
        {
            Logger::error(L"Ignoring unexpected downloadedInstallerFilename from update state: {}", state.downloadedInstallerFilename);
            return std::nullopt;
        }

        const fs::path updatesDir = get_pending_updates_path();
        fs::path installer{ updatesDir / state.downloadedInstallerFilename };

        // Make sure the resolved path actually stays within the Updates directory.
        std::error_code ec;
        const fs::path normalizedInstaller = fs::weakly_canonical(installer, ec);
        const fs::path normalizedUpdatesDir = fs::weakly_canonical(updatesDir, ec);
        if (ec || normalizedInstaller.parent_path() != normalizedUpdatesDir)
        {
            Logger::error(L"Resolved installer path is outside the updates directory: {}", installer.native());
            return std::nullopt;
        }

        if (fs::is_regular_file(installer))
        {
            return std::move(installer);
        }
        else
        {
            Logger::error(L"Couldn't find a downloaded installer {}", installer.native());
            return std::nullopt;
        }
    }

    if (state.state == UpdateState::upToDate)
    {
        isUpToDate = true;
        return std::nullopt;
    }

    const bool include_prerelease_updates = PTSettingsHelper::load_general_settings().GetNamedBoolean(L"include_prerelease_updates", false);
    const auto new_version_info = std::move(get_github_version_info_async(include_prerelease_updates)).get();

    // Check for error BEFORE dereferencing — the old code crashed here
    // when GitHub API was unreachable (new_version_info held an error string).
    if (!new_version_info)
    {
        Logger::error(L"Couldn't obtain github version info: {}", new_version_info.error());
        return std::nullopt;
    }

    if (std::holds_alternative<version_up_to_date>(*new_version_info))
    {
        isUpToDate = true;
        Logger::error("Invoked with -update_now argument, but no update was available");
        return std::nullopt;
    }

    if (state.state == UpdateState::readyToDownload || state.state == UpdateState::errorDownloading)
    {
        // Cleanup old updates before downloading the latest
        updating::cleanup_updates();

        auto downloaded_installer = std::move(download_new_version_async(std::get<new_version_download_info>(*new_version_info))).get();
        if (!downloaded_installer)
        {
            Logger::error("Couldn't download new installer");
        }

        return downloaded_installer;
    }

    Logger::error("Invoked with -update_now argument, but update state was invalid");
    return std::nullopt;
}

bool InstallNewVersionStage1(fs::path installer)
{
    if (auto copy_in_temp = CopySelfToTempDir())
    {
        // Detect if PT was running
        const auto pt_main_window = FindWindowW(pt_tray_icon_window_class, nullptr);

        if (pt_main_window != nullptr)
        {
            // Get the process that owns the tray window so we can wait for it to exit.
            DWORD ptProcessId = 0;
            GetWindowThreadProcessId(pt_main_window, &ptProcessId);

            // Open the process handle BEFORE sending WM_CLOSE. PowerToys can exit
            // inside its own WM_CLOSE handler, and once it does the OS is free to
            // recycle its PID -- opening by PID afterwards could then fail or, worse,
            // attach to an unrelated process that reused the PID. Holding the handle
            // anchors the kernel object to the original process, so reuse is
            // impossible while we wait on it.
            wil::unique_handle ptProcess{ ptProcessId != 0 ? OpenProcess(SYNCHRONIZE, FALSE, ptProcessId) : nullptr };

            // Use SendMessageTimeoutW to avoid blocking indefinitely if the
            // tray window thread is hung or unresponsive.
            DWORD_PTR result = 0;
            SendMessageTimeoutW(pt_main_window, WM_CLOSE, 0, 0, SMTO_ABORTIFHUNG, 5000, &result);

            // Wait for PT to actually exit before launching installer.
            // Without this, the installer may find PT files locked.
            if (ptProcess)
            {
                WaitForSingleObject(ptProcess.get(), 10000); // 10 second timeout
            }
        }

        // Pass the install directory so Stage 2 can relaunch PowerToys after install
        const std::wstring installDir = get_module_folderpath();

        std::wstring arguments = updating::BuildStage2Arguments(
            UPDATE_NOW_LAUNCH_STAGE2, installer, fs::path(installDir));
        SHELLEXECUTEINFOW sei{ sizeof(sei) };
        sei.fMask = { SEE_MASK_FLAG_NO_UI | SEE_MASK_NOASYNC };
        sei.lpFile = copy_in_temp->c_str();
        sei.nShow = SW_SHOWNORMAL;

        sei.lpParameters = arguments.c_str();
        return ShellExecuteExW(&sei) == TRUE;
    }
    else
    {
        return false;
    }
}

bool InstallNewVersionStage2(std::wstring installer_path)
{
    std::transform(begin(installer_path), end(installer_path), begin(installer_path), ::towlower);

    // Security (MSRC 112000): the installer was downloaded into a user-writable directory
    // (%LOCALAPPDATA%\Microsoft\PowerToys\Updates). Stage 2 runs elevated, so executing the
    // installer without verifying it would let a local, non-elevated attacker swap in a
    // malicious installer between download and execution (TOCTOU) and gain elevation.
    //
    // Open the installer denying write/delete sharing so it cannot be replaced from under us,
    // then verify it is Authenticode-signed by Microsoft. The handle is kept open across the
    // launch so the verified bytes are the bytes that run.
    wil::unique_hfile installerFile{ CreateFileW(installer_path.c_str(),
                                                 GENERIC_READ,
                                                 FILE_SHARE_READ,
                                                 nullptr,
                                                 OPEN_EXISTING,
                                                 FILE_ATTRIBUTE_NORMAL,
                                                 nullptr) };
    if (!installerFile)
    {
        Logger::error(L"Couldn't open the downloaded installer for verification: {} (error {:#x})", installer_path, GetLastError());
        return false;
    }

    if (!updating::verify_installer_trust(installer_path, installerFile.get()))
    {
        Logger::error(L"Aborting update: downloaded installer failed trust verification and will not be executed elevated");
        return false;
    }

    bool success = true;

    if (installer_path.ends_with(L".msi"))
    {
        success = MsiInstallProductW(installer_path.data(), nullptr) == ERROR_SUCCESS;
    }
    else
    {
        // If it's not .msi, then it's a wix bootstrapper
        SHELLEXECUTEINFOW sei{ sizeof(sei) };
        sei.fMask = { SEE_MASK_FLAG_NO_UI | SEE_MASK_NOASYNC | SEE_MASK_NOCLOSEPROCESS | SEE_MASK_NO_CONSOLE };
        sei.lpFile = installer_path.c_str();
        sei.nShow = SW_SHOWNORMAL;
        std::wstring parameters = L"/passive /norestart";
        sei.lpParameters = parameters.c_str();

        success = ShellExecuteExW(&sei) == TRUE;

        // Wait for the install completion
        if (success)
        {
            WaitForSingleObject(sei.hProcess, INFINITE);
            DWORD exitCode = 0;
            GetExitCodeProcess(sei.hProcess, &exitCode);
            success = exitCode == 0;
            CloseHandle(sei.hProcess);
        }
    }

    if (!success)
    {
        return false;
    }

    UpdateState::store([&](UpdateState& state) {
        state = {};
        state.githubUpdateLastCheckedDate.emplace(timeutil::now());
        state.state = UpdateState::upToDate;
    });

    return true;
}

namespace
{
    // The updater runs elevated, so a plain ShellExecuteEx hands the relaunched runner an elevated
    // token whatever the user chose. When run_elevated is off, start it through the shell so it gets
    // the user's token (#36377); when it is on, the elevated launch needs no UAC prompt.
    bool RelaunchPowerToysAfterUpdate(const std::wstring& exePath, const std::wstring& installDir)
    {
        bool runElevated = false;
        try
        {
            runElevated = PTSettingsHelper::load_general_settings().GetNamedBoolean(L"run_elevated", false);
        }
        catch (...)
        {
            Logger::warn(L"Could not read run_elevated, relaunching PowerToys non elevated");
        }

        if (!runElevated)
        {
            if (RunNonElevatedEx(exePath, UPDATE_REPORT_SUCCESS, installDir))
            {
                Logger::info(L"Relaunched PowerToys non elevated after the update");
                return true;
            }

            Logger::warn(L"Non elevated relaunch failed, falling back to the elevated launch");
        }

        SHELLEXECUTEINFOW sei{ sizeof(sei) };
        sei.fMask = { SEE_MASK_FLAG_NO_UI | SEE_MASK_NOASYNC };
        sei.lpFile = exePath.c_str();
        sei.nShow = SW_SHOWNORMAL;
        sei.lpParameters = UPDATE_REPORT_SUCCESS;
        return ShellExecuteExW(&sei) == TRUE;
    }
}

int WINAPI WinMain(HINSTANCE, HINSTANCE, LPSTR, int)
{
    int nArgs = 0;
    LPWSTR* args = CommandLineToArgvW(GetCommandLineW(), &nArgs);
    if (!args || nArgs < 2)
    {
        if (args)
        {
            LocalFree(args);
        }
        return 1;
    }

    // D3 fix: ensure args is freed on all exit paths
    auto freeArgs = wil::scope_exit([&] { LocalFree(args); });

    std::wstring_view action{ args[1] };

    std::filesystem::path logFilePath(PTSettingsHelper::get_root_save_folder_location());
    logFilePath.append(LogSettings::updateLogPath);
    Logger::init(LogSettings::updateLoggerName, logFilePath.wstring(), PTSettingsHelper::get_log_settings_file_location());

    if (action == UPDATE_NOW_LAUNCH_STAGE1)
    {
        // Backup config files before the update to protect against corruption
        Logger::info("Backing up config files before update");
        auto backupResult = updating::BackupConfigFiles(fs::path(PTSettingsHelper::get_root_save_folder_location()));
        Logger::info("Config backup complete: {} files backed up, {} errors", backupResult.filesBackedUp, backupResult.errors);

        bool isUpToDate = false;
        auto installerPath = ObtainInstaller(isUpToDate);
        bool failed = !installerPath.has_value();
        failed = failed || !InstallNewVersionStage1(std::move(*installerPath));
        if (failed)
        {
            UpdateState::store([&](UpdateState& state) {
                state = {};
                state.githubUpdateLastCheckedDate.emplace(timeutil::now());
                state.state = isUpToDate ? UpdateState::upToDate : UpdateState::errorDownloading;
            });
        }
        return failed;
    }
    else if (action == UPDATE_NOW_LAUNCH_STAGE2)
    {
        if (nArgs < 3)
        {
            Logger::error("Stage 2 invoked without installer path argument");
            return 1;
        }

        using namespace std::string_view_literals;
        const bool failed = !InstallNewVersionStage2(args[2]);
        if (failed)
        {
            UpdateState::store([&](UpdateState& state) {
                state = {};
                state.githubUpdateLastCheckedDate.emplace(timeutil::now());
                state.state = UpdateState::errorDownloading;
            });
        }

        // Always check for corrupted configs after Stage 2, regardless
        // of install success/failure. A failed install may still corrupt configs.
        Logger::info("Checking for corrupted config files after update");
        auto restoreResult = updating::RestoreCorruptedConfigs(fs::path(PTSettingsHelper::get_root_save_folder_location()));
        Logger::info("Config restore check complete: {}/{} files restored, {} errors",
                     restoreResult.filesRestored, restoreResult.filesChecked, restoreResult.errors);

        if (!failed)
        {
            // Relaunch PowerToys from the install directory
            if (updating::CanRelaunchAfterUpdate(nArgs))
            {
                const std::wstring installDir = args[3];
                const std::wstring ptExePath = updating::BuildPowerToysExePath(installDir);

                Logger::info(L"Relaunching PowerToys after update: {}", ptExePath);

                if (!RelaunchPowerToysAfterUpdate(ptExePath, installDir))
                {
                    Logger::error(L"Failed to relaunch PowerToys after update");
                }
            }
            else
            {
                Logger::warn("Install directory not provided to Stage 2 - cannot relaunch PowerToys");
            }
        }
        return failed;
    }

    return 0;
}
