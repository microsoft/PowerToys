# Quick Accent - module verification profile

## Module facts

| Fact | Value |
|---|---|
| Identity | **Quick Accent**, key `QuickAccent`; source `src\modules\poweraccent`. |
| Runtime | `<install>\WinUI3Apps\PowerToys.PowerAccent.exe`; resident while enabled. Toolbar title `Quick Accent`; a surviving HWND can be DWM-cloaked. Refresh identity after lifecycle changes. |
| Storage | `%LOCALAPPDATA%\Microsoft\PowerToys\QuickAccent\settings.json` and `UsageInfo.json`; general enablement is `enabled.QuickAccent`. |
| Usage side effects | Opening a list with frequency sorting off can clear history; shutdown can save it. Preserve bytes/existence before the first gesture. |
| Activation | Held letter plus Left/Right/Space, or press-and-hold. No named show event substitutes for this sequence. |

Use the [checklist](../release-checklist/quick-accent.md) and [inventory](../assertion-inventories/quick-accent.json).

## Entry paths

Capture [baselines](../quick-accent-fixtures.md) first; verify the owned editor's foreground/focus.

| Intent | Entry / destination |
|---|---|
| Configure | Expand `InputOutputNavItem`, invoke `QuickAccentNavItem`, not `PowerAccentNavItem`. |
| Trigger-key activation | Select a permitted trigger mode; hold letter, tap trigger, observe, release. |
| Press-and-hold | Select hold mode; hold letter alone. Pre-threshold trigger cancels; post-threshold input navigates. |
| Select sets | Expand Character sets; invoke Manage character sets once. Changes are drafts until Save. |
| Browse guide | Activate `ReferenceGuideCard`; resolve the new Settings-owned window. Copy requires clipboard preservation. |

Do not substitute a standalone worker for Runner ownership.

## UI state-transition map

Settings and runtime are independent. **Enabled** means Resident, Pending or Toolbar.

| Current state | Trigger / condition | Next state | State landmarks |
|---|---|---|---|
| Disabled | Settings enable | Resident | Current module PID; toolbar can be cloaked |
| Resident | Allowed trigger with held letter | Pending | Editor foreground; toolbar hidden |
| Resident | Mapped letter down in hold mode | Pending | Editor focused; no legacy trigger |
| Pending | Display delay elapses | Toolbar | Uncloaked host; `QuickAccentCharacterList` |
| Pending | Owner released before threshold | Resident | Hidden toolbar, surviving process |
| Pending | Hold-mode early trigger/different letter | Resident | Pending display canceled |
| Pending | Foreground leaves owner HWND | Resident | New foreground, no toolbar |
| Toolbar | Space/arrows/Shift+Space | Toolbar | Same list and current selection peer |
| Toolbar | Owner release | Resident | Toolbar cloaked, editor foreground |
| Toolbar | Foreground leaves owner HWND | Resident | Toolbar cloaked, new foreground |
| Enabled | Settings disable | Disabled | Recorded module PID exits |
| Settings page | Manage character sets; no prior modal | Set draft | Search, selectable list, Save/Cancel |
| Set draft | Filter or selection | Set draft | Current query and realized rows |
| Set draft | Save with selection | Settings page | Draft disappears |
| Set draft | Cancel | Settings page | Draft disappears |
| Settings page | Reference guide card | Guide | Separate window, SearchBox/LanguagesListView |
| Guide | Search/clear | Guide | Realized groups or empty-state landmark |
| Guide | Owned Close/back | Settings page | Main surface returns |

## Control locator and interaction index

The first column identifies the control for a human; English names below are localized
examples, not locale-independent selectors. Inspect the exact HWND with `Invoke-PtWinApp`
and match the current UIA type, Name, AutomationId and supported pattern. `>` describes a
scoped search, not executable CSS or a guaranteed direct-child relationship; require a
unique match and re-resolve after transitions.

**Settings window (Quick Accent page & Manage character sets dialog).** Start on the Quick
Accent Settings page (`QuickAccentNavItem`). Expand sections as needed before locating
child controls; changes inside the character-sets dialog remain drafts until Save.

| Control (English label / purpose) | Scoped UIA locator | Interaction / commit behavior |
|---|---|---|
| Quick Accent - enable switch | Quick Accent page > `Toggle_QuickAccent` (`Button` supporting TogglePattern). | Use the shared Resident lifecycle helper with the actual worker path and PID. |
| Activation key | Expanded Activation key section > local `ComboBox` named Activation key (not the section Button). | Use `Select-PtComboBoxItem` with the exact HWND and observed option name. |
| Input delay / Hold duration | Current activation mode > labeled `Spinner` > child `Edit` `InputBox`. | Set via RangeValue or edit/focus commit; rediscover after changing activation mode. |
| Do not activate when Game Mode is on | Activation section > `CheckBox` matching the localized label. | Toggle/read; actual game eligibility is observed independently. |
| Manage character sets | Character sets section > Manage character sets `Button`. | Use `Invoke-PtQuickAccentCharacterDialog` with owned draft lifetime only. |
| Search character sets | Owned set draft dialog > `CharacterSetsSearchBox` / `Edit` `TextBox`. | Use physical text input (`SetValue` can bypass `UserInput`); read query and filtered rows. |
| Select character set | Owned set draft dialog > `AvailableCharacterSetsList` > named descendant's owning `ListItem`. | Realize row, then use `AddToSelection` / `RemoveFromSelection` (`Select` can clear other sets). |
| Select all visible character sets | Owned set draft dialog > `SelectAllCharacterSetsCheckBox`. | Tri-state Toggle/Invoke; applies to currently filtered rows only. |
| Character sets draft - Save / Cancel | Owned set draft dialog > `Buttons` `PrimaryButton` / `CloseButton`. | Invoke once and observe modal closure. |
| Toolbar position / description / sorting / initial selection | Matching Quick Accent section > Toolbar position `ComboBox`; labeled description, usage-frequency and initial-selection toggles. | Select/toggle the requested preference, then observe an actual gesture. |
| Excluded apps | `Group` `AutomationId=QuickAccentExcludedApps` > child `Button` (`ExpandCollapsePattern`) > descendant `Edit` (empty `AutomationId`; UIA `Name` is placeholder text such as `Example: Teams.exe`). | Expand the child `Button`, locate the single descendant `Edit` inside `QuickAccentExcludedApps` (do not match by `Name` or offscreen rect height), scroll into view, SetValue + focus commit; retain all unrelated lines. |

**Owned editor & Quick Accent toolbar.** Keep the owned text editor foregrounded during
held-letter activation and toolbar navigation.

| Control (English label / purpose) | Scoped UIA locator | Interaction / commit behavior |
|---|---|---|
| Held-letter activation gesture | Owned foreground editor HWND > physical VK. | Use `Invoke-PtQuickAccentGesture` and perform observations inside the shared held-key callback lifetime. |
| Quick Accent toolbar character list | Uncloaked toolbar while owner editor is foreground > `QuickAccentCharacterList` `ListItems`. | Send physical arrows or Space (Shift+Space reverses); read the selected peer and inspect pixels. |

**Reference guide window.** Register the newly opened secondary window as owned and
preserve clipboard contents before copying characters.

| Control (English label / purpose) | Scoped UIA locator | Interaction / commit behavior |
|---|---|---|
| Open Reference guide | Quick Accent page > Character sets section > `ReferenceGuideCard`. | Invoke or use a guarded fresh-bounds click; register the new secondary window. |
| Filter / browse Reference guide | Reference guide HWND > `SearchBox` / `TextBox`; `LanguagesListView`. | SetValue and read binding; scroll and rediscover virtualized rows. |
| Character tooltip (hover) | Reference guide HWND > set/key row > character `Button` matched by Unicode name. | Hover and observe the fresh associated tooltip and pixels, not just Name. |
| Copy character | Reference guide HWND > character `Button` (clipboard preserved). | Use `Invoke-PtClipboardWrite` with the actual Settings writer for one completed copy. |
| Close Reference guide | Owned secondary Reference guide window > Close/back control or WindowPattern. | Apply shared ownership checks and preserve borrowed sibling windows. |

## How to observe the results

- Under `properties`, `activation_key`, `do_not_activate_on_game_mode`, `show_description`,
  `sort_by_usage_frequency`, `start_selection_from_the_left` are scalars; `toolbar_position`,
  `input_time_ms`, `hold_duration_ms`, `selected_lang`, `excluded_apps` use `.value`.
- Read exact inserted Unicode from the same editor that received input, without clipboard.
  Keep Notepad's IME/layout condition distinct from an owned Latin fixture.
- Combine identity, DWM cloak, list structure and owner foreground. Selection is not painted
  highlight evidence; first-frame claims need timestamped captures.
- The toolbar HWND includes transparent outer shadow padding around the rounded pill; sample
  theme/highlight pixels inside `QuickAccentCharacterList` physical bounds or review the captured
  PNG directly rather than near the outer window rectangle.
- The guide filters sets containing the query and retains their other mappings. Selected sets
  come first; remaining language/special groups sort within each group. Dotted circles are display
  aids, not copied characters. Scroll all realized headings and compare against the available-set
  catalog, not one viewport.

## Troubleshooting

| Symptom / condition | Diagnose / recover | Interpretation boundary |
|---|---|---|
| No visible toolbar | Check mode, sets, owner focus/token, held input and cloak | Process/input success is not activation. |
| Unexpected Notepad Space text | Record IME/layout; separately compare owned Latin input | Do not substitute fixture results. |
| Search does not filter | Verify physical UserInput in the draft | Guide binding differs; SetValue alone is insufficient. |
| Missing set/heading | Filter/scroll, rediscover, compare pixels | Virtualization is not absence. |
| Draft survives error | Cancel only the same owned draft | No duplicate ContentDialog or unowned replacement close. |
| HWND/process disappears | Stop dependent input; retain identity/logs/crash events | Last input is not root-cause proof; no restart loop. |
| Guide retains other mappings | Inspect matching sets | Filtering is set-level. |
| Main hides with guide | Track both Settings windows | Hidden is not exited. |
| Cleanup differs | Retain originals and attributed post-state | No rebaseline, defaults or arbitrary tolerance. |

## Fixtures and restoration

### Resource inventory

| Resource | When needed | Ownership & baseline | Cleanup / restore | Verification |
|---|---|---|---|---|
| Text fixtures | Entry/focus/exclusion | Shared Notepad tab or tracked two-window Latin host | Owned tab/form close; verify host exit | Unrelated windows preserved |
| Settings/usage files | Before first gesture | Private bytes/existence and known post-state | Shared guarded rollback after worker exit | Exact after final startup |
| Settings/guide | Navigation/configuration | Shared snapshot; separate borrowed/owned identities | Restore main; close owned draft/guide | Supported page/placement/scroll |
| Clipboard | Guide copy | Shared keeper; history considered separately | Restore before provider exit | Supported formats/payloads preserved |
| Desktop/input/recorder | Input/capture | Original desktop; owned keys/process | Pointer before final owned close/high-IL foreground | Final readback; owned absence |

### Helper boundaries

The [fixture guide](../quick-accent-fixtures.md) owns API wiring. `pt-quick-accent.ps1` only
composes held input and draft lifetime; preservation and recording remain shared.

### Restoration order

1. Release input/capture, cancel owned drafts; restore clipboard before guide/provider exit.
2. Reverse settings through UI; disable Quick Accent through shared lifecycle and observe exit.
   Navigate away from its cached page before exact file rollback.
3. Roll back owned files against known post-state; restore enablement and compare after startup.
4. Restore Settings snapshot, pointer before final owned-window closure, then foreground.
   No gesture/write/startup follows final usage restoration.

### Restoration verification

Compare settings/usage bytes/existence, enabled/runtime state, unrelated General fields,
supported UI, desktop and owned absence. Keep the original baseline, conflicts and normal logs.
