#!/bin/bash
set -euo pipefail
credentials=$(mktemp -d)
trap 'rm -rf "$credentials"' EXIT
umask 077
printf '%s\n' "${SUBMODULE_SSH_KEY:?}" > "$credentials/id"
printf '%s\n' "${SUBMODULE_KNOWN_HOSTS:?}" > "$credentials/known_hosts"
export GIT_SSH_COMMAND="ssh -o BatchMode=yes -o IdentitiesOnly=yes -o StrictHostKeyChecking=yes -o UserKnownHostsFile='$credentials/known_hosts' -i '$credentials/id'"
git -c url."git@github.com:".insteadOf="https://github.com/" submodule update --init --recursive
