#Requires -Version 7.4
param([Parameter(Mandatory)][version]$Version,
      [string]$Directory = 'artifacts/windows-release',
      [uri]$TestServer)

$ErrorActionPreference = 'Stop'
if ($Version.Revision -ne -1 -or $Version.Build -lt 0 -or $Version.Major -gt 65535 -or
    $Version.Minor -gt 65535 -or $Version.Build -gt 65535) { throw 'Expected a three-part Windows version.' }
$Directory = (Resolve-Path -LiteralPath $Directory).ProviderPath
$Archive = Get-Item -LiteralPath (Join-Path $Directory "Litograph-Windows-$Version.zip")
$Hash = (Get-FileHash -LiteralPath $Archive.FullName).Hash.ToLowerInvariant()
$Feed = 'https://thankful.top/api/CloudSync/GetVersion?Client=WatermarkV3'
$Cdn = 'https://cdn.thankful.top'
if ($TestServer) {
    if ($TestServer.Scheme -ne 'http' -or $TestServer.Host -ne '127.0.0.1') {
        throw 'Installer test feed must use HTTP on 127.0.0.1.'
    }
    $Cdn = $TestServer.GetLeftPart([UriPartial]::Authority)
    $Feed = "$Cdn/feed.json"
}

$VsWhere = Join-Path ([Environment]::GetEnvironmentVariable('ProgramFiles(x86)')) 'Microsoft Visual Studio/Installer/vswhere.exe'
$VS = & $VsWhere -latest -products '*' -requires Microsoft.VisualStudio.Component.VC.Tools.x86.x64 -property installationPath
if (!$VS) { throw 'Install Visual Studio with Desktop development with C++.' }
$VcVars = Join-Path $VS 'VC/Auxiliary/Build/vcvars64.bat'
$Source = Join-Path $PSScriptRoot 'windows-updater'
# Original artwork from JointWatermark.Update v3.
$Icon = (Join-Path $Source 'update.ico').Replace('\', '/')
$Image = (Join-Path $Source 'update.png').Replace('\', '/')
$Build = [IO.Directory]::CreateTempSubdirectory('litograph-updater-build-')
$Installer = Join-Path $Directory 'Watermark.Win.Update.exe'
try {
    $Loopback = ($null -ne $TestServer).ToString().ToLowerInvariant()
    @"
#pragma once
inline constexpr wchar_t buildVersion[] = L"$Version";
inline constexpr char archiveHash[] = "$Hash";
inline constexpr wchar_t feed[] = L"$Feed";
inline constexpr wchar_t cdn[] = L"$Cdn";
inline constexpr bool allowLoopback = $Loopback;
"@ | Set-Content -LiteralPath "$Build/ReleaseConfig.h" -Encoding ascii

    @"
#include <winver.h>
1 ICON "$Icon"
2 RCDATA "$Image"
1 VERSIONINFO
FILEVERSION $($Version.Major),$($Version.Minor),$($Version.Build),0
PRODUCTVERSION $($Version.Major),$($Version.Minor),$($Version.Build),0
FILEOS VOS_NT_WINDOWS32
FILETYPE VFT_APP
BEGIN
    BLOCK "StringFileInfo"
    BEGIN
        BLOCK "040904B0"
        BEGIN
            VALUE "FileDescription", "Litograph Windows Updater\0"
            VALUE "FileVersion", "$Version.0\0"
            VALUE "ProductName", "Watermark.Win.Update\0"
            VALUE "ProductVersion", "$Version.0\0"
        END
    END
    BLOCK "VarFileInfo"
    BEGIN
        VALUE "Translation", 0x0409, 1200
    END
END
"@ | Set-Content -LiteralPath "$Build/Updater.rc" -Encoding Unicode

    @'
<?xml version="1.0" encoding="UTF-8" standalone="yes"?>
<assembly xmlns="urn:schemas-microsoft-com:asm.v1" manifestVersion="1.0">
  <dependency>
    <dependentAssembly>
      <assemblyIdentity type="win32" name="Microsoft.Windows.Common-Controls" version="6.0.0.0"
                        processorArchitecture="*" publicKeyToken="6595b64144ccf1df" language="*" />
    </dependentAssembly>
  </dependency>
  <application xmlns="urn:schemas-microsoft-com:asm.v3">
    <windowsSettings>
      <longPathAware xmlns="http://schemas.microsoft.com/SMI/2016/WindowsSettings">true</longPathAware>
    </windowsSettings>
  </application>
</assembly>
'@ | Set-Content -LiteralPath "$Build/Updater.manifest" -Encoding ascii

    @"
@echo off
call "$VcVars" >nul
if errorlevel 1 exit /b 1
rc.exe /nologo Updater.rc
if errorlevel 1 exit /b 1
cl.exe /nologo /std:c++20 /O1 /MT /EHsc /utf-8 /W4 /DUNICODE /D_UNICODE /DNOMINMAX /I. /I"%WindowsSdkDir%Include\%WindowsSDKVersion%cppwinrt" "$Source\Install.cpp" "$Source\Window.cpp" Updater.res /Fe:Updater.exe /link /SUBSYSTEM:WINDOWS /MANIFEST:EMBED /MANIFESTINPUT:Updater.manifest /DYNAMICBASE /NXCOMPAT bcrypt.lib winhttp.lib windowsapp.lib ole32.lib oleaut32.lib uuid.lib shell32.lib shlwapi.lib user32.lib gdi32.lib gdiplus.lib version.lib advapi32.lib
if errorlevel 1 exit /b 1
dumpbin.exe /nologo /dependents Updater.exe
"@ | Set-Content -LiteralPath "$Build/Build.cmd" -Encoding oem

    Push-Location -LiteralPath $Build.FullName
    try {
        $CompilerOutput = & $env:ComSpec /d /c Build.cmd
        $CompilerOutput | Write-Host
        if ($LASTEXITCODE -ne 0) { throw 'Windows native installer compilation failed.' }
        if ($CompilerOutput -match '^\s*(mscoree|vcruntime[^.]*|msvcp[^.]*)\.dll\s*$') {
            throw 'The installer imports a separately installed runtime.'
        }
        if ((Get-Item -LiteralPath 'Updater.exe').Length -gt 512KB) { throw 'The installer exceeds 512 KiB.' }
        Copy-Item -LiteralPath 'Updater.exe' -Destination $Installer -Force
    } finally { Pop-Location }
    [IO.File]::WriteAllText($Archive.FullName + '.sha256', $Hash)
    Write-Host "Windows native installer: $Installer ($((Get-Item -LiteralPath $Installer).Length) bytes)"
} finally { $Build.Delete($true) }
