# Read-only UI observations

`scripts/pt-uia.ps1` (`Get-PtUiObservation`) separates observed UIA values from unavailable observations.
It does not activate, focus, scroll, expand, set values, retry, restart applications, or
assign product verdicts.

## Read one semantic property

```powershell
$identity = Get-PtWindowIdentity -Hwnd $hwnd
$observation = Get-PtUiObservation -Target $identity `
    -AutomationId TextBox -ControlType Edit `
    -WithinAutomationId ShortcutGuide_SearchBox -Property Text
```

`Target` is the complete HWND/PID/process-start/class identity, verified before and after
the read. Supply an exact `-AutomationId` or `-Name` plus `-ControlType` (and
`-WithinAutomationId` when needed); omit both selectors to observe the target window itself.
Duplicate exposures of the same runtime ID are deduplicated; distinct matching identities fail.

| Property | Observation channel |
|---|---|
| `Text` | `ValuePattern.Value`, otherwise `TextPattern.DocumentRange`; never `Name`, `HelpText`, or placeholder |
| `Name`, `HelpText` | The explicitly requested UIA property |
| `IsEnabled`, `HasKeyboardFocus`, `IsOffscreen` | UIA Boolean property with default substitution disabled |
| `IsSelected` | `SelectionItemPattern.IsSelected` (not inferred from caption/color) |
| `ToggleState` | `TogglePattern.ToggleState` (`'Off'`, `'On'`, or `'Indeterminate'`; never inferred from caption/color) |
| `RangeValue` | `RangeValuePattern.Value`, only when supported |
| `BoundingRectangle` | UIA geometry in physical-DPI context; zero dimensions and empty rectangle remain distinct |
| `LiveSetting` | Native UIA property `30135` (`ignoreDefaultValue=true`); numeric `0/1/2`, not a speech observation |

Successful results return `Status=Observed`, typed `Value`, `Source`, target/runtime identity,
selector, and timestamp (`""`, `false`, and `0` can be genuine values). `IsOffscreen` is
accompanying metadata (`IsOffscreenObserved=false` / `null` when unsupported).

Failures throw `PtUiObservation.<status>` with `Exception.Data['UiObservation']`
(`Classification=BLK-INFRASTRUCTURE`) and never degrade to null/empty defaults:

| Status | Meaning |
|---|---|
| `Missing` | Required control/container did not resolve |
| `Ambiguous` | Multiple distinct runtime identities matched |
| `Unsupported` | Pattern/property not exposed, or text is protected / non-password state unverified |
| `Stale` | Target process/window or resolved element became invalid |
| `ReadError` | Provider/interop failure, invalid type/geometry, oversized value (`-MaxTextLength` default 16,384), or malformed target |

UIA calls are synchronous; password content is never read and text whitespace is not normalized.
Live reads record automatically inside an active attempt. Store concise facts in `Actual` and
full objects in `-Detail` or a registered artifact.
