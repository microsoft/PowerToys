#requires -Version 7.2
<#
.SYNOPSIS
Command Not Found module verification helpers: OneDrive-safe $PROFILE snapshotting,
header-scoped Settings UIA button lookup, log observation, and fresh PowerShell 7
FeedbackProvider session checks.
.NOTES
Observations and restoration receipts only; never embeds PASS/FAIL verdicts or discloses
private user $PROFILE contents. Top-level code is definitions-only (no import-time side effects).
#>

function Initialize-PtCommandNotFoundNative {
    if (-not ('PtCnfFileNative' -as [type])) {
        Add-Type -TypeDefinition @'
using System;
using System.ComponentModel;
using System.IO;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

public static class PtCnfFileNative {
    [StructLayout(LayoutKind.Sequential)]
    private struct FILE_DISPOSITION_INFO { public byte DeleteFile; }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern SafeFileHandle CreateFileW(
        string lpFileName, uint dwDesiredAccess, uint dwShareMode,
        IntPtr lpSecurityAttributes, uint dwCreationDisposition,
        uint dwFlagsAndAttributes, IntPtr hTemplateFile);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool SetFileInformationByHandle(
        SafeFileHandle hFile, int FileInformationClass,
        ref FILE_DISPOSITION_INFO lpFileInformation, int dwBufferSize);

    public static bool DeleteIfShaMatches(string path, Func<byte[], string> hashFn, string expectedSha256, out string actualSha256) {
        // GENERIC_READ (0x80000000) | DELETE (0x00010000), dwShareMode = 0 (exclusive: blocks concurrent read/write/rename/replace).
        using (var handle = CreateFileW(path, 0x80010000u, 0u, IntPtr.Zero, 3u, 0x00000080u, IntPtr.Zero)) {
            if (handle.IsInvalid) throw new Win32Exception(Marshal.GetLastWin32Error(), "Cannot open file exclusively for guarded deletion: " + path);
            using (var fs = new FileStream(handle, FileAccess.Read))
            using (var ms = new MemoryStream()) {
                fs.CopyTo(ms);
                actualSha256 = hashFn(ms.ToArray());
                if (!string.Equals(actualSha256, expectedSha256, StringComparison.Ordinal)) {
                    return false;
                }
                var disp = new FILE_DISPOSITION_INFO { DeleteFile = 1 };
                if (!SetFileInformationByHandle(handle, 4, ref disp, Marshal.SizeOf<FILE_DISPOSITION_INFO>())) {
                    throw new Win32Exception(Marshal.GetLastWin32Error(), "SetFileInformationByHandle(FileDispositionInfo) failed for: " + path);
                }
                return true;
            }
        }
    }
}
'@ -ErrorAction Stop
    }
}

function Initialize-PtCommandNotFoundConPty {
    if (-not ('PtCnfConPtyNative' -as [type])) {
        Add-Type -TypeDefinition @'
using System;
using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using Microsoft.Win32.SafeHandles;

public static class PtCnfConPtyNative {
    [StructLayout(LayoutKind.Sequential)] private struct COORD { public short X; public short Y; }
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)] private struct STARTUPINFO {
        public int cb; public string lpReserved; public string lpDesktop; public string lpTitle;
        public int dwX, dwY, dwXSize, dwYSize, dwXCountChars, dwYCountChars, dwFillAttribute, dwFlags;
        public short wShowWindow, cbReserved2; public IntPtr lpReserved2;
        public IntPtr hStdInput, hStdOutput, hStdError;
    }
    [StructLayout(LayoutKind.Sequential)] private struct STARTUPINFOEX {
        public STARTUPINFO StartupInfo;
        public IntPtr lpAttributeList;
    }
    [StructLayout(LayoutKind.Sequential)] private struct PROCESS_INFORMATION {
        public IntPtr hProcess; public IntPtr hThread; public int dwProcessId; public int dwThreadId;
    }
    [StructLayout(LayoutKind.Sequential)] private struct SECURITY_ATTRIBUTES {
        public int nLength; public IntPtr lpSecurityDescriptor; public int bInheritHandle;
    }

    private const int PROC_THREAD_ATTRIBUTE_PSEUDOCONSOLE = 0x00020016;
    private const uint EXTENDED_STARTUPINFO_PRESENT = 0x00080000;
    private const int STARTF_USESTDHANDLES = 0x00000100;

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool CreatePipe(out SafeFileHandle hReadPipe, out SafeFileHandle hWritePipe, ref SECURITY_ATTRIBUTES lpPipeAttributes, int nSize);
    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern int CreatePseudoConsole(COORD size, SafeFileHandle hInput, SafeFileHandle hOutput, uint dwFlags, out IntPtr phPC);
    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern void ClosePseudoConsole(IntPtr hPC);
    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool InitializeProcThreadAttributeList(IntPtr lpAttributeList, int dwAttributeCount, int dwFlags, ref IntPtr lpSize);
    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool UpdateProcThreadAttribute(IntPtr lpAttributeList, uint dwFlags, IntPtr Attribute, IntPtr lpValue, IntPtr cbSize, IntPtr lpPreviousValue, IntPtr lpReturnSize);
    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern void DeleteProcThreadAttributeList(IntPtr lpAttributeList);
    [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern bool CreateProcessW(string lpApplicationName, StringBuilder lpCommandLine, IntPtr lpProcessAttributes, IntPtr lpThreadAttributes,
        bool bInheritHandles, uint dwCreationFlags, IntPtr lpEnvironment, string lpCurrentDirectory,
        ref STARTUPINFOEX lpStartupInfo, out PROCESS_INFORMATION lpProcessInformation);
    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern uint WaitForSingleObject(IntPtr hHandle, uint dwMilliseconds);
    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool GetExitCodeProcess(IntPtr hProcess, out uint lpExitCode);
    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool TerminateProcess(IntPtr hProcess, uint uExitCode);
    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool CloseHandle(IntPtr hObject);
    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool ReadFile(SafeFileHandle hFile, byte[] lpBuffer, uint nNumberOfBytesToRead, out uint lpNumberOfBytesRead, IntPtr lpOverlapped);
    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool WriteFile(SafeFileHandle hFile, byte[] lpBuffer, uint nNumberOfBytesToWrite, out uint lpNumberOfBytesWritten, IntPtr lpOverlapped);

    public sealed class Result {
        public string RawOutput;
        public int ExitCode;
        public bool TimedOut;
        public int AttemptsUsed;
    }

    public static Result RunInteractiveProbe(string commandLine, string commandToRun, int maxAttempts, int attemptWaitMs, int totalTimeoutMs) {
        var sa = new SECURITY_ATTRIBUTES { nLength = Marshal.SizeOf<SECURITY_ATTRIBUTES>(), bInheritHandle = 0 };
        SafeFileHandle inRead, inWrite, outRead, outWrite;
        if (!CreatePipe(out inRead, out inWrite, ref sa, 0)) throw new Win32Exception(Marshal.GetLastWin32Error(), "CreatePipe(in) failed");
        if (!CreatePipe(out outRead, out outWrite, ref sa, 0)) { inRead.Dispose(); inWrite.Dispose(); throw new Win32Exception(Marshal.GetLastWin32Error(), "CreatePipe(out) failed"); }

        IntPtr hPC = IntPtr.Zero, attrList = IntPtr.Zero;
        var pi = new PROCESS_INFORMATION();
        var sb = new StringBuilder();
        var writeLock = new object();
        int attemptsUsed = 0;
        bool timedOut = false;
        uint exitCode = 0;
        try {
            int hr = CreatePseudoConsole(new COORD { X = 120, Y = 40 }, inRead, outWrite, 0, out hPC);
            if (hr != 0) throw new Win32Exception(hr, "CreatePseudoConsole failed");
            IntPtr size = IntPtr.Zero;
            InitializeProcThreadAttributeList(IntPtr.Zero, 1, 0, ref size);
            attrList = Marshal.AllocHGlobal(size);
            if (!InitializeProcThreadAttributeList(attrList, 1, 0, ref size)) throw new Win32Exception(Marshal.GetLastWin32Error(), "InitializeProcThreadAttributeList failed");
            if (!UpdateProcThreadAttribute(attrList, 0, (IntPtr)PROC_THREAD_ATTRIBUTE_PSEUDOCONSOLE, hPC, (IntPtr)IntPtr.Size, IntPtr.Zero, IntPtr.Zero))
                throw new Win32Exception(Marshal.GetLastWin32Error(), "UpdateProcThreadAttribute failed");

            var si = new STARTUPINFOEX();
            si.StartupInfo.cb = Marshal.SizeOf<STARTUPINFOEX>();
            si.StartupInfo.dwFlags = STARTF_USESTDHANDLES;
            si.lpAttributeList = attrList;
            var cmdBuf = new StringBuilder(commandLine);
            if (!CreateProcessW(null, cmdBuf, IntPtr.Zero, IntPtr.Zero, false, EXTENDED_STARTUPINFO_PRESENT, IntPtr.Zero, null, ref si, out pi))
                throw new Win32Exception(Marshal.GetLastWin32Error(), "CreateProcessW failed");
            inRead.Dispose();
            outWrite.Dispose();

            var reader = new Thread(() => {
                try {
                    byte[] buf = new byte[4096];
                    uint read;
                    while (ReadFile(outRead, buf, (uint)buf.Length, out read, IntPtr.Zero) && read > 0) {
                        string chunk = Encoding.UTF8.GetString(buf, 0, (int)read);
                        lock (sb) { sb.Append(chunk); }
                        if (chunk.Contains("\u001b[6n")) {
                            byte[] resp = Encoding.ASCII.GetBytes("\u001b[1;1R");
                            uint w;
                            lock (writeLock) { WriteFile(inWrite, resp, (uint)resp.Length, out w, IntPtr.Zero); }
                        }
                    }
                } catch { }
            }) { IsBackground = true };
            reader.Start();

            var deadline = DateTime.UtcNow.AddMilliseconds(totalTimeoutMs);
            // Wait for initial prompt before sending commands
            while (DateTime.UtcNow < deadline) {
                Thread.Sleep(250);
                lock (sb) {
                    if (sb.ToString().Contains("PS ")) break;
                }
            }

            for (int i = 1; i <= maxAttempts && DateTime.UtcNow < deadline; i++) {
                attemptsUsed = i;
                byte[] cmdBytes = Encoding.UTF8.GetBytes(commandToRun + "\r");
                uint w;
                lock (writeLock) { WriteFile(inWrite, cmdBytes, (uint)cmdBytes.Length, out w, IntPtr.Zero); }
                var stepDeadline = DateTime.UtcNow.AddMilliseconds(attemptWaitMs);
                bool gotSuggestion = false;
                while (DateTime.UtcNow < stepDeadline && DateTime.UtcNow < deadline) {
                    Thread.Sleep(300);
                    lock (sb) {
                        string cur = sb.ToString();
                        if (cur.Contains("Windows Package Manager - WinGet") && cur.Contains("winget install")) {
                            gotSuggestion = true;
                            break;
                        }
                    }
                }
                if (gotSuggestion) break;
            }

            byte[] exitBytes = Encoding.UTF8.GetBytes("exit\r");
            uint wx;
            lock (writeLock) { WriteFile(inWrite, exitBytes, (uint)exitBytes.Length, out wx, IntPtr.Zero); }
            int remainingMs = Math.Max(3000, (int)(deadline - DateTime.UtcNow).TotalMilliseconds);
            uint wr = WaitForSingleObject(pi.hProcess, (uint)Math.Min(15000, remainingMs));
            if (wr != 0) {
                timedOut = true;
                TerminateProcess(pi.hProcess, 1);
                WaitForSingleObject(pi.hProcess, 3000);
            }
            GetExitCodeProcess(pi.hProcess, out exitCode);
            ClosePseudoConsole(hPC);
            hPC = IntPtr.Zero;
            reader.Join(3000);
        } finally {
            if (hPC != IntPtr.Zero) ClosePseudoConsole(hPC);
            if (attrList != IntPtr.Zero) { DeleteProcThreadAttributeList(attrList); Marshal.FreeHGlobal(attrList); }
            if (pi.hThread != IntPtr.Zero) CloseHandle(pi.hThread);
            if (pi.hProcess != IntPtr.Zero) CloseHandle(pi.hProcess);
            inWrite.Dispose();
            outRead.Dispose();
        }
        string raw;
        lock (sb) { raw = sb.ToString(); }
        return new Result { RawOutput = raw, ExitCode = (int)exitCode, TimedOut = timedOut, AttemptsUsed = attemptsUsed };
    }
}
'@ -ErrorAction Stop
    }
}

function Test-PtCommandNotFoundInteractiveSuggestion {
    <#
    .SYNOPSIS
    Launch a real interactive PowerShell 7 ConsoleHost inside a headless ConPTY (loading the user's real $PROFILE),
    execute an uninstalled command, and return sanitized observations of automatic WinGet suggestion emission
    without exposing raw terminal text or PSReadLine history.
    #>
    [CmdletBinding()]
    param(
        [string]$PwshPath,
        [string]$CommandName,
        [string[]]$CandidateCommands = @('jq', 'fzf', 'bat', 'fd', 'hyperfine'),
        [int]$MaxAttempts = 3,
        [int]$AttemptWaitMs = 5000,
        [int]$TotalTimeoutMs = 45000
    )
    if (-not $PwshPath) {
        $resolved = Resolve-PtCommandNotFoundPwsh
        if (-not $resolved.Found) { throw 'PowerShell 7 executable not found on Machine/User PATH.' }
        $PwshPath = $resolved.Path
    }
    if (-not $CommandName) {
        foreach ($cand in $CandidateCommands) {
            if (-not (Get-Command $cand -ErrorAction SilentlyContinue)) {
                $CommandName = $cand
                break
            }
        }
        if (-not $CommandName) {
            throw 'No uninstalled candidate command found on PATH; pass -CommandName explicitly.'
        }
    }
    Initialize-PtCommandNotFoundConPty
    $ext = [IO.Path]::GetExtension($PwshPath).ToLowerInvariant()
    $cmdLine = if ($ext -in '.cmd', '.bat') {
        $comSpec = if ($env:ComSpec) { $env:ComSpec } else { 'cmd.exe' }
        "`"$comSpec`" /d /c `"`"$PwshPath`" -NoLogo`""
    } else {
        "`"$PwshPath`" -NoLogo"
    }
    $runResult = [PtCnfConPtyNative]::RunInteractiveProbe($cmdLine, $CommandName, $MaxAttempts, $AttemptWaitMs, $TotalTimeoutMs)
    $withNewlines = [regex]::Replace($runResult.RawOutput, '\u001b\[\d+;\d+[Hf]', "`n")
    $clean = [regex]::Replace($withNewlines, '\u001b\[[0-9;?]*[ -/]*[@-~]|\u001b\][^\u0007\u001b]*(?:\u0007|\u001b\\)', '')
    $clean = $clean.Replace("`r", '')
    $suggested = @(
        [regex]::Matches($clean, 'winget install(?:\s+--id)?\s+[A-Za-z0-9._-]+') |
            ForEach-Object { $_.Value.Trim() } | Select-Object -Unique
    )
    [pscustomobject]@{
        PwshPath                 = $PwshPath
        ProbedCommand            = $CommandName
        ExitCode                 = $runResult.ExitCode
        TimedOut                 = $runResult.TimedOut
        AttemptsUsed             = $runResult.AttemptsUsed
        PromptObserved           = [bool]($clean -match 'PS [A-Za-z]:\\')
        CommandNotFoundObserved  = [bool]($clean.Contains('is not recognized as a name of a cmdlet') -or $clean.Contains('CommandNotFoundException'))
        FeedbackBannerObserved   = [bool]$clean.Contains('[Windows Package Manager - WinGet]')
        WinGetSuggestionObserved = [bool]($clean.Contains('[Windows Package Manager - WinGet]') -and $suggested.Count -gt 0)
        SuggestedCommands        = $suggested
    }
}

function Invoke-PtCommandNotFoundPwshProbe {
    param(
        [Parameter(Mandatory)][string]$Executable,
        [Parameter(Mandatory)][string[]]$Arguments,
        [int]$TimeoutMs = 30000
    )
    $psi = New-PtCommandProcessStartInfo -Executable $Executable -Arguments $Arguments -CreateNoWindow
    $proc = [Diagnostics.Process]::Start($psi)
    try {
        $stdoutTask = $proc.StandardOutput.ReadToEndAsync()
        $stderrTask = $proc.StandardError.ReadToEndAsync()
        if (-not $proc.WaitForExit($TimeoutMs)) {
            try { $proc.Kill($true) } catch { try { $proc.Kill() } catch { } }
            [void]$proc.WaitForExit(3000)
            throw "Timed out after ${TimeoutMs}ms waiting for PowerShell child process: $Executable"
        }
        [void][Threading.Tasks.Task]::WaitAll(@($stdoutTask, $stderrTask), 5000)
        return [pscustomobject]@{
            ExitCode = $proc.ExitCode
            Stdout   = if ($stdoutTask.IsCompletedSuccessfully) { $stdoutTask.Result } else { '' }
            Stderr   = if ($stderrTask.IsCompletedSuccessfully) { $stderrTask.Result } else { '' }
        }
    } finally {
        $proc.Dispose()
    }
}

function ConvertTo-PtCommandNotFoundNumericVersion {
    param([string]$VersionText)
    if ([string]::IsNullOrWhiteSpace($VersionText)) { return $null }
    $core = ($VersionText.Trim() -split '[-+]', 2)[0]
    try { return [version]$core } catch { return $null }
}

function Resolve-PtCommandNotFoundPwsh {
    <#
    .SYNOPSIS
    Resolve pwsh.exe (with Settings' version-gated < 7.4 fallback to pwsh-preview.cmd)
    using the same Machine-then-User PATH order as CmdNotFoundViewModel.
    #>
    [CmdletBinding()]
    param()
    $machinePath = [Environment]::GetEnvironmentVariable('PATH', [EnvironmentVariableTarget]::Machine)
    $userPath = [Environment]::GetEnvironmentVariable('PATH', [EnvironmentVariableTarget]::User)
    $combined = (($machinePath ?? '') + ';' + ($userPath ?? '')).Split(';', [StringSplitOptions]::RemoveEmptyEntries)
    $probeCmd = '[pscustomobject]@{ Version = $PSVersionTable.PSVersion.ToString(); Profile = $PROFILE } | ConvertTo-Json -Compress'
    $probeArgs = @('-NoProfile', '-NonInteractive', '-Command', $probeCmd)

    $stableCandidate = $null
    foreach ($dir in $combined) {
        $trimmed = $dir.Trim()
        if (-not $trimmed) { continue }
        $candidate = Join-Path $trimmed 'pwsh.exe'
        if ([IO.File]::Exists($candidate)) {
            $stableCandidate = $candidate
            break
        }
    }

    $stableResult = $null
    if ($stableCandidate) {
        try {
            $res = Invoke-PtCommandNotFoundPwshProbe -Executable $stableCandidate -Arguments $probeArgs -TimeoutMs 15000
            $jsonLine = @($res.Stdout -split "`r?`n" | Where-Object { $_.TrimStart().StartsWith('{') } | Select-Object -Last 1)
            $parsed = if ($jsonLine) { $jsonLine[0] | ConvertFrom-Json } else { $null }
            $verStr = if ($parsed) { [string]$parsed.Version } else { $null }
            $numVer = ConvertTo-PtCommandNotFoundNumericVersion -VersionText $verStr
            $stableResult = [pscustomobject]@{
                Found     = $true
                Path      = $stableCandidate
                IsPreview = $false
                Version   = $verStr
                Profile   = if ($parsed) { [string]$parsed.Profile } else { $null }
                Meets74   = [bool]($numVer -and $numVer -ge [version]'7.4')
            }
            if ($stableResult.Meets74) {
                return [pscustomobject]@{
                    Found     = $true
                    Path      = $stableResult.Path
                    IsPreview = $false
                    Version   = $stableResult.Version
                    Profile   = $stableResult.Profile
                }
            }
        } catch {
            $stableResult = $null
        }
    }

    # Mirror CmdNotFoundViewModel.CheckCommandNotFoundRequirements: fall back to pwsh-preview.cmd
    # when pwsh.exe is absent, fails to run, or reports a version below 7.4.
    foreach ($dir in $combined) {
        $trimmed = $dir.Trim()
        if (-not $trimmed) { continue }
        $preview = Join-Path $trimmed 'pwsh-preview.cmd'
        if (-not [IO.File]::Exists($preview)) { continue }
        try {
            $res = Invoke-PtCommandNotFoundPwshProbe -Executable $preview -Arguments $probeArgs -TimeoutMs 15000
            $jsonLine = @($res.Stdout -split "`r?`n" | Where-Object { $_.TrimStart().StartsWith('{') } | Select-Object -Last 1)
            $parsed = if ($jsonLine) { $jsonLine[0] | ConvertFrom-Json } else { $null }
            $verStr = if ($parsed) { [string]$parsed.Version } else { $null }
            $numVer = ConvertTo-PtCommandNotFoundNumericVersion -VersionText $verStr
            if ($numVer -and $numVer -ge [version]'7.4') {
                return [pscustomobject]@{
                    Found     = $true
                    Path      = $preview
                    IsPreview = $true
                    Version   = $verStr
                    Profile   = if ($parsed) { [string]$parsed.Profile } else { $null }
                }
            }
        } catch { }
    }

    if ($stableResult) {
        return [pscustomobject]@{
            Found     = $true
            Path      = $stableResult.Path
            IsPreview = $false
            Version   = $stableResult.Version
            Profile   = $stableResult.Profile
        }
    }

    [pscustomobject]@{
        Found     = $false
        Path      = $null
        IsPreview = $false
        Version   = $null
        Profile   = $null
    }
}

function ConvertFrom-PtCommandNotFoundProfileBytes {
    param([Parameter(Mandatory)][AllowEmptyCollection()][byte[]]$Bytes)
    if ($Bytes.Length -eq 0) { return '' }
    $memory = [IO.MemoryStream]::new($Bytes, $false)
    try {
        $reader = [IO.StreamReader]::new($memory, [Text.UTF8Encoding]::new($false, $true), $true)
        try { return $reader.ReadToEnd() } finally { $reader.Dispose() }
    } finally {
        $memory.Dispose()
    }
}

function Assert-PtCommandNotFoundLeafRegularFile {
    param([Parameter(Mandatory)][string]$Path)
    if (Test-Path -LiteralPath $Path -PathType Container) {
        throw "Expected a file, not a directory: $Path"
    }
    if ([IO.File]::Exists($Path)) {
        $fi = [IO.FileInfo]::new($Path)
        if ($null -ne $fi.LinkTarget) {
            throw "Leaf profile file is a symbolic link or junction: $Path"
        }
        $attrs = [uint32]$fi.Attributes
        # Reject offline or unhydrated Cloud Files placeholders (Offline | RecallOnOpen | RecallOnDataAccess).
        # Locally hydrated OneDrive Known Folder Move files carry ReparsePoint (0x400) with LinkTarget = null and are supported.
        if (($attrs -band (0x1000u -bor 0x40000u -bor 0x400000u)) -ne 0) {
            throw "Leaf profile file is an unhydrated Cloud Files placeholder: $Path"
        }
    }
}

function Get-PtCommandNotFoundProfileSnapshot {
    <#
    .SYNOPSIS
    Capture exact baseline bytes, existence, SHA256, and non-empty line set of PowerShell 7 $PROFILE.
    Supports hydrated files inside OneDrive Known Folder Move while rejecting leaf symlinks/placeholders.
    When -RecoveryPath is supplied (outside the evidence archive), persists the first captured baseline
    and returns that preserved baseline on resume rather than overwriting it with mutated disk state.
    #>
    [CmdletBinding()]
    param(
        [Parameter(Mandatory)][string]$Path,
        [string]$RecoveryPath
    )
    $fullPath = [IO.Path]::GetFullPath($Path)
    if ($RecoveryPath) {
        $fullRecovery = [IO.Path]::GetFullPath($RecoveryPath)
        Assert-PtReportNoLink $fullRecovery
        if ([IO.File]::Exists($fullRecovery)) {
            $existing = [IO.File]::ReadAllText($fullRecovery) | ConvertFrom-Json
            if ($existing.Schema -cne 'PtCnfProfileRecovery.v1' -or -not $existing.Baseline -or $existing.Baseline.Path -ine $fullPath) {
                throw "Existing Command Not Found recovery file is invalid or targets a different profile: $fullRecovery"
            }
            return $existing.Baseline
        }
    }
    Assert-PtCommandNotFoundLeafRegularFile -Path $fullPath
    $exists = [IO.File]::Exists($fullPath)
    $bytes = [byte[]]@()
    $base64 = $null
    $sha256 = ''
    $nonEmptyLines = @()
    if ($exists) {
        $bytes1 = Read-PtSharedFileBytes -Path $fullPath
        $bytes2 = Read-PtSharedFileBytes -Path $fullPath
        if ($bytes1.Length -ne $bytes2.Length -or [Convert]::ToBase64String($bytes1) -cne [Convert]::ToBase64String($bytes2)) {
            throw "Profile file changed during baseline capture: $fullPath"
        }
        $bytes = $bytes1
        $base64 = [Convert]::ToBase64String($bytes)
        $sha256 = Get-PtReportHash $bytes
        $text = ConvertFrom-PtCommandNotFoundProfileBytes -Bytes $bytes
        $nonEmptyLines = @($text -split "`r?`n" | Where-Object { -not [string]::IsNullOrWhiteSpace($_) })
    }
    $snapshot = [pscustomobject]@{
        Schema        = 'PtCnfProfileSnapshot.v1'
        Path          = $fullPath
        Exists        = $exists
        LengthBytes   = $bytes.Length
        Sha256        = $sha256
        Base64        = $base64
        NonEmptyLines = $nonEmptyLines
    }
    if ($RecoveryPath) {
        $record = [pscustomobject]@{
            Schema   = 'PtCnfProfileRecovery.v1'
            Baseline = $snapshot
            Expected = $snapshot
        }
        Write-PtAtomicText -Path $fullRecovery -Content (ConvertTo-Json $record -Depth 8) -Create
    }
    $snapshot
}

function Save-PtCommandNotFoundExpectedState {
    <#
    .SYNOPSIS
    Update only the validated Expected post-mutation snapshot in a private recovery file without
    altering the immutable original Baseline.
    #>
    [CmdletBinding()]
    param(
        [Parameter(Mandatory)][string]$RecoveryPath,
        [Parameter(Mandatory)]$ExpectedState
    )
    $fullRecovery = [IO.Path]::GetFullPath($RecoveryPath)
    Assert-PtReportNoLink $fullRecovery
    if (-not [IO.File]::Exists($fullRecovery)) {
        throw "Command Not Found recovery file does not exist: $fullRecovery"
    }
    $existing = [IO.File]::ReadAllText($fullRecovery) | ConvertFrom-Json
    if ($existing.Schema -cne 'PtCnfProfileRecovery.v1' -or -not $existing.Baseline) {
        throw "Invalid Command Not Found recovery file: $fullRecovery"
    }
    if ($ExpectedState.Schema -cne 'PtCnfProfileSnapshot.v1' -or $ExpectedState.Path -ine $existing.Baseline.Path) {
        throw 'ExpectedState must be a PtCnfProfileSnapshot.v1 snapshot for the same profile path.'
    }
    $updated = [pscustomobject]@{
        Schema   = 'PtCnfProfileRecovery.v1'
        Baseline = $existing.Baseline
        Expected = $ExpectedState
    }
    Write-PtAtomicText -Path $fullRecovery -Content (ConvertTo-Json $updated -Depth 8)
    $updated
}

function Restore-PtCommandNotFoundProfileSnapshot {
    <#
    .SYNOPSIS
    Conflict-checked byte-exact restoration of PowerShell 7 $PROFILE (including restoring original absence).
    Never consumes the baseline snapshot; safe to inspect and retry on failure.
    #>
    [CmdletBinding()]
    param(
        [Parameter(Mandatory)]$Baseline,
        [Parameter(Mandatory)]$ExpectedState
    )
    if ($Baseline.Schema -cne 'PtCnfProfileSnapshot.v1' -or $ExpectedState.Schema -cne 'PtCnfProfileSnapshot.v1') {
        throw 'Restore-PtCommandNotFoundProfileSnapshot requires PtCnfProfileSnapshot.v1 snapshots.'
    }
    if ($Baseline.Path -ine $ExpectedState.Path) {
        throw 'Baseline and ExpectedState must refer to the same profile path.'
    }
    $path = $Baseline.Path
    Assert-PtCommandNotFoundLeafRegularFile -Path $path

    if ([IO.File]::Exists($path)) {
        if ($Baseline.Exists) {
            $stream = [IO.File]::Open($path, [IO.FileMode]::Open, [IO.FileAccess]::ReadWrite, [IO.FileShare]::None)
            try {
                $buffer = [IO.MemoryStream]::new()
                try {
                    $stream.CopyTo($buffer)
                    $curBytes = $buffer.ToArray()
                } finally { $buffer.Dispose() }
                $curSha = Get-PtReportHash $curBytes
                $matchesBaseline = ($curSha -ceq $Baseline.Sha256)
                $matchesExpected = $ExpectedState.Exists -and ($curSha -ceq $ExpectedState.Sha256)
                if (-not $matchesBaseline -and -not $matchesExpected) {
                    return [pscustomobject]@{
                        Path            = $path
                        Restored        = $false
                        MatchesBaseline = $false
                        Conflict        = $true
                        OriginalExists  = $true
                        CurrentExists   = $true
                        OriginalSha256  = $Baseline.Sha256
                        CurrentSha256   = $curSha
                        Reason          = "Conflict: current file ($curSha) matches neither baseline ($($Baseline.Sha256)) nor expected post-mutation state ($($ExpectedState.Sha256))."
                    }
                }
                if (-not $matchesBaseline) {
                    $origBytes = [Convert]::FromBase64String($Baseline.Base64)
                    $stream.Position = 0
                    $stream.Write($origBytes, 0, $origBytes.Length)
                    $stream.SetLength($origBytes.Length)
                    $stream.Flush($true)
                }
                $stream.Position = 0
                $verifyBuf = [IO.MemoryStream]::new()
                try {
                    $stream.CopyTo($verifyBuf)
                    $afterSha = Get-PtReportHash $verifyBuf.ToArray()
                } finally { $verifyBuf.Dispose() }
                $verified = ($afterSha -ceq $Baseline.Sha256)
                return [pscustomobject]@{
                    Path            = $path
                    Restored        = $verified
                    MatchesBaseline = $verified
                    Conflict        = $false
                    OriginalExists  = $true
                    CurrentExists   = $true
                    OriginalSha256  = $Baseline.Sha256
                    CurrentSha256   = $afterSha
                    Reason          = if ($verified) { 'Profile matches captured baseline.' } else { 'Post-write verification did not match baseline.' }
                }
            } finally {
                $stream.Dispose()
            }
        } else {
            # Open exclusively (dwShareMode = 0, blocking read/write/rename/replace) and delete via handle disposition.
            Initialize-PtCommandNotFoundNative
            $curSha = ''
            $hashFn = [Func[byte[], string]]{ param($b) Get-PtReportHash $b }
            $deleted = [PtCnfFileNative]::DeleteIfShaMatches($path, $hashFn, $(if ($ExpectedState.Exists) { [string]$ExpectedState.Sha256 } else { '' }), [ref]$curSha)
            if (-not $deleted) {
                return [pscustomobject]@{
                    Path            = $path
                    Restored        = $false
                    MatchesBaseline = $false
                    Conflict        = $true
                    OriginalExists  = $false
                    CurrentExists   = $true
                    OriginalSha256  = ''
                    CurrentSha256   = $curSha
                    Reason          = "Conflict: current file ($curSha) does not match expected post-mutation state ($($ExpectedState.Sha256)); refusing to delete."
                }
            }
            $stillExists = [IO.File]::Exists($path)
            $verified = -not $stillExists
            return [pscustomobject]@{
                Path            = $path
                Restored        = $verified
                MatchesBaseline = $verified
                Conflict        = $false
                OriginalExists  = $false
                CurrentExists   = $stillExists
                OriginalSha256  = ''
                CurrentSha256   = ''
                Reason          = if ($verified) { 'Restored original file absence.' } else { 'File still exists after handle-based deletion.' }
            }
        }
    }

    # File currently absent.
    if (-not $Baseline.Exists) {
        return [pscustomobject]@{
            Path            = $path
            Restored        = $true
            MatchesBaseline = $true
            Conflict        = $false
            OriginalExists  = $false
            CurrentExists   = $false
            OriginalSha256  = ''
            CurrentSha256   = ''
            Reason          = 'Profile remains absent as in baseline.'
        }
    }
    if ($ExpectedState.Exists) {
        return [pscustomobject]@{
            Path            = $path
            Restored        = $false
            MatchesBaseline = $false
            Conflict        = $true
            OriginalExists  = $true
            CurrentExists   = $false
            OriginalSha256  = $Baseline.Sha256
            CurrentSha256   = ''
            Reason          = 'Conflict: profile is unexpectedly absent compared to expected post-mutation state.'
        }
    }
    $parent = Split-Path $path -Parent
    if ($parent -and -not (Test-Path -LiteralPath $parent)) {
        New-Item -ItemType Directory -Path $parent -Force | Out-Null
    }
    $origBytes = [Convert]::FromBase64String($Baseline.Base64)
    $createStream = [IO.File]::Open($path, [IO.FileMode]::CreateNew, [IO.FileAccess]::ReadWrite, [IO.FileShare]::None)
    try {
        $createStream.Write($origBytes, 0, $origBytes.Length)
        $createStream.Flush($true)
        $createStream.Position = 0
        $verifyBuf = [IO.MemoryStream]::new()
        try {
            $createStream.CopyTo($verifyBuf)
            $afterSha = Get-PtReportHash $verifyBuf.ToArray()
        } finally { $verifyBuf.Dispose() }
        $verified = ($afterSha -ceq $Baseline.Sha256)
        return [pscustomobject]@{
            Path            = $path
            Restored        = $verified
            MatchesBaseline = $verified
            Conflict        = $false
            OriginalExists  = $true
            CurrentExists   = $true
            OriginalSha256  = $Baseline.Sha256
            CurrentSha256   = $afterSha
            Reason          = if ($verified) { 'Recreated profile matching captured baseline.' } else { 'Post-create verification did not match baseline.' }
        }
    } finally {
        $createStream.Dispose()
    }
}

function Get-PtCommandNotFoundProfileState {
    <#
    .SYNOPSIS
    Inspect privacy-safe Command Not Found registration markers in PowerShell 7 $PROFILE
    without disclosing private user profile lines.
    #>
    [CmdletBinding()]
    param(
        [Parameter(Mandatory)][string]$Path,
        [string[]]$BaselineNonEmptyLines = @()
    )
    $fullPath = [IO.Path]::GetFullPath($Path)
    Assert-PtCommandNotFoundLeafRegularFile -Path $fullPath
    $exists = [IO.File]::Exists($fullPath)
    $bytes = if ($exists) { Read-PtSharedFileBytes -Path $fullPath } else { [byte[]]@() }
    $sha256 = if ($exists) { Get-PtReportHash $bytes } else { '' }
    $text = if ($exists) { ConvertFrom-PtCommandNotFoundProfileBytes -Bytes $bytes } else { '' }
    $lines = @(if ($exists) { $text -split "`r?`n" })
    $expectedLines = @($BaselineNonEmptyLines | Where-Object { -not [string]::IsNullOrWhiteSpace($_) })
    $allBaselineIntact = $true
    $searchIndex = 0
    foreach ($bl in $expectedLines) {
        $matched = $false
        while ($searchIndex -lt $lines.Count) {
            if ($lines[$searchIndex] -ceq $bl) {
                $matched = $true
                $searchIndex++
                break
            }
            $searchIndex++
        }
        if (-not $matched) {
            $allBaselineIntact = $false
            break
        }
    }
    [pscustomobject]@{
        Path                   = $fullPath
        Exists                 = $exists
        LengthBytes            = $bytes.Length
        Sha256                 = $sha256
        CurrentGuidMarkerCount = ([regex]::Matches($text, 'f45873b3-b655-43a6-b217-97c00aa0db58')).Count
        LegacyGuidMarkerCount  = ([regex]::Matches($text, '34de4b3d-13a8-4540-b76d-b9e8d3851756')).Count
        HasCurrentImport       = [bool]($text -match 'Import-Module\s+-Name\s+Microsoft\.WinGet\.CommandNotFound')
        HasLegacyPsd1Import    = [bool]($text -match 'Import-Module\s+.*WinGetCommandNotFound\.psd1')
        AllBaselineLinesIntact = $allBaselineIntact
    }
}

function Find-PtCommandNotFoundHeaderAction {
    <#
    .SYNOPSIS
    Locate the Command Not Found SettingsExpander header action button (Install or Uninstall)
    while excluding Install buttons inside prerequisite SettingsCards.
    #>
    [CmdletBinding()]
    param(
        [Parameter(Mandatory)][long]$Hwnd,
        [Parameter(Mandatory)][string]$Name,
        [switch]$SkipRecording
    )
    $winappArgs = @('inspect', 'CmdNotFoundEnable', '-w', "$Hwnd", '--depth', '5', '--json')
    $raw = if ($SkipRecording) {
        Invoke-PtWinApp -Arguments $winappArgs -SkipRecording
    } else {
        Invoke-PtWinApp -Arguments $winappArgs
    }
    $tree = $raw | ConvertFrom-Json
    $matches = [System.Collections.Generic.List[object]]::new()
    function Walk-CnfNode($node, [bool]$insidePrereqCard) {
        if (-not $node) { return }
        $aid = if ($node.PSObject.Properties['automationId']) { [string]$node.automationId } else { '' }
        $isPrereq = $insidePrereqCard -or ($aid -in 'CmdNotFoundPowerShellDetection', 'CmdNotFoundWinGetClientDetection')
        $type = if ($node.PSObject.Properties['type']) { [string]$node.type } else { '' }
        $nodeName = if ($node.PSObject.Properties['name']) { [string]$node.name } else { '' }
        if (-not $isPrereq -and $nodeName -eq $Name -and $type -in 'Button', 'Hyperlink') {
            $matches.Add([pscustomobject]@{
                Name         = $nodeName
                Type         = $type
                Selector     = [string]$node.selector
                IsEnabled    = [bool]$node.isEnabled
                IsOffscreen  = [bool]$node.isOffscreen
                IsInvokable  = [bool]$node.isInvokable
            })
        }
        if ($node.PSObject.Properties['children'] -and $node.children) {
            foreach ($child in $node.children) {
                Walk-CnfNode $child $isPrereq
            }
        }
    }
    $roots = if ($tree.PSObject.Properties['windows'] -and $tree.windows) {
        @($tree.windows | ForEach-Object { $_.elements })
    } else {
        @($tree)
    }
    foreach ($root in $roots) {
        Walk-CnfNode $root $false
    }
    return @($matches)
}

function Get-PtCommandNotFoundLogs {
    <#
    .SYNOPSIS
    Read the Command Not Found Settings page read-only Installation logs TextBox value.
    #>
    [CmdletBinding()]
    param(
        [Parameter(Mandatory)][long]$Hwnd,
        [string]$LabelName = 'Installation logs',
        [switch]$SkipRecording
    )
    $winappArgs = @('get-value', $LabelName, '--type', 'Edit', '-w', "$Hwnd", '--json')
    $raw = if ($SkipRecording) {
        Invoke-PtWinApp -Arguments $winappArgs -SkipRecording
    } else {
        Invoke-PtWinApp -Arguments $winappArgs
    }
    $parsed = $raw | ConvertFrom-Json
    if ($parsed.PSObject.Properties['text']) { return [string]$parsed.text }
    if ($parsed.PSObject.Properties['value']) { return [string]$parsed.value }
    return [string]$raw
}

function Test-PtCommandNotFoundSession {
    <#
    .SYNOPSIS
    Launch a fresh PowerShell 7 session that loads the user's real $PROFILE and observe startup
    errors, Microsoft.WinGet.CommandNotFound module load, WinGet FeedbackProvider registration,
    and package suggestion output for an uninstalled command.
    #>
    [CmdletBinding()]
    param(
        [string]$PwshPath,
        [string[]]$CandidateCommands = @('jq', 'fzf', 'bat', 'fd', 'hyperfine', 'atom', 'powertoys'),
        [int]$MaxAttempts = 4,
        [int]$RetryDelaySeconds = 2,
        [int]$FeedbackTimeoutMs = 15000
    )
    if (-not $PwshPath) {
        $resolved = Resolve-PtCommandNotFoundPwsh
        if (-not $resolved.Found) { throw 'PowerShell 7 executable not found on Machine/User PATH.' }
        $PwshPath = $resolved.Path
    }
    $candLiteral = ($CandidateCommands | ForEach-Object { "'" + ($_.Replace("'", "''")) + "'" }) -join ','
    $probeScript = @"
`$ErrorActionPreference = 'Continue'
`$startupErrorCategories = @(`$Error | ForEach-Object { [string]`$_.CategoryInfo.Category })
`$mod = Get-Module -Name Microsoft.WinGet.CommandNotFound | Select-Object -First 1
`$sm = [System.Management.Automation.Subsystem.SubsystemManager]
`$mi = (`$sm.GetMethods([Reflection.BindingFlags]'Public,NonPublic,Static') | Where-Object { `$_.Name -eq 'GetSubsystems' -and `$_.IsGenericMethodDefinition } | Select-Object -First 1).MakeGenericMethod([System.Management.Automation.Subsystem.Feedback.IFeedbackProvider])
`$providers = @(`$mi.Invoke(`$null, @()))
`$wg = `$providers | Where-Object { `$_.Id -eq [guid]'09cd038b-a75f-4d91-8f71-f29e1ab480dc' -or `$_.Name -like '*WinGet*' } | Select-Object -First 1
`$chosen = `$null
foreach (`$c in @($candLiteral)) {
    if (-not (Get-Command `$c -ErrorAction SilentlyContinue)) {
        `$chosen = `$c
        break
    }
}
`$header = `$null
`$actions = @()
`$attemptsUsed = 0
`$fbError = `$null
if (`$wg -and `$chosen) {
    `$errRec = `$null
    try { & `$chosen 2>`$null } catch { `$errRec = `$_ }
    `$ctor = [System.Management.Automation.Subsystem.Feedback.FeedbackContext].GetConstructors([Reflection.BindingFlags]'Public,NonPublic,Instance') | Where-Object { `$_.GetParameters().Count -eq 4 } | Select-Object -First 1
    `$cwd = `$ExecutionContext.SessionState.Path.CurrentLocation
    `$ctx = `$ctor.Invoke(@(
        [System.Management.Automation.Subsystem.Feedback.FeedbackTrigger]::CommandNotFound,
        `$chosen,
        `$cwd,
        `$errRec
    ))
    for (`$i = 1; `$i -le $MaxAttempts; `$i++) {
        `$attemptsUsed = `$i
        `$cts = [System.Threading.CancellationTokenSource]::new($FeedbackTimeoutMs)
        try {
            `$item = `$wg.GetFeedback(`$ctx, `$cts.Token)
            if (`$item) {
                `$header = [string]`$item.Header
                if (`$item.RecommendedActions) { `$actions = @(`$item.RecommendedActions | ForEach-Object { [string]`$_ }) }
                break
            }
        } catch {
            `$fbError = `$_.Exception.GetType().FullName
        } finally {
            `$cts.Dispose()
        }
        if (`$i -lt $MaxAttempts) { Start-Sleep -Seconds $RetryDelaySeconds }
    }
}
[pscustomobject]@{
    PwshVersion              = `$PSVersionTable.PSVersion.ToString()
    StartupErrorCount        = `$startupErrorCategories.Count
    StartupErrorCategories   = `$startupErrorCategories
    ModuleLoaded             = [bool]`$mod
    ModuleVersion            = if (`$mod) { `$mod.Version.ToString() } else { `$null }
    WinGetProviderRegistered = [bool]`$wg
    WinGetProviderId         = if (`$wg) { `$wg.Id.ToString() } else { `$null }
    ProbedCommand            = `$chosen
    FeedbackReceived         = [bool](`$header -and `$actions.Count -gt 0)
    FeedbackHeader           = `$header
    RecommendedActions       = `$actions
    AttemptsUsed             = `$attemptsUsed
    FeedbackErrorType        = `$fbError
} | ConvertTo-Json -Depth 4 -Compress
"@
    $encoded = [Convert]::ToBase64String([Text.Encoding]::Unicode.GetBytes($probeScript))
    $timeoutMs = [Math]::Max(60000, ($MaxAttempts * ($FeedbackTimeoutMs + ($RetryDelaySeconds * 1000))) + 15000)
    $procResult = Invoke-PtCommandNotFoundPwshProbe -Executable $PwshPath -Arguments @('-NoLogo', '-NonInteractive', '-EncodedCommand', $encoded) -TimeoutMs $timeoutMs
    $stdout = $procResult.Stdout
    $stderr = $procResult.Stderr
    $jsonLine = @($stdout -split "`r?`n" | Where-Object { $_.TrimStart().StartsWith('{') } | Select-Object -Last 1)
    if (-not $jsonLine) {
        $stderrBytes = [Text.Encoding]::UTF8.GetByteCount($stderr)
        throw "Child PowerShell 7 probe produced no JSON output (exitCode=$($procResult.ExitCode), stderrBytes=$stderrBytes)."
    }
    $obj = $jsonLine[0] | ConvertFrom-Json
    [pscustomobject]@{
        PwshPath                 = $PwshPath
        PwshVersion              = $obj.PwshVersion
        ExitCode                 = [int]$procResult.ExitCode
        StartupErrorCount        = [int]$obj.StartupErrorCount
        StartupErrorCategories   = @($obj.StartupErrorCategories)
        ModuleLoaded             = [bool]$obj.ModuleLoaded
        ModuleVersion            = $obj.ModuleVersion
        WinGetProviderRegistered = [bool]$obj.WinGetProviderRegistered
        WinGetProviderId         = $obj.WinGetProviderId
        ProbedCommand            = $obj.ProbedCommand
        FeedbackReceived         = [bool]$obj.FeedbackReceived
        FeedbackHeader           = $obj.FeedbackHeader
        RecommendedActions       = @($obj.RecommendedActions)
        AttemptsUsed             = [int]$obj.AttemptsUsed
        FeedbackErrorType        = $obj.FeedbackErrorType
        HasStderr                = -not [string]::IsNullOrWhiteSpace($stderr)
        StderrByteCount          = [Text.Encoding]::UTF8.GetByteCount($stderr)
    }
}
