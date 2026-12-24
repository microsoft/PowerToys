#requires -Version 7.2
# Pure-AST helper signature inspector and pre-run driver linter.
# Never dot-sources helpers, compiles Add-Type, or touches live UI (~0.3s runtime).

function Get-PtAstHelperCatalog {
    [CmdletBinding()]
    param([string]$ScriptsRoot = $PSScriptRoot, [string]$ScriptPattern = '.*', [switch]$NoCache)
    $resolvedRoot = (Resolve-Path -LiteralPath $ScriptsRoot).Path
    $files = @(Get-ChildItem -LiteralPath $resolvedRoot -Filter 'pt-*.ps1' -File | Where-Object { $_.Name -match $ScriptPattern } | Sort-Object Name)
    $stamp = ($files | ForEach-Object { "$($_.Name):$($_.LastWriteTimeUtc.Ticks):$($_.Length)" }) -join '|'
    $cacheKey = "$resolvedRoot|$ScriptPattern"
    if (-not $NoCache -and $script:PtAstHelperCatalogCache -and $script:PtAstHelperCatalogCache.ContainsKey($cacheKey) -and
        $script:PtAstHelperCatalogCache[$cacheKey].Stamp -ceq $stamp) {
        return $script:PtAstHelperCatalogCache[$cacheKey].Catalog
    }
    $commonParams = @(
        'Verbose','Debug','ErrorAction','WarningAction','InformationAction','ProgressAction',
        'ErrorVariable','WarningVariable','InformationVariable','OutVariable','OutBuffer',
        'PipelineVariable','WhatIf','Confirm','EA','EV','WA','WV','IA','IV','OV','OB','PV','VB','DB'
    )
    $catalog = [ordered]@{}
    foreach ($file in $files) {
        $tokens = $null; $errors = $null
        $ast = [Management.Automation.Language.Parser]::ParseFile($file.FullName, [ref]$tokens, [ref]$errors)
        $topFuncs = $ast.FindAll({
            param($node)
            if ($node -isnot [Management.Automation.Language.FunctionDefinitionAst]) { return $false }
            $p = $node.Parent
            while ($p) {
                if ($p -is [Management.Automation.Language.FunctionDefinitionAst]) { return $false }
                $p = $p.Parent
            }
            $true
        }, $true)
        foreach ($fn in $topFuncs) {
            $paramBlock = $fn.Body.ParamBlock
            $hasCmdletBinding = $false
            $params = [Collections.Generic.List[object]]::new()
            $allNames = [Collections.Generic.HashSet[string]]::new([StringComparer]::OrdinalIgnoreCase)
            if ($paramBlock) {
                foreach ($attr in $paramBlock.Attributes) {
                    if ($attr.TypeName.Name -ieq 'CmdletBinding') { $hasCmdletBinding = $true }
                }
                foreach ($p in $paramBlock.Parameters) {
                    $pName = $p.Name.VariablePath.UserPath
                    [void]$allNames.Add($pName)
                    $mandatory = $false
                    $alwaysMandatory = $false
                    $hasParamSet = $false
                    $typeName = ''
                    $aliases = [Collections.Generic.List[string]]::new()
                    foreach ($a in $p.Attributes) {
                        if ($a -is [Management.Automation.Language.TypeConstraintAst]) {
                            $typeName = $a.TypeName.Name
                        } elseif ($a -is [Management.Automation.Language.AttributeAst]) {
                            $an = $a.TypeName.Name
                            if ($an -ieq 'Parameter') {
                                $hasCmdletBinding = $true
                                $thisMand = $false
                                $thisSet = $false
                                foreach ($na in $a.NamedArguments) {
                                    if ($na.ArgumentName -ieq 'Mandatory') {
                                        if ($na.ExpressionOmitted -or $na.Argument.Extent.Text -ine '$false') { $thisMand = $true }
                                    } elseif ($na.ArgumentName -ieq 'ParameterSetName') {
                                        $thisSet = $true; $hasParamSet = $true
                                    }
                                }
                                if ($thisMand) {
                                    $mandatory = $true
                                    if (-not $thisSet) { $alwaysMandatory = $true }
                                }
                            } elseif ($an -ieq 'Alias') {
                                foreach ($pa in $a.PositionalArguments) {
                                    if ($pa -is [Management.Automation.Language.StringConstantExpressionAst]) {
                                        $aliases.Add($pa.Value); [void]$allNames.Add($pa.Value)
                                    }
                                }
                            }
                        }
                    }
                    if ($hasParamSet -and -not $alwaysMandatory) { $alwaysMandatory = $false }
                    $params.Add([pscustomobject]@{
                        Name = $pName; Type = $typeName; Mandatory = $mandatory; AlwaysMandatory = $alwaysMandatory
                        IsSwitch = ($typeName -ieq 'switch'); Aliases = $aliases.ToArray()
                    })
                }
            }
            if ($hasCmdletBinding) {
                foreach ($cp in $commonParams) { [void]$allNames.Add($cp) }
            }
            # Extract top-level keys from the function's returned [pscustomobject]@{ ... } expression or variable
            $returnKeys = [Collections.Generic.List[string]]::new()
            $seenKeys = [Collections.Generic.HashSet[string]]::new([StringComparer]::Ordinal)
            $targetHash = $null
            $endStmts = if ($fn.Body.EndBlock) { @($fn.Body.EndBlock.Statements) } else { @() }
            if ($endStmts.Count -gt 0) {
                $lastStmt = $endStmts[-1]
                if ($lastStmt -is [Management.Automation.Language.TryStatementAst] -and $lastStmt.Body.Statements.Count -gt 0) {
                    $lastStmt = $lastStmt.Body.Statements[-1]
                }
                $expr = $null
                if ($lastStmt -is [Management.Automation.Language.PipelineAst] -and $lastStmt.PipelineElements.Count -eq 1 -and
                    $lastStmt.PipelineElements[0] -is [Management.Automation.Language.CommandExpressionAst]) {
                    $expr = $lastStmt.PipelineElements[0].Expression
                } elseif ($lastStmt -is [Management.Automation.Language.ReturnStatementAst] -and $lastStmt.Pipeline -is [Management.Automation.Language.PipelineAst] -and
                    $lastStmt.Pipeline.PipelineElements.Count -eq 1 -and
                    $lastStmt.Pipeline.PipelineElements[0] -is [Management.Automation.Language.CommandExpressionAst]) {
                    $expr = $lastStmt.Pipeline.PipelineElements[0].Expression
                }
                if ($expr -is [Management.Automation.Language.ConvertExpressionAst] -and
                    $expr.Type.TypeName.Name -ieq 'pscustomobject' -and
                    $expr.Child -is [Management.Automation.Language.HashtableAst]) {
                    $targetHash = $expr.Child
                } elseif ($expr -is [Management.Automation.Language.VariableExpressionAst]) {
                    $varName = $expr.VariablePath.UserPath
                    $assign = @($fn.Body.FindAll({
                        param($n)
                        $n -is [Management.Automation.Language.AssignmentStatementAst] -and
                        $n.Left -is [Management.Automation.Language.VariableExpressionAst] -and
                        $n.Left.VariablePath.UserPath -ieq $varName -and
                        $n.Right -is [Management.Automation.Language.CommandExpressionAst] -and
                        $n.Right.Expression -is [Management.Automation.Language.ConvertExpressionAst] -and
                        $n.Right.Expression.Type.TypeName.Name -ieq 'pscustomobject' -and
                        $n.Right.Expression.Child -is [Management.Automation.Language.HashtableAst]
                    }, $true))
                    if ($assign.Count -gt 0) { $targetHash = $assign[-1].Right.Expression.Child }
                }
            }
            if ($targetHash) {
                foreach ($kv in $targetHash.KeyValuePairs) {
                    $k = if ($kv.Item1 -is [Management.Automation.Language.StringConstantExpressionAst]) { $kv.Item1.Value }
                         else { $kv.Item1.Extent.Text.Trim("'",'"') }
                    if ($k -and $seenKeys.Add($k)) { $returnKeys.Add($k) }
                }
            }
            $calledPt = [Collections.Generic.HashSet[string]]::new([StringComparer]::OrdinalIgnoreCase)
            foreach ($innerCmd in $fn.Body.FindAll({ param($n) $n -is [Management.Automation.Language.CommandAst] }, $true)) {
                $ic = $innerCmd.GetCommandName()
                if ($ic -and $ic -match '^[A-Za-z]+-Pt[A-Za-z0-9]+$') { [void]$calledPt.Add($ic) }
            }
            $catalog[$fn.Name] = [pscustomobject]@{
                Script = $file.Name
                Function = $fn.Name
                Parameters = $params.ToArray()
                ValidParameterNames = @($allNames)
                HasCmdletBinding = $hasCmdletBinding
                ReturnKeys = $returnKeys.ToArray()
                CalledPtFunctions = @($calledPt)
            }
        }
    }
    if (-not $script:PtAstHelperCatalogCache) { $script:PtAstHelperCatalogCache = @{} }
    $script:PtAstHelperCatalogCache[$cacheKey] = @{ Stamp = $stamp; Catalog = $catalog }
    $catalog
}

function Get-PtHelperSignatures {
    <#
    .SYNOPSIS
    Fast AST lookup of exact parameter signatures and [pscustomobject] return keys for scripts\pt-*.ps1 helpers.
    .EXAMPLE
    Get-PtHelperSignatures -Pattern 'ShortcutGuide|Taskbar'
    Get-PtHelperSignatures -ScriptPattern 'pt-session-safety|pt-settings-session'
    #>
    [CmdletBinding()]
    param(
        [string]$Pattern = '.*',
        [string]$ScriptPattern = '.*',
        [string]$ScriptsRoot = $PSScriptRoot
    )
    $catalog = Get-PtAstHelperCatalog -ScriptsRoot $ScriptsRoot -ScriptPattern $ScriptPattern
    foreach ($entry in $catalog.Values) {
        if ($entry.Function -notmatch $Pattern -or $entry.Script -notmatch $ScriptPattern) { continue }
        $pText = @($entry.Parameters | ForEach-Object {
            $t = if ($_.Type) { "[$($_.Type)]" } else { '' }
            if ($_.Mandatory) { "-$($_.Name)*$t" } else { "[-$($_.Name)$t]" }
        }) -join ', '
        $retText = if ($entry.ReturnKeys.Count) { " -> { $($entry.ReturnKeys -join ', ') }" } else { '' }
        [pscustomobject]@{
            Script = $entry.Script
            Function = $entry.Function
            Parameters = $entry.Parameters
            ReturnKeys = $entry.ReturnKeys
            Signature = "$($entry.Function)($pText)$retText"
        }
    }
}

function Test-PtDriverScript {
    <#
    .SYNOPSIS
    Pre-run AST linter for ad-hoc verification drivers. Catches syntax errors, unknown *-Pt* calls,
    and invalid/duplicate/ambiguous -Parameter names in <0.5s before touching live UI.
    .EXAMPLE
    Test-PtDriverScript -Path "$env:TEMP\my-driver.ps1" -ThrowOnError
    #>
    [CmdletBinding()]
    param(
        [Parameter(Mandatory)][string]$Path,
        [string]$ScriptsRoot = $PSScriptRoot,
        [string[]]$AllowUnknownPtCommands = @(),
        [switch]$ThrowOnError
    )
    if (-not (Test-Path -LiteralPath $Path -PathType Leaf)) { throw "Driver script not found: $Path" }
    $resolvedPath = (Resolve-Path -LiteralPath $Path).Path
    $tokens = $null; $parseErrors = $null
    $ast = [Management.Automation.Language.Parser]::ParseFile($resolvedPath, [ref]$tokens, [ref]$parseErrors)
    $issues = [Collections.Generic.List[object]]::new()

    foreach ($pe in $parseErrors) {
        $issues.Add([pscustomobject]@{
            Line = $pe.Extent.StartLineNumber; Kind = 'SyntaxError'
            Command = ''; Detail = $pe.Message
        })
    }

    $catalog = Get-PtAstHelperCatalog -ScriptsRoot $ScriptsRoot
    $localFuncs = [Collections.Generic.HashSet[string]]::new([StringComparer]::OrdinalIgnoreCase)
    foreach ($lf in $ast.FindAll({ param($n) $n -is [Management.Automation.Language.FunctionDefinitionAst] }, $true)) {
        [void]$localFuncs.Add($lf.Name)
    }

    $checkedCalls = 0
    $commands = $ast.FindAll({ param($n) $n -is [Management.Automation.Language.CommandAst] }, $true)
    foreach ($cmd in $commands) {
        $name = $cmd.GetCommandName()
        if (-not $name -or $name -notmatch '^[A-Za-z]+-Pt[A-Za-z0-9]+$') { continue }
        if ($localFuncs.Contains($name)) { continue }
        $checkedCalls++
        if (-not $catalog.Contains($name)) {
            if ($name -in $AllowUnknownPtCommands) { continue }
            $issues.Add([pscustomobject]@{
                Line = $cmd.Extent.StartLineNumber; Kind = 'UnknownCommand'; Command = $name
                Detail = "Command '$name' is not defined in scripts\pt-*.ps1 or locally in this driver."
            })
            continue
        }
        $spec = $catalog[$name]
        $validNames = $spec.ValidParameterNames
        $paramByName = @{}
        foreach ($pd in $spec.Parameters) {
            $paramByName[$pd.Name] = $pd
            foreach ($al in $pd.Aliases) { $paramByName[$al] = $pd }
        }
        $seenParams = [Collections.Generic.HashSet[string]]::new([StringComparer]::OrdinalIgnoreCase)
        $hasSplat = $false
        $positionalCount = 0
        $expectValue = $false
        for ($i = 1; $i -lt $cmd.CommandElements.Count; $i++) {
            $el = $cmd.CommandElements[$i]
            if ($el -is [Management.Automation.Language.VariableExpressionAst] -and $el.Splatted) {
                $hasSplat = $true; $expectValue = $false; continue
            }
            if ($el -isnot [Management.Automation.Language.CommandParameterAst]) {
                if ($expectValue) { $expectValue = $false } else { $positionalCount++ }
                continue
            }
            $pn = $el.ParameterName
            # Exact match or unambiguous PowerShell prefix match
            $exact = @($validNames | Where-Object { $_ -ieq $pn })
            $resolved = $null
            if ($exact.Count -eq 1) {
                $resolved = $exact[0]
            } else {
                $prefix = @($validNames | Where-Object { $_.StartsWith($pn, [StringComparison]::OrdinalIgnoreCase) })
                if ($prefix.Count -eq 1) {
                    $resolved = $prefix[0]
                } elseif ($prefix.Count -gt 1) {
                    $issues.Add([pscustomobject]@{
                        Line = $el.Extent.StartLineNumber; Kind = 'AmbiguousParameter'; Command = $name
                        Detail = "Parameter '-$pn' on '$name' is ambiguous; matches: $($prefix -join ', ')."
                    })
                    $expectValue = $false; continue
                } else {
                    $declared = @($spec.Parameters | ForEach-Object { "-$($_.Name)" }) -join ', '
                    $issues.Add([pscustomobject]@{
                        Line = $el.Extent.StartLineNumber; Kind = 'UnknownParameter'; Command = $name
                        Detail = "Unknown parameter '-$pn' on '$name' ($($spec.Script)). Valid: $declared"
                    })
                    $expectValue = ($null -eq $el.Argument); continue
                }
            }
            $canonical = if ($paramByName.ContainsKey($resolved)) { $paramByName[$resolved].Name } else { $resolved }
            $isSwitch = $paramByName.ContainsKey($resolved) -and $paramByName[$resolved].IsSwitch
            $expectValue = (-not $isSwitch) -and ($null -eq $el.Argument)
            if ($canonical -and -not $seenParams.Add($canonical)) {
                $issues.Add([pscustomobject]@{
                    Line = $el.Extent.StartLineNumber; Kind = 'DuplicateParameter'; Command = $name
                    Detail = "Parameter '-$canonical' was specified more than once on '$name'."
                })
            }
        }
        $isPiped = ($cmd.Parent -is [Management.Automation.Language.PipelineAst]) -and ($cmd.Parent.PipelineElements[0] -ne $cmd)
        if (-not $hasSplat -and -not $isPiped) {
            $missing = @($spec.Parameters | Where-Object { $_.AlwaysMandatory -and -not $seenParams.Contains($_.Name) })
            if ($missing.Count -gt $positionalCount) {
                $uncovered = @($missing | Select-Object -Skip $positionalCount | ForEach-Object { "-$($_.Name)" })
                $issues.Add([pscustomobject]@{
                    Line = $cmd.Extent.StartLineNumber; Kind = 'MissingMandatoryParameter'; Command = $name
                    Detail = "Missing mandatory parameter(s) $($uncovered -join ', ') on '$name' ($($spec.Script))."
                })
            }
        }
    }

    # Additional static contract checks for common Scenario B driver-wiring traps
    $validInputRoles = @('Skill','Profile','Checklist','Helper','Other')
    $hashtables = $ast.FindAll({ param($n) $n -is [Management.Automation.Language.HashtableAst] }, $true)
    foreach ($ht in $hashtables) {
        $kvMap = @{}
        foreach ($pair in $ht.KeyValuePairs) {
            $k = if ($pair.Item1 -is [Management.Automation.Language.StringConstantExpressionAst]) { $pair.Item1.Value }
                 else { $pair.Item1.Extent.Text.Trim("'",'"') }
            if ($k -and -not $kvMap.ContainsKey($k)) { $kvMap[$k] = $pair.Item2 }
        }
        # 1. Verification item schema: Admin must be 'NO'|'YES' (not boolean), UserVisible is required
        #    (exclude VideoPlan flow hashtables, which carry 'Requirement' alongside Id/Assertions)
        if ($kvMap.ContainsKey('Id') -and $kvMap.ContainsKey('Assertions') -and -not $kvMap.ContainsKey('Requirement')) {
            if ($kvMap.ContainsKey('Admin')) {
                $adminText = $kvMap['Admin'].Extent.Text.Trim()
                if ($adminText -ieq '$true' -or $adminText -ieq '$false') {
                    $issues.Add([pscustomobject]@{
                        Line = $kvMap['Admin'].Extent.StartLineNumber; Kind = 'InvalidItemSchema'; Command = 'New-PtVerificationRun'
                        Detail = "Item 'Admin' must be string 'NO' or 'YES', not boolean ($adminText)."
                    })
                } elseif ($adminText -match "^['""]([^'""]+)['""]$" -and $Matches[1] -cnotin @('NO','YES')) {
                    $issues.Add([pscustomobject]@{
                        Line = $kvMap['Admin'].Extent.StartLineNumber; Kind = 'InvalidItemSchema'; Command = 'New-PtVerificationRun'
                        Detail = "Item 'Admin' value '$($Matches[1])' is invalid; expected 'NO' or 'YES'."
                    })
                }
            } else {
                $issues.Add([pscustomobject]@{
                    Line = $ht.Extent.StartLineNumber; Kind = 'InvalidItemSchema'; Command = 'New-PtVerificationRun'
                    Detail = "Verification item hashtable is missing required 'Admin' ('NO' or 'YES')."
                })
            }
            if (-not $kvMap.ContainsKey('UserVisible')) {
                $issues.Add([pscustomobject]@{
                    Line = $ht.Extent.StartLineNumber; Kind = 'InvalidItemSchema'; Command = 'New-PtVerificationRun'
                    Detail = "Verification item hashtable is missing required boolean 'UserVisible' (`$true or `$false)."
                })
            }
        }
        # 2. Custom -Inputs entry Role validation
        if ($kvMap.ContainsKey('Path') -and $kvMap.ContainsKey('Role')) {
            $roleText = $kvMap['Role'].Extent.Text.Trim()
            if ($roleText -match "^['""]([^'""]+)['""]$" -and $Matches[1] -cnotin $validInputRoles) {
                $issues.Add([pscustomobject]@{
                    Line = $kvMap['Role'].Extent.StartLineNumber; Kind = 'InvalidInputRole'; Command = 'Get-PtVerificationInputs'
                    Detail = "Unknown input Role '$($Matches[1])'. Valid: $($validInputRoles -join ', ')."
                })
            }
        }
    }

    # 3. Get-PtUiObservation returns Status='Observed', not 'Ok'.
    #    Track variable provenance per ScriptBlockAst in source order (accounting for reassignment)
    #    so same-named locals in separate functions or reassigned variables are never false-flagged.
    $allBlocks = @($ast.FindAll({ param($n) $n -is [Management.Automation.Language.ScriptBlockAst] }, $true))
    foreach ($blk in $allBlocks) {
        $ownedNodes = @(
            $blk.FindAll({
                param($n)
                if ($n -isnot [Management.Automation.Language.AssignmentStatementAst] -and
                    $n -isnot [Management.Automation.Language.BinaryExpressionAst]) { return $false }
                $p = $n.Parent
                while ($p -and $p -isnot [Management.Automation.Language.ScriptBlockAst]) { $p = $p.Parent }
                return ($p -eq $blk)
            }, $true) | Sort-Object { $_.Extent.StartOffset }
        )
        $scopedObsVars = [Collections.Generic.HashSet[string]]::new([StringComparer]::OrdinalIgnoreCase)
        foreach ($node in $ownedNodes) {
            if ($node -is [Management.Automation.Language.AssignmentStatementAst]) {
                if ($node.Left -is [Management.Automation.Language.VariableExpressionAst]) {
                    $vName = $node.Left.VariablePath.UserPath
                    $rhsCmds = @($node.Right.FindAll({ param($n) $n -is [Management.Automation.Language.CommandAst] }, $true) | ForEach-Object { $_.GetCommandName() })
                    if ($rhsCmds -icontains 'Get-PtUiObservation') {
                        [void]$scopedObsVars.Add($vName)
                    } else {
                        [void]$scopedObsVars.Remove($vName)
                    }
                }
                continue
            }
            if ($node.Operator -notin @(
                [Management.Automation.Language.TokenKind]::Ieq,
                [Management.Automation.Language.TokenKind]::Ceq,
                [Management.Automation.Language.TokenKind]::Ine,
                [Management.Automation.Language.TokenKind]::Cne
            )) { continue }
            $checkMember = {
                param($expr)
                if ($expr -isnot [Management.Automation.Language.MemberExpressionAst] -or $expr.Member.Extent.Text -ine 'Status') { return $false }
                if ($expr.Expression -is [Management.Automation.Language.VariableExpressionAst]) {
                    return $scopedObsVars.Contains($expr.Expression.VariablePath.UserPath)
                }
                $innerCmds = @($expr.Expression.FindAll({ param($n) $n -is [Management.Automation.Language.CommandAst] }, $true) | ForEach-Object { $_.GetCommandName() })
                return ($innerCmds -icontains 'Get-PtUiObservation')
            }
            $leftStatus = (& $checkMember $node.Left)
            $rightOk = ($node.Right -is [Management.Automation.Language.StringConstantExpressionAst] -and $node.Right.Value -ieq 'Ok')
            $rightStatus = (& $checkMember $node.Right)
            $leftOk = ($node.Left -is [Management.Automation.Language.StringConstantExpressionAst] -and $node.Left.Value -ieq 'Ok')
            if (($leftStatus -and $rightOk) -or ($rightStatus -and $leftOk)) {
                $issues.Add([pscustomobject]@{
                    Line = $node.Extent.StartLineNumber; Kind = 'InvalidObservationStatus'; Command = 'Get-PtUiObservation'
                    Detail = "Get-PtUiObservation returns Status='Observed' on success (not 'Ok')."
                })
            }
        }
    }

    # 4. Standalone Start-PtVerificationAttempt without a recorded step/probe in its enclosing block withholds Signoff.
    #    Compute transitive closure across both shipped *-Pt* helpers and driver-local function definitions,
    #    and leave dynamic invocations (& $cb / . $cb) unresolved so valid callback wrappers are not false-flagged.
    $stepProducingSet = [Collections.Generic.HashSet[string]]::new([StringComparer]::OrdinalIgnoreCase)
    foreach ($seed in @('Invoke-PtVerificationStep','Invoke-PtWinApp','Get-PtUiObservation','Invoke-PtCleanupPlan','Add-PtAgentExecutionStatistics','Invoke-PtVerificationCase')) {
        [void]$stepProducingSet.Add($seed)
    }
    $localFuncCalls = @{}
    foreach ($localFn in $ast.FindAll({ param($n) $n -is [Management.Automation.Language.FunctionDefinitionAst] }, $true)) {
        $callees = [Collections.Generic.HashSet[string]]::new([StringComparer]::OrdinalIgnoreCase)
        $hasDyn = $false
        foreach ($ic in $localFn.Body.FindAll({ param($n) $n -is [Management.Automation.Language.CommandAst] }, $true)) {
            $cn = $ic.GetCommandName()
            if ($cn) { [void]$callees.Add($cn) }
            elseif ($ic.InvocationOperator -in @([Management.Automation.Language.TokenKind]::Ampersand, [Management.Automation.Language.TokenKind]::Dot)) { $hasDyn = $true }
        }
        $localFuncCalls[$localFn.Name] = [pscustomobject]@{ Callees = @($callees); HasDynamic = $hasDyn }
    }
    $changed = $true
    while ($changed) {
        $changed = $false
        foreach ($entry in $catalog.Values) {
            if ($stepProducingSet.Contains($entry.Function)) { continue }
            foreach ($callee in @($entry.CalledPtFunctions)) {
                if ($stepProducingSet.Contains($callee)) {
                    [void]$stepProducingSet.Add($entry.Function)
                    $changed = $true
                    break
                }
            }
        }
        foreach ($fnName in $localFuncCalls.Keys) {
            if ($stepProducingSet.Contains($fnName)) { continue }
            $info = $localFuncCalls[$fnName]
            if ($info.HasDynamic) {
                [void]$stepProducingSet.Add($fnName)
                $changed = $true
                continue
            }
            foreach ($callee in $info.Callees) {
                if ($stepProducingSet.Contains($callee)) {
                    [void]$stepProducingSet.Add($fnName)
                    $changed = $true
                    break
                }
            }
        }
    }
    $startAttemptCalls = @($commands | Where-Object { $_.GetCommandName() -ieq 'Start-PtVerificationAttempt' })
    foreach ($sa in $startAttemptCalls) {
        $scope = $sa.Parent
        while ($scope -and $scope -isnot [Management.Automation.Language.ScriptBlockAst]) { $scope = $scope.Parent }
        if ($scope) {
            $scopeCmdNodes = @($scope.FindAll({ param($n) $n -is [Management.Automation.Language.CommandAst] }, $true))
            $hasDynamicCall = @($scopeCmdNodes | Where-Object {
                (-not $_.GetCommandName()) -and $_.InvocationOperator -in @([Management.Automation.Language.TokenKind]::Ampersand, [Management.Automation.Language.TokenKind]::Dot)
            }).Count -gt 0
            if ($hasDynamicCall) { continue }
            $scopeCmds = @($scopeCmdNodes | ForEach-Object { $_.GetCommandName() })
            if (-not @($scopeCmds | Where-Object { $_ -and $stepProducingSet.Contains($_) }).Count) {
                $issues.Add([pscustomobject]@{
                    Line = $sa.Extent.StartLineNumber; Kind = 'EmptyVerificationAttempt'; Command = 'Start-PtVerificationAttempt'
                    Detail = "Start-PtVerificationAttempt has no recorded step/probe in its enclosing block and will withhold Signoff; use Invoke-PtVerificationCase or put PR context/draft artifacts in the template -Report callback."
                })
            }
        }
    }

    $result = [pscustomobject]@{
        Path = $resolvedPath
        Valid = ($issues.Count -eq 0)
        CheckedCalls = $checkedCalls
        IssueCount = $issues.Count
        Issues = $issues.ToArray()
    }
    if ($ThrowOnError -and -not $result.Valid) {
        $summary = @($issues | ForEach-Object { "L$($_.Line) [$($_.Kind)] $($_.Detail)" }) -join "`n"
        throw "Driver lint failed ($($issues.Count) issue(s)) for ${resolvedPath}:`n$summary"
    }
    $result
}
