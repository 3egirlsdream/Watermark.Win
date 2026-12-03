param(
    [Parameter(Mandatory)][ValidateSet('discover','desktop','editor','fonts')][string]$Shard,
    [Parameter(Mandatory)][ValidateSet('win-x64','osx-x64','osx-arm64')][string]$Runtime,
    [Parameter(Mandatory)][string]$ResultsDirectory
)
$ErrorActionPreference = 'Stop'
$env:DOTNET_CLI_UI_LANGUAGE = 'en-US'
$env:VSLANG = '1033'
# Match dotnet's UTF-8 test names when PowerShell captures stdout on localized Windows runners.
$env:DOTNET_CLI_FORCE_UTF8_ENCODING = '1'
[Console]::OutputEncoding = [Text.UTF8Encoding]::new($false)
$projects = [ordered]@{
    'Watermark.Avalonia.Tests' = 'Watermark.Avalonia.Tests'
    'Watermark.Shared.Tests' = 'Watermark.Shared/Tests'
    'Watermark.Workspace.Tests' = 'Watermark.Workspace.Tests'
}
$scope = switch ($Runtime) {
    'win-x64' { 'FullyQualifiedName!~Watermark.Avalonia.Tests.Mobile' }
    'osx-arm64' { 'Platform!=Windows' }
    'osx-x64' { 'Platform!=Windows&Category!=MobileAccountLogic' }
}
# Complementary class filters automatically include new tests. Stress cases get a separate process and runner.
$desktop = 'Watermark.Avalonia.Tests.Desktop'
$inspector = 'Watermark.Avalonia.Tests.NativeAppliedInspectorTests'
$fonts = 'Watermark.Avalonia.Tests.NativeFontLifetimeTests'
$partition = switch ($Shard) {
    'desktop' { "FullyQualifiedName~$desktop|FullyQualifiedName~$inspector" }
    'editor' { "FullyQualifiedName!~$desktop&FullyQualifiedName!~$inspector&FullyQualifiedName!~$fonts" }
    'fonts' { "FullyQualifiedName~$fonts" }
}
$expected = [ordered]@{}
New-Item -ItemType Directory -Force $ResultsDirectory | Out-Null
foreach ($project in $projects.Keys) {
    $ui = $project -eq 'Watermark.Avalonia.Tests'
    if (!$ui -and $Shard -notin 'fonts','discover') { continue }
    $assembly = Join-Path $projects[$project] "bin/Release/net10.0/$project.dll"
    $arguments = @('test', $assembly)
    if ($ui) {
        $filter = $scope
        if ($partition) { $filter += "&($partition)" }
        $arguments += @('--filter', $filter)
    }
    if ($Shard -eq 'discover') {
        $output = & dotnet @arguments --list-tests
        if ($LASTEXITCODE -ne 0) { throw ($output -join [Environment]::NewLine) }
        $cases = @($output | Where-Object { $_ -match '^    \S' } | ForEach-Object { $_.Substring(4) })
        if (!$cases.Count) { throw "No tests discovered in $assembly" }
        $expected[$project] = $cases
    } else {
        $arguments += @('--logger', "trx;LogFileName=$project.$Shard.trx", '--results-directory', $ResultsDirectory)
        & dotnet @arguments
        if ($LASTEXITCODE -ne 0) { throw "$project ($Shard) failed" }
    }
}
if ($Shard -eq 'discover') {
    $expected | ConvertTo-Json -Depth 3 | Set-Content (Join-Path $ResultsDirectory 'expected-tests.json') -Encoding utf8
}
