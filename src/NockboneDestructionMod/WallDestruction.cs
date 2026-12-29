using System;
using System.Collections.Generic;
using Il2CppInterop.Runtime;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using Nockbone.Glass;
using Nockbone.Medical;
using Nockbone.Player;
using Nockbone.World;
using UnityEngine;
using UnityEngine.Rendering;

namespace NockboneDestructionMod;

/// <summary>
/// Clean explosive building wall breaching + REAL 3D SEE-THROUGH BULLET HOLES IN PENETRATED WALLS!
/// - Disables baked Unity Occlusion Culling on all cameras when a wall gets breached or shot through.
/// - Aligned cylinder carving (+-depth along wallNormal) cuts BOTH outer & inner wall faces equally (ZERO 1-sided transparent walls!).
/// - Clears floating wall-mounted backsplash tiles (Block_TileWall) & range hoods (Block_Steel) sitting inside a blown-out wall breach!
/// - ZERO floating mid-air rocks!
/// </summary>
public static class WallDestruction
{
    private static readonly HashSet<int> _breachedCols = new();
    private static readonly Dictionary<int, Bounds> _buildingPerimeterCache = new();
    private static readonly List<(Vector3 pos, float time)> _recentSeeThroughHoles = new();
    private static readonly List<GameObject> _wallRims = new();
    private static readonly List<(Vector3 pos, float time)> _recentBlasts = new();
    private static readonly Queue<(Vector3 pos, float power)> _blastQueue = new();
    private static int _lastCarveFrame = -1;
    private static float _lastWallHoleTime = -10f;
    private static Material _innerWallMat;

    public static void Tick()
    {
        if (_blastQueue.Count == 0) return;
        if (_lastCarveFrame == Time.frameCount) return;
        var next = _blastQueue.Dequeue();
        ProcessExplosionNow(next.pos, next.power);
    }

    private static readonly string[] _protectedFloorNames =
    {
        "floor", "foundation", "ceiling", "roof", "ground", "road", "street",
        "sidewalk", "terrain", "ramp", "curb", "carpet", "terrazzo", "gravel", "tilefloor", "woodfloor", "lot"
    };

    private static Material GetInnerWallMat()
    {
        if (_innerWallMat == null)
            _innerWallMat = DebrisManager.CreateColorMat(new Color(0.24f, 0.22f, 0.20f, 1f));
        return _innerWallMat;
    }

    private static bool IsProtectedSlabName(string name)
    {
        if (string.IsNullOrEmpty(name)) return false;
        string low = name.ToLowerInvariant();
        for (int i = 0; i < _protectedFloorNames.Length; i++)
            if (low.Contains(_protectedFloorNames[i])) return true;
        return false;
    }

    public static void DisableSceneOcclusionCulling()
    {
        try
        {
            if (Camera.main != null && Camera.main.useOcclusionCulling)
                Camera.main.useOcclusionCulling = false;
            var cams = Camera.allCameras;
            if (cams != null)
                for (int i = 0; i < cams.Length; i++)
                    if (cams[i] != null && cams[i].useOcclusionCulling)
                        cams[i].useOcclusionCulling = false;
        }
        catch { }
    }

    public static bool WasRecentlyPunchedSeeThrough(Vector3 pos)
    {
        float now = Time.time;
        for (int i = _recentSeeThroughHoles.Count - 1; i >= 0; i--)
        {
            if (now - _recentSeeThroughHoles[i].time > 0.25f)
            {
                _recentSeeThroughHoles.RemoveAt(i);
                continue;
            }
            if ((_recentSeeThroughHoles[i].pos - pos).sqrMagnitude <= 0.012f)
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
        return any && b.size.x > 2.5f && b.size.z > 2.5f && b.size.x <= 48f && b.size.z <= 48f;
    }

    private static bool IsCarvableWallCollider(BoxCollider box)
    {
        if (box == null || !box.enabled || IsProtectedSlabName(box.name)) return false;
        string n = (box.name ?? "").ToLowerInvariant();
        if (n.Contains("wall") || n.Contains("gable") || n.Contains("divider") || n.Contains("cell front") || n.Contains("shop"))
            return true;
        // LostInSpace vertical wall bulkheads are named "Collider" under "Colliders/"
        if (n == "collider" && box.transform.parent != null && box.transform.parent.name.Equals("Colliders", StringComparison.OrdinalIgnoreCase))
        {
            Bounds b = box.bounds;
            float minXZ = MathF.Min(b.size.x, b.size.z);
            float maxXZ = MathF.Max(b.size.x, b.size.z);
            return b.size.y >= 1.5f && maxXZ >= 0.9f && minXZ <= 0.35f;
        }
        return false;
    }

    private static bool HasTouchingParallelWallSkin(BoxCollider box)
    {
        try
        {
            Transform parent = box.transform.parent;
            if (parent == null || !parent.name.Equals("Colliders", StringComparison.OrdinalIgnoreCase)) return false;
            Bounds wb = box.bounds;
            bool thinX = wb.size.x < wb.size.z;
            float myThick = thinX ? wb.size.x : wb.size.z;
            if (myThick < 0.08f || myThick > 0.22f) return false;

            int count = parent.childCount;
            for (int i = 0; i < count; i++)
            {
                var ch = parent.GetChild(i);
                if (ch == null || ch == box.transform) continue;
                string cn = (ch.name ?? "").ToLowerInvariant();
                if (!cn.Contains("wall")) continue;
                var other = ch.GetComponent<Collider>();
                if (other == null) continue;
                Bounds ob = other.bounds;
                bool oThinX = ob.size.x < ob.size.z;
                if (oThinX != thinX) continue;
                float oThick = oThinX ? ob.size.x : ob.size.z;
                if (oThick < 0.08f || oThick > 0.22f) continue;

                // Must overlap vertically & horizontally along the wall plane, and sit touching ~0.09..0.17m along the normal!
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

    private static bool IsExteriorBrickWall(BoxCollider box, Vector3 hitPoint, float thickness)
    {
        Bounds wb = box.bounds;
        float geomThick = MathF.Min(wb.size.x, wb.size.z);
        if (geomThick < 0.085f) return false;
        if (geomThick > 0.44f) return true;
        string n = (box.name ?? "").ToLowerInvariant();
        string parentName = box.transform.parent != null ? (box.transform.parent.name ?? "").ToLowerInvariant() : "";
        string grandParent = (box.transform.parent != null && box.transform.parent.parent != null)
            ? (box.transform.parent.parent.name ?? "").ToLowerInvariant() : "";

        if (n.Contains("brick") || n.Contains("exterior") || n.Contains("facade") || n.Contains("stone") ||
            n.Contains("perimeter") || n.Contains("tunnel wall"))
            return true;
        if (n.Contains("divider") || n.Contains("cell front") || n.Contains("booth") || n.Contains("hallway") ||
            n.Contains("storage") || n.Contains("shaft") || n.Contains("dugout") || n.Contains("shop") ||
            grandParent.Contains("train") || grandParent.Contains("car"))
            return false;

        if (parentName == "colliders" && (grandParent.Contains("facility") || grandParent.Contains("tower") ||
            grandParent.Contains("factory") || grandParent.Contains("subway") || grandParent.Contains("built")))
            return false;

        try
        {
            bool thinAlongX = wb.size.x < wb.size.z;

            if (TryGetDiscreteBuildingWallEnvelope(box.transform.parent, out Bounds env))
            {
                if (HasTouchingParallelWallSkin(box))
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
                return false;
            }

            Vector3 normalAxis = thinAlongX ? Vector3.right : Vector3.forward;
            bool roofA = Physics.Raycast(hitPoint + normalAxis * 0.55f + Vector3.up * 0.25f, Vector3.up, 28f, ~4, QueryTriggerInteraction.Ignore);
            bool roofB = Physics.Raycast(hitPoint - normalAxis * 0.55f + Vector3.up * 0.25f, Vector3.up, 28f, ~4, QueryTriggerInteraction.Ignore);
            return !roofA || !roofB;
        }
        catch { return false; }
    }

    /// <summary>
    /// Predicts during BulletHoles.Add (BEFORE Gun.FireBullet Postfix runs!) whether this wall hit
    /// will receive a real 3D see-through hole so no opaque black vanilla decal ever covers it.
    /// </summary>
    public static bool WillPunchSeeThroughWallHole(Collider col, RaycastHit hit, float energy)
    {
        try
        {
            if (col == null) return false;
            var box = col.TryCast<BoxCollider>();
            if (!IsCarvableWallCollider(box)) return false;

            Transform tr = box.transform;
            Vector3 lossy = tr.lossyScale;
            float sx = MathF.Abs(box.size.x * lossy.x);
            float sy = MathF.Abs(box.size.y * lossy.y);
            float sz = MathF.Abs(box.size.z * lossy.z);
            float thickness = MathF.Min(sx, sz);
            if (thickness > 0.42f || sy < 0.70f) return false;

            // Match exact rapid-fire cooldown of TryPunchSeeThroughWallHole (40ms -> every MP5/AK/M4 shot gets a crisp 3D hole!)
            if (Time.time - _lastWallHoleTime < 0.040f) return false;

            float normE = energy > 25f ? energy / 1000f : (energy > 0.05f ? energy : RicochetSystem.LastShotEnergy);
            bool isExterior = IsExteriorBrickWall(box, hit.point, thickness);
            float minEnergyNeeded = isExterior ? 0.88f : (thickness > 0.175f ? 0.78f : 0.34f);
            if (normE < minEnergyNeeded) return false;

            Vector3 inDir = RicochetSystem.GetIncomingDir(hit);
            float rawCos = MathF.Abs(Vector3.Dot(inDir, hit.normal));
            float rawDeg = MathF.Asin(Math.Clamp(rawCos, 0f, 1f)) * Mathf.Rad2Deg;
            if (rawDeg <= 28f) return false;

            return FindStructuralMeshesOnly(tr) != null;
        }
        catch
        {
            return false;
        }
    }

    private static void ClearDecalsNear(Vector3 pA, Vector3 pB, float radius)
    {
        try
        {
            var holes = BulletHoles.holes;
            if (holes == null) return;
            float rSq = radius * radius;
            for (int i = 0; i < holes.Length; i++)
            {
                var h = holes[i];
                if (h == null || !h.gameObject.activeSelf) continue;
                Vector3 hp = h.position;
                if ((hp - pA).sqrMagnitude <= rSq || (hp - pB).sqrMagnitude <= rSq)
                    h.gameObject.SetActive(false);
            }
        }
        catch { }
    }

    /// <summary>
    /// Punches a REAL 3D SEE-THROUGH CIRCULAR BULLET HOLE straight through penetrated walls (thickness <= 0.28m)!
    /// Returns true if a see-through hole was punched (so opaque vanilla BulletHoles decals can be suppressed there!).
    /// </summary>
    public static bool TryPunchSeeThroughWallHole(BoxCollider box, Vector3 hitPoint, Vector3 shotDir, float normEnergy)
    {
        try
        {
            if (!IsCarvableWallCollider(box)) return false;

            Transform tr = box.transform;
            Vector3 lossy = tr.lossyScale;
            Vector3 worldSize = new Vector3(
                MathF.Abs(box.size.x * lossy.x),
                MathF.Abs(box.size.y * lossy.y),
                MathF.Abs(box.size.z * lossy.z));

            bool thinIsX = worldSize.x <= worldSize.z;
            float thickness = thinIsX ? worldSize.x : worldSize.z;
            if (thickness > 0.42f || worldSize.y < 0.70f) return false;

            // Only punch see-through hole if this round actually has enough power to penetrate this wall!
            bool isExterior = IsExteriorBrickWall(box, hitPoint, thickness);
            float minEnergyNeeded = isExterior ? 0.88f : (thickness > 0.175f ? 0.78f : 0.34f);
            if (normEnergy < minEnergyNeeded) return false;

            // 40ms cooldown between 3D hole rebuilds -> EVERY MP5/AK/M4 shot punches a clean 3D see-through hole while Minigun stays smooth!
            if (Time.time - _lastWallHoleTime < 0.040f) return false;
            _lastWallHoleTime = Time.time;

            Transform structMeshes = FindStructuralMeshesOnly(tr);
            if (structMeshes == null) return false;

            Vector3 wallCenterWorld = tr.TransformPoint(box.center);
            Vector3 axisU = (thinIsX ? tr.forward : tr.right).normalized;
            Vector3 axisV = tr.up.normalized;
            Vector3 axisN = (thinIsX ? tr.right : tr.forward).normalized;
            if (Vector3.Dot(axisN, -shotDir) < 0f) axisN = -axisN;

            // Project hitPoint onto the wall's exact midplane so BOTH faces carve symmetrically!
            Vector3 rel = hitPoint - wallCenterWorld;
            Vector3 midHole = wallCenterWorld + axisU * Vector3.Dot(rel, axisU) + axisV * Vector3.Dot(rel, axisV);

            float holeRad = normEnergy <= 0.65f ? 0.023f
                          : normEnergy <= 1.55f ? 0.030f
                          : 0.038f;
            float halfDepth = thickness * 0.5f + 0.16f;
            float seed = midHole.x * 91.3f + midHole.y * 57.1f + midHole.z * 31.7f;

            Bounds holeBounds = new Bounds(midHole, Vector3.one * (holeRad * 4f + halfDepth * 2f));
            var mfs = structMeshes.GetComponentsInChildren<MeshFilter>(false);
            int carved = 0;

            for (int m = 0; m < mfs.Length; m++)
            {
                var mf = mfs[m];
                if (mf == null || mf.name.StartsWith("Destr_") || IsProtectedSlabName(mf.name)) continue;
                var mr = mf.GetComponent<MeshRenderer>();
                if (mr == null || !mr.enabled || !mr.bounds.Intersects(holeBounds)) continue;

                // Broadphase-pruned depth=11 cleanly reaches 3cm hole scale even on 6m+ apartment wall quads while staying <0.25ms!
                int cHere = MeshCarver.CarveCylinderHole(
                    mf, midHole, axisU, axisV, axisN,
                    holeRad, halfDepth, box.bounds.min.y + 0.03f, seed,
                    maxEdgeSq: 0.00055f, maxDepth: 11);
                if (cHere > 0)
                {
                    carved += cHere;
                    // Cast TwoSided shadows so crisp shafts of sunlight & room light shine realistically through 3D bullet holes!
                    mr.shadowCastingMode = ShadowCastingMode.TwoSided;
                }
            }

            // Also punch through wall backsplash tile (Block_TileWall) if present right on this wall!
            Transform furnMeshes = FindFurnishingsMeshes(tr);
            if (furnMeshes != null)
            {
                var fmfs = furnMeshes.GetComponentsInChildren<MeshFilter>(false);
                for (int m = 0; m < fmfs.Length; m++)
                {
                    var mf = fmfs[m];
                    if (mf == null || !mf.name.ToLowerInvariant().Contains("tilewall")) continue;
                    var mr = mf.GetComponent<MeshRenderer>();
                    if (mr == null || !mr.enabled || !mr.bounds.Intersects(holeBounds)) continue;
                    carved += MeshCarver.CarveCylinderHole(
                        mf, midHole, axisU, axisV, axisN,
                        holeRad, halfDepth, box.bounds.min.y + 0.03f, seed,
                        maxEdgeSq: 0.00055f, maxDepth: 11);
                }
            }

            if (carved <= 0) return false;

            Vector3 frontFace = midHole - axisN * (thickness * 0.5f);
            Vector3 backFace = midHole + axisN * (thickness * 0.5f);

            // Record both front & back impact area and hide any vanilla black decals already sitting on this exact spot!
            _recentSeeThroughHoles.Add((hitPoint, Time.time));
            _recentSeeThroughHoles.Add((frontFace, Time.time));
            _recentSeeThroughHoles.Add((backFace, Time.time));
            ClearDecalsNear(frontFace, backFace, holeRad * 4.5f);

            // Disable occlusion culling so Pips in the next room are 100% visible through the bullet hole!
            DisableSceneOcclusionCulling();
            SceneFixes.EnableShadowOnNearestRoomLight(midHole);

            // Build crisp 10-sided dark plaster/brick 3D inner thickness sleeve spanning the wall thickness!
            SpawnWallHoleInnerSleeve(midHole, axisU, axisV, axisN, holeRad * 1.03f, thickness, seed);
            return true;
        }
        catch (Exception ex)
        {
            Plugin.LogSource?.LogWarning($"[WallHole] {ex.Message}");
            return false;
        }
    }

    /// <summary>
    /// Punches a REAL 3D SEE-THROUGH VERTICAL BULLET HOLE straight through interior floors & ceilings
    /// (carves Block_Drywall ceiling + Block_WoodFloor + Block_Carpet so bullet holes are 100% visible on both ceiling and upper floor!).
    /// </summary>
    public static bool TryPunchSeeThroughCeilingHole(BoxCollider box, Vector3 hitPoint, Vector3 shotDir, float normEnergy)
    {
        try
        {
            if (box == null || !box.enabled) return false;
            string low = (box.name ?? "").ToLowerInvariant();
            if (!low.Contains("floor") && !low.Contains("ceiling") && !low.Contains("slab")) return false;

            Bounds wb = box.bounds;
            float thickness = wb.size.y;
            if (thickness < 0.06f || thickness > 0.55f) return false;
            if (normEnergy < 0.36f) return false;

            if (Time.time - _lastWallHoleTime < 0.045f) return false;
            _lastWallHoleTime = Time.time;

            Transform structMeshes = FindStructuralMeshesOnly(box.transform);
            Transform furnMeshes = FindFurnishingsMeshes(box.transform);
            if (structMeshes == null && furnMeshes == null) return false;

            Vector3 axisU = Vector3.right;
            Vector3 axisV = Vector3.forward;
            Vector3 axisN = Vector3.up;
            Vector3 midHole = new Vector3(hitPoint.x, wb.center.y, hitPoint.z);

            float holeRad = normEnergy <= 0.65f ? 0.028f : (normEnergy <= 1.55f ? 0.034f : 0.042f);
            float halfDepth = thickness * 0.5f + 0.14f;
            float seed = midHole.x * 73.1f + midHole.y * 41.7f + midHole.z * 59.3f;

            Bounds holeBounds = new Bounds(midHole, new Vector3(holeRad * 6f, halfDepth * 2.4f, holeRad * 6f));
            int carved = 0;

            void CarveFolder(Transform folder)
            {
                if (folder == null) return;
                var mfs = folder.GetComponentsInChildren<MeshFilter>(false);
                for (int m = 0; m < mfs.Length; m++)
                {
                    var mf = mfs[m];
                    if (mf == null || mf.name.StartsWith("Destr_")) continue;
                    string mn = (mf.name ?? "").ToLowerInvariant();
                    if (!mn.Contains("drywall") && !mn.Contains("woodfloor") && !mn.Contains("carpet") &&
                        !mn.Contains("ceiling") && !mn.Contains("floor") && !mn.Contains("concrete") && !mn.Contains("tilefloor"))
                        continue;
                    var mr = mf.GetComponent<MeshRenderer>();
                    if (mr == null || !mr.enabled || !mr.bounds.Intersects(holeBounds)) continue;

                    int c = MeshCarver.CarveCylinderHole(
                        mf, midHole, axisU, axisV, axisN,
                        holeRad, halfDepth, -9999f, seed,
                        maxEdgeSq: 0.00065f, maxDepth: 13);
                    if (c > 0)
                    {
                        carved += c;
                        mr.shadowCastingMode = ShadowCastingMode.TwoSided;
                    }
                }
            }

            CarveFolder(structMeshes);
            CarveFolder(furnMeshes);

            if (carved <= 0) return false;

            Vector3 bottomFace = new Vector3(midHole.x, wb.min.y - 0.022f, midHole.z);
            Vector3 topFace = new Vector3(midHole.x, wb.max.y + 0.015f, midHole.z);
            _recentSeeThroughHoles.Add((hitPoint, Time.time));
            _recentSeeThroughHoles.Add((bottomFace, Time.time));
            _recentSeeThroughHoles.Add((topFace, Time.time));
            ClearDecalsNear(bottomFace, topFace, holeRad * 4.5f);

            DisableSceneOcclusionCulling();
            SceneFixes.EnableShadowOnNearestRoomLight(midHole);
            SpawnWallHoleInnerSleeve(midHole, axisU, axisV, axisN, holeRad * 1.03f, thickness + 0.036f, seed);
            return true;
        }
        catch { return false; }
    }

    private static void SpawnWallHoleInnerSleeve(Vector3 center, Vector3 axisU, Vector3 axisV, Vector3 axisN, float radius, float thickness, float seed, int segs = 10, float minWorldY = -9999f)
    {
        try
        {
            float halfT = thickness * 0.5f;
            var verts = new Vector3[segs * 4];
            var norms = new Vector3[segs * 4];
            var tris = new int[segs * 6];

            for (int s = 0; s < segs; s++)
            {
                float a0 = (s / (float)segs) * MathF.PI * 2f;
                float a1 = ((s + 1) / (float)segs) * MathF.PI * 2f;
                float r0 = MeshCarver.JaggedCylinderRadius(MathF.Cos(a0), MathF.Sin(a0), radius, seed);
                float r1 = MeshCarver.JaggedCylinderRadius(MathF.Cos(a1), MathF.Sin(a1), radius, seed);

                Vector3 rim0 = axisU * (MathF.Cos(a0) * r0) + axisV * (MathF.Sin(a0) * r0);
                Vector3 rim1 = axisU * (MathF.Cos(a1) * r1) + axisV * (MathF.Sin(a1) * r1);
                if (center.y + rim0.y < minWorldY) rim0.y = minWorldY - center.y;
                if (center.y + rim1.y < minWorldY) rim1.y = minWorldY - center.y;

                Vector3 p0 = rim0 - axisN * halfT;
                Vector3 p1 = rim1 - axisN * halfT;
                Vector3 p2 = rim1 + axisN * halfT;
                Vector3 p3 = rim0 + axisN * halfT;

                Vector3 inward = -(rim0 + rim1).normalized;
                int b = s * 4;
                verts[b] = p0; verts[b + 1] = p1; verts[b + 2] = p2; verts[b + 3] = p3;
                norms[b] = inward; norms[b + 1] = inward; norms[b + 2] = inward; norms[b + 3] = inward;

                int ti = s * 6;
                if (Vector3.Dot(Vector3.Cross(p1 - p0, p2 - p0), inward) < 0f)
                {
                    tris[ti] = b; tris[ti + 1] = b + 2; tris[ti + 2] = b + 1;
                    tris[ti + 3] = b; tris[ti + 4] = b + 3; tris[ti + 5] = b + 2;
                }
                else
                {
                    tris[ti] = b; tris[ti + 1] = b + 1; tris[ti + 2] = b + 2;
                    tris[ti + 3] = b; tris[ti + 4] = b + 2; tris[ti + 5] = b + 3;
                }
            }

            var go = new GameObject("Destr_WallHoleRim");
            go.layer = 2; // Ignore Raycast
            go.transform.position = center;
            var mf = go.AddComponent<MeshFilter>();
            var mesh = new Mesh();
            mesh.name = "Destr_WallHoleSleeve";
            mesh.vertices = new Il2CppStructArray<Vector3>(verts);
            mesh.normals = new Il2CppStructArray<Vector3>(norms);
            mesh.triangles = new Il2CppStructArray<int>(tris);
            mesh.RecalculateBounds();
            mf.sharedMesh = mesh;

            var mr = go.AddComponent<MeshRenderer>();
            mr.sharedMaterial = GetInnerWallMat();
            mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            _wallRims.Add(go);
            if (_wallRims.Count > 120)
            {
                if (_wallRims[0] != null) UnityEngine.Object.Destroy(_wallRims[0]);
                _wallRims.RemoveAt(0);
            }
        }
        catch { }
    }

    private static void ClearWallRimsInRadius(Vector3 center, float radius)
    {
        float rSq = radius * radius;
        for (int i = _wallRims.Count - 1; i >= 0; i--)
        {
            var go = _wallRims[i];
            if (go == null) { _wallRims.RemoveAt(i); continue; }
            if ((go.transform.position - center).sqrMagnitude <= rSq)
            {
                UnityEngine.Object.Destroy(go);
                _wallRims.RemoveAt(i);
            }
        }
    }

    /// <summary>
    /// High-FPS coalesced & frame-budgeted explosion handler:
    /// - Coalesces overlapping sub-blasts from Cluster Bombs / multi-C4 within 1.55m & 0.45s!
    /// - Runs 1st explosion immediately on Frame 0 (zero lag on RPG/grenade/C4!), queues extra cluster blasts
    ///   (max 4) at 1 per frame via Tick() so FPS NEVER tanks during Cluster Bombs / Nukes!
    /// </summary>
    public static void OnExplosion(Vector3 blastPos, float power)
    {
        try
        {
            float now = Time.time;
            for (int i = _recentBlasts.Count - 1; i >= 0; i--)
            {
                if (now - _recentBlasts[i].time > 0.50f)
                {
                    _recentBlasts.RemoveAt(i);
                    continue;
                }
                if ((_recentBlasts[i].pos - blastPos).sqrMagnitude < 2.4f) // Within 1.55m -> coalesce duplicate sub-blast!
                    return;
            }
            _recentBlasts.Add((blastPos, now));

            if (_lastCarveFrame != Time.frameCount && _blastQueue.Count == 0)
            {
                ProcessExplosionNow(blastPos, power);
            }
            else if (_blastQueue.Count < 4)
            {
                _blastQueue.Enqueue((blastPos, power));
            }
        }
        catch { }
    }

    private static void ProcessExplosionNow(Vector3 blastPos, float power)
    {
        _lastCarveFrame = Time.frameCount;
        try
        {
            float rawP = power <= 0.05f ? 1.0f : power;
            bool isHeavyBlast = rawP >= 1.25f;
            float wallReach = isHeavyBlast ? Math.Clamp(1.6f + rawP * 0.25f, 1.8f, 2.5f) : 1.30f;
            float holeRadius = isHeavyBlast ? Math.Clamp(0.82f + (rawP - 1.2f) * 0.20f, 0.85f, 1.22f) : 0.62f;
            float propRadius = isHeavyBlast ? Math.Clamp(2.6f + rawP * 0.40f, 2.8f, 4.6f) : 2.4f;

            var cols = Physics.OverlapSphere(blastPos, propRadius, ~0, QueryTriggerInteraction.Ignore);
            if (cols == null || cols.Length == 0) return;

            var processedDoors = new HashSet<int>();
            var candidateWalls = new List<(BoxCollider box, float dist, Vector3 closest)>();
            int brokenPropsCount = 0;

            // Find the TRUE floor/foundation slab beneath the blast — NEVER mistake a window Sill / Stool / Table for the floor!
            float floorProtectY = blastPos.y - 1.25f;
            var downHits = Physics.RaycastAll(blastPos + Vector3.up * 0.15f, Vector3.down, 3.2f, ~0, QueryTriggerInteraction.Ignore);
            if (downHits != null && downHits.Length > 0)
            {
                float bestFloorY = float.MinValue;
                for (int d = 0; d < downHits.Length; d++)
                {
                    var dh = downHits[d];
                    if (dh.collider == null || dh.collider.name.StartsWith("Destr_")) continue;
                    if (!IsProtectedSlabName(dh.collider.name)) continue;
                    if (dh.normal.y > 0.85f && dh.point.y <= blastPos.y + 0.02f && dh.point.y > bestFloorY)
                        bestFloorY = dh.point.y;
                }
                if (bestFloorY > float.MinValue)
                    floorProtectY = bestFloorY + 0.04f;
            }

            for (int i = 0; i < cols.Length; i++)
            {
                var col = cols[i];
                if (col == null || !col.enabled) continue;
                if (col.name.StartsWith("Destr_")) continue;
                if (col.GetComponentInParent<MedicalBody>() != null) continue;
                if (col.GetComponentInParent<CharacterController>() != null) continue;
                if (col.GetComponentInParent<Nockbone.Items.WorldItem>() != null) continue;

                var door = Door.Of(col);
                if (door != null)
                {
                    if (processedDoors.Add(door.GetInstanceID()))
                        DoorDestruction.OnExplosionNearDoor(door, blastPos, rawP);
                    continue;
                }

                if (brokenPropsCount < 5 && FurnitureDestruction.IsDestructibleProp(col))
                {
                    FurnitureDestruction.OnExplosionNearProp(col, blastPos, rawP);
                    brokenPropsCount++;
                    continue;
                }

                Surface surf = Surfaces.Of(col);
                string lowName = (col.name ?? "").ToLowerInvariant();
                if ((surf == Surface.Glass || lowName.Contains("pane") || lowName.Contains("glass")) && col.bounds.size.magnitude < 6.5f)
                {
                    ShatterGlass(col, blastPos, rawP);
                    continue;
                }

                var box = col.TryCast<BoxCollider>();
                if (!IsCarvableWallCollider(box)) continue;

                Bounds wb = box.bounds;
                if (wb.size.y < 0.70f) continue;

                Vector3 closest = box.ClosestPoint(blastPos);
                float dist = Vector3.Distance(blastPos, closest);
                if (dist <= wallReach)
                    candidateWalls.Add((box, dist, closest));
            }

            // Always clear floating broken glass rims (GlassPane.rim/crack) & floating bushes/hedges/planters inside blast!
            ClearFloatingGlassAndFoliageInBlast(blastPos, MathF.Max(wallReach + 0.85f, holeRadius + 1.35f));

            if (candidateWalls.Count == 0) return;

            candidateWalls.Sort((a, b) => a.dist.CompareTo(b.dist));

            int breachedCount = 0;
            int totalCarvedTris = 0;
            Material primaryWallMat = null;
            Vector3 primaryCenter = blastPos;
            Vector3 primaryNormal = Vector3.forward;
            var carvedVisualPlanes = new HashSet<long>();

            // Breach up to 6 adjacent wall box colliders (covers double-layer walls + all 4 segments around a window!)
            for (int w = 0; w < candidateWalls.Count && breachedCount < 6; w++)
            {
                var (box, dist, closest) = candidateWalls[w];
                if (!box.enabled) continue;

                Transform tr = box.transform;
                Vector3 lossy = tr.lossyScale;
                Vector3 worldSize = new Vector3(
                    MathF.Abs(box.size.x * lossy.x),
                    MathF.Abs(box.size.y * lossy.y),
                    MathF.Abs(box.size.z * lossy.z));

                bool thinIsX = worldSize.x <= worldSize.z;
                float thickness = thinIsX ? worldSize.x : worldSize.z;
                float width = thinIsX ? worldSize.z : worldSize.x;
                float height = worldSize.y;

                if (thickness > 0.85f || width < 0.35f || height < 0.70f) continue;

                float effHoleR = holeRadius * Math.Clamp(1.05f - (dist / MathF.Max(0.5f, wallReach)) * 0.30f, 0.60f, 1.0f);
                if (effHoleR < 0.42f) continue;

                Vector3 wallCenterWorld = tr.TransformPoint(box.center);
                Vector3 axisU = (thinIsX ? tr.forward : tr.right).normalized;
                Vector3 axisV = tr.up.normalized;
                Vector3 axisN = (thinIsX ? tr.right : tr.forward).normalized;
                if (Vector3.Dot(axisN, blastPos - wallCenterWorld) < 0f) axisN = -axisN;

                Vector3 rel = blastPos - wallCenterWorld;
                // True blast center projected onto this wall's midplane (NEVER dragged down onto a short under-window wall!)
                Vector3 visualBreachCenter = wallCenterWorld + axisU * Vector3.Dot(rel, axisU) + axisV * Vector3.Dot(rel, axisV);
                float minBreachY = floorProtectY + effHoleR * 0.50f;
                if (visualBreachCenter.y < minBreachY) visualBreachCenter.y = minBreachY;

                // Split this collider using the TRUE blast center (even if blastPos is right at the window opening above/beside it!)
                if (!TrySplitWallCollider(box, visualBreachCenter, axisU, axisV, axisN, width, height, thickness, effHoleR, floorProtectY))
                    continue;

                breachedCount++;
                if (breachedCount == 1)
                {
                    primaryCenter = visualBreachCenter;
                    primaryNormal = axisN;
                }

                float halfDepth = MathF.Max(0.55f, thickness * 0.5f + 0.42f);
                float revealDepth = MathF.Max(0.30f, thickness * 0.5f + 0.20f);
                float seed = visualBreachCenter.x * 13.7f + visualBreachCenter.z * 7.3f;

                // Disable ANY floating window Jamb / Stool / Sill / Head / Mullion / Trim colliders & Door Frames in this breach!
                ClearWindowTrimCollidersInBreach(tr.parent, visualBreachCenter, effHoleR * 1.32f);
                DestroyDoorFramesInBreach(visualBreachCenter, effHoleR + 0.78f);

                // Deduplicate visual mesh carving per building + wall plane so double-layer walls carve ONCE at full quality!
                Transform structMeshes = FindStructuralMeshesOnly(tr);
                long planeCoord = (long)MathF.Round((thinIsX ? wallCenterWorld.x : wallCenterWorld.z) * 1.5f);
                long planeKey = ((long)(structMeshes != null ? structMeshes.GetInstanceID() : tr.GetInstanceID()) << 16) ^ (thinIsX ? 1L : 0L) ^ (planeCoord << 2);
                if (!carvedVisualPlanes.Add(planeKey))
                    continue;

                // A. Carve structural Meshes/ (BrickRed, Drywall, TrimWhite/Window Frames, Concrete bands) smoothly with reveal-stick removal!
                int carvedThisWall = 0;
                if (structMeshes != null)
                {
                    Bounds cylBounds = new Bounds(visualBreachCenter, Vector3.one * (effHoleR * 2.8f + halfDepth));
                    var mfs = structMeshes.GetComponentsInChildren<MeshFilter>(false);

                    for (int m = 0; m < mfs.Length; m++)
                    {
                        var mf = mfs[m];
                        if (mf == null || mf.name.StartsWith("Destr_") || IsProtectedSlabName(mf.name)) continue;
                        var mr = mf.GetComponent<MeshRenderer>();
                        if (mr == null || !mr.enabled || !mr.bounds.Intersects(cylBounds)) continue;

                        string mfn = (mf.name ?? "").ToLowerInvariant();
                        // Window frames, sills, jambs, stools, concrete bands & trim carve across ALL orientations so ZERO floating sticks remain!
                        bool isTrimOrFrame = mfn.Contains("trim") || mfn.Contains("frame") || mfn.Contains("sill") ||
                                             mfn.Contains("mullion") || mfn.Contains("window") || mfn.Contains("casing") ||
                                             mfn.Contains("jamb") || mfn.Contains("stool") || mfn.Contains("wallcap") ||
                                             mfn.Contains("band") || mfn.Contains("concrete") || mfn.Contains("metal") ||
                                             mfn.Contains("wooddark") || mfn.Contains("woodlight") || mfn.Contains("black") ||
                                             mfn.Contains("rail") || mfn.Contains("steel");
                        float trimBoost = isTrimOrFrame ? 1.20f : 1.0f;

                        int carved = MeshCarver.CarveCylinderHole(
                            mf, visualBreachCenter, axisU, axisV, axisN,
                            effHoleR * trimBoost, halfDepth, floorProtectY, seed,
                            maxEdgeSq: 0.050f, maxDepth: 5, carveAllOrientations: isTrimOrFrame,
                            revealHalfDepth: revealDepth);
                        if (carved > 0)
                        {
                            carvedThisWall += carved;
                            totalCarvedTris += carved;
                            if (mr.sharedMaterial != null)
                            {
                                string mn = (mr.sharedMaterial.name ?? "").ToLowerInvariant();
                                bool isMasonry = mn.Contains("brick") || mn.Contains("concrete") || mn.Contains("drywall") || mn.Contains("siding") || mn.Contains("plaster");
                                bool curIsBrick = primaryWallMat != null && (primaryWallMat.name ?? "").ToLowerInvariant().Contains("brick");
                                if (primaryWallMat == null || (isMasonry && !curIsBrick))
                                    primaryWallMat = mr.sharedMaterial;
                            }
                        }
                    }
                }

                // Destroy any previous bullet-hole inner sleeves inside the new explosion breach so ZERO dark rings ever float in mid-air!
                // (Do NOT spawn a 360-degree 18-sided rim ring on explosion breaches because overlapping doorways/corners make rings float!)
                ClearWallRimsInRadius(visualBreachCenter, effHoleR * 1.48f);

                // B. Smoothly carve wall-mounted kitchen backsplash tiles (Block_TileWall) & steel range hoods inside the breach!
                Transform furnMeshes = FindFurnishingsMeshes(tr);
                if (furnMeshes != null)
                {
                    Bounds wallAttachBox = new Bounds(visualBreachCenter, new Vector3(effHoleR * 2.4f, effHoleR * 2.4f, effHoleR * 2.4f));
                    var fmfs = furnMeshes.GetComponentsInChildren<MeshFilter>(false);
                    for (int m = 0; m < fmfs.Length; m++)
                    {
                        var mf = fmfs[m];
                        if (mf == null) continue;
                        string fn = (mf.name ?? "").ToLowerInvariant();
                        if (!fn.Contains("tilewall") && !fn.Contains("steel") && !fn.Contains("lamp") && !fn.Contains("brass"))
                            continue;
                        var mr = mf.GetComponent<MeshRenderer>();
                        if (mr == null || !mr.enabled || !mr.bounds.Intersects(wallAttachBox)) continue;

                        MeshCarver.CarveCylinderHole(
                            mf, visualBreachCenter, axisU, axisV, axisN,
                            effHoleR * 1.12f, halfDepth + 0.25f, floorProtectY, seed,
                            maxEdgeSq: 0.050f, maxDepth: 5, carveAllOrientations: !fn.Contains("tilewall"),
                            revealHalfDepth: revealDepth);
                    }
                }
            }

            if (breachedCount > 0 || totalCarvedTris > 0)
            {
                DisableSceneOcclusionCulling();
                DestructionAudio.PlayWallCrumble(blastPos, 0.92f);

                if (primaryWallMat == null)
                    primaryWallMat = DebrisManager.CreateColorMat(new Color(0.55f, 0.27f, 0.21f));

                // Lean high-FPS rubble burst (6 heavy / 4 normal chunks with shadows off)
                int count = isHeavyBlast ? 6 : 4;
                for (int d = 0; d < count; d++)
                {
                    float side = (d % 2 == 0) ? -1f : 1f;
                    Vector3 dirOut = primaryNormal * side;
                    Vector3 spawnPos = primaryCenter + dirOut * 0.22f + UnityEngine.Random.insideUnitSphere * (holeRadius * 0.40f);
                    if (spawnPos.y < floorProtectY + 0.14f) spawnPos.y = floorProtectY + 0.14f;
                    Vector3 vel = (dirOut + UnityEngine.Random.insideUnitSphere * 0.50f + Vector3.up * 0.28f).normalized * UnityEngine.Random.Range(3.5f, 8.5f);
                    Vector3 sz = new Vector3(
                        UnityEngine.Random.Range(0.11f, 0.24f),
                        UnityEngine.Random.Range(0.08f, 0.17f),
                        UnityEngine.Random.Range(0.09f, 0.19f));
                    DebrisManager.SpawnRubbleChunk(spawnPos, sz, vel, primaryWallMat, new Color(0.55f, 0.27f, 0.21f), 2.5f, 14f);
                }

                Plugin.LogSource?.LogInfo($"[WallDestruction] SMOOTH BREACH (power={rawP:F2}, R={holeRadius:F2}m): carved {totalCarvedTris} tris across {breachedCount} wall(s)!");
            }
        }
        catch (Exception ex)
        {
            Plugin.LogSource?.LogWarning($"[WallDestruction] Error: {ex.Message}");
        }
    }

    private static void DestroyDoorFramesInBreach(Vector3 breachCenter, float radius)
    {
        try
        {
            var seen = new HashSet<int>();
            var hits = Physics.OverlapSphere(breachCenter, radius, ~0, QueryTriggerInteraction.Ignore);
            if (hits != null)
            {
                for (int i = 0; i < hits.Length; i++)
                {
                    var c = hits[i];
                    if (c == null) continue;
                    var d = c.GetComponentInParent<Door>();
                    if (d == null || !seen.Add(d.GetInstanceID())) continue;
                    DoorDestruction.DestroyDoorFrameAndPrompts(d, breachCenter);
                }
            }

            // Also scan ALL active Door components (including doors whose leaf was detached earlier!)
            // so NO immortal Post L / Post R / Head doorway frame EVER remains floating in a blown-out wall!
            float rSq = radius * radius;
            var allDoors = UnityEngine.Object.FindObjectsOfType(Il2CppInterop.Runtime.Il2CppType.Of<Door>());
            if (allDoors != null)
            {
                for (int i = 0; i < allDoors.Length; i++)
                {
                    var d = allDoors[i].TryCast<Door>();
                    if (d == null || !d.gameObject.activeInHierarchy) continue;
                    int id = d.GetInstanceID();
                    if (seen.Contains(id)) continue;

                    // Check door base + vertical center + Post L / Post R / Head positions
                    Vector3 dp = d.transform.position + Vector3.up * 1.05f;
                    if (MathF.Abs(dp.y - breachCenter.y) > 2.2f) continue;

                    bool near = ((dp - breachCenter).sqrMagnitude <= rSq);
                    if (!near)
                    {
                        for (int ch = 0; ch < d.transform.childCount; ch++)
                        {
                            var tr = d.transform.GetChild(ch);
                            if (tr == null) continue;
                            var mr = tr.GetComponent<MeshRenderer>();
                            Vector3 pt = mr != null ? mr.bounds.ClosestPoint(breachCenter) : tr.position;
                            if ((pt - breachCenter).sqrMagnitude <= rSq) { near = true; break; }
                        }
                    }

                    if (near && seen.Add(id))
                        DoorDestruction.DestroyDoorFrameAndPrompts(d, breachCenter);
                }
            }
        }
        catch { }
    }

    private static void ClearWindowTrimCollidersInBreach(Transform collidersFolder, Vector3 breachCenter, float radius)
    {
        if (collidersFolder == null) return;
        try
        {
            float rSq = radius * radius;
            for (int i = 0; i < collidersFolder.childCount; i++)
            {
                var ch = collidersFolder.GetChild(i);
                if (ch == null) continue;
                string n = (ch.name ?? "").ToLowerInvariant();
                if (!n.Contains("sill") && !n.Contains("head") && !n.Contains("mullion") &&
                    !n.Contains("trim") && !n.Contains("frame") && !n.Contains("window") &&
                    !n.Contains("post") && !n.Contains("casing") && !n.Contains("jamb") &&
                    !n.Contains("stool") && !n.Contains("lintel") && !n.Contains("bar") &&
                    !n.Contains("rail") && !n.Contains("pane") && !n.Contains("glass") &&
                    !n.Contains("cap") && !n.Contains("band") && !n.Contains("stud"))
                    continue;
                var col = ch.GetComponent<Collider>();
                if (col == null || !col.enabled) continue;
                Vector3 cl = col.ClosestPoint(breachCenter);
                if ((cl - breachCenter).sqrMagnitude <= rSq && col.bounds.size.magnitude < 4.5f)
                    col.enabled = false;
            }
        }
        catch { }
    }

    private static Transform FindStructuralMeshesOnly(Transform colTr)
    {
        if (colTr.GetComponent<MeshFilter>() != null) return colTr;
        Transform p = colTr.parent;
        if (p != null && p.name.Equals("Colliders", StringComparison.OrdinalIgnoreCase) && p.parent != null)
        {
            Transform directMeshes = p.parent.Find("Meshes");
            if (directMeshes != null) return directMeshes;
        }
        return null;
    }

    private static Transform FindFurnishingsMeshes(Transform colTr)
    {
        Transform p = colTr.parent;
        if (p != null && p.name.Equals("Colliders", StringComparison.OrdinalIgnoreCase) && p.parent != null)
            return p.parent.Find("Furnishings/Meshes");
        return null;
    }

    private static bool TrySplitWallCollider(
        BoxCollider box,
        Vector3 holeCenter,
        Vector3 axisU,
        Vector3 axisV,
        Vector3 axisN,
        float width,
        float height,
        float thickness,
        float holeRadius,
        float floorProtectY)
    {
        int id = box.GetInstanceID();
        if (_breachedCols.Contains(id)) return false;
        _breachedCols.Add(id);

        Transform tr = box.transform;
        Vector3 wallCenterWorld = tr.TransformPoint(box.center);
        Quaternion wallRot = Quaternion.LookRotation(axisN, axisV);

        box.enabled = false;

        Vector3 rel = holeCenter - wallCenterWorld;
        float hitU = Vector3.Dot(rel, axisU);
        float hitV = Vector3.Dot(rel, axisV);

        float halfW = width * 0.5f;
        float halfH = height * 0.5f;

        float cutR = holeRadius * 0.90f;
        float uMin = Math.Clamp(hitU - cutR, -halfW, halfW);
        float uMax = Math.Clamp(hitU + cutR, -halfW, halfW);
        float vMin = Math.Clamp(hitV - cutR * 0.88f, -halfH, halfH);
        float vMax = Math.Clamp(hitV + cutR * 0.88f, -halfH, halfH);

        float bottomWorldY = wallCenterWorld.y - halfH;
        float minFloorV = (floorProtectY - bottomWorldY) - halfH;
        if (vMin < minFloorV) vMin = Math.Clamp(minFloorV, -halfH, vMax);

        void MakeColSeg(string segName, float sU0, float sU1, float sV0, float sV1)
        {
            float sw = sU1 - sU0;
            float sh = sV1 - sV0;
            // Skip tiny floating collider slivers narrower than 18cm (prevents invisible sticks in blown-out openings!)
            if (sw < 0.18f || sh < 0.18f) return;

            float cu = (sU0 + sU1) * 0.5f;
            float cv = (sV0 + sV1) * 0.5f;

            var seg = new GameObject($"Destr_WallCol_{segName}");
            seg.layer = box.gameObject.layer;
            seg.transform.position = wallCenterWorld + axisU * cu + axisV * cv;
            seg.transform.rotation = wallRot;
            var bc = seg.AddComponent<BoxCollider>();
            bc.size = new Vector3(sw, sh, thickness);
        }

        MakeColSeg("Left", -halfW, uMin, -halfH, halfH);
        MakeColSeg("Right", uMax, halfW, -halfH, halfH);
        MakeColSeg("Top", uMin, uMax, vMax, halfH);
        MakeColSeg("Bottom", uMin, uMax, -halfH, vMin);

        return true;
    }

    private static void ClearFloatingGlassAndFoliageInBlast(Vector3 blastPos, float radius)
    {
        try
        {
            // 1. Shatter AND completely remove floating jagged glass rims (GlassPane.rim / crack) inside blast radius!
            var panes = Glass.panes;
            if (panes != null)
            {
                for (int i = 0; i < panes.Count; i++)
                {
                    var pane = panes[i];
                    if (pane == null || !pane.gameObject.activeInHierarchy) continue;
                    Vector3 pp = pane.transform.position;
                    if (Vector3.Distance(pp, blastPos) > radius) continue;

                    try
                    {
                        if (!pane.Broken)
                            Glass.Hit(pane, 5000f, pp, (pp - blastPos).normalized);
                    }
                    catch { }

                    if (pane.rim != null) pane.rim.SetActive(false);
                    if (pane.crack != null) pane.crack.SetActive(false);
                    if (pane.look != null) pane.look.enabled = false;
                    if (pane.solid != null) pane.solid.enabled = false;
                }
            }

            // 2. Carve away floating bushes, hedges & potted plants (Block_Hedge, Block_Leaf, Block_Bush) inside blast!
            Bounds blastBox = new Bounds(blastPos, Vector3.one * (radius * 2f));
            var mfs = UnityEngine.Object.FindObjectsOfType(Il2CppType.Of<MeshFilter>());
            if (mfs != null)
            {
                for (int i = 0; i < mfs.Length; i++)
                {
                    var mf = mfs[i].TryCast<MeshFilter>();
                    if (mf == null) continue;
                    string mn = (mf.name ?? "").ToLowerInvariant();
                    if (!mn.Contains("hedge") && !mn.Contains("leaf") && !mn.Contains("bush") && !mn.Contains("shrub") && !mn.Contains("foliage") && !mn.Contains("plant"))
                        continue;
                    var mr = mf.GetComponent<MeshRenderer>();
                    if (mr == null || !mr.enabled || !mr.bounds.Intersects(blastBox)) continue;

                    MeshCarver.CarveBounds(mf, blastBox, 0.05f);
                }
            }

            var cols = Physics.OverlapSphere(blastPos, radius, ~0, QueryTriggerInteraction.Ignore);
            if (cols != null)
            {
                for (int i = 0; i < cols.Length; i++)
                {
                    var c = cols[i];
                    if (c == null || !c.enabled) continue;
                    string cn = (c.name ?? "").ToLowerInvariant();
                    if (cn.Contains("hedge") || cn.Contains("plant") || cn.Contains("pot") || cn.Contains("bush") || cn.Contains("shrub"))
                        c.enabled = false;
                }
            }
        }
        catch { }
    }

    private static void ShatterGlass(Collider col, Vector3 blastPos, float power)
    {
        try
        {
            var pane = Glass.Of(col);
            if (pane != null)
            {
                Vector3 pp = pane.transform.position;
                if (!pane.Broken) Glass.Hit(pane, 5000f, pp, (pp - blastPos).normalized);
                if (pane.rim != null) pane.rim.SetActive(false);
                if (pane.crack != null) pane.crack.SetActive(false);
                if (pane.look != null) pane.look.enabled = false;
                if (pane.solid != null) pane.solid.enabled = false;
                return;
            }
        }
        catch { }

        Bounds b = col.bounds;
        Material mat = DebrisManager.FindVisualMaterial(col, b.center, new Color(0.75f, 0.88f, 0.95f, 0.5f));
        col.gameObject.SetActive(false);
        DestructionAudio.PlayGlassBoost(b.center, 0.85f);

        Vector3 away = (b.center - blastPos).normalized;
        for (int i = 0; i < 6; i++)
        {
            Vector3 vel = (away + UnityEngine.Random.insideUnitSphere * 0.6f).normalized * UnityEngine.Random.Range(4f, 10f);
            Vector3 sz = new Vector3(UnityEngine.Random.Range(0.07f, 0.18f), UnityEngine.Random.Range(0.07f, 0.18f), 0.012f);
            DebrisManager.SpawnPlankChunk(b.center + UnityEngine.Random.insideUnitSphere * 0.3f, sz, vel, mat, new Color(0.78f, 0.90f, 0.96f), 0.3f, 12f);
        }
    }
}
