param([Parameter(Mandatory)][string]$RunDirectory, [ValidateSet('Full','WindowsNet10')][string]$Profile = 'Full')
$ErrorActionPreference = 'Stop'
$Verifier = Join-Path $PSScriptRoot 'Get-AvaloniaTestResults.ps1'
$Source = (Resolve-Path -LiteralPath $RunDirectory).Path
$Root = Join-Path ([IO.Path]::GetTempPath()) ('watermark trx validation ' + [Guid]::NewGuid().ToString('N'))
$Checks = 0
function Assert-Rejected([string]$Name, [scriptblock]$Mutation, [string]$Expected) {
    $CaseRoot = Join-Path $Root $Name
    New-Item -ItemType Directory -Path $CaseRoot -Force | Out-Null
    Copy-Item -Path (Join-Path $Source '*.trx') -Destination $CaseRoot
    & $Mutation $CaseRoot
    try { & $Verifier -RunDirectory $CaseRoot -Profile $Profile | Out-Null }
    catch {
        if (-not $_.Exception.Message.Contains($Expected)) { throw }
        $script:Checks++
        return
    }
    throw "Invalid result set accepted: $Name"
}
function Change-First([string]$Directory, [scriptblock]$Mutation) {
    $File = Get-ChildItem -LiteralPath $Directory -Filter '*.trx' | Select-Object -First 1
    [xml]$Document = [IO.File]::ReadAllText($File.FullName)
    & $Mutation $Document
    $Document.Save($File.FullName)
}
try {
    $Valid = & $Verifier -RunDirectory $Source -Profile $Profile
    $ExpectedGroups = if ($Profile -eq 'WindowsNet10') { 3 } else { 5 }
    $ExpectedParity = if ($Profile -eq 'WindowsNet10') { 0 } else { 2 }
    if ($Valid.groups.Count -ne $ExpectedGroups -or $Valid.passed -le 0 -or $Valid.parityVerified.Count -ne $ExpectedParity) { throw 'Valid test results were rejected.' }
    $Checks++
    Assert-Rejected 'missing-framework' { param($Directory) Remove-Item -LiteralPath (Get-ChildItem -LiteralPath $Directory -Filter '*.trx' | Select-Object -First 1).FullName } 'Missing required test assembly/framework'
    Assert-Rejected 'skipped' { param($Directory) Change-First $Directory { param($Document) $Document.TestRun.ResultSummary.Counters.notExecuted = '1' } } 'Incomplete or skipped tests'
    Assert-Rejected 'failed' { param($Directory) Change-First $Directory { param($Document) $Document.TestRun.ResultSummary.Counters.passed = '0' } } 'Incomplete or skipped tests'
    Assert-Rejected 'zero' { param($Directory) Change-First $Directory { param($Document) $Document.TestRun.ResultSummary.Counters.total = '0' } } 'Incomplete or skipped tests'
    Assert-Rejected 'duplicate' { param($Directory) Copy-Item -LiteralPath (Get-ChildItem -LiteralPath $Directory -Filter '*.trx' | Select-Object -First 1).FullName -Destination (Join-Path $Directory 'duplicate.trx') } 'Unexpected or duplicate test assembly/framework'
    Assert-Rejected 'missing-definitions' { param($Directory) Change-First $Directory { param($Document) $Node = $Document.TestRun.TestDefinitions.UnitTest[0]; $Node.ParentNode.RemoveChild($Node) | Out-Null } } 'Missing test definitions'
    Assert-Rejected 'wrong-framework' { param($Directory) Change-First $Directory { param($Document) $Document.TestRun.TestDefinitions.UnitTest[0].TestMethod.codeBase = 'unknown.dll' } } 'Unexpected or duplicate test assembly/framework'
    if ($Profile -eq 'Full') { Assert-Rejected 'different-cases' {
        param($Directory)
        foreach ($File in Get-ChildItem -LiteralPath $Directory -Filter '*.trx') {
            [xml]$Document = [IO.File]::ReadAllText($File.FullName)
            if ($Document.TestRun.TestDefinitions.UnitTest[0].TestMethod.codeBase -match 'net10\.0[/\\]Watermark.Razor.Tests.dll$') {
                $Document.TestRun.TestDefinitions.UnitTest[0].name += ' (different .NET 10 case)'
                $Document.Save($File.FullName)
            }
        }
    } 'Test cases differ between .NET 8 and .NET 10' }
    else { Assert-Rejected 'mobile-case' {
        param($Directory)
        foreach ($File in Get-ChildItem -LiteralPath $Directory -Filter '*.trx') {
            [xml]$Document = [IO.File]::ReadAllText($File.FullName)
            if ($Document.TestRun.TestDefinitions.UnitTest[0].TestMethod.codeBase -match 'Watermark.Avalonia.Tests.dll$') {
                $Document.TestRun.TestDefinitions.UnitTest[0].TestMethod.className = 'Watermark.Avalonia.Tests.MobileForbidden'
                $Document.Save($File.FullName)
            }
        }
    } 'Unexpected mobile-specific native case' }
    Write-Host "Avalonia result validation: $Checks checks passed for $Profile (required groups, zero failures/skips, unique definitions, framework and scope)."
}
finally {
    $Resolved = [IO.Path]::GetFullPath($Root)
    $Allowed = [IO.Path]::GetFullPath([IO.Path]::GetTempPath()).TrimEnd([IO.Path]::DirectorySeparatorChar) + [IO.Path]::DirectorySeparatorChar
    if ($Resolved.StartsWith($Allowed, [StringComparison]::OrdinalIgnoreCase) -and (Split-Path $Resolved -Leaf) -match '^watermark trx validation [0-9a-f]{32}$') {
        Remove-Item -LiteralPath $Resolved -Recurse -Force
    }
}
