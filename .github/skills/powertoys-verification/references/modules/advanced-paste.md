# Advanced Paste — module verification profile

## Module facts

| Fact | Value |
|---|---|
| Module / source | `AdvancedPaste`; `src\modules\AdvancedPaste\` |
| Runtime / UI | `<install>\WinUI3Apps\PowerToys.AdvancedPaste.exe`; WinUI 3 (`WinUIDesktopWin32WindowClass`, title `Advanced Paste`) |
| Configuration | `%LOCALAPPDATA%\Microsoft\PowerToys\AdvancedPaste\settings.json`; root `settings.json`: `enabled.AdvancedPaste` |
| Default shortcuts | UI: `Win+Shift+V` (`advanced-paste-ui-hotkey`); Paste as plain text: `Win+Ctrl+Alt+V` (`paste-as-plain-hotkey`); Single Line/Markdown/JSON direct shortcuts configurable (`paste-as-single-line-hotkey`, `paste-as-markdown-hotkey`, `paste-as-json-hotkey`) |
| Named event | `Local\PowerToys_AdvancedPaste_ShowUI` (catalog `AdvancedPaste.ShowUI`); downstream UI activation only |
| Settings keys | `IsAIEnabled`, `ShowAIPaste`, `ShowCustomPreview`, `AutoCopySelectionForCustomActionHotkey`, `CloseAfterLosingFocus`, `EnableClipboardPreview`, `additional-actions`, `custom-actions`, `PasteAIConfiguration` |

Use the [checklist](../release-checklist/advanced-paste.md) for scenario expectations.
Source-derived Settings/UI identifiers below must be confirmed against the installed UIA tree.

## Entry paths

Declare the [clipboard policy](../guides/clipboard-guard.md). Preserve the history preference, module settings, shortcuts and
borrowed Settings state using [Fixtures and restoration](#fixtures-and-restoration) before
activation. Re-copy fresh synthetic source before each independent conversion test.

| Intent | Entry / destination |
|---|---|
| Settings | Snapshot main Settings; expand parent group if needed and select `AdvancedPasteNavItem`. Use the real enable switch and [module lifecycle](../guides/module-lifecycle.md); do not edit root `settings.json` and restart all PowerToys. |
| Downstream UI activation | `Invoke-PtSharedEvent -Name 'AdvancedPaste.ShowUI'` -> **Advanced Paste window**. Does not prove keyboard shortcut binding. |
| Physical UI / direct shortcut | Foreground an owned rich-text or plain-text editor, then send the configured UI (`Win+Shift+V`), plain-text, Single Line, Markdown, JSON or custom-action chord via `Send-PtChord`. |
| In-window accelerator | With **Advanced Paste window** foregrounded, use the displayed numbers. For plain-text XML or CSV, send `Ctrl+1` (plain text), `Ctrl+2` (Single Line), `Ctrl+3` (Markdown), `Ctrl+4` (JSON) or the displayed `Ctrl+<N>` custom-action chord. |

## UI state-transition map

The Settings window and Advanced Paste overlay are independent. Because Paste actions paste
into the **previously focused** window, track both the target editor HWND and the Advanced Paste
HWND. Observe arrival before continuing.

| Current state | Trigger / condition | Next state | State landmarks |
|---|---|---|---|
| Disabled | Enable through Settings | Enabled, hidden | Module switch on; direct shortcuts and UI event active |
| Enabled, hidden | UI shortcut or `AdvancedPaste.ShowUI` | Paste window | Visible `WinUIDesktopWin32WindowClass` (`Advanced Paste`) with `PasteOptionsListView` |
| Enabled, hidden | Direct paste-as-plain / Single Line / Markdown / JSON / custom-action shortcut | Enabled, hidden | No menu required; target editor receives transformed paste (or error/no-op if clipboard locked) |
| Paste window | Invoke paste format (`PasteOptionsListView` / `CustomActionsListView`) or `Ctrl+1..9` | Enabled, hidden | Paste window closes; previously focused owned editor receives transformed content |
| Paste window | Invoke `ClipboardHistoryButton` (Windows history enabled) | Clipboard history flyout | Flyout `ItemsView` showing history `ItemContainer` rows and row `MoreOptionsButton` |
| Clipboard history flyout | Invoke history item | Paste window | Flyout closes; selected item becomes current clipboard preview and moves to top of Win+V |
| Clipboard history flyout | Row `MoreOptionsButton` -> Delete | Clipboard history flyout | Entry removed from flyout and Win+V |
| Clipboard history flyout | Dismiss (`Escape` or outside click) | Paste window | Flyout closes; main Paste window remains |
| Paste window | Submit prompt in `InputTxtBox` with `ShowCustomPreview` on and AI provider ready | AI preview flyout | `PreviewFlyout` / `PreviewGrid` showing result text, Regenerate and `PreviewPasteBtn` |
| AI preview flyout | Regenerate | AI preview flyout | Fresh response generated; navigation/index updates when multiple responses exist |
| AI preview flyout | `PreviewPasteBtn` | Enabled, hidden | Flyout and Paste window close; selected preview pasted into owned target |
| Paste window | Submit prompt with `ShowCustomPreview` off and AI provider ready | Enabled, hidden | Result pasted directly without preview flyout |
| Paste window | `Escape` or focus loss (when `CloseAfterLosingFocus` is enabled) | Enabled, hidden | Paste window hidden |
| Any enabled state | Disable through Settings | Disabled | Hotkeys do not open Advanced Paste or spawn its process |
| Settings page | Add / Edit AI provider or Custom action | Settings modal | `PasteAIProviderConfigurationDialog` or `CustomActionDialog` with Primary/Cancel buttons |
| Settings modal | Primary (Save) or Cancel | Settings page | Modal closes; persisted provider/action list updated on Save only |

## Control locator and interaction index

The first column identifies the control for a human; English labels are localization hints,
not locale-independent selectors. Inspect the exact Settings or Advanced Paste HWND with
`Invoke-PtWinApp`, matching current UIA type, Name, AutomationId and supported pattern.
Named XAML controls below are source anchors to verify in the live tree; `x:Uid` is a
resource key, not an AutomationId. `>` describes a scoped search, not executable CSS or a
guaranteed direct-child relationship; require a unique match and re-resolve dynamic slugs
after transitions.

**Settings window (Advanced Paste page & modals).** Start on `AdvancedPasteNavItem`.
Dependent controls require module enablement; expand **Paste with AI** or **Custom actions**
before locating nested cards.

| Control (English label / purpose) | Scoped UIA locator | Interaction / commit behavior |
|---|---|---|
| Advanced Paste navigation item | Settings rail > `AutomationId=AdvancedPasteNavItem`. | Reveal and Select; confirm the Advanced Paste page content before acting. |
| Advanced Paste - enable switch | Enable card (`AdvancedPasteEnableToggleControlHeaderText`) > `ToggleSwitch`. | Toggle through the [module lifecycle](../guides/module-lifecycle.md) flow; verify hotkeys become inert when disabled. |
| Paste with AI - enable switch | AI expander (`AdvancedPasteEnableAISettingsCard`) > `ToggleSwitch` `AdvancedPaste_EnableAIToggle`. | Toggle AI service availability (`IsAIEnabled`); observe `InputTxtBox` enabled state separately from section visibility. |
| Add / manage AI provider | Expanded `AdvancedPasteEnableAISettingsCard` > Add model `Button` (`AddProviderMenuFlyout`); provider row More options `Button` > Set as default / Edit / Remove `MenuItems`. | Open menu to add or edit a provider; in `PasteAIProviderConfigurationDialog`, fill `PasteAIModelNameTextBox`, `PasteAIEndpointUrlTextBox`, `PasteAIApiKeyPasswordBox` and invoke Primary. Never log credentials. |
| Activation & direct-paste shortcuts | Cards `AdvancedPasteUIShortcut`, `PasteAsPlainTextShortcut`, `PasteAsSingleLineShortcut`, `PasteAsMarkdownShortcut`, `PasteAsJsonShortcut` > scoped `ShortcutControl` `EditButton`. | Use the [shortcut recorder](../guides/shortcut-recorder.md) for Save/Cancel and restoration; exercise physical chords separately. |
| Behavior checkboxes | Expanded `AdvancedPasteUIShortcut` > cards `AdvancedPasteEnableClipboardPreview`, `AdvancedPasteAutoCopySelectionCustomAction`, `AdvancedPasteClipboardHistoryEnabledSettingsCard`, `AdvancedPasteCloseAfterLosingFocus`, `AdvancedPasteShowCustomPreviewSettingsCard`, `AdvancedPasteShowAIPasteSettingsCard` > local `CheckBox`. | Read and toggle only the requested preference. Keep `ShowAIPaste` (section visibility) distinct from `IsAIEnabled` (AI service availability). |
| Custom actions - Add / toggle / reorder / edit | `AdvancedPasteUIActions` expander > Add custom action `Button`; row `ShortcutControl`, `ToggleSwitch`, More options `Button` (Move up / Move down / Remove); clickable card opens `CustomActionDialog`. | Fill Name, Description, Prompt, optional `CustomActionProviderComboBox` and Primary in `CustomActionDialog`. For clickable SettingsCards without InvokePattern, focus the card and send Enter or click its body. |

**Advanced Paste window, Clipboard history flyout & AI preview flyout.** Focus the owned
target editor before opening Advanced Paste so paste actions deliver back to that target.

| Control (English label / purpose) | Scoped UIA locator | Interaction / commit behavior |
|---|---|---|
| Paste format list items | Paste window > `PasteOptionsListView` / `CustomActionsListView` > `ListItems` matched by current accessible Name (e.g. `Paste as single line`; volatile slugs such as `itm-pasteasplaintex-*`, `itm-pasteasmarkdown-*`, `itm-pasteasjson*`). | Invoke the exact item (or send `Ctrl+1..9` when testing keyboard shortcuts). Observe paste delivery in the previously focused target editor. |
| Clipboard history button & flyout | Paste window header > Clipboard history `Button` (collapsed when Windows clipboard history is off) > flyout `ItemsView` > history `ItemContainer` rows (`AutomationProperties.Name` = item description) and `ClipboardHistoryItemMoreOptionsButton` > Delete `MenuItem`. | Invoke the button to open the flyout; invoke a row to select/promote it or open its `MoreOptionsButton` to delete. Do not mark an absent button `BLK-VISUAL-RENDER` before verifying Windows clipboard history is enabled. |
| Custom AI prompt input & provider picker | Paste window > `CustomFormatTextBox` > `Edit` `InputTxtBox` and `DropDownButton` `AIProviderButton` (`AIProviderListView`). | Check `Visibility` (`ShowAIPasteSection`) and `IsEnabled` (`IsCustomAIServiceEnabled` + clipboard data) separately. SetValue / submit prompt only with an authorized configured provider. |
| AI preview flyout actions | Attached `PreviewFlyout` (`PreviewGrid`) > Previous / Next result `Buttons`, Regenerate `Button`, and `Button` `PreviewPasteBtn`. | Wait for generation to finish, inspect result text, invoke Regenerate or `PreviewPasteBtn`, and verify the previously focused target receives the selected preview. |

## How to observe the results

- **Plain-text / format stripping:** use `Get-PtClipboardFormats` and `Compare-PtClipboardFormatDiff`
  (`scripts/pt-clipboard.ps1`) to confirm `HTML Format` / RTF are removed while `UnicodeText`
  remains (including on an immediate follow-up `Ctrl+V` without re-copying). Because
  `PowerToys.AdvancedPaste` calls WinRT `Clipboard.Flush()` (disassociating `GetClipboardOwner()`),
  pass `-ExpectedFlushedTextSha256` (SHA-256 hex digest of the expected UTF-8 `CF_UNICODETEXT` output)
  to `Invoke-PtClipboardWrite` so ownerless writes are independently attributed and unrelated copies fail closed.
- **Target editor content:** Notepad RichEdit is not reliably UIA-readable; read transformed
  output from an owned editor via `Ctrl+A`, `Ctrl+C` under the clipboard guard (or from an owned
  WinForms/WPF rich-text fixture's exposed control text) and compare against expected plain text,
  Markdown or JSON.
- **Color swatch & image previews:** copy a hex string (e.g. `#3478F6`) or bitmap and inspect
  both the UIA preview row and a passive screenshot of the Advanced Paste window / Clipboard
  history flyout for the rendered swatch or image thumbnail.
- **AI availability vs. visibility:** `MainPage.xaml` binds `CustomFormatTextBox.Visibility` to
  `ShowAIPasteSection` (`ShowAIPaste`) and `IsEnabled` to `IsCustomAIServiceEnabled` (`IsAIEnabled`).
  Observe both properties independently; a disabled input box when `IsAIEnabled=false` is an
  expected product state, not a blocker.
- **Clipboard history sync:** compare AP's Clipboard history flyout against Windows `Win+V`
  for deletion, move-to-top promotion, and non-duplication on reselection.
- **Persistence:** read `%LOCALAPPDATA%\Microsoft\PowerToys\AdvancedPaste\settings.json` with
  `Read-PtSharedFileText` after Settings edits and migrations.

## Troubleshooting

| Symptom / condition | Diagnose / recover | Interpretation boundary |
|---|---|---|
| Clipboard history button absent from UIA | Check `HKCU\Software\Microsoft\Clipboard\EnableClipboardHistory`; `ShowClipboardHistoryButton` collapses the control when Windows history is off. | Collapsed by view-model state, not `BLK-VISUAL-RENDER`. |
| Custom AI prompt input disabled or hidden | Distinguish `IsAIEnabled` (disables input) from `ShowAIPaste` (hides section) and check for a configured provider and non-empty clipboard. | Intentional disabled/hidden states are expected observations in their toggle cases; missing credentials block only AI execution (`BLK-EXTERNAL-APP`), not plain-text/Markdown/JSON. |
| Clickable custom-action SettingsCard lacks InvokePattern | Focus the card (`winapp ui focus`) and send Enter, or click its body clear of the toggle and More options button. | Pattern absence is a WinUI SettingsCard quirk, not an uneditable action. |
| Locked clipboard test hangs or crashes | Hold the clipboard lock only in an owned disposable helper process for the bounded test window and release in `finally`, then re-copy valid XML/CSV to verify recovery. Target `"Paste as JSON" --type ListItem` by name rather than a cached volatile slug, which regenerates while the lock refreshes the preview. | A graceful no-op or error toast on a locked clipboard is expected; recovery on the next valid copy must still pass. |
| Direct hotkey JSON check returns null or Reset button missing | In `AdvancedPaste\settings.json`, `advanced-paste-ui-hotkey`, `paste-as-plain-hotkey`, `paste-as-single-line-hotkey`, `paste-as-markdown-hotkey`, and `paste-as-json-hotkey` are plain 6-field objects directly under `properties` with **no `.value` wrapper** (unlike `IsAIEnabled`/`custom-actions`). In the shortcut dialog, `ResetBtn`/`ClearBtn` are `ControlType=Hyperlink`, not `Button`. | Reading `.value` on a plain hotkey object or searching Reset with `--type Button` produces false driver FAILs even when the hotkey persisted. |
| Follow-up `Ctrl+V` aborts with `Key 17 is already held` | `Win+Ctrl+Alt+V` (plain-text hotkey) causes AP to inject `Ctrl+V` asynchronously into the target editor; wait ~1s and confirm `VK_CONTROL` is released before sending `AP-PLAIN-REPASTE`'s follow-up `Ctrl+V`, and use a normal visible target window (e.g. Notepad) rather than a `-WindowStyle Hidden` host. | Transient held-Ctrl aborts are timing collisions, not clipboard failures. |
| CSV-to-JSON row count mismatch | Validate `AP-JSON-*` output by parsing with `ConvertFrom-Json` and asserting expected keys/values (or use structured XML) rather than hardcoding a header-stripped CSV row count. | Valid JSON with header-row serialization should not be scored as a conversion FAIL. |
| Auto-copy fails in Electron/Chromium | Verify the owned VS Code / Chrome target is foregrounded with an active text selection and compatible integrity before sending the custom-action hotkey. | Retain app-specific failure separately from ordinary Win32 auto-copy. |

## Fixtures and restoration

### Resource inventory

| Fixture / resource | When needed | Ownership & baseline | Cleanup / restore | Verification |
|---|---|---|---|---|
| Rich-text & plain-text targets | Conversions, auto-copy | Owned disposable editor (WordPad/RichTextBox fixture, Notepad, owned VS Code/Chrome tab) | Close owned fixtures/tabs only | Unrelated user windows intact |
| Clipboard & history | All paste/history cases | Shared clipboard guard; snapshot `HKCU\Software\Microsoft\Clipboard\EnableClipboardHistory` | Release any test clipboard lock; delete only owned history entries and restore the history flag separately | Declared clipboard disposition and original history setting |
| Settings & shortcuts | Configuration, custom actions, providers | Snapshot root `settings.json` and `AdvancedPaste\settings.json`; Settings UI snapshot | Restore UI toggles, shortcuts, custom actions and provider selection first, then guarded file rollback with writers quiescent | Exact original settings, shortcuts and enablement |
| Migration fixture | `AP-SETTINGS-UPGRADE` | Isolated authorized pre-upgrade settings fixture | Never corrupt live user settings; clean up only isolated fixture | Original live settings untouched |

### Restoration order

1. Release any owned clipboard lock. Observe the follow-up paste without clearing or
   re-copying. Complete the clipboard policy in final cleanup before closing dependent
   providers, overlays/flyouts and owned editors.
2. Delete only test-owned custom actions/providers and history entries; restore original
   Settings toggles, shortcuts and Windows clipboard-history flag.
3. Restore borrowed Settings navigation/placement and verify original state.

## References

- [Checklist](../release-checklist/advanced-paste.md).
- `src\settings-ui\Settings.UI\SettingsXAML\Views\AdvancedPastePage.xaml` — Settings cards, `AdvancedPaste_EnableAIToggle`, `AdvancedPasteShowAIPasteSettingsCard`, `CustomActionDialog`, `PasteAIProviderConfigurationDialog`.
- `src\modules\AdvancedPaste\AdvancedPaste\AdvancedPasteXAML\Pages\MainPage.xaml` — `ClipboardHistoryButton`, `CustomFormatTextBox`, `PasteOptionsListView`, `CustomActionsListView`, `Ctrl+1..9` accelerators.
- `src\modules\AdvancedPaste\AdvancedPaste\AdvancedPasteXAML\Controls\PromptBox.xaml` — `InputTxtBox`, `PreviewFlyout`, `PreviewPasteBtn`, `AIProviderButton`.
- `src\modules\AdvancedPaste\AdvancedPaste\ViewModels\OptionsViewModel.cs` — `IsCustomAIServiceEnabled`, `IsCustomAIAvailable`, `ShowAIPasteSection`.
