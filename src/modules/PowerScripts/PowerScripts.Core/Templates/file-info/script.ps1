param([string[]]$Files)

[Console]::OutputEncoding = [Text.UTF8Encoding]::new($false)
$ErrorActionPreference = 'Stop'

# Retrieve input file paths into $Files.
if (-not $Files) {
    $Files = @($env:POWERSCRIPTS_FILES -split "`n" | Where-Object { $_ })
}
if (-not $Files) {
    throw 'Select at least one file.'
}

# Result: unassigned strings also go to stdout; each line below becomes returned text.
# Keep diagnostics on stderr using [Console]::Error.WriteLine(...).
foreach ($path in $Files) {
    $file = Get-Item -LiteralPath $path -ErrorAction Stop
    '{0} ({1} bytes)' -f $file.Name, $file.Length
}
