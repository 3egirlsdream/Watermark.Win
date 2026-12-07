param(
    [ValidateSet('Debug', 'Release')][string]$Configuration = 'Release',
    [ValidateSet('ios-arm64', 'iossimulator-arm64', 'iossimulator-x64')]
    [string[]]$RuntimeIdentifiers = @('ios-arm64', 'iossimulator-arm64', 'iossimulator-x64'),
    [switch]$ManagedOnly,
    [switch]$LaunchSimulator,
    [string]$ResultsDirectory
)
$ErrorActionPreference = 'Stop'
$PSNativeCommandUseErrorActionPreference = $false
if (-not $IsMacOS -and -not $ManagedOnly) { throw 'Native iOS linking requires macOS with the workload-matched Xcode. On Windows, explicitly use -ManagedOnly for C# and reference validation.' }
if ($LaunchSimulator -and ($ManagedOnly -or 'iossimulator-arm64' -notin $RuntimeIdentifiers)) { throw 'Simulator launch requires a native iossimulator-arm64 build on an Apple Silicon Mac.' }
$Repository = (Resolve-Path (Join-Path $PSScriptRoot '..')).Path
$BundleId = 'com.top.thankful.watermark.ios'
if (-not $ResultsDirectory) { $ResultsDirectory = Join-Path $Repository 'artifacts/test-results/ios-host' }
$ResultsDirectory = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($ResultsDirectory)
$RunDirectory = Join-Path $ResultsDirectory ([Guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $RunDirectory -Force | Out-Null
Write-Host "iOS validation results: $RunDirectory"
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
        $Output = Join-Path $RunDirectory $Rid
        $Arguments = @('build', 'Watermark.Avalonia.Mobile/Watermark.Avalonia.Mobile.csproj', '-f', 'net10.0-ios', '-p:WatermarkMobilePlatform=ios', '-c', $Configuration, '-r', $Rid, '-m:1', '-p:EnableCodeSigning=false', '-p:BuildIpa=false')
        $BuildOutput = Join-Path $Repository "Watermark.Avalonia.Mobile/bin/$Configuration/net10.0-ios/$Rid"
        if ($ManagedOnly) {
            $Arguments += @('-o', $Output)
            $BuildOutput = $Output
        }
        # Let the iOS SDK assemble the native bundle under bin. A cross-directory -o can leave the .app without its linked executable.
        $BuildLog = Join-Path $RunDirectory "$Rid-build.log"
        & dotnet @Arguments *> $BuildLog
        if ($LASTEXITCODE -ne 0) { throw "iOS $Rid build failed. See $BuildLog" }
        $ManagedAssembly = Join-Path $BuildOutput 'Watermark.Avalonia.Mobile.dll'
        if (-not (Test-Path -LiteralPath $ManagedAssembly -PathType Leaf)) { throw "Managed iOS output is missing: $ManagedAssembly. See $BuildLog" }
        $Assets = Get-Content 'Watermark.Avalonia.Mobile/obj/project.assets.json' -Raw | ConvertFrom-Json -AsHashtable
        if (@($Assets.libraries.Keys | Where-Object { $_ -match '^Microsoft\.Maui\.' }).Count -gt 0) { throw 'Native iOS host unexpectedly depends on MAUI runtime assemblies.' }
        $Bundle = $null
        $BuildBundle = $null
        $ExecutableName = $null
        if (-not $ManagedOnly) {
            $BuildBundle = Join-Path $BuildOutput 'Watermark.Avalonia.Mobile.app'
            if (-not (Test-Path -LiteralPath (Join-Path $BuildBundle 'Info.plist') -PathType Leaf)) { throw "Native iOS bundle is missing: $BuildBundle. See $BuildLog" }
            New-Item -ItemType Directory -Path $Output | Out-Null
            $Bundle = Join-Path $Output 'Watermark.Avalonia.Mobile.app'
            $CopyLog = Join-Path $RunDirectory "$Rid-copy.log"
            & /usr/bin/ditto $BuildBundle $Bundle *> $CopyLog
            if ($LASTEXITCODE -ne 0) { throw "Could not copy iOS bundle to $Bundle. See $CopyLog" }
            $Info = Join-Path $Bundle 'Info.plist'
            $Identity = & /usr/bin/plutil -extract CFBundleIdentifier raw -o - $Info
            if ($LASTEXITCODE -ne 0 -or $Identity -ne $BundleId) { throw "iOS bundle identity mismatch: $Rid" }
            $DisplayName = & /usr/bin/plutil -extract CFBundleDisplayName raw -o - $Info
            if ($LASTEXITCODE -ne 0 -or $DisplayName -ne 'Litograph') { throw "iOS display name mismatch: $Rid" }
            & /usr/bin/plutil -lint (Join-Path $BuildBundle 'PrivacyInfo.xcprivacy')
            if ($LASTEXITCODE -ne 0) { throw "Invalid or missing iOS privacy manifest: $Rid" }
            $ExecutableName = & /usr/bin/plutil -extract CFBundleExecutable raw -o - $Info
            if ($LASTEXITCODE -ne 0 -or -not $ExecutableName) { throw "iOS bundle executable is not declared: $Info" }
            $Executable = Join-Path $Bundle $ExecutableName
            if (-not (Test-Path -LiteralPath $Executable -PathType Leaf)) { throw "The linked iOS executable is missing: $Executable. See $BuildLog" }
            $Architecture = if ($Rid -eq 'iossimulator-x64') { 'x86_64' } else { 'arm64' }
            $ArchitectureLog = Join-Path $RunDirectory "$Rid-architecture.log"
            & xcrun lipo $Executable -verify_arch $Architecture *> $ArchitectureLog
            if ($LASTEXITCODE -ne 0) { throw "Native iOS executable architecture mismatch: $Rid. See $ArchitectureLog" }
            & xcrun lipo -archs $Executable *>> $ArchitectureLog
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
        $Groups += [pscustomobject]@{ runtime = $Rid; managedCompiled = $true; nativeLinked = -not $ManagedOnly; sdkBundle = $BuildBundle; bundle = $Bundle; executable = $ExecutableName; signedForDistribution = $false }
    }
    $Smoke = $null
    if ($LaunchSimulator) {
        $Simulator = $Groups | Where-Object runtime -eq 'iossimulator-arm64'
        $SimulatorApp = $Simulator.bundle
        $SigningLog = Join-Path $RunDirectory 'simulator-signing.log'
        & /usr/bin/codesign --verify --deep --strict --verbose=2 $SimulatorApp *> $SigningLog
        $AdHocSigned = $LASTEXITCODE -ne 0
        if ($AdHocSigned) {
            # Sign nested code first, then seal this simulator-only copy of the bundle.
            $NestedCode = Get-ChildItem -LiteralPath $SimulatorApp -Recurse |
                Where-Object Extension -In '.dylib', '.framework', '.appex' |
                Sort-Object { $_.FullName.Length } -Descending
            foreach ($Component in $NestedCode) {
                & /usr/bin/codesign --force --sign - --timestamp=none $Component.FullName *>> $SigningLog
                if ($LASTEXITCODE -ne 0) { throw "Could not sign simulator component $($Component.FullName). See $SigningLog" }
            }
            & /usr/bin/codesign --force --sign - --timestamp=none $SimulatorApp *>> $SigningLog
            if ($LASTEXITCODE -ne 0) { throw "Could not sign the simulator bundle. See $SigningLog" }
            & /usr/bin/codesign --verify --deep --strict --verbose=2 $SimulatorApp *>> $SigningLog
            if ($LASTEXITCODE -ne 0) { throw "The simulator bundle signature did not verify. See $SigningLog" }
        }
        $RuntimeList = & xcrun simctl list runtimes --json | ConvertFrom-Json
        $Runtime = $RuntimeList.runtimes | Where-Object { $_.isAvailable -and $_.identifier -match '\.iOS-' } | Sort-Object { [version]$_.version } -Descending | Select-Object -First 1
        if (-not $Runtime) { throw 'No available iOS simulator runtime.' }
        $DeviceType = $Runtime.supportedDeviceTypes | Where-Object name -Like 'iPhone *' | Select-Object -First 1
        if (-not $DeviceType) { throw "No compatible iPhone simulator device type for $($Runtime.identifier)." }
        $CreatedSimulator = & xcrun simctl create ('Litograph-native-qa-' + [Guid]::NewGuid().ToString('N')) $DeviceType.identifier $Runtime.identifier
        if ($LASTEXITCODE -ne 0 -or $CreatedSimulator -notmatch '^[0-9A-Fa-f-]{36}$') { throw 'Could not create an isolated iOS simulator.' }
        try {
            & xcrun simctl boot $CreatedSimulator
            if ($LASTEXITCODE -ne 0) { throw 'Could not boot the isolated simulator.' }
            $BootLog = Join-Path $RunDirectory 'simulator-boot.log'
            & xcrun simctl bootstatus $CreatedSimulator -b *> $BootLog
            if ($LASTEXITCODE -ne 0) { throw "Simulator boot did not complete. See $BootLog" }
            & xcrun simctl install $CreatedSimulator $SimulatorApp
            if ($LASTEXITCODE -ne 0) { throw 'Simulator installation failed.' }
            $InstalledBundle = & xcrun simctl get_app_container $CreatedSimulator $BundleId app
            if ($LASTEXITCODE -ne 0 -or -not $InstalledBundle) { throw 'Cannot locate the installed simulator bundle.' }
            $ExecutableHash = (Get-FileHash -LiteralPath (Join-Path $SimulatorApp $Simulator.executable)).Hash
            if ((Get-FileHash -LiteralPath (Join-Path $InstalledBundle $Simulator.executable)).Hash -ne $ExecutableHash) { throw 'Installed simulator executable does not match the verified bundle.' }
            $LaunchLog = Join-Path $RunDirectory 'simulator-launch.log'
            $StdoutLog = Join-Path $RunDirectory 'simulator-app-stdout.log'
            $StderrLog = Join-Path $RunDirectory 'simulator-app-stderr.log'
            $Launched = & xcrun simctl launch "--stdout=$StdoutLog" "--stderr=$StderrLog" $CreatedSimulator $BundleId 2>&1
            $LaunchExit = $LASTEXITCODE
            $Launched | Set-Content $LaunchLog
            if ($LaunchExit -ne 0 -or ($Launched | Select-Object -Last 1) -notmatch ': (?<process>[0-9]+)$') { throw "Native iOS host did not launch. See $LaunchLog" }
            $AppProcessId = [int]$Matches.process
            $ObservationSeconds = 15
            Start-Sleep -Seconds $ObservationSeconds
            if (-not (Get-Process -Id $AppProcessId -ErrorAction SilentlyContinue)) { throw "Native iOS host exited during startup (PID $AppProcessId). See $StderrLog" }
            $Screenshot = Join-Path $RunDirectory 'ios-first-launch.png'
            & xcrun simctl io $CreatedSimulator screenshot $Screenshot
            if ($LASTEXITCODE -ne 0 -or -not (Test-Path $Screenshot)) { throw 'iOS first-launch screenshot failed.' }
            $Smoke = [pscustomobject]@{ runtime = $Runtime.identifier; deviceType = $DeviceType.name; simulatorId = $CreatedSimulator; adHocSigned = $AdHocSigned; executableSha256 = $ExecutableHash; processId = $AppProcessId; observationSeconds = $ObservationSeconds; processSurvivedStartup = $true; screenshot = $Screenshot; privacyConsentChanged = $false; systemPickerOrExportExercised = $false }
        }
        finally {
            & xcrun simctl shutdown $CreatedSimulator *> (Join-Path $RunDirectory 'simulator-shutdown.log')
            & xcrun simctl delete $CreatedSimulator *> (Join-Path $RunDirectory 'simulator-delete.log')
            if ($LASTEXITCODE -ne 0) { Write-Warning "Could not delete the temporary simulator $CreatedSimulator. See $RunDirectory/simulator-delete.log" }
        }
    }
    $Summary = [pscustomobject]@{ sdk = (& dotnet --version); configuration = $Configuration; managedOnly = [bool]$ManagedOnly; artifacts = @($Artifacts); groups = $Groups; runtimeExecuted = [bool]$LaunchSimulator; startupSmoke = $Smoke }
    $Summary | ConvertTo-Json -Depth 7 | Set-Content (Join-Path $RunDirectory 'summary.json')
    Write-Host "iOS: $($Groups.Count) runtime builds verified. Managed-only: $([bool]$ManagedOnly). Startup smoke: $([bool]$LaunchSimulator). Results: $RunDirectory"
}
finally { Pop-Location }
