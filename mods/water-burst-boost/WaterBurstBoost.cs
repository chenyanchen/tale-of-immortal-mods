using System;
using HarmonyLib;
using MelonLoader;

[assembly: MelonInfo(typeof(WaterBurstBoost.WaterBurstBoostMod), "WaterBurstBoost", "1.1.0", "chenyanchen")]

namespace WaterBurstBoost
{
    public class WaterBurstBoostMod : MelonMod
    {
        internal const int WaterBurstId = 700017;

        public override void OnApplicationStart()
        {
            LoggerInstance.Msg("Loaded (player-only: 100% trigger, infinite range, pierce units & barriers, >=1% maxHP min dmg).");
        }

        internal static bool IsPlayer(UnitCtrlBase unit)
        {
            return unit != null && unit.data != null && unit.data.unitType == UnitType.Player;
        }

        internal static bool IsPlayerWaterBurst(MartialTool.HitData hitData)
        {
            if (hitData == null) return false;
            var attacker = hitData.attackUnit ?? hitData.skillBase?.unit ?? hitData.skillCreateData?.createSkillBase?.unit;
            if (!IsPlayer(attacker)) return false;

            var skillBase = hitData.skillBase;
            if (skillBase != null && skillBase.data != null && skillBase.data.skillBaseItem != null &&
                skillBase.data.skillBaseItem.id == WaterBurstId)
                return true;

            var scd = hitData.skillCreateData;
            if (scd != null && scd.createSkillBase != null && scd.createSkillBase.data != null &&
                scd.createSkillBase.data.skillBaseItem != null &&
                scd.createSkillBase.data.skillBaseItem.id == WaterBurstId)
                return true;

            return false;
        }

        internal static int CalcMinDamage(int maxHp)
        {
            if (maxHp <= 0) return 0;
            return Math.Max(1, (int)Math.Ceiling(maxHp * 0.01));
        }
    }

    // 100% trigger chance for player's Water Burst (Effect1018 reads EffectDataBase.value2)
    [HarmonyPatch(typeof(EffectDataBase), nameof(EffectDataBase.value2), MethodType.Getter)]
    internal static class Patch_EffectDataBase_get_value2
    {
        private static void Postfix(EffectDataBase __instance, DynInt __result)
        {
            if (__result == null || __instance == null || __instance.effectItem == null) return;
            if (__instance.effectItem.id != WaterBurstBoostMod.WaterBurstId) return;
            if (__instance.effect == null || !WaterBurstBoostMod.IsPlayer(__instance.effect.unit)) return;
            __result.baseValue = 10000;
        }
    }

    // Infinite range & pierce units + barriers (throughPower = 2) for player's Water Burst missile
    [HarmonyPatch(typeof(MissileDataBase), nameof(MissileDataBase.Init))]
    internal static class Patch_MissileDataBase_Init
    {
        private static void Postfix(MissileDataBase __instance, MissileBase missile, int missileID)
        {
            if (__instance == null || missileID != WaterBurstBoostMod.WaterBurstId) return;
            if (missile == null || !WaterBurstBoostMod.IsPlayer(missile.unit)) return;

            var range = __instance.range;
            __instance.isDynRange = false; // Prevent MissileDataBase.get_range from refreshing baseValue back to 1600
            if (range != null) range.baseValue = 99999;

            if (__instance.throughPower != null)
                __instance.throughPower.baseValue = 2; // MissileTrail30.GetEndPosi: 2 pierces units (type 1) & barriers (type 2)
        }
    }

    // Min damage floor before shield / buffs so shields and low-atk hits still take >= 1% maxHP
    [HarmonyPatch(typeof(MartialTool), nameof(MartialTool.HitDanage))]
    internal static class Patch_MartialTool_HitDanage
    {
        private static void Prefix(UnitCtrlBase hitUnit, MartialTool.HitData hitData)
        {
            if (hitUnit == null || hitUnit.data == null || hitUnit.data.maxHP == null) return;
            if (!WaterBurstBoostMod.IsPlayerWaterBurst(hitData) || hitData.isEvade) return;
            int minDmg = WaterBurstBoostMod.CalcMinDamage(hitUnit.data.maxHP.value);
            if (minDmg > 0 && hitData.hitValue < minDmg)
                hitData.hitValue = minDmg;
        }
    }

    // Final HP damage floor after damage-reduction buffs; preserves shield-blocked hits and invulnerability
    [HarmonyPatch(typeof(UnitDataBase), nameof(UnitDataBase.AddHP))]
    internal static class Patch_UnitDataBase_AddHP
    {
        private static void Prefix(UnitDataBase __instance, MartialTool.HitData hitData)
        {
            if (__instance == null || __instance.maxHP == null) return;
            if (!WaterBurstBoostMod.IsPlayerWaterBurst(hitData)) return;
            if (hitData.hitValue >= 0 || hitData.isShieldDef) return;
            int minDmg = WaterBurstBoostMod.CalcMinDamage(__instance.maxHP.value);
            if (minDmg > 0 && hitData.hitValue > -minDmg)
                hitData.hitValue = -minDmg;
        }
    }
}
