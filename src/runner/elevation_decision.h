#pragma once

// What the runner must do about elevation before it starts the modules.
enum class ElevationAction
{
    RunHere, // Use the token this process already has.
    RestartElevated, // The setting asks for administrator rights and this process has none.
    RestartNonElevated, // The setting asks for a normal user and this process is elevated.
};

// The saved run_elevated setting decides how PowerToys runs. The token this process inherited
// does not: an upgrade, an installer relaunch or the updater can hand it the wrong one
// (#32595, #36377). restarted_elevated is set when an elevated restart came back non-elevated,
// which would otherwise loop (#19307).
constexpr ElevationAction elevation_action(bool run_elevated_setting, bool is_elevated, bool restarted_elevated)
{
    if (run_elevated_setting)
    {
        return is_elevated || restarted_elevated ? ElevationAction::RunHere : ElevationAction::RestartElevated;
    }

    return is_elevated ? ElevationAction::RestartNonElevated : ElevationAction::RunHere;
}
