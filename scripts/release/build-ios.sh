#!/bin/bash
set -euo pipefail

root=$(cd "$(dirname "$0")/../.." && pwd)
cd "$root"
version=${2:-$(xmllint --xpath 'normalize-space(/Project/PropertyGroup/Version)' ReleaseVersion.props)}
build=${3:-$(xmllint --xpath 'normalize-space(/Project/PropertyGroup/MobileBuildNumber)' ReleaseVersion.props)}
[[ "$version" =~ ^[0-9]+\.[0-9]+\.[0-9]+$ ]]
[[ "$build" =~ ^[0-9]+$ ]]
bundle_id=com.top.thankful.watermark.ios
team=AXBYDPHN88
out=${1:-artifacts/ios}
mkdir -p "$out"
ipa="$(cd "$out" && pwd)/Litograph-iOS-$version.ipa"

umask 077
work=$(mktemp -d)
keychain="$work/ios-signing.keychain-db"
project=Watermark.Avalonia.Mobile
mkdir -p "$project/obj"
build_work=$(mktemp -d "$project/obj/ios-store.XXXXXX")
bundle_dir="${build_work#"$project/"}/bundle"
original_keychains=()
installed_profiles=()
search_changed=false
cleanup() {
    if $search_changed; then security list-keychains -d user -s "${original_keychains[@]}" || true; fi
    security delete-keychain "$keychain" 2>/dev/null || true
    for profile in ${installed_profiles[@]+"${installed_profiles[@]}"}; do rm "$profile"; done
    rm -rf "$work" "$build_work"
}
trap cleanup EXIT

printf '%s' "${WATERMARK_IOS_DISTRIBUTION_P12_BASE64:?}" | base64 -D > "$work/distribution.p12"
printf '%s' "${WATERMARK_IOS_PROFILE_BASE64:?}" | base64 -D > "$work/distribution.mobileprovision"
security cms -D -i "$work/distribution.mobileprovision" > "$work/profile.plist"
profile_uuid=$(plutil -extract UUID raw -o - "$work/profile.plist")
test "$(plutil -extract Entitlements.application-identifier raw -o - "$work/profile.plist")" = "$team.$bundle_id"
test "$(plutil -extract Entitlements.get-task-allow raw -o - "$work/profile.plist")" = false
for folder in "$HOME/Library/MobileDevice/Provisioning Profiles" "$HOME/Library/Developer/Xcode/UserData/Provisioning Profiles"; do
    mkdir -p "$folder"
    profile="$folder/$profile_uuid.mobileprovision"
    if [[ -e "$profile" ]]; then
        cmp "$profile" "$work/distribution.mobileprovision"
    else
        cp "$work/distribution.mobileprovision" "$profile"
        installed_profiles+=("$profile")
    fi
done

password=$(openssl rand -hex 24)
security create-keychain -p "$password" "$keychain"
security set-keychain-settings -lut 7200 "$keychain"
security unlock-keychain -p "$password" "$keychain"
printf '%s' "${WATERMARK_IOS_WWDR_G3_BASE64:?}" | base64 -D > "$work/wwdr-g3.cer"
security import "$work/wwdr-g3.cer" -f x509 -k "$keychain"
security import "$work/distribution.p12" -f pkcs12 -k "$keychain" -P "${WATERMARK_IOS_DISTRIBUTION_P12_PASSWORD:?}" -T /usr/bin/codesign
security set-key-partition-list -S apple-tool:,apple:,codesign: -s -k "$password" "$keychain" >/dev/null
while IFS= read -r entry; do
    [[ "$entry" == *'"'*'"'* ]] || continue
    entry=${entry#*\"}
    original_keychains+=("${entry%\"*}")
done < <(security list-keychains -d user)
security list-keychains -d user -s "$keychain" "${original_keychains[@]}"
search_changed=true
identity=$(security find-identity -v -p codesigning "$keychain" | awk -v team="$team" '/Apple Distribution/ && index($0, team) {print $2}')
[[ "$identity" =~ ^[0-9A-F]{40}$ ]]
unset WATERMARK_IOS_DISTRIBUTION_P12_BASE64 WATERMARK_IOS_DISTRIBUTION_P12_PASSWORD WATERMARK_IOS_PROFILE_BASE64
rm "$work/distribution.p12"
umask 022

# Keep native AOT objects and the trimmed assemblies in the same fresh build.
ios_aot_args=()
if [[ "${USE_IOS_NATIVE_AOT:-false}" == "true" ]]; then
    ios_aot_args=(-p:UseIOSNativeAot=true)
fi
dotnet publish "$project/Watermark.Avalonia.Mobile.csproj" \
    -f net10.0-ios -p:WatermarkMobilePlatform=ios -c Release -r ios-arm64 -m:1 \
    "${ios_aot_args[@]}" \
    --artifacts-path "$root/$build_work/artifacts" \
    -p:AppBundleDir="$bundle_dir/Watermark.Avalonia.Mobile.app" -p:PublishDir="$bundle_dir/" \
    -p:Version="$version" -p:ApplicationVersion="$build" -p:BuildIpa=true -p:EnableCodeSigning=true -p:IpaPackagePath="$ipa" \
    -p:CodesignKey="$identity" -p:CodesignProvision="$profile_uuid" -p:CodesignKeychain="$keychain"

ditto -x -k "$ipa" "$work/export"
app="$work/export/Payload/Watermark.Avalonia.Mobile.app"
info="$app/Info.plist"
test "$(plutil -extract CFBundleIdentifier raw -o - "$info")" = "$bundle_id"
test "$(plutil -extract CFBundleDisplayName raw -o - "$info")" = "水印相框软件"
test "$(plutil -extract CFBundleShortVersionString raw -o - "$info")" = "$version"
test "$(plutil -extract CFBundleVersion raw -o - "$info")" = "$build"
test -s "$app/Assets.car"
plutil -lint "$app/PrivacyInfo.xcprivacy"
cmp "$app/embedded.mobileprovision" "$work/distribution.mobileprovision"
binary="$app/$(plutil -extract CFBundleExecutable raw -o - "$info")"
test "$(xcrun lipo -archs "$binary")" = arm64
for framework in "$app"/Frameworks/*.framework; do
    framework_binary=$(plutil -extract CFBundleExecutable raw -o - "$framework/Info.plist")
    test "$(xcrun lipo -archs "$framework/$framework_binary")" = arm64
done
otool -l "$binary" > "$work/load-commands"
grep -q 'path /usr/lib/swift (offset' "$work/load-commands"
xcrun nm -gU "$binary" > "$work/symbols"
for symbol in wmi_get_abi_version wmi_probe_raw wmi_decode_raw_rgb16 wmi_tiff16_open wmi_color_processor_create litograph_store_start litograph_store_request; do
    grep -q " _${symbol}$" "$work/symbols"
done
codesign --verify --deep --strict "$app"
codesign -d --entitlements :- "$app" > "$work/entitlements.plist"
test "$(plutil -extract application-identifier raw -o - "$work/entitlements.plist")" = "$team.$bundle_id"
printf 'Verified %s\n' "$ipa"
