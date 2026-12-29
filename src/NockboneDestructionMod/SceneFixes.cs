using System;
using System.Collections.Generic;
using Il2CppInterop.Runtime;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using Nockbone.Glass;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;

namespace NockboneDestructionMod;

/// <summary>
/// Clean per-scene visual polish:
/// 1. Eliminates Z-fighting flicker on park benches ("мерцает скамейка") by offsetting coplanar
///    Block_MetalDark backrest straps 4.5mm outside Block_PorchWood planks!
/// 2. Eliminates darkening glass panes while walking ("при хождении темнеют стёкла") by disabling
///    shadow-cascade self-shadowing (receiveShadows = false, shadowCastingMode = Off) on GlassPane renderers!
/// 3. Tunes Directional Sun shadowNormalBias so realistic shafts of light & pinhole shadows shine cleanly
///    through 3D see-through bullet holes in walls and doors!
/// </summary>
public static class SceneFixes
{
    private static ulong _lastFixedScene = ulong.MaxValue;
    private static float _sceneEnteredAt = -1f;
    private static bool _appliedForScene;
    private static readonly List<Light> _perforationShadowLights = new();

    public static void Tick()
    {
        try
        {
            var scene = SceneManager.GetActiveScene();
            if (!scene.IsValid()) return;
            ulong raw = scene.handle.GetRawData();
            if (raw != _lastFixedScene)
            {
                _lastFixedScene = raw;
                _sceneEnteredAt = Time.time;
                _appliedForScene = false;
                _perforationShadowLights.Clear();
                return;
            }

            if (!_appliedForScene && Time.time - _sceneEnteredAt >= 0.45f)
            {
                _appliedForScene = true;
                FixAllGlassPanes();
                FixBenchZFighting();
                TuneSunShadowsForBulletHoles();
            }
        }
        catch { }
    }

    public static void FixGlassPane(GlassPane pane)
    {
        if (pane == null) return;
        try
        {
            if (pane.look != null)
            {
                pane.look.shadowCastingMode = ShadowCastingMode.Off;
                pane.look.receiveShadows = false;
            }
            if (pane.crack != null)
            {
                var cr = pane.crack.GetComponent<Renderer>();
                if (cr != null)
                {
                    cr.shadowCastingMode = ShadowCastingMode.Off;
                    cr.receiveShadows = false;
                }
            }
            if (pane.rim != null)
            {
                var rr = pane.rim.GetComponent<Renderer>();
                if (rr != null)
                {
                    rr.shadowCastingMode = ShadowCastingMode.Off;
                    rr.receiveShadows = false;
                }
            }
        }
        catch { }
    }

    public static void FixAllGlassPanes()
    {
        try
        {
            var all = Glass.panes;
            if (all == null) return;
            int fixedCount = 0;
            for (int i = 0; i < all.Count; i++)
            {
                var p = all[i];
                if (p == null) continue;
                FixGlassPane(p);
                fixedCount++;
            }
            if (fixedCount > 0)
                Plugin.LogSource?.LogInfo($"[SceneFixes] Disabled shadow-cascade darkening on {fixedCount} GlassPane(s).");
        }
        catch { }
    }

    /// <summary>
    /// Eliminates coplanar Z-fighting flicker between Block_MetalDark bench straps and Block_PorchWood backrests!
    /// </summary>
    private static void FixBenchZFighting()
    {
        try
        {
            var allCols = UnityEngine.Object.FindObjectsOfType(Il2CppType.Of<Collider>());
            if (allCols == null) return;

            var metalMeshesToFix = new Dictionary<int, (MeshFilter mf, List<Bounds> benchBacks)>();

            for (int i = 0; i < allCols.Length; i++)
            {
                var col = allCols[i].TryCast<Collider>();
                if (col == null || !col.enabled) continue;
                string cn = (col.name ?? "").ToLowerInvariant();
                if (!cn.Contains("bench back") && !cn.Contains("bench seat")) continue;

                Transform parent = col.transform.parent;
                if (parent == null || !parent.name.Equals("Colliders", StringComparison.OrdinalIgnoreCase) || parent.parent == null)
                    continue;
                Transform meshes = parent.parent.Find("Meshes");
                if (meshes == null) continue;

                var mfs = meshes.GetComponentsInChildren<MeshFilter>(false);
                for (int m = 0; m < mfs.Length; m++)
                {
                    var mf = mfs[m];
                    if (mf == null) continue;
                    string mn = (mf.name ?? "").ToLowerInvariant();
                    if (!mn.Contains("metal")) continue;
                    var mr = mf.GetComponent<MeshRenderer>();
                    if (mr == null || !mr.bounds.Intersects(col.bounds)) continue;

                    int id = mf.GetInstanceID();
                    if (!metalMeshesToFix.TryGetValue(id, out var entry))
                    {
                        entry = (mf, new List<Bounds>());
                        metalMeshesToFix[id] = entry;
                    }
                    entry.benchBacks.Add(col.bounds);
                }
            }

            int totalAdjustedVerts = 0;
            foreach (var kv in metalMeshesToFix)
            {
                var (mf, benchBounds) = kv.Value;
                var src = mf.sharedMesh;
                if (src == null || !src.isReadable) continue;

                var verts = src.vertices;
                var norms = src.normals;
                if (verts == null || verts.Length == 0) continue;

                var ltw = mf.transform.localToWorldMatrix;
                var wtl = mf.transform.worldToLocalMatrix;
                var arr = new Vector3[verts.Length];
                for (int v = 0; v < verts.Length; v++) arr[v] = verts[v];

                bool changed = false;
                for (int v = 0; v < arr.Length; v++)
                {
                    Vector3 wp = ltw.MultiplyPoint3x4(arr[v]);
                    for (int b = 0; b < benchBounds.Count; b++)
                    {
                        Bounds bb = benchBounds[b];
                        Bounds exp = bb;
                        exp.Expand(0.035f);
                        if (!exp.Contains(wp)) continue;

                        // Inflate metal strap vertices by 4.5mm outward along the bench backrest thin axis (and slightly upward)
                        // so metal brackets NEVER sit coplanar with wooden slats!
                        Vector3 offset = Vector3.zero;
                        if (bb.size.y < bb.size.x && bb.size.y < bb.size.z)
                        {
                            // Bench Seat (thin along Y)
                            float sy = wp.y >= bb.center.y ? 1f : -1f;
                            offset.y = sy * 0.0045f;
                        }
                        else if (bb.size.x < bb.size.z)
                        {
                            // Bench Back thin along X
                            float sx = wp.x >= bb.center.x ? 1f : -1f;
                            offset.x = sx * 0.0045f;
                        }
                        else
                        {
                            // Bench Back thin along Z
                            float sz = wp.z >= bb.center.z ? 1f : -1f;
                            offset.z = sz * 0.0045f;
                        }

                        // Also push slightly along vertex normal if available for crisp edge bevel separation
                        if (norms != null && v < norms.Length && norms[v].sqrMagnitude > 0.1f)
                        {
                            Vector3 wn = ltw.MultiplyVector(norms[v]).normalized;
                            offset += wn * 0.002f;
                        }

                        arr[v] = wtl.MultiplyPoint3x4(wp + offset);
                        changed = true;
                        totalAdjustedVerts++;
                        break;
                    }
                }

                if (changed)
                {
                    var clone = UnityEngine.Object.Instantiate(src);
                    clone.name = src.name + "_NoZFight";
                    clone.vertices = new Il2CppStructArray<Vector3>(arr);
                    clone.RecalculateBounds();
                    mf.sharedMesh = clone;
                }
            }

            if (totalAdjustedVerts > 0)
                Plugin.LogSource?.LogInfo($"[SceneFixes] Fixed park bench Z-fighting across {metalMeshesToFix.Count} mesh(es) ({totalAdjustedVerts} verts offset).");
        }
        catch (Exception ex)
        {
            Plugin.LogSource?.LogWarning($"[SceneFixes] Bench fix error: {ex.Message}");
        }
    }

    /// <summary>
    /// Lowers directional Sun shadowNormalBias so crisp shafts of real sunlight pass straight through
    /// 3cm 3D see-through bullet holes in walls & doors instead of getting closed up by shadow bias!
    /// </summary>
    private static void TuneSunShadowsForBulletHoles()
    {
        try
        {
            var lights = UnityEngine.Object.FindObjectsOfType(Il2CppType.Of<Light>());
            if (lights == null) return;
            for (int i = 0; i < lights.Length; i++)
            {
                var l = lights[i].TryCast<Light>();
                if (l == null || l.type != LightType.Directional) continue;
                if (l.transform.position.y < -50f) continue; // Skip hidden Showcase Light
                if (l.shadows != LightShadows.None)
                {
                    l.shadowBias = MathF.Min(l.shadowBias, 0.015f);
                    l.shadowNormalBias = MathF.Min(l.shadowNormalBias, 0.03f);
                }
            }
        }
        catch { }
    }

    /// <summary>
    /// Enables crisp real-time soft shadows on the nearest indoor Room Light when a wall or door
    /// next to it receives a 3D see-through bullet hole (capped at 2 active shadowed room lights for locked FPS!),
    /// so realistic light beams & pinhole shadows shine through perforated walls & doors even indoors!
    /// </summary>
    public static void EnableShadowOnNearestRoomLight(Vector3 holePos)
    {
        try
        {
            // Clean dead entries
            for (int i = _perforationShadowLights.Count - 1; i >= 0; i--)
                if (_perforationShadowLights[i] == null || !_perforationShadowLights[i].enabled)
                    _perforationShadowLights.RemoveAt(i);

            var lights = UnityEngine.Object.FindObjectsOfType(Il2CppType.Of<Light>());
            if (lights == null) return;

            Light best = null;
            float bestDist = 7.5f;
            for (int i = 0; i < lights.Length; i++)
            {
                var l = lights[i].TryCast<Light>();
                if (l == null || !l.enabled || l.type != LightType.Point || l.intensity <= 0.1f) continue;
                float d = Vector3.Distance(l.transform.position, holePos);
                if (d < bestDist)
                {
                    bestDist = d;
                    best = l;
                }
            }

            if (best == null) return;
            if (_perforationShadowLights.Contains(best)) return;

            // Cap active dynamic point-light shadows to 2 most recent perforated rooms to keep FPS butter-smooth!
            if (_perforationShadowLights.Count >= 2)
            {
                var oldest = _perforationShadowLights[0];
                if (oldest != null) oldest.shadows = LightShadows.None;
                _perforationShadowLights.RemoveAt(0);
            }

            best.shadows = LightShadows.Soft;
            best.shadowBias = 0.012f;
            best.shadowNormalBias = 0.025f;
            best.shadowNearPlane = 0.12f;
            _perforationShadowLights.Add(best);
        }
        catch { }
    }
}
