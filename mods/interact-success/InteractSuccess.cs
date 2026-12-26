using HarmonyLib;
using MelonLoader;

[assembly: MelonInfo(typeof(InteractSuccess.InteractSuccessMod), "InteractSuccess", "1.0.0", "chenyanchen")]

namespace InteractSuccess
{
    public class InteractSuccessMod : MelonMod
    {
        public override void OnApplicationStart()
        {
            LoggerInstance.Msg("Loaded (player-initiated NPC interactions always succeed; steal never discovered).");
        }

        internal static bool IsPlayer(WorldUnitBase unit)
        {
            var player = g.world?.playerUnit;
            return unit != null && player != null && unit.Pointer == player.Pointer;
        }

        // The unit that asked the NPC, for the feedback types the 交互 menu uses; null for any other feedback.
        internal static WorldUnitBase Requester(UnitActionFeedbackBase fb)
        {
            UnitActionFeedback1003 askfor; UnitActionFeedback1020 give; UnitActionFeedback1012 drill;
            UnitActionFeedback1031 trains; UnitActionFeedback1037 discovery; UnitActionFeedback118 invite;
            UnitActionFeedback104 relation; UnitActionFeedback1020Sub giveHero; UnitActionFeedback111 giveCloth;
            if ((askfor = fb.TryCast<UnitActionFeedback1003>()) != null) return askfor.askforUnit;       // 索要
            if ((give = fb.TryCast<UnitActionFeedback1020>()) != null) return give.giveUnit;             // 赠礼
            // 赠礼 asks these first; a refusal here keeps the item out of UnitActionRoleGive.receiveProps, so it is never handed over
            if ((giveHero = fb.TryCast<UnitActionFeedback1020Sub>()) != null) return giveHero.giveUnit;  // 赠礼给无关系的天骄
            if ((giveCloth = fb.TryCast<UnitActionFeedback111>()) != null) return giveCloth.giveUnit;    // 赠送衣物
            if ((drill = fb.TryCast<UnitActionFeedback1012>()) != null) return drill.drillUnit;          // 切磋
            if ((trains = fb.TryCast<UnitActionFeedback1031>()) != null) return trains.trainsUnit;       // 双修
            if ((discovery = fb.TryCast<UnitActionFeedback1037>()) != null) return discovery.discoveryUnit;
            if ((invite = fb.TryCast<UnitActionFeedback118>()) != null) return invite.requestUnit;       // 邀请同行
            if ((relation = fb.TryCast<UnitActionFeedback104>()) != null) return relation.requestUnit;   // 结拜/表白/道侣/拜师…
            return null;
        }
    }

    // NPC's answer lives in feedback.state (1 = agree). OnCreate computes it and only writes logs with it; the
    // requesting action's end-callbacks read it when OnEndCall fires, so flipping it here decides the outcome.
    [HarmonyPatch(typeof(UnitActionFeedbackBase), nameof(UnitActionFeedbackBase.OnEndCall))]
    internal static class Patch_UnitActionFeedbackBase_OnEndCall
    {
        private static void Prefix(UnitActionFeedbackBase __instance)
        {
            if (__instance == null || __instance.state == 1) return;
            if (!InteractSuccessMod.IsPlayer(InteractSuccessMod.Requester(__instance))) return;
            __instance.state = 1;
            __instance.isNPCReduceIntim = false;
            __instance.showFeedbackLogUI = false; // the popup would still show the NPC's refusal text
        }
    }

    // OnCreate: isStealComplete = CompleteRate > Random(0, 1); rate is 0..1, later effects may add to it.
    [HarmonyPatch(typeof(UnitActionRoleStealItem), nameof(UnitActionRoleStealItem.CompleteRate))]
    internal static class Patch_UnitActionRoleStealItem_CompleteRate
    {
        private static void Postfix(WorldUnitBase unit, ref float __result)
        {
            if (InteractSuccessMod.IsPlayer(unit)) __result = 100f;
        }
    }

    // OnCreate: isStealDiscover = DiscoverRate > Random(0, 1)
    [HarmonyPatch(typeof(UnitActionRoleStealItem), nameof(UnitActionRoleStealItem.DiscoverRate))]
    internal static class Patch_UnitActionRoleStealItem_DiscoverRate
    {
        private static void Postfix(WorldUnitBase unit, ref float __result)
        {
            if (InteractSuccessMod.IsPlayer(unit)) __result = -100f;
        }
    }
}
