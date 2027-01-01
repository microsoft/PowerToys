# Convert Markdown to Text. Metadata lives in the sibling convert_md_to_txt.ps1.tool.json descriptor
# (an MCP Tool). Writes plain text files in the temporary workspace.

param(
    [string[]]$Files
)

[Console]::OutputEncoding = [Text.UTF8Encoding]::new($false)
$ErrorActionPreference = 'Stop'
$outputs = @()
if (-not $Files -or $Files.Count -eq 0) {
    if ($env:POWERSCRIPTS_FILES) {
        $Files = $env:POWERSCRIPTS_FILES -split "`n"
    }
}

if (-not $Files -or $Files.Count -eq 0) {
    Write-Error 'No files provided.'
    exit 1
}

foreach ($f in $Files) {
    $path = $f.Trim()
    if (-not $path) { continue }
    $text = Get-Content -LiteralPath $path -Raw -Encoding UTF8
    # Light Markdown stripping: headings, emphasis markers, inline code backticks.
    $text = $text -replace '(?m)^\s{0,3}#{1,6}\s*', ''
    $text = $text -replace '(\*\*|__|\*|_|`)', ''

    $outputDirectory = $env:TEMP
    if ($env:POWERSCRIPTS_MXC_WORKSPACE) {
        $outputDirectory = $env:POWERSCRIPTS_MXC_WORKSPACE
    }

    # Keep the original basename even when the selection contains two folders' README.md files.
    $folder = New-Item -Path (Join-Path $outputDirectory ([Guid]::NewGuid().ToString('N'))) -ItemType Directory
    $out = Join-Path $folder.FullName ([System.IO.Path]::GetFileNameWithoutExtension($path) + '.txt')
    Set-Content -LiteralPath $out -Value $text -Encoding UTF8 -ErrorAction Stop
    $outputs += $out
}

@{ files = @($outputs) } | ConvertTo-Json -Compress
