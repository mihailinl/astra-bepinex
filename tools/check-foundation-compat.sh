#!/bin/bash
# Does every integration built on a published foundation still run on the one in this zip? Astra puts
# a newer foundation of the same major version under an installed integration without a new release
# of the integration (its [integration.foundation]), so a public type or member that is gone or
# changed breaks integrations their authors did not touch. Compares each of the foundation's DLLs
# with the latest published release's; that release was compared with the one before it.
# A break on purpose is a new major version (Directory.Build.props), which is never put under an
# integration built on the old one.
# Usage: tools/check-foundation-compat.sh <astra-gi.zip | astra-gi-il2cpp.zip> [<published zip>]
#   The published zip is downloaded by the same file name when it is not given. Needs the .NET SDK.
set -euo pipefail
# Older ones (9.0.101) exit 0 with breaks found.
APICOMPAT_VERSION=11.0.101
NEW=$1
W=$(mktemp -d); trap 'rm -rf "$W"' EXIT
OLD=${2:-$W/published.zip}
[ -n "${2:-}" ] || curl -fsSL -o "$OLD" "https://github.com/mihailinl/astra-bepinex/releases/latest/download/$(basename "$NEW")"
mkdir "$W/old" "$W/new"
unzip -q "$OLD" -d "$W/old"; unzip -q "$NEW" -d "$W/new"
version() { sed -n 's/^version = "\(.*\)".*/\1/p' "$1/astra-gi.toml" | head -1; }
OLD_V=$(version "$W/old"); NEW_V=$(version "$W/new")
[ -n "$OLD_V" ] && [ -n "$NEW_V" ] || { echo "${0##*/}: a zip without a version in astra-gi.toml" >&2; exit 1; }
if [ "${OLD_V%%.*}" != "${NEW_V%%.*}" ]; then
  echo "${0##*/}: $NEW_V is a new major version after $OLD_V: nothing to keep"; exit 0
fi
dotnet tool install Microsoft.DotNet.ApiCompat.Tool --version "$APICOMPAT_VERSION" --tool-path "$W/tool" > "$W/install.log" \
  || { cat "$W/install.log" >&2; exit 1; }
bad=0; n=0
for old in "$W"/old/BepInEx/plugins/Astra/*.dll; do
  name=$(basename "$old"); new="$W/new/BepInEx/plugins/Astra/$name"; n=$((n + 1))
  if [ ! -f "$new" ]; then echo "$name: gone" >&2; bad=1; continue; fi
  # Not .NET, and nobody's but the foundation's, which asks for its version itself (SharedWalk.Load).
  if [ "$name" = astra_behaviour.dll ]; then continue; fi
  # Rolls forward to whichever newer .NET is installed.
  said=$(DOTNET_ROLL_FORWARD=Major "$W/tool/apicompat" -l "$old" -r "$new" 2>&1) \
    || { echo "$name:" >&2; echo "$said" >&2; bad=1; }
done
[ "$n" -gt 0 ] || { echo "${0##*/}: no DLL of the foundation in $OLD" >&2; exit 1; }
if [ "$bad" != 0 ]; then
  echo "${0##*/}: $NEW_V breaks integrations built on $OLD_V (above)" >&2; exit 1
fi
echo "${0##*/}: integrations built on $OLD_V run on $NEW_V ($n DLLs)"
