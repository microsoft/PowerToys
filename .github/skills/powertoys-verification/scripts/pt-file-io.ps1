# Read live settings without denying the product's writer, plus shared local file-safety primitives.

function Read-PtSharedFileBytes {
    <#.SYNOPSIS
    Read through a handle that permits concurrent read/write/delete. This is not an atomic snapshot.
    #>
    param([Parameter(Mandatory)][string]$Path)
    $stream = [IO.File]::Open($Path, [IO.FileMode]::Open, [IO.FileAccess]::Read,
        ([IO.FileShare]::ReadWrite -bor [IO.FileShare]::Delete))
    try {
        $buffer = [IO.MemoryStream]::new()
        try {
            $stream.CopyTo($buffer)
            return ,$buffer.ToArray()
        } finally { $buffer.Dispose() }
    } finally { $stream.Dispose() }
}

function Read-PtSharedFileText {
    <#.SYNOPSIS
    Read UTF-8/BOM-identified text with live-writer sharing; malformed encoding remains an error.
    #>
    param([Parameter(Mandatory)][string]$Path)
    $bytes = Read-PtSharedFileBytes -Path $Path
    $memory = [IO.MemoryStream]::new($bytes, $false)
    try {
        $reader = [IO.StreamReader]::new($memory, [Text.UTF8Encoding]::new($false, $true), $true)
        try { $reader.ReadToEnd() } finally { $reader.Dispose() }
    } finally { $memory.Dispose() }
}

function Get-PtSha256Hex {
    <#.SYNOPSIS Compute uppercase SHA-256 hex digest for a byte array or file path. #>
    [CmdletBinding(DefaultParameterSetName='Bytes')]
    param(
        [Parameter(Mandatory,ParameterSetName='Bytes')][byte[]]$Bytes,
        [Parameter(Mandatory,ParameterSetName='Path')][string]$Path
    )
    $data = if ($PSCmdlet.ParameterSetName -eq 'Path') { [IO.File]::ReadAllBytes($Path) } else { $Bytes }
    [Convert]::ToHexString([Security.Cryptography.SHA256]::HashData($data))
}

function Assert-PtLocalSafePath {
    <#.SYNOPSIS Reject UNC paths, non-canonical paths, and reparse points along the path hierarchy. #>
    param([Parameter(Mandatory)][string]$Path)
    $full = [IO.Path]::GetFullPath($Path)
    if ($full.StartsWith('\\') -or $full -cne $Path) { throw "Paths must be absolute local canonical paths: $Path" }
    for ($part = $full; $part; $part = [IO.Path]::GetDirectoryName($part)) {
        if ((Test-Path -LiteralPath $part) -and
            ((Get-Item -LiteralPath $part -Force -ErrorAction Stop).Attributes -band [IO.FileAttributes]::ReparsePoint)) {
            throw "Reparse point path is not permitted: $part"
        }
    }
}

function Write-PtAtomicText {
    <#.SYNOPSIS Publish UTF-8 text by same-directory rename. Use -Create for one-shot receipts. #>
    param([Parameter(Mandatory)][string]$Path, [Parameter(Mandatory)][AllowEmptyString()][string]$Content, [switch]$Create)
    $dir = [IO.Path]::GetDirectoryName($Path)
    if ($dir -and -not [IO.Directory]::Exists($dir)) { [IO.Directory]::CreateDirectory($dir) | Out-Null }
    $tmp = "$Path.$([guid]::NewGuid().ToString('N')).tmp"
    try {
        [IO.File]::WriteAllText($tmp, $Content, [Text.UTF8Encoding]::new($false))
        [IO.File]::Move($tmp, $Path, (-not $Create))
    } finally {
        if ([IO.File]::Exists($tmp)) { [IO.File]::Delete($tmp) }
    }
}

function Get-PtSettings {
    <#.SYNOPSIS Read master PowerToys settings.json (enabled flags, run_elevated, theme, language). #>
    $f = "$env:LOCALAPPDATA\Microsoft\PowerToys\settings.json"
    if (-not (Test-Path $f)) { return $null }
    ConvertFrom-PtReportJson (Read-PtSharedFileText -Path $f)
}

function Get-PtModuleSettings {
    <#.SYNOPSIS Read a module's settings.json under %LOCALAPPDATA%\Microsoft\PowerToys\<ModuleDir>. #>
    param([Parameter(Mandatory)][string]$ModuleDir)
    $f = "$env:LOCALAPPDATA\Microsoft\PowerToys\$ModuleDir\settings.json"
    if (-not (Test-Path $f)) { return $null }
    ConvertFrom-PtReportJson (Read-PtSharedFileText -Path $f)
}

function Get-PtRunnerLogTail {
    <#.SYNOPSIS Tail the latest PowerToys runner-log_<date>.log for lines matching -Pattern. #>
    param([string]$Pattern = '.*', [int]$TailLines = 50)
    $log = Get-ChildItem "$env:LOCALAPPDATA\Microsoft\PowerToys\RunnerLogs" -Filter 'runner-log_*.log' -EA SilentlyContinue |
           Sort-Object LastWriteTime -Descending | Select-Object -First 1
    if (-not $log) { return @() }
    Get-Content $log.FullName -Tail $TailLines -EA SilentlyContinue | Where-Object { $_ -match $Pattern }
}
