#!/bin/bash
# Build the two architecture-specific macOS sideload formats (DMG for the website,
# ZIP for in-app updates) from the signed payloads. CI supplies the two published
# payloads as the second argument. Local builds can publish them here.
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
        -T /usr/bin/codesign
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

notarize() {
    local receipt="$work/notarization.json"
    xcrun notarytool submit "$1" "${notary[@]}" --wait --output-format json > "$receipt"
    if [[ "$(plutil -extract status raw -o - "$receipt")" != Accepted ]]; then
        xcrun notarytool log "$(plutil -extract id raw -o - "$receipt")" "${notary[@]}" >&2
        return 1
    fi
}
umask 022
requirement='identifier "com.top.thankful.watermark.andorid" and anchor apple generic and certificate leaf[subject.OU] = "AXBYDPHN88" and certificate leaf[field.1.2.840.113635.100.6.1.13] exists'
archive() { /usr/bin/ditto -c -k --norsrc --noextattr --keepParent "$1" "$2"; }

package_arch() {
    local rid=$1 arch=$2 suffix=$3
    local app="$work/$rid/Litograph.app"
    local resources="$app/Contents/Resources"
    local payload="$resources/$rid"
    local zip="$out/Litograph-$version-macos$suffix.zip"
    local dmg="$out/Litograph-$version-macos$suffix.dmg"
    mkdir -p "$resources" "$app/Contents/MacOS"
    cp scripts/release/MacInfo.plist "$app/Contents/Info.plist"
    plutil -replace CFBundleShortVersionString -string "$version" "$app/Contents/Info.plist"
    # The old Catalyst build number was 11. Full checkout history supplies a
    # monotonically increasing build number independent of the Actions run number.
    plutil -replace CFBundleVersion -string "$(git rev-list --count HEAD)" "$app/Contents/Info.plist"
    cp Watermark.Avalonia/Assets/app-macos.icns "$resources/appicon.icns"
    cp scripts/release/apply-update.sh "$resources/"

    if [[ -n "$payload_root" ]]; then
        ditto "$payload_root/$rid" "$payload"
    else
        dotnet publish Watermark.Avalonia/Watermark.Avalonia.csproj -c Release -f net10.0 -r "$rid" \
            --self-contained true -p:MacDistributionChannel=Direct -p:DebugType=None -o "$payload"
    fi

    local sign=(--force --timestamp --options runtime --sign "$app_identity" ${keychain_args[@]+"${keychain_args[@]}"})
    for library in libhostfxr.dylib libcoreclr.dylib libWatermarkMacChrome.dylib "runtimes/$rid/native/libWatermark.Imaging.Native.dylib"; do
        lipo "$payload/$library" -verify_arch "$arch"
    done
    while IFS= read -r -d '' file; do
        if [[ $(file -b "$file") == *Mach-O* ]]; then codesign "${sign[@]}" "$file"; fi
    done < <(find "$payload" -type f -print0)
    clang -arch "$arch" -mmacosx-version-min=12.0 -fobjc-arc -framework Foundation \
        scripts/release/MacLauncher.m -o "$app/Contents/MacOS/Litograph"
    codesign "${sign[@]}" --entitlements scripts/release/MacEntitlements.plist "$app"
    codesign --verify --all-architectures --deep --strict -R "=$requirement" "$app"
    test "$(/usr/bin/arch -"$arch" "$app/Contents/MacOS/Litograph" --version)" = "$version"

    archive "$app" "$work/notarize-$rid.zip"
    notarize "$work/notarize-$rid.zip"
    xcrun stapler staple "$app"
    xcrun stapler validate "$app"
    archive "$app" "$zip"

    # The website download is a DMG: Finder copies the app into /Applications as the
    # logged-in user, which lets later versions replace it without an administrator prompt.
    local staging="$work/dmg-$rid"
    mkdir -p "$staging"
    ditto "$app" "$staging/Litograph.app"
    ln -s /Applications "$staging/Applications"
    python3 scripts/release/create-dmg.py "$staging" "$dmg"
    codesign --force --timestamp --sign "$app_identity" ${keychain_args[@]+"${keychain_args[@]}"} "$dmg"
    codesign --verify --strict "$dmg"
    notarize "$dmg"
    xcrun stapler staple "$dmg"
    xcrun stapler validate "$dmg"
    spctl --assess --type open --context context:primary-signature "$dmg"
    # Mount the image and verify the bytes users actually drag into /Applications.
    local mount_point="$work/dmg-mount-$rid"
    mkdir -p "$mount_point"
    mounted="$mount_point"
    hdiutil attach -readonly -nobrowse -mountpoint "$mounted" "$dmg"
    codesign --verify --deep --strict --all-architectures -R "=$requirement" "$mounted/Litograph.app"
    test "$(readlink "$mounted/Applications")" = /Applications
    hdiutil detach "$mounted"
    mounted=

    # Check the bytes actually distributed in the update ZIP.
    local extracted="$work/extracted-$rid"
    ZIP_FILE="$zip" EXTRACT_DIR="$extracted" pwsh -NoProfile -Command \
        '[IO.Compression.ZipFile]::ExtractToDirectory($env:ZIP_FILE, $env:EXTRACT_DIR)'
    codesign --verify --deep --strict --all-architectures -R "=$requirement" "$extracted/Litograph.app"
    xcrun stapler validate "$extracted/Litograph.app"
    spctl --assess --type execute "$extracted/Litograph.app"
}

package_arch osx-arm64 arm64 ''
package_arch osx-x64 x86_64 '-intel'

# Clients up to 2.0.15 download the feed's universal ZIP under the original name.
# Keep that bridge for this transition release so they can reach the per-arch scheme.
universal="$work/universal/Litograph.app"
mkdir -p "$work/universal"
ditto "$work/osx-arm64/Litograph.app" "$universal"
ditto "$work/osx-x64/Litograph.app/Contents/Resources/osx-x64" "$universal/Contents/Resources/osx-x64"
clang -arch arm64 -arch x86_64 -mmacosx-version-min=12.0 -fobjc-arc -framework Foundation \
    scripts/release/MacLauncher.m -o "$universal/Contents/MacOS/Litograph"
while IFS= read -r -d '' file; do
    if [[ $(file -b "$file") == *Mach-O* ]]; then
        codesign --force --timestamp --options runtime --sign "$app_identity" ${keychain_args[@]+"${keychain_args[@]}"} "$file"
    fi
done < <(find "$universal" -type f -print0)
codesign --force --timestamp --options runtime --sign "$app_identity" ${keychain_args[@]+"${keychain_args[@]}"} \
    --entitlements scripts/release/MacEntitlements.plist "$universal"
codesign --verify --all-architectures --deep --strict -R "=$requirement" "$universal"
for arch in arm64 x86_64; do
    test "$(/usr/bin/arch -"$arch" "$universal/Contents/MacOS/Litograph" --version)" = "$version"
done
archive "$universal" "$work/notarize-universal.zip"
notarize "$work/notarize-universal.zip"
xcrun stapler staple "$universal"
xcrun stapler validate "$universal"
spctl --assess --type execute "$universal"
archive "$universal" "$out/Litograph-$version.zip"
