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

stage_payload() {
    local rid=$1 dest=$2
    if [[ -n "$payload_root" ]]; then
        ditto "$payload_root/$rid" "$dest"
    else
        local log="$work/publish-$rid.log"
        dotnet publish Watermark.Avalonia/Watermark.Avalonia.csproj -c Release -f net10.0 -r "$rid" \
            -p:PublishAot=true -p:MacDistributionChannel=Direct -p:DebugType=None -m:1 -o "$dest" 2>&1 | tee "$log"
        local unexpected
        unexpected=$(grep -E 'warning IL[0-9]{4}:' "$log" | grep -v "warning IL2104: Assembly 'SkiaSharp'" || true)
        if [[ -n "$unexpected" ]]; then
            printf 'Unexpected Native AOT or trimming warnings:\n%s\n' "$unexpected" >&2
            return 1
        fi
    fi
    rm -rf "$dest/Litograph.dSYM"
}

package_arch() {
    local rid=$1 arch=$2 suffix=$3
    local app="$work/$rid/Litograph.app"
    local contents="$app/Contents"
    local resources="$contents/Resources"
    local frameworks="$contents/Frameworks"
    local payload="$work/payload-$rid"
    local zip="$out/Litograph-$version-macos$suffix.zip"
    local dmg="$out/Litograph-$version-macos$suffix.dmg"
    mkdir -p "$resources" "$contents/MacOS" "$frameworks"
    cp scripts/release/MacInfo.plist "$contents/Info.plist"
    plutil -replace CFBundleShortVersionString -string "$version" "$contents/Info.plist"
    # The old Catalyst build number was 11. Full checkout history supplies a
    # monotonically increasing build number independent of the Actions run number.
    plutil -replace CFBundleVersion -string "$(git rev-list --count HEAD)" "$contents/Info.plist"
    cp Watermark.Avalonia/Assets/app-macos.icns "$resources/appicon.icns"
    cp scripts/release/apply-update.sh "$resources/"

    stage_payload "$rid" "$payload"
    test -x "$payload/Litograph"
    lipo "$payload/Litograph" -verify_arch "$arch"
    cp "$payload/Litograph" "$contents/MacOS/Litograph"
    chmod 755 "$contents/MacOS/Litograph"
    if [[ -f "$payload/THIRD-PARTY-NOTICES" ]]; then
        cp "$payload/THIRD-PARTY-NOTICES" "$resources/THIRD-PARTY-NOTICES"
    fi
    if [[ -d "$payload/licenses" ]]; then
        ditto "$payload/licenses" "$resources/licenses"
    fi

    python3 - "$payload" "$frameworks" "$arch" <<'PY'
from pathlib import Path
import shutil, subprocess, sys
src, dst, arch = Path(sys.argv[1]), Path(sys.argv[2]), sys.argv[3]
seen = set()
for lib in sorted(src.rglob('*.dylib')):
    if lib.name in seen:
        raise ValueError(f'Duplicate library {lib}')
    seen.add(lib.name)
    target = dst / lib.name
    archs = subprocess.check_output(['lipo', '-archs', lib], text=True).split()
    if len(archs) > 1:
        subprocess.run(['lipo', lib, '-thin', arch, '-output', target], check=True)
    else:
        shutil.copy2(lib, target)
    subprocess.run(['lipo', target, '-verify_arch', arch], check=True)
PY

    for library in libAvaloniaNative.dylib libSkiaSharp.dylib libHarfBuzzSharp.dylib libWatermarkMacChrome.dylib libWatermark.Imaging.Native.dylib; do
        test -s "$frameworks/$library"
        lipo "$frameworks/$library" -verify_arch "$arch"
    done

    local sign=(--force --timestamp --options runtime --sign "$app_identity" ${keychain_args[@]+"${keychain_args[@]}"})
    for lib in "$frameworks/"*.dylib; do
        codesign "${sign[@]}" "$lib"
    done
    codesign "${sign[@]}" --entitlements scripts/release/MacEntitlements.plist "$app"
    codesign --verify --all-architectures --deep --strict -R "=$requirement" "$app"
    test "$(/usr/bin/arch -"$arch" "$contents/MacOS/Litograph" --version)" = "$version"
    mkdir -p "$work/smoke-$rid"
    /usr/bin/arch -"$arch" "$contents/MacOS/Litograph" --verify-native-aot "$work/smoke-$rid/report.json"
    codesign --verify --all-architectures --deep --strict -R "=$requirement" "$app"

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
lipo -create "$work/osx-arm64/Litograph.app/Contents/MacOS/Litograph" \
    "$work/osx-x64/Litograph.app/Contents/MacOS/Litograph" \
    -output "$universal/Contents/MacOS/Litograph"
lipo "$universal/Contents/MacOS/Litograph" -verify_arch arm64 x86_64
python3 - "$work/osx-arm64/Litograph.app/Contents/Frameworks" "$work/osx-x64/Litograph.app/Contents/Frameworks" "$universal/Contents/Frameworks" <<'PY'
from pathlib import Path
import subprocess, sys
arm_dir, x64_dir, out_dir = Path(sys.argv[1]), Path(sys.argv[2]), Path(sys.argv[3])
arm_libs = {p.name: p for p in arm_dir.glob('*.dylib')}
x64_libs = {p.name: p for p in x64_dir.glob('*.dylib')}
if set(arm_libs) != set(x64_libs):
    raise ValueError(f'Mismatched dylib sets: {set(arm_libs) ^ set(x64_libs)}')
for name in sorted(arm_libs):
    target = out_dir / name
    subprocess.run(['lipo', '-create', arm_libs[name], x64_libs[name], '-output', target], check=True)
    subprocess.run(['lipo', target, '-verify_arch', 'arm64', 'x86_64'], check=True)
PY
for lib in "$universal/Contents/Frameworks/"*.dylib; do
    codesign --force --timestamp --options runtime --sign "$app_identity" ${keychain_args[@]+"${keychain_args[@]}"} "$lib"
done
codesign --force --timestamp --options runtime --sign "$app_identity" ${keychain_args[@]+"${keychain_args[@]}"} \
    --entitlements scripts/release/MacEntitlements.plist "$universal"
codesign --verify --all-architectures --deep --strict -R "=$requirement" "$universal"
for arch in arm64 x86_64; do
    test "$(/usr/bin/arch -"$arch" "$universal/Contents/MacOS/Litograph" --version)" = "$version"
    mkdir -p "$work/smoke-universal-$arch"
    /usr/bin/arch -"$arch" "$universal/Contents/MacOS/Litograph" --verify-native-aot "$work/smoke-universal-$arch/report.json"
done
codesign --verify --all-architectures --deep --strict -R "=$requirement" "$universal"
archive "$universal" "$work/notarize-universal.zip"
notarize "$work/notarize-universal.zip"
xcrun stapler staple "$universal"
xcrun stapler validate "$universal"
spctl --assess --type execute "$universal"
archive "$universal" "$out/Litograph-$version.zip"
