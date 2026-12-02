param([string]$Bash, [string]$CMakeDirectory)
$ErrorActionPreference = 'Stop'
$Repository = (Resolve-Path (Join-Path $PSScriptRoot '../..')).Path
if (-not $Bash) {
    $GitBash = if ($IsWindows) { Join-Path $env:ProgramFiles 'Git/bin/bash.exe' } else { '/bin/bash' }
    $Bash = if (Test-Path -LiteralPath $GitBash) { $GitBash } else { (Get-Command bash -ErrorAction Stop).Source }
}
$OriginalPath = $env:PATH
$PreviousMacAbi = $env:WMI_MACOS_X64_ARTIFACT_ABI
$Root = Join-Path ([IO.Path]::GetTempPath()) ('watermark desktop packaging ' + [Guid]::NewGuid().ToString('N'))
$ArtifactsRoot = Join-Path $Root 'native/artifacts'
$ManifestPath = Join-Path $ArtifactsRoot 'manifest.json'
$Checks = 0
function Assert-Check([bool]$Condition, [string]$Message) {
    if (-not $Condition) { throw $Message }
    $script:Checks++
}
function Invoke-Manifest {
    $Result = & $Bash (Join-Path $Root 'native/scripts/update-native-manifest.sh') 2>&1
    if ($LASTEXITCODE -ne 0) { throw ($Result -join "`n") }
    Get-Content -LiteralPath $ManifestPath -Raw | ConvertFrom-Json
}
function Evaluate-Content([string]$Runtime = '') {
    $Result = & dotnet msbuild (Join-Path $Root 'Packaging.csproj') -nologo -getItem:Content "-p:RuntimeIdentifier=$Runtime" 2>&1
    if ($LASTEXITCODE -ne 0) { throw ($Result -join "`n") }
    ($Result -join "`n" | ConvertFrom-Json).Items.Content
}
try {
    if ($CMakeDirectory) { $env:PATH = $CMakeDirectory + [IO.Path]::PathSeparator + $env:PATH }
    New-Item -ItemType Directory -Path (Join-Path $Root 'native/scripts'), (Join-Path $Root 'native/cmake'), $ArtifactsRoot -Force | Out-Null
    foreach ($File in @('native/scripts/update-native-manifest.sh', 'native/scripts/update-native-manifest.ps1', 'native/cmake/ReadArtifactAbi.cmake', 'native/dependencies.lock.json', 'native/Watermark.Native.Desktop.targets')) {
        Copy-Item -LiteralPath (Join-Path $Repository $File) -Destination (Join-Path $Root $File)
    }
    # Deliberately tiny fixture bytes test metadata and publication guards, not Mach-O execution.
    $Seed = Get-Content -LiteralPath (Join-Path $Repository 'native/artifacts/manifest.json') -Raw | ConvertFrom-Json
    foreach ($Entry in $Seed.artifacts.PSObject.Properties) {
        $Path = Join-Path $ArtifactsRoot $Entry.Value.path
        New-Item -ItemType Directory -Path (Split-Path $Path) -Force | Out-Null
        [IO.File]::WriteAllText($Path, 'manifest fixture: ' + $Entry.Name)
    }
    foreach ($Architecture in @('arm64', 'x64')) {
        $Relative = "osx-$Architecture/libWatermark.Imaging.Native.dylib"
        $Path = Join-Path $ArtifactsRoot $Relative
        New-Item -ItemType Directory -Path (Split-Path $Path) -Force | Out-Null
        [IO.File]::WriteAllText($Path, "manifest fixture: osx-$Architecture")
        $Abi = if ($Architecture -eq 'arm64') { 4 } else { 3 }
        $Seed.artifacts | Add-Member -NotePropertyName "macos$($Architecture.Substring(0,1).ToUpperInvariant())$($Architecture.Substring(1))" -NotePropertyValue ([pscustomobject]@{ path = $Relative; nativeAbiVersion = $Abi }) -Force
    }
    [IO.File]::WriteAllText($ManifestPath, ($Seed | ConvertTo-Json -Depth 20))
    $First = Invoke-Manifest
    foreach ($Entry in $Seed.artifacts.PSObject.Properties) {
        Assert-Check ($First.artifacts.($Entry.Name).nativeAbiVersion -eq $Entry.Value.nativeAbiVersion) "Shell updater changed untouched ABI: $($Entry.Name)"
    }
    Assert-Check (-not $First.desktopArtifactSetReady) 'A partial desktop artifact set was marked ready.'
    foreach ($Entry in $First.artifacts.PSObject.Properties) {
        $Hash = (Get-FileHash -LiteralPath (Join-Path $ArtifactsRoot $Entry.Value.path) -Algorithm SHA256).Hash.ToLowerInvariant()
        Assert-Check ($Entry.Value.binarySha256 -ceq $Hash) "Wrong binary hash for $($Entry.Name)"
    }
    $env:WMI_MACOS_X64_ARTIFACT_ABI = '4'
    try { $Second = Invoke-Manifest } finally { $env:WMI_MACOS_X64_ARTIFACT_ABI = $PreviousMacAbi }
    Assert-Check ($Second.desktopArtifactSetReady) 'A complete ABI 4 desktop set was not marked ready.'
    & (Join-Path $Root 'native/scripts/update-native-manifest.ps1') -Arch x64 | Out-Null
    $Third = Invoke-Manifest
    Assert-Check ($Third.artifacts.macosArm64.nativeAbiVersion -eq 4 -and $Third.artifacts.macosX64.nativeAbiVersion -eq 4) 'PowerShell/shell round trip lost macOS ABIs.'
    foreach ($Entry in $Third.artifacts.PSObject.Properties) {
        Assert-Check ($Entry.Value.nativeAbiVersion -eq $Second.artifacts.($Entry.Name).nativeAbiVersion) "Round trip changed ABI: $($Entry.Name)"
    }
    [IO.File]::WriteAllText((Join-Path $Root 'Packaging.csproj'), '<Project Sdk="Microsoft.NET.Sdk"><PropertyGroup><TargetFramework>net10.0</TargetFramework></PropertyGroup><Import Project="native/Watermark.Native.Desktop.targets" /></Project>')
    Assert-Check (@(Evaluate-Content).Count -eq 4) 'Portable packaging did not retain all available desktop slices.'
    foreach ($Runtime in @('win-x64', 'win-arm64', 'osx-x64', 'osx-arm64')) {
        $Content = @(Evaluate-Content $Runtime)
        Assert-Check ($Content.Count -eq 1 -and $Content[0].Link.StartsWith("runtimes/$Runtime/native/")) "Wrong published native slice for $Runtime"
        Assert-Check ($Content[0].CopyToPublishDirectory -eq 'PreserveNewest') "Publish metadata missing for $Runtime"
        $Result = & dotnet msbuild (Join-Path $Root 'Packaging.csproj') -nologo -t:ValidateWatermarkDesktopNative "-p:RuntimeIdentifier=$Runtime" 2>&1
        Assert-Check ($LASTEXITCODE -eq 0) "Existing native slice rejected: $Runtime $Result"
    }
    Remove-Item -LiteralPath (Join-Path $ArtifactsRoot 'osx-arm64/libWatermark.Imaging.Native.dylib')
    $Result = & dotnet msbuild (Join-Path $Root 'Packaging.csproj') -nologo -t:ValidateWatermarkDesktopNative -p:RuntimeIdentifier=osx-arm64 2>&1
    Assert-Check ($LASTEXITCODE -ne 0 -and ($Result -join "`n").Contains('Missing osx-arm64 imaging library')) 'A macOS publish without its native library was accepted.'
    $Fourth = Invoke-Manifest
    Assert-Check (-not $Fourth.desktopArtifactSetReady) 'A removed native binary still counted as ready.'
    $Result = & dotnet msbuild (Join-Path $Root 'Packaging.csproj') -nologo -t:ValidateWatermarkDesktopNative -p:RuntimeIdentifier=linux-x64 2>&1
    Assert-Check ($LASTEXITCODE -ne 0 -and ($Result -join "`n").Contains('Unsupported desktop native runtime')) 'Unsupported native publishing was accepted.'
    $Invalid = '{ invalid metadata'; [IO.File]::WriteAllText($ManifestPath, $Invalid)
    & $Bash (Join-Path $Root 'native/scripts/update-native-manifest.sh') 2>&1 | Out-Null
    Assert-Check ($LASTEXITCODE -ne 0 -and [IO.File]::ReadAllText($ManifestPath) -ceq $Invalid) 'Invalid existing metadata was overwritten.'
    Write-Host "Desktop packaging: $Checks checks passed (manifest, hashes, partial rebuilds, runtime selection, publish guards)."
}
finally {
    $env:PATH = $OriginalPath
    $Resolved = [IO.Path]::GetFullPath($Root)
    $Allowed = [IO.Path]::GetFullPath([IO.Path]::GetTempPath()).TrimEnd([IO.Path]::DirectorySeparatorChar) + [IO.Path]::DirectorySeparatorChar
    if ($Resolved.StartsWith($Allowed, [StringComparison]::OrdinalIgnoreCase) -and (Split-Path $Resolved -Leaf) -match '^watermark desktop packaging [0-9a-f]{32}$') {
        Remove-Item -LiteralPath $Resolved -Recurse -Force
    }
}

# Some assertions intentionally run failing child commands. Report the result
# of the checks when invoked as a standalone CI step.
exit 0
