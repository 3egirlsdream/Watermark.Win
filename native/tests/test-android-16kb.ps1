param(
    [Parameter(Mandatory)][ValidatePattern('^[a-zA-Z0-9:_.-]+$')][string]$Serial,
    [Parameter(Mandatory)][string]$Adb,
    [int]$AdbServerPort = 5037,
    [string]$NdkRoot = 'C:/Program Files (x86)/Android/android-sdk/ndk/26.1.10909125',
    [string]$RawSamples,
    [string]$ResultsDirectory
)
$ErrorActionPreference = 'Stop'
if (-not $IsWindows) { throw 'This test compiler uses the Windows NDK. The compiled probes themselves run on Android.' }
$Repository = (Resolve-Path (Join-Path $PSScriptRoot '../..')).Path
$Adb = (Resolve-Path -LiteralPath $Adb).Path
if (-not $ResultsDirectory) { $ResultsDirectory = Join-Path $Repository ('artifacts/test-results/android-runtime/' + [Guid]::NewGuid().ToString('N')) }
New-Item -ItemType Directory -Force -Path $ResultsDirectory | Out-Null
$ResultsDirectory = (Resolve-Path -LiteralPath $ResultsDirectory).Path
$Log = Join-Path $ResultsDirectory 'runtime.log'
function Invoke-Adb([string[]]$Arguments) {
    $Output = & $Adb -P $AdbServerPort -s $Serial @Arguments 2>&1
    if ($LASTEXITCODE -ne 0) { throw "ADB failed: $($Output -join ' ')" }
    $Output
}
$PageSize = (Invoke-Adb @('shell', 'getconf', 'PAGE_SIZE') | Out-String).Trim()
$Abi = (Invoke-Adb @('shell', 'getprop', 'ro.product.cpu.abi') | Out-String).Trim()
if ($PageSize -ne '16384' -or $Abi -ne 'x86_64') { throw 'Use an explicit x86_64 Android device with actual 16KB pages.' }
$Remote = '/data/local/tmp/watermark16kb-' + [Guid]::NewGuid().ToString('N')
$Cases = [Collections.Generic.List[object]]::new()
function Push-File([string]$Local, [string]$Name) {
    if (-not (Test-Path -LiteralPath $Local -PathType Leaf)) { throw "Required test input is missing: $Local" }
    Invoke-Adb @('push', $Local, "$Remote/$Name") | Add-Content $Log
}
function Run-Case([string]$Name, [string]$Command) {
    $Output = Invoke-Adb @('shell', "cd $Remote && TMPDIR=$Remote LD_LIBRARY_PATH=$Remote $Command")
    $Output | Add-Content $Log
    $Cases.Add([pscustomobject]@{ name = $Name; passed = $true; output = $Output -join "`n" })
}
try {
    Invoke-Adb @('shell', 'mkdir', '-p', $Remote) | Add-Content $Log
    Push-File (Join-Path $Repository 'native/artifacts/android/x86_64/libWatermark.Imaging.Native.so') 'libWatermark.Imaging.Native.so'
    Push-File (Join-Path $Repository 'native/artifacts/android/x86_64/libSkiaSharp.so') 'libSkiaSharp.so'
    foreach ($Case in @('wmi_backend_smoke_test', 'wmi_star_alignment_test', 'wmi_preview_pipeline_test', 'wmi_color_ocio_test', 'wmi_tiff16_test')) {
        Push-File (Join-Path $Repository "native/build/android16kb/x86_64/wrapper/$Case") $Case
        Invoke-Adb @('shell', 'chmod', '700', "$Remote/$Case") | Add-Content $Log
        Run-Case $Case "./$Case"
    }
    $Source = Join-Path $Repository 'native/third_party/skia-4bed689c9c9eb77a120c6a9d54af6a572c85d1c2'
    if (-not (Test-Path "$Source/include/c/sk_surface.h")) { throw 'Prepare the pinned Skia source with build-skia-android.py before compiling the ABI probe.' }
    $Llvm = Join-Path $NdkRoot 'toolchains/llvm/prebuilt/windows-x86_64'
    $CompileOptions = @('--target=x86_64-linux-android24', "--sysroot=$Llvm/sysroot", '-std=c++17', '-O2',
        '-static-libstdc++', '-Wl,-z,max-page-size=16384', '-Wl,-z,common-page-size=16384')
    $SkiaProbe = Join-Path $ResultsDirectory 'skia_android_parity'
    & "$Llvm/bin/clang++.exe" @CompileOptions -I $Source "$Repository/native/tests/skia_android_parity.cpp" -ldl -o $SkiaProbe
    if ($LASTEXITCODE -ne 0) { throw 'Skia ABI probe compilation failed.' }
    Push-File $SkiaProbe 'skia_android_parity'
    Push-File "$Repository/Watermark.Shared/Tests/Fixtures/fonts/WatermarkTestMarks.ttf" 'test-font.ttf'
    Invoke-Adb @('shell', 'chmod', '700', "$Remote/skia_android_parity") | Add-Content $Log
    Run-Case 'Skia raster/font/codec runtime' './skia_android_parity --smoke ./libSkiaSharp.so ./test-font.ttf'
    if ($RawSamples) {
        $Fixtures = (Get-Content "$Repository/native/tests/raw-fixtures.json" -Raw | ConvertFrom-Json).fixtures
        foreach ($Fixture in $Fixtures) {
            $FixturePath = Join-Path $RawSamples $Fixture.file
            if ((Get-FileHash -LiteralPath $FixturePath -Algorithm SHA256).Hash.ToLowerInvariant() -ne $Fixture.sha256) { throw "RAW checksum mismatch: $($Fixture.file)" }
            Push-File $FixturePath $Fixture.file
        }
        $RawProbe = Join-Path $ResultsDirectory 'android_raw_parity'
        & "$Llvm/bin/clang++.exe" @CompileOptions -I "$Repository/native/Watermark.Imaging.Native/include" "$Repository/native/tests/android_raw_parity.cpp" -ldl -o $RawProbe
        if ($LASTEXITCODE -ne 0) { throw 'RAW ABI probe compilation failed.' }
        Push-File $RawProbe 'android_raw_parity'
        Invoke-Adb @('shell', 'chmod', '700', "$Remote/android_raw_parity") | Add-Content $Log
        foreach ($Fixture in $Fixtures) { Run-Case $Fixture.file "./android_raw_parity --smoke ./libWatermark.Imaging.Native.so $($Fixture.file)" }
    }
    [pscustomobject]@{ success = $true; serial = $Serial; abi = $Abi; pageSize = [int]$PageSize;
        rawExecuted = [bool]$RawSamples; baselineComparison = $false; cases = $Cases.ToArray() } |
        ConvertTo-Json -Depth 6 | Set-Content (Join-Path $ResultsDirectory 'summary.json')
    Write-Host "Android 16KB runtime checks passed. RAW executed: $([bool]$RawSamples). Results: $ResultsDirectory"
}
finally {
    if ($Remote -match '^/data/local/tmp/watermark16kb-[0-9a-f]{32}$') {
        & $Adb -P $AdbServerPort -s $Serial shell rm -rf $Remote 2>&1 | Add-Content $Log
    }
}
