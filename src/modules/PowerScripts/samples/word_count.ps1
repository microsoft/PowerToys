# Its contract lives in the sibling word_count.ps1.tool.json (an MCP Tool). PowerScripts passes the selected files
# as trailing positional arguments (see x-execute), and also in $env:POWERSCRIPTS_FILES.

param(
    [Parameter(ValueFromRemainingArguments = $true)]
    [string[]]$Files
)

[Console]::OutputEncoding = [Text.UTF8Encoding]::new($false)
$ErrorActionPreference = 'Stop'
foreach ($file in $Files) {
    $text = Get-Content -LiteralPath $file -Raw -Encoding UTF8
    $words = ($text -split '\s+' | Where-Object { $_ -ne '' }).Count
    Write-Output ("{0}: {1} words" -f (Split-Path -Leaf $file), $words)
}
