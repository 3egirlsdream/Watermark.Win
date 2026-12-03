#Requires -Version 7.4
[CmdletBinding(DefaultParameterSetName='Verify')]
param(
    [Parameter(Mandatory)][string]$PackageDirectory,
    [string]$OutputDirectory = 'artifacts/windows-release',
    [Parameter(Mandatory, ParameterSetName='BuildOnly')][switch]$BuildOnly,
    [Parameter(ParameterSetName='Verify')][string]$ReportPath,
    [Parameter(ParameterSetName='Verify')][switch]$NativeAot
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
if ($BuildOnly) {
    $Resource = [Diagnostics.FileVersionInfo]::GetVersionInfo((Join-Path $Package 'Watermark.Win.exe'))
    $FileVersion = [version]::new($Resource.FileMajorPart, $Resource.FileMinorPart, $Resource.FileBuildPart, $Resource.FilePrivatePart)
} else {
    $Verification = & (Join-Path $PSScriptRoot 'Test-AvaloniaWindowsPackage.ps1') `
        -PackageDirectory $Package -Runtime win-x64 -NativeAot:$NativeAot -ReportPath $ReportPath -PassThru
    $FileVersion = [version]$Verification.version
}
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
