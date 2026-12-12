#pragma once

// What the runner must do about elevation before it starts the modules.
enum class ElevationAction
{
    RunHere, // Use the token this process already has.
    RestartElevated, // The setting asks for administrator rights and this process has none.
    RestartNonElevated, // The setting asks for a normal user and this process is elevated.
};

// Which restart started this process, if any.
enum class RestartOrigin
{
    None,
    Elevated, // --restartedElevated
    NonElevated, // --restarted
};

// The saved run_elevated setting decides how PowerToys runs. The token this process inherited
// does not: an upgrade, an installer relaunch or the updater can hand it the wrong one
// (#32595, #36377).
//
// A restart repeats only when it can change something. An elevated restart that came back
// non-elevated runs here (#19307), and so does a non-elevated restart that came back elevated:
// run_non_elevated() gives the child the shell token, so an elevated shell would otherwise
// restart it forever.
constexpr ElevationAction elevation_action(bool run_elevated_setting, bool is_elevated, RestartOrigin origin)
{
    if (run_elevated_setting)
    {
        return is_elevated || origin == RestartOrigin::Elevated ? ElevationAction::RunHere : ElevationAction::RestartElevated;
    }

    return is_elevated && origin != RestartOrigin::NonElevated ? ElevationAction::RestartNonElevated : ElevationAction::RunHere;
}
