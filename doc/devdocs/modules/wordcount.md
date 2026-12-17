# Word Count

Word Count is a proposed, disabled-by-default utility for counting highlighted
text with a configurable Ctrl+Alt+Shift+C shortcut. It uses the foreground
application's Ctrl+C command, not OCR or AI. See the
[proposal](../../specs/word-count.md) for scope and compatibility limitations.

## Components

All module projects are under `src/modules/WordCount`.

| Project | Responsibility |
|---------|----------------|
| `WordCountModuleInterface` | Native module, settings, shortcut registration, policy, and worker lifecycle |
| `WordCount.Core` | Unicode word counting and clipboard transaction sequencing |
| `WordCount.Platform` | Windows clipboard snapshots, focus checks, and synthetic Ctrl+C |
| `WordCount` | One-shot WinUI result/error window and runner shutdown monitoring |
| `WordCount.Core.UnitTests` | Counting, input ABI, transaction, and bounded fuzz-smoke tests |
| `WordCount.UITests` | Actual selected-text copy, result window, and clipboard restoration |
| `WordCount.FuzzTests` | OneFuzz-compatible word-count entry point targeting .NET 10 |

The runner loads `PowerToys.WordCountModuleInterface.dll`. Activation launches
`WinUI3Apps\PowerToys.WordCount.exe` with the runner PID. The shared shutdown
event is `Local\PowerToys_WordCount_Terminate`; keep its native and managed names
in sync. The JSON module key is `WordCount`, and the shortcut is
`properties.ActivationShortcut`. The enable policy is
`ConfigureEnabledUtilityWordCount`.

The clipboard adapter eagerly materializes supported formats before sending
input. Never replace that backup with a delayed clipboard object: the source
application can cease owning its data after Ctrl+C. Synthetic input uses the
central keyboard hook's do-not-trigger marker. Cancellation is honored before
copying; after copying starts, the transaction finishes before shutdown.

## Build and test

Use the repository's [build instructions](../../../tools/build/BUILD-GUIDELINES.md)
and pinned SDK. Build the module, platform, native interface, and relevant test
project before invoking `vstest.console.exe` on the generated test DLL.

Core tests require no clipboard or interactive desktop. UI tests are categorized
`Interactive` and require an unlocked Windows desktop. They temporarily focus a
test editor and modify the clipboard, restoring the captured original only if
test-owned contents are still current. Do not run these tests while using the
clipboard yourself or alongside other interactive automation.

The UI tests require the built worker at
`<repo>\<platform>\<configuration>\WinUI3Apps\PowerToys.WordCount.exe`.
They verify a real Ctrl+C copy, a six-word result, preservation of Unicode text
and HTML clipboard formats, and worker exit after dismissal.

The fuzz target preserves arbitrary UTF-16, including unpaired surrogates.
Its OneFuzz configuration is intentionally skipped pending maintainer-provided
service ownership and tracking metadata. A deterministic bounded invocation of
the same entry point runs in the core unit suite.

## Packaging

The solution includes all module and test projects. The existing installer
harvests the native DLL and `WinUI3Apps` outputs; signing paths are registered in
`.pipelines/ESRPSigning_core.json`. No module-specific installer fragment is
required by the current harvesting layout.
