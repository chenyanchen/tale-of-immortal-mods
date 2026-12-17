using HarmonyLib;
using MelonLoader;

[assembly: MelonInfo(typeof(KillDropAll.KillDropAllMod), "KillDropAll", "1.0.0", "chenyanchen")]

namespace KillDropAll
{
    public class KillDropAllMod : MelonMod
    {
        // True while UnitActionRoleKill.Kill runs with the player as killer; the ConfRoleKill lostItem* getters
        // below are only called from Kill's drop loop.
        internal static bool playerKilling;

        public override void OnApplicationStart()
        {
            LoggerInstance.Msg("Loaded (NPCs killed by the player drop every droppable item, full stacks).");
        }
    }

    [HarmonyPatch(typeof(UnitActionRoleKill), nameof(UnitActionRoleKill.Kill))]
    internal static class Patch_UnitActionRoleKill_Kill
    {
        private static void Prefix(UnitActionRoleKill __instance, out bool __state)
        {
            __state = KillDropAllMod.playerKilling; // restore on exit in case Kill nests
            var player = g.world?.playerUnit;
            var killer = __instance?.unit;
            KillDropAllMod.playerKilling = killer != null && player != null && killer.Pointer == player.Pointer;
        }

        private static void Postfix(bool __state)
        {
            KillDropAllMod.playerKilling = __state;
        }
    }

    // Drop loop: for each droppable item, drop if Random(0, 100) < prob, then prob -= growProb.
    [HarmonyPatch(typeof(ConfRoleKillBase), nameof(ConfRoleKillBase.lostItemInitProb), MethodType.Getter)]
    internal static class Patch_LostItemInitProb
    {
        private static void Postfix(ref int __result) { if (KillDropAllMod.playerKilling) __result = 1000; }
    }

    [HarmonyPatch(typeof(ConfRoleKillBase), nameof(ConfRoleKillBase.lostItemGrowProb), MethodType.Getter)]
    internal static class Patch_LostItemGrowProb
    {
        private static void Postfix(ref int __result) { if (KillDropAllMod.playerKilling) __result = 0; }
    }

    // Stack size dropped = CeilToInt(count * Random(min, max) * 0.01f); 100 gives the exact count.
    [HarmonyPatch(typeof(ConfRoleKillBase), nameof(ConfRoleKillBase.lostItemPercentMin), MethodType.Getter)]
    internal static class Patch_LostItemPercentMin
    {
        private static void Postfix(ref int __result) { if (KillDropAllMod.playerKilling) __result = 100; }
    }

    [HarmonyPatch(typeof(ConfRoleKillBase), nameof(ConfRoleKillBase.lostItemPercentMax), MethodType.Getter)]
    internal static class Patch_LostItemPercentMax
    {
        private static void Postfix(ref int __result) { if (KillDropAllMod.playerKilling) __result = 100; }
    }
}
