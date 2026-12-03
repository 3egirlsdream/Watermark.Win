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
    payload="$resources/$rid"
    dotnet publish Watermark.Avalonia/Watermark.Avalonia.csproj -c Release -f net10.0 -r "$rid" --self-contained true \
        -p:MacDistributionChannel=AppStore -p:DebugType=None \
        --artifacts-path "$work/build-$rid" -o "$payload" "${@:4}"
    runtime_config=("$payload/"*.runtimeconfig.json)
    rm -f "$payload/createdump" "$payload/$(basename "${runtime_config[0]}" .runtimeconfig.json)"
    test -s "$payload/libLitographStoreKit.dylib"
    test -s "$payload/runtimes/$rid/native/libWatermark.Imaging.Native.dylib"
done
python3 - "$contents" <<'PY'
from pathlib import Path
import os, sys, subprocess
c = Path(sys.argv[1])
libs = {}
for arch, rid in [('arm64', 'osx-arm64'), ('x86_64', 'osx-x64')]:
    root = c/'Resources'/rid
    for f in root.rglob('*.dylib'):
        group = libs.setdefault(f.name, {})
        if arch in group: raise ValueError(f'Duplicate library {f}')
        group[arch] = f
for name, slices in libs.items():
    if len(slices) != 2: raise ValueError(f'Missing architecture for {name}')
    target = c/'Frameworks'/name
    # Some NuGet dylibs already contain both architectures.
    extracted = []
    for arch, f in slices.items():
        if len(subprocess.check_output(['lipo','-archs',f],text=True).split()) > 1:
            thin = f.with_suffix('.thin')
            subprocess.run(['lipo',f,'-thin',arch,'-output',thin],check=True)
            extracted.append(thin)
        else: extracted.append(f)
    subprocess.run(['lipo','-create',*extracted,'-output',target],check=True)
    subprocess.run(['lipo',target,'-verify_arch','arm64','x86_64'],check=True)
    for f in slices.values():
        f.with_suffix('.thin').unlink(missing_ok=True)
        f.unlink()
        f.symlink_to(os.path.relpath(target,f.parent))
PY
# The launcher shares the website hostfxr entry point. Discover the managed
# entry assembly from publish so bundle naming changes cannot split the hosts.
config=("$resources/osx-arm64/"*.runtimeconfig.json)
assembly=$(basename "${config[0]}" .runtimeconfig.json).dll
sed -E "s/@\"(Watermark.Avalonia|Litograph)\.dll\"/@\"$assembly\"/" scripts/release/MacLauncher.m > "$work/launcher.m"
clang -arch arm64 -arch x86_64 -mmacosx-version-min=12.0 -fobjc-arc -framework Foundation "$work/launcher.m" -o "$contents/MacOS/Litograph"
xattr -cr "$app"
for lib in "$contents/Frameworks/"*.dylib; do codesign --force --timestamp --sign "$identity" "$lib"; done
codesign --force --timestamp --entitlements scripts/release/MacStoreEntitlements.plist --sign "$identity" "$app"
codesign --verify --deep --strict --all-architectures "$app"
productbuild --component "$app" /Applications --sign "$installer" "$pkg"
pkgutil --check-signature "$pkg"
