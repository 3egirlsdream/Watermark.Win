param([Parameter(Mandatory)][string]$RunDirectory, [ValidateSet('Full','WindowsNet10')][string]$Profile = 'Full')
$ErrorActionPreference = 'Stop'
$Required = @('watermark.avalonia.tests|net10.0', 'watermark.workspace.tests|net10.0', 'watermark.shared.tests|net10.0')
$Seen = [Collections.Generic.HashSet[string]]::new([StringComparer]::OrdinalIgnoreCase)
$Groups = @()
foreach ($File in Get-ChildItem -LiteralPath $RunDirectory -Filter '*.trx' -File) {
    [xml]$Document = [IO.File]::ReadAllText($File.FullName)
    $Counters = $Document.TestRun.ResultSummary.Counters
    $Total = [int]$Counters.total
    if ($Total -le 0 -or [int]$Counters.passed -ne $Total -or [int]$Counters.executed -ne $Total -or [int]$Counters.notExecuted -ne 0) {
        throw "Incomplete or skipped tests: $($File.FullName)"
    }
    $Definitions = @($Document.TestRun.TestDefinitions.UnitTest)
    if ($Definitions.Count -ne $Total) { throw "Missing test definitions: $($File.FullName)" }
    $CodeBase = [string]$Definitions[0].TestMethod.codeBase
    $Framework = [regex]::Match($CodeBase, '[/\\](net[0-9]+\.[0-9]+)[/\\]').Groups[1].Value
    $Project = [IO.Path]::GetFileNameWithoutExtension($CodeBase).ToLowerInvariant()
    $Key = "$Project|$Framework"
    if ($Key -notin $Required -or -not $Seen.Add($Key)) { throw "Unexpected or duplicate test assembly/framework: $Key" }
    [string[]]$Cases = @($Definitions | ForEach-Object { [string]$_.TestMethod.className + '|' + [string]$_.name })
    if ($Profile -eq 'WindowsNet10' -and $Project -eq 'watermark.avalonia.tests' -and @($Cases | Where-Object { $_.StartsWith('Watermark.Avalonia.Tests.Mobile', [StringComparison]::Ordinal) }).Count -gt 0) { throw 'Unexpected mobile-specific native case in Windows profile.' }
    $Groups += [pscustomobject]@{ project = $Project; framework = $Framework; passed = $Total; skipped = 0; trx = $File.Name }
}
foreach ($Key in $Required) { if (-not $Seen.Contains($Key)) { throw "Missing required test assembly/framework: $Key" } }
[pscustomobject]@{ passed = [int]($Groups | Measure-Object -Property passed -Sum).Sum; skipped = 0; groups = $Groups }
