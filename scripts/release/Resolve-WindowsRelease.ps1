# Windows PowerShell is available before any .NET desktop runtime is installed.
param([string]$Feed, [string]$Cdn, [string]$InstallDir, [string]$ResultFile)
$ErrorActionPreference = 'Stop'
try {
    [Net.ServicePointManager]::SecurityProtocol = [Net.SecurityProtocolType]::Tls12
    $release = Invoke-RestMethod -Uri $Feed -TimeoutSec 30
    $version = $release.data.VERSION
    if ($release.success -ne $true -or $release.data.CLIENT -cne 'WatermarkV3' -or
        $version -notmatch '^\d+\.\d+\.\d+$' -or
        $release.data.PATH -cne "$Cdn/releases/windows/Litograph-Windows-$version.zip") {
        throw 'Invalid Windows release record.'
    }
    $installed = Join-Path $InstallDir 'Watermark.Win.exe'
    if (Test-Path -LiteralPath $installed) {
        $info = [Diagnostics.FileVersionInfo]::GetVersionInfo($installed)
        $existing = [version]::new($info.FileMajorPart, $info.FileMinorPart, $info.FileBuildPart, $info.FilePrivatePart)
        if ($existing -gt [version]"$version.0") { throw "A newer version ($existing) is already installed." }
    }
    [IO.File]::WriteAllText($ResultFile, $version, [Text.Encoding]::ASCII)
} catch {
    [IO.File]::WriteAllText($ResultFile, $_.Exception.Message)
    exit 1
}
