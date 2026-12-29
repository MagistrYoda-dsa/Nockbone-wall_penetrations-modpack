using System;
using System.Collections.Generic;
using Nockbone.Medical;
using Nockbone.Player;
using Nockbone.Ragdoll;
using Nockbone.World;
using UnityEngine;

namespace NockboneChigurhMod;

/// <summary>
/// Universal, high-FPS multi-map wall, floor, cabinet & oblique-door bullet penetration on Gun.FireBullet Postfix!
/// - Works across ALL 12 Nockbone maps (TheBlock, Facility, Tower, Subway, Factory, Frogger, Backroads,
///   MovingTrain, LostInSpace, Frontline, Prison, DesertFacility) — supports BoxCollider AND non-convex MeshCollider!
/// - Interior room walls on ALL maps are cleanly penetrable by Assault Rifles (AK, M4A1, M16A4, SKS, M14, Minigun),
///   while solid exterior brick facades (TheBlock) and heavy concrete perimeter/tunnel walls require Tank HMG / Barrett M82!
/// - Rapid-fire frame budget & throttled network sync keep FPS butter-smooth even during 50-RPS Minigun bursts!
/// </summary>
public static class PenetrationSystem
{
    public static Gun LocalGun;
    public static Inventory LocalInventory;
    public static int PenDepth;
    public static bool InPenetration => PenDepth > 0;
    public static Vector3 LastShotOrigin;
    public static Vector3 LastShotDir;
    public static float LastShotTime;
    public static float LastSelfShotTime = -10f;
    public static Ray LastSelfShotRay;

    // Rapid-fire anti-lag budgets
    private static int _lastPenFrame = -1;
    private static int _pensThisFrame;
    private static float _lastPrimaryPenTime = -10f;
    private static float _lastNetSyncTime = -10f;

    private static readonly Dictionary<int, Bounds> _buildingPerimeterCache = new();

    public static Inventory GetLocalInventory()
    {
        try
        {
            var lg = Gun.Local ?? LocalGun;
            if (lg != null)
            {
                var inv = lg.UseInventory ?? lg.GetComponentInParent<Inventory>() ?? lg.transform.root.GetComponentInChildren<Inventory>();
                if (inv != null) { LocalInventory = inv; return inv; }
            }
        }
        catch { }
        return LocalInventory;
    }

    public static void OnFireBullet(
        Gun gun,
        Ray ray,
        float energy,
        float impulse,
        bool pellet,
        MedicalBody shooter,
        bool mine,
        bool fragment,
        MedicalBody self,
        Gun.Weapon round,
        int preAirHitCount = -1)
    {
        if (fragment || gun == null) return;

        // Per-frame & rapid-fire depth budgets so 50-RPS Minigun / 9-pellet shotguns stay silky smooth!
        int frame = Time.frameCount;
        if (frame != _lastPenFrame)
        {
            _lastPenFrame = frame;
            _pensThisFrame = 0;
        }

        float now = Time.time;
        bool isRapidBurst = (now - _lastPrimaryPenTime < 0.055f) || pellet;
        // Always allow at least depth 2 (double-layer exterior brick & metal cabin walls!), 3 on normal single/burst shots!
        int maxDepth = isRapidBurst ? 2 : 3;
        if (PenDepth >= maxDepth) return;
        // Apply per-frame budget ONLY to new primary shots (never abort a bullet mid-way through a 2-layer wall!)
        if (PenDepth == 0 && _pensThisFrame >= (pellet ? 6 : 4)) return;

        Vector3 dir = ray.direction.normalized;
        if (dir.sqrMagnitude < 0.001f) return;

        int heldIdx = -1;
        Gun.Weapon activeWeapon = round;
        try
        {
            var localInv = GetLocalInventory();
            if (localInv != null)
            {
                heldIdx = localInv.HeldItem;
                if (activeWeapon == null)
                {
                    var ws = WeaponSet.Instance;
                    if (ws != null && ws.weapons != null && heldIdx >= 0 && heldIdx < ws.weapons.Length)
                        activeWeapon = ws.weapons[heldIdx];
                }
            }
            if (activeWeapon == null) activeWeapon = gun.Current;
        }
        catch { }

        bool isAirBolt = (activeWeapon != null && activeWeapon.name == "Chigurh Air Tank Stunner") || (round == null && heldIdx == Plugin.AirBoltIndex);

        int mask = gun.hitMask.value != 0 ? gun.hitMask.value : ~4;
        MedicalBody ownBody = shooter ?? gun.Own;
        Transform selfRoot = self != null ? self.transform.root : (ownBody != null ? ownBody.transform.root : null);

        // === SUICIDE THROUGH-SHOT: bullet fired at own head (TurnGun / U) exits the far side and can wound/kill anyone behind! ===
        bool isSelfShot = PenDepth == 0 && !isAirBolt &&
            (gun.selfTurned || (now - LastSelfShotTime < 0.08f) || (self == null && ownBody != null));
        if (isSelfShot && ownBody != null)
        {
            FireSuicideExitBullet(gun, ray, dir, energy, impulse, pellet, ownBody, mine, activeWeapon, mask);
            return;
        }

        float maxCheck = isAirBolt ? 1.85f : 180f;

        var allHits = Physics.RaycastAll(ray, maxCheck, mask, QueryTriggerInteraction.Ignore);
        RaycastHit hit = default;
        float bestDist = float.MaxValue;
        bool found = false;
        if (allHits != null)
        {
            for (int i = 0; i < allHits.Length; i++)
            {
                var h = allHits[i];
                if (h.collider == null || h.collider.name.StartsWith("Destr_")) continue;
                if (selfRoot != null && h.collider.transform.root == selfRoot) continue;
                if (h.collider.GetComponent<CharacterController>() != null) continue;
                if (h.distance < bestDist)
                {
                    bestDist = h.distance;
                    hit = h;
                    found = true;
                }
            }
        }

        // Point-blank SphereCast fallback for Chigurh Air Tank Stunner so Pips/friends & door locks NEVER miss!
        if (!found && isAirBolt)
        {
            var sHits = Physics.SphereCastAll(ray, 0.06f, maxCheck, mask, QueryTriggerInteraction.Ignore);
            if (sHits != null)
            {
                for (int i = 0; i < sHits.Length; i++)
                {
                    var h = sHits[i];
                    if (h.collider == null || h.collider.name.StartsWith("Destr_")) continue;
                    if (selfRoot != null && h.collider.transform.root == selfRoot) continue;
                    if (h.collider.GetComponent<CharacterController>() != null) continue;
                    if (h.collider.GetComponentInParent<MedicalBody>() != null || Door.Of(h.collider) != null)
                    {
                        hit = h;
                        bestDist = h.distance;
                        found = true;
                        break;
                    }
                }
            }
        }

        if (!found || hit.collider == null) return;

        var col = hit.collider;
        var hitBody = col.GetComponentInParent<MedicalBody>();

        if (isAirBolt)
        {
            if (hitBody != null && hitBody != ownBody)
            {
                int hitsAfter = hitBody.Injuries != null ? hitBody.Injuries.HitCount : preAirHitCount;
                if (preAirHitCount >= 0 && hitsAfter <= preAirHitCount)
                {
                    var hb = col.GetComponent<BodyPartHitbox>() ?? col.GetComponentInParent<BodyPartHitbox>();
                    int partIdx = hb != null ? hb.part : 2; // Default head/chest punch
                    hitBody.ApplyGunshot(partIdx, hit.point, dir, 960f, hit.transform, false, 320f);
                    hitBody.Credit(ownBody, "Chigurh Air Tank Stunner");
                    if (hit.rigidbody != null)
                        hit.rigidbody.AddForceAtPosition(dir * 18f, hit.point, ForceMode.Impulse);
                    SyncNetworkHits(now);
                    Plugin.LogSource?.LogInfo($"[Chigurh] Captive bolt guaranteed hit on {hitBody.name} (part={partIdx}, d={bestDist:F2}m)!");
                }
                return;
            }

            var boltDoor = Door.Of(col);
            if (boltDoor != null && bestDist <= 1.90f)
            {
                boltDoor.Locked = false;
                boltDoor.Set(true);
                Plugin.LogSource?.LogInfo("[Chigurh] Captive bolt blew door lock open!");
            }
            return;
        }

        if (hitBody != null) return;

        var door = Door.Of(col);

        float rawEnergy = energy > 0.05f ? energy : (activeWeapon != null && activeWeapon.energy > 0.05f ? activeWeapon.energy : 0.6f);
        float normEnergy = rawEnergy > 25f ? rawEnergy / 1000f : rawEnergy;
        if (normEnergy <= 0.10f) return;

        Surface surface = Surfaces.Of(col);
        bool isDoor = door != null;
        string colLow = (col.name ?? "").ToLowerInvariant();
        bool isSolidGround = colLow.Contains("ground") || colLow.Contains("terrain") || colLow.Contains("road") ||
                             colLow.Contains("street") || colLow.Contains("sidewalk") || colLow.Contains("foundation") ||
                             colLow.Contains("curb") || colLow.Contains("lot") || colLow.Contains("map boundary");
        if (isSolidGround) return;

        bool isFloorCeiling = colLow.Contains("floor") || colLow.Contains("ceiling") || colLow.Contains("carpet") ||
                              colLow.Contains("terrazzo") || colLow.Contains("slab") || colLow.Contains("deck");
        bool isFurnitureLayer = colLow.Contains("cabinet") || colLow.Contains("counter") || colLow.Contains("dresser") ||
                                colLow.Contains("table") || colLow.Contains("chair") || colLow.Contains("sofa") ||
                                colLow.Contains("shelf") || colLow.Contains("bench") || colLow.Contains("fridge") ||
                                colLow.Contains("partition") || colLow.Contains("stall") || colLow.Contains("fence") ||
                                colLow.Contains("crate") || colLow.Contains("wardrobe") || colLow.Contains("desk") ||
                                colLow.Contains("bed") || colLow.Contains("booth") || colLow.Contains("board") ||
                                colLow.Contains("chain link") || colLow.Contains("cage");

        // Measure exact barrier thickness along the bullet path (supports steep oblique/edge-on doors, cabinets, ceilings/floors, and non-convex MeshColliders!)
        float maxThick = isDoor ? 1.45f : (isFurnitureLayer ? 1.15f : (isFloorCeiling ? 0.95f : 0.85f));
        if (!TryMeasureThickness(col, hit.point, dir, maxThick, out Vector3 exitPoint, out RaycastHit exitHit, out bool hasExitHit, out float thickness))
            return;

        Bounds colBounds = col.bounds;
        float geomThick = isFloorCeiling ? colBounds.size.y : MathF.Min(colBounds.size.x, colBounds.size.z);
        if (geomThick <= 0.001f) geomThick = thickness;

        bool isExteriorWall = !isDoor && !isFurnitureLayer && !isFloorCeiling && IsExteriorMasonryWall(col, hit.point, dir, geomThick);
        bool isDoubleSkinExterior = isExteriorWall && HasTouchingParallelWallSkin(col);

        // Pistols (0.50), SMGs (0.55-0.61), and Shotguns (0.35-0.42) stop cleanly on double-skinned exterior walls;
        // Rifles (Draco 0.90, AK 1.00, SKS 1.00, M4A1 1.44, M16A4 1.47, M14 2.39, Barrett 8.01) & Machine Guns (Minigun 2.39, HMG 8.85) pierce BOTH skins!
        if (isDoubleSkinExterior && PenDepth == 0 && normEnergy < 0.82f)
            return;

        GetMaterialProfile(col, surface, isDoor, isFurnitureLayer, isFloorCeiling, isExteriorWall, isDoubleSkinExterior, geomThick, out float entryCost, out float perMeterCost, out float damageMultiplier, out float deflection);

        // Hollow wooden doors, cabinets, wooden-joist ceilings/floors, and walls cap diagonal path thickness
        // so oblique Rifle shots NEVER get blocked by 1/cos(angle) blow-up!
        float effThick = isDoor ? Math.Min(thickness, 0.16f)
                       : isFurnitureLayer ? Math.Min(thickness, 0.18f)
                       : isFloorCeiling ? Math.Min(thickness, 0.22f)
                       : isExteriorWall ? Math.Min(thickness, Math.Max(0.11f, geomThick) * 1.35f)
                       : Math.Min(thickness, Math.Max(0.08f, geomThick) * 1.40f);

        // Do NOT penalize high-caliber anti-materiel rounds (.50 BMG Tank HMG / Barrett) for larger bullet diameter!
        float energyLost = entryCost + effThick * perMeterCost;
        float afterCost = normEnergy - energyLost;

        if (afterCost <= 0.05f) return;

        float nextNormEnergy = Math.Min(afterCost, normEnergy * damageMultiplier);
        if (nextNormEnergy <= 0.05f) return;

        float retainRatio = Math.Clamp(nextNormEnergy / Math.Max(0.01f, normEnergy), 0.14f, 0.90f);

        Vector3 exitDir = deflection > 0.0005f
            ? (dir + UnityEngine.Random.insideUnitSphere * deflection).normalized
            : dir;

        // Doors need ~3.5cm clearance (door flexes on impact); walls use 4mm so flush kitchen cabinets 1cm behind are NEVER skipped!
        Vector3 exitStart = exitPoint + exitDir * (isDoor ? 0.035f : 0.004f);

        if (PenDepth == 0)
        {
            _lastPrimaryPenTime = now;
            _pensThisFrame++;
        }
        PenDepth++;
        try
        {
            // 1. Spawn EXIT bullet hole on the far side of ceilings/floors, cabinets, furniture & walls!
            // On ceilings/floors, lift slightly along exit normal (+8mm) so upper carpets/rugs NEVER hide the exit hole!
            if (!isDoor && surface != Surface.Dirt && (isFloorCeiling || !isRapidBurst || _pensThisFrame <= 2))
            {
                float holeEnergy = Math.Max(0.42f, nextNormEnergy);
                if (hasExitHit)
                {
                    RaycastHit placedHit = exitHit;
                    if (isFloorCeiling) placedHit.point = exitHit.point + exitHit.normal * (exitHit.normal.y > 0f ? 0.017f : 0.023f);
                    try { BulletHoles.Add(placedHit, surface, holeEnergy); Plugin.ParentLastBulletHole(placedHit); } catch { }
                }
                else if (col.Raycast(new Ray(exitPoint + exitDir * 0.18f, -exitDir), out RaycastHit fbHit, 0.50f))
                {
                    if (isFloorCeiling) fbHit.point = fbHit.point + fbHit.normal * (fbHit.normal.y > 0f ? 0.017f : 0.023f);
                    try { BulletHoles.Add(fbHit, surface, holeEnergy); Plugin.ParentLastBulletHole(fbHit); } catch { }
                }
            }

            // 1b. Handle flush/overlapping kitchen cabinets or counters embedded into the wall exit face!
            if (!isRapidBurst)
            {
                try
                {
                    var overlaps = Physics.OverlapSphere(exitStart + exitDir * 0.015f, 0.025f, mask, QueryTriggerInteraction.Ignore);
                    if (overlaps != null && overlaps.Length > 0)
                    {
                        for (int oi = 0; oi < overlaps.Length; oi++)
                        {
                            var ov = overlaps[oi];
                            if (ov == null || ov == col || ov.name.StartsWith("Destr_")) continue;
                            if (ov.GetComponentInParent<MedicalBody>() != null || ov.GetComponentInParent<CharacterController>() != null) continue;
                            if (selfRoot != null && ov.transform.root == selfRoot) continue;
                            if (Door.Of(ov) != null) continue;

                            if (ov.Raycast(new Ray(exitStart + exitDir * 1.15f, -exitDir), out RaycastHit ovExit, 1.14f))
                            {
                                Surface ovSurf = Surfaces.Of(ov);
                                if (ovSurf != Surface.Dirt)
                                {
                                    try { BulletHoles.Add(ovExit, ovSurf, Math.Max(0.36f, nextNormEnergy)); Plugin.ParentLastBulletHole(ovExit); } catch { }
                                }
                                float ovDepth = Vector3.Distance(exitStart, ovExit.point);
                                if (ovDepth > 0.01f && ovDepth < 1.10f)
                                {
                                    exitStart = ovExit.point + exitDir * 0.005f;
                                    col = ov;
                                    break;
                                }
                            }
                        }
                    }
                }
                catch { }
            }

            // 2. Raycast behind the penetrated door/wall/cabinet
            bool hitBehind = TryRaycastBehind(exitStart, exitDir, 120f, mask, col, selfRoot, out RaycastHit behindHit);
            float tracerLen = hitBehind ? behindHit.distance : 26f;

            if (!isRapidBurst || _pensThisFrame <= 2)
                try { ShotTracers.Fly(exitStart, exitDir, tracerLen); } catch { }

            // 3. Fire the weakened penetrated bullet via native FireBullet
            float fireImpulse = (impulse > 0.1f ? impulse : (activeWeapon != null ? activeWeapon.impulse : 6f)) * retainRatio;

            MedicalBody victimBody = null;
            BodyPartHitbox victimHb = null;
            int hitsBefore = 0;
            if (hitBehind && behindHit.collider != null)
            {
                victimHb = behindHit.collider.GetComponent<BodyPartHitbox>() ?? behindHit.collider.GetComponentInParent<BodyPartHitbox>();
                victimBody = victimHb != null ? victimHb.Body : behindHit.collider.GetComponentInParent<MedicalBody>();
                if (victimBody != null && victimBody.Injuries != null)
                    hitsBefore = victimBody.Injuries.HitCount;
            }

            // Temporarily disable the exited barrier collider during the penetrated FireBullet raycast so
            // flexing doors or tight exit offsets can NEVER accidentally re-hit the same barrier!
            bool colWasEnabled = col != null && col.enabled;
            try
            {
                if (colWasEnabled) col.enabled = false;
                gun.FireBullet(new Ray(exitStart, exitDir), nextNormEnergy, fireImpulse, pellet, ownBody, mine, false, self ?? ownBody, activeWeapon);
            }
            finally
            {
                if (colWasEnabled && col != null) col.enabled = true;
            }

            // Guarantee Pip hit registration behind pierced barriers!
            if (victimBody != null)
            {
                int hitsAfter = victimBody.Injuries != null ? victimBody.Injuries.HitCount : hitsBefore;
                if (hitsAfter <= hitsBefore)
                {
                    int partIdx = victimHb != null ? victimHb.part : 1;
                    float speed = activeWeapon != null && activeWeapon.muzzleSpeed > 50f ? activeWeapon.muzzleSpeed * retainRatio : 380f;
                    float joules = nextNormEnergy * 1200f;
                    victimBody.ApplyGunshot(partIdx, behindHit.point, exitDir, joules, behindHit.transform, false, speed);
                    victimBody.Credit(ownBody, activeWeapon != null ? activeWeapon.name : "Прострел");
                }
                if (behindHit.rigidbody != null)
                    behindHit.rigidbody.AddForceAtPosition(exitDir * fireImpulse * 2.2f, behindHit.point, ForceMode.Impulse);

                // ONLY sync network hits when a Pip/Player was ACTUALLY hit (throttled to prevent Minigun RPC floods!)
                SyncNetworkHits(now);
            }
            else if (!isRapidBurst && hitBehind && behindHit.collider != null && Door.Of(behindHit.collider) == null && Surfaces.Of(behindHit.collider) != Surface.Dirt)
            {
                try
                {
                    BulletHoles.Add(behindHit, Surfaces.Of(behindHit.collider), Math.Max(0.32f, nextNormEnergy));
                    Plugin.ParentLastBulletHole(behindHit);
                }
                catch { }
            }
        }
        catch (Exception ex)
        {
            Plugin.LogSource?.LogWarning($"[Penetration] Error: {ex.Message}");
        }
        finally
        {
            PenDepth--;
        }
    }

    private static void SyncNetworkHits(float now)
    {
        if (now - _lastNetSyncTime < 0.08f) return;
        _lastNetSyncTime = now;
        try
        {
            var net = Inventory.Net;
            if (net != null && net.IsOwner)
            {
                net.SendHits();
                net.ShareHits();
            }
        }
        catch { }
    }

    /// <summary>
    /// Suicide through-shot: when shooting yourself in the head (TurnGun / U), the round exits the opposite side
    /// of your skull (~26cm behind impact) and flies onward to wound/kill anyone behind you or punch a hole in the wall behind!
    /// </summary>
    private static void FireSuicideExitBullet(
        Gun gun,
        Ray ray,
        Vector3 dir,
        float energy,
        float impulse,
        bool pellet,
        MedicalBody ownBody,
        bool mine,
        Gun.Weapon activeWeapon,
        int mask)
    {
        float rawEnergy = energy > 0.05f ? energy : (activeWeapon != null && activeWeapon.energy > 0.05f ? activeWeapon.energy : 0.55f);
        float normEnergy = rawEnergy > 25f ? rawEnergy / 1000f : rawEnergy;
        float exitEnergy = normEnergy * 0.74f;
        if (exitEnergy <= 0.08f) return;

        Transform selfRoot = ownBody.transform.root;
        Vector3 exitStart = ray.origin + dir * 0.36f;

        // If ray hits our own head/body collider, start cleanly 24cm past the entry point so it clears the back of our skull!
        var selfHits = Physics.RaycastAll(ray, 0.85f, mask, QueryTriggerInteraction.Ignore);
        if (selfHits != null)
        {
            float furthestSelf = -1f;
            for (int i = 0; i < selfHits.Length; i++)
            {
                var h = selfHits[i];
                if (h.collider == null) continue;
                if (h.collider.transform.root == selfRoot && h.distance > furthestSelf)
                {
                    furthestSelf = h.distance;
                    exitStart = h.point + dir * 0.24f;
                }
            }
        }

        PenDepth++;
        try
        {
            bool hitBehind = TryRaycastBehind(exitStart, dir, 90f, mask, null, selfRoot, out RaycastHit behindHit);
            float tracerLen = hitBehind ? behindHit.distance : 24f;
            try { ShotTracers.Fly(exitStart, dir, tracerLen); } catch { }

            float exitImpulse = (impulse > 0.1f ? impulse : (activeWeapon != null ? activeWeapon.impulse : 6f)) * 0.72f;

            MedicalBody victimBody = null;
            BodyPartHitbox victimHb = null;
            int hitsBefore = 0;
            if (hitBehind && behindHit.collider != null)
            {
                victimHb = behindHit.collider.GetComponent<BodyPartHitbox>() ?? behindHit.collider.GetComponentInParent<BodyPartHitbox>();
                victimBody = victimHb != null ? victimHb.Body : behindHit.collider.GetComponentInParent<MedicalBody>();
                if (victimBody != null && victimBody != ownBody && victimBody.Injuries != null)
                    hitsBefore = victimBody.Injuries.HitCount;
                else
                    victimBody = null;
            }

            // Fire live exit bullet with self = ownBody so it skips our own body and hits anything/anyone behind!
            gun.FireBullet(new Ray(exitStart, dir), exitEnergy, exitImpulse, pellet, ownBody, mine, false, ownBody, activeWeapon);

            if (victimBody != null)
            {
                int hitsAfter = victimBody.Injuries != null ? victimBody.Injuries.HitCount : hitsBefore;
                if (hitsAfter <= hitsBefore)
                {
                    int partIdx = victimHb != null ? victimHb.part : 2;
                    float speed = activeWeapon != null && activeWeapon.muzzleSpeed > 50f ? activeWeapon.muzzleSpeed * 0.72f : 340f;
                    victimBody.ApplyGunshot(partIdx, behindHit.point, dir, exitEnergy * 1200f, behindHit.transform, false, speed);
                    victimBody.Credit(ownBody, activeWeapon != null ? activeWeapon.name : "Сквозной выстрел");
                }
                if (behindHit.rigidbody != null)
                    behindHit.rigidbody.AddForceAtPosition(dir * exitImpulse * 2.2f, behindHit.point, ForceMode.Impulse);
                SyncNetworkHits(Time.time);
                Plugin.LogSource?.LogInfo($"[Penetration] Suicide through-shot hit {victimBody.name} behind shooter!");
            }
            else if (hitBehind && behindHit.collider != null && Door.Of(behindHit.collider) == null && Surfaces.Of(behindHit.collider) != Surface.Dirt)
            {
                try
                {
                    BulletHoles.Add(behindHit, Surfaces.Of(behindHit.collider), Math.Max(0.32f, exitEnergy));
                    Plugin.ParentLastBulletHole(behindHit);
                }
                catch { }
            }
        }
        catch (Exception ex)
        {
            Plugin.LogSource?.LogWarning($"[Penetration] Suicide through-shot error: {ex.Message}");
        }
        finally
        {
            PenDepth--;
        }
    }

    private static bool TryRaycastBehind(Vector3 origin, Vector3 dir, float maxDist, int mask, Collider ignoreCol, Transform selfRoot, out RaycastHit bestHit)
    {
        bestHit = default;
        var hits = Physics.RaycastAll(new Ray(origin, dir), maxDist, mask, QueryTriggerInteraction.Ignore);
        if (hits == null || hits.Length == 0) return false;

        float best = float.MaxValue;
        bool found = false;
        for (int i = 0; i < hits.Length; i++)
        {
            var h = hits[i];
            if (h.collider == null || h.collider == ignoreCol || h.collider.name.StartsWith("Destr_")) continue;
            if (h.collider.GetComponent<CharacterController>() != null) continue;
            if (selfRoot != null && h.collider.transform.root == selfRoot) continue;
            if (h.distance < best)
            {
                best = h.distance;
                bestHit = h;
                found = true;
            }
        }
        return found;
    }

    /// <summary>
    /// Robust exit-face & thickness finder that handles straight hits, steep diagonal hits,
    /// crosswise/edge-on ("поперечные") door hits, AND non-convex MeshColliders!
    /// </summary>
    private static bool TryMeasureThickness(Collider col, Vector3 entryPoint, Vector3 dir, float maxPenThickness, out Vector3 exitPoint, out RaycastHit exitHit, out bool hasExitHit, out float thickness)
    {
        exitPoint = entryPoint;
        exitHit = default;
        hasExitHit = false;
        thickness = 999f;

        // 1. Primary exact reverse raycast from outside far end back into collider
        Vector3 probeEnd = entryPoint + dir * maxPenThickness;
        var backRay = new Ray(probeEnd, -dir);
        if (col.Raycast(backRay, out RaycastHit revHit, maxPenThickness - 0.002f))
        {
            thickness = Vector3.Distance(entryPoint, revHit.point);
            if (thickness >= 0.001f && thickness <= maxPenThickness)
            {
                exitPoint = revHit.point;
                exitHit = revHit;
                hasExitHit = true;
                return true;
            }
        }

        // 2. Ray-march fallback for steep oblique / edge-on door hits (guarded against non-convex MeshCollider ClosestPoint!)
        var mc = col.TryCast<MeshCollider>();
        bool supportsClosestPoint = mc == null || mc.convex;
        if (supportsClosestPoint)
        {
            const float step = 0.03f;
            int maxSteps = (int)(maxPenThickness / step);
            for (int s = 2; s <= maxSteps; s++)
            {
                float dist = s * step;
                Vector3 probe = entryPoint + dir * dist;
                Vector3 closest;
                try { closest = col.ClosestPoint(probe); }
                catch { break; }
                if ((closest - probe).sqrMagnitude > 0.0001f)
                {
                    if (col.Raycast(new Ray(probe, -dir), out RaycastHit marchRev, dist + 0.05f))
                    {
                        exitPoint = marchRev.point;
                        exitHit = marchRev;
                        hasExitHit = true;
                        thickness = MathF.Max(0.01f, Vector3.Distance(entryPoint, exitPoint));
                    }
                    else
                    {
                        exitPoint = closest;
                        thickness = dist;
                    }
                    return true;
                }
            }
        }

        // 3. Thin-axis fallback (handles non-convex thin MeshColliders & sheet-metal walls on Backroads / LostInSpace!)
        var b = col.bounds.size;
        float minAxis = Math.Min(b.x, Math.Min(b.y, b.z));
        if (minAxis > 0.001f && minAxis <= 0.45f)
        {
            thickness = Math.Clamp(minAxis, 0.03f, 0.45f);
            exitPoint = entryPoint + dir * thickness;
            return true;
        }

        return false;
    }

    private static bool TryGetDiscreteBuildingWallEnvelope(Transform collidersFolder, out Bounds env)
    {
        env = default;
        if (collidersFolder == null || !collidersFolder.name.Equals("Colliders", StringComparison.OrdinalIgnoreCase))
            return false;

        int id = collidersFolder.GetInstanceID();
        if (_buildingPerimeterCache.TryGetValue(id, out env))
            return env.size.x > 2.5f && env.size.z > 2.5f && env.size.x <= 48f && env.size.z <= 48f;

        bool any = false;
        Bounds b = default;
        int count = collidersFolder.childCount;
        for (int i = 0; i < count; i++)
        {
            var ch = collidersFolder.GetChild(i);
            if (ch == null) continue;
            string n = (ch.name ?? "").ToLowerInvariant();
            if (!n.Contains("wall") && !n.Contains("gable")) continue;
            var bc = ch.GetComponent<Collider>();
            if (bc == null) continue;
            if (!any) { b = bc.bounds; any = true; }
            else b.Encapsulate(bc.bounds);
        }
        _buildingPerimeterCache[id] = any ? b : default;
        env = b;
        // ONLY discrete buildings (like Maple Court 30x14, Houses 10x10, Fuel Mart, Dickdonalds — NOT whole-map 150m Colliders folders!)
        return any && b.size.x > 2.5f && b.size.z > 2.5f && b.size.x <= 48f && b.size.z <= 48f;
    }

    private static bool HasTouchingParallelWallSkin(Collider col)
    {
        try
        {
            Transform parent = col.transform.parent;
            if (parent == null || !parent.name.Equals("Colliders", StringComparison.OrdinalIgnoreCase)) return false;
            Bounds wb = col.bounds;
            bool thinX = wb.size.x < wb.size.z;
            float myThick = thinX ? wb.size.x : wb.size.z;
            if (myThick < 0.08f || myThick > 0.22f) return false;

            int count = parent.childCount;
            for (int i = 0; i < count; i++)
            {
                var ch = parent.GetChild(i);
                if (ch == null || ch == col.transform) continue;
                string cn = (ch.name ?? "").ToLowerInvariant();
                if (!cn.Contains("wall")) continue;
                var other = ch.GetComponent<Collider>();
                if (other == null) continue;
                Bounds ob = other.bounds;
                bool oThinX = ob.size.x < ob.size.z;
                if (oThinX != thinX) continue;
                float oThick = oThinX ? ob.size.x : ob.size.z;
                if (oThick < 0.08f || oThick > 0.22f) continue;

                // Must overlap vertically & horizontally along wall plane and sit touching ~0.08..0.18m along the normal!
                if (ob.max.y < wb.min.y + 0.15f || ob.min.y > wb.max.y - 0.15f) continue;
                if (thinX)
                {
                    if (ob.max.z < wb.min.z + 0.15f || ob.min.z > wb.max.z - 0.15f) continue;
                    float dx = MathF.Abs(ob.center.x - wb.center.x);
                    if (dx >= 0.08f && dx <= 0.18f) return true;
                }
                else
                {
                    if (ob.max.x < wb.min.x + 0.15f || ob.min.x > wb.max.x - 0.15f) continue;
                    float dz = MathF.Abs(ob.center.z - wb.center.z);
                    if (dz >= 0.08f && dz <= 0.18f) return true;
                }
            }
        }
        catch { }
        return false;
    }

    /// <summary>
    /// Multi-map exterior wall detector:
    /// - Uses GEOMETRIC wall thickness (NEVER diagonal ray length!) so oblique shots through interior walls NEVER false-trigger!
    /// - Thin walls (< 8.5cm: train cars, sheet metal, partitions) are NEVER exterior masonry!
    /// - Very thick slabs (> 44cm: tunnel walls, outer perimeter fortifications) ARE heavy exterior walls!
    /// - Inside discrete buildings on TheBlock (Maple Court, Houses A-D, Fuel Mart, Dickdonalds), ALL double-skinned
    ///   (outer + inner skin) and outer-perimeter walls are EXTERIOR (stopping Assault Rifles, even on wood-siding houses
    ///   & recessed porch walls like House C!), while ALL single-skin interior room walls are INTERIOR (100% penetrable by Assault Rifles)!
    /// </summary>
    public static bool IsExteriorMasonryWall(Collider col, Vector3 hitPoint, Vector3 shotDir, float geomThick)
    {
        Bounds wb = col.bounds;
        float wallMinAxis = MathF.Min(wb.size.x, wb.size.z);
        if (wallMinAxis > 0.001f) geomThick = wallMinAxis;

        // Thin train car / sheet-metal / plywood walls are NEVER thick brick/stone masonry!
        if (geomThick < 0.085f) return false;
        // Very thick (> 44cm) reinforced bunker/tunnel walls stop assault rifles!
        if (geomThick > 0.44f) return true;

        string n = (col.name ?? "").ToLowerInvariant();
        string parentName = col.transform.parent != null ? (col.transform.parent.name ?? "").ToLowerInvariant() : "";
        string grandParent = (col.transform.parent != null && col.transform.parent.parent != null)
            ? (col.transform.parent.parent.name ?? "").ToLowerInvariant() : "";

        // Explicit heavy exterior / perimeter walls
        if (n.Contains("brick") || n.Contains("exterior") || n.Contains("facade") || n.Contains("stone") ||
            n.Contains("masonry") || n.Contains("perimeter") || n.Contains("tunnel wall") || n.Contains("retaining"))
            return true;

        // Explicit interior room / cell / corridor walls across Facility, Tower, Prison, DesertFacility, Frontline, MovingTrain, LostInSpace
        if (n.Contains("divider") || n.Contains("cell front") || n.Contains("booth") || n.Contains("hallway") ||
            n.Contains("storage") || n.Contains("shaft") || n.Contains("dugout") || n.Contains("shop") ||
            n.Contains("partition") || n.Contains("vent") || n.Contains("generator") || n.Contains("atrium") ||
            n.Contains("alcove") || grandParent.Contains("train") || grandParent.Contains("car") ||
            parentName.Contains("hallway") || parentName.Contains("cell") || parentName.Contains("storage") ||
            parentName.Contains("lab") || parentName.Contains("security") || parentName.Contains("server") ||
            parentName.Contains("archive") || parentName.Contains("pump") || parentName.Contains("generator") ||
            parentName.Contains("maintenance") || parentName.Contains("booth"))
            return false;

        // Whole-map indoor complexes (Facility, Tower, Subway, Factory, Frontline):
        // check BEFORE building envelope so a 40m Factory doesn't get mistaken for a brick apartment house!
        if (parentName == "colliders" && (grandParent.Contains("facility") || grandParent.Contains("tower") ||
            grandParent.Contains("factory") || grandParent.Contains("subway") || grandParent.Contains("built")))
            return false;

        if (!n.Contains("wall") && !n.Contains("gable")) return false;

        try
        {
            bool thinAlongX = wb.size.x < wb.size.z;

            // Discrete multi-room building exterior check (TheBlock Maple Court, Houses A-D, Fuel Mart, Dickdonalds):
            // Double-skinned exterior walls (0.12 outer + 0.13 inner, including House C recessed porch!) + outer perimeter = EXTERIOR!
            // Single-skinned interior walls strictly inside the building = INTERIOR!
            if (TryGetDiscreteBuildingWallEnvelope(col.transform.parent, out Bounds env))
            {
                if (HasTouchingParallelWallSkin(col))
                    return true;
                if (thinAlongX)
                {
                    if (MathF.Abs(wb.min.x - env.min.x) <= 0.38f || MathF.Abs(wb.max.x - env.max.x) <= 0.38f)
                        return true;
                }
                else
                {
                    if (MathF.Abs(wb.min.z - env.min.z) <= 0.38f || MathF.Abs(wb.max.z - env.max.z) <= 0.38f)
                        return true;
                }
                // Wall is strictly INSIDE this discrete building -> INTERIOR WALL!
                return false;
            }

            Vector3 normalAxis = thinAlongX ? Vector3.right : Vector3.forward;
            bool roofA = Physics.Raycast(hitPoint + normalAxis * 0.55f + Vector3.up * 0.25f, Vector3.up, 28f, ~4, QueryTriggerInteraction.Ignore);
            bool roofB = Physics.Raycast(hitPoint - normalAxis * 0.55f + Vector3.up * 0.25f, Vector3.up, 28f, ~4, QueryTriggerInteraction.Ignore);
            return !roofA || !roofB;
        }
        catch
        {
            return false;
        }
    }

    private static void GetMaterialProfile(Collider col, Surface surface, bool isDoor, bool isFurniture, bool isFloorCeiling, bool isExteriorWall, bool isDoubleSkinExterior, float geomThick, out float entryCost, out float perMeterCost, out float damageMultiplier, out float deflection)
    {
        string objName = (col.name ?? "").ToLowerInvariant();
        if (isDoor || objName.Contains("door") || objName.Contains("leaf") || objName.Contains("plywood") || objName.Contains("drywall") || objName.Contains("plaster"))
        {
            entryCost = 0.03f;
            perMeterCost = 0.55f;
            damageMultiplier = 0.84f;
            deflection = 0f;
            return;
        }

        if (isFloorCeiling)
        {
            entryCost = 0.14f;
            perMeterCost = 1.05f;
            damageMultiplier = 0.66f;
            deflection = 0.001f;
            return;
        }

        if (isFurniture)
        {
            entryCost = 0.04f;
            perMeterCost = 0.70f;
            damageMultiplier = 0.78f;
            deflection = 0.001f;
            return;
        }

        // Exterior walls: Pistols (0.50), SMGs (0.55-0.61) & Shotguns (0.35-0.42) stop;
        // ALL Rifles (Draco 0.90, AK 1.00, SKS 1.00, Henry 1.40, M4A1 1.44, M16A4 1.47, M14 2.39, Barrett 8.01)
        // and Machine Guns (Minigun 2.39, Heavy MG 8.85) cleanly penetrate BOTH skins!
        if (isExteriorWall)
        {
            if (isDoubleSkinExterior)
            {
                // 2-skin exterior wall (outer 0.12m + inner 0.13m): ~0.37 per skin -> ~0.74 total
                entryCost = 0.22f;
                perMeterCost = 1.20f;
                damageMultiplier = 0.72f;
                deflection = 0.002f;
            }
            else
            {
                // Single-skin exterior / perimeter masonry wall: ~0.74 total
                entryCost = 0.58f;
                perMeterCost = 1.20f;
                damageMultiplier = 0.68f;
                deflection = 0.002f;
            }
            return;
        }

        switch (surface)
        {
            case Surface.Glass:
                entryCost = 0.02f;
                perMeterCost = 0.25f;
                damageMultiplier = 0.92f;
                deflection = 0f;
                break;
            case Surface.Wood:
                entryCost = 0.06f;
                perMeterCost = 1.35f;
                damageMultiplier = 0.76f;
                deflection = 0f;
                break;
            case Surface.Dirt:
                entryCost = 0.18f;
                perMeterCost = 3.0f;
                damageMultiplier = 0.50f;
                deflection = 0.002f;
                break;
            case Surface.Metal:
                // Interior metal walls/cabin bulkheads/mailboxes/columns: stop pistols/SMGs, Assault Rifles (Draco/AK/M4/M16) pierce!
                entryCost = 0.18f;
                perMeterCost = 1.90f;
                damageMultiplier = 0.60f;
                deflection = 0.003f;
                break;
            case Surface.Concrete:
            default:
                if (geomThick <= 0.085f)
                {
                    // Thin train car / panel walls (MovingTrain 3-5cm): pistols, SMGs & rifles pierce!
                    entryCost = 0.07f;
                    perMeterCost = 1.10f;
                    damageMultiplier = 0.80f;
                    deflection = 0.001f;
                }
                else if (geomThick <= 0.175f)
                {
                    // Interior apartment & house drywall walls (TheBlock 12cm, Prison booths 15cm, Frontline dugouts 16cm):
                    // ALL Assault Rifles (AK, Draco, SKS, M4A1, M16A4, M14) punch cleanly through even at oblique angles!
                    entryCost = 0.10f;
                    perMeterCost = 1.40f;
                    damageMultiplier = 0.72f;
                    deflection = 0.001f;
                }
                else if (geomThick <= 0.44f)
                {
                    // Medium-thick interior room walls (Prison 20-30cm, Tower 20-30cm, DesertFacility 30cm, Facility/Factory/Subway 40cm):
                    // Stops 9mm pistols & SMGs (Glock 0.50, MP5 0.55); ALL Assault Rifles (Draco 0.90, AK 1.00, M4A1 1.44, M16A4 1.47) pierce!
                    entryCost = 0.24f;
                    perMeterCost = 1.15f;
                    damageMultiplier = 0.58f;
                    deflection = 0.002f;
                }
                else
                {
                    entryCost = 2.45f;
                    perMeterCost = 2.20f;
                    damageMultiplier = 0.72f;
                    deflection = 0.003f;
                }
                break;
        }
    }
}
