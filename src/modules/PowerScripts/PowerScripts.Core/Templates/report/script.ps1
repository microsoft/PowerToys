# TEMP is inside the per-run workspace when MXC filesystem isolation is enabled.
# No input.
[Console]::OutputEncoding = [Text.UTF8Encoding]::new($false)
# Output file.
$path = Join-Path $env:TEMP ("report-{0}.txt" -f [Guid]::NewGuid())
New-Item -Path $path -ItemType File -Value "Created at $(Get-Date -Format o)`r`n" -ErrorAction Stop | Out-Null
# Result: return one JSON object with a 'files' array of absolute paths, even for one file.
# Keep diagnostics on stderr using [Console]::Error.WriteLine(...).
@{ files = @($path) } | ConvertTo-Json -Compress
