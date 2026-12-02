#!/bin/bash
# This helper runs from the previously signed bundle. Wait for normal workspace
# shutdown before moving either bundle. Keep the backup if rollback itself fails.
set -eu
pid=$1 current=$2 work=$3 previous=$4
backup="$work/previous.app"
staged="$work/Litograph.app"
lock="$current.update-lock"
locked=0
cleanup() {
    if [[ -d "$backup" && ! -e "$current" ]]; then mv "$backup" "$current" || return; fi
    if [[ ! -e "$backup" ]]; then rm -rf "$work"; fi
    if [[ "$locked" == 1 ]]; then rm -f "$lock"; fi
}
trap cleanup EXIT
for ((i=0; i<240; i++)); do
    if ! kill -0 "$pid" 2>/dev/null; then break; fi
    sleep 0.5
done
if kill -0 "$pid" 2>/dev/null; then exit 1; fi
/usr/bin/shlock -p "$$" -f "$lock" || exit 1
locked=1
installed=$(/usr/bin/plutil -extract CFBundleShortVersionString raw -o - "$current/Contents/Info.plist")
[[ "$installed" == "$previous" ]] || exit 1
mv "$current" "$backup"
mv "$staged" "$current"
if ! /usr/bin/open "$current"; then
    mv "$current" "$staged"
    mv "$backup" "$current"
    /usr/bin/open "$current"
    exit 1
fi
rm -rf "$backup"
