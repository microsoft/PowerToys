# Per-module verification profiles

Read only the profile for the module under test. The [checklist](../release-checklist/index.md)
defines what to verify and lists the current scenario and assertion counts. The profile
explains how to operate the module, observe the results and restore state. Neither a
profile nor a checklist establishes live coverage or product sign-off.

If a profile is missing, use the [shared techniques](../../SKILL.md) and runtime discovery.
Verification does not automatically maintain profiles or helpers. Keep discoveries,
limitations and run-local drivers in the archive until maintenance is separately requested.

## Profile catalog

| Module | Profile | Focus |
|---|---|---|
| Advanced Paste | [advanced-paste.md](advanced-paste.md) | Clipboard transforms, history, providers and custom actions |
| Always On Top | [always-on-top.md](always-on-top.md) | Pin state, native windows and composed captures |
| Awake | [awake.md](awake.md) | Settings, tray, CLI and power-state observations |
| Color Picker | [color-picker.md](color-picker.md) | Sampling, history, editor and format settings |
| Crop And Lock | [crop-and-lock.md](crop-and-lock.md) | Mode events, selector lifetime and physical drag |
| Environment Variables | [environment-variables.md](environment-variables.md) | Standard-user UI checks, private reads and guarded rollback |
| FancyZones | [fancyzones.md](fancyzones.md) | Editor, overlays, placement, persistence and recovery |
| File Locksmith | [file-locksmith.md](file-locksmith.md) | Shell entry, locking processes and elevation |
| Hosts File Editor | [hosts-file-editor.md](hosts-file-editor.md) | Owned entries and conflict-aware file restoration |
| Image Resizer | [image-resizer.md](image-resizer.md) | Explorer selection, options and output files |
| Keyboard Manager | [keyboard-manager.md](keyboard-manager.md) | Editors, input fixtures and dual-store restoration |
| New+ | [new-plus.md](new-plus.md) | Menu registration, templates and creation |
| Peek | [peek.md](peek.md) | Explorer activation and preview surfaces |
| Power Display | [power-display.md](power-display.md) | Monitor identity, independent hardware readings and profiles |
| PowerRename | [power-rename.md](power-rename.md) | Shell entry, rename preview and file changes |
| PowerToys Settings | [settings.md](settings.md) | Main and secondary windows, Quick Access and hide versus exit |
| Quick Accent | [quick-accent.md](quick-accent.md) | Held input, character drafts, guide and usage history |
| Registry Preview | [registry-preview.md](registry-preview.md) | Editor, Regedit, external documents and Welcome |
| Shortcut Guide | [shortcut-guide.md](shortcut-guide.md) | Quick Access, activation, taskbar routing and app manifests |
| Text Extractor | [text-extractor.md](text-extractor.md) | OCR fixtures, preferences and cache restoration |
| Workspaces | [workspaces.md](workspaces.md) | Application fixtures, capture, editing and launch |
| ZoomIt | [zoomit.md](zoomit.md) | Hosted modes, input, recording and hardware constraints |

## Profile template

For new or revised profiles, keep one `<module>.md` file. Use the following headings
in order. Omit only genuinely inapplicable state, fixture or reference sections.

1. **Module facts** — key, paths, runtime identity and lifecycle. Distinguish defaults from actual settings.
2. **Entry paths** — choose by the claim. A named event does not test a physical binding.
3. **UI state-transition map** — use `Current state | Trigger / condition | Next state | State landmarks`.
   Show one destination per row. Readiness identifies a surface, not a passing outcome.
4. **Control locator and interaction index** — group related controls by actual UI surface.
5. **How to observe the results** — explain independent UI, storage and runtime evidence and its limits.
6. **Troubleshooting** — describe symptoms, safe recovery and what the evidence can establish.
7. **Fixtures and restoration** — declare ownership, lifetime, original state, indirect writes,
   cleanup dependencies and final comparisons. Preserve conflicts and unresolved recovery records.
8. **References** — link shared guidance and cite surprising behavior by source file and symbol.

State common window/page prerequisites once above each control table:

```markdown
| Control (English label / purpose) | Scoped UIA locator | Interaction / commit behavior |
|---|---|---|
```

Require one unique, current match. Describe runtime discovery for volatile selectors and
localized captions. Distinguish AutomationIds from XAML resource keys and JSON properties.
Confirm the supported action and commit/cancel behavior; re-resolve after transitions.

Keep fixed inputs and expectations in the checklist, not in the control table. Link
shared procedures such as the [Explorer menu flow](../explorer-context-menu-flow.md)
and [session safety](../session-safety.md). Keep inline scripts only for non-obvious
sequences. Remove duplicate instructions rather than enforcing a size quota. Keep
screenshots, build-specific observations and verdicts in the run archive.
