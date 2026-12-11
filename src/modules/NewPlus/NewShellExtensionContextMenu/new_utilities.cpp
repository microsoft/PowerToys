#include "pch.h"
#include "new_utilities.h"
#include "Generated Files/resource.h"
#include <mutex>

// HACK: Store number of templates when generating the menu entries to send later.
size_t saved_number_of_templates = static_cast<size_t>(-1);
size_t newplus::utilities::get_saved_number_of_templates()
{
    return saved_number_of_templates;
}
void newplus::utilities::set_saved_number_of_templates(size_t templates)
{
    saved_number_of_templates = templates;
}

void newplus::utilities::init_logger()
{
    static std::once_flag logger_init_flag;
    std::call_once(logger_init_flag, []() {
        try
        {
            LoggerHelpers::init_logger(
                constants::non_localizable::powertoy_name,
                constants::non_localizable::module_name,
                LogSettings::newLoggerName);
        }
        catch (...)
        {
        }
    });
}

NewSettings& NewSettingsInstance()
{
    static NewSettings instance(IDS_DEFAULT_TEMPLATE_SUB_FOLDER_NAME_WHERE_TEMPLATES_ARE_STORED);
    return instance;
}
