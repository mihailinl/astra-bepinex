#!/bin/bash
# Two pages here are copies of the engine's modder documents (astra-avatar-engine keeps the source of
# truth; it implements what they say):
#   docs/PROTOCOL.md           <- the engine's bridge.md (BRIDGE.md in an old checkout)
#   docs/INTEGRATION-PACKS.md  <- the engine's integration-packs.md
# Each is the engine's page from its first section on (PROTOCOL.md) or after its title (INTEGRATION-PACKS.md),
# minus the engine's own file paths, under this repository's header. This checks that they still are:
# it rebuilds each body from the engine's page and diffs the two.
#
# Usage: tools/check-protocol-sync.sh [--write]
#   ASTRA_ENGINE_DIR  the engine checkout (default: ../astra-companion, beside this repository; its
#                     bridge.md is docs/bridge.md since the engine became the repository's root, a
#                     BRIDGE.md at the top in an older checkout). Without one this prints SKIP and exits
#                     0: contributors need none. A checkout from before integration-packs.md existed
#                     skips that page only.
#   --write           rewrite each page's body from the engine's and its "synced … on" date to today.
set -euo pipefail
cd "$(dirname "$0")/.."
ENGINE=${ASTRA_ENGINE_DIR:-../astra-companion}
BRIDGE=$ENGINE/docs/bridge.md
[ -f "$BRIDGE" ] || BRIDGE=$ENGINE/BRIDGE.md
PACKS=$ENGINE/docs/integration-packs.md

if [ ! -f "$BRIDGE" ]; then
  echo "SKIP: no engine checkout at $ENGINE (set ASTRA_ENGINE_DIR to compare docs/PROTOCOL.md with its BRIDGE.md)"
  exit 0
fi

# What a body may not still name once the rules below have run: the engine's own files (and, for
# integration-packs.md, its tests and its other documents, which this repository does not carry).
LEFT_BRIDGE='`(notes|src|tools)/[^`]*`|[A-Za-z_]+\.rs\b'
LEFT_PACKS='`(notes|src|tools|tests|docs)/[^`]*`|[A-Za-z_]+\.rs\b|`[a-z_]+::[a-z_:]+`'

# BRIDGE.md from its first "## " section on (its title and introduction are the engine's), with the
# engine's file paths taken out. One rule per kind of reference; a new kind fails in check().
bridge_body() {
  awk 'f || /^## /{ f = 1; print }' "$BRIDGE" |
    sed -E 's/ ?\(`notes\/[^`]*`[^)]*\)//g' |
    sed -E 's/; `render\/[^`]*`//g' |
    sed -E 's/`docs\/integration-packs\.md`/[`INTEGRATION-PACKS.md`](INTEGRATION-PACKS.md)/g'
}

# integration-packs.md without its title (the introduction is the modder's), with the engine's own
# references taken out or pointed at this repository's pages. One rule per kind of reference.
packs_body() {
  sed 1d "$PACKS" | perl -0pe '
    s{`docs/bridge\.md`}{[`PROTOCOL.md`](PROTOCOL.md)}g;                      # the bridge contract is PROTOCOL.md here
    s{ \(`docs/animation-packs\.md` §5\)}{}g;                                  # the engine'"'"'s animation-pack document
    s{is\n  `docs/animation-packs\.md` and `docs/config-manifest\.md`\.}{is the engine'"'"'s animation-pack and config-manifest documents.};
    s{ by a\ntest \(`[^`]*`\), so what}{ by a\ntest in the engine, so what};     # the test that runs the samples
    s{\n\*\*The example pack\*\* in this repo.*?\n\n}{\n}s;                      # a fixture inside the engine
    s{\nThe code is `src/.*?\n\n}{\n}s;                                         # the engine'"'"'s fitting code
    s{\n## 6\. Checking a pack without a game.*}{}s;                           # needs an engine build
  ' | sed -e :a -e '/^\n*$/{$d;N;ba' -e '}'
}

# sync <doc> <the engine page's name> <function printing the body> <the engine page's path> <leftover pattern>
mark() { echo "<!-- Everything below is generated from the engine's $1 by tools/check-protocol-sync.sh --write: edit $1, not this. -->"; }

sync() {
  local doc=$1 name=$2 fn=$3 src=$4 pat=$5 m left today
  m=$(mark "$name")
  left=$($fn | grep -nE "$pat" || true)
  if [ -n "$left" ]; then
    echo "check-protocol-sync: $name names engine paths no rule here takes out; add one:" >&2
    echo "$left" >&2
    return 1
  fi
  grep -qxF "$m" "$doc" || { echo "check-protocol-sync: $doc has lost its header's last line:" >&2; echo "$m" >&2; return 1; }
  if [ "${WRITE:-}" = 1 ]; then
    today=$(date -u +%F)
    { awk -v m="$m" '{ print } $0 == m { exit }' "$doc" |
        sed -E "s/(synced from the engine's [A-Za-z.-]+ on )[0-9]{4}-[0-9]{2}-[0-9]{2}/\1$today/"; echo; $fn; } > "$doc.new"
    mv "$doc.new" "$doc"
    echo "wrote $doc from $src (synced $today)"
    return 0
  fi
  if diff -u --label "$doc" --label "$src (as $(basename "$doc"))" \
      <(awk -v m="$m" 'f { print } $0 == m { f = 1 }' "$doc" | sed '1{/^$/d}') <($fn); then
    echo "OK: $doc matches $src"
  else
    echo "check-protocol-sync: $doc differs from the engine's $name (above); run tools/check-protocol-sync.sh --write" >&2
    return 1
  fi
}

[ "${1:-}" = --write ] && WRITE=1
rc=0
sync docs/PROTOCOL.md BRIDGE.md bridge_body "$BRIDGE" "$LEFT_BRIDGE" || rc=1
if [ -f "$PACKS" ]; then
  sync docs/INTEGRATION-PACKS.md integration-packs.md packs_body "$PACKS" "$LEFT_PACKS" || rc=1
else
  echo "SKIP: $PACKS does not exist (an engine checkout from before it)"
fi
exit $rc
