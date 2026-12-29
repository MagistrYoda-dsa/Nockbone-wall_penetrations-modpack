using BepInEx;
using BepInEx.Logging;
using BepInEx.Unity.IL2CPP;
using HarmonyLib;
using Nockbone.Glass;
using Nockbone.Items;
using Nockbone.Net;
using Nockbone.Player;
using Nockbone.UI;
using Nockbone.World;
using UnityEngine;

namespace NockboneDestructionMod;

[BepInPlugin("com.nockbone.destruction", "Nockbone Destruction, Ricochet & Self-Triage Mod", "3.3.0")]
public class Plugin : BasePlugin
{
    public static ManualLogSource LogSource;

    public override void Load()
    {
        LogSource = Log;
        var harmony = new Harmony("com.nockbone.destruction");
        harmony.PatchAll();
        Log.LogInfo("Nockbone Destruction, Ricochet, Radio & Native Self-Triage v3.3 loaded!");
    }

    [HarmonyPatch(typeof(MedicalMonitor), nameof(MedicalMonitor.Start))]
    public static class MedicalMonitorCachePatch
    {
        public static void Postfix(MedicalMonitor __instance)
        {
            SelfTriageMonitor.RegisterMonitor(__instance);
        }
    }

    [HarmonyPatch(typeof(MedicalMonitor), nameof(MedicalMonitor.Update))]
    public static class MedicalMonitorInputPatch
    {
        public static void Postfix()
        {
            SelfTriageMonitor.UpdateInput();
        }
    }

    [HarmonyPatch(typeof(MedicalMonitor), nameof(MedicalMonitor.Showing), MethodType.Getter)]
    public static class MedicalMonitorForceShowingPatch
    {
        public static void Postfix(MedicalMonitor __instance, ref bool __result)
        {
            if (!__result && SelfTriageMonitor.IsSelfMonitorActive(__instance))
                __result = true;
        }
    }

    [HarmonyPatch(typeof(MedicalMonitor), nameof(MedicalMonitor.Visible), MethodType.Getter)]
    public static class MedicalMonitorForceVisiblePatch
    {
        public static void Postfix(MedicalMonitor __instance, ref bool __result)
        {
            if (!__result && SelfTriageMonitor.IsSelfMonitorActive(__instance) && __instance.group != null && __instance.group.alpha > 0.02f)
                __result = true;
        }
    }

    [HarmonyPatch(typeof(MedicalMonitor), nameof(MedicalMonitor.LateUpdate))]
    public static class MedicalMonitorSelfVisibilityPatch
    {
        public static void Postfix(MedicalMonitor __instance)
        {
            SelfTriageMonitor.EnsureVisibleOnLateUpdate(__instance);
        }
    }

    /// <summary>
    /// Runs every frame on Hud.Update:
    /// - Drives smooth tracers & debris cleanup
    /// - Drives frame-budgeted explosion queue (high FPS even on Cluster Bombs!)
    /// - Drives 'J' native PATIENT/TRIAGE self-inspection toggle
    /// - Keeps Maple Court apartment radio spawned & looping
    /// </summary>
    [HarmonyPatch(typeof(Hud), nameof(Hud.Update))]
    public static class HudTickPatch
    {
        public static void Postfix()
        {
            SceneFixes.Tick();
            DebrisManager.Tick();
            WallDestruction.Tick();
            DoorDestruction.TickAllFlex();
            SelfTriageMonitor.UpdateInput();
            ApartmentRadio.Tick();
        }
    }

    /// <summary>
    /// Hooks Gun.FireBullet directly (strictly ignoring fragment == true so explosives NEVER spawn tracers!).
    /// </summary>
    [HarmonyPatch(typeof(Gun), nameof(Gun.FireBullet))]
    public static class GunFireBulletRicochetPatch
    {
        public static void Prefix(Ray ray, float energy, float impulse, bool fragment, Gun.Weapon round)
        {
            RicochetSystem.RecordShot(ray, energy, impulse, fragment, round);
        }

        public static void Postfix(Gun __instance, Ray ray, float energy, float impulse, bool pellet, Nockbone.Medical.MedicalBody shooter, bool mine, bool fragment, Nockbone.Medical.MedicalBody self, Gun.Weapon round)
        {
            RicochetSystem.OnFireBullet(__instance, ray, energy, impulse, pellet, shooter, mine, fragment, self, round);
        }
    }

    /// <summary>
    /// Multiplayer sync: runs deterministic door/furniture/wall/ceiling/lamp/radio destruction on REMOTE peers ONLY!
    /// Strictly skips __instance.IsOwner so the Host's own shots NEVER double-fire!
    /// </summary>
    [HarmonyPatch(typeof(NetPlayer), nameof(NetPlayer.ShowShot))]
    public static class NetPlayerSyncDestructionPatch
    {
        public static void Postfix(NetPlayer __instance, Vector3 origin, Vector3 direction, byte weapon)
        {
            if (__instance != null && __instance.IsOwner) return;
            RicochetSystem.OnRemoteShot(__instance, origin, direction, weapon);
        }
    }

    /// <summary>
    /// Suppresses vanilla hold-'J' downward glance SelfAssess panel so 'J' cleanly toggles Nockbone's native MedicalMonitor (PATIENT / TRIAGE)!
    /// </summary>
    [HarmonyPatch(typeof(SelfAssess), nameof(SelfAssess.Update))]
    public static class SuppressSelfAssessPatch
    {
        public static bool Prefix(SelfAssess __instance)
        {
            SelfTriageMonitor.HideSelfAssessPanel(__instance);
            return false;
        }
    }

    /// <summary>
    /// Suppresses opaque vanilla bullet-hole decals on Doors (which always get instant 3D see-through holes)
    /// AND on walls ONLY where a real 3D see-through hole was ALREADY successfully carved!
    /// Never suppresses wall bullet holes speculatively before carving succeeds (so exit holes are ALWAYS visible!).
    /// </summary>
    [HarmonyPatch(typeof(BulletHoles), nameof(BulletHoles.Add))]
    [HarmonyPriority(Priority.First)]
    public static class SuppressDoorBulletHoleDecalPatch
    {
        public static bool Prefix(ref RaycastHit hit, float energy)
        {
            var col = hit.collider;
            if (col == null) return true;
            if (Door.Of(col) != null)
                return false;

            string low = (col.name ?? "").ToLowerInvariant();
            bool isWallOrSlab = low.Contains("wall") || low.Contains("gable") || low.Contains("divider") ||
                                low.Contains("cell front") || low.Contains("shop") || low == "collider" ||
                                low.Contains("floor") || low.Contains("ceiling") || low.Contains("slab");
            if (isWallOrSlab && WallDestruction.WasRecentlyPunchedSeeThrough(hit.point))
                return false;

            // Visual ceiling drywall sits 2cm BELOW Floor collider bottom (Y=3.200 vs 3.220),
            // and upper Carpet sits 1.2cm ABOVE Floor collider top (Y=3.512 vs 3.500):
            // snap ceiling/floor decals cleanly onto the visible surface so they are NEVER buried inside the slab!
            if (low.Contains("floor") || low.Contains("ceiling") || low.Contains("slab"))
            {
                if (hit.normal.y < -0.75f)
                    hit.point = hit.point + hit.normal * 0.023f;
                else if (hit.normal.y > 0.75f)
                    hit.point = hit.point + hit.normal * 0.017f;
            }
            return true;
        }
    }

    [HarmonyPatch(typeof(Door), nameof(Door.Of))]
    public static class SuppressDestroyedDoorInteractPatch
    {
        public static void Postfix(ref Door __result)
        {
            if (__result != null && DoorDestruction.IsDoorDestroyedOrDetached(__result))
                __result = null;
        }
    }

    [HarmonyPatch(typeof(Door), nameof(Door.InReach))]
    public static class SuppressDestroyedDoorInReachPatch
    {
        public static void Postfix(Door __instance, ref bool __result)
        {
            if (__result && DoorDestruction.IsDoorNonInteractable(__instance))
                __result = false;
        }
    }

    [HarmonyPatch(typeof(Door), nameof(Door.Interact))]
    public static class SuppressDestroyedDoorTogglePatch
    {
        public static bool Prefix(Door __instance)
        {
            return !DoorDestruction.IsDoorNonInteractable(__instance);
        }
    }

    [HarmonyPatch(typeof(InteractMarks), nameof(InteractMarks.KeyOf))]
    public static class SuppressDestroyedDoorInteractMarkPatch
    {
        public static void Postfix(ref Component __result)
        {
            if (__result == null) return;
            var d = __result.TryCast<Door>();
            if (d != null && DoorDestruction.IsDoorNonInteractable(d))
                __result = null;
        }
    }

    [HarmonyPatch(typeof(Door), nameof(Door.FixedUpdate))]
    public static class DoorFlexTickPatch
    {
        public static void Postfix(Door __instance)
        {
            DoorDestruction.TickFlex(__instance);
        }
    }

    [HarmonyPatch(typeof(BlastFx), nameof(BlastFx.Show))]
    public static class BlastDestructionPatch
    {
        public static void Postfix(Vector3 at, float power)
        {
            WallDestruction.OnExplosion(at, power);
            LampDestruction.OnExplosion(at, power);
            ApartmentRadio.OnExplosion(at, power);
        }
    }

    [HarmonyPatch(typeof(GlassPane), nameof(GlassPane.Build))]
    public static class GlassPaneNoDarkenPatch
    {
        public static void Postfix(GlassPane __instance)
        {
            SceneFixes.FixGlassPane(__instance);
        }
    }

    [HarmonyPatch(typeof(Glass), nameof(Glass.Hit))]
    public static class GlassShatterVolumePatch
    {
        public static void Postfix(Vector3 point)
        {
            DestructionAudio.PlayGlassBoost(point, 0.80f);
        }
    }
}
