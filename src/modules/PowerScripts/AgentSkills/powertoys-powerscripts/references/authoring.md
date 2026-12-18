# Discover, scaffold, validate

## Locate the engine and settings

Prefer the running PowerToys installation. If it isn't running, check the normal
per-user and machine locations. Do not scan the drive or download another Host.

```powershell
$installDirs = @(Get-Process -Name PowerToys -ErrorAction SilentlyContinue |
    Where-Object Path | ForEach-Object { Split-Path -Parent $_.Path })
if (!$installDirs.Count) {
    $installDirs = @("$env:LOCALAPPDATA\PowerToys", "$env:ProgramFiles\PowerToys")
}
$hosts = @($installDirs | ForEach-Object { Join-Path $_ 'PowerScripts\PowerScripts.Host.exe' } |
    Where-Object { Test-Path -LiteralPath $_ -PathType Leaf } | Sort-Object -Unique)
if ($hosts.Count -ne 1) { throw 'Confirm the PowerToys installation that includes PowerScripts.' }
$hostPath = $hosts[0]
& $hostPath consumers list
```

This command does not execute scripts. Check its exit code and stderr. Consumer
enablement does not establish task dependencies or installed UI capabilities.

Use the same root for creation and discovery. `$rootArgs = @()` below lets the
Host use `POWERSCRIPTS_ROOT`, then `scriptsRoot` from
`%LOCALAPPDATA%\Microsoft\PowerToys\PowerScripts\config.json`, then the default
`scripts` folder next to that file. For a test or a user-selected folder, set
`$rootArgs = @('--root', 'C:\path\to\chosen\folder')` instead. A package in a
test folder won't appear in consumers using the normal root.

## Scaffold the chosen contract

After agreeing on consumer, I/O, parameters, runtime, and side effects:

```powershell
$rootArgs = @()
$options = @{
    projectName = 'Uppercase copied text'
    description = 'Return the clipboard text in uppercase.'
    runtime = 'powershell'
    input = 'text'
    output = 'text'
} | ConvertTo-Json -Depth 10 -Compress
$createdJson = $options | & $hostPath template create --configure @rootArgs
if ($LASTEXITCODE -ne 0) { throw 'Creation failed; inspect stderr.' }
$created = ConvertFrom-Json -InputObject ($createdJson -join "`n")
```

Edit only the newly created `$created.entryPath`. For this example use the
PowerShell [text-to-text implementation](examples.md#text-to-text). The response
also gives `guidePath`; the descriptor path is `entryPath + '.tool.json'`.
Creation neither grants trust nor configures bindings.

Options: `runtime` (`powershell`/`python`), `input`/`output`
(`none`/`text`/`files`/`image`/`audio`), `fileExtensions`, `minFiles`, and `maxFiles`.
Creation's `maxFiles: 0` omits the schema maximum. General templates scaffold only
primary input and output. If a script needs named options, edit its descriptor and
implementation after creation.

For a known PowerToys operation, inspect the entries with a `commandId` returned by `template list`
instead of generating a wrapper script or selecting an executable yourself. For example,
`{"projectName":"Find file usage","input":"none","output":"text","operation":{"commandId":"filelocksmith.query"}}`
uses the same `template create --configure` command to create an editable `action.json`,
its standard descriptor and README. It exposes arguments without defaults and fixes the
catalogue's defaults. Explicit `operation.bindings` can choose typed constants or named
parameter references; exposed names must have matching standard `parameters` declarations.
Creation does not run or approve the operation. Native module deployment and the effective
global sandbox settings still determine whether it can run; never relax them automatically.
Keyboard Manager consumes the resulting ordinary script and needs its required values
configured before a hotkey can run silently.

Editable PowerShell CLI recipes are a different catalogue: use `template cli-list`
and pass the selected `id` as `cliContent`, not `operation.commandId`.

A module CLI template parameter entry has `name`, `schema`, and `required`, for example:

```json
{"name":"limit","schema":{"type":"integer","minimum":1,"default":10},"required":true}
```

Keep defaults typed. Required options need consumer collection or saved/default
values; an auxiliary file option does not replace primary `files` input.

## Validate without execution

```powershell
$json = & $hostPath list --json --include-disabled --include-unconfigured @rootArgs
if ($LASTEXITCODE -ne 0) { throw 'Discovery failed; inspect stderr.' }
$match = @((ConvertFrom-Json -InputObject ($json -join "`n")) |
    Where-Object { $_.entryFullPath -eq $created.entryPath })
if ($match.Count -ne 1) { throw 'Created entry was not uniquely discoverable; inspect stderr.' }
$match | Select-Object id, runtime, io, configurationErrors, trusted
```

Registry errors may appear on stderr even with exit zero. Find the package by
`entryFullPath`; check opaque `id` (not title), runtime, `io`, schemas, defaults,
empty `configurationErrors`, and icon warnings.

Only with execution consent and normal trust, test `run <id> --consumer command-line`
(optional `--set name=value`) or `transform <id> --consumer command-line` with
stdin JSON. Never make `trust approve` an automatic setup step.
