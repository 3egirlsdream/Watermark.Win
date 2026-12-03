param(
    [ValidateSet('Debug','Release')][string]$Configuration = 'Release',
    [string]$ResultsDirectory,
    [switch]$NoRestore,
    [switch]$TestResultValidator
)
$ErrorActionPreference = 'Stop'
$Repository = (Resolve-Path (Join-Path $PSScriptRoot '..')).Path
if (-not $ResultsDirectory) { $ResultsDirectory = Join-Path $Repository 'artifacts/test-results/avalonia-windows-ci' }
$RunDirectory = Join-Path ([IO.Path]::GetFullPath($ResultsDirectory)) ([Guid]::NewGuid().ToString('N'))
Push-Location $Repository
try {
    $Sdk = & dotnet --version
    if ($LASTEXITCODE -ne 0 -or [int]($Sdk -split '[.-]')[0] -lt 10) { throw 'Windows Avalonia requires .NET SDK 10 or newer.' }
    & (Join-Path $PSScriptRoot 'Test-AvaloniaSkiaSource.ps1') -ReportPath (Join-Path $RunDirectory 'avalonia-skia-source.json')
    if (-not $NoRestore) {
        & dotnet restore Watermark.Avalonia.slnx -p:TargetFramework=net10.0
        if ($LASTEXITCODE -ne 0) { throw 'Windows Avalonia .NET 10 restore failed.' }
    }
    $Arguments = @('test','Watermark.Avalonia.slnx','--configuration',$Configuration,'--framework','net10.0','--filter','FullyQualifiedName!~Watermark.Avalonia.Tests.Mobile','-m:1','--verbosity','minimal','--logger','trx','--results-directory',$RunDirectory)
    $Arguments += '--no-restore'
    & dotnet @Arguments
    if ($LASTEXITCODE -ne 0) { throw "Windows .NET 10 tests failed. Results: $RunDirectory" }
    $Summary = & (Join-Path $PSScriptRoot 'Get-AvaloniaTestResults.ps1') -RunDirectory $RunDirectory -Profile WindowsNet10
    if ($TestResultValidator) {
        & (Join-Path $PSScriptRoot 'Test-AvaloniaResultValidation.ps1') -RunDirectory $RunDirectory -Profile WindowsNet10
    }
    $Summary | Add-Member -NotePropertyName sdk -NotePropertyValue $Sdk
    $Summary | Add-Member -NotePropertyName configuration -NotePropertyValue $Configuration
    $Summary | Add-Member -NotePropertyName avaloniaSkiaSourceVerified -NotePropertyValue $true
    $Summary | Add-Member -NotePropertyName scope -NotePropertyValue 'WindowsDesktopNet10'
    [IO.File]::WriteAllText((Join-Path $RunDirectory 'summary.json'),($Summary | ConvertTo-Json -Depth 5))
    Write-Host "Windows Avalonia .NET 10: $($Summary.passed) tests passed across 3 required groups; zero skipped; .NET 8 not run; mobile-specific native cases excluded. Results: $RunDirectory"
}
finally { Pop-Location }
