using System;
using Nockbone.Medical;
using Nockbone.Net;
using Nockbone.Player;
using Nockbone.Ragdoll;
using Nockbone.World;
using UnityEngine;

namespace NockboneDestructionMod;

/// <summary>
/// Universal firearm impact & lethal ricochet handler on Gun.FireBullet Postfix:
/// - STRICTLY ignores explosive shrapnel (fragment == true) -> ZERO tracers from C4 / grenades / bombs!
/// - Routes Door leaf hits cleanly to DoorDestruction (organic circular 3D see-through holes!).
/// - Routes Furniture hits cleanly to FurnitureDestruction!
/// - Fires lethal per-weapon ricochets on Metal (<=45°), Concrete/Asphalt (<=35°), Wood (<=20°)
///   with subtle fast-flying thin 4mm tracer streak, 2-3 tiny sparks & authentic ballistic audio!
/// </summary>
public static class RicochetSystem
{
    public static Inventory LocalInventory;
    public static Vector3 LastShotOrigin;
    public static Vector3 LastShotDir;
    public static float LastShotTime;
    public static float LastShotEnergy;
    public static float LastShotImpulse;
    public static Gun.Weapon LastShotWeapon;
    private static int _depth;
    private static int _lastRicFrame = -1;
    private static int _ricsThisFrame;
    private static float _lastRicTime = -10f;
    private static float _lastNetSyncTime = -10f;

    public static void RecordShot(Ray ray, float energy, float impulse, bool fragment, Gun.Weapon round)
    {
        if (fragment || _depth > 0) return;
        LastShotOrigin = ray.origin;
        LastShotDir = ray.direction.normalized;
        LastShotTime = Time.time;
        LastShotEnergy = energy;
        LastShotImpulse = impulse;
        LastShotWeapon = round;
    }

    public static Vector3 GetIncomingDir(RaycastHit hit)
    {
        if (Time.time - LastShotTime < 0.08f && LastShotDir.sqrMagnitude > 0.5f)
            return LastShotDir;
        if (Camera.main != null)
            return (hit.point - Camera.main.transform.position).normalized;
        return -hit.normal;
    }

    private static RicochetKind ClassifyWeapon(Gun.Weapon w)
    {
        if (w == null) return RicochetKind.Rifle;
        if (w.pellets > 1) return RicochetKind.Shotgun;
        if (w.energy >= 1.55f || w.caliber >= 11.5f) return RicochetKind.HeavySniper;
        if (w.energy <= 0.65f) return RicochetKind.PistolSmg;
        return RicochetKind.Rifle;
    }

    public static void OnRemoteShot(NetPlayer shooterNet, Vector3 origin, Vector3 direction, byte weaponIdx)
    {
        try
        {
            Vector3 inDir = direction.normalized;
            if (inDir.sqrMagnitude < 0.001f) return;

            var ws = WeaponSet.Instance;
            Gun.Weapon w = (ws != null && ws.weapons != null && weaponIdx < ws.weapons.Length) ? ws.weapons[weaponIdx] : null;
            bool isAirBolt = w != null && w.name == "Chigurh Air Tank Stunner";
            float energy = w != null && w.energy > 0.05f ? w.energy : 0.65f;
            float maxRange = isAirBolt ? 1.95f : 160f;

            Transform shooterRoot = null;
            try
            {
                if (shooterNet != null)
                {
                    if (shooterNet.Body != null) shooterRoot = shooterNet.Body.transform.root;
                    else shooterRoot = shooterNet.transform.root;
                }
            }
            catch { }

            // Trace up to 2 penetrated barriers on remote peer so Clients see the EXACT same 3D see-through holes
            // in doors, walls, ceilings, furniture & lamps as the Host!
            Vector3 curOrigin = origin;
            float remaining = maxRange;
            float curEnergy = energy;
            Collider lastHitCol = null;

            for (int step = 0; step < 2 && remaining > 0.2f && curEnergy > 0.20f; step++)
            {
                var ray = new Ray(curOrigin, inDir);
                var allHits = Physics.RaycastAll(ray, remaining, ~4, QueryTriggerInteraction.Ignore);
                if (allHits == null || allHits.Length == 0) break;

                RaycastHit hit = default;
                float bestDist = float.MaxValue;
                bool found = false;
                for (int i = 0; i < allHits.Length; i++)
                {
                    var h = allHits[i];
                    if (h.collider == null || h.collider == lastHitCol || h.collider.name.StartsWith("Destr_")) continue;
                    if (shooterRoot != null && h.collider.transform.root == shooterRoot) continue;
                    if (shooterRoot == null && step == 0 && h.distance < 0.08f) continue;
                    if (h.collider.GetComponent<CharacterController>() != null) continue;
                    if (h.distance < bestDist)
                    {
                        bestDist = h.distance;
                        hit = h;
                        found = true;
                    }
                }
                if (!found || hit.collider == null) break;

                var col = hit.collider;
                lastHitCol = col;

                // Check breakable lamps along the bullet path on remote clients too!
                if (step == 0)
                    LampDestruction.TryShootLamp(ray, bestDist, hit.point, col);

                if (col.GetComponentInParent<MedicalBody>() != null) break;
                if (ApartmentRadio.OnBulletHit(col, hit.point)) break;

                var door = Door.Of(col);
                if (door != null)
                {
                    bool isShotgun = w != null && w.pellets > 1;
                    if (isAirBolt && hit.distance <= 2.0f)
                    {
                        DoorDestruction.BlowOutLock(door, hit.point, inDir);
                        break;
                    }
                    if (isShotgun && hit.distance <= 3.8f && IsHitNearDoorLock(door, hit.point))
                        DoorDestruction.BlowOutLock(door, hit.point, inDir);
                    DoorDestruction.OnBulletHitDoor(door, hit, curEnergy, inDir);

                    // Advance past door leaf to check wall behind door
                    curOrigin = hit.point + inDir * 0.12f;
                    remaining -= (bestDist + 0.12f);
                    curEnergy *= 0.80f;
                    continue;
                }

                if (isAirBolt) break;

                Surface surf = Surfaces.Of(col);
                FurnitureDestruction.OnBulletHitProp(hit, surf, curEnergy, inDir);

                var wallBox = col.TryCast<BoxCollider>();
                if (wallBox != null)
                {
                    string low = (col.name ?? "").ToLowerInvariant();
                    if (low.Contains("floor") || low.Contains("ceiling") || low.Contains("slab"))
                    {
                        WallDestruction.TryPunchSeeThroughCeilingHole(wallBox, hit.point, inDir, curEnergy);
                        break;
                    }

                    float rawCos = MathF.Abs(Vector3.Dot(-inDir, hit.normal));
                    float rawDeg = MathF.Asin(Math.Clamp(rawCos, 0f, 1f)) * Mathf.Rad2Deg;
                    if (rawDeg > 24f)
                    {
                        bool punched = WallDestruction.TryPunchSeeThroughWallHole(wallBox, hit.point, inDir, curEnergy);
                        if (punched)
                        {
                            // Advance past this wall thickness to check 2nd skin or room wall behind!
                            Bounds wb = wallBox.bounds;
                            float thick = MathF.Min(wb.size.x, wb.size.z);
                            float adv = Math.Clamp(thick + 0.08f, 0.16f, 0.45f);
                            curOrigin = hit.point + inDir * adv;
                            remaining -= (bestDist + adv);
                            curEnergy *= 0.68f;
                            continue;
                        }
                    }
                }
                break;
            }
        }
        catch { }
    }

    private static bool IsHitNearDoorLock(Door door, Vector3 hitPoint)
    {
        if (door == null || door.leaf == null) return false;
        Transform hinge = door.hinge != null ? door.hinge : door.transform;
        Bounds b = door.leaf.bounds;
        float width = MathF.Max(b.size.x, b.size.z);
        float distFromHinge = Vector2.Distance(
            new Vector2(hitPoint.x, hitPoint.z),
            new Vector2(hinge.position.x, hinge.position.z));
        float relY = b.size.y > 0.1f ? (hitPoint.y - b.min.y) / b.size.y : 0.5f;
        // Lock/handle cylinder sits on the outer latch half (opposite hinge) around waist/mid height!
        return distFromHinge >= width * 0.45f && relY >= 0.22f && relY <= 0.78f;
    }

    public static void OnFireBullet(Gun gun, Ray ray, float energy, float impulse, bool pellet, MedicalBody shooter, bool mine, bool fragment, MedicalBody self, Gun.Weapon round)
    {
        // CRITICAL: Explosive shrapnel (C4 / Frag Grenade / Bombs) passes fragment=true! NEVER spawn tracers or ricochets for explosives!
        // Cap ricochet recursion strictly to 1 bounce (_depth >= 1) to eliminate Penetration <-> Ricochet exponential cascades!
        if (fragment || _depth >= 1 || gun == null) return;
        if (round == null && energy <= 0.05f) return;

        Vector3 inDir = ray.direction.normalized;
        if (inDir.sqrMagnitude < 0.001f) return;

        bool isAirBolt = round != null && round.name == "Chigurh Air Tank Stunner";
        float maxRange = isAirBolt ? 1.90f : 180f;

        int mask = gun.hitMask.value != 0 ? gun.hitMask.value : ~4;
        Transform selfRoot = self != null ? self.transform.root : null;

        var allHits = Physics.RaycastAll(ray, maxRange, mask, QueryTriggerInteraction.Ignore);
        if (allHits == null || allHits.Length == 0) return;

        RaycastHit hit = default;
        float bestDist = float.MaxValue;
        bool found = false;
        for (int i = 0; i < allHits.Length; i++)
        {
            var h = allHits[i];
            if (h.collider == null || h.collider.name.StartsWith("Destr_")) continue;
            if (selfRoot != null && h.collider.transform.root == selfRoot) continue;
            if (h.collider.GetComponentInParent<CharacterController>() != null) continue;
            if (h.distance < bestDist)
            {
                bestDist = h.distance;
                hit = h;
                found = true;
            }
        }
        if (!found || hit.collider == null) return;

        var col = hit.collider;

        // 0a. Break lamps / ceiling lights / streetlamps along the bullet path!
        if (_depth == 0)
            LampDestruction.TryShootLamp(ray, bestDist, hit.point, col);

        if (col.GetComponentInParent<MedicalBody>() != null) return;

        // 0b. Check if player shot the Maple Court tabletop apartment radio!
        if (ApartmentRadio.OnBulletHit(col, hit.point))
            return;

        // 1. Door Leaf hits -> organic jagged circular 3D see-through holes + Lock Breaching (Air Bolt & Shotguns)!
        var door = Door.Of(col);
        if (door != null)
        {
            if (_depth == 0)
            {
                bool isShotgun = (round != null && round.pellets > 1) || pellet;
                if (isAirBolt && hit.distance <= 1.90f)
                {
                    DoorDestruction.BlowOutLock(door, hit.point, inDir);
                    return;
                }
                if (isShotgun && hit.distance <= 3.8f && IsHitNearDoorLock(door, hit.point))
                    DoorDestruction.BlowOutLock(door, hit.point, inDir);
                DoorDestruction.OnBulletHitDoor(door, hit, energy, inDir);
            }
            return;
        }

        // 2. Destructible Furniture hits
        Surface rawSurface = Surfaces.Of(col);
        if (_depth == 0 && !isAirBolt)
            FurnitureDestruction.OnBulletHitProp(hit, rawSurface, energy, inDir);

        if (isAirBolt) return;

        // 2b. Punch REAL 3D see-through bullet holes through penetrated walls AND ceilings/floors!
        float rawCos = MathF.Abs(Vector3.Dot(-inDir, hit.normal));
        float rawDeg = MathF.Asin(Math.Clamp(rawCos, 0f, 1f)) * Mathf.Rad2Deg;
        if (_depth == 0 && rawDeg > 24f)
        {
            var wallBox = col.TryCast<BoxCollider>();
            if (wallBox != null)
            {
                float normCheckE = energy > 25f ? energy / 1000f : (energy > 0.05f ? energy : (round != null ? round.energy : 0.6f));
                string lowName = (col.name ?? "").ToLowerInvariant();
                if (lowName.Contains("floor") || lowName.Contains("ceiling") || lowName.Contains("slab"))
                    WallDestruction.TryPunchSeeThroughCeilingHole(wallBox, hit.point, inDir, normCheckE);
                else
                    WallDestruction.TryPunchSeeThroughWallHole(wallBox, hit.point, inDir, normCheckE);
            }
        }

        // 3. Ricochet angle & surface check
        Surface effSurface = rawSurface;
        if (effSurface == Surface.Glass) return;
        if (effSurface == Surface.Dirt)
        {
            string cn = (col.name ?? "").ToLowerInvariant();
            if (cn.Contains("road") || cn.Contains("street") || cn.Contains("asphalt") || cn.Contains("sidewalk") || cn.Contains("curb") || cn.Contains("lot") || cn.Contains("ramp") || cn.Contains("concrete") || cn.Contains("foundation"))
                effSurface = Surface.Concrete;
            else
                return;
        }

        float cosIncidence = Vector3.Dot(-inDir, hit.normal);
        if (cosIncidence <= 0.001f || cosIncidence >= 0.99f) return;

        float grazingDeg = MathF.Asin(Math.Clamp(cosIncidence, 0f, 1f)) * Mathf.Rad2Deg;

        float maxAngle;
        float energyKeep;
        float scatter;
        switch (effSurface)
        {
            case Surface.Metal:
                maxAngle = 45f;
                energyKeep = 0.85f;
                scatter = 0.005f;
                break;
            case Surface.Concrete:
                maxAngle = 35f;
                energyKeep = 0.74f;
                scatter = 0.008f;
                break;
            case Surface.Wood:
                maxAngle = 20f;
                energyKeep = 0.55f;
                scatter = 0.012f;
                break;
            default:
                return;
        }

        if (grazingDeg > maxAngle) return;

        // Rapid-fire anti-lag budget: at most 2 ricochets per frame & 45ms spacing -> crisp 20/sec ricochet cracks on Minigun with ZERO FPS drop!
        int curFrame = Time.frameCount;
        if (curFrame != _lastRicFrame) { _lastRicFrame = curFrame; _ricsThisFrame = 0; }
        float now = Time.time;
        if (_ricsThisFrame >= 2 || (now - _lastRicTime < 0.045f && !pellet)) return;
        if (pellet && _ricsThisFrame >= 1) return;
        _ricsThisFrame++;
        _lastRicTime = now;

        Gun.Weapon activeWeapon = round ?? LastShotWeapon ?? gun.Current;
        float rawE = energy > 0.05f ? energy : (activeWeapon != null && activeWeapon.energy > 0.05f ? activeWeapon.energy : 0.8f);
        float normE = rawE > 25f ? rawE / 1000f : rawE;
        float nextE = normE * energyKeep;
        if (nextE <= 0.14f) return;

        Vector3 reflDir = Vector3.Reflect(inDir, hit.normal);
        reflDir = (reflDir + UnityEngine.Random.insideUnitSphere * scatter).normalized;
        if (Vector3.Dot(reflDir, hit.normal) < 0.06f)
            reflDir = (reflDir + hit.normal * 0.10f).normalized;

        Vector3 startPos = hit.point + hit.normal * 0.06f;

        // Sparks (2-3 tiny) + LOUDER authentic per-weapon dry ballistic ricochet sound!
        RicochetKind kind = ClassifyWeapon(activeWeapon);
        DebrisManager.SpawnSparkShower(hit.point, hit.normal, reflDir, effSurface == Surface.Metal ? 3 : 2);
        DestructionAudio.PlayRicochet(kind, hit.point, 1.0f);

        // Raycast along ricochet trajectory
        MedicalBody ownBody = gun.Own;
        Transform ownRoot = ownBody != null ? ownBody.transform.root : gun.transform.root;
        bool ignoreOwn = Camera.main != null && Vector3.Distance(startPos, Camera.main.transform.position) < 1.5f;

        float tracerDist = 34f;
        RaycastHit targetHit = default;
        bool hasTargetHit = false;
        var hits = Physics.RaycastAll(new Ray(startPos, reflDir), 110f, mask, QueryTriggerInteraction.Ignore);
        if (hits != null && hits.Length > 0)
        {
            float best = float.MaxValue;
            for (int i = 0; i < hits.Length; i++)
            {
                var h = hits[i];
                if (h.collider == null || h.collider == col || h.collider.name.StartsWith("Destr_")) continue;
                if (h.collider.GetComponentInParent<CharacterController>() != null) continue;
                if (ignoreOwn && ownRoot != null && h.collider.transform.root == ownRoot) continue;
                if (h.distance < best)
                {
                    best = h.distance;
                    targetHit = h;
                    hasTargetHit = true;
                }
            }
            if (hasTargetHit) tracerDist = best;
        }

        // Fast-moving ultra-thin realistic bullet streak (4mm wide, 135 m/s — NEVER a thick orange line!)
        DebrisManager.SpawnGlowTracer(startPos, startPos + reflDir * Math.Min(tracerDist, 45f), 0.16f);
        try { ShotTracers.Fly(startPos, reflDir, tracerDist); } catch { }

        // Fire LETHAL ricocheted bullet + guaranteed Pip wound & kill verification!
        _depth++;
        try
        {
            float nextImp = (impulse > 0.1f ? impulse : (activeWeapon != null ? activeWeapon.impulse : 6.5f)) * energyKeep;

            MedicalBody targetBody = null;
            BodyPartHitbox targetHb = null;
            int hitsBefore = 0;
            if (hasTargetHit && targetHit.collider != null)
            {
                targetHb = targetHit.collider.GetComponent<BodyPartHitbox>() ?? targetHit.collider.GetComponentInParent<BodyPartHitbox>();
                targetBody = targetHb != null ? targetHb.Body : targetHit.collider.GetComponentInParent<MedicalBody>();
                if (targetBody != null && targetBody.Injuries != null)
                    hitsBefore = targetBody.Injuries.HitCount;
            }

            MedicalBody skipSelf = ignoreOwn ? ownBody : null;
            gun.FireBullet(new Ray(startPos, reflDir), nextE, nextImp, pellet, shooter ?? ownBody, mine, false, skipSelf, activeWeapon);

            if (targetBody != null)
            {
                int hitsAfter = targetBody.Injuries != null ? targetBody.Injuries.HitCount : hitsBefore;
                if (hitsAfter <= hitsBefore)
                {
                    int partIdx = targetHb != null ? targetHb.part : 1;
                    float speed = activeWeapon != null && activeWeapon.muzzleSpeed > 50f ? activeWeapon.muzzleSpeed * 0.75f : 440f;
                    float joules = nextE * 1200f;
                    targetBody.ApplyGunshot(partIdx, targetHit.point, reflDir, joules, targetHit.transform, false, speed);
                    targetBody.Credit(shooter ?? ownBody, activeWeapon != null ? activeWeapon.name : "Рикошет");
                }

                if (targetHit.rigidbody != null)
                    targetHit.rigidbody.AddForceAtPosition(reflDir * nextImp * 2.5f, targetHit.point, ForceMode.Impulse);

                // ONLY sync network hits when a Pip/Player was ACTUALLY struck (throttled!)
                if (now - _lastNetSyncTime >= 0.08f)
                {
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
            }
            else if (hasTargetHit && targetHit.collider != null && Door.Of(targetHit.collider) == null && Surfaces.Of(targetHit.collider) != Surface.Dirt)
            {
                try { BulletHoles.Add(targetHit, Surfaces.Of(targetHit.collider), nextE); } catch { }
            }
        }
        catch (Exception ex)
        {
            Plugin.LogSource?.LogWarning($"[Ricochet] Error: {ex.Message}");
        }
        finally
        {
            _depth--;
        }
    }
}
