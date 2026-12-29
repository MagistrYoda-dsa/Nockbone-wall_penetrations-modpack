using System;
using BepInEx;
using BepInEx.Logging;
using BepInEx.Unity.IL2CPP;
using HarmonyLib;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using Nockbone.Audio;
using Nockbone.Player;
using UnityEngine;

namespace NockboneChigurhMod;

[BepInPlugin("com.nockbone.chigurh", "Anton Chigurh Weapons, Penetration & Tactical Gear Mod", "2.1.0")]
public class Plugin : BasePlugin
{
    public static ManualLogSource LogSource;
    public static int ShotgunIndex = -1;
    public static int AirBoltIndex = -1;
    public static int HeadsetIndex = -1;
    public static int GlassesIndex = -1;
    public static int SplintIndex = -1;
    private static bool _injected;

    public override void Load()
    {
        LogSource = Log;
        var harmony = new Harmony("com.nockbone.chigurh");
        harmony.PatchAll();
        Log.LogInfo("Anton Chigurh Weapons, Penetration & Tactical Gear Mod v2.1 loaded!");
    }

    [HarmonyPatch(typeof(WeaponSet), nameof(WeaponSet.Instance), MethodType.Getter)]
    public static class WeaponSetInjectPatch
    {
        public static void Postfix(WeaponSet __result)
        {
            if (_injected || __result == null || __result.weapons == null) return;
            _injected = true;

            try
            {
                var orig = __result.weapons;
                int baseCount = orig.Length;

                // Use existing Shotgun & Glock only as baseline templates for non-visual mechanical params
                Gun.Weapon baseShotgun = baseCount > 2 ? orig[2] : orig[0];
                Gun.Weapon basePistol = orig[0];

                // 1. Anton Chigurh's Movie-Accurate Remington 11-87 Suppressed Shotgun
                var chigurhShotgun = CloneWeapon(baseShotgun);
                chigurhShotgun.name = "Chigurh Shotgun (Suppressed)";
                chigurhShotgun.category = "Guns";
                chigurhShotgun.automatic = false;
                chigurhShotgun.interval = 0.28f; // Semi-auto Remington 11-87
                chigurhShotgun.magazine = 5;
                chigurhShotgun.reloadSeconds = 2.1f;
                chigurhShotgun.pellets = 8;
                chigurhShotgun.spread = 1.35f; // Tight realistic suppressed 12-gauge spread
                chigurhShotgun.caliber = 8.38f;
                chigurhShotgun.energy = 0.42f; // Realistic Nockbone scale (vanilla Shotgun is 0.35 x 9)
                chigurhShotgun.impulse = 3.8f;
                chigurhShotgun.muzzleSpeed = 395f;
                chigurhShotgun.kick = 0.75f;
                chigurhShotgun.flash = 0.04f; // Suppressed flash
                chigurhShotgun.hull = true;
                chigurhShotgun.twoHanded = false;
                chigurhShotgun.hold = new Vector3(0.16f, -0.27f, 0.30f);
                chigurhShotgun.holdType = baseShotgun.holdType;
                chigurhShotgun.report = -1;
                chigurhShotgun.icon = ChigurhIcons.CreateShotgunIcon();
                chigurhShotgun.model = ChigurhModels.BuildMovieRemington1187(__result.modelMaterial);

                // 2. Anton Chigurh's Movie-Accurate Pneumatic Captive Bolt Stunner + Olive Air Tank
                var airBolt = CloneWeapon(basePistol);
                airBolt.name = "Chigurh Air Tank Stunner";
                airBolt.category = "Guns";
                airBolt.automatic = false;
                airBolt.interval = 0.68f;
                airBolt.magazine = 100; // Compressed air tank capacity
                airBolt.reloadSeconds = 1.6f;
                airBolt.pellets = 1;
                airBolt.spread = 0f;
                airBolt.caliber = 7.2f; // Small neat circular hole (smaller than 9mm, captive bolt punch!)
                airBolt.energy = 0.78f; // Lethal clean single hole without blowing heads apart
                airBolt.impulse = 11.0f;
                airBolt.muzzleSpeed = 320f;
                airBolt.expanding = false;
                airBolt.kick = 0.22f;
                airBolt.flash = 0f; // Pure compressed air — zero muzzle flash
                airBolt.hull = false;
                airBolt.noChamber = true;
                airBolt.twoHanded = false;
                airBolt.melee = false;
                airBolt.hold = new Vector3(0.11f, -0.27f, 0.36f);
                airBolt.holdType = basePistol.holdType;
                airBolt.report = -1;
                airBolt.icon = ChigurhIcons.CreateCaptiveBoltIcon();
                airBolt.model = ChigurhModels.BuildMovieCaptiveBolt(__result.modelMaterial);

                // 3. Active Tactical Headset (Peltor ComTac style — hearing protection + footstep/ambient amplification!)
                var activeHeadset = CloneWeapon(basePistol);
                activeHeadset.name = "Active Tactical Headset";
                activeHeadset.category = "Armor";
                activeHeadset.automatic = false;
                activeHeadset.interval = 0.35f;
                activeHeadset.magazine = 0;
                activeHeadset.pellets = 0;
                activeHeadset.energy = 0f;
                activeHeadset.impulse = 0f;
                activeHeadset.flash = 0f;
                activeHeadset.hull = false;
                activeHeadset.noChamber = true;
                activeHeadset.melee = true; // Prevents "0/0 EMPTY · HOLD R TO RELOAD" gun ammo HUD! (Melee swing blocked in TacticalGear)
                activeHeadset.twoHanded = false;
                activeHeadset.use = Gun.ItemUse.None;
                activeHeadset.hold = new Vector3(0.11f, -0.15f, 0.36f);
                activeHeadset.holdType = Gun.HoldType.Melee;
                activeHeadset.report = -1;
                activeHeadset.icon = ChigurhIcons.CreateHeadsetIcon();
                activeHeadset.model = ChigurhModels.BuildActiveHeadsetModel(__result.modelMaterial);

                // 4. Tactical Shooting Glasses (High-contrast amber ballistic lenses — -38% recoil, steady aim, anti-glare!)
                var tacticalGlasses = CloneWeapon(basePistol);
                tacticalGlasses.name = "Tactical Shooting Glasses";
                tacticalGlasses.category = "Armor";
                tacticalGlasses.automatic = false;
                tacticalGlasses.interval = 0.35f;
                tacticalGlasses.magazine = 0;
                tacticalGlasses.pellets = 0;
                tacticalGlasses.energy = 0f;
                tacticalGlasses.impulse = 0f;
                tacticalGlasses.flash = 0f;
                tacticalGlasses.hull = false;
                tacticalGlasses.noChamber = true;
                tacticalGlasses.melee = true; // Prevents "0/0 EMPTY · HOLD R TO RELOAD" gun ammo HUD!
                tacticalGlasses.twoHanded = false;
                tacticalGlasses.use = Gun.ItemUse.None;
                tacticalGlasses.hold = new Vector3(0.08f, -0.10f, 0.38f);
                tacticalGlasses.holdType = Gun.HoldType.Melee;
                tacticalGlasses.report = -1;
                tacticalGlasses.icon = ChigurhIcons.CreateGlassesIcon();
                tacticalGlasses.model = ChigurhModels.BuildTacticalGlassesModel(__result.modelMaterial);

                // 5. Tactical Splint (SAM-style orthopedic splint — lets you partially use broken limbs!)
                var tacticalSplint = CloneWeapon(basePistol);
                tacticalSplint.name = "Tactical Splint";
                tacticalSplint.category = "Medical";
                tacticalSplint.automatic = false;
                tacticalSplint.interval = 0.45f;
                tacticalSplint.magazine = 0;
                tacticalSplint.pellets = 0;
                tacticalSplint.energy = 0f;
                tacticalSplint.impulse = 0f;
                tacticalSplint.flash = 0f;
                tacticalSplint.hull = false;
                tacticalSplint.noChamber = true;
                tacticalSplint.melee = true; // Prevents "0/0 EMPTY · HOLD R TO RELOAD" gun ammo HUD!
                tacticalSplint.twoHanded = false;
                tacticalSplint.use = Gun.ItemUse.None;
                tacticalSplint.hold = new Vector3(0.10f, -0.14f, 0.36f);
                tacticalSplint.holdType = Gun.HoldType.Melee;
                tacticalSplint.report = -1;
                tacticalSplint.icon = ChigurhIcons.CreateSplintIcon();
                tacticalSplint.model = ChigurhModels.BuildTacticalSplintModel(__result.modelMaterial);

                // Append at deterministic indices (159, 160, 161, 162, 163) — does NOT replace ANY existing item!
                var newArr = new Il2CppReferenceArray<Gun.Weapon>(baseCount + 5);
                for (int i = 0; i < baseCount; i++) newArr[i] = orig[i];
                ShotgunIndex = baseCount;
                AirBoltIndex = baseCount + 1;
                HeadsetIndex = baseCount + 2;
                GlassesIndex = baseCount + 3;
                SplintIndex = baseCount + 4;
                newArr[ShotgunIndex] = chigurhShotgun;
                newArr[AirBoltIndex] = airBolt;
                newArr[HeadsetIndex] = activeHeadset;
                newArr[GlassesIndex] = tacticalGlasses;
                newArr[SplintIndex] = tacticalSplint;
                __result.weapons = newArr;

                LogSource.LogInfo($"Injected Chigurh weapons [{ShotgunIndex}], [{AirBoltIndex}] + Headset [{HeadsetIndex}] + Glasses [{GlassesIndex}] + Tactical Splint [{SplintIndex}] (original {baseCount} items intact).");
            }
            catch (Exception ex)
            {
                LogSource.LogError($"Failed to inject Chigurh weapons: {ex}");
            }
        }

        private static Gun.Weapon CloneWeapon(Gun.Weapon src)
        {
            var dst = new Gun.Weapon();
            if (src == null) return dst;
            dst.name = src.name;
            dst.noChamber = src.noChamber;
            dst.energy = src.energy;
            dst.pellets = src.pellets;
            dst.spread = src.spread;
            dst.caliber = src.caliber;
            dst.muzzleSpeed = src.muzzleSpeed;
            dst.expanding = src.expanding;
            dst.automatic = src.automatic;
            dst.interval = src.interval;
            dst.scopeFieldOfView = src.scopeFieldOfView;
            dst.impulse = src.impulse;
            dst.kick = src.kick;
            dst.magazine = src.magazine;
            dst.reloadSeconds = src.reloadSeconds;
            dst.hold = src.hold;
            dst.casing = src.casing;
            dst.casingMaterial = src.casingMaterial;
            dst.hull = src.hull;
            dst.ejectDelay = src.ejectDelay;
            dst.flash = src.flash;
            dst.melee = src.melee;
            dst.stabOnly = src.stabOnly;
            dst.twoHanded = src.twoHanded;
            dst.category = src.category;
            dst.gravity = src.gravity;
            dst.use = src.use;
            dst.shell = src.shell;
            dst.holdType = src.holdType;
            dst.adsFieldOfView = src.adsFieldOfView;
            dst.adsSeconds = src.adsSeconds;
            dst.eyeRelief = src.eyeRelief;
            dst.sightOffset = src.sightOffset;
            dst.sightTip = src.sightTip;
            dst.sway = src.sway;
            dst.recoil = src.recoil;
            dst.inertia = src.inertia;
            dst.recovery = src.recovery;
            dst.heft = src.heft;
            dst.shake = src.shake;
            dst.report = src.report;
            dst.reach = src.reach;
            return dst;
        }
    }

    /// <summary>
    /// Tracks ONLY the TRUE local player's Gun & Inventory (via Gun.Local — NEVER overwritten by remote players in Multiplayer!).
    /// </summary>
    [HarmonyPatch(typeof(Gun), nameof(Gun.Update))]
    public static class GunUpdateCachePatch
    {
        public static void Postfix(Gun __instance)
        {
            if (__instance == null) return;
            var localGun = Gun.Local;
            if (localGun != null && __instance == localGun)
            {
                PenetrationSystem.LocalGun = localGun;
                var localInv = localGun.UseInventory ?? localGun.GetComponentInParent<Inventory>() ?? localGun.transform.root.GetComponentInChildren<Inventory>();
                if (localInv != null) PenetrationSystem.LocalInventory = localInv;
                TacticalGear.UpdateInput();
                MedicalFixes.UpdateInput();
            }
        }
    }

    /// <summary>
    /// Tracks self-directed shots (TurnGun / U key) so suicide bullets pass through the shooter's head
    /// and exit the far side to wound/kill anyone standing behind!
    /// </summary>
    [HarmonyPatch(typeof(Gun), nameof(Gun.SelfShot))]
    public static class GunSelfShotTrackPatch
    {
        public static void Postfix(Ray __result)
        {
            PenetrationSystem.LastSelfShotTime = Time.time;
            PenetrationSystem.LastSelfShotRay = __result;
        }
    }

    /// <summary>
    /// Plays our movie-accurate 3D audio when REMOTE friends shoot Chigurh weapons in Multiplayer!
    /// Strictly skips __instance.IsOwner so the local shooter/Host NEVER hears a doubled gunshot!
    /// </summary>
    [HarmonyPatch(typeof(Nockbone.Net.NetPlayer), nameof(Nockbone.Net.NetPlayer.ShowShot))]
    public static class NetPlayerShowShotPatch
    {
        public static void Postfix(Nockbone.Net.NetPlayer __instance, Vector3 origin, Vector3 direction, byte weapon)
        {
            if (__instance != null && __instance.IsOwner) return;
            if (weapon == ShotgunIndex || weapon == AirBoltIndex)
                ChigurhAudio.PlayShot3D(weapon, origin, TacticalGear.HeadsetWorn ? 0.34f : 0.92f);
        }
    }

    /// <summary>
    /// Replaces the gunshot AudioClip[] cleanly inside Nockbone's own audio system.
    /// </summary>
    [HarmonyPatch(typeof(Sounds), nameof(Sounds.Shot))]
    public static class SoundsShotPatch
    {
        public static bool Prefix(int weapon, ref Il2CppReferenceArray<AudioClip> __result)
        {
            if (weapon == ShotgunIndex)
            {
                __result = ChigurhAudio.SuppressedShotgunClips;
                return false;
            }
            if (weapon == AirBoltIndex)
            {
                __result = ChigurhAudio.CaptiveBoltClips;
                return false;
            }
            return true;
        }
    }

    /// <summary>
    /// Prefix: Enforces ~1.0-1.2m muzzle reach (1.85m from camera eye) for Anton Chigurh's Captive Bolt Air Tank Stunner,
    /// using the exact shooter's `self` body + SphereCast tolerance so Pips, friends & door locks NEVER miss!
    /// Postfix: Runs multi-layer wall, ceiling/floor & door bullet penetration + Air Tank hit guarantee + Suicide through-shot.
    /// </summary>
    [HarmonyPatch(typeof(Gun), nameof(Gun.FireBullet))]
    public static class GunFireBulletRangeAndRayPatch
    {
        public static bool Prefix(Gun __instance, Ray ray, bool fragment, Nockbone.Medical.MedicalBody self, Gun.Weapon round, out int __state)
        {
            __state = -1;

            if (!fragment && !PenetrationSystem.InPenetration)
            {
                PenetrationSystem.LastShotOrigin = ray.origin;
                PenetrationSystem.LastShotDir = ray.direction;
                PenetrationSystem.LastShotTime = Time.time;
            }

            if (!fragment && round != null && round.name == "Chigurh Air Tank Stunner")
            {
                // Captive bolt rod reaches ~1.0-1.2m from the nozzle (= 1.85m from camera eye origin)!
                Transform selfRoot = self != null ? self.transform.root
                    : (__instance != null && __instance.Own != null ? __instance.Own.transform.root : null);
                Transform camRoot = __instance != null ? __instance.transform.root : null;

                var hits = Physics.RaycastAll(ray, 1.85f, ~0, QueryTriggerInteraction.Ignore);
                RaycastHit bestHit = default;
                float bestDist = float.MaxValue;
                bool foundValid = false;

                if (hits != null)
                {
                    for (int i = 0; i < hits.Length; i++)
                    {
                        var h = hits[i];
                        if (h.collider == null || h.collider.name.StartsWith("Destr_")) continue;
                        Transform hitRoot = h.collider.transform.root;
                        if (selfRoot != null && hitRoot == selfRoot) continue;
                        if (camRoot != null && hitRoot == camRoot && h.collider.GetComponentInParent<Nockbone.Medical.MedicalBody>() == null) continue;
                        if (h.collider.GetComponent<CharacterController>() != null) continue;
                        if (h.distance < bestDist)
                        {
                            bestDist = h.distance;
                            bestHit = h;
                            foundValid = true;
                        }
                    }
                }

                // Small 6cm radius SphereCast fallback for Pip/Player heads & door latches at point-blank!
                if (!foundValid)
                {
                    var sHits = Physics.SphereCastAll(ray, 0.06f, 1.85f, ~0, QueryTriggerInteraction.Ignore);
                    if (sHits != null)
                    {
                        for (int i = 0; i < sHits.Length; i++)
                        {
                            var h = sHits[i];
                            if (h.collider == null || h.collider.name.StartsWith("Destr_")) continue;
                            Transform hitRoot = h.collider.transform.root;
                            if (selfRoot != null && hitRoot == selfRoot) continue;
                            if (camRoot != null && hitRoot == camRoot && h.collider.GetComponentInParent<Nockbone.Medical.MedicalBody>() == null) continue;
                            if (h.collider.GetComponent<CharacterController>() != null) continue;
                            if (h.collider.GetComponentInParent<Nockbone.Medical.MedicalBody>() != null || Nockbone.World.Door.Of(h.collider) != null)
                            {
                                bestHit = h;
                                foundValid = true;
                                break;
                            }
                        }
                    }
                }

                if (!foundValid) return false;

                // Record pre-shot HitCount if aiming at a MedicalBody so Postfix guarantees hit registration!
                var targetBody = bestHit.collider != null ? bestHit.collider.GetComponentInParent<Nockbone.Medical.MedicalBody>() : null;
                if (targetBody != null && targetBody.Injuries != null)
                    __state = targetBody.Injuries.HitCount;

                return true;
            }
            return true;
        }

        public static void Postfix(
            Gun __instance,
            Ray ray,
            float energy,
            float impulse,
            bool pellet,
            Nockbone.Medical.MedicalBody shooter,
            bool mine,
            bool fragment,
            Nockbone.Medical.MedicalBody self,
            Gun.Weapon round,
            int __state)
        {
            PenetrationSystem.OnFireBullet(__instance, ray, energy, impulse, pellet, shooter, mine, fragment, self, round, __state);
        }
    }

    /// <summary>
    /// Lowers gunshot loudness for our suppressed weapons.
    /// </summary>
    [HarmonyPatch(typeof(Gun), nameof(Gun.ShotLoudness))]
    public static class GunLoudnessPatch
    {
        public static void Postfix(int weapon, ref float __result)
        {
            if (weapon == ShotgunIndex) __result *= 0.22f;
            else if (weapon == AirBoltIndex) __result *= 0.16f;
        }
    }

    public static void ParentLastBulletHole(RaycastHit hit)
    {
        try
        {
            var holes = BulletHoles.holes;
            if (holes == null || holes.Length == 0) return;
            int idx = (BulletHoles.next - 1 + holes.Length) % holes.Length;
            Transform hole = holes[idx];
            if (hole == null) return;

            var col = hit.collider;
            bool shouldParent = false;
            if (col != null)
            {
                if (Nockbone.World.Door.Of(col) != null ||
                    hit.rigidbody != null ||
                    col.GetComponentInParent<Rigidbody>() != null ||
                    col.GetComponentInParent<Nockbone.World.AutoDoor>() != null)
                {
                    shouldParent = true;
                }
                else
                {
                    string n = ((col.name ?? "") + " " + (col.transform.parent != null ? col.transform.parent.name : "")).ToLowerInvariant();
                    if (n.Contains("door") || n.Contains("leaf") || n.Contains("gate") || n.Contains("lift") ||
                        n.Contains("elevator") || n.Contains("kart") || n.Contains("car") || n.Contains("train") ||
                        n.Contains("glass") || n.Contains("cell"))
                    {
                        shouldParent = true;
                    }
                }
            }

            if (shouldParent)
            {
                hole.SetParent(col.transform, true);
            }
            else if (BulletHoles.root != null && hole.parent != BulletHoles.root)
            {
                hole.SetParent(BulletHoles.root, true);
            }
        }
        catch { }
    }

    /// <summary>
    /// Parents bullet holes on moving props (non-doors, since doors have real 3D see-through holes) so they never float in mid-air.
    /// </summary>
    [HarmonyPatch(typeof(BulletHoles), nameof(BulletHoles.Add))]
    public static class BulletHolesPatch
    {
        public static void Postfix(RaycastHit hit, Surface kind, float energy)
        {
            if (hit.collider != null && Nockbone.World.Door.Of(hit.collider) == null)
                ParentLastBulletHole(hit);
        }
    }

    /// <summary>
    /// Enables F8 toggle and Shift+Order for commanding a whole group of Pips at once!
    /// </summary>
    [HarmonyPatch(typeof(Nockbone.UI.OrderMenu), nameof(Nockbone.UI.OrderMenu.Update))]
    public static class OrderMenuUpdatePatch
    {
        public static void Postfix(Nockbone.UI.OrderMenu __instance)
        {
            GroupOrders.UpdateHotkey(__instance);
        }
    }

    [HarmonyPatch(typeof(Nockbone.UI.OrderMenu), nameof(Nockbone.UI.OrderMenu.Give))]
    public static class OrderMenuGivePatch
    {
        public static void Postfix(Nockbone.UI.OrderMenu __instance, Nockbone.Ragdoll.PipOrder order, Vector3 point, Nockbone.Medical.MedicalBody target)
        {
            GroupOrders.OnOrderGiven(__instance, order, point, target);
        }
    }
}
