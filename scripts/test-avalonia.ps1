param(
    [ValidateSet('Debug', 'Release')][string]$Configuration = 'Release',
    [string]$ResultsDirectory,
    [switch]$NoRestore,
    [switch]$ExcludeMobileAccountLogic
)
$ErrorActionPreference = 'Stop'
$Repository = (Resolve-Path (Join-Path $PSScriptRoot '..')).Path
if (-not $ResultsDirectory) { $ResultsDirectory = Join-Path $Repository 'artifacts/test-results/avalonia-ci' }
$RunDirectory = Join-Path ([IO.Path]::GetFullPath($ResultsDirectory)) ([Guid]::NewGuid().ToString('N'))
Push-Location $Repository
try {
    $Sdk = & dotnet --version
    if ($LASTEXITCODE -ne 0 -or [int]($Sdk -split '[.-]')[0] -lt 10) { throw 'The complete Avalonia test gate requires .NET SDK 10 or newer.' }
    & (Join-Path $PSScriptRoot 'Test-AvaloniaSkiaSource.ps1') -ReportPath (Join-Path $RunDirectory 'avalonia-skia-source.json')
    if (-not $NoRestore) {
        & dotnet restore Watermark.Avalonia.slnx -p:TargetFramework=net10.0
        if ($LASTEXITCODE -ne 0) { throw 'Avalonia .NET 10 restore failed.' }
    }
    $Arguments = @('test', 'Watermark.Avalonia.slnx', '--configuration', $Configuration, '--framework', 'net10.0', '-m:1', '--verbosity', 'minimal', '--logger', 'trx', '--results-directory', $RunDirectory)
    $Filters = @()
    if (!$IsWindows) { $Filters += 'Platform!=Windows' }
    if ($ExcludeMobileAccountLogic) { $Filters += 'Category!=MobileAccountLogic' }
    if ($Filters.Count) { $Arguments += @('--filter', $Filters -join '&') }
    $Arguments += '--no-restore'
    & dotnet @Arguments
    if ($LASTEXITCODE -ne 0) { throw "Avalonia solution tests failed. Results: $RunDirectory" }

    $Summary = & (Join-Path $PSScriptRoot 'Get-AvaloniaTestResults.ps1') -RunDirectory $RunDirectory
    if ($ExcludeMobileAccountLogic) { $Summary | Add-Member -NotePropertyName excludedCategory -NotePropertyValue 'MobileAccountLogic' }
    $Summary | Add-Member -NotePropertyName sdk -NotePropertyValue $Sdk
    $Summary | Add-Member -NotePropertyName configuration -NotePropertyValue $Configuration
    $Summary | Add-Member -NotePropertyName avaloniaSkiaSourceVerified -NotePropertyValue $true
    [IO.File]::WriteAllText((Join-Path $RunDirectory 'summary.json'), ($Summary | ConvertTo-Json -Depth 5))
    Write-Host "Avalonia: $($Summary.passed) tests passed across $($Summary.groups.Count) required framework groups; zero skipped on .NET 10. Results: $RunDirectory"
}
finally { Pop-Location }
