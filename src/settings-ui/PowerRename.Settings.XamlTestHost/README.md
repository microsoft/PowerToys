# PowerRename Settings XAML check host

This is a **manual, single-check host**, not a general UI-testing tool.
It initializes WinUI/XAML and its owning UI thread, then directly invokes
`ViewModelTests.PowerRename.VerifyConfiguredContextMenuModeConversion`.
See [the assertion](../Settings.UI.UnitTests/ViewModelTests/PowerRename.cs)
and [the host entry point](App.xaml.cs).

## When to use it

| Development scenario | Use |
|---|---|
| Change or diagnose PowerRename's configured menu-placement converter, its index mapping, or delivery into the ViewModel's serialized settings | This host, alongside the normal Settings unit tests |
| Test ordinary ViewModel logic that does not require an initialized XAML application | The normal Settings unit-test project |
| Check visible layout, focus, clicks, keyboard input, rename previews, or actual file renames | The existing [PowerRename UI tests](../../modules/powerrename/PowerRename.UITests.Next), not this host |

It does not inspect the Settings page, exercise bindings through actual
controls, or discover arbitrary new tests. Another feature's quick UI check
does not become covered by launching this executable.

## Build and launch manually

A developer or agent must launch it explicitly. From the repository root,
with the normal [build prerequisites](../../../tools/build/BUILD-GUIDELINES.md):

```powershell
.\tools\build\build.ps1 -Platform x64 -Configuration Debug `
    -Path .\src\settings-ui\PowerRename.Settings.XamlTestHost `
    -ExtraArgs '/p:BuildTests=true'
if ($LASTEXITCODE -ne 0) { throw 'Test host build failed.' }

$exe = Join-Path $PWD 'Debug\x64\tests\PowerRenameSettingsXamlHost\PowerRename.Settings.XamlTestHost.exe'
$logs = Join-Path $PWD 'artifacts\logs\PowerRename.Settings.XamlTestHost'
New-Item -ItemType Directory -Path $logs -Force | Out-Null
$process = Start-Process -FilePath $exe -WorkingDirectory (Split-Path $exe) `
    -RedirectStandardOutput (Join-Path $logs 'host.stdout.log') `
    -RedirectStandardError (Join-Path $logs 'host.stderr.log') -Wait -PassThru
if ($process.ExitCode -ne 0) { throw "Check failed; see $logs\host.stderr.log" }
Get-Content (Join-Path $logs 'host.stdout.log')
```

Success requires exit code `0` and this stdout record:

```text
CONVERTER_UNIT_RESULT={"Status":"PASS","Cases":1,"Passed":1}
```

A nonzero exit or missing result record is not a pass. Inspect the captured
stderr; initialization failure is not evidence that the assertion ran.
The host does not produce a normal test-runner/TRX result.

## Runner and CI status

The unit-test runner, UI-test runner and current CI configuration do **not**
launch this host. Its dedicated assertion is not a discovered `[TestMethod]`.
The ordinary native and Settings tests run separately without it.

Therefore this check is local verification evidence, **not an ongoing CI
regression gate**. Adding this README does not close that integration gap.
This project is also separate from the opt-in native
`PowerRenameScopeComponentTests.cpp` fixture.
