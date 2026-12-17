# Shortcut Guide - Taskbar slot discovery and Win+N routing

`scripts\pt-shortcut-guide-taskbar.ps1` discovers live primary-taskbar app slots (1..10) and
sends guarded `Win+N` routing (`1..9`, or `0` for slot 10) to an owned window at its naturally
assigned slot — **no taskbar dragging, no pin/unpin, no Taskband registry writes, and no Explorer
restart**. Read [observation rules](../shortcut-guide.md#observation-rules) and
[fixtures and restoration](../shortcut-guide.md#fixtures-and-restoration).

## Public APIs

| API | Contract |
|---|---|
| `Get-PtTaskbarSlots` | Direct read-only UIA observation of primary single-row horizontal taskbar slots (`Slot`, `KeyCode`, `AutomationId`, `AppId`, physical bounds/centers). Rejects secondary/vertical/multi-row/overlapping taskbars. |
| `Find-PtTaskbarSlot -AppIdPattern <regex> [-Slots <snapshot>]` | Resolves the single matching routable slot (`1..10`) for an owned app's `AppId`; throws on 0 matches, ambiguity, or slot > 10. |
| `Invoke-PtTaskbarSlot -Slot <1..10> -TargetIdentity <identity> [-ExpectedAppId <id>] [-WhileWindowsHeld] [-WindowsKey 0x5B\|0x5C] [-AllowedForegroundTarget <identity>] [-TimeoutSeconds 4]` | Sends only slot `N`'s digit when `-WhileWindowsHeld` is set; rejects already-foreground target, held modifiers/buttons, or foreign foreground. Returns observed facts, **not a product PASS**. |

## Setup and held Win+N

1. Open an owned target window (e.g., `New-PtNotepadFixture` or a disposable owned app) and choose
   a separate stable foreground window so the routing target is **not** already foreground.
2. Call `$slots = Get-PtTaskbarSlots` (require ≥ 3 distinct app slots) and resolve your owned
   target's natural slot `$slot = Find-PtTaskbarSlot -Slots $slots -AppIdPattern <pattern>`.
   Never drag taskbar icons or touch foreign apps.
3. Inside `Invoke-PtShortcutGuideHold -Mode Indicators`:

```powershell
Invoke-PtTaskbarSlot -Slot $slot.Slot -TargetIdentity $ownedIdentity `
    -ExpectedAppId $slot.AppId -WhileWindowsHeld -WindowsKey $windowsKey `
    -AllowedForegroundTarget $session.GuideTarget
```

Observe the exact target HWND foreground, Windows still held, indicator content visible,
and Start absent after releasing the digit, then release Windows and observe hidden indicators
and Start absence. Keep the pointer off the taskbar so hover thumbnails do not interfere.
If routing succeeds while Windows is held but the SG host is already hidden, retain that as a
product retention failure rather than a setup blocker.

## Restore and acceptance

In `finally`, release owned input, dismiss owned SG surfaces, and close only your owned fixture
window (e.g., `Remove-PtNotepadFixture`). Compare `Get-PtShortcutGuideTaskbarSnapshot` against
the baseline to confirm taskbar order and pins remained untouched.

Offline contract test: `pwsh -NoProfile -File "$skill\scripts\tests\Test-PtTaskbarFixture.ps1" -Workspace <new-folder>`.
Live desktop check: `Test-PtShortcutGuideTaskbarFlow.ps1`.
