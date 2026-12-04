# Edit the sibling script.ps1.tool.json to change the contract; see README.md.
# No input.
param(
    [string]$name = 'World',
    [int]$times = 1
)

[Console]::OutputEncoding = [Text.UTF8Encoding]::new($false)
# Result: Write-Output returns plain text on stdout, adding a newline for each greeting.
# For diagnostics, use [Console]::Error.WriteLine(...) instead.
1..$times | ForEach-Object { Write-Output "Hello, $name!" }
