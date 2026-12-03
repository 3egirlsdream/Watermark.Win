param([Parameter(Mandatory)][string]$RunDirectory, [ValidateSet('Full','WindowsNet10')][string]$Profile = 'Full')
$ErrorActionPreference = 'Stop'
$required = @('watermark.avalonia.tests','watermark.workspace.tests','watermark.shared.tests')
$plan = Join-Path $RunDirectory 'expected-tests.json'
$expected = $null
if (Test-Path -LiteralPath $plan) {
    $expected = Get-Content -Raw -LiteralPath $plan | ConvertFrom-Json -AsHashtable
    if ($expected -isnot [System.Collections.IDictionary] -or $expected.Count -ne $required.Count) {
        throw 'Invalid desktop test discovery manifest.'
    }
}
$groups = [ordered]@{}
foreach ($file in Get-ChildItem -LiteralPath $RunDirectory -Filter '*.trx' -File | Sort-Object Name) {
    [xml]$document = [IO.File]::ReadAllText($file.FullName)
    $run = $document.TestRun
    $counters = $run.ResultSummary.Counters
    $total = [int]$counters.total
    if ($total -le 0 -or [int]$counters.passed -ne $total -or [int]$counters.executed -ne $total -or [int]$counters.notExecuted -ne 0) {
        throw "Incomplete or skipped tests: $($file.Name)"
    }
    $definitions = @($run.TestDefinitions.UnitTest)
    if ($definitions.Count -ne $total) { throw "Missing test definitions: $($file.Name)" }
    $codeBase = ([string]$definitions[0].TestMethod.codeBase).Replace('\','/')
    $project = [IO.Path]::GetFileNameWithoutExtension($codeBase).ToLowerInvariant()
    if ($project -notin $required -or $codeBase -notmatch '/net10\.0/') { throw "Unexpected or duplicate test assembly/framework: $codeBase" }
    if ($expected) {
        $shards = if ($project -eq 'watermark.avalonia.tests') { 'desktop','editor','fonts' } else { 'fonts' }
        if ($file.Name -notin @($shards | ForEach-Object { "$project.$_.trx" })) { throw "Unexpected or duplicate test assembly/framework: $($file.Name)" }
    } elseif ($groups.Contains($project)) { throw "Unexpected or duplicate test assembly/framework: $project" }
    if (!$groups.Contains($project)) {
        $groups[$project] = [pscustomobject]@{ project = $project; framework = 'net10.0'; passed = 0; skipped = 0; trx = @(); cases = [Collections.Generic.HashSet[string]]::new([StringComparer]::Ordinal) }
    }
    $group = $groups[$project]
    foreach ($definition in $definitions) {
        if ($Profile -eq 'WindowsNet10' -and $definition.TestMethod.className.StartsWith('Watermark.Avalonia.Tests.Mobile', [StringComparison]::Ordinal)) {
            throw 'Unexpected mobile-specific native case in Windows profile.'
        }
        if (!$group.cases.Add([string]$definition.name)) { throw "Duplicate test case: $($definition.name)" }
    }
    $results = @($run.Results.UnitTestResult)
    $executed = [Collections.Generic.HashSet[string]]::new([StringComparer]::Ordinal)
    foreach ($result in $results) {
        if ($result.outcome -ne 'Passed' -or !$executed.Add([string]$result.testName)) {
            throw "Incomplete or repeated test execution: $($file.Name)"
        }
    }
    if ($results.Count -ne $total -or !$executed.SetEquals([string[]]$definitions.name)) {
        throw "Executed results differ from test definitions: $($file.Name)"
    }
    $group.passed += $total
    $group.trx += $file.Name
}
foreach ($project in $required) {
    if (!$groups.Contains($project)) { throw "Missing required test assembly/framework: $project" }
    $group = $groups[$project]
    if ($expected) {
        $key = @($expected.Keys | Where-Object { $_ -eq $project })
        if ($key.Count -ne 1) { throw "Missing discovery manifest for $project" }
        [string[]]$names = $expected[$key[0]]
        $files = if ($project -eq 'watermark.avalonia.tests') { 3 } else { 1 }
        if ($group.trx.Count -ne $files) { throw "Missing required test assembly/framework shard for $project" }
        if ($group.passed -ne $names.Count -or !$group.cases.SetEquals($names)) {
            $missing = @($names | Where-Object { !$group.cases.Contains($_) } | Select-Object -First 3)
            throw "Executed cases differ from discovery in $project. Missing: $missing"
        }
    }
    $group.PSObject.Properties.Remove('cases')
    if ($group.trx.Count -eq 1) { $group.trx = $group.trx[0] }
}
[pscustomobject]@{ passed = [int]($groups.Values | Measure-Object -Property passed -Sum).Sum; skipped = 0; groups = @($groups.Values) }
