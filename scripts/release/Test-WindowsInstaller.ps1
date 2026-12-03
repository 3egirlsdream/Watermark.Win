#Requires -Version 7.4
param([Parameter(Mandatory)][version]$Version, [Parameter(Mandatory)][version]$InstallerVersion,
      [string]$Directory = 'artifacts/windows-release', [string]$LegacyArchive)
$ErrorActionPreference = 'Stop'
$Archive = Get-Item (Join-Path $Directory "Litograph-Windows-$Version.zip")
$TestRoot = Join-Path ([IO.Path]::GetTempPath()) ('litograph-install-' + [guid]::NewGuid().ToString('N'))
$Files = Join-Path $TestRoot 'releases/windows'
$Install = Join-Path $TestRoot 'previous install'
$null = New-Item -ItemType Directory -Path $Files, $Install
$Listener = [Net.Sockets.TcpListener]::new([Net.IPAddress]::Loopback, 0)
$Listener.Start()
$Port = $Listener.LocalEndpoint.Port
$Listener.Stop()
$Origin = "http://127.0.0.1:$Port"
$Server = $null
try {
    Copy-Item $Archive.FullName $Files
    Copy-Item -LiteralPath ($Archive.FullName + '.sha256') -Destination $Files
    $Record = @{success=$true; data=@{CLIENT='WatermarkV3'; VERSION=$Version.ToString(); PATH="$Origin/releases/windows/$($Archive.Name)"}}
    $Record | ConvertTo-Json | Set-Content "$TestRoot/feed.json" -Encoding utf8
    $Server = Start-Process python -ArgumentList '-m','http.server',"$Port",'--bind','127.0.0.1' -WorkingDirectory $TestRoot -WindowStyle Hidden -PassThru
    & "$PSScriptRoot/Build-WindowsInstaller.ps1" -Version $InstallerVersion -Directory $Files -TestServer $Origin
    $Installer = Join-Path $Files 'Watermark.Win.Update.exe'
    $Info = (Get-Item -LiteralPath $Installer).VersionInfo
    if ($Info.FileVersion -ne "$InstallerVersion.0" -or $Info.ProductName -cne 'Watermark.Win.Update') {
        throw 'Updater identity differs from the app handoff contract.'
    }
    Invoke-WebRequest "$Origin/feed.json" -ConnectionTimeoutSeconds 5 -OperationTimeoutSeconds 5 | Out-Null
    if ($LegacyArchive) { [IO.Compression.ZipFile]::ExtractToDirectory((Resolve-Path -LiteralPath $LegacyArchive).ProviderPath, $Install, $true) }
    $Templates = New-Item -ItemType Directory -Force -Path "$Install/Templates"
    Set-Content "$Templates/user-template.json" '{"id":"preserve"}' -NoNewline
    function Invoke-Installer([string]$Target, [string[]]$Handoff = @(), [int]$ExpectedExitCode = 0) {
        $Start = [Diagnostics.ProcessStartInfo]::new($Installer)
        $Start.ArgumentList.Add('--quiet')
        $Start.ArgumentList.Add("/DIR=$Target")
        foreach ($Argument in $Handoff) { $Start.ArgumentList.Add($Argument) }
        $Updater = [Diagnostics.Process]::Start($Start)
        try {
            if (!$Updater.WaitForExit(180000)) {
                $Updater.Kill($true)
                throw 'Windows native installer timed out.'
            }
            if ($Updater.ExitCode -ne $ExpectedExitCode) {
                throw "Updater returned $($Updater.ExitCode), expected $ExpectedExitCode. Test files are in $TestRoot."
            }
        } finally { $Updater.Dispose() }
    }
    Invoke-Installer $Install
    Remove-Item -LiteralPath "$TestRoot/feed.json"
    $Pinned = @('--version', $Version.ToString())
    Invoke-Installer $Install -Handoff $Pinned
    if ((Get-Content "$Templates/user-template.json" -Raw) -cne '{"id":"preserve"}') { throw 'Existing template changed.' }
    $Zip = [IO.Compression.ZipFile]::OpenRead($Archive.FullName)
    try {
        foreach ($Entry in $Zip.Entries) {
            $Stream = $Entry.Open()
            try { $Hash = Get-FileHash -InputStream $Stream }
            finally { $Stream.Dispose() }
            $InstalledHash = Get-FileHash -LiteralPath (Join-Path $Install $Entry.FullName)
            if ($Hash.Hash -ne $InstalledHash.Hash) { throw "Installer did not install $($Entry.FullName) correctly." }
        }
    } finally { $Zip.Dispose() }
    $Exe = Get-Item "$Install/Watermark.Win.exe"
    if ($Exe.VersionInfo.FileVersion -ne "$Version.0") { throw 'Installed version mismatch.' }
    $OriginalExeHash = (Get-FileHash -LiteralPath $Exe.FullName).Hash
    $ClosedApp = Start-Process -FilePath $env:ComSpec -ArgumentList '/d','/c','exit','0' -WindowStyle Hidden -PassThru
    try {
        if (!$ClosedApp.WaitForExit(5000)) { throw 'The installer cancellation fixture did not exit.' }
        Invoke-Installer $Install -Handoff ($Pinned + @('--pid', $ClosedApp.Id.ToString())) -ExpectedExitCode 1
        if ((Get-FileHash -LiteralPath $Exe.FullName).Hash -ne $OriginalExeHash) { throw 'An exited app still triggered installation.' }
    } finally { $ClosedApp.Dispose() }
    $ServedArchive = Join-Path $Files $Archive.Name
    Add-Content -LiteralPath $ServedArchive -Value 'bad checksum'
    Invoke-Installer $Install -Handoff $Pinned -ExpectedExitCode 1
    if ((Get-FileHash -LiteralPath $Exe.FullName).Hash -ne $OriginalExeHash) { throw 'Invalid ZIP altered the installation.' }
    Copy-Item -LiteralPath $Archive.FullName -Destination $ServedArchive -Force
    $Blocked = Join-Path $TestRoot 'rollback install'
    $null = New-Item -ItemType Directory "$Blocked/Watermark.Win.exe"
    $Sentinel = 'native updater rollback'
    $Zip = [IO.Compression.ZipFile]::OpenRead($Archive.FullName)
    try {
        $Entries = @($Zip.Entries | Where-Object FullName -ne 'Watermark.Win.exe' | Select-Object -ExpandProperty FullName)
    } finally { $Zip.Dispose() }
    foreach ($Entry in $Entries) {
        $Path = Join-Path $Blocked $Entry
        $null = New-Item -ItemType Directory -Force (Split-Path -Parent $Path)
        Set-Content -LiteralPath $Path -Value $Sentinel -NoNewline
    }
    Invoke-Installer $Blocked -Handoff $Pinned -ExpectedExitCode 1
    foreach ($Entry in $Entries) {
        if ((Get-Content -LiteralPath (Join-Path $Blocked $Entry) -Raw) -cne $Sentinel) { throw "Failed to restore $Entry." }
    }
    $Report = Join-Path $TestRoot 'smoke.json'
    $Process = Start-Process $Exe.FullName -ArgumentList "--verify-native-aot `"$Report`"" -WorkingDirectory $Install -PassThru
    if (!$Process.WaitForExit(90000) -or $Process.ExitCode -ne 0 -or !(Get-Content $Report -Raw | ConvertFrom-Json).nativeAot) {
        throw 'Installed AOT application failed its runtime smoke check.'
    }
    $Passed = $true
    Write-Host "Verified feed and pinned downloads, corrupt ZIP rejection, failed overwrite rollback, original directory, existing template, archived files and AOT startup."
} finally {
    if ($null -ne $Server) {
        if (!$Server.HasExited) { $Server.Kill(); $Server.WaitForExit() }
        $Server.Dispose()
    }
    if ($Passed) {
        # Virus scanners can briefly hold a freshly executed native DLL open.
        for ($Attempt = 0; $Attempt -lt 5; $Attempt++) {
            try { Remove-Item -LiteralPath $TestRoot -Recurse -Force; break }
            catch {
                if ($Attempt -eq 4) { Write-Warning "Temporary installer test files remain at $TestRoot" }
                else { Start-Sleep -Seconds 1 }
            }
        }
    }
}
