#Requires -Version 7.4
param([Parameter(Mandatory)][version]$Version,
      [string]$Directory = 'artifacts/windows-release',
      [string]$Compiler = "${env:ProgramFiles(x86)}/Inno Setup 6/ISCC.exe",
      [uri]$TestServer)
$ErrorActionPreference = 'Stop'
$Directory = (Resolve-Path $Directory).Path
$Archive = Get-Item (Join-Path $Directory "Litograph-Windows-$Version.zip")
$Zip = [IO.Compression.ZipFile]::OpenRead($Archive.FullName)
try { $Bytes = [long]($Zip.Entries | Measure-Object Length -Sum).Sum }
finally { $Zip.Dispose() }
$Hash = (Get-FileHash -LiteralPath $Archive.FullName).Hash.ToLowerInvariant()
$Arguments = @("/O$Directory", "/DDesktopVersion=$Version", "/DPayloadSize=$Bytes", "/DPayloadSHA256=$Hash")
if ($TestServer) {
    if (!$TestServer.IsLoopback) { throw 'Installer test feed must be loopback.' }
    $Origin = $TestServer.GetLeftPart([UriPartial]::Authority)
    $Arguments += "/DFeed=$Origin/feed.json", "/DCdn=$Origin"
}
& $Compiler @Arguments (Join-Path $PSScriptRoot 'WindowsInstaller.iss')
if ($LASTEXITCODE -ne 0) { throw 'Windows installer compilation failed.' }
[IO.File]::WriteAllText($Archive.FullName + '.sha256', $Hash)
