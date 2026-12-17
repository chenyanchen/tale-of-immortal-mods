#!/usr/bin/env sh
set -eu

STEAM_APPS="${STEAM_APPS:-$HOME/Library/Application Support/Steam/steamapps}"
OLD_DIR="$STEAM_APPS/common/鬼谷八荒"
NEW_DIR="$STEAM_APPS/common/TaleOfImmortal"
MANIFEST="$STEAM_APPS/appmanifest_1468810.acf"
LEGACY_CONF="$HOME/Library/Application Support/Bridgeplay/gamefixes/1468810.conf"

if pgrep -if "guigubahuang" >/dev/null 2>&1; then
  echo "Tale of Immortal is running. Save and quit the game first." >&2
  exit 1
fi

if pgrep -x "steam_osx" >/dev/null 2>&1; then
  echo "Steam is running. Quit Steam first so appmanifest_1468810.acf is not overwritten." >&2
  exit 1
fi

if [ ! -f "$MANIFEST" ]; then
  echo "Game manifest not found: $MANIFEST (install Tale of Immortal in Steam first)." >&2
  exit 1
fi

if [ -d "$OLD_DIR" ] && [ ! -e "$NEW_DIR" ]; then
  mv "$OLD_DIR" "$NEW_DIR"
elif [ ! -d "$NEW_DIR" ]; then
  echo "Game directory not found: $OLD_DIR" >&2
  exit 1
fi

python3 - "$MANIFEST" << 'EOF'
import re, sys
path = sys.argv[1]
text = open(path, "r", encoding="utf-8").read()
updated, count = re.subn(r'("installdir"\s+)"鬼谷八荒"', r'\1"TaleOfImmortal"', text)
if count == 0 and '"TaleOfImmortal"' not in text:
    sys.exit(f"Could not find installdir entry in {path}")
if count > 0:
    open(path, "w", encoding="utf-8").write(updated)
EOF

# Remove older version=b workaround that disabled MelonLoader / Workshop code mods
if [ -f "$LEGACY_CONF" ] && grep -q "version=b" "$LEGACY_CONF"; then
  rm -f "$LEGACY_CONF"
fi

# Self-check
[ -d "$NEW_DIR" ] || { echo "Check failed: $NEW_DIR missing" >&2; exit 1; }
grep -qE '"installdir"[[:space:]]+"TaleOfImmortal"' "$MANIFEST" \
  || { echo "Check failed: installdir not updated in $MANIFEST" >&2; exit 1; }

echo "Ready: $NEW_DIR (manifest updated). Reopen Steam and launch Tale of Immortal."
