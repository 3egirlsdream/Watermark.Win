param(
    [ValidateSet('arm64-v8a', 'x86_64')][string[]]$Abi = @('arm64-v8a', 'x86_64'),
    [string]$NdkRoot = 'C:/Program Files (x86)/Android/android-sdk/ndk/26.1.10909125',
    [string]$CMake,
    [string]$Ninja,
    [ValidateRange(1, 32)][int]$Jobs = 4,
    [switch]$BuildTests
)
$ErrorActionPreference = 'Stop'
$Root = (Resolve-Path (Join-Path $PSScriptRoot '../..')).Path
function Find-Tool([string]$ExplicitPath, [string]$Name) {
    if ($ExplicitPath) { return (Resolve-Path -LiteralPath $ExplicitPath).Path }
    $Command = Get-Command $Name -ErrorAction SilentlyContinue
    if ($Command) { return $Command.Source }
    $Tool = Get-ChildItem (Join-Path $env:ProgramFiles 'Microsoft Visual Studio') -Filter $Name -Recurse -File |
        Select-Object -First 1 -ExpandProperty FullName
    if (-not $Tool) { throw "Install $Name or pass its path explicitly." }
    return $Tool
}
function Assert-Succeeded([string]$Operation) {
    if ($LASTEXITCODE -ne 0) { throw "$Operation failed with exit code $LASTEXITCODE." }
}
$CMake = Find-Tool $CMake 'cmake.exe'
$Ninja = Find-Tool $Ninja 'ninja.exe'
$NdkRoot = (Resolve-Path -LiteralPath $NdkRoot).Path
if ((Get-Content (Join-Path $NdkRoot 'source.properties') -Raw) -notmatch 'Pkg\.Revision\s*=\s*26\.1\.10909125\s') {
    throw 'The reproducible Android build requires NDK 26.1.10909125.'
}
$LlvmBin = Join-Path $NdkRoot 'toolchains/llvm/prebuilt/windows-x86_64/bin'
& $CMake "-DWMI_ROOT=$Root" -DWMI_EXTRACT=ON -P (Join-Path $Root 'native/cmake/PrepareLockedDependencies.cmake')
Assert-Succeeded 'Locked dependency verification'

foreach ($CurrentAbi in $Abi) {
    $BuildRoot = Join-Path $Root "native/build/android16kb/$CurrentAbi"
    $Stage = Join-Path $Root "native/stage/android16kb/$CurrentAbi"
    $Source = Join-Path $Root 'native/third_party'
    New-Item -ItemType Directory -Force -Path $BuildRoot, $Stage | Out-Null
    $Common = @('-G', 'Ninja', "-DCMAKE_MAKE_PROGRAM=$Ninja",
        "-DCMAKE_TOOLCHAIN_FILE=$NdkRoot/build/cmake/android.toolchain.cmake",
        "-DANDROID_ABI=$CurrentAbi", '-DANDROID_PLATFORM=android-24', '-DANDROID_STL=c++_static',
        '-DCMAKE_TRY_COMPILE_TARGET_TYPE=STATIC_LIBRARY', '-DCMAKE_BUILD_TYPE=Release',
        '-DCMAKE_POLICY_VERSION_MINIMUM=3.5', "-DCMAKE_INSTALL_PREFIX=$Stage",
        '-DCMAKE_INSTALL_LIBDIR=lib', "-DCMAKE_PREFIX_PATH=$Stage", "-DCMAKE_FIND_ROOT_PATH=$Stage",
        '-DBUILD_SHARED_LIBS=OFF', '-DBUILD_TESTING=OFF')
    function Install-Dependency([string]$Name, [string]$SourcePath, [string[]]$Options) {
        $BuildPath = Join-Path $BuildRoot $Name
        & $CMake -S $SourcePath -B $BuildPath @Common @Options
        Assert-Succeeded "$CurrentAbi $Name configure"
        & $CMake --build $BuildPath --parallel $Jobs
        Assert-Succeeded "$CurrentAbi $Name build"
        & $CMake --install $BuildPath
        Assert-Succeeded "$CurrentAbi $Name install"
    }
    Install-Dependency 'expat' "$Source/libexpat-R_2_7_2/expat" @(
        '-DEXPAT_BUILD_DOCS=OFF', '-DEXPAT_BUILD_EXAMPLES=OFF', '-DEXPAT_BUILD_TESTS=OFF',
        '-DEXPAT_BUILD_TOOLS=OFF', '-DEXPAT_SHARED_LIBS=OFF')
    Install-Dependency 'yaml-cpp' "$Source/yaml-cpp-0.8.0" @(
        '-DYAML_CPP_BUILD_TESTS=OFF', '-DYAML_CPP_BUILD_TOOLS=OFF', '-DYAML_CPP_BUILD_CONTRIB=OFF', '-DYAML_BUILD_SHARED_LIBS=OFF')
    Install-Dependency 'Imath' "$Source/Imath-3.2.1" @(
        '-DIMATH_BUILD_TESTS=OFF', '-DIMATH_BUILD_EXAMPLES=OFF', '-DIMATH_BUILD_PYTHON=OFF')
    Install-Dependency 'pystring' "$Root/native/cmake/pystring-static" @("-DPYSTRING_SOURCE_DIR=$Source/pystring-1.1.4")
    Install-Dependency 'zlib' "$Source/zlib-1.3.2" @('-DZLIB_BUILD_SHARED=OFF', '-DZLIB_BUILD_STATIC=ON', '-DZLIB_BUILD_TESTING=OFF')
    $Zlib = @("-DZLIB_ROOT=$Stage", "-DZLIB_LIBRARY=$Stage/lib/libz.a", "-DZLIB_INCLUDE_DIR=$Stage/include")
    Install-Dependency 'LibRaw' "$Root/native/cmake/libraw-static" ($Zlib + @("-DLIBRAW_SOURCE_DIR=$Source/LibRaw-0.22.1"))
    Install-Dependency 'minizip-ng' "$Source/minizip-ng-4.0.10" ($Zlib + @(
        '-DMZ_FETCH_LIBS=OFF', '-DMZ_FORCE_FETCH_LIBS=OFF', '-DMZ_BZIP2=OFF', '-DMZ_LZMA=OFF',
        '-DMZ_ZSTD=OFF', '-DMZ_OPENSSL=OFF', '-DMZ_LIBBSD=OFF', '-DMZ_LIBCOMP=OFF', '-DMZ_ICONV=OFF',
        '-DMZ_PKCRYPT=OFF', '-DMZ_WZAES=OFF', '-DMZ_COMPAT=OFF', '-DMZ_BUILD_TESTS=OFF',
        '-DMZ_BUILD_UNIT_TESTS=OFF', '-DMZ_BUILD_FUZZ_TESTS=OFF'))
    New-Item -ItemType Directory -Force -Path "$Stage/include/sse2neon" | Out-Null
    Copy-Item -LiteralPath "$Source/sse2neon-227cc413fb2d50b2a10073087be96b59d5364aea/sse2neon.h" -Destination "$Stage/include/sse2neon/sse2neon.h" -Force
    Install-Dependency 'OpenColorIO' "$Source/OpenColorIO-2.5.2" ($Zlib + @(
        '-DOCIO_INSTALL_EXT_PACKAGES=NONE', '-DOCIO_BUILD_APPS=OFF', '-DOCIO_BUILD_PYTHON=OFF',
        '-DOCIO_BUILD_JAVA=OFF', '-DOCIO_BUILD_DOCS=OFF', '-DOCIO_BUILD_TESTS=OFF', '-DOCIO_BUILD_GPU_TESTS=OFF',
        '-DOCIO_BUILD_OPENFX=OFF', '-DOCIO_BUILD_NUKE=OFF', '-DOCIO_WARNING_AS_ERROR=OFF',
        "-Dexpat_LIBRARY=$Stage/lib/libexpat.a", "-Dexpat_INCLUDE_DIR=$Stage/include",
        "-Dexpat_DIR=$Stage/lib/cmake/expat-2.7.2", "-Dyaml-cpp_DIR=$Stage/lib/cmake/yaml-cpp",
        "-Dyaml-cpp_LIBRARY=$Stage/lib/libyaml-cpp.a", "-Dyaml-cpp_INCLUDE_DIR=$Stage/include",
        "-Dpystring_LIBRARY=$Stage/lib/libpystring.a", "-Dpystring_INCLUDE_DIR=$Stage/include",
        "-DImath_LIBRARY=$Stage/lib/libImath-3_2.a", "-DImath_DIR=$Stage/lib/cmake/Imath",
        "-Dminizip-ng_DIR=$Stage/lib/cmake/minizip-ng",
        "-Dminizip-ng_LIBRARY=$Stage/lib/libminizip-ng.a", "-Dminizip-ng_INCLUDE_DIR=$Stage/include/minizip-ng",
        '-Dminizip-ng_STATIC_LIBRARY=ON', "-Dsse2neon_ROOT=$Stage/include/sse2neon"))
    Install-Dependency 'LibTIFF' "$Source/tiff-4.7.2" ($Zlib + @(
        '-Dtiff-static=ON', '-Dtiff-cxx=OFF', '-Dtiff-tools=OFF', '-Dtiff-tests=OFF', '-Dtiff-contrib=OFF',
        '-Dtiff-docs=OFF', '-Djpeg=OFF', '-Djbig=OFF', '-Dlzma=OFF', '-Dzstd=OFF', '-Dwebp=OFF',
        '-Dlerc=OFF', '-Dlibdeflate=OFF', '-Dzlib=ON'))
    $Wrapper = Join-Path $BuildRoot 'wrapper'
    & $CMake -S "$Root/native/Watermark.Imaging.Native" -B $Wrapper @Common @Zlib `
        "-DWMI_LIBRAW_ROOT=$Stage" "-DWMI_OCIO_ROOT=$Stage" -DWMI_LIBRARY_TYPE=SHARED `
        "-DBUILD_TESTING=$(if ($BuildTests) { 'ON' } else { 'OFF' })"
    Assert-Succeeded "$CurrentAbi wrapper configure"
    & $CMake --build $Wrapper --parallel $Jobs
    Assert-Succeeded "$CurrentAbi wrapper build"
    $Library = Join-Path $Wrapper 'libWatermark.Imaging.Native.so'
    & "$LlvmBin/llvm-strip.exe" --strip-unneeded $Library
    Assert-Succeeded "$CurrentAbi strip"
    $ProgramHeaders = & "$LlvmBin/llvm-readelf.exe" --program-headers --wide $Library
    Assert-Succeeded "$CurrentAbi ELF inspection"
    $Loads = @($ProgramHeaders | Where-Object { $_ -match '^\s*LOAD\s' })
    if ($Loads.Count -lt 2 -or @($Loads | Where-Object { $_ -notmatch '0x4000\s*$' }).Count -gt 0) {
        throw "$CurrentAbi library does not have 16KB LOAD alignment."
    }
    $ArtifactDirectory = Join-Path $Root "native/artifacts/android/$CurrentAbi"
    Copy-Item -LiteralPath $Library -Destination (Join-Path $ArtifactDirectory 'libWatermark.Imaging.Native.so') -Force
    & "$PSScriptRoot/update-native-manifest.ps1" -AndroidAbi $CurrentAbi
    Assert-Succeeded "$CurrentAbi manifest update"
    Write-Host "Built $CurrentAbi ABI 4 with 16KB ELF alignment."
}
