# scripts/pt-admin-probe.ps1
# Verify the current session is elevated AND that PT runner inherits the admin token.

function Initialize-PtAdminProbeNative {
if (-not ('PtTok' -as [type])) {
    Add-Type -TypeDefinition @'
        using System;
        using System.Runtime.InteropServices;
        public static class PtTok {
            [DllImport("advapi32.dll", SetLastError=true)]
            public static extern bool OpenProcessToken(IntPtr h, uint da, out IntPtr t);
            [DllImport("advapi32.dll", SetLastError=true)]
            public static extern bool GetTokenInformation(IntPtr t, uint c, IntPtr ti, uint l, out uint rl);
            [DllImport("kernel32.dll")] public static extern IntPtr GetCurrentProcess();
            [DllImport("kernel32.dll")] public static extern IntPtr OpenProcess(uint da, bool inh, int pid);
            [DllImport("kernel32.dll")] public static extern bool CloseHandle(IntPtr h);
        }
'@
}
}

function Test-PtAdmin {
    <#
    .SYNOPSIS
    Check whether the current session is elevated by reading the process token's TokenElevation
    information class (20). Returns $true if elevated.
    #>
    [CmdletBinding()] param()
    Initialize-PtAdminProbeNative
    $t = [IntPtr]::Zero
    [PtTok]::OpenProcessToken([PtTok]::GetCurrentProcess(), 8, [ref]$t) | Out-Null
    $ti = [Runtime.InteropServices.Marshal]::AllocHGlobal(4)
    $rl = 0
    try {
        [PtTok]::GetTokenInformation($t, 20, $ti, 4, [ref]$rl) | Out-Null
        return ([Runtime.InteropServices.Marshal]::ReadInt32($ti) -eq 1)
    } finally {
        [Runtime.InteropServices.Marshal]::FreeHGlobal($ti)
        [PtTok]::CloseHandle($t) | Out-Null
    }
}

function Test-ProcessElevated {
    <#
    .SYNOPSIS
    Check whether a specific PID is elevated (TokenElevation = 1).
    #>
    [CmdletBinding()] param([Parameter(Mandatory)][int]$ProcessId)
    Initialize-PtAdminProbeNative
    $proc = [PtTok]::OpenProcess(0x1000, $false, $ProcessId)  # PROCESS_QUERY_LIMITED_INFORMATION
    if ($proc -eq [IntPtr]::Zero) { return $null }
    try {
        $t = [IntPtr]::Zero
        if (-not [PtTok]::OpenProcessToken($proc, 8, [ref]$t)) { return $null }
        try {
            $ti = [Runtime.InteropServices.Marshal]::AllocHGlobal(4)
            $rl = 0
            try {
                if (-not [PtTok]::GetTokenInformation($t, 20, $ti, 4, [ref]$rl)) { return $null }
                return ([Runtime.InteropServices.Marshal]::ReadInt32($ti) -eq 1)
            } finally { [Runtime.InteropServices.Marshal]::FreeHGlobal($ti) }
        } finally { [PtTok]::CloseHandle($t) | Out-Null }
    } finally { [PtTok]::CloseHandle($proc) | Out-Null }
}

function Test-PtRunnerAdmin {
    <#
    .SYNOPSIS
    Check whether the PT runner (PowerToys.exe) is currently running elevated.
    .OUTPUTS
    PSCustomObject with .Found (bool), .Pid (int), .Elevated (bool|$null)
    #>
    $pt = Get-Process PowerToys -ErrorAction SilentlyContinue | Select-Object -First 1
    if (-not $pt) { return [pscustomobject]@{ Found=$false; Pid=$null; Elevated=$null } }
    [pscustomobject]@{
        Found    = $true
        Pid      = $pt.Id
        Elevated = (Test-ProcessElevated -ProcessId $pt.Id)
    }
}

#region Medium-IL (non-elevated) process launch
# De-elevation: launch a process at MEDIUM integrity (non-elevated) from an
# already-elevated agent shell. Needed for tests that assert elevation-dependent
# visibility (e.g. File Locksmith L649/L650: a non-elevated module must NOT see
# higher-integrity processes; an elevated one must).
#
# The drive-stack in SKILL.md only covers gaining MORE privilege. De-elevation is the
# opposite problem: from a High-IL shell you cannot simply CreateProcess a Medium-IL
# child. The robust, dependency-free way is a one-shot Scheduled Task registered with
# RunLevel=Limited + LogonType=Interactive, which lands on the logged-on user's desktop
# at their filtered (medium) token. (The classic explorer-shell-injection trick is more
# fragile across sessions.)
#
# Functions:
#   Start-PtNonElevated -Exe <path> [-Arguments <str>]            -> launches a GUI/console exe non-elevated, returns the spawned PID(s)
#   Invoke-PtNonElevatedCapture -Exe <path> -Arguments <str> -OutFile <path>  -> runs a console exe non-elevated, redirects stdout/err to a file, waits, returns the file path
#
# Verify elevation of the result with Test-ProcessElevated (scripts/pt-admin-probe.ps1).

function Start-PtNonElevated {
    [CmdletBinding()]
    param(
        [Parameter(Mandatory)][string]$Exe,
        [string]$Arguments = '',
        [int]$WaitSeconds = 5,
        [string]$MatchProcessName  # optional: base name to enumerate spawned PIDs (e.g. 'PowerToys.FileLocksmithUI')
    )
    if (-not (Test-Path $Exe)) { throw "Exe not found: $Exe" }
    $taskName = "PtNonElev_$([guid]::NewGuid().ToString('N').Substring(0,8))"
    $before = @()
    if ($MatchProcessName) { $before = @(Get-Process -Name $MatchProcessName -EA SilentlyContinue | Select-Object -Expand Id) }
    try {
        $action = if ([string]::IsNullOrWhiteSpace($Arguments)) {
            New-ScheduledTaskAction -Execute $Exe
        } else {
            New-ScheduledTaskAction -Execute $Exe -Argument $Arguments
        }
        $principal = New-ScheduledTaskPrincipal -UserId "$env:USERDOMAIN\$env:USERNAME" -RunLevel Limited -LogonType Interactive
        Register-ScheduledTask -TaskName $taskName -Action $action -Principal $principal -Force | Out-Null
        Start-ScheduledTask -TaskName $taskName
        Start-Sleep -Seconds $WaitSeconds
        if ($MatchProcessName) {
            $after = @(Get-Process -Name $MatchProcessName -EA SilentlyContinue | Select-Object -Expand Id)
            return ($after | Where-Object { $_ -notin $before })
        }
        return $null
    }
    finally {
        Unregister-ScheduledTask -TaskName $taskName -Confirm:$false -EA SilentlyContinue
    }
}

function Invoke-PtNonElevatedCapture {
    [CmdletBinding()]
    param(
        [Parameter(Mandatory)][string]$Exe,
        [string]$Arguments = '',
        [Parameter(Mandatory)][string]$OutFile,
        [int]$TimeoutSeconds = 30
    )
    if (-not (Test-Path $Exe)) { throw "Exe not found: $Exe" }
    Remove-Item $OutFile -EA SilentlyContinue
    $wrap = [IO.Path]::ChangeExtension($OutFile, '.cmd')
    "`"$Exe`" $Arguments > `"$OutFile`" 2>&1" | Set-Content -Encoding ascii $wrap
    $taskName = "PtNonElev_$([guid]::NewGuid().ToString('N').Substring(0,8))"
    try {
        $action    = New-ScheduledTaskAction -Execute 'cmd.exe' -Argument "/c `"$wrap`""
        $principal = New-ScheduledTaskPrincipal -UserId "$env:USERDOMAIN\$env:USERNAME" -RunLevel Limited -LogonType Interactive
        Register-ScheduledTask -TaskName $taskName -Action $action -Principal $principal -Force | Out-Null
        Start-ScheduledTask -TaskName $taskName
        $deadline = (Get-Date).AddSeconds($TimeoutSeconds)
        do { Start-Sleep 1; $info = Get-ScheduledTaskInfo -TaskName $taskName }
        while ($info.LastTaskResult -eq 267009 -and (Get-Date) -lt $deadline)   # 267009 = task still running
        Start-Sleep 1
        return $OutFile
    }
    finally {
        Unregister-ScheduledTask -TaskName $taskName -Confirm:$false -EA SilentlyContinue
        Remove-Item $wrap -EA SilentlyContinue
    }
}
#endregion
