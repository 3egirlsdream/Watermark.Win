#Requires -Version 7.4
param(
    [Parameter(Mandatory)][string]$PackageDirectory,
    [Parameter(Mandatory)][ValidateSet('win-x64','win-arm64')][string]$Runtime,
    [string]$ReportPath,
    [switch]$Launch
)

$ErrorActionPreference = 'Stop'
$Package = (Resolve-Path -LiteralPath $PackageDirectory).Path
$Executable = Join-Path $Package 'Watermark.Avalonia.exe'
$RuntimeOptions = (Get-Content -LiteralPath (Join-Path $Package 'Watermark.Avalonia.runtimeconfig.json') -Raw | ConvertFrom-Json).runtimeOptions
$IncludedRuntime = $RuntimeOptions.includedFrameworks | Where-Object name -eq 'Microsoft.NETCore.App'
if ($RuntimeOptions.tfm -ne 'net10.0' -or $IncludedRuntime.version -notlike '10.*' -or $RuntimeOptions.framework -or $RuntimeOptions.frameworks) {
    throw 'The package must contain the .NET 10 runtime.'
}
$Dependencies = Get-Content -LiteralPath (Join-Path $Package 'Watermark.Avalonia.deps.json') -Raw | ConvertFrom-Json
if ($Dependencies.runtimeTarget.name -ne ".NETCoreApp,Version=v10.0/$Runtime") {
    throw "The dependency manifest does not target $Runtime."
}
$LegacyDependencies = @($Dependencies.libraries.PSObject.Properties.Name | Where-Object {
    $_ -match '^Watermark\.(Razor|Win|Andorid|Web)[./]|^Microsoft\.(Maui|Web\.WebView2|AspNetCore\.Components\.WebView)[./]'
})
if ($LegacyDependencies.Count -ne 0) {
    throw "The Windows package contains legacy dependencies: $($LegacyDependencies -join ', ')."
}
foreach ($Name in 'Watermark.Avalonia.dll','Watermark.NativeUI.dll','Avalonia.Win32.dll','Avalonia.Skia.dll','THIRD-PARTY-NOTICES','licenses/Avalonia-MIT.txt','licenses/Phosphor-LICENSE') {
    if (!(Test-Path -LiteralPath (Join-Path $Package $Name) -PathType Leaf)) { throw "Missing '$Name' in the Windows package." }
}
if (Test-Path -LiteralPath (Join-Path $Package 'Watermark.Win.exe')) {
    throw 'The package contains the legacy Windows entry point.'
}

$Manifest = Get-Content -LiteralPath (Join-Path $PSScriptRoot '../native/artifacts/manifest.json') -Raw | ConvertFrom-Json
$NativeArtifact = if ($Runtime -eq 'win-x64') { $Manifest.artifacts.windowsX64 } else { $Manifest.artifacts.windowsArm64 }
$ExpectedMachine = if ($Runtime -eq 'win-x64') { 'Amd64' } else { 'Arm64' }
$NativeLibrary = "runtimes/$Runtime/native/Watermark.Imaging.Native.dll"
$ImagingSlices = @(Get-ChildItem -LiteralPath (Join-Path $Package 'runtimes') -File -Recurse -Filter 'Watermark.Imaging.Native.dll')
if ($ImagingSlices.Count -ne 1 -or $ImagingSlices[0].FullName -ne (Join-Path $Package $NativeLibrary)) {
    throw "The package must contain just the $Runtime imaging library."
}
$Machines = [ordered]@{}
foreach ($Name in 'Watermark.Avalonia.exe','coreclr.dll','av_libglesv2.dll','libSkiaSharp.dll','libHarfBuzzSharp.dll',$NativeLibrary) {
    $Stream = [IO.File]::OpenRead((Join-Path $Package $Name))
    try {
        $Reader = [System.Reflection.PortableExecutable.PEReader]::new($Stream)
        try { $Machine = $Reader.PEHeaders.CoffHeader.Machine.ToString() }
        finally { $Reader.Dispose() }
    }
    finally { $Stream.Dispose() }
    if ($Machine -ne $ExpectedMachine) { throw "Unexpected machine type '$Machine' for '$Name' in $Runtime." }
    $Machines[$Name] = $Machine
}
$ImagingHash = (Get-FileHash -LiteralPath (Join-Path $Package $NativeLibrary)).Hash.ToLowerInvariant()
if ($ImagingHash -ne $NativeArtifact.binarySha256) { throw "The $Runtime imaging DLL differs from the verified native artifact." }

$Startup = $null
if ($Launch) {
    $Architecture = [System.Runtime.InteropServices.RuntimeInformation]::OSArchitecture
    if (!$IsWindows -or $Runtime -ne ('win-' + $Architecture.ToString().ToLowerInvariant())) {
        throw 'Launch verification requires Windows with the same architecture as the package.'
    }
    if (!('WatermarkPackageWindow' -as [type])) {
        Add-Type @'
using System;
using System.Runtime.InteropServices;
using System.Text;

public static class WatermarkPackageWindow
{
    [DllImport("user32.dll")]
    private static extern IntPtr GetWindow(IntPtr window, uint relationship);

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(IntPtr window, out uint processId);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetWindowText(IntPtr window, StringBuilder title, int length);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern bool PostMessage(IntPtr window, uint message, IntPtr wParam, IntPtr lParam);

    public static bool DismissUpdatePrompt(IntPtr owner, uint processId)
    {
        const uint OwnedEnabledPopup = 6, Close = 0x0010;
        var popup = GetWindow(owner, OwnedEnabledPopup);
        if (popup == IntPtr.Zero || popup == owner) return false;
        if (GetWindowThreadProcessId(popup, out var actualId) == 0 || actualId != processId) return false;

        var title = new StringBuilder(64);
        return GetWindowText(popup, title, title.Capacity) > 0 && title.ToString() == "软件更新"
            && PostMessage(popup, Close, IntPtr.Zero, IntPtr.Zero);
    }
}
'@
    }
    $Scratch = Join-Path ([IO.Path]::GetTempPath()) ('watermark-package-' + [Guid]::NewGuid().ToString('N'))
    $Profile = Join-Path $Scratch 'profile'
    $LocalData = Join-Path $Profile 'AppData/Local'
    $RoamingData = Join-Path $Profile 'AppData/Roaming'
    $Temporary = Join-Path $Scratch 'temp'
    $Working = Join-Path $Scratch 'working'
    $null = New-Item -ItemType Directory -Path $LocalData, $RoamingData, $Temporary, $Working
    $ChildEnvironment = @{ USERPROFILE = $Profile; LOCALAPPDATA = $LocalData; APPDATA = $RoamingData; TEMP = $Temporary; TMP = $Temporary }

    # Check what the Windows known-folder API resolves before starting the application.
    $ResolvedDataPath = Join-Path $Scratch 'local-app-data.txt'
    $Probe = Start-Process -FilePath (Join-Path $PSHOME 'pwsh.exe') -WindowStyle Hidden -PassThru `
        -Environment $ChildEnvironment -RedirectStandardOutput $ResolvedDataPath `
        -ArgumentList '-NoProfile','-NonInteractive','-Command','[Environment]::GetFolderPath([Environment+SpecialFolder]::LocalApplicationData)'
    try {
        if (!$Probe.WaitForExit(10000)) { throw 'The isolated Windows profile check timed out.' }
        if ($Probe.ExitCode -ne 0 -or (Get-Content -LiteralPath $ResolvedDataPath -Raw).Trim() -ne $LocalData) {
            throw 'Windows did not resolve the isolated LocalApplicationData directory.'
        }
    }
    finally {
        if (!$Probe.HasExited) { $Probe.Kill() }
        $Probe.Dispose()
    }

    $Process = Start-Process -FilePath $Executable -Environment $ChildEnvironment -WorkingDirectory $Working -WindowStyle Hidden -PassThru
    try {
        $WindowsData = Join-Path $LocalData 'Litograph'
        $Workspaces = Join-Path $WindowsData 'workspaces'
        $Deadline = [datetime]::UtcNow.AddSeconds(30)
        $SessionFiles = @()
        do {
            $Process.Refresh()
            if ($Process.HasExited) { throw "Watermark exited before startup completed (exit code $($Process.ExitCode))." }
            if (Test-Path -LiteralPath $Workspaces -PathType Container) {
                $SessionFiles = @(Get-ChildItem -LiteralPath $Workspaces -Recurse -File -Filter 'manifest.json')
            }
            if ($Process.MainWindowTitle -eq '轻影 Litograph' -and $SessionFiles.Count -eq 1) { break }
            Start-Sleep -Milliseconds 150
        } while ([datetime]::UtcNow -lt $Deadline)

        if ($Process.MainWindowTitle -ne '轻影 Litograph' -or $SessionFiles.Count -ne 1) {
            throw "Watermark did not show the workbench and create one startup session. Profile: $Profile"
        }
        $Title = $Process.MainWindowTitle
        $Window = $Process.MainWindowHandle
        $Session = Get-Content -LiteralPath $SessionFiles[0].FullName -Raw | ConvertFrom-Json
        if (!$Session.id) { throw 'The startup session manifest has no ID.' }

        $CloseRequested = $false
        $PromptDismissed = $false
        $Deadline = [datetime]::UtcNow.AddSeconds(15)
        while (!$Process.HasExited -and [datetime]::UtcNow -lt $Deadline) {
            # A scheduled update can show its owned dialog while shutdown is starting.
            if (!$PromptDismissed -and [WatermarkPackageWindow]::DismissUpdatePrompt($Window, $Process.Id)) {
                $PromptDismissed = $true
                $CloseRequested = $false
            }
            if (!$CloseRequested) {
                $Process.Refresh()
                $CloseRequested = $Process.CloseMainWindow()
            }
            $null = $Process.WaitForExit(150)
        }
        if (!$CloseRequested -or !$Process.HasExited -or $Process.ExitCode -ne 0) {
            throw "Watermark did not close normally (close requested: $CloseRequested, update prompt dismissed: $PromptDismissed). Profile: $Profile"
        }
        $Startup = [ordered]@{
            title = $Title; profile = $Profile; sessionId = $Session.id
            updatePromptDismissed = $PromptDismissed; cleanExit = $true
        }
    }
    finally {
        if (!$Process.HasExited) { $Process.Kill() }
        $Process.Dispose()
    }
}

$Result = [ordered]@{
    runtime = $Runtime
    bundledDotNet = $IncludedRuntime.version
    entryPoint = $Executable
    entryPointSha256 = (Get-FileHash -LiteralPath $Executable).Hash.ToLowerInvariant()
    machines = $Machines
    imagingSha256 = $ImagingHash
    startup = $Startup
}
if ($ReportPath) {
    $ReportPath = [IO.Path]::GetFullPath($ReportPath)
    $null = New-Item -ItemType Directory -Path (Split-Path -Parent $ReportPath) -Force
    $Result | ConvertTo-Json -Depth 5 | Set-Content -LiteralPath $ReportPath -Encoding utf8
}
Write-Host "$Runtime Avalonia package verified (.NET $($IncludedRuntime.version), $ExpectedMachine)."
if ($Startup) { Write-Host "The workbench opened, created session $($Startup.sessionId), and closed normally." }
