#!/bin/bash
# This helper runs from the previously signed bundle. Wait for normal workspace
# shutdown before moving either bundle. Log every attempt, keep the backup if
# rollback itself fails, and reopen the installed app when the swap fails so the
# user is never left without a running application.
set -eu
pid=$1 current=$2 work=$3 previous=$4
backup="$work/previous.app"
staged="$work/Litograph.app"
lock="$current.update-lock"
log="${HOME:-/tmp}/Library/Application Support/Litograph/Cache/diagnostics/update-helper.log"
mkdir -p "$(dirname "$log")" 2>/dev/null || log="${TMPDIR:-/tmp}/Litograph-update-helper.log"
exec >>"$log" 2>&1
echo "== $(date '+%F %T') start pid=$pid current=$current work=$work previous=$previous"
set -x
locked=0
opened=0
cleanup() {
    status=$?
    if [[ -d "$backup" && ! -e "$current" ]]; then mv "$backup" "$current" || true; fi
    if [[ "$status" -ne 0 && "$opened" -eq 0 && -d "$current" ]]; then
        /usr/bin/open "$current" || true
    fi
    if [[ ! -e "$backup" ]]; then rm -rf "$work" || true; fi
    if [[ "$locked" == 1 ]]; then rm -f "$lock" || true; fi
    echo "== $(date '+%F %T') exit status=$status"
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
    /usr/bin/open "$current" || true
    opened=1
    exit 1
fi
opened=1
rm -rf "$backup"
