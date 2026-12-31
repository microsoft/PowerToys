# Awake - PowerToys release checklist

## Legend

- `[ADMIN: NO]` - ordinary-user coverage, subject to the stated fixtures.
- `[ADMIN: YES]` - requires an authorized elevated session or privileged fixture.
- `[ID: ...]` - stable case identifier.

## Fixtures & conventions

- Preserve original Awake preferences, enablement, Settings navigation/placement, foreground and pointer.
  Use the shared [session safety](../guides/session-safety.md) and [paired snapshots](../guides/helper-workflow.md).
  Never replace user settings with a seeded UI-test configuration.
- Distinguish the requested mode, persisted settings, actual power requests and physical sleep/display
  behavior. System-wide execution flags need a controlled differential baseline; unrelated requests
  must not be attributed to Awake. Leave the selected Windows power plan unchanged.
- Standalone cases require the integrated instance to be disabled through Settings first, exact
  ownership of each new process, and verified restoration of the original integrated state.
  Use disposable terminal/PID fixtures, not a user's terminal or clipboard.
- Lock, sleep/resume, power-source changes, policy, OS-update and failure-injection cases require
  an appropriate authorized environment and independent recovery/observation. Do not disconnect
  or lock the shared desktop, replace installed binaries, or change policy merely to obtain coverage.

## Awake (26 items)

### Settings and power requests

- [ ] **Enablement and isolation** [ID: AWAKE-ENABLE] [ADMIN: NO]
  Disable Awake through its Settings page: the module process and notification icon disappear and
  behavior controls become unavailable. Enable it again: the process/icon return and the retained
  mode becomes active. Other modules' enabled values must remain unchanged.
  - **AWAKE-ENABLE.off**: Disabling through Settings removes the Awake process and tray icon and disables behavior controls.
  - **AWAKE-ENABLE.on**: Enabling restores the process, tray icon and retained active mode.
  - **AWAKE-ENABLE.isolation**: Both enablement transitions leave other modules' enabled values unchanged.

- [ ] **Passive, indefinite and display behavior** [ID: AWAKE-MODES] [ADMIN: NO]
  Select "Keep using the selected power plan": Awake remains resident without its own system/display
  keep-awake requests, and "Keep screen on" is unavailable. Select indefinite mode, then switch
  "Keep screen on" off and on: observe system-only and system-plus-display requests respectively.
  Return to passive and verify release. Compare the active power plan and settings before/after.
  Physical idle/sleep prevention additionally needs a controlled idle interval and independent observer.
  - **AWAKE-MODES.passive**: Passive mode remains resident, disables screen configuration and releases Awake system/display requests.
  - **AWAKE-MODES.system**: Indefinite mode with screen off requests system wakefulness without a display request.
  - **AWAKE-MODES.display**: Keep screen on adds the display request; switching it off removes only that request.
  - **AWAKE-MODES.plan**: Without "Keep awake when the lid is closed", mode/display transitions do not modify the active Windows power plan or its settings.
  - **AWAKE-MODES.idle**: With an independent idle/display observer and controlled timeouts, the active mode prevents actual idle sleep and keep-screen-on prevents display timeout.

- [ ] **Duration editing and completion** [ID: AWAKE-TIMED] [ADMIN: NO]
  Select interval mode, set hours/minutes to 1/2, commit each field, and verify persisted values and
  active runtime state; expiration controls are hidden. Set 0/1 and measure a full one-minute run,
  toggling "Keep screen on" during the countdown. The display request changes without restarting
  the deadline. Completion returns Settings and runtime to passive while Awake remains resident.
  Start another interval and cancel by selecting passive; requests release without waiting for expiry.
  Start a 1-hour interval, disable Awake for a minute and enable it again.
  - **AWAKE-TIMED.fields**: Committed 1-hour/2-minute fields persist, activate timed state and hide expiration controls.
  - **AWAKE-TIMED.completion**: A full 0-hour/1-minute interval expires to passive in Settings and runtime without terminating integrated Awake.
  - **AWAKE-TIMED.display-deadline**: Toggling display during the one-minute countdown changes its request without restarting the original deadline.
  - **AWAKE-TIMED.cancel**: Selecting passive cancels a running interval and releases requests before its deadline.
  - **AWAKE-TIMED.restart**: An interval that was running when Awake was disabled goes on with the rest of its time when Awake is enabled, or is passive when that time has passed.

- [ ] **Start after a Windows restart** [ID: AWAKE-RESTART] [ADMIN: NO]
  Select indefinite mode and turn on "Turn off when Windows restarts". Disable and enable Awake, then
  sign out of Windows and in again. Repeat the sign-out with the setting off.
  - **AWAKE-RESTART.off**: After signing in, Settings and runtime are passive.
  - **AWAKE-RESTART.same-session**: Disabling and enabling Awake without signing out keeps indefinite mode.
  - **AWAKE-RESTART.last-mode**: With the setting off, Awake goes on with indefinite mode after signing in.
  - **AWAKE-RESTART.menu**: The tray menu shows whether the setting is on, and changes it.

- [ ] **Expiration date and time** [ID: AWAKE-EXPIRATION] [ADMIN: NO]
  Select expiration mode and use its date/time pickers to commit a future deadline. Check both edited
  values, absence of duration controls, and active system/display behavior. With a short future
  deadline, observe expiry returning to passive without exiting the integrated module. Preserve
  the original timestamp, including offset and precision, during restoration.
  - **AWAKE-EXPIRATION.edit**: Date and time picker commits persist a future deadline and duration controls are hidden.
  - **AWAKE-EXPIRATION.next-day**: An end time that has passed today is taken for tomorrow, and the end date shows that.
  - **AWAKE-EXPIRATION.active**: Future expiration activates system wakefulness and respects the selected display setting.
  - **AWAKE-EXPIRATION.complete**: Actual expiration returns integrated Settings/runtime to passive while Awake remains resident.

- [ ] **Weekly schedule** [ID: AWAKE-SCHEDULE] [ADMIN: NO]
  While Awake is passive, set a schedule that starts in two minutes and ends two minutes later, and
  turn it on. Try a schedule that has begun already, one that ends before it starts, and one without
  today. Select another mode before and during a scheduled time, disable and enable Awake, and edit
  the schedule. On a recoverable fixture, let one begin while the computer sleeps.
  - **AWAKE-SCHEDULE.times**: At its start, Awake switches to expiration mode with the scheduled end, and at that end to passive. A schedule that has begun counts at once, and an end before the start is on the next day.
  - **AWAKE-SCHEDULE.days**: Nothing begins on the days that are not selected. Settings lists the days in the order of the region.
  - **AWAKE-SCHEDULE.next**: While Awake is passive, the tray tooltip and the flyout say when the schedule begins.
  - **AWAKE-SCHEDULE.choice**: A mode that is selected during a scheduled time, also passive, counts until that time is over, even if Awake is disabled and enabled meanwhile. The next one begins as usual.
  - **AWAKE-SCHEDULE.running**: A mode that was selected before goes on when a scheduled time begins. If it ends during that time, the schedule takes over, without the action for "When done".
  - **AWAKE-SCHEDULE.edit**: A change of the schedule counts at once, also for what it has begun. A change of another day leaves what was selected during the scheduled time.
  - **AWAKE-SCHEDULE.sleep**: The schedule does not wake the computer. A scheduled time that has begun meanwhile counts when the computer resumes.

- [ ] **Chosen apps** [ID: AWAKE-APPS] [ADMIN: NO]
  Use a disposable app with a window and a disposable console program. While Awake is passive, add
  one that runs already and one that does not, then start and end both, also two instances of one.
  Select another mode while one of them runs. On a recoverable fixture, repeat with an action for
  "When done".
  - **AWAKE-APPS.edit**: Settings offers the apps that run and takes any other name, with or without its path and extension. Each change counts at once, also for a program that runs already.
  - **AWAKE-APPS.start**: Within a minute after a listed program has started, Awake keeps the computer awake, and the tray tooltip and the flyout name the program.
  - **AWAKE-APPS.end**: When it ends, Awake is passive, unless another listed program or instance still runs.
  - **AWAKE-APPS.choice**: A mode that is selected while a listed program runs, also passive, counts until that program has ended and is started again. Another process of it, such as a new tab of a browser, does not change that.
  - **AWAKE-APPS.done**: The action for "When done" is neither announced nor carried out while a listed program runs, and follows a minute after the last one has ended.

### Notification-area controls

- [ ] **Tray entry paths and live synchronization** [ID: AWAKE-TRAY] [ADMIN: NO]
  Open the menu of the real Awake notification icon by right click. It exposes passive, indefinite,
  interval, expiration and screen controls, and integrated mode has no standalone Exit command. Select
  indefinite, toggle the screen option, then select passive; Settings, persisted values, tray status
  and runtime requests must agree.
  Open the menu with Win+B, the arrow keys and Shift+F10 as well, and close it with Escape.
  Look at it and at its submenus in the light, the dark and a contrast theme of Windows.
  In a default-times fixture, inspect 30 minutes, 1 hour and 2 hours and select each, checking
  the corresponding duration before returning to passive. Open the menu again while an interval runs.
  - **AWAKE-TRAY.right**: Right click opens the real integrated menu with mode/display controls and no standalone Exit.
  - **AWAKE-TRAY.mode**: Tray indefinite and passive selections synchronize Settings, persisted state, tray status and runtime requests.
  - **AWAKE-TRAY.display**: Tray Keep screen on toggles synchronize Settings, persistence, tray status and display requests.
  - **AWAKE-TRAY.badge**: The badge of the tray icon is gold while the screen stays on, with or without an end, and gray while only the PC stays awake.
  - **AWAKE-TRAY.look**: The menu and its submenus have the colors of each theme, round corners on Windows 11, and readable text with an icon for each mode and option.
  - **AWAKE-TRAY.keyboard**: The keyboard opens and controls the same menu, also after a click elsewhere has closed it, and after Escape the icon has the focus again.
  - **AWAKE-TRAY.intervals**: With default tray times, independently select 30 minutes, 1 hour and 2 hours and observe each corresponding persisted duration and active runtime state.
  - **AWAKE-TRAY.until**: The expiration entry offers the next twelve full hours in the time format of Windows; selecting one persists that hour with its date, activates expiration mode and shows both in Settings.
  - **AWAKE-TRAY.settings**: Settings in the integrated menu opens the Awake page of PowerToys Settings.
  - **AWAKE-TRAY.hidden**: Turning off "Show system tray icon" removes the icon at once while the mode and the requests stay; turning it on brings the icon back with the current state.
  - **AWAKE-TRAY.toggle**: With "Turn on or off with a left-click", each left click or double-click switches once between indefinite and passive, and a right click still opens the menu.
  - **AWAKE-TRAY.remaining**: While an interval runs, the first line of the menu shows the time that is left; without an end there is no such line.

- [ ] **Flyout** [ID: AWAKE-FLYOUT] [ADMIN: NO]
  Open the flyout by left click on the real Awake notification icon, in the light, the dark and a contrast theme
  of Windows. Start an interval, toggle the screen option and stop; Settings, persisted values, tray status and
  runtime requests must agree. Then go through its pages with the mouse, and once with Win+B, Enter, Tab, the
  arrow keys, Space and Escape.
  - **AWAKE-FLYOUT.open**: A click opens the flyout next to the icon with the current state; a second click, a click elsewhere and Escape each close it.
  - **AWAKE-FLYOUT.mode**: An interval, indefinite, Start and Stop synchronize Settings, persisted state, tray status and runtime requests, and the flyout stays open.
  - **AWAKE-FLYOUT.options**: Each toggle and "When done" show the persisted setting and change it. The screen options are disabled while Awake is off.
  - **AWAKE-FLYOUT.hints**: While the mouse rests on Start or Stop, the buttons in the footer, "When done" or a toggle, a tooltip in the colors of the theme says what it does.
  - **AWAKE-FLYOUT.time**: While an interval runs, the time that is left counts down each second, also while the computer may sleep on battery power. The time of its end is in the corner above.
  - **AWAKE-FLYOUT.light**: The header is lit while Awake keeps the computer awake, and dark while Awake is off or paused. The light comes and goes softly within 1.5 seconds, or at once if animations are off in Windows. It shrinks with the time that is left; in a contrast theme, a thick line does.
  - **AWAKE-FLYOUT.duration**: The wheels of Custom duration turn by click, mouse wheel, arrow keys and typing, the page shows when it would end, and Start begins exactly that interval.
  - **AWAKE-FLYOUT.time-of-day**: Until a time of day has the wheels of the clock that Windows uses, with AM and PM where it does; Start activates expiration mode with that time, tomorrow when it has passed today.
  - **AWAKE-FLYOUT.app**: While an app runs lists the open apps with their icons; the computer stays awake until the selected one ends, and then Awake is off. Settings shows the mode meanwhile and can turn it off.
  - **AWAKE-FLYOUT.keyboard**: The keyboard reaches every control in the order of the page with a visible focus, and after Escape the icon has the focus again.
  - **AWAKE-FLYOUT.settings**: The gear opens the Awake page of PowerToys Settings, and integrated mode has no standalone Exit.

- [ ] **Turn the screen off right away** [ID: AWAKE-SCREEN-OFF] [ADMIN: NO]
  Choose "Turn off screen now" with the button next to the gear of the flyout and in the tray menu, with and
  without "Keep screen on". Move the mouse to see the screen again.
  - **AWAKE-SCREEN-OFF.now**: The screen goes off a second after the mouse and the keyboard have come to rest, and stays off until the next input. Awake keeps the computer awake meanwhile, and its mode and options are as before.
  - **AWAKE-SCREEN-OFF.disabled**: The button and the entry are disabled while Awake is off or paused.

- [ ] **Activation shortcut** [ID: AWAKE-SHORTCUT] [ADMIN: NO]
  With settings that have no `activationShortcut` yet, press Win+Ctrl+Shift+A while another app has the focus.
  Press Enter in the flyout, then the shortcut again. Repeat it with "Turn on or off with a left-click", with
  and without the tray icon. Change the shortcut, clear it, and reset it at the end.
  - **AWAKE-SHORTCUT.open**: The shortcut opens the flyout above the end of the taskbar, and Enter starts or stops Awake; the shortcut or Escape closes the flyout, and the app has the focus again.
  - **AWAKE-SHORTCUT.toggle**: With "Turn on or off with a left-click", the shortcut switches between indefinite and passive without the flyout; while the tray icon is hidden, it opens the flyout.
  - **AWAKE-SHORTCUT.change**: A new shortcut replaces the old one at once, also from the window that lists shortcut conflicts; after Clear, or while Awake is disabled, no shortcut does anything, and Reset brings Win+Ctrl+Shift+A back.
  - **AWAKE-SHORTCUT.lists**: Home and Shortcut Guide show the shortcut with "Keep your PC awake", and do not list Awake without one. The welcome page of Awake shows it as well.

- [ ] **Custom intervals** [ID: AWAKE-CUSTOM-TRAY] [ADMIN: NO]
  Under "Interval presets" in Settings, add 15 minutes and 1 hour 30 minutes and delete 2 hours.
  Select the first and last entries through the tray. Each starts its own configured duration,
  including the last entry rather than an invalid command. Then delete the intervals one by one.
  Do not seed this fixture through direct JSON edits during installed-artifact UI verification.
  - **AWAKE-CUSTOM-TRAY.edit**: Settings and the tray submenu show the same intervals after each change, shortest first; after the last one is deleted, both show 30 minutes, 1 hour and 2 hours again.
  - **AWAKE-CUSTOM-TRAY.dispatch**: The first and last labels dispatch their own configured duration.
  - **AWAKE-CUSTOM-TRAY.running**: Adding or deleting an interval in Settings does not restart an interval that is running.
  - **AWAKE-CUSTOM-TRAY.palette**: After each change, the PowerToys page of Command Palette and the search on its home page offer the same intervals, and each starts its own configured duration.

- [ ] **Notification icon after OS servicing** [ID: AWAKE-TRAY-RECOVERY] [ADMIN: YES]
  On an authorized disposable post-Windows-update/session-start fixture, enable Awake and verify
  its real notification icon becomes available; disable it and verify removal. A normal tray
  observation is not evidence that the OS-servicing condition was exercised.
  - **AWAKE-TRAY-RECOVERY.servicing**: On an authorized disposable post-OS-update/session-start fixture, the enabled icon appears and is removed on disable.

### Command-line operation

- [ ] **Visible help and parse errors** [ID: AWAKE-CLI-TEXT] [ADMIN: NO]
  In an owned real terminal, run `--help`, `-h` and `-?` independently. Each visibly lists the
  documented options and returns zero without starting a resident instance. Independently run
  `--time-limit -1`, `--pid not-a-pid` and `--expire-at not-a-date`; each visibly explains the
  invalid argument, returns nonzero and leaves no new resident process or power request.
  Redirected output alone does not establish text visibility in a parent console. In Command
  Prompt, run `PowerToys.Awake.exe --help > help.txt` in an owned folder. Repeat `--help`,
  `--time-limit -1` and the redirection with `PowerToys.Awake.CLI` from another folder.
  - **AWAKE-CLI-TEXT.help**: Each of --help, -h and -? visibly displays the version, the build of Awake and the documented options in an owned parent terminal, returns zero and creates no resident instance.
  - **AWAKE-CLI-TEXT.time-error**: --time-limit -1 visibly reports an invalid interval, exits nonzero and leaves no new process/power request.
  - **AWAKE-CLI-TEXT.pid-error**: --pid not-a-pid visibly reports an invalid PID, exits nonzero and leaves no new process/power request.
  - **AWAKE-CLI-TEXT.date-error**: --expire-at not-a-date visibly reports an invalid deadline, exits nonzero and leaves no new process/power request.
  - **AWAKE-CLI-TEXT.file**: --help > help.txt writes the help into the file and nothing into the terminal.
  - **AWAKE-CLI-TEXT.command**: PowerToys.Awake.CLI is found through the PATH, shows the same text before the next prompt or writes it into the file, and returns the same exit codes. Ctrl+C ends it together with Awake.

- [ ] **Standalone modes and precedence** [ID: AWAKE-CLI-MODES] [ADMIN: NO]
  With integrated Awake disabled, launch without arguments: system sleep is inhibited but display
  sleep is not. Separately exercise `--display-on` and `--display-on false`. End each owned session
  using its user-facing Exit/console-close path and verify request release. Run `-t 20 -d` and
  observe actual expiry/exit after the requested interval. Run `--expire-at` with a deadline about
  30 seconds ahead together with `--time-limit 300`; the absolute deadline wins and the process exits.
  Standalone arguments must not overwrite integrated preferences or the Windows power plan.
  - **AWAKE-CLI-MODES.default**: With integrated Awake disabled, no-argument standalone mode requests system-only wakefulness and the owned session's user-facing close releases it.
  - **AWAKE-CLI-MODES.display**: Separate --display-on and --display-on false standalone runs request the corresponding display state and release requests on user-facing close.
  - **AWAKE-CLI-MODES.timed**: -t 20 -d holds system/display requests for the requested interval, then actually exits and releases them.
  - **AWAKE-CLI-MODES.expire**: An approximately 30-second --expire-at deadline takes precedence over --time-limit 300 and actually exits/releases requests at that deadline.
  - **AWAKE-CLI-MODES.isolation**: Standalone arguments leave integrated preferences and active Windows power-plan settings unchanged.

- [ ] **Console window** [ID: AWAKE-CLI-WINDOW] [ADMIN: NO]
  With integrated Awake disabled, run `1h30m` and separately `--until` with a time on the 24-hour clock
  from an owned terminal. The console window shows the mode, the time and the choices of the tray menu.
  Choose another interval and another mode with the arrow keys and Enter, then press Ctrl+C. Run
  `--no-console` as well. Repeat `1h30m` with `PowerToys.Awake.CLI`, and type `45m` and a time of day
  there, each with Enter.
  - **AWAKE-CLI-WINDOW.state**: 1h30m counts down from 1:30:00, and --until shows the given time, tomorrow when it has passed today.
  - **AWAKE-CLI-WINDOW.keys**: The arrow keys and Enter change the mode in the window, the tray icon and the power request alike.
  - **AWAKE-CLI-WINDOW.typed**: While a time is typed, the line shows when Awake would stop, and Enter starts exactly that. Escape clears it.
  - **AWAKE-CLI-WINDOW.close**: Ctrl+C ends Awake, removes its tray icon and releases its requests.
  - **AWAKE-CLI-WINDOW.terminal**: PowerToys.Awake.CLI shows the same in the owned terminal instead of a window; Ctrl+C ends it and brings back the earlier content, the title and the prompt.
  - **AWAKE-CLI-WINDOW.none**: --no-console opens no window and prints the state in the owned terminal; the tray icon is there and its menu has Exit.

- [ ] **Process-bound lifetime** [ID: AWAKE-PID] [ADMIN: NO]
  Bind Awake with `--pid` to an owned finite-lived process and separately use `--use-parent-pid`
  from an owned parent shell. Observe active requests while each target lives and Awake's own
  exit/request release after that target exits; do not terminate Awake to simulate the outcome.
  Run `--use-parent-pid --time-limit 20` as well and keep the parent shell open. Repeat
  `--use-parent-pid` with `PowerToys.Awake.CLI`, started in the background by an owned script.
  - **AWAKE-PID.explicit**: --pid keeps Awake active while an owned target lives and Awake exits/releases requests after that target exits naturally.
  - **AWAKE-PID.parent**: --use-parent-pid keeps Awake active while its owned parent lives and Awake exits/releases requests after the parent exits.
  - **AWAKE-PID.command**: PowerToys.Awake.CLI --use-parent-pid binds Awake to the script; Awake and the command end when the script does.
  - **AWAKE-PID.time**: With --time-limit 20 as well, Awake exits/releases requests when the time is up, although its parent still lives.

- [ ] **Changing the running Awake from a terminal** [ID: AWAKE-CLI-CHANGE] [ADMIN: NO]
  With integrated Awake enabled, run `2h --display-on`, `--until` with a later time, `off` and
  `--pid` with an owned process from an owned terminal. Repeat the first three with a standalone Awake.
  - **AWAKE-CLI-CHANGE.integrated**: 2h --display-on and --until each print the new state, return exit code 0, and change Settings, the persisted values, the tray icon and the power requests.
  - **AWAKE-CLI-CHANGE.standalone**: A standalone Awake takes over the same arguments, and its console window shows the new mode.
  - **AWAKE-CLI-CHANGE.off**: off turns either Awake off without ending it; when none is running, it prints Off and returns exit code 0.
  - **AWAKE-CLI-CHANGE.elevated**: From a terminal without administrator rights, the same works for the Awake of a PowerToys that runs as administrator.
  - **AWAKE-CLI-CHANGE.bound**: --pid is rejected with a message and a non-zero exit code while another Awake is running, and changes nothing.

- [ ] **State of Awake in a terminal** [ID: AWAKE-CLI-STATUS] [ADMIN: NO]
  From an owned terminal, run `status` while integrated Awake runs an interval, while it is passive,
  and after it was disabled. Repeat the first one without administrator rights while PowerToys has them.
  - **AWAKE-CLI-STATUS.active**: It prints the time that is left and the screen setting, and the exit code is 0.
  - **AWAKE-CLI-STATUS.passive**: It prints Off, and the exit code is 1.
  - **AWAKE-CLI-STATUS.absent**: It prints Off, the exit code is 1, and no Awake process stays behind.
  - **AWAKE-CLI-STATUS.elevated**: Without administrator rights, it shows the state of an Awake that has them.

- [ ] **Configuration-bound CLI** [ID: AWAKE-CLI-CONFIG] [ADMIN: NO]
  With the integrated instance disabled and a preserved existing configuration, launch
  `--use-pt-config --display-on --time-limit 1`. Saved mode/display values take precedence over
  conflicting standalone arguments. Establish an owned exit path before launch and restore original
  enablement/preferences using the profile's state-dependent restoration order.
  - **AWAKE-CLI-CONFIG.precedence**: With integrated instance disabled, --use-pt-config overrides conflicting --display-on and --time-limit 1 arguments with saved mode/display preferences.

### Session and power transitions

- [ ] **Lock-state behavior** [ID: AWAKE-LOCK] [ADMIN: NO]
  On a recoverable dedicated session, test startup while already locked, then unlocked-to-locked
  and locked-to-unlocked transitions with keep-screen-on selected. Locked state releases Awake's
  display request while retaining its active system request; unlock reapplies the configured
  display request. Observe each condition independently without confusing an RDP disconnect
  with a workstation lock. Requires a build containing the lock-state change.
  - **AWAKE-LOCK.start**: On a recoverable dedicated session and build containing the lock change, startup while locked suppresses display but retains active system request.
  - **AWAKE-LOCK.lock**: Actual workstation lock removes the configured display request but retains active system request.
  - **AWAKE-LOCK.unlock**: Actual unlock restores the configured active system/display requests.

- [ ] **What happens when the time is up** [ID: AWAKE-END] [ADMIN: NO]
  On a dedicated recoverable fixture, choose each action for "When done" and run a
  two-minute interval. Select the notification that appears one minute before the end of another
  interval. Then let an interval end while the computer sleeps, and another one while Awake is
  disabled.
  - **AWAKE-END.action**: Sign out, Sleep, Shut down and Restart each happen once the interval is over, after Awake has saved the passive mode; an app with unsaved changes can still stop them.
  - **AWAKE-END.announced**: While an interval runs, the tooltip and the first line of the tray menu name the chosen action after the time that is left.
  - **AWAKE-END.notification**: One minute before the end, a notification names the chosen action, also with the tray icon hidden. Selecting it turns Awake off, and no action runs.
  - **AWAKE-END.menu**: "When done" in the tray menu marks the chosen action, and changes it.
  - **AWAKE-END.app**: When the app that was chosen in the flyout closes, the notification appears at once, and the action runs a minute later. After a restart of Windows in that minute, Awake is off and no action runs.
  - **AWAKE-END.missed**: An end that passes while the computer sleeps or Awake is disabled leaves Awake passive and runs no action.

- [ ] **Resume, power source and API failure** [ID: AWAKE-POWER] [ADMIN: NO]
  In a dedicated recoverable fixture, resume from actual sleep and separately transition AC to
  battery and back: active Awake state is reapplied and Settings remains functional. With authorized
  failure instrumentation, make PowerSetRequest fail: verify an error and passive/tray
  fallback rather than silently advertising an effective request. Do not modify the installed
  artifact or synthesize a broadcast as a substitute for real resume/power-source coverage.
  - **AWAKE-POWER.resume**: On a dedicated recoverable fixture, real sleep/resume reapplies active requests and Settings remains functional.
  - **AWAKE-POWER.source**: On suitable hardware, both actual AC-to-battery and battery-to-AC transitions reapply active requests.
  - **AWAKE-POWER.battery**: On suitable hardware with "Allow sleep on battery power" on, in Settings or in the tray menu, unplugging releases the requests and shows the disabled icon with "sleep allowed on battery power" in its tooltip; plugging in brings the requests, the icon and the rest of a running interval back.
  - **AWAKE-POWER.lid**: On a laptop with "Keep awake when the lid is closed" on, in Settings, in the tray menu or in the flyout, closing the lid while Awake is on leaves the computer running, also after another power plan was chosen. The original lid actions are back in the power plan when Awake is off, pauses or has exited, and after its process was ended and started again.
  - **AWAKE-POWER.lid-battery**: With "Allow sleep on battery power" on as well, a computer that is unplugged with its lid closed does at once what its power plan says for that.
  - **AWAKE-POWER.lid-warning**: With that option on and "Allow sleep on battery power" off, Settings warns below the option, and the flyout does in its footer, in yellow while Awake is on. Turning the option on in the tray menu shows a notification that opens the Settings page when it is selected. Without the option, or with sleep allowed, none of the warnings is there.
  - **AWAKE-POWER.failure**: With authorized failure instrumentation, PowerSetRequest failure logs an error and returns to passive/tray fallback.

### Integrations and diagnostics

- [ ] **Shared Settings state preservation** [ID: AWAKE-SHARED] [ADMIN: NO]
  Check for updates through Settings with Awake enabled and separately disabled, retaining each
  state and other module enablement values. Do not install an offered update. On a separately
  authorized disposable missing-module/shutdown fixture, verify a disabled Awake choice survives
  unavailable-module persistence and shutdown/restart; do not remove installed files or restart
  the shared machine for this condition.
  - **AWAKE-SHARED.update**: Check for updates with Awake enabled and separately disabled preserves that choice and every other module enabled value; no update installation.
  - **AWAKE-SHARED.unavailable**: On an authorized disposable missing-module/shutdown fixture, a disabled Awake choice survives unavailable-module persistence and shutdown/restart.

- [ ] **Policy control** [ID: AWAKE-POLICY] [ADMIN: YES]
  With authorized policy control, force Awake disabled: Settings cannot enable it and standalone
  activation is rejected, but `--help` remains visible and succeeds. Restore the exact policy.
  - **AWAKE-DIAGNOSTICS.policy**: With authorized disabled-policy fixture, Settings and standalone activation are blocked while visible --help succeeds; restore the original policy.

- [ ] **Policies for single features** [ID: AWAKE-POLICY-FEATURES] [ADMIN: YES]
  With authorized policy control, set `AllowAwakeIndefiniteMode` and then `AllowAwakeKeepScreenOn`
  to 0 while Awake keeps the computer and the screen awake indefinitely. Restart PowerToys after
  each change, also after restoring the exact policies.
  - **AWAKE-POLICY-FEATURES.indefinite**: Awake is passive; indefinite, app mode and the list of apps are unavailable in Settings, the tray menu, the flyout and Command Palette, and `Start` begins the first interval.
  - **AWAKE-POLICY-FEATURES.screen**: "Keep screen on" is off and unavailable in Settings, the tray menu and the flyout, and Awake makes no display request.
  - **AWAKE-POLICY-FEATURES.cli**: Without a duration or an end time, the standalone command explains that one is needed, and exits with 1.
  - **AWAKE-POLICY-FEATURES.notice**: Settings says above the mode that the organization manages some settings, and nothing after the restoration.
