#Requires -Version 7.4
param(
    [Parameter(Mandatory)][string]$PackageDirectory,
    [string]$OutputDirectory = 'artifacts/windows-release',
    [string]$ReportPath,
    [switch]$NativeAot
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
    -PackageDirectory $Package -Runtime win-x64 -NativeAot:$NativeAot -ReportPath $ReportPath -PassThru
$FileVersion = [version]$Verification.version
$Version = $FileVersion.ToString($(if ($FileVersion.Revision -eq 0) { 3 } else { 4 }))
$null = New-Item -ItemType Directory -Path $Output -Force
$Archive = Join-Path $Output "Litograph-Windows-$Version.zip"
$Staging = Join-Path $Output ('.' + [guid]::NewGuid().ToString('N') + '.zip')
try {
    $Zip = [IO.Compression.ZipFile]::Open($Staging, [IO.Compression.ZipArchiveMode]::Create)
    try {
        foreach ($File in [IO.Directory]::EnumerateFiles($Package, '*', [IO.SearchOption]::AllDirectories)) {
            if ([IO.Path]::GetExtension($File) -eq '.pdb') { continue }
            $Entry = [IO.Path]::GetRelativePath($Package, $File).Replace('\', '/')
            $null = [IO.Compression.ZipFileExtensions]::CreateEntryFromFile($Zip, $File, $Entry)
        }
    }
    finally { $Zip.Dispose() }
    [IO.File]::Move($Staging, $Archive, $true)
    $Hash = (Get-FileHash -LiteralPath $Archive).Hash.ToLowerInvariant()
    [IO.File]::WriteAllText($Archive + '.sha256', $Hash)
}
finally {
    [IO.File]::Delete($Staging)
}
Write-Host "Windows update archive: $Archive"
