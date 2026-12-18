# Edit the sibling script.ps1.tool.json to change the contract; see README.md.
# No input.
[Console]::OutputEncoding = [Text.UTF8Encoding]::new($false)
# Result: Write-Output returns plain text on stdout with a trailing newline.
# For diagnostics, use [Console]::Error.WriteLine(...) instead.
Write-Output 'Hello, World!'
