#Requires -Version 7.4
param(
    [Parameter(Mandatory)][string]$PackageDirectory,
    [string]$OutputDirectory = 'artifacts/windows-release',
    [string]$ReportPath
)

$ErrorActionPreference = 'Stop'
$Package = (Resolve-Path -LiteralPath $PackageDirectory).ProviderPath
$Output = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($OutputDirectory)
$RelativeOutput = [IO.Path]::GetRelativePath($Package, $Output)
if ($RelativeOutput -ne '..' -and !$RelativeOutput.StartsWith('..' + [IO.Path]::DirectorySeparatorChar) -and ![IO.Path]::IsPathRooted($RelativeOutput)) {
    throw 'Place the update archive outside the publish directory.'
}

# WatermarkV3 serves one archive to the existing x64 updater. It extracts into
# the installation directory and launches Watermark.Win.exe from the ZIP root.
$Verification = & (Join-Path $PSScriptRoot 'Test-AvaloniaWindowsPackage.ps1') `
    -PackageDirectory $Package -Runtime win-x64 -ReportPath $ReportPath -PassThru
$FileVersion = [version]$Verification.version
$Version = $FileVersion.ToString($(if ($FileVersion.Revision -eq 0) { 3 } else { 4 }))
$null = New-Item -ItemType Directory -Path $Output -Force
$Archive = Join-Path $Output "Litograph-Windows-$Version.zip"
$Staging = Join-Path $Output ('.' + [guid]::NewGuid().ToString('N') + '.zip')
try {
    [IO.Compression.ZipFile]::CreateFromDirectory($Package, $Staging, [IO.Compression.CompressionLevel]::Optimal, $false)
    [IO.File]::Move($Staging, $Archive, $true)
}
finally {
    [IO.File]::Delete($Staging)
}
Write-Host "Windows update archive: $Archive"
