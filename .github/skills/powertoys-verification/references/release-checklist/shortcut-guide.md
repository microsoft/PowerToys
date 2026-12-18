# Shortcut Guide - PowerToys release checklist

## Legend

- `[ADMIN: NO]` - standard-user coverage, subject to the stated fixtures.
- `[ADMIN: YES]` - requires an authorized elevated session or disposable installation fixture.
- `[ID: ...]` - stable scenario identifier; every frozen child and parameter row remains required.

## Fixtures & conventions

- Preserve module enablement, settings, `Pinned.json` and the complete per-user
  `%LOCALAPPDATA%\Microsoft\WinGet\KeyboardShortcuts` directory. Restore originals,
  including an original shortcut that differs from the factory default.
- Use an attached input desktop, owned Notepad/Explorer fixtures and a separately authorized
  elevated app. Track HWND/PID and send chords/holds only to the intended foreground.
- Manifest tests use uniquely named disposable manifests with exact process filters. Keep
  ordinary, search and invalid-key fixtures separate; restore directory/index state afterward.
- Record taskbar-button identities, order and pin state before taskbar tests. Only the routing
  target needs a test-controlled window; use its [existing numbered slot](../modules/shortcut-guide.md#taskbar-slot-routing).
  Multi-monitor/mixed-DPI cases need that hardware.
- Preserve application/system theme, pane side, Windows-key mode/duration/release policy and
  exclusions. Release held keys, dismiss owned Start/overlays after observations and close only
  owned fixtures. Cleanup cannot substitute for a release/close assertion.
- Observe resulting state, content, theme and layout, not animation playback or frame-by-frame
  effects. Full focus traversal, visible-focus auditing and spoken screen-reader output are
  outside this checklist; the specified accessibility properties remain required.
- Use the [module profile](../modules/shortcut-guide.md) for interactions and restoration.

## Shortcut Guide (17 items)

### Settings and entry points

- [ ] **Quick Access enablement and launch** [ID: SG-QUICK-ACCESS] [ADMIN: NO]
  Enable Shortcut Guide and use its actual Quick Access entry to open one full overlay without duplicates. Dismiss, disable and confirm Quick Access has no usable launch action and cannot open the guide. Re-enable without restarting Windows and confirm that entry opens one full overlay again. Restore original enablement.
  - **L47.quick-access**: The enabled Quick Access entry opens one full overlay without duplicate windows.
  - **L47.disabled-quick**: While disabled, Quick Access has no usable launch action and cannot open the overlay.
  - **L47.reenable-quick**: Re-enabling restores the Quick Access entry and its ability to open one full overlay.

- [ ] **Default activation, navigation and Windows content** [ID: SG-BASIC] [ADMIN: NO]
  Preserve the original binding, select Win+Shift+/ and foreground owned non-elevated Notepad with ordinary shipped manifests, no query or open guide. Confirm Settings displays that binding and the physical chord opens exactly one full overlay, rendering key names/glyphs rather than raw virtual-key numbers. Notepad must initially be selected with its icon/name and app-specific shortcuts. Repeatedly switch among Notepad, Windows and PowerToys; selection/content must follow each page without closing, crashing or becoming blank. Indicators appear only on pages exposing them, including before any first switch. Inspect the Shortcut Guide binding on PowerToys. On Windows, each recommendation appears once under Recommended and once in its original category without extra copies; taskbar headings are localized, not literal `<TASKBAR1-9>`, Peek at desktop temporarily is Win+, and Open Click to Do is Win+Q. Clear temporary filters and restore the binding.
  - **L48.binding**: Settings displays **Win+Shift+/**.
  - **L48.activation**: That physical chord opens exactly one full overlay from the normal app.
  - **L48.key-names**: The overlay displays the activation chord as key names/glyphs, not raw virtual-key numbers.
  - **L68.initial-page**: The captured Notepad page appears first and is selected, with its icon/name and app-specific shortcuts.
  - **L68.navigation**: Each repeated page switch updates content and selection to the chosen application.
  - **L68.indicators**: Taskbar indicators appear only on a page exposing them, including on the initial page before any switch.
  - **L68.stability**: After each page switch, the overlay remains open with the selected page's content, without a crash or a blank page.
  - **L71.duplicates**: Each Windows recommendation appears once under **Recommended** and once in its original category, with no additional copies.
  - **L71.headings**: Meta-section names such as `<TASKBAR1-9>` are not rendered literally; taskbar shortcuts have their localized heading.
  - **L71.peek**: **Peek at desktop temporarily** renders as **Win+,**.
  - **L71.click-to-do**: **Open Click to Do** renders as **Win+Q**.

- [ ] **Custom binding and generated shortcut rows** [ID: SG-BINDINGS] [ADMIN: NO]
  Preserve Shortcut Guide and a representative module's bindings/enablement. Make that module's row available and observe baseline rows on an ordinary guide opening; a still-valid SG-BASIC observation may be reused. Assign distinct unused custom chords through Settings, close/reopen only test-owned Settings and confirm the SG binding persisted. Before any restart, use the new SG chord, confirm the old Win+Shift+/ is inactive and the representative module's row shows its exact custom modifiers/key. Reset that module and reopen the guide normally; its restored row must update without restarting. Only then restart PowerToys, confirm the custom SG chord still activates and its own generated row is correct. Restore Win+Shift+/ for the test and both originally captured bindings/states for final cleanup.
  - **L49.settings-reopen**: The unused custom SG chord persists across Settings close/reopen.
  - **L49.activation**: After Settings close/reopen, the new chord opens the guide; the old **Win+Shift+/** chord no longer opens it.
  - **L49.restart**: The custom binding still works after the explicit PowerToys restart.
  - **L49.generated-row**: After restart, the PowerToys page displays the exact customized SG chord.
  - **L69.custom-row**: Before any restart, ordinary opening displays the representative module's exact custom modifiers/key instead of its default.
  - **L69.reset-row**: Ordinary reopening after resetting that module displays the restored binding, without requiring a restart.
  - **L49.restore**: Restore **Win+Shift+/** for the test, and preserve the captured original binding for final state restoration.

### Windows-key hold activation

- [ ] **Off and full-guide mode matrix** [ID: SG-HOLD-MODES] [ADMIN: NO]
  Preserve mode, duration and release policy. Use one tracked non-elevated foreground app and a known valid duration. Start each row with guide and owned Start dismissed; exercise left and right Windows keys separately.

  | Windows-key mode | Close on release | Required observations |
  |---|---|---|
  | Off | Not applicable | The setting persists. Neither tap nor long hold shows indicators/full guide; short-press Start still works and the independent activation chord opens the full guide. |
  | Open Shortcut Guide | On | The setting persists. Beyond-duration holds open the full guide for either key; release closes it without Start, lingering indicators or a second overlay. |
  | Open Shortcut Guide | Off | The setting persists. After opening by hold, release retains the same guide; Escape closes that retained guide before cleanup. Independently open/toggle it with the activation chord. |

  Restore the original mode/duration/release policy and release all held keys.
  - **L53.setting**: **Off** persists in Settings.
  - **L53.surfaces**: Neither indicators nor the full guide appears for either key's tap or long hold in Off mode.
  - **L53.start**: Normal short-press Start behavior remains available in Off mode.
  - **L53.chord**: The independent configured activation chord still opens the full guide in Off mode.
  - **L55.settings**: Full-guide mode with close-on-release enabled persists.
  - **L55.open**: A beyond-duration hold opens the full guide for either Windows key.
  - **L55.release**: Release closes it without leaving Start, taskbar indicators or a second overlay visible.
  - **L56.settings**: Full-guide mode with close-on-release disabled persists.
  - **L56.retained**: The hold-opened guide remains after release.
  - **L56.escape**: Escape closes that same retained guide, before any cleanup closes it.
  - **L56.chord**: The independent configured chord opens and toggles the guide with close-on-release off.

- [ ] **Indicator thresholds, layout and held Win+N** [ID: SG-INDICATORS] [ADMIN: NO]
  Preserve taskbar order/pins and observe at least three identified taskbar apps in known slots, with an owned routing target occupying an observed numbered slot N (1-10, keys 1-9 or 0; do not drag taskbar buttons). Select Show taskbar indicators and persist a distinctive duration within 100-5,000 ms. For each Windows key independently, release before the threshold and confirm no indicators; then hold beyond it without a digit, confirm only indicators (not the full guide), and release with no Start or lingering indicators. Observe one non-overlapping numbered indicator per eligible button with its tail toward the taskbar edge. In an additional hold starting from another foreground app, observe the same layout, press/release slot N's digit while Windows stays held, and confirm the exact slot-N app becomes foreground while indicators remain and Start stays closed. Release Windows and confirm indicators close without Start. Separately enter below-100 and above-5,000 durations and confirm both control and persisted values clamp to those bounds. Win+N's own Start suppression cannot replace the no-digit holds. A failed routing target does not block independently observable threshold/release/limit checks after partial setup is restored. Restore settings and close owned fixtures.
  - **L54.settings**: Indicator mode and the distinctive valid duration persist.
  - **L54.threshold**: Both keys show no indicators before the threshold and show only indicators, not the full guide, beyond it.
  - **L54.plain-release**: Releasing each activated plain hold hides indicators without opening Start.
  - **L54.limits**: Both the control and saved JSON clamp below-range input to 100 and above-range input to 5,000.
  - **L89.slots**: The three tracked apps occupy the observed known slots.
  - **L89.layout**: One numbered indicator aligns with each eligible taskbar button without overlap, with its tail pointing toward the current taskbar edge.
  - **L89.routing**: Held Win+N (for the observed owned slot N in 1-10) brings the exact slot-N app foreground.
  - **L89.retention**: After releasing slot N's digit, Windows is still held, indicators remain visible, and Start stays closed.
  - **L89.release**: Releasing Windows closes the indicators without opening Start.

### Overlay lifecycle and application compatibility

- [ ] **Independent close routes** [ID: L60] [ADMIN: NO]
  Open a fresh full guide for each route: Escape, configured chord again, title-bar Close, transparent area outside the pane and foregrounding another tracked app. Each must dismiss once, leave no visible/orphan overlay and permit the next normal invocation.
  - **L60.escape**: A fresh guide closes once with Escape, leaves no orphan overlay and supports the next invocation.
  - **L60.chord**: A fresh guide closes once with the configured chord, leaves no orphan overlay and supports the next invocation.
  - **L60.close-button**: A fresh guide closes once with its title-bar Close button, leaves no orphan overlay and supports the next invocation.
  - **L60.outside**: A fresh guide closes once when clicking the transparent area outside the pane, leaves no orphan overlay and supports the next invocation.
  - **L60.foreground**: A fresh guide closes once when another tracked app becomes foreground, leaves no orphan overlay and supports the next invocation.

- [ ] **Elevated foreground and shortcut passthrough** [ID: L61] [ADMIN: YES]
  With PowerToys non-elevated, foreground an authorized elevated Notepad fixture and use the configured chord. Confirm the guide opens above it. Invoke a safe displayed Windows shortcut such as Win+E; confirm the expected Explorer fixture opens and the guide closes. Close only the owned Explorer.
  - **L61.elevated-foreground**: The configured physical chord opens the non-elevated guide above an elevated Notepad fixture.
  - **L61.passthrough**: A safe displayed Windows shortcut such as Win+E opens the expected Explorer fixture and closes the guide; close only that Explorer fixture.

- [ ] **Excluded application** [ID: L62] [ADMIN: NO]
  Add `notepad.exe` to exclusions and foreground the tracked Notepad. Neither the configured chord nor Windows-key action may show a guide surface. With the exclusion still present, foreground Explorer and confirm activation works. Remove the exclusion and confirm Notepad works again without restarting Windows; restore the original list.
  - **L62.excluded-chord**: With notepad.exe excluded and the fixture foreground, the configured chord opens no guide surface.
  - **L62.excluded-hold**: With notepad.exe excluded and the fixture foreground, the configured Windows-key action opens no guide surface.
  - **L62.other-app**: With the exclusion still present, foreground Explorer and confirm the guide opens.
  - **L62.removal**: Remove the exclusion and confirm Notepad activation works without restarting Windows.

- [ ] **Repeated invocation and memory** [ID: L63] [ADMIN: NO]
  After one warm-up, record PID/private working set. Run ten open/navigate/close cycles against the same app: PID remains reusable, each cycle has at most one visible overlay and navigation/content remain functional. After two seconds idle, private working set must be no more than 32 MiB above the warm baseline.
  - **L63.cycles**: After warm-up, ten open/navigate/close cycles reuse the same PID with functional navigation/content and at most one visible overlay in each cycle.
  - **L63.memory**: Private working set after the ten cycles and two-second idle increases by no more than 32 MiB from the warm baseline.

### Navigation, manifests and content

- [ ] **Desktop page and Settings entry** [ID: L67] [ADMIN: NO]
  Open from the desktop without a blank-title fault. Confirm readable vector Windows/PowerToys rail entries, one selected page with Pinned, Recommended where applicable, normal categories and key caps, and a fully visible Settings icon. Invoke it and confirm the existing PowerToys Settings opens directly to Shortcut Guide.
  - **L67.desktop**: Desktop activation succeeds without a blank-title fault.
  - **L67.rail**: Windows and PowerToys vector rail entries are readable and one is selected.
  - **L67.content**: Selected page has Pinned, Recommended where applicable, normal headings and shortcut key caps.
  - **L67.settings**: The rail Settings icon is fully visible; invoking it opens the existing Settings window directly to Shortcut Guide.

- [ ] **Pin, reopen and unpin** [ID: L70] [ADMIN: NO]
  Pin an owned row from its application-page context menu. Confirm exactly one Pinned row and the correct application's entry in `Pinned.json`, retained after dismiss/reopen. Unpin: the row disappears immediately and localized empty-state text returns. Restore original pins.
  - **L70.pin**: Pin from a row context menu creates one Pinned row and records it for the correct application in Pinned.json.
  - **L70.reopen**: The row remains pinned after dismissing and reopening the guide.
  - **L70.unpin**: Unpin removes the row immediately and restores localized empty-state text; restore the original Pinned.json.

- [ ] **Bundled manifest initialization** [ID: L72] [ADMIN: NO]
  With a complete restorable baseline, remove the per-user keyboard-shortcuts directory and invoke the guide. Confirm directory/index recreation, every bundled manifest shipped in this build copied/referenced exactly once, every copied YAML parsing, and available Windows, PowerToys, Explorer and Notepad pages without a launch crash. Restore the original directory.
  - **L72.recreate**: After backing up and removing the per-user shortcuts directory, guide invocation recreates the directory and index.
  - **L72.bundled**: Every bundled manifest in the tested build is copied and referenced exactly once; every copied YAML parses.
  - **L72.pages**: Windows, PowerToys, Explorer and Notepad pages remain available without a launch crash; restore the original directory.

- [ ] **Manifest key rendering and invalid siblings** [ID: L73] [ADMIN: NO]
  Add a disposable Notepad-filtered manifest containing virtual-key 65, literal `<1>`, `<LessThan>`, `<GreaterThan>`, an arrow token, an empty key and an unknown key. Regenerate the index and open Notepad: valid values render as A, 1, <, > and the expected arrow glyph/name, not raw numbers/tokens. Empty/unknown keys must not crash or suppress valid sibling shortcuts; restore manifest/index state.
  - **L73.valid-keys**: A disposable Notepad-filtered manifest renders virtual-key 65, <1>, <LessThan>, <GreaterThan> and an arrow as A, 1, <, > and the expected arrow glyph/name, not raw numbers/tokens.
  - **L73.invalid-keys**: Empty and unknown keys in that manifest neither crash the guide nor suppress valid sibling shortcuts.

### Page-local search and keyboard actions

- [ ] **Search fields, selection, Ctrl+F and Escape** [ID: SG-SEARCH] [ADMIN: NO]
  Prepare a valid disposable Notepad manifest with separately searchable name, description, modifier and displayed-key values; a key-only F11 probe must not occur in name/description. Exclude invalid-key robustness inputs and start unfiltered. Select its page and verify the rail's selected state. In the same guide, independently apply mixed-case name, description, modifier and key probes; matching is case-insensitive and only matching rows/nonempty section headings remain. Retain a distinctive query while switching pages and back: filtering is page-local and the query is retained/reapplied. From another focus target, Ctrl+F must focus the accessibly named search box. Enter no-match text and observe the localized polite live-region message with no stale rows. Press Escape once to clear while retaining the guide, then immediately again to close it; normal reopen starts empty. Restore the disposable manifest/index and dismiss owned surfaces.
  - **L77.name**: A name-text probe matches case-insensitively.
  - **L77.description**: A separate description-text probe matches case-insensitively.
  - **L77.modifier**: A modifier-name probe matches case-insensitively.
  - **L77.key-label**: An isolated displayed-key-label probe matches case-insensitively.
  - **L77.sections**: Only matching rows and their section headings remain; empty sections disappear.
  - **L77.page-scope**: The query filters only the selected application page and is retained/reapplied when switching pages.
  - **L78.focus**: Ctrl+F moves focus to the search box, which has an accessible name.
  - **L78.no-match**: No-match input shows a localized polite live-region message with no stale shortcut rows.
  - **L78.clear**: The first Escape clears the query without closing the guide.
  - **L78.close**: The next Escape closes that guide.
  - **L78.reopen**: Normal reopening starts with an empty query.
  - **L85.selection**: Selected rail items expose their selected state.

### Appearance and localization

- [ ] **Themes, pane side, layout and shell presence** [ID: SG-APPEARANCE] [ADMIN: NO]
  Preserve PowerToys/Windows app themes and pane side, and reuse the same foreground app and ordinary entry path. Dismiss normally between openings; do not restart to force theme refresh. Use this complete schedule:

  | Theme | Side | Normal openings / change |
  |---|---|---|
  | Light | Left | Open twice with fixed settings. |
  | Light | Right | Change only the side, then open. |
  | Dark | Right | Open twice with fixed settings. |
  | Use Windows setting | Right | Open twice with fixed settings. |
  | Use Windows setting | Right | Change only Windows app theme, then open again. |

  Every opening must use one readable theme across pane, transparent host, key caps, selection indicators, icons, search, taskbar indicators and text; the final opening follows the changed Windows theme. Both side choices persist and place the pane correctly, without clipping its shadow/rounded acrylic. Confirm one transparent guide host covers the selected monitor's work area (excluding the taskbar/reserved desktop area), measured in physical virtual-screen coordinates; do not require the full monitor bounds or apply DPI scaling a second time. The guide creates neither taskbar button nor Alt+Tab entry; a pane screenshot alone is insufficient. Restore original themes/side.
  - **L82.themes**: Each opening, including the two repeated openings per mode, uses one readable theme across the pane, transparent host, key caps, selection indicators, icons, search, taskbar indicators and text.
  - **L82.system-follow**: After a Windows app-theme change in system mode, the next opening follows that theme.
  - **L83.persistence**: Both Left and Right settings persist.
  - **L83.position**: After opening, the pane is on the selected side.
  - **L83.surface**: Its shadow and rounded acrylic surface are not clipped.
  - **L83.host**: One transparent guide host covers the selected monitor's work area (RcWork, excluding taskbar/reserved space) in physical virtual-screen coordinates, without a duplicate host or a second DPI scaling. Full monitor bounds are not the expected rectangle.
  - **L83.taskbar**: Shortcut Guide creates no taskbar button.
  - **L83.alt-tab**: Shortcut Guide creates no Alt+Tab entry.

- [ ] **Localized Settings and overlay chrome** [ID: L84] [ADMIN: NO]
  Change PowerToys to a supported non-English language and restart. Confirm Settings labels and overlay title, search, Close, Settings, Pinned, Recommended, Taskbar, Pin/Unpin and no-results text are localized without resource keys or unintended English fallback. Manifest names/descriptions may remain English under the documented limitation. Restore the original language.
  - **L84.settings**: After changing to a supported non-English PowerToys language and restarting, Shortcut Guide Settings labels are localized without resource keys or unintended English fallback.
  - **L84.chrome**: Title, search, Close, Settings, Pinned, Recommended, Taskbar, Pin/Unpin and no-results text are localized; application-manifest names/descriptions may remain English. Restore the original language.

### Taskbar and monitor topology

- [ ] **Mixed-DPI foreground monitor** [ID: L90] [ADMIN: NO]
  On two differently scaled monitors, foreground Notepad on each in turn and open both full guide and indicator mode. Each surface must appear on the foreground monitor within its work area, align with that taskbar's buttons and have no double scaling, gap, spill or cross-monitor offset.
  - **L90.full-guide**: With different DPI scales on two monitors, foreground Notepad on each in turn: full guide appears on that foreground monitor, stays within its work area and has no double scaling, gap, spill or cross-monitor offset.
  - **L90.indicators**: On each differently scaled monitor in turn, taskbar-indicator mode appears on the foreground monitor within its work area and aligns to its taskbar without double scaling, gap, spill or offset.
