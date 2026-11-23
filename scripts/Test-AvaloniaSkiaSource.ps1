param([string]$ReportPath)
$ErrorActionPreference = 'Stop'
$Vendor = Join-Path $PSScriptRoot '../native/third_party/avalonia-skia-11.3.23'
$Manifest = Get-Content -LiteralPath (Join-Path $Vendor 'upstream-manifest.json') -Raw | ConvertFrom-Json
$PatchedPath = 'upstream/GlyphTypefaceImpl.cs'
$PatchedLine = 'using var asset = SKTypeface.OpenStream();'
$OriginalLine = 'var asset = SKTypeface.OpenStream();'
foreach ($File in $Manifest.files) {
    $Bytes = [IO.File]::ReadAllBytes((Join-Path $Vendor $File.path))
    if ($File.path -eq $PatchedPath) {
        $Source = [Text.Encoding]::UTF8.GetString($Bytes)
        if ([regex]::Matches($Source, [regex]::Escape($PatchedLine)).Count -ne 1) { throw 'Missing font stream lifetime backport.' }
        $Bytes = [Text.Encoding]::UTF8.GetBytes($Source.Replace($PatchedLine, $OriginalLine))
    }
    $Header = [Text.Encoding]::UTF8.GetBytes("blob $($Bytes.Length)" + [char]0)
    $Blob = [byte[]]::new($Header.Length + $Bytes.Length)
    [Buffer]::BlockCopy($Header, 0, $Blob, 0, $Header.Length)
    [Buffer]::BlockCopy($Bytes, 0, $Blob, $Header.Length, $Bytes.Length)
    $Hash = [Convert]::ToHexString([Security.Cryptography.SHA1]::HashData($Blob)).ToLowerInvariant()
    if ($Hash -ne $File.sha1 -or $Bytes.Length -ne $File.size) { throw "Pinned Avalonia source changed: $($File.path)" }
}
$Expected = @($Manifest.files | Where-Object { $_.path.StartsWith('upstream/') } | ForEach-Object { $_.path.Substring(9) } | Sort-Object)
$Actual = @(Get-ChildItem -LiteralPath (Join-Path $Vendor 'upstream') -Recurse -File | ForEach-Object { [IO.Path]::GetRelativePath((Join-Path $Vendor 'upstream'), $_.FullName).Replace('\', '/') } | Sort-Object)
if (Compare-Object $Expected $Actual) { throw 'Unexpected vendored Avalonia source files.' }
$Report = [ordered]@{ success = $true; upstreamCommit = $Manifest.commit; tag = $Manifest.tag; verifiedBlobs = $Manifest.files.Count; changedSourceFiles = @($PatchedPath); change = 'var asset -> using var asset; no other upstream source changes' }
if ($ReportPath) {
    $ReportPath = [IO.Path]::GetFullPath($ReportPath)
    [IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($ReportPath)) | Out-Null
    [IO.File]::WriteAllText($ReportPath, ($Report | ConvertTo-Json -Depth 4))
}
Write-Host "Avalonia Skia: $($Manifest.files.Count) official source blobs verified; one font stream lifetime backport."
