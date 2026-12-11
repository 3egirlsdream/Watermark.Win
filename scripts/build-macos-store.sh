#!/bin/bash
# Build an update for the existing Litograph Mac App Store record.
set -euo pipefail
cd "$(dirname "$0")/.."
out=${1:?supply a new output directory}
build=${2:?supply the App Store build number}
profile=${3:?supply the Mac App Store distribution provisioning profile}
[[ "$build" =~ ^[0-9]+$ && -f "$profile" ]]
mkdir -p "$out"
out=$(cd "$out" && pwd)
version=$(dotnet msbuild Watermark.Avalonia/Watermark.Avalonia.csproj -nologo -getProperty:Version)
app="$out/Litograph.app"
pkg="$out/Litograph-$version-$build.pkg"
[[ ! -e "$app" && ! -e "$pkg" ]]
identity='Apple Distribution: XinJi Jiang (AXBYDPHN88)'
installer='3rd Party Mac Developer Installer: XinJi Jiang (AXBYDPHN88)'
work=$(mktemp -d)
trap 'rm -rf "$work"' EXIT
security cms -D -i "$profile" > "$work/profile.plist"
python3 - "$work/profile.plist" <<'PY'
import datetime, plistlib, sys
with open(sys.argv[1], 'rb') as f: p = plistlib.load(f)
assert p['Entitlements']['com.apple.application-identifier'] == 'AXBYDPHN88.com.top.thankful.watermark.andorid'
assert p['ExpirationDate'] > datetime.datetime.now(datetime.timezone.utc).replace(tzinfo=None)
assert not p.get('ProvisionedDevices') and not p.get('ProvisionsAllDevices') and not p['Entitlements'].get('get-task-allow')
PY
contents="$app/Contents"
resources="$contents/Resources"
mkdir -p "$resources" "$contents/MacOS" "$contents/Frameworks"
cp "$profile" "$contents/embedded.provisionprofile"
cp scripts/release/MacInfo.plist "$contents/Info.plist"
plutil -replace CFBundleShortVersionString -string "$version" "$contents/Info.plist"
plutil -replace CFBundleVersion -string "$build" "$contents/Info.plist"
plutil -replace CFBundleName -string Litograph "$contents/Info.plist"
plutil -replace CFBundleDisplayName -string Litograph "$contents/Info.plist"
plutil -replace NSDocumentsFolderUsageDescription -string '轻影读取你选取的照片、字体和模板，并将水印成片保存至你指定的文件夹。' "$contents/Info.plist"
plutil -replace NSDownloadsFolderUsageDescription -string '轻影读取你在下载文件夹中选取的照片及模板。' "$contents/Info.plist"
plutil -replace NSDesktopFolderUsageDescription -string '轻影读取你在桌面选取的照片及模板，并可将成片导出到桌面。' "$contents/Info.plist"
plutil -insert NSFileProviderDomainUsageDescription -string '轻影读取你从 iCloud 云盘等位置选取的照片和模板。' "$contents/Info.plist"
cp Watermark.Avalonia/Assets/app-macos.icns "$resources/appicon.icns"
catalog="$work/Store.xcassets"
mkdir -p "$catalog"
iconutil -c iconset "$resources/appicon.icns" -o "$work/appicon.iconset"
mv "$work/appicon.iconset" "$catalog/appicon.appiconset"
python3 - "$catalog" <<'PYICON'
import json, pathlib, subprocess, sys
root = pathlib.Path(sys.argv[1])
icons = root/'appicon.appiconset'
info = {'author': 'xcode', 'version': 1}
images = []
for size in (16, 32, 128, 256, 512):
    for scale in (1, 2):
        name = f"icon_{size}x{size}{'@2x' if scale == 2 else ''}.png"
        if not (icons/name).is_file():
            pixels = str(size * scale)
            subprocess.run(['sips', '-z', pixels, pixels, icons/'icon_128x128@2x.png', '--out', icons/name], check=True)
        images.append({'idiom':'mac','size':f'{size}x{size}','scale':f'{scale}x','filename':name})
(root/'Contents.json').write_text(json.dumps({'info':info}))
(icons/'Contents.json').write_text(json.dumps({'info':info,'images':images}))
PYICON
xcrun actool --platform macosx --minimum-deployment-target 12.0 --target-device mac \
    --app-icon appicon --output-partial-info-plist "$work/icons.plist" --compile "$resources" "$catalog"
test -s "$resources/Assets.car"
for rid in osx-arm64 osx-x64; do
    payload="$work/payload-$rid"
    log="$work/publish-$rid.log"
    dotnet publish Watermark.Avalonia/Watermark.Avalonia.csproj -c Release -f net10.0 -r "$rid" \
        -p:PublishAot=true -p:MacDistributionChannel=AppStore -p:DebugType=None -m:1 \
        --artifacts-path "$work/build-$rid" -o "$payload" "${@:4}" 2>&1 | tee "$log"
    unexpected=$(grep -E 'warning IL[0-9]{4}:' "$log" | grep -v "warning IL2104: Assembly 'SkiaSharp'" || true)
    if [[ -n "$unexpected" ]]; then
        printf 'Unexpected Native AOT or trimming warnings:\n%s\n' "$unexpected" >&2
        exit 1
    fi
    rm -rf "$payload/Litograph.dSYM"
    test -x "$payload/Litograph"
    test -s "$payload/libLitographStoreKit.dylib"
    test -s "$payload/runtimes/$rid/native/libWatermark.Imaging.Native.dylib"
done
lipo -create "$work/payload-osx-arm64/Litograph" "$work/payload-osx-x64/Litograph" -output "$contents/MacOS/Litograph"
lipo "$contents/MacOS/Litograph" -verify_arch arm64 x86_64
chmod 755 "$contents/MacOS/Litograph"
if [[ -f "$work/payload-osx-arm64/THIRD-PARTY-NOTICES" ]]; then
    cp "$work/payload-osx-arm64/THIRD-PARTY-NOTICES" "$resources/THIRD-PARTY-NOTICES"
fi
if [[ -d "$work/payload-osx-arm64/licenses" ]]; then
    ditto "$work/payload-osx-arm64/licenses" "$resources/licenses"
fi
python3 - "$work" "$contents/Frameworks" <<'PY'
from pathlib import Path
import subprocess, sys
work, frameworks = Path(sys.argv[1]), Path(sys.argv[2])
libs = {}
for arch, rid in [('arm64', 'osx-arm64'), ('x86_64', 'osx-x64')]:
    root = work / f'payload-{rid}'
    for f in root.rglob('*.dylib'):
        group = libs.setdefault(f.name, {})
        if arch in group: raise ValueError(f'Duplicate library {f}')
        group[arch] = f
for name, slices in sorted(libs.items()):
    if len(slices) != 2: raise ValueError(f'Missing architecture for {name}')
    target = frameworks / name
    # Some NuGet dylibs already contain both architectures.
    extracted = []
    for arch, f in slices.items():
        if len(subprocess.check_output(['lipo', '-archs', f], text=True).split()) > 1:
            thin = f.with_suffix('.thin')
            subprocess.run(['lipo', f, '-thin', arch, '-output', thin], check=True)
            extracted.append(thin)
        else: extracted.append(f)
    subprocess.run(['lipo', '-create', *extracted, '-output', target], check=True)
    subprocess.run(['lipo', target, '-verify_arch', 'arm64', 'x86_64'], check=True)
    for f in slices.values():
        f.with_suffix('.thin').unlink(missing_ok=True)
PY
for lib in libAvaloniaNative.dylib libSkiaSharp.dylib libHarfBuzzSharp.dylib libWatermarkMacChrome.dylib libWatermark.Imaging.Native.dylib libLitographStoreKit.dylib; do
    test -s "$contents/Frameworks/$lib"
    lipo "$contents/Frameworks/$lib" -verify_arch arm64 x86_64
done
xattr -cr "$app"
for lib in "$contents/Frameworks/"*.dylib; do codesign --force --timestamp --sign "$identity" "$lib"; done
codesign --force --timestamp --entitlements scripts/release/MacStoreEntitlements.plist --sign "$identity" "$app"
codesign --verify --deep --strict --all-architectures "$app"
productbuild --component "$app" /Applications --sign "$installer" "$pkg"
pkgutil --check-signature "$pkg"
