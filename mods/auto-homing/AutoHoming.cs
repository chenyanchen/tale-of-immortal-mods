using System;
using System.Collections.Generic;
using HarmonyLib;
using MelonLoader;
using UnhollowerBaseLib;
using UnityEngine;

[assembly: MelonInfo(typeof(AutoHoming.AutoHomingMod), "AutoHoming", "1.1.1", "chenyanchen")]

namespace AutoHoming
{
    public class AutoHomingMod : MelonMod
    {
        public override void OnApplicationStart()
        {
            LoggerInstance.Msg("Loaded (player's flying bullets home in on the nearest enemy).");
        }

        internal static bool IsPlayer(UnitCtrlBase unit)
        {
            return unit != null && unit.data != null && unit.data.unitType == UnitType.Player;
        }
    }

    // One homing bullet. It moves along its own up axis via MartialTool.DoMoveDireRealUpAngle (the mover the
    // game's chase trail 17 uses), and each frame we turn that axis toward the nearest enemy.
    internal sealed class Homing
    {
        private const float TurnDegPerSec = 360f;      // vanilla BattleTrail17.chaseDegree is 180~500
        private const float ChaseAfterDistance = 1f;   // world units (config distances x0.01, so = chaseActive 100): fly straight first so spreads still spread
        private const float MaxChaseSeconds = 4f;      // then fly straight, so a piercing bullet can't orbit forever
        private const float RetargetInterval = 0.2f;
        private const float Rad2Deg = (float)(180.0 / Math.PI); // unhollowed Mathf has no constants

        internal static readonly Dictionary<IntPtr, Homing> Active = new Dictionary<IntPtr, Homing>();
        private static readonly Il2CppReferenceArray<UnitCtrlBase> NoIgnore = new Il2CppReferenceArray<UnitCtrlBase>(0);

        private readonly BulletBase bullet;
        private readonly GameObject go;
        private readonly Transform t; // cached: each Il2Cpp getter call allocates a new managed wrapper
        private readonly UnitCtrlBase owner;
        private readonly Vector3 origin;
        private readonly float startTime;
        private TimerCoroutine cor;
        private UnitCtrlBase target;
        private GameObject targetGo;
        private Transform targetAim;
        private float nextRetarget;
        internal bool Done;

        private Homing(BulletBase bullet, GameObject go, UnitCtrlBase owner)
        {
            this.bullet = bullet;
            this.go = go;
            this.owner = owner;
            t = go.transform;
            origin = t.position;
            startTime = Time.time;
        }

        [ThreadStatic] internal static bool Starting; // our own DoMoveDireRealUpAngle call must not be wrapped again

        private static Homing Create(BulletBase bullet, GameObject go)
        {
            if (bullet == null || go == null || bullet.mIsDestroy) return null;
            var missile = bullet.missile;
            if (missile == null || !AutoHomingMod.IsPlayer(missile.unit)) return null;
            var item = missile.data?.missileItem;
            // 14 boomerang (returns via MoveLine), 17 already chases, 29 chain bounce (already targeted)
            if (item == null || item.trailType == 14 || item.trailType == 17 || item.trailType == 29) return null;
            return new Homing(bullet, go, missile.unit);
        }

        // Replaces BulletBase.MoveLine for the player's bullets; returns false to let the game's straight line run.
        internal static bool TryStart(BulletBase bullet)
        {
            if (bullet == null || bullet.speed <= 0f) return false;
            var h = Create(bullet, bullet.effectGo);
            if (h == null) return false;
            Starting = true;
            try { h.cor = MartialTool.DoMoveDireRealUpAngle(bullet, h.go, bullet.speed, (Il2CppSystem.Action)(Action)h.Update); }
            finally { Starting = false; }
            Active[bullet.Pointer] = h;
            return true;
        }

        // Bullets the game itself moves along their up axis (trails 21, 22, 24, e.g. 灵叶术): keep the game's
        // per-frame callback and steer after it. Returns null if this bullet shouldn't home.
        internal static TimerCoroutine TryWrap(BulletBase bullet, GameObject go, float speed, Il2CppSystem.Action onUpdate)
        {
            if (Starting || speed <= 0f) return null;
            var h = Create(bullet, go);
            if (h == null) return null;
            Stop(bullet);
            Action call = () => { onUpdate?.Invoke(); h.Update(); };
            Starting = true;
            try { h.cor = MartialTool.DoMoveDireRealUpAngle(bullet, go, speed, (Il2CppSystem.Action)call); }
            finally { Starting = false; }
            Active[bullet.Pointer] = h;
            return h.cor;
        }

        // Called after the mover advanced the bullet this frame (the mover itself stops once the bullet is destroyed).
        private void Update()
        {
            try
            {
                if (Done || t == null) return;
                Vector3 pos = t.position;
                if (Time.time - startTime > MaxChaseSeconds) { Done = true; return; }
                if ((pos - origin).sqrMagnitude < ChaseAfterDistance * ChaseAfterDistance) return;

                if (!TargetAlive() && Time.time >= nextRetarget)
                {
                    nextRetarget = Time.time + RetargetInterval;
                    target = SceneType.battle?.unit?.GetNearUnit(pos, MartialTool.GetEnemyType(owner), NoIgnore, false, null);
                    targetGo = target?.gameObject;
                    targetAim = target == null ? null : (target.posiCenter ?? target.transform);
                }
                if (!TargetAlive() || targetAim == null) return;

                var aim = targetAim.position;
                Vector3 up = t.up;
                float cur = Mathf.Atan2(up.y, up.x) * Rad2Deg;
                float want = Mathf.Atan2(aim.y - pos.y, aim.x - pos.x) * Rad2Deg;
                float step = Mathf.Clamp(Mathf.DeltaAngle(cur, want), -TurnDegPerSec * Time.deltaTime, TurnDegPerSec * Time.deltaTime);
                t.Rotate(0f, 0f, step, Space.World);
            }
            catch (Exception e)
            {
                Done = true; // never let a homing error break the battle; the bullet just flies straight
                MelonLogger.Warning("AutoHoming: " + e.Message);
            }
        }

        private bool TargetAlive()
        {
            return target != null && !target.isDie && targetGo != null && targetGo.activeInHierarchy;
        }

        // Reflect/Catapula start their own straight tween on the same GameObject: stop our mover so they don't fight.
        internal static void Stop(BulletBase bullet)
        {
            if (bullet == null || !Active.TryGetValue(bullet.Pointer, out var h)) return;
            Active.Remove(bullet.Pointer);
            h.Done = true;
            h.cor?.Stop();
        }
    }

    [HarmonyPatch(typeof(BulletBase), nameof(BulletBase.MoveLine))]
    internal static class Patch_BulletBase_MoveLine
    {
        private static bool Prefix(BulletBase __instance)
        {
            Homing.Stop(__instance); // a pooled bullet object may be reused: drop any stale state first
            return !Homing.TryStart(__instance);
        }
    }

    [HarmonyPatch(typeof(MartialTool), nameof(MartialTool.DoMoveDireRealUpAngle))]
    internal static class Patch_MartialTool_DoMoveDireRealUpAngle
    {
        private static bool Prefix(BulletBase bulletBase, GameObject go, float speed, Il2CppSystem.Action onUpdateCall, ref TimerCoroutine __result)
        {
            var cor = Homing.TryWrap(bulletBase, go, speed, onUpdateCall);
            if (cor == null) return true;
            __result = cor;
            return false;
        }
    }

    [HarmonyPatch(typeof(BulletBase), nameof(BulletBase.Reflect))]
    internal static class Patch_BulletBase_Reflect
    {
        private static void Prefix(BulletBase __instance) => Homing.Stop(__instance);
    }

    [HarmonyPatch(typeof(BulletBase), nameof(BulletBase.Catapula))]
    internal static class Patch_BulletBase_Catapula
    {
        private static void Prefix(BulletBase __instance) => Homing.Stop(__instance);
    }

    [HarmonyPatch(typeof(BulletBase), nameof(BulletBase.Destroy), new[] { typeof(BulletBase.BulletDestroyData), typeof(bool) })]
    internal static class Patch_BulletBase_Destroy
    {
        private static void Postfix(BulletBase __instance) => Homing.Stop(__instance);
    }

    [HarmonyPatch(typeof(BulletBase), nameof(BulletBase.Destroy), new Type[0])]
    internal static class Patch_BulletBase_Destroy0
    {
        private static void Postfix(BulletBase __instance) => Homing.Stop(__instance);
    }

    // After the first hit, fly straight: piercing bullets pass through instead of circling back.
    [HarmonyPatch(typeof(MissileBase), nameof(MissileBase.OnHitUnit), new[] { typeof(BulletBase), typeof(UnitCtrlBase) })]
    internal static class Patch_MissileBase_OnHitUnit
    {
        private static void Postfix(BulletBase bullet)
        {
            if (bullet != null && Homing.Active.TryGetValue(bullet.Pointer, out var h)) h.Done = true;
        }
    }
}
