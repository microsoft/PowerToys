# Keyboard Manager - PowerToys release checklist

## Legend

- `[ADMIN: NO]` - standard-user coverage with observed compatible foreground integrity.
- `[ADMIN: YES]` - requires separately authorized elevation.
- `[ID: ...]` - stable case identity.

## Fixtures & conventions

- This is the **two-scenario routine desktop checklist**, not a claim that two scenarios certify every Keyboard Manager boundary. Run the production-shared native, domain and isolated real-file suites first. Count their methods, parameter rows and internal iterations separately.
- The [115-ID acceptance ledger](../../../../../doc/devdocs/modules/keyboardmanager/layered-coverage.md#acceptance-ledger) maps every original in-scope assertion to its lower-layer owner and OS/view remainder. There are also [20 explicit OS/view qualifications](../../../../../doc/devdocs/modules/keyboardmanager/desktop-qualifications.md). Report their actual status separately; an unexecuted qualification is unproved, not passed or implicitly covered by a routine smoke.
- Use only an owned isolated desktop and collision-checked disposable mappings/processes. The editor scope is WinUI 3 only; native engine, service, persistence, real hooks, foreground and integrity remain in scope. Never interact with a shared user desktop or launch the legacy editor.
- Capture both stores before editor startup, plus original enablement, preference, editor shortcut, profile and desktop state. Use [shared ownership](../guides/session-safety.md), [file preservation](../guides/helper-workflow.md), [owned fixtures](../guides/owned-fixtures.md) and a [guarded clipboard session](../guides/clipboard-guard.md). Do not expose private mappings, text or paths.
- Use the [module profile](../modules/keyboard-manager.md) for UIA routes, readiness, observers and restoration. Real input is serial; release accepted owned keys in `finally`. Never send Close, task switching or Shell actions into unrelated windows.
- Lower-layer suites replace equivalent permutations, not actual Windows effects. Do not repeat their modifier/release/query/storage matrices here or hide them inside either boundary. Keep additional qualification failures and missing authorization explicit.

## Keyboard Manager (2 items)

### Editor commit to real input

- [ ] **Save/reopen in WinUI 3 and reach the real hook** [ID: KM-BOUNDARY-EDITOR] [ADMIN: NO]
  Through Settings, open the owned configured WinUI 3 editor. Record A to Left Ctrl+V in the real dialog and Save. Observe the owned row and both stores, close/reopen and compare the saved profile and metadata identity. Close the editor before input, then use an owned compatible-integrity text fixture and guarded synthetic clipboard text to observe real paste and ordinary input after release. Restore both stores/runtime and owned resources.
  - **KM-BOUNDARY-EDITOR.entry**: The real Settings route opens the owned usable WinUI 3 editor.
  - **KM-BOUNDARY-EDITOR.commit**: Recording and Save commit the exact A to Left Ctrl+V mapping to the list and both stores.
  - **KM-BOUNDARY-EDITOR.reopen**: Normal close/reopen retains the profile, mapping UUID and metadata; close editor capture before testing engine input.
  - **KM-BOUNDARY-EDITOR.delivery**: With real engine/foreground token compatibility observed, A produces the complete released Ctrl+V chord and pastes only the guarded synthetic text through the installed hook.
  - **KM-BOUNDARY-EDITOR.release**: Ordinary C produces unmodified text afterward; cleanup releases owned input and restores attributable state.

### Foreground lifetime and application routing

- [ ] **Keep app scope across real task switching and closure** [ID: KM-BOUNDARY-SCOPE] [ADMIN: NO]
  Use owned Notepad and Calculator fixtures. Observe actual foreground process identity and engine/target token compatibility. Configure global Ctrl+U to F12, matching-app Ctrl+U to B, and matching-app Ctrl+Q to Alt+Tab / Ctrl+W to Alt+F4. Wait for actual engine adoption before asserting routing. Establish the two-owned-window foreground pair, then observe switching, closure and subsequent fallback without stranded modifiers. Never close an unrelated window.
  - **KM-BOUNDARY-SCOPE.identity**: The scope uses the real foreground process name and observed compatible tokens, not a synthetic application name or elevation flag.
  - **KM-BOUNDARY-SCOPE.match**: The matching owned foreground receives B for Ctrl+U, suppressing the source action.
  - **KM-BOUNDARY-SCOPE.fallback**: With the unrelated owned foreground active, the installed hook emits the global F12 target rather than the scoped B; event emission alone is not Calculator action receipt.
  - **KM-BOUNDARY-SCOPE.switch**: The scoped Alt+Tab changes to the other owned foreground, with complete target release.
  - **KM-BOUNDARY-SCOPE.close**: The scoped Alt+F4 closes the exact owned document; subsequent unrelated-foreground input follows global routing and neither source Ctrl nor target Alt remains down.
