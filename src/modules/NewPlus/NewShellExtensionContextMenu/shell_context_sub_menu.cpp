#include "pch.h"
#include "shell_context_sub_menu.h"
#include "trace.h"
#include "new_utilities.h"

using namespace Microsoft::WRL;

// // Sub context menu command enumerator
shell_context_sub_menu::shell_context_sub_menu(const ComPtr<IUnknown> site_of_folder, const POINT mouse_position_at_time_of_context_menu)
{
    this->site_of_folder = site_of_folder;

    // Capture mouse position now (at menu-open time) for more accurate desktop icon placement later
    mouse_position_at_time_of_invoke = mouse_position_at_time_of_context_menu;

    // Determine the New+ Template folder location
    const std::filesystem::path root = utilities::get_new_template_folder_location();

    // Scan (or reuse cached scan of) the folder for any files and folders (the templates),
    // creating the folder only if it does not yet exist.
    // The menu items share ownership of their template, so the folder itself isn't needed past this constructor
    template_folder templates(root);
    templates.rescan_template_folder(true);

    // Snapshot display settings and GPO policy once per menu open instead of per template item
    const bool show_extension = !utilities::get_newplus_setting_hide_extension();
    const bool show_starting_digits = !utilities::get_newplus_setting_hide_starting_digits();
    const bool resolve_variables = utilities::get_newplus_setting_resolve_variables();

    // Add template items to context menu
    const auto number_of_templates = templates.list_of_templates.size();
    explorer_menu_item_commands.reserve(number_of_templates + 2);
    for (size_t i = 0; i < number_of_templates; ++i)
    {
        explorer_menu_item_commands.push_back(Make<shell_context_sub_menu_item>(
            templates.get_template_item(i),
            site_of_folder,
            mouse_position_at_time_of_invoke,
            show_extension,
            show_starting_digits,
            resolve_variables));
    }

    // Add separator to context menu
    explorer_menu_item_commands.push_back(Make<separator_context_menu_item>());

    // Add "Open templates" item to context menu
    explorer_menu_item_commands.push_back(Make<template_folder_context_menu_item>(root));

    current_command = explorer_menu_item_commands.cbegin();

    // Save how many item templates we have so it can be sent later when we do something with New+.
    // We don't send it here or it would send an event every time we open a context menu.
    newplus::utilities::set_saved_number_of_templates(static_cast<size_t>(number_of_templates));
}

// IEnumExplorerCommand
IFACEMETHODIMP shell_context_sub_menu::Next(ULONG celt, __out_ecount_part(celt, *pceltFetched) IExplorerCommand** apUICommand, __out_opt ULONG* pceltFetched)
{
    ULONG fetched{ 0 };

    if (pceltFetched)
    {
        *pceltFetched = 0ul;
    }

    for (ULONG i = 0; (i < celt) && (current_command != explorer_menu_item_commands.cend()); i++)
    {
        current_command->CopyTo(&apUICommand[i]);
        current_command++;
        fetched++;
    }

    if (pceltFetched)
    {
        *pceltFetched = fetched;
    }

    return (fetched == celt) ? S_OK : S_FALSE;
}

IFACEMETHODIMP shell_context_sub_menu::Skip(ULONG)
{
    return E_NOTIMPL;
}
IFACEMETHODIMP shell_context_sub_menu::Reset()
{
    current_command = explorer_menu_item_commands.cbegin();
    return S_OK;
}
IFACEMETHODIMP shell_context_sub_menu::Clone(__deref_out IEnumExplorerCommand** ppenum)
{
    *ppenum = nullptr;
    return E_NOTIMPL;
}
