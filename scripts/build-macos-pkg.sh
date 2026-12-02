#!/bin/bash
# Build both sideload formats from the same signed and stapled Universal app.
# Invoke from the repository root after building both native imaging dylibs.
set -euo pipefail
root=$(cd "$(dirname "$0")/.." && pwd)
cd "$root"
version=$(dotnet msbuild Watermark.Avalonia/Watermark.Avalonia.csproj -nologo -getProperty:Version)
out=${1:-"$root/deliverables/litograph-$version"}
mkdir -p "$out"
out=$(cd "$out" && pwd)
work=$(mktemp -d)
keychain="$work/signing.keychain-db"
cleanup() {
    security delete-keychain "$keychain" 2>/dev/null || true
    rm -rf "$work"
}
trap cleanup EXIT
umask 077
printf '%s' "${MACOS_CERTIFICATE_P12:?}" | base64 -D > "$work/certs.p12"
printf '%s' "${MACOS_NOTARY_KEY_BASE64:?}" | base64 -D > "$work/notary.p8"
password=$(openssl rand -hex 24)
security create-keychain -p "$password" "$keychain"
security set-keychain-settings -lut 14400 "$keychain"
security unlock-keychain -p "$password" "$keychain"
security import "$work/certs.p12" -k "$keychain" -P "${MACOS_CERTIFICATE_PASSWORD:?}" -T /usr/bin/codesign -T /usr/bin/productsign -T /usr/bin/pkgbuild
security set-key-partition-list -S apple-tool:,apple:,codesign: -s -k "$password" "$keychain" >/dev/null
rm "$work/certs.p12"
unset MACOS_CERTIFICATE_P12 MACOS_CERTIFICATE_PASSWORD MACOS_NOTARY_KEY_BASE64
# Keep the keychain explicit, including when pkgbuild signs the installer.
app_identity='Developer ID Application: XinJi Jiang (AXBYDPHN88)'
pkg_identity='Developer ID Installer: XinJi Jiang (AXBYDPHN88)'
notary=(--key "$work/notary.p8" --key-id "${MACOS_NOTARY_KEY_ID:?}" --issuer "${MACOS_NOTARY_ISSUER_ID:?}")
umask 022

app="$work/root/Litograph.app"
resources="$app/Contents/Resources"
mkdir -p "$resources" "$app/Contents/MacOS"
cp scripts/release/MacInfo.plist "$app/Contents/Info.plist"
plutil -replace CFBundleShortVersionString -string "$version" "$app/Contents/Info.plist"
# The old Catalyst build number was 11. Full checkout history supplies a
# monotonically increasing build number independent of the Actions run number.
plutil -replace CFBundleVersion -string "$(git rev-list --count HEAD)" "$app/Contents/Info.plist"
cp Watermark.Avalonia/Assets/app-macos.icns "$resources/appicon.icns"
cp scripts/release/apply-update.sh "$resources/"
sign=(--force --timestamp --options runtime --sign "$app_identity" --keychain "$keychain")

for rid in osx-arm64 osx-x64; do
    payload="$resources/$rid"
    dotnet publish Watermark.Avalonia/Watermark.Avalonia.csproj -c Release -f net10.0 -r "$rid" \
        --self-contained true -p:MacDistributionChannel=Direct -p:DebugType=None -o "$payload"
    arch=arm64
    [[ "$rid" != osx-x64 ]] || arch=x86_64
    for library in libhostfxr.dylib libcoreclr.dylib libWatermarkMacChrome.dylib "runtimes/$rid/native/libWatermark.Imaging.Native.dylib"; do
        lipo "$payload/$library" -verify_arch "$arch"
    done
    while IFS= read -r -d '' file; do
        if [[ $(file -b "$file") == *Mach-O* ]]; then codesign "${sign[@]}" "$file"; fi
    done < <(find "$payload" -type f -print0)
done
clang -arch arm64 -arch x86_64 -mmacosx-version-min=12.0 -fobjc-arc -framework Foundation \
    scripts/release/MacLauncher.m -o "$app/Contents/MacOS/Litograph"
codesign "${sign[@]}" --entitlements scripts/release/MacEntitlements.plist "$app"
requirement='identifier "com.top.thankful.watermark.andorid" and anchor apple generic and certificate leaf[subject.OU] = "AXBYDPHN88" and certificate leaf[field.1.2.840.113635.100.6.1.13] exists'
codesign --verify --all-architectures --deep --strict -R "=$requirement" "$app"
for arch in arm64 x86_64; do
    test "$(/usr/bin/arch -"$arch" "$app/Contents/MacOS/Litograph" --version)" = "$version"
done

zip="$out/Litograph-$version.zip"
pkg="$out/Litograph-$version.pkg"
archive() { /usr/bin/ditto -c -k --norsrc --noextattr --keepParent "$app" "$1"; }
archive "$work/notarize.zip"
xcrun notarytool submit "$work/notarize.zip" "${notary[@]}" --wait
xcrun stapler staple "$app"
xcrun stapler validate "$app"
archive "$zip"

pkg_id=com.top.thankful.watermark.andorid.pkg
pkgbuild --analyze --root "$work/root" "$work/components.plist"
/usr/libexec/PlistBuddy -c 'Set :0:BundleIsRelocatable false' "$work/components.plist"
/usr/libexec/PlistBuddy -c 'Set :0:BundleOverwriteAction upgrade' "$work/components.plist"
pkgbuild --root "$work/root" --component-plist "$work/components.plist" --install-location /Applications \
    --identifier "$pkg_id" --version "$version" --sign "$pkg_identity" --keychain "$keychain" --timestamp "$pkg"
xcrun notarytool submit "$pkg" "${notary[@]}" --wait
xcrun stapler staple "$pkg"
xcrun stapler validate "$pkg"
spctl --assess --type install "$pkg"
# Check the bytes actually distributed in the update ZIP.
ZIP_FILE="$zip" EXTRACT_DIR="$work/extracted" pwsh -NoProfile -Command \
    '[IO.Compression.ZipFile]::ExtractToDirectory($env:ZIP_FILE, $env:EXTRACT_DIR)'
codesign --verify --deep --strict --all-architectures -R "=$requirement" "$work/extracted/Litograph.app"
xcrun stapler validate "$work/extracted/Litograph.app"
pkgutil --expand "$pkg" "$work/receipt"
test "$(xmllint --xpath 'string(/pkg-info/@identifier)' "$work/receipt/PackageInfo")" = "$pkg_id"
test "$(xmllint --xpath 'string(/pkg-info/@install-location)' "$work/receipt/PackageInfo")" = /Applications
