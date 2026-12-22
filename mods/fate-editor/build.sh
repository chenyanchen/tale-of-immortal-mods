#!/usr/bin/env sh
set -eu

DIR="$(CDPATH= cd -- "$(dirname -- "$0")" && pwd)"
GAME_DIR="${GAME_DIR:-$HOME/Library/Application Support/Steam/steamapps/common/TaleOfImmortal}"
ML_DIR="$GAME_DIR/MelonLoader"
MANAGED_DIR="$ML_DIR/Managed"
OUT_DLL="$DIR/FateEditor.dll"
EXTRA_SRC=""

# Workshop build: --workshop MOD_xxxxxx (the ID the in-game 模组编辑器 assigned). The game loads
# ModCode/dll/<ID>.dll and calls <ID>.ModMain.Init/Destroy, so generate that entry point.
if [ "${1:-}" = "--workshop" ]; then
  MOD_ID="${2:?usage: build.sh --workshop MOD_xxxxxx}"
  case "$MOD_ID" in MOD_*) ;; *) echo "Mod ID must look like MOD_xxxxxx, got: $MOD_ID" >&2; exit 1 ;; esac
  OUT_DLL="$DIR/$MOD_ID.dll"
  EXTRA_SRC="$(mktemp -t fate-editor_workshop).cs"
  trap 'rm -f "$EXTRA_SRC" "${EXTRA_SRC%.cs}"' EXIT
  cat > "$EXTRA_SRC" <<EOS
namespace $MOD_ID
{
    public class ModMain
    {
        private static HarmonyLib.Harmony harmony;

        public void Init()
        {
            FateEditor.FateEditorMod.Log = FateEditor.FateEditorMod.Log ?? new MelonLoader.MelonLogger.Instance("FateEditor");
            harmony?.UnpatchSelf();
            harmony = new HarmonyLib.Harmony("$MOD_ID");
            harmony.PatchAll(typeof(ModMain).Assembly);
        }

        public void Destroy()
        {
            TaleUi.Window.Close();
            harmony?.UnpatchSelf();
        }
    }
}
EOS
fi

command -v csc >/dev/null 2>&1 || { echo "csc not found (install mono via: brew install mono)" >&2; exit 1; }
[ -d "$MANAGED_DIR" ] || { echo "MelonLoader/Managed not found in $GAME_DIR (launch the game once first)." >&2; exit 1; }

csc -nologo -target:library -optimize+ \
  -out:"$OUT_DLL" \
  -r:"$ML_DIR/MelonLoader.dll" \
  -r:"$ML_DIR/0Harmony.dll" \
  -r:"$MANAGED_DIR/Assembly-CSharp.dll" \
  -r:"$MANAGED_DIR/Il2Cppmscorlib.dll" \
  -r:"$MANAGED_DIR/UnhollowerBaseLib.dll" \
  -r:"$MANAGED_DIR/UnityEngine.CoreModule.dll" \
  -r:"$MANAGED_DIR/UnityEngine.UI.dll" \
  -r:"$MANAGED_DIR/UnityEngine.UIModule.dll" \
  -r:"$MANAGED_DIR/UnityEngine.TextRenderingModule.dll" \
  -r:"$MANAGED_DIR/UnityEngine.InputLegacyModule.dll" \
  -r:"$MANAGED_DIR/Unity.TextMeshPro.dll" \
  "$DIR/../shared/GameUi.cs" \
  "$DIR/FateEditor.cs" \
  ${EXTRA_SRC:+"$EXTRA_SRC"}

if [ -n "$EXTRA_SRC" ]; then
  echo "Built: $OUT_DLL (copy it into your mod project's ModCode/ModMain/bin/Release/, then upload from the in-game 模组编辑器)"
elif [ "${1:-}" = "--install" ]; then
  cp "$OUT_DLL" "$GAME_DIR/Mods/FateEditor.dll"
  echo "Installed: $GAME_DIR/Mods/FateEditor.dll"
else
  echo "Built: $OUT_DLL (pass --install to copy to $GAME_DIR/Mods/)"
fi
