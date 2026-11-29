#Requires -Version 7.4
param(
    [ValidateSet('win-x64','win-arm64')][string]$Runtime = 'win-x64',
    [string]$OutputDirectory = "artifacts/windows-aot/$Runtime",
    [ValidateSet('Debug','Release')][string]$Configuration = 'Release',
    [switch]$Launch,
    [switch]$Smoke,
    [string]$ReportPath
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

    # Newtonsoft's existing template codec still needs reflection metadata. Keep its
    # dependency warnings visible and reject any compatibility warning from our code.
    $UnexpectedWarnings = @($Warnings | Where-Object {
        $_ -notmatch "warning IL2104: Assembly 'Newtonsoft\.Json'" -and
        $_ -notmatch "warning IL3053: Assembly '(Newtonsoft\.Json|Microsoft\.CSharp|System\.Linq\.Expressions)'"
    })
    if ($UnexpectedWarnings.Count -gt 0) {
        throw ("New Native AOT or trimming warnings." + [Environment]::NewLine + ($UnexpectedWarnings -join [Environment]::NewLine))
    }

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
