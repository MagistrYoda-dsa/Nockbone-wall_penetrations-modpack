using System;
using System.Collections.Generic;
using Il2CppInterop.Runtime;
using Nockbone.Audio;
using Nockbone.World;
using UnityEngine;

namespace NockboneDestructionMod;

/// <summary>
/// Realistic destructible lights & lamps ("сделай ломание ламп при попадании"):
/// - Shooting ceiling lights (Room Light + Block_LampGlow), street/flood lights, tabletop lamps,
///   or glowing signs/screens shatters the bulb/fixture with crisp glass shatter + electric sparks
///   and switches OFF the real Unity Light!
/// - Works identically for BOTH Host and Client (called from local OnFireBullet, remote OnRemoteShot, and explosions)!
/// </summary>
public static class LampDestruction
{
    private static readonly HashSet<int> _brokenLights = new();

    /// <summary>
    /// Checks whether a bullet ray (up to hitDist) struck a room ceiling lamp, flood light,
    /// or glowing lamp fixture (even when ceiling fixtures have no separate collider!).
    /// </summary>
    public static bool TryShootLamp(Ray ray, float hitDist, Vector3 hitPoint, Collider hitCol)
    {
        try
        {
            Vector3 dir = ray.direction.normalized;
            if (dir.sqrMagnitude < 0.001f) return false;
            float maxCheck = MathF.Min(hitDist + 0.55f, 95f);

            // 1. Check direct hit on a named Lamp / Light / Bulb / Fixture collider first
            if (hitCol != null)
            {
                string cn = (hitCol.name ?? "").ToLowerInvariant();
                if (cn.Contains("lamp") || cn.Contains("bulb") || cn.Contains("fixture") || cn.Contains("sconce") || cn.Contains("lantern") || cn.Contains("chandelier"))
                {
                    BreakLightNear(hitPoint, 2.2f, dir);
                    CarveGlowMeshesNear(hitPoint, 0.45f);
                    return true;
                }
            }

            // 2. Check all active Point & Spot lights (ceiling lamps sit ~0.22..0.32m above Room Light origin!)
            var lights = UnityEngine.Object.FindObjectsOfType(Il2CppType.Of<Light>());
            if (lights == null) return false;

            Light bestLight = null;
            Vector3 bestBulbPos = Vector3.zero;
            float bestRayT = float.MaxValue;

            for (int i = 0; i < lights.Length; i++)
            {
                var l = lights[i].TryCast<Light>();
                if (l == null || !l.enabled || l.type == LightType.Directional) continue;
                int id = l.GetInstanceID();
                if (_brokenLights.Contains(id)) continue;

                // Test BOTH the Light transform AND the ceiling fixture housing 0.25m above Room Light!
                Vector3 lp = l.transform.position;
                bool isRoomLight = (l.name ?? "").ToLowerInvariant().Contains("room");
                Vector3 fixturePos = isRoomLight ? (lp + Vector3.up * 0.26f) : lp;
                float hitRadius = isRoomLight ? 0.46f : 0.40f;

                if (RayHitsSphere(ray.origin, dir, maxCheck, fixturePos, hitRadius, out float t1) && t1 < bestRayT)
                {
                    bestRayT = t1;
                    bestLight = l;
                    bestBulbPos = fixturePos;
                }
                else if (RayHitsSphere(ray.origin, dir, maxCheck, lp, 0.34f, out float t2) && t2 < bestRayT)
                {
                    bestRayT = t2;
                    bestLight = l;
                    bestBulbPos = lp;
                }
            }

            if (bestLight != null)
            {
                ShatterLight(bestLight, bestBulbPos, dir);
                return true;
            }

            // 3. Also check direct hits on ceiling/wall glowing fixture meshes (e.g. Fuel Canopy, Dickdonalds, MenuGlow)
            if (hitCol != null && CarveGlowMeshesAtExactHit(hitPoint, 0.38f))
            {
                SpawnLampBreakFx(hitPoint, dir);
                BreakLightNear(hitPoint, 2.4f, dir);
                return true;
            }
        }
        catch { }
        return false;
    }

    public static void OnExplosion(Vector3 blastPos, float power)
    {
        try
        {
            float reach = Math.Clamp(2.8f + power * 1.4f, 3.0f, 7.5f);
            var lights = UnityEngine.Object.FindObjectsOfType(Il2CppType.Of<Light>());
            if (lights == null) return;

            for (int i = 0; i < lights.Length; i++)
            {
                var l = lights[i].TryCast<Light>();
                if (l == null || !l.enabled || l.type == LightType.Directional) continue;
                if (_brokenLights.Contains(l.GetInstanceID())) continue;

                Vector3 lp = l.transform.position;
                if (Vector3.Distance(lp, blastPos) <= reach)
                {
                    // Make sure a solid wall isn't blocking blast from breaking lights in neighboring apartments
                    if (!Physics.Linecast(blastPos + Vector3.up * 0.1f, lp, ~4, QueryTriggerInteraction.Ignore))
                        ShatterLight(l, lp + Vector3.up * 0.22f, (lp - blastPos).normalized);
                }
            }
        }
        catch { }
    }

    private static bool RayHitsSphere(Vector3 origin, Vector3 dir, float maxDist, Vector3 center, float radius, out float hitT)
    {
        hitT = 0f;
        Vector3 toC = center - origin;
        float proj = Vector3.Dot(toC, dir);
        if (proj < 0.15f || proj > maxDist) return false;
        Vector3 closest = origin + dir * proj;
        float sq = (center - closest).sqrMagnitude;
        if (sq <= radius * radius)
        {
            hitT = proj;
            return true;
        }
        return false;
    }

    private static void BreakLightNear(Vector3 pos, float radius, Vector3 dir)
    {
        var lights = UnityEngine.Object.FindObjectsOfType(Il2CppType.Of<Light>());
        if (lights == null) return;
        for (int i = 0; i < lights.Length; i++)
        {
            var l = lights[i].TryCast<Light>();
            if (l == null || !l.enabled || l.type == LightType.Directional) continue;
            if (_brokenLights.Contains(l.GetInstanceID())) continue;
            if (Vector3.Distance(l.transform.position, pos) <= radius)
                ShatterLight(l, pos, dir);
        }
    }

    private static void ShatterLight(Light light, Vector3 fxPos, Vector3 shotDir)
    {
        if (light == null) return;
        int id = light.GetInstanceID();
        if (!_brokenLights.Add(id)) return;

        light.enabled = false;
        light.intensity = 0f;

        CarveGlowMeshesNear(fxPos, 0.65f);
        SpawnLampBreakFx(fxPos, shotDir);
        Plugin.LogSource?.LogInfo($"[LampDestruction] Shattered lamp '{light.name}' at {fxPos}!");
    }

    private static void SpawnLampBreakFx(Vector3 fxPos, Vector3 shotDir)
    {
        // Play native crisp glass bulb shatter sound
        try
        {
            var clips = Sounds.GlassBreak ?? Sounds.GlassShatter ?? Sounds.GlassTinkle;
            if (clips != null && clips.Length > 0)
                Sfx.At(clips, fxPos, 0.85f, UnityEngine.Random.Range(1.08f, 1.25f), 22f, false);
            else
                DestructionAudio.PlayGlassBoost(fxPos, 0.78f);
        }
        catch
        {
            DestructionAudio.PlayGlassBoost(fxPos, 0.78f);
        }

        // Bright electrical spark shower + falling glass bulb shards
        DebrisManager.SpawnSparkShower(fxPos, Vector3.down, -shotDir, 6);
        Material glassMat = DebrisManager.CreateColorMat(new Color(0.88f, 0.94f, 0.98f, 0.85f));
        for (int s = 0; s < 4; s++)
        {
            Vector3 vel = Vector3.down * UnityEngine.Random.Range(1.2f, 3.2f) + UnityEngine.Random.insideUnitSphere * 2.2f;
            Vector3 sz = new Vector3(
                UnityEngine.Random.Range(0.025f, 0.055f),
                UnityEngine.Random.Range(0.010f, 0.020f),
                UnityEngine.Random.Range(0.025f, 0.055f));
            DebrisManager.SpawnRubbleChunk(fxPos + UnityEngine.Random.insideUnitSphere * 0.10f, sz, vel, glassMat, new Color(0.9f, 0.95f, 1f), 0.12f, 8f);
        }
    }

    private static bool CarveGlowMeshesAtExactHit(Vector3 pos, float radius)
    {
        int total = CarveGlowMeshesNear(pos, radius);
        return total > 0;
    }

    private static int CarveGlowMeshesNear(Vector3 pos, float radius)
    {
        int totalCarved = 0;
        try
        {
            Bounds probe = new Bounds(pos, Vector3.one * (radius * 2f));
            var mfs = UnityEngine.Object.FindObjectsOfType(Il2CppType.Of<MeshFilter>());
            if (mfs == null) return 0;

            for (int i = 0; i < mfs.Length; i++)
            {
                var mf = mfs[i].TryCast<MeshFilter>();
                if (mf == null) continue;
                string n = (mf.name ?? "").ToLowerInvariant();
                if (!n.Contains("lampglow") && !n.Contains("menuglow") && !n.Contains("screenglow") &&
                    !n.Contains("coolerglow") && !n.Contains("lightglow") && !n.Contains("bulb"))
                    continue;
                var mr = mf.GetComponent<MeshRenderer>();
                if (mr == null || !mr.enabled || !mr.bounds.Intersects(probe)) continue;

                totalCarved += MeshCarver.CarveBounds(mf, probe, 0.02f);
            }
        }
        catch { }
        return totalCarved;
    }
}
