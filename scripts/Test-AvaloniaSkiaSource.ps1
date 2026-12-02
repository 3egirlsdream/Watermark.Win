param([string]$ReportPath)
$ErrorActionPreference = 'Stop'
$Vendor = Join-Path $PSScriptRoot '../native/third_party/avalonia-skia-11.3.23'
$Manifest = Get-Content -LiteralPath (Join-Path $Vendor 'upstream-manifest.json') -Raw | ConvertFrom-Json
$GlyphPath = 'upstream/GlyphTypefaceImpl.cs'
$FontManagerPath = 'upstream/FontManagerImpl.cs'
$BitmapPath = 'upstream/ImmutableBitmap.cs'
$PatchedPaths = @($GlyphPath, $FontManagerPath, $BitmapPath)
function Undo-ApprovedChange([string]$Source, [string]$Patched, [string]$Original) {
    $Patched = $Patched.Replace("`r`n", "`n")
    $Original = $Original.Replace("`r`n", "`n")
    if ([regex]::Matches($Source, [regex]::Escape($Patched)).Count -ne 1) { throw 'Missing approved Avalonia Skia patch.' }
    return $Source.Replace($Patched, $Original)
}
$MacTypeface = @'
            Typeface? requestedSystemTypeface = OperatingSystemEx.IsMacOS()
                ? new Typeface(familyName, style, weight, stretch)
                : null;
            glyphTypeface = new GlyphTypefaceImpl(skTypeface, fontSimulations, requestedSystemTypeface);
'@
$MacSimulation = @'
            // CoreText has already selected the nearest face. Report the requested
            // cache key and simulate missing traits on that face so Avalonia does
            // not serialize the entire font to construct a second SKTypeface.
            if (requestedSystemTypeface is { } requested)
            {
                if (requested.Weight >= FontWeight.DemiBold && Weight < requested.Weight)
                    fontSimulations |= FontSimulations.Bold;
                if (requested.Style != FontStyle.Normal && Style != requested.Style)
                    fontSimulations |= FontSimulations.Oblique;
                Weight = requested.Weight;
                Style = requested.Style;
                Stretch = requested.Stretch;
            }
            FontSimulations = fontSimulations;

            _nameTable = NameTable.Load(this);
'@
foreach ($File in $Manifest.files) {
    $Bytes = [IO.File]::ReadAllBytes((Join-Path $Vendor $File.path))
    if ($File.path -eq $GlyphPath) {
        $Source = [Text.Encoding]::UTF8.GetString($Bytes)
        $Source = Undo-ApprovedChange $Source 'using var asset = SKTypeface.OpenStream();' 'var asset = SKTypeface.OpenStream();'
        $Source = Undo-ApprovedChange $Source 'FontSimulations fontSimulations, Typeface? requestedSystemTypeface = null)' 'FontSimulations fontSimulations)'
        $Source = Undo-ApprovedChange $Source $MacSimulation '            _nameTable = NameTable.Load(this);'
        $Source = Undo-ApprovedChange $Source '            GlyphCount = typeface.GlyphCount;' "            GlyphCount = typeface.GlyphCount;`n`n            FontSimulations = fontSimulations;"
        $Bytes = [Text.Encoding]::UTF8.GetBytes($Source)
    }
    if ($File.path -eq $FontManagerPath) {
        $Source = Undo-ApprovedChange ([Text.Encoding]::UTF8.GetString($Bytes)) $MacTypeface '            glyphTypeface = new GlyphTypefaceImpl(skTypeface, fontSimulations);'
        $Bytes = [Text.Encoding]::UTF8.GetBytes($Source)
    }
    if ($File.path -eq $BitmapPath) {
        $Source = [Text.Encoding]::UTF8.GetString($Bytes)
        $Source = Undo-ApprovedChange $Source 'new SKImageInfo(decodeSize, Math.Max(1, (int)(realScale * decodeSize)))' 'new SKImageInfo(decodeSize, (int)(realScale * decodeSize))'
        $Source = Undo-ApprovedChange $Source 'new SKImageInfo(Math.Max(1, (int)(realScale * decodeSize)), decodeSize)' 'new SKImageInfo((int)(realScale * decodeSize), decodeSize)'
        $Bytes = [Text.Encoding]::UTF8.GetBytes($Source)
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
$Report = [ordered]@{ success = $true; upstreamCommit = $Manifest.commit; tag = $Manifest.tag; verifiedBlobs = $Manifest.files.Count; changedSourceFiles = $PatchedPaths; change = 'font stream lifetime, macOS system face simulation, and minimum thumbnail dimension' }
if ($ReportPath) {
    $ReportPath = [IO.Path]::GetFullPath($ReportPath)
    [IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($ReportPath)) | Out-Null
    [IO.File]::WriteAllText($ReportPath, ($Report | ConvertTo-Json -Depth 4))
}
Write-Host "Avalonia Skia: $($Manifest.files.Count) official source blobs verified with the approved source patches."
