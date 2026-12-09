#pragma once

#include <optional>

bool is_auto_start_task_active_for_this_user();
// Returns nullopt when the task or its RunLevel cannot be read.
std::optional<bool> is_auto_start_task_elevated();
bool create_auto_start_task_for_this_user(bool runElevated);
bool delete_auto_start_task_for_this_user();
