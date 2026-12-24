# pt-workspaces-fixtures.ps1
# Exact-process, owned-tab and temp-file lifecycle helpers for Workspaces verification fixtures.
if (-not (Get-Command New-PtNotepadFixture -ErrorAction Ignore)) { . "$PSScriptRoot\pt-owned-fixtures.ps1" }

function Assert-PtWorkspacesFixtureSession {
    param([Parameter(Mandatory)]$Session)

    if ($Session.PSTypeNames -notcontains 'PowerToys.WorkspacesFixtureSession') {
        throw 'Expected a session created by New-PtWorkspacesFixtureSession.'
    }
}

function New-PtWorkspacesFixtureSession {
    <#
    .SYNOPSIS
    Create an empty per-test-case tracker for exact fixture processes and temp files.

    .EXAMPLE
    $fixtures = New-PtWorkspacesFixtureSession
    try {
        $notepad = Start-PtWorkspacesNotepadFixture -Session $fixtures -Workspace $workspace
        # Drive the test case.
    } finally {
        Stop-PtWorkspacesFixtureSession -Session $fixtures
    }
    #>
    [CmdletBinding()]
    param()

    $session = [pscustomobject]@{
        BaselinePids = [System.Collections.Generic.HashSet[int]]::new()
        Processes = [System.Collections.Generic.List[object]]::new()
        NotepadFixtures = [System.Collections.Generic.List[object]]::new()
        Files = [System.Collections.Generic.HashSet[string]]::new([System.StringComparer]::OrdinalIgnoreCase)
    }
    foreach ($process in Get-Process) {
        $null = $session.BaselinePids.Add($process.Id)
    }

    $session.PSTypeNames.Insert(0, 'PowerToys.WorkspacesFixtureSession')
    return $session
}

function Add-PtWorkspacesFixtureProcess {
    <#
    .SYNOPSIS
    Register an exact fixture PID and its start time, preventing accidental cleanup after PID reuse.
    #>
    [CmdletBinding()]
    param(
        [Parameter(Mandatory)]$Session,
        [Parameter(Mandatory)][int]$Id
    )

    Assert-PtWorkspacesFixtureSession -Session $Session
    $process = Get-Process -Id $Id -ErrorAction Stop
    if ($process.ProcessName -eq 'notepad') { throw 'Use the owned Notepad tab fixture, not process cleanup.' }
    if ($Session.BaselinePids.Contains($process.Id)) {
        throw "Refusing to register pre-existing process PID $($process.Id) as a disposable fixture."
    }

    $record = [pscustomobject]@{
        Id = $process.Id
        StartTimeUtc = $process.StartTime.ToUniversalTime()
    }

    $alreadyTracked = $Session.Processes | Where-Object {
        $_.Id -eq $record.Id -and $_.StartTimeUtc -eq $record.StartTimeUtc
    }
    if (-not $alreadyTracked) {
        $Session.Processes.Add($record)
    }

    return $process
}

function Add-PtWorkspacesFixtureFile {
    <#
    .SYNOPSIS
    Register one exact disposable file for removal during case cleanup.
    #>
    [CmdletBinding()]
    param(
        [Parameter(Mandatory)]$Session,
        [Parameter(Mandatory)][string]$Path
    )

    Assert-PtWorkspacesFixtureSession -Session $Session
    $fullPath = [System.IO.Path]::GetFullPath($Path)
    $null = $Session.Files.Add($fullPath)
    return $fullPath
}

function Start-PtWorkspacesNotepadFixture {
    <#
    .SYNOPSIS
    Track the actual Notepad tab, never the launcher or shared host process.
    #>
    [CmdletBinding()]
    param(
        [Parameter(Mandatory)]$Session,
        [string]$Content = 'PowerToys Workspaces fixture',
        [string]$Workspace = $env:TEMP
    )

    Assert-PtWorkspacesFixtureSession -Session $Session
    if (Get-Process -Name notepad -ErrorAction SilentlyContinue) {
        throw 'Notepad is already running. Use a different isolated fixture rather than sharing a user process.'
    }

    $fixture = New-PtNotepadFixture -Workspace $Workspace -Content $Content
    $Session.NotepadFixtures.Add($fixture)
    return [pscustomobject]@{
        Path = $fixture.Path
        ProcessId = $fixture.Identity.processId
        Hwnd = $fixture.Identity.hwnd
        ReceiptPath = $fixture.ReceiptPath
    }
}

function Stop-PtWorkspacesFixtureSession {
    <#
    .SYNOPSIS
    Release owned Notepad tabs separately, then close registered processes and remove files.
    #>
    [CmdletBinding()]
    param(
        [Parameter(Mandatory)]$Session,
        [int]$GracePeriodMilliseconds = 2000
    )

    Assert-PtWorkspacesFixtureSession -Session $Session
    $closed = 0
    $forced = 0
    $removedFiles = 0
    $failures = [System.Collections.Generic.List[Exception]]::new()

    foreach ($fixture in @($Session.NotepadFixtures)) {
        try {
            Remove-PtNotepadFixture -Fixture $fixture -ErrorAction Stop | Out-Null
            $null = $Session.NotepadFixtures.Remove($fixture)
            $removedFiles++
        } catch { $failures.Add($_.Exception) }
    }

    foreach ($record in @($Session.Processes)) {
        try {
            $process = Get-Process -Id $record.Id -ErrorAction SilentlyContinue
            if ($process -and $process.StartTime.ToUniversalTime() -eq $record.StartTimeUtc) {
                if ($process.MainWindowHandle -ne [IntPtr]::Zero) {
                    $null = $process.CloseMainWindow()
                    $null = $process.WaitForExit($GracePeriodMilliseconds)
                }

                $survivor = Get-Process -Id $record.Id -ErrorAction SilentlyContinue
                if ($survivor -and $survivor.StartTime.ToUniversalTime() -eq $record.StartTimeUtc) {
                    $survivor.Kill()
                    $survivor.WaitForExit()
                    $forced++
                } else {
                    $closed++
                }
            }
            $null = $Session.Processes.Remove($record)
        } catch { $failures.Add($_.Exception) }
    }

    foreach ($path in @($Session.Files)) {
        try {
            if (Test-Path -LiteralPath $path -PathType Leaf -ErrorAction Stop) {
                Remove-Item -LiteralPath $path -Force -ErrorAction Stop
                $removedFiles++
            }
            $null = $Session.Files.Remove($path)
        } catch { $failures.Add($_.Exception) }
    }

    if ($failures.Count) { throw [AggregateException]::new('Workspaces fixture cleanup incomplete.', $failures) }
    return [pscustomobject]@{
        ClosedProcesses = $closed
        ForcedProcesses = $forced
        RemovedFiles = $removedFiles
    }
}
