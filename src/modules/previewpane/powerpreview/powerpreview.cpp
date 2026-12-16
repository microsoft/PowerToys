#include "pch.h"
#include <common/SettingsAPI/settings_objects.h>
#include "powerpreview.h"
#include "ExplorerIntegration.h"
#include "trace.h"
#include "Generated Files/resource.h"
#include <common/notifications/dont_show_again.h>
#include <common/notifications/notifications.h>

#include <common/utils/resources.h>
#include <common/utils/os-detect.h>
#include <common/utils/process_path.h>

#include <SettingsAPI/settings_helpers.h>

// Constructor
PowerPreviewModule::PowerPreviewModule() :
    m_moduleName(GET_RESOURCE_STRING(IDS_MODULE_NAME)),
    app_key(powerpreviewConstants::ModuleKey)
{
    const std::wstring installationDir = get_module_folderpath();

    std::filesystem::path logFilePath(PTSettingsHelper::get_module_save_folder_location(this->app_key));
    logFilePath.append(LogSettings::fileExplorerLogPath);
    Logger::init(LogSettings::fileExplorerLoggerName, logFilePath.wstring(), PTSettingsHelper::get_log_settings_file_location());

    Logger::info("Initializing PowerPreviewModule");
    const bool installPerUser = true;
    m_fileExplorerModules.push_back({ .settingName = L"svg-previewer-toggle-setting",
                                      .settingDescription = GET_RESOURCE_STRING(IDS_PREVPANE_SVG_SETTINGS_DESCRIPTION),
                                      .checkModuleGPOEnabledRuleFunction = powertoys_gpo::getConfiguredSvgPreviewEnabledValue,
                                      .registryChanges = getSvgPreviewHandlerChangeSet(installationDir, installPerUser) });

    m_fileExplorerModules.push_back({ .settingName = L"md-previewer-toggle-setting",
                                      .settingDescription = GET_RESOURCE_STRING(IDS_PREVPANE_MD_SETTINGS_DESCRIPTION),
                                      .checkModuleGPOEnabledRuleFunction = powertoys_gpo::getConfiguredMarkdownPreviewEnabledValue,
                                      .registryChanges = getMdPreviewHandlerChangeSet(installationDir, installPerUser) });

    m_fileExplorerModules.push_back({ .settingName = L"monaco-previewer-toggle-setting",
                                      .settingDescription = GET_RESOURCE_STRING(IDS_PREVPANE_MONACO_SETTINGS_DESCRIPTION),
                                      .checkModuleGPOEnabledRuleFunction = powertoys_gpo::getConfiguredMonacoPreviewEnabledValue,
                                      .registryChanges = getMonacoPreviewHandlerChangeSet(installationDir, installPerUser) });

    m_fileExplorerModules.push_back({ .settingName = L"pdf-previewer-toggle-setting",
                                      .settingDescription = GET_RESOURCE_STRING(IDS_PREVPANE_PDF_SETTINGS_DESCRIPTION),
                                      .checkModuleGPOEnabledRuleFunction = powertoys_gpo::getConfiguredPdfPreviewEnabledValue,
                                      .registryChanges = getPdfPreviewHandlerChangeSet(installationDir, installPerUser) });

    m_fileExplorerModules.push_back({ .settingName = L"gcode-previewer-toggle-setting",
                                      .settingDescription = GET_RESOURCE_STRING(IDS_PREVPANE_GCODE_SETTINGS_DESCRIPTION),
                                      .checkModuleGPOEnabledRuleFunction = powertoys_gpo::getConfiguredGcodePreviewEnabledValue,
                                      .registryChanges = getGcodePreviewHandlerChangeSet(installationDir, installPerUser) });

    m_fileExplorerModules.push_back({ .settingName = L"bgcode-previewer-toggle-setting",
                                      .settingDescription = GET_RESOURCE_STRING(IDS_PREVPANE_BGCODE_SETTINGS_DESCRIPTION),
                                      .checkModuleGPOEnabledRuleFunction = powertoys_gpo::getConfiguredBgcodePreviewEnabledValue,
                                      .registryChanges = getBgcodePreviewHandlerChangeSet(installationDir, installPerUser) });

    m_fileExplorerModules.push_back({ .settingName = L"svg-thumbnail-toggle-setting",
                                      .settingDescription = GET_RESOURCE_STRING(IDS_SVG_THUMBNAIL_PROVIDER_SETTINGS_DESCRIPTION),
                                      .checkModuleGPOEnabledRuleFunction = powertoys_gpo::getConfiguredSvgThumbnailsEnabledValue,
                                      .registryChanges = getSvgThumbnailHandlerChangeSet(installationDir, installPerUser) });

    m_fileExplorerModules.push_back({ .settingName = L"pdf-thumbnail-toggle-setting",
                                      .settingDescription = GET_RESOURCE_STRING(IDS_PDF_THUMBNAIL_PROVIDER_SETTINGS_DESCRIPTION),
                                      .checkModuleGPOEnabledRuleFunction = powertoys_gpo::getConfiguredPdfThumbnailsEnabledValue,
                                      .registryChanges = getPdfThumbnailHandlerChangeSet(installationDir, installPerUser) });

    m_fileExplorerModules.push_back({ .settingName = L"gcode-thumbnail-toggle-setting",
                                      .settingDescription = GET_RESOURCE_STRING(IDS_GCODE_THUMBNAIL_PROVIDER_SETTINGS_DESCRIPTION),
                                      .checkModuleGPOEnabledRuleFunction = powertoys_gpo::getConfiguredGcodeThumbnailsEnabledValue,
                                      .registryChanges = getGcodeThumbnailHandlerChangeSet(installationDir, installPerUser) });

    m_fileExplorerModules.push_back({ .settingName = L"bgcode-thumbnail-toggle-setting",
                                      .settingDescription = GET_RESOURCE_STRING(IDS_BGCODE_THUMBNAIL_PROVIDER_SETTINGS_DESCRIPTION),
                                      .checkModuleGPOEnabledRuleFunction = powertoys_gpo::getConfiguredBgcodeThumbnailsEnabledValue,
                                      .registryChanges = getBgcodeThumbnailHandlerChangeSet(installationDir, installPerUser) });

    m_fileExplorerModules.push_back({ .settingName = L"stl-thumbnail-toggle-setting",
                                      .settingDescription = GET_RESOURCE_STRING(IDS_STL_THUMBNAIL_PROVIDER_SETTINGS_DESCRIPTION),
                                      .checkModuleGPOEnabledRuleFunction = powertoys_gpo::getConfiguredStlThumbnailsEnabledValue,
                                      .registryChanges = getStlThumbnailHandlerChangeSet(installationDir, installPerUser) });

    m_fileExplorerModules.push_back({ .settingName = L"qoi-previewer-toggle-setting",
                                      .settingDescription = GET_RESOURCE_STRING(IDS_PREVPANE_QOI_SETTINGS_DESCRIPTION),
                                      .checkModuleGPOEnabledRuleFunction = powertoys_gpo::getConfiguredQoiPreviewEnabledValue,
                                      .registryChanges = getQoiPreviewHandlerChangeSet(installationDir, installPerUser) });

    m_fileExplorerModules.push_back({ .settingName = L"qoi-thumbnail-toggle-setting",
                                      .settingDescription = GET_RESOURCE_STRING(IDS_QOI_THUMBNAIL_PROVIDER_SETTINGS_DESCRIPTION),
                                      .checkModuleGPOEnabledRuleFunction = powertoys_gpo::getConfiguredQoiThumbnailsEnabledValue,
                                      .registryChanges = getQoiThumbnailHandlerChangeSet(installationDir, installPerUser) });

    try
    {
        PowerToysSettings::PowerToyValues settings =
            PowerToysSettings::PowerToyValues::load_from_settings_file(PowerPreviewModule::get_key());

        apply_settings(settings);
    }
    catch (std::exception const& e)
    {
        Trace::InitSetErrorLoadingFile(e.what());
    }
}

// Destroy the powertoy and free memory.
void PowerPreviewModule::destroy()
{
    stop_scripts_monitor();
    if (m_scriptsJob)
    {
        CloseHandle(m_scriptsJob);
    }
    if (m_scriptsProcess)
    {
        CloseHandle(m_scriptsProcess);
    }
    if (m_scriptsStop)
    {
        CloseHandle(m_scriptsStop);
    }
    Trace::Destroyed();
    delete this;
}

// Return the localized display name of the powertoy
const wchar_t* PowerPreviewModule::get_name()
{
    return m_moduleName.c_str();
}

// Return the non localized key of the powertoy, this will be cached by the runner
const wchar_t* PowerPreviewModule::get_key()
{
    return app_key.c_str();
}

// Return JSON with the configuration options.
bool PowerPreviewModule::get_config(_Out_ wchar_t* buffer, _Out_ int* buffer_size)
{
    HINSTANCE hinstance = reinterpret_cast<HINSTANCE>(&__ImageBase);

    // Create a Settings object.
    PowerToysSettings::Settings settings(hinstance, get_name());

    // General Settings.
    settings.set_description(GET_RESOURCE_STRING(IDS_GENERAL_DESCRIPTION));
    settings.set_icon_key(GET_RESOURCE_STRING(IDS_ICON_KEY_NAME));
    settings.set_overview_link(L"https://aka.ms/PowerToysOverview_FileExplorerAddOns");

    // Preview Pane: Settings Group Header.
    settings.add_header_szLarge(
        GET_RESOURCE_STRING(IDS_PRVPANE_FILE_PREV_STTNGS_GROUP_HEADER_ID),
        GET_RESOURCE_STRING(IDS_PRVPANE_FILE_PREV_STTNGS_GROUP_DESC),
        GET_RESOURCE_STRING(IDS_PRVPANE_FILE_PREV_STTNGS_GROUP_TEXT));

    for (auto& fileExplorerModule : m_fileExplorerModules)
    {
        settings.add_bool_toggle(
            fileExplorerModule.settingName,
            fileExplorerModule.settingDescription,
            fileExplorerModule.registryChanges.isApplied());
    }

    return settings.serialize_to_buffer(buffer, buffer_size);
}

// Called by the runner to pass the updated settings values as a serialized JSON.
void PowerPreviewModule::set_config(const wchar_t* config)
{
    try
    {
        auto settings = PowerToysSettings::PowerToyValues::from_json_string(config, get_key());
        apply_settings(settings);
        settings.save_to_settings_file();
    }
    catch (std::exception const& e)
    {
        Trace::SetConfigInvalidJSON(e.what());
    }
}

void PowerPreviewModule::enable()
{
    if (!m_enabled)
    {
        try
        {
            apply_settings(PowerToysSettings::PowerToyValues::load_from_settings_file(get_key()));
        }
        catch (std::exception const& e)
        {
            Trace::InitSetErrorLoadingFile(e.what());
        }

        Trace::EnabledPowerPreview(true);
    }

    m_enabled = true;
    start_scripts_monitor();
}

// Disable active preview handlers.
void PowerPreviewModule::disable()
{
    stop_scripts_monitor();
    for (auto& fileExplorerModule : m_fileExplorerModules)
    {
        if (!fileExplorerModule.registryChanges.unApply())
        {
            Logger::error(L"Couldn't disable file explorer module {} during module disable() call", fileExplorerModule.settingName);
        }
    }

    if (m_enabled)
    {
        Trace::EnabledPowerPreview(false);
    }

    m_enabled = false;
}

// Returns if the powertoys is enabled
bool PowerPreviewModule::is_enabled()
{
    return m_enabled;
}

void PowerPreviewModule::start_scripts_monitor()
{
    std::scoped_lock lock(m_scriptsMonitorMutex);
    if (m_scriptsMonitor.joinable())
    {
        return;
    }

    try
    {
        m_scriptsMonitorStop.reset(CreateEventW(nullptr, TRUE, FALSE, nullptr));
        if (!m_scriptsMonitorStop)
        {
            winrt::throw_last_error();
        }
        m_scriptsMonitor = std::thread([this] {
            try
            {
                winrt::init_apartment(winrt::apartment_type::multi_threaded);
                auto apartment = wil::scope_exit([] { winrt::uninit_apartment(); });
                const auto root = PTSettingsHelper::get_root_save_folder_location();
                const auto apply = [this](bool enabled) {
                    if (enabled)
                    {
                        start_scripts_consumer();
                    }
                    else
                    {
                        stop_scripts_consumer();
                    }
                };
                bool warned = false;
                do
                {
                    try
                    {
                        explorer_scripts::WatchIntegration(root, m_scriptsMonitorStop.get(), apply);
                        break;
                    }
                    catch (...)
                    {
                        // Some profiles allow policy reads but not change notifications.
                        if (!warned)
                        {
                            Logger::warn(L"Explorer PowerScripts settings notifications unavailable; retrying periodically.");
                            warned = true;
                        }
                        explorer_scripts::RefreshIntegration(root, apply);
                    }
                } while (WaitForSingleObject(m_scriptsMonitorStop.get(), 30000) == WAIT_TIMEOUT);
            }
            catch (...)
            {
                Logger::error(L"Unable to monitor Explorer PowerScripts settings; stopping its catalogue.");
            }
            stop_scripts_consumer();
        });
    }
    catch (...)
    {
        Logger::error(L"Unable to start the Explorer PowerScripts settings monitor.");
    }
}

void PowerPreviewModule::stop_scripts_monitor()
{
    std::scoped_lock lock(m_scriptsMonitorMutex);
    if (m_scriptsMonitor.joinable())
    {
        SetEvent(m_scriptsMonitorStop.get());
        m_scriptsMonitor.join();
    }
    m_scriptsMonitorStop.reset();
}

void PowerPreviewModule::start_scripts_consumer()
{
    if (m_scriptsProcess && WaitForSingleObject(m_scriptsProcess, 0) == WAIT_TIMEOUT)
    {
        return;
    }

    stop_scripts_consumer();
    if (m_scriptsProcess)
    {
        return;
    }

    const auto eventName = L"Local\\PowerToys.FileExplorerScripts.Stop." + std::to_wstring(GetCurrentProcessId());
    m_scriptsStop = CreateEventW(nullptr, TRUE, FALSE, eventName.c_str());
    if (!m_scriptsStop)
    {
        Logger::error(L"Unable to create the Explorer PowerScripts stop event: {}", GetLastError());
        return;
    }

    m_scriptsJob = CreateJobObjectW(nullptr, nullptr);
    JOBOBJECT_EXTENDED_LIMIT_INFORMATION limits{};
    limits.BasicLimitInformation.LimitFlags = JOB_OBJECT_LIMIT_KILL_ON_JOB_CLOSE;
    if (!m_scriptsJob || !SetInformationJobObject(m_scriptsJob, JobObjectExtendedLimitInformation, &limits, sizeof(limits)))
    {
        Logger::error(L"Unable to create the Explorer PowerScripts process job: {}", GetLastError());
        stop_scripts_consumer();
        return;
    }

    const auto executable = get_module_folderpath() + L"\\WinUI3Apps\\PowerToys.FileExplorerScripts.exe";
    auto command = L"\"" + executable + L"\" --watch " + std::to_wstring(GetCurrentProcessId());
    STARTUPINFOW startup{ sizeof(startup) };
    PROCESS_INFORMATION process{};
    if (!CreateProcessW(executable.c_str(), command.data(), nullptr, nullptr, FALSE, CREATE_SUSPENDED, nullptr, nullptr, &startup, &process))
    {
        Logger::error(L"Unable to start the Explorer PowerScripts catalogue: {}", GetLastError());
        stop_scripts_consumer();
        return;
    }

    m_scriptsProcess = process.hProcess;
    if (!AssignProcessToJobObject(m_scriptsJob, m_scriptsProcess) || ResumeThread(process.hThread) == static_cast<DWORD>(-1))
    {
        Logger::error(L"Unable to attach the Explorer PowerScripts process to its lifetime job: {}", GetLastError());
        TerminateProcess(m_scriptsProcess, ERROR_CANCELLED);
        CloseHandle(process.hThread);
        stop_scripts_consumer();
        return;
    }

    CloseHandle(process.hThread);
}

void PowerPreviewModule::stop_scripts_consumer()
{
    if (m_scriptsStop)
    {
        SetEvent(m_scriptsStop);
    }

    if (m_scriptsProcess)
    {
        auto stopped = WaitForSingleObject(m_scriptsProcess, 6000);
        if (stopped == WAIT_TIMEOUT && m_scriptsJob)
        {
            Logger::warn(L"Explorer PowerScripts catalogue did not stop in time; terminating its process job.");
            if (TerminateJobObject(m_scriptsJob, ERROR_CANCELLED))
            {
                stopped = WaitForSingleObject(m_scriptsProcess, 6000);
            }
        }

        if (stopped != WAIT_OBJECT_0)
        {
            Logger::error(L"Unable to stop the Explorer PowerScripts catalogue; retaining its process and stop event.");
            return;
        }

        CloseHandle(m_scriptsProcess);
        m_scriptsProcess = nullptr;
    }

    if (m_scriptsJob)
    {
        CloseHandle(m_scriptsJob);
        m_scriptsJob = nullptr;
    }

    if (m_scriptsStop)
    {
        CloseHandle(m_scriptsStop);
        m_scriptsStop = nullptr;
    }
}

// Function to warn the user that PowerToys needs to run as administrator for changes to take effect
void PowerPreviewModule::show_update_warning_message()
{
    using namespace notifications;
    if (is_toast_disabled(PreviewModulesDontShowAgainRegistryPath, PreviewModulesDisableIntervalInDays))
    {
        return;
    }

    std::vector<action_t> actions = {
        link_button{ GET_RESOURCE_STRING(IDS_FILEEXPLORER_ADMIN_RESTART_WARNING_OPEN_SETTINGS),
                     L"powertoys://open_settings/" },
        link_button{ GET_RESOURCE_STRING(IDS_FILEEXPLORER_ADMIN_RESTART_WARNING_DONT_SHOW_AGAIN),
                     L"powertoys://couldnt_toggle_powerpreview_modules_disable/" }
    };
    show_toast_with_activations(GET_RESOURCE_STRING(IDS_FILEEXPLORER_ADMIN_RESTART_WARNING_DESCRIPTION),
                                GET_RESOURCE_STRING(IDS_FILEEXPLORER_ADMIN_RESTART_WARNING_TITLE),
                                {},
                                std::move(actions));
}

void PowerPreviewModule::apply_settings(const PowerToysSettings::PowerToyValues& settings)
{
    bool notifyShell = false;

    for (auto& fileExplorerModule : m_fileExplorerModules)
    {
        const auto toggle = settings.get_bool_value(fileExplorerModule.settingName);
        const auto gpo_rule = fileExplorerModule.checkModuleGPOEnabledRuleFunction();
        const auto gpo_is_configured = gpo_rule == powertoys_gpo::gpo_rule_configured_enabled || gpo_rule == powertoys_gpo::gpo_rule_configured_disabled;

        if (gpo_rule == powertoys_gpo::gpo_rule_configured_unavailable)
        {
            Logger::warn(L"Couldn't read the gpo rule for Power Preview module {}", fileExplorerModule.settingName);
        }
        if (gpo_rule == powertoys_gpo::gpo_rule_configured_wrong_value)
        {
            Logger::warn(L"gpo rule for Power Preview module {} is set to an unknown value", fileExplorerModule.settingName);
        }

        // Skip if no need to update
        if (!toggle.has_value() && !gpo_is_configured)
        {
            continue;
        }

        bool module_new_state = false;
        if (toggle.has_value())
        {
            module_new_state = *toggle;
        }
        if (gpo_is_configured)
        {
            // gpo rule overrides settings state
            module_new_state = gpo_rule == powertoys_gpo::gpo_rule_configured_enabled;
        }

        // Skip if no need to update
        const bool wasApplied = fileExplorerModule.registryChanges.isApplied();
        if (module_new_state == wasApplied)
        {
            continue;
        }

        // (Un)Apply registry changes depending on the new setting value
        const bool updated = module_new_state ? fileExplorerModule.registryChanges.apply() : fileExplorerModule.registryChanges.unApply();

        if (updated)
        {
            notifyShell = true;
            Trace::PowerPreviewSettingsUpdated(fileExplorerModule.settingName.c_str(), wasApplied, module_new_state, true);
        }
        else
        {
            Logger::error(L"Couldn't {} file explorer module {} during apply_settings", module_new_state ? L"enable " : L"disable", fileExplorerModule.settingName);
            Trace::PowerPreviewSettingsUpdateFailed(fileExplorerModule.settingName.c_str(), wasApplied, module_new_state, true);
        }
    }
    if (notifyShell)
    {
        SHChangeNotify(SHCNE_ASSOCCHANGED, SHCNF_IDLIST, NULL, NULL);
    }
}
