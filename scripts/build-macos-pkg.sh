#!/bin/bash
# Build both sideload formats from the same signed and stapled Universal app.
# CI supplies the two published payloads as the second argument. Local builds can publish them here.
set -euo pipefail
root=$(cd "$(dirname "$0")/.." && pwd)
cd "$root"
version=$(xmllint --xpath 'normalize-space(/Project/PropertyGroup/Version)' ReleaseVersion.props)
payload_root=${2:-}
out=${1:-"$root/deliverables/litograph-$version"}
mkdir -p "$out"
out=$(cd "$out" && pwd)
work=$(mktemp -d)
umask 077
keychain=
keychain_args=()
previous_keychains=()
search_changed=false
mounted=
cleanup() {
    if [[ -n "$mounted" ]]; then hdiutil detach "$mounted" >/dev/null 2>&1 || true; fi
    if $search_changed; then
        security list-keychains -d user -s ${previous_keychains[@]+"${previous_keychains[@]}"} || true
    fi
    if [[ -n "$keychain" ]]; then security delete-keychain "$keychain" 2>/dev/null || true; fi
    rm -rf "$work"
}
trap cleanup EXIT
app_identity=${WEBSITE_SIGNING_IDENTITY:-'Developer ID Application: XinJi Jiang (AXBYDPHN88)'}
pkg_identity='Developer ID Installer: XinJi Jiang (AXBYDPHN88)'
if [[ -n "${WEBSITE_NOTARY_PROFILE:-}" ]]; then
    notary=(--keychain-profile "$WEBSITE_NOTARY_PROFILE")
else
    keychain="$work/signing.keychain-db"
    printf '%s' "${WEBSITE_DEVELOPER_ID_P12_BASE64:?}" | base64 -D > "$work/certs.p12"
    printf '%s' "${WEBSITE_NOTARY_KEY_BASE64:?}" | base64 -D > "$work/notary.p8"
    password=$(openssl rand -hex 24)
    security create-keychain -p "$password" "$keychain"
    security set-keychain-settings -lut 14400 "$keychain"
    security unlock-keychain -p "$password" "$keychain"
    security import "$work/certs.p12" -f pkcs12 -k "$keychain" -P "${WEBSITE_DEVELOPER_ID_P12_PASSWORD:?}" \
        -T /usr/bin/codesign -T /usr/bin/productsign -T /usr/bin/pkgbuild
    security set-key-partition-list -S apple-tool:,apple:,codesign: -s -k "$password" "$keychain" >/dev/null
    while IFS= read -r entry; do
        [[ "$entry" == *'"'*'"' ]] || continue
        entry=${entry#*\"}
        previous_keychains+=("${entry%\"}")
    done < <(security list-keychains -d user)
    security list-keychains -d user -s "$keychain" ${previous_keychains[@]+"${previous_keychains[@]}"}
    search_changed=true
    keychain_args=(--keychain "$keychain")
    rm "$work/certs.p12"
    unset WEBSITE_DEVELOPER_ID_P12_BASE64 WEBSITE_DEVELOPER_ID_P12_PASSWORD WEBSITE_NOTARY_KEY_BASE64
    notary=(--key "$work/notary.p8" --key-id "${WEBSITE_NOTARY_KEY_ID:?}" --issuer "${WEBSITE_NOTARY_ISSUER_ID:?}")
fi
# Fail before publishing two architectures if the PKG signing identity is missing.
identities=$(security find-identity -v ${keychain:+"$keychain"})
if [[ "$identities" != *"\"$pkg_identity\""* ]]; then
    echo "Missing signing identity: $pkg_identity (with its private key)." >&2
    exit 1
fi

notarize() {
    local receipt="$work/notarization.json"
    xcrun notarytool submit "$1" "${notary[@]}" --wait --output-format json > "$receipt"
    if [[ "$(plutil -extract status raw -o - "$receipt")" != Accepted ]]; then
        xcrun notarytool log "$(plutil -extract id raw -o - "$receipt")" "${notary[@]}" >&2
        return 1
    fi
}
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
sign=(--force --timestamp --options runtime --sign "$app_identity" ${keychain_args[@]+"${keychain_args[@]}"})

for rid in osx-arm64 osx-x64; do
    payload="$resources/$rid"
    if [[ -n "$payload_root" ]]; then
        ditto "$payload_root/$rid" "$payload"
    else
        dotnet publish Watermark.Avalonia/Watermark.Avalonia.csproj -c Release -f net10.0 -r "$rid" \
            --self-contained true -p:MacDistributionChannel=Direct -p:DebugType=None -o "$payload"
    fi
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
dmg="$out/Litograph-$version.dmg"
archive() { /usr/bin/ditto -c -k --norsrc --noextattr --keepParent "$app" "$1"; }
archive "$work/notarize.zip"
notarize "$work/notarize.zip"
xcrun stapler staple "$app"
xcrun stapler validate "$app"
archive "$zip"

# The website download is a DMG: Finder copies the app into /Applications as the logged-in
# user, which is what lets later versions replace it without an administrator prompt.
dmg_staging="$work/dmg"
mkdir -p "$dmg_staging"
ditto "$app" "$dmg_staging/Litograph.app"
ln -s /Applications "$dmg_staging/Applications"
python3 scripts/release/create-dmg.py "$dmg_staging" "$dmg"
codesign --force --timestamp --sign "$app_identity" ${keychain_args[@]+"${keychain_args[@]}"} "$dmg"
codesign --verify --strict "$dmg"
notarize "$dmg"
xcrun stapler staple "$dmg"
xcrun stapler validate "$dmg"
spctl --assess --type open --context context:primary-signature "$dmg"
# Mount the image and verify the bytes users actually drag into /Applications.
dmg_mount="$work/dmg-mount"
mkdir -p "$dmg_mount"
mounted="$dmg_mount"
hdiutil attach -readonly -nobrowse -mountpoint "$mounted" "$dmg"
codesign --verify --deep --strict --all-architectures -R "=$requirement" "$mounted/Litograph.app"
test "$(readlink "$mounted/Applications")" = /Applications
hdiutil detach "$mounted"
mounted=

pkg_id=com.top.thankful.watermark.andorid.pkg
# Installer installs the website PKG as root, and the in-app updater runs as the
# logged-in user, which may only replace a bundle it owns. Hand the installed app to
# the console user so later versions use the same silent replacement as a drag-installed
# app instead of asking for an administrator password again.
pkg_scripts="$work/pkg-scripts"
mkdir -p "$pkg_scripts"
cat > "$pkg_scripts/postinstall" <<'POSTINSTALL'
#!/bin/bash
# Never fail the installation when ownership cannot be handed over.
target="/Applications/Litograph.app"
console_owner=$(/usr/bin/stat -f "%Su" /dev/console 2>/dev/null || true)
case "$console_owner" in ""|root) exit 0 ;; esac
[[ -d "$target" ]] || exit 0
console_group=$(/usr/bin/id -gn "$console_owner" 2>/dev/null || true)
[[ -n "$console_group" ]] || exit 0
/usr/sbin/chown -R "$console_owner:$console_group" "$target" || true
exit 0
POSTINSTALL
chmod 755 "$pkg_scripts/postinstall"
pkgbuild --analyze --root "$work/root" "$work/components.plist"
/usr/libexec/PlistBuddy -c 'Set :0:BundleIsRelocatable false' "$work/components.plist"
/usr/libexec/PlistBuddy -c 'Set :0:BundleOverwriteAction upgrade' "$work/components.plist"
pkgbuild --root "$work/root" --component-plist "$work/components.plist" --install-location /Applications \
    --scripts "$pkg_scripts" --identifier "$pkg_id" --version "$version" --sign "$pkg_identity" \
    ${keychain_args[@]+"${keychain_args[@]}"} --timestamp "$pkg"
notarize "$pkg"
xcrun stapler staple "$pkg"
xcrun stapler validate "$pkg"
spctl --assess --type install "$pkg"
# Check the bytes actually distributed in the update ZIP.
ZIP_FILE="$zip" EXTRACT_DIR="$work/extracted" pwsh -NoProfile -Command \
    '[IO.Compression.ZipFile]::ExtractToDirectory($env:ZIP_FILE, $env:EXTRACT_DIR)'
codesign --verify --deep --strict --all-architectures -R "=$requirement" "$work/extracted/Litograph.app"
xcrun stapler validate "$work/extracted/Litograph.app"
spctl --assess --type execute "$work/extracted/Litograph.app"
pkgutil --expand "$pkg" "$work/receipt"
test "$(xmllint --xpath 'string(/pkg-info/@identifier)' "$work/receipt/PackageInfo")" = "$pkg_id"
test "$(xmllint --xpath 'string(/pkg-info/@install-location)' "$work/receipt/PackageInfo")" = /Applications
grep -q 'chown -R' "$work/receipt/Scripts/postinstall"
