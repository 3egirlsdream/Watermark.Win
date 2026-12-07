#Requires -Version 7.4
param(
    [Parameter(Mandatory)][string]$PackageDirectory,
    [Parameter(Mandatory)][ValidateSet('win-x64','win-arm64')][string]$Runtime,
    [string]$ReportPath,
    [switch]$NativeAot,
    [switch]$Launch,
    [switch]$Smoke,
    [switch]$PassThru
)

$ErrorActionPreference = 'Stop'
$Package = (Resolve-Path -LiteralPath $PackageDirectory).ProviderPath
$EntryPoint = 'Watermark.Win.exe'
$Executable = Join-Path $Package $EntryPoint
if (!(Test-Path -LiteralPath $Executable -PathType Leaf)) { throw "Missing update entry point '$EntryPoint'." }
if (Test-Path -LiteralPath (Join-Path $Package 'Newtonsoft.Json.dll')) {
    throw 'The Windows package contains the legacy JSON serializer.'
}
if (Test-Path -LiteralPath (Join-Path $Package 'Watermark.Avalonia.exe')) {
    throw 'The package must use the existing Windows executable name.'
}
$VersionInfo = [Diagnostics.FileVersionInfo]::GetVersionInfo($Executable)
$Version = [version]::new($VersionInfo.FileMajorPart, $VersionInfo.FileMinorPart, $VersionInfo.FileBuildPart, $VersionInfo.FilePrivatePart)
if ($Version -le [version]'1.2.27.0') { throw "Package version $Version must be newer than the legacy Windows release." }
foreach ($Property in 'ProductName','FileDescription') {
    if ($VersionInfo.$Property -cne 'Litograph') { throw "Unexpected Windows ${Property}: $($VersionInfo.$Property)" }
}
if ($VersionInfo.OriginalFilename -cne 'Watermark.Win.dll') { throw "Unexpected original filename: $($VersionInfo.OriginalFilename)" }
$IncludedRuntime = $null
if ($NativeAot) {
    foreach ($Name in 'coreclr.dll','Watermark.Win.dll','Watermark.Win.deps.json','Watermark.Win.runtimeconfig.json') {
        if (Test-Path -LiteralPath (Join-Path $Package $Name)) { throw "Unexpected '$Name' in the Native AOT package." }
    }
} else {
    $RuntimeOptions = (Get-Content -LiteralPath (Join-Path $Package 'Watermark.Win.runtimeconfig.json') -Raw | ConvertFrom-Json).runtimeOptions
    $IncludedRuntime = $RuntimeOptions.includedFrameworks | Where-Object name -eq 'Microsoft.NETCore.App'
    if ($RuntimeOptions.tfm -ne 'net10.0' -or $IncludedRuntime.version -notlike '10.*' -or $RuntimeOptions.framework -or $RuntimeOptions.frameworks) {
        throw 'The package must contain the .NET 10 runtime.'
    }
    $Dependencies = Get-Content -LiteralPath (Join-Path $Package 'Watermark.Win.deps.json') -Raw | ConvertFrom-Json
    if ($Dependencies.runtimeTarget.name -ne ".NETCoreApp,Version=v10.0/$Runtime") {
        throw "The dependency manifest does not target $Runtime."
    }
    $LegacyDependencies = @($Dependencies.libraries.PSObject.Properties.Name | Where-Object {
        $_ -match '^Watermark\.(Razor|Andorid|Web)[./]|^Newtonsoft\.Json/|^Microsoft\.(Maui|Web\.WebView2|AspNetCore\.Components\.WebView)[./]'
    })
    if ($LegacyDependencies.Count -ne 0) {
        throw "The Windows package contains legacy dependencies: $($LegacyDependencies -join ', ')."
    }
    foreach ($Name in 'Watermark.Win.dll','Watermark.NativeUI.dll','Avalonia.Win32.dll','Avalonia.Skia.dll') {
        if (!(Test-Path -LiteralPath (Join-Path $Package $Name) -PathType Leaf)) { throw "Missing '$Name' in the Windows package." }
    }
}
foreach ($Name in 'THIRD-PARTY-NOTICES','licenses/Avalonia-MIT.txt','licenses/Phosphor-LICENSE') {
    if (!(Test-Path -LiteralPath (Join-Path $Package $Name) -PathType Leaf)) { throw "Missing '$Name' in the Windows package." }
}

$Manifest = Get-Content -LiteralPath (Join-Path $PSScriptRoot '../native/artifacts/manifest.json') -Raw | ConvertFrom-Json
$NativeArtifact = if ($Runtime -eq 'win-x64') { $Manifest.artifacts.windowsX64 } else { $Manifest.artifacts.windowsArm64 }
$ExpectedMachine = if ($Runtime -eq 'win-x64') { 'Amd64' } else { 'Arm64' }
$NativeLibrary = "runtimes/$Runtime/native/Watermark.Imaging.Native.dll"
$ImagingSlices = @(Get-ChildItem -LiteralPath (Join-Path $Package 'runtimes') -File -Recurse -Filter 'Watermark.Imaging.Native.dll')
if ($ImagingSlices.Count -ne 1 -or !(Test-Path -LiteralPath (Join-Path $Package $NativeLibrary) -PathType Leaf)) {
    throw "The package must contain just the $Runtime imaging library."
}
$Machines = [ordered]@{}
$Binaries = @($EntryPoint,'av_libglesv2.dll','libSkiaSharp.dll','libHarfBuzzSharp.dll',$NativeLibrary)
if (!$NativeAot) { $Binaries += 'coreclr.dll' }
foreach ($Name in $Binaries) {
    $Stream = [IO.File]::OpenRead((Join-Path $Package $Name))
    try {
        $Reader = [System.Reflection.PortableExecutable.PEReader]::new($Stream)
        try {
            $Machine = $Reader.PEHeaders.CoffHeader.Machine.ToString()
            if ($NativeAot -and $Name -eq $EntryPoint -and $null -ne $Reader.PEHeaders.CorHeader) {
                throw 'The Native AOT executable unexpectedly contains a CLR header.'
            }
        }
        finally { $Reader.Dispose() }
    }
    finally { $Stream.Dispose() }
    if ($Machine -ne $ExpectedMachine) { throw "Unexpected machine type '$Machine' for '$Name' in $Runtime." }
    $Machines[$Name] = $Machine
}
$ImagingHash = (Get-FileHash -LiteralPath (Join-Path $Package $NativeLibrary)).Hash.ToLowerInvariant()
if ($ImagingHash -ne $NativeArtifact.binarySha256) { throw "The $Runtime imaging DLL differs from the verified native artifact." }

$Startup = $null
if ($Launch -or $Smoke) {
    $Architecture = [System.Runtime.InteropServices.RuntimeInformation]::OSArchitecture
    if (!$IsWindows -or $Runtime -ne ('win-' + $Architecture.ToString().ToLowerInvariant())) {
        throw 'Runtime verification requires Windows with the same architecture as the package.'
    }
}
if ($Launch) {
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
    private static extern IntPtr SendMessage(IntPtr window, uint message, IntPtr wParam, IntPtr lParam);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern bool PostMessage(IntPtr window, uint message, IntPtr wParam, IntPtr lParam);

    public static bool HasApplicationIcon(IntPtr window) =>
        SendMessage(window, 0x007f, new IntPtr(1), IntPtr.Zero) != IntPtr.Zero; // WM_GETICON, ICON_BIG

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
            if ($Process.MainWindowTitle -ceq 'Litograph' -and $SessionFiles.Count -eq 1) { break }
            Start-Sleep -Milliseconds 150
        } while ([datetime]::UtcNow -lt $Deadline)

        if ($Process.MainWindowTitle -cne 'Litograph' -or $SessionFiles.Count -ne 1) {
            throw "Watermark did not show the workbench and create one startup session. Profile: $Profile"
        }
        $Title = $Process.MainWindowTitle
        $Window = $Process.MainWindowHandle
        if (![WatermarkPackageWindow]::HasApplicationIcon($Window)) { throw 'Windows did not receive the Litograph window icon.' }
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

$RuntimeSmoke = $null
if ($Smoke) {
    if (!$NativeAot) { throw 'The runtime smoke check requires a Native AOT package.' }
    $Scratch = Join-Path ([IO.Path]::GetTempPath()) ('watermark-aot-smoke-' + [Guid]::NewGuid().ToString('N'))
    $LocalData = Join-Path $Scratch 'AppData/Local'
    $RoamingData = Join-Path $Scratch 'AppData/Roaming'
    $null = New-Item -ItemType Directory -Path $LocalData, $RoamingData
    $SmokeReport = Join-Path $Scratch 'smoke.json'
    $ChildEnvironment = @{ USERPROFILE = $Scratch; LOCALAPPDATA = $LocalData; APPDATA = $RoamingData; TEMP = $Scratch; TMP = $Scratch }
    $Arguments = '--verify-native-aot', ('"{0}"' -f $SmokeReport)
    $Process = Start-Process -FilePath $Executable -ArgumentList $Arguments -Environment $ChildEnvironment -WorkingDirectory $Scratch -WindowStyle Hidden -PassThru
    try {
        if (!$Process.WaitForExit(90000)) { throw "Native AOT smoke check timed out. Profile: $Scratch" }
        if ($Process.ExitCode -ne 0 -or !(Test-Path -LiteralPath $SmokeReport -PathType Leaf)) {
            $FatalLog = Join-Path $LocalData 'Litograph/Cache/diagnostics/fatal-startup.log'
            $Failure = if (Test-Path -LiteralPath $FatalLog -PathType Leaf) { Get-Content -LiteralPath $FatalLog -Raw } else { '' }
            throw "Native AOT smoke check failed (exit code $($Process.ExitCode)). Profile: $Scratch $Failure"
        }
        $RuntimeSmoke = Get-Content -LiteralPath $SmokeReport -Raw | ConvertFrom-Json
        if (!$RuntimeSmoke.nativeAot -or $RuntimeSmoke.jsonReflection -ne $false -or
            !$RuntimeSmoke.templateRoundTrip -or !$RuntimeSmoke.workspaceReopen -or
            !$RuntimeSmoke.batchJpeg -or !$RuntimeSmoke.diagnosticReport) {
            throw "Native AOT smoke report is incomplete. Profile: $Scratch"
        }
    }
    finally {
        if (!$Process.HasExited) { $Process.Kill() }
        $Process.Dispose()
    }
}

$Result = [ordered]@{
    runtime = $Runtime
    version = $Version.ToString()
    nativeAot = [bool]$NativeAot
    bundledDotNet = $IncludedRuntime.version
    entryPoint = $Executable
    entryPointSha256 = (Get-FileHash -LiteralPath $Executable).Hash.ToLowerInvariant()
    machines = $Machines
    imagingSha256 = $ImagingHash
    startup = $Startup
    smoke = $RuntimeSmoke
}
if ($ReportPath) {
    $ReportPath = [IO.Path]::GetFullPath($ReportPath)
    $null = New-Item -ItemType Directory -Path (Split-Path -Parent $ReportPath) -Force
    $Result | ConvertTo-Json -Depth 5 | Set-Content -LiteralPath $ReportPath -Encoding utf8
}
$RuntimeDescription = if ($NativeAot) { '.NET 10 Native AOT' } else { ".NET $($IncludedRuntime.version)" }
Write-Host "$Runtime Avalonia package verified ($RuntimeDescription, $ExpectedMachine)."
if ($Startup) { Write-Host "The workbench opened, created session $($Startup.sessionId), and closed normally." }
if ($RuntimeSmoke) { Write-Host 'Native AOT template persistence, workspace recovery, batch JPEG and diagnostics verified.' }
if ($PassThru) { $Result }
