#!/usr/bin/env bash
# Puts the time in place of the number of an alpha: 0.1.0-alpha.7 becomes 0.1.0-alpha.20261223061500.
#
#   stamp-release.sh <time> <file>...
#
# The version is the one that release-please has proposed in .release-please-manifest.json, and it is replaced in every file
# given. Prints the new version, or the same one when it is no alpha.
set -euo pipefail

stamp="$1"
shift
[[ "$stamp" =~ ^[1-9][0-9]{13}$ ]] || { echo "'$stamp' is no time like 20261223061500" >&2; exit 1; }

proposed="$(perl -ne 'print $1 if /"\."\s*:\s*"([^"]+)"/' .release-please-manifest.json)"
if [[ ! "$proposed" =~ ^(.+-alpha)\.[0-9]+$ ]]; then
    echo "$proposed"
    exit 0
fi

stamped="${BASH_REMATCH[1]}.$stamp"
# Not inside a longer version: the changelog has others that begin or end like this one.
PROPOSED="$proposed" STAMPED="$stamped" perl -pi -e 's/(?<![\d.])\Q$ENV{PROPOSED}\E(?!\d)/$ENV{STAMPED}/g' "$@"
echo "$stamped"
