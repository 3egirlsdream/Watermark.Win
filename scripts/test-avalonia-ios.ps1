param(
    [ValidateSet('Debug', 'Release')][string]$Configuration = 'Release',
    [string[]]$RuntimeIdentifiers = @('ios-arm64', 'iossimulator-arm64', 'iossimulator-x64'),
    [switch]$ManagedOnly,
    [switch]$LaunchSimulator
)
$ErrorActionPreference = 'Stop'
if (-not $IsMacOS -and -not $ManagedOnly) { throw 'Native iOS linking requires macOS with the workload-matched Xcode. On Windows, explicitly use -ManagedOnly for C# and reference validation.' }
if ($LaunchSimulator -and ($ManagedOnly -or 'iossimulator-arm64' -notin $RuntimeIdentifiers)) { throw 'Simulator launch requires a native iossimulator-arm64 build on an Apple Silicon Mac.' }
$Repository = (Resolve-Path (Join-Path $PSScriptRoot '..')).Path
$RunDirectory = Join-Path $Repository ('artifacts/test-results/ios-host/' + [Guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $RunDirectory -Force | Out-Null
$Manifest = Get-Content (Join-Path $Repository 'native/artifacts/manifest.json') -Raw | ConvertFrom-Json
$Artifacts = foreach ($Name in @('iosDevice', 'iosSimulator')) {
    $Record = $Manifest.artifacts.$Name
    if (-not $Record) { throw "Missing native manifest entry: $Name" }
    $Library = Join-Path $Repository ('native/artifacts/' + $Record.path)
    if ($Record.nativeAbiVersion -ne 4 -or (Get-FileHash -LiteralPath $Library -Algorithm SHA256).Hash -ne $Record.binarySha256) { throw "Pinned ABI/hash validation failed: $Name" }
    [pscustomobject]@{ name = $Name; abi = $Record.nativeAbiVersion; sha256 = $Record.binarySha256; architectures = $Record.architectures }
}
$Groups = @()
Push-Location $Repository
try {
    foreach ($Rid in $RuntimeIdentifiers) {
        if ($Rid -notin @('ios-arm64', 'iossimulator-arm64', 'iossimulator-x64')) { throw "Unsupported iOS runtime: $Rid" }
        $Output = Join-Path $RunDirectory $Rid
        $Arguments = @('build', 'Watermark.Avalonia.Mobile/Watermark.Avalonia.Mobile.csproj', '-f', 'net10.0-ios', '-p:WatermarkMobilePlatform=ios', '-c', $Configuration, '-r', $Rid, '-m:1', '-o', $Output, '-p:EnableCodeSigning=false', '-p:BuildIpa=false')
        & dotnet @Arguments *> (Join-Path $RunDirectory "$Rid-build.log")
        if ($LASTEXITCODE -ne 0) { throw "iOS $Rid build failed. See $RunDirectory" }
        if (-not (Test-Path (Join-Path $Output 'Watermark.Avalonia.Mobile.dll'))) { throw "Managed iOS output is missing: $Rid" }
        $Assets = Get-Content 'Watermark.Avalonia.Mobile/obj/project.assets.json' -Raw | ConvertFrom-Json -AsHashtable
        if (@($Assets.libraries.Keys | Where-Object { $_ -match '^Microsoft\.Maui\.' }).Count -gt 0) { throw 'Native iOS host unexpectedly depends on MAUI runtime assemblies.' }
        $Bundle = $null
        if (-not $ManagedOnly) {
            $Bundle = Join-Path $Output 'Watermark.Avalonia.Mobile.app'
            $Info = Join-Path $Bundle 'Info.plist'
            if (-not (Test-Path $Info)) { throw "Native iOS bundle is missing: $Rid" }
            $Identity = & /usr/bin/plutil -extract CFBundleIdentifier raw -o - $Info
            if ($LASTEXITCODE -ne 0 -or $Identity -ne 'com.top.thankful.watermark.andorid') { throw "iOS bundle identity mismatch: $Rid" }
            $ExecutableName = & /usr/bin/plutil -extract CFBundleExecutable raw -o - $Info
            if ($LASTEXITCODE -ne 0) { throw "iOS bundle executable is not declared: $Rid" }
            $Executable = Join-Path $Bundle $ExecutableName
            $Architecture = if ($Rid -eq 'iossimulator-x64') { 'x86_64' } else { 'arm64' }
            & xcrun lipo -verify_arch $Architecture $Executable
            if ($LASTEXITCODE -ne 0) { throw "Native iOS executable architecture mismatch: $Rid" }
            $Symbols = & xcrun nm -gU $Executable
            if ($LASTEXITCODE -ne 0) { throw "Cannot inspect linked iOS symbols: $Rid" }
            $Symbols | Set-Content (Join-Path $RunDirectory "$Rid-symbols.txt")
            foreach ($Symbol in @('wmi_get_abi_version', 'wmi_get_capabilities', 'wmi_probe_raw', 'wmi_decode_raw_rgb16', 'wmi_tiff16_open', 'wmi_color_processor_create', 'wmi_color_gpu_snapshot_create')) {
                if (-not ($Symbols -match ("\s_" + [regex]::Escape($Symbol) + '$'))) { throw "iOS native entry point was stripped: $Symbol ($Rid)" }
            }
            foreach ($License in @('THIRD-PARTY-NOTICES', 'licenses/Phosphor-LICENSE', 'licenses/LibRaw-CDDL-1.0.txt', 'licenses/LibRaw-COPYRIGHT.txt', 'licenses/LibTIFF-4.7.2.txt', 'licenses/OCIO-DEPENDENCIES.txt')) {
                if (-not (Test-Path (Join-Path $Bundle $License))) { throw "iOS bundle is missing $License" }
            }
        }
        $Groups += [pscustomobject]@{ runtime = $Rid; managedCompiled = $true; nativeLinked = -not $ManagedOnly; bundle = $Bundle; signedForDistribution = $false }
    }
    $Smoke = $null
    if ($LaunchSimulator) {
        $RuntimeList = & xcrun simctl list runtimes --json | ConvertFrom-Json
        $Runtime = $RuntimeList.runtimes | Where-Object { $_.isAvailable -and $_.identifier -match '\.iOS-' } | Sort-Object { [version]$_.version } -Descending | Select-Object -First 1
        if (-not $Runtime) { throw 'No available iOS simulator runtime.' }
        $DeviceTypes = & xcrun simctl list devicetypes --json | ConvertFrom-Json
        $DeviceType = $DeviceTypes.devicetypes | Where-Object { $_.productFamily -eq 'iPhone' -and $_.name -match '^iPhone 16$' } | Select-Object -First 1
        if (-not $DeviceType) { throw 'The pinned Xcode image is missing the iPhone 16 simulator device type.' }
        $CreatedSimulator = & xcrun simctl create ('Litograph-native-qa-' + [Guid]::NewGuid().ToString('N')) $DeviceType.identifier $Runtime.identifier
        if ($LASTEXITCODE -ne 0 -or $CreatedSimulator -notmatch '^[0-9A-Fa-f-]{36}$') { throw 'Could not create an isolated iOS simulator.' }
        try {
            & xcrun simctl boot $CreatedSimulator
            if ($LASTEXITCODE -ne 0) { throw 'Could not boot the isolated simulator.' }
            & xcrun simctl bootstatus $CreatedSimulator -b
            if ($LASTEXITCODE -ne 0) { throw 'Simulator boot did not complete.' }
            $SimulatorApp = ($Groups | Where-Object runtime -eq 'iossimulator-arm64').bundle
            & xcrun simctl install $CreatedSimulator $SimulatorApp
            if ($LASTEXITCODE -ne 0) { throw 'Simulator installation failed.' }
            $Launched = & xcrun simctl launch $CreatedSimulator 'com.top.thankful.watermark.andorid'
            if ($LASTEXITCODE -ne 0 -or $Launched -notmatch ': (?<process>[0-9]+)$') { throw 'Native iOS host did not launch.' }
            $AppProcessId = [int]$Matches.process
            Start-Sleep -Seconds 5
            $null = Get-Process -Id $AppProcessId -ErrorAction Stop
            $Screenshot = Join-Path $RunDirectory 'ios-first-launch.png'
            & xcrun simctl io $CreatedSimulator screenshot $Screenshot
            if ($LASTEXITCODE -ne 0 -or -not (Test-Path $Screenshot)) { throw 'iOS first-launch screenshot failed.' }
            $Smoke = [pscustomobject]@{ runtime = $Runtime.identifier; processSurvivedStartup = $true; screenshot = $Screenshot; privacyConsentChanged = $false; systemPickerOrExportExercised = $false }
        }
        finally {
            & xcrun simctl shutdown $CreatedSimulator *> (Join-Path $RunDirectory 'simulator-shutdown.log')
            & xcrun simctl delete $CreatedSimulator *> (Join-Path $RunDirectory 'simulator-delete.log')
        }
    }
    $Summary = [pscustomobject]@{ sdk = (& dotnet --version); configuration = $Configuration; managedOnly = [bool]$ManagedOnly; artifacts = @($Artifacts); groups = $Groups; runtimeExecuted = [bool]$LaunchSimulator; startupSmoke = $Smoke }
    $Summary | ConvertTo-Json -Depth 7 | Set-Content (Join-Path $RunDirectory 'summary.json')
    Write-Host "iOS: $($Groups.Count) runtime builds verified. Managed-only: $([bool]$ManagedOnly). Startup smoke: $([bool]$LaunchSimulator). Results: $RunDirectory"
}
finally { Pop-Location }
