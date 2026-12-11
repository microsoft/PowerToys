# Copyright (c) Microsoft Corporation
# The Microsoft Corporation licenses this file to you under the MIT license.
# See the LICENSE file in the project root for more information.

function Get-MwbRunnerModules {
    param([string]$SourcePath)
    $ErrorActionPreference = 'Stop'
    $source = Get-Item -LiteralPath $SourcePath -Force
    if ($source.PSIsContainer -or $source.PSProvider.Name -ne 'FileSystem' -or
        ($source.Attributes -band [IO.FileAttributes]::ReparsePoint)) {
        throw 'Runner module provenance requires a plain source file.'
    }
    $text = Get-Content -LiteralPath $source.FullName -Raw
    $lists = [regex]::Matches($text,
        '(?s)ModuleRegistration\s+knownModules\s*\[\s*\]\s*=\s*\{(?<modules>.*?)\}\s*;')
    if ($lists.Count -ne 1) { throw 'Expected exactly one explicit Runner module-load list.' }
    $block = $lists[0].Groups['modules'].Value
    # A built-in factory lives in PowerToys.exe. Older Release sources can specify a module DLL instead.
    $sparsePattern = ',\s*L"Microsoft\.PowerToys\.[A-Za-z0-9.]+"\s*,\s*L"SparsePackages(?:\\\\|/)[A-Za-z0-9.]+\.msix"\s*'
    $entryPattern = '\{\s*L"(?<key>[^"\r\n]+)"\s*,\s*(?:L"(?<path>[^"\r\n]+)"|(?<factory>Create[A-Za-z0-9]+Module))\s*,\s*DefaultEnabled::\w+\s*' +
        '(?:,\s*powertoys_gpo::\w+\s*(?:' + $sparsePattern + ')?|,\s*nullptr\s*' + $sparsePattern + ')?\}'
    $moduleMatches = [regex]::Matches($block, $entryPattern)
    $remainder = [regex]::Replace($block, $entryPattern, '')
    if (-not $moduleMatches.Count -or $remainder -notmatch '^[\s,]*$') {
        throw 'The Runner module-load list has an unsupported or empty declaration.'
    }
    $builtIns = @($moduleMatches | Where-Object { $_.Groups['factory'].Success })
    if (@($moduleMatches | ForEach-Object { $_.Groups['key'].Value } | Sort-Object -Unique).Count -ne $moduleMatches.Count -or
        @($builtIns | ForEach-Object { $_.Groups['factory'].Value } | Sort-Object -Unique).Count -ne $builtIns.Count) {
        throw 'The Runner module-load list contains duplicate registrations.'
    }
    $paths = @(
        if ($builtIns.Count) { 'PowerToys.exe' }
        foreach ($match in $moduleMatches) {
            if ($match.Groups['factory'].Success) { continue }
            $path = $match.Groups['path'].Value.Replace('\\', '\').Replace('/', '\')
            if ($path -cnotmatch '^(?:WinUI3Apps\\)?PowerToys\.[A-Za-z0-9.]+\.dll$') {
                throw 'The Runner module-load list contains an unconfined or unsupported path.'
            }
            $path
        }
    )
    if (@($paths | Sort-Object -Unique).Count -ne $paths.Count) {
        throw 'The Runner module-load list contains duplicate libraries.'
    }
    [pscustomobject]@{
        SourceSha256 = (Get-FileHash -LiteralPath $source.FullName -Algorithm SHA256).Hash
        Modules = $paths
    }
}
