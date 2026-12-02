#Requires -Version 7.4
param([Parameter(Mandatory)][version]$Version, [Parameter(Mandatory)][string]$Compiler,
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
    $Record = @{success=$true; data=@{CLIENT='WatermarkV3'; VERSION=$Version.ToString(); PATH="$Origin/releases/windows/$($Archive.Name)"}}
    $Record | ConvertTo-Json | Set-Content "$TestRoot/feed.json" -Encoding utf8
    $Server = Start-Process python -ArgumentList '-m','http.server',"$Port",'--bind','127.0.0.1' -WorkingDirectory $TestRoot -WindowStyle Hidden -PassThru
    & "$PSScriptRoot/Build-WindowsInstaller.ps1" -Version $Version -Directory $Files -Compiler $Compiler -TestServer $Origin
    if ($LegacyArchive) { [IO.Compression.ZipFile]::ExtractToDirectory((Resolve-Path -LiteralPath $LegacyArchive).ProviderPath, $Install, $true) }
    $Templates = New-Item -ItemType Directory -Force -Path "$Install/Templates"
    Set-Content "$Templates/user-template.json" '{"id":"preserve"}' -NoNewline
    $Log = Join-Path $TestRoot 'setup.log'
    $Args = "/VERYSILENT /SUPPRESSMSGBOXES /NORESTART /TASKS=`"`" /DIR=`"$Install`" /LOG=`"$Log`""
    $Process = Start-Process "$Files/Watermark.Win.Update.exe" -ArgumentList $Args -PassThru
    if (!$Process.WaitForExit(180000) -or $Process.ExitCode -ne 0) { throw "Installer failed. See $Log" }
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
    $Report = Join-Path $TestRoot 'smoke.json'
    $Process = Start-Process $Exe.FullName -ArgumentList "--verify-native-aot `"$Report`"" -WorkingDirectory $Install -PassThru
    if (!$Process.WaitForExit(90000) -or $Process.ExitCode -ne 0 -or !(Get-Content $Report -Raw | ConvertFrom-Json).nativeAot) {
        throw 'Installed AOT application failed its runtime smoke check.'
    }
    $Passed = $true
    Write-Host "Verified installer download, ZIP hash, original directory, all archived files, existing template and AOT startup."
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
