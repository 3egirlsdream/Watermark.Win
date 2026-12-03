#Requires -Version 7.4
[CmdletBinding(DefaultParameterSetName='Verify')]
param(
    [ValidateSet('win-x64','win-arm64')][string]$Runtime = 'win-x64',
    [string]$OutputDirectory = "artifacts/windows-aot/$Runtime",
    [ValidateSet('Debug','Release')][string]$Configuration = 'Release',
    [Parameter(Mandatory, ParameterSetName='BuildOnly')][switch]$BuildOnly,
    [Parameter(ParameterSetName='Verify')][switch]$Launch,
    [Parameter(ParameterSetName='Verify')][switch]$Smoke,
    [Parameter(ParameterSetName='Verify')][string]$ReportPath
)

$ErrorActionPreference = 'Stop'
$Repository = (Resolve-Path -LiteralPath (Join-Path $PSScriptRoot '..')).Path
$Package = [IO.Path]::GetFullPath($OutputDirectory, $Repository)
$Project = Join-Path $Repository 'Watermark.Avalonia/Watermark.Avalonia.csproj'

Push-Location $Repository
try {
    Write-Host "Publishing $Runtime Native AOT package to $Package..."
    $Warnings = [Collections.Generic.List[string]]::new()
    & dotnet publish $Project -c $Configuration -f net10.0 -r $Runtime -p:PublishAot=true -m:1 -nodeReuse:false -o $Package 2>&1 |
        ForEach-Object {
            Write-Host $_
            if ($_ -match '\bwarning (IL\d{4}):') { $Warnings.Add([string]$_) }
        }
    if ($LASTEXITCODE -ne 0) { throw "$Runtime Native AOT publish failed." }

    # The shipped SkiaSharp 2.88.9 dependency emits an assembly-level trim warning.
    $UnexpectedWarnings = @($Warnings | Where-Object { $_ -notmatch "warning IL2104: Assembly 'SkiaSharp'" })
    if ($UnexpectedWarnings.Count -gt 0) {
        throw ("Native AOT or trimming warnings." + [Environment]::NewLine + ($UnexpectedWarnings -join [Environment]::NewLine))
    }

    if ($BuildOnly) { return }

    $Verification = @{
        PackageDirectory = $Package
        Runtime = $Runtime
        NativeAot = $true
        ReportPath = $ReportPath
        Launch = $Launch
        Smoke = $Smoke
    }
    & (Join-Path $PSScriptRoot 'Test-AvaloniaWindowsPackage.ps1') @Verification
}
finally { Pop-Location }
