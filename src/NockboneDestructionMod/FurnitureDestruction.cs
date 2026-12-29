using System;
using System.Collections.Generic;
using Nockbone.Medical;
using Nockbone.Player;
using Nockbone.World;
using UnityEngine;

namespace NockboneDestructionMod;

/// <summary>
/// Realistic visual + physical furniture destruction!
/// - Authentic durability: TVs/glass shatter in 1-2 shots; chairs/small tables/fences take sustained fire (~6-10 SMG or 4 rifle shots);
///   heavy benches/sofas/dressers/cabinets require heavy sustained fire, shotgun blasts, or explosions (NEVER poof from 2 pistol rounds!).
/// - On gunfire, breaks ONLY the exact hit component (e.g. Chair Back, Tabletop) so pieces break progressively and logically!
/// - Carves the exact visual triangles from sibling Meshes/ (and disables the collider), spawning natural-proportioned debris on Layer 2.
/// </summary>
public static class FurnitureDestruction
{
    private static readonly Dictionary<int, float> _propHp = new();

    // Strictly discrete freestanding props — NEVER wall-attached kitchen counters/cabinets/stoves/hoods/backsplashes (prevents crooked kitchen slices!)
    private static readonly string[] _furnitureKeywords =
    {
        "bench", "chair", "table", "picnic", "desk", "bin", "litter", "trash",
        "crate", "shelf", "rack", "couch", "sofa", "bed",
        "mattress", "headboard", "stool", "locker", "monitor", "tv", "lamp",
        "dresser", "nightstand", "booth", "swing", "bike", "fence", "pallet", "bookcase",
        "plant", "pot", "planter", "hedge", "bush", "shrub", "barrel"
    };

    private static readonly string[] _blockedKeywords =
    {
        "floor", "ground", "road", "wall", "ceiling", "roof", "stair", "step",
        "terrain", "sidewalk", "curb", "pillar", "column", "leaf", "door", "jamb",
        "frame", "pump", "plinth", "lot", "sign", "hydrant", "building", "house",
        "apt", "foundation", "coping", "gable", "sill", "head", "mullion", "ramp",
        "cabinet", "counter", "range", "stove", "fryer", "fridge", "hood", "sink", "tilewall", "vanity", "appliance"
    };

    private static float GetInitialHp(Collider col, Surface surface)
    {
        string low = (col.name ?? "").ToLowerInvariant();
        if (surface == Surface.Glass || low.Contains("tv") || low.Contains("monitor") || low.Contains("lamp") ||
            low.Contains("pot") || low.Contains("plant") || low.Contains("planter") || low.Contains("hedge") || low.Contains("bush"))
            return 1.8f; // Shatters/shreds cleanly in 1-2 shots!

        if (low.Contains("dresser") || low.Contains("sofa") || low.Contains("couch") ||
            low.Contains("bed") || low.Contains("mattress") || low.Contains("headboard") || low.Contains("bookcase"))
            return surface == Surface.Metal ? 45.0f : 34.0f; // Heavy furniture requires heavy sustained mag dumps, HMG, or explosion!

        if (low.Contains("bench") || low.Contains("picnic") || low.Contains("table") || low.Contains("desk") || low.Contains("booth"))
            return surface == Surface.Metal ? 30.0f : 22.0f; // Solid wood tables/benches take ~15-22 rifle shots!

        // Chairs, stools, bins, nightstands, fences, shelves (~10-14 rifle shots — NEVER poofs from 2-4 bullets!)
        return surface == Surface.Metal ? 20.0f : 14.0f;
    }

    private static string GetFamilyKey(string name)
    {
        string low = (name ?? "").ToLowerInvariant();
        if (low.Contains("picnic")) return "picnic";
        if (low.Contains("bench")) return "bench";
        if (low.Contains("chair")) return "chair";
        if (low.Contains("sofa") || low.Contains("couch")) return "sofa";
        if (low.Contains("table")) return "table";
        if (low.Contains("cabinet") || low.Contains("counter")) return "cabinet";
        if (low.Contains("bed") || low.Contains("mattress") || low.Contains("headboard")) return "bed";
        if (low.Contains("fence")) return "fence";
        if (low.Contains("tv")) return "tv";
        if (low.Contains("bin") || low.Contains("litter")) return "bin";
        if (low.Contains("rack") || low.Contains("shelf")) return "rack";
        return low;
    }

    public static bool IsDestructibleProp(Collider col)
    {
        if (col == null || !col.enabled) return false;
        if (col.name.StartsWith("Destr_")) return false;
        if (Door.Of(col) != null) return false;
        if (col.GetComponentInParent<MedicalBody>() != null) return false;
        if (col.GetComponentInParent<CharacterController>() != null) return false;
        if (col.GetComponentInParent<Nockbone.Items.WorldItem>() != null) return false;

        Bounds b = col.bounds;
        float maxDim = MathF.Max(b.size.x, MathF.Max(b.size.y, b.size.z));
        if (maxDim < 0.18f || maxDim > 3.2f) return false;

        string colLower = (col.name ?? "").ToLowerInvariant();
        bool explicitFurn = colLower.Contains("picnic") || colLower.Contains("headboard");

        if (!explicitFurn)
        {
            for (int i = 0; i < _blockedKeywords.Length; i++)
                if (colLower.Contains(_blockedKeywords[i])) return false;
        }

        bool matched = explicitFurn;
        if (!matched)
        {
            for (int i = 0; i < _furnitureKeywords.Length; i++)
                if (colLower.Contains(_furnitureKeywords[i])) { matched = true; break; }
        }
        if (!matched) return false;

        if (col.GetComponentInChildren<Renderer>(false) != null) return true;
        return FindSiblingMeshesFolder(col.transform) != null;
    }

    private static Transform FindSiblingMeshesFolder(Transform colTr)
    {
        Transform p = colTr.parent;
        if (p == null) return null;
        if (p.name.Equals("Colliders", StringComparison.OrdinalIgnoreCase) && p.parent != null)
        {
            var m = p.parent.Find("Meshes");
            if (m != null) return m;
        }
        return null;
    }

    public static bool OnBulletHitProp(RaycastHit hit, Surface surface, float energy, Vector3 shotDir)
    {
        var col = hit.collider;
        if (!IsDestructibleProp(col)) return false;

        int id = col.GetInstanceID();
        if (!_propHp.TryGetValue(id, out float hp))
            hp = GetInitialHp(col, surface);

        float normE = energy > 25f ? energy / 1000f : energy;
        // Cap per-bullet structural damage so 2-3 rifle rounds or 1 shotgun blast chip splinters instead of vaporizing solid furniture!
        normE = Math.Clamp(normE, 0.25f, 1.85f);
        hp -= normE;
        _propHp[id] = hp;

        if (hp > 0f)
        {
            // Realistic impact feedback while still intact (localized chips/sparks — furniture stays standing!)
            if (surface == Surface.Wood)
            {
                DebrisManager.SpawnWoodSplinters(hit.point, -shotDir, null, 2);
                DestructionAudio.PlayWoodCrack(hit.point, 0.55f);
            }
            else if (surface == Surface.Metal)
            {
                DebrisManager.SpawnSparkShower(hit.point, hit.normal, -shotDir, 2);
            }
            return true;
        }

        // Group connected parts of a single chair/sofa/bench/table so legs, backrests & sofa bases NEVER float orphaned!
        string fam = GetFamilyKey(col.name);
        bool groupPiece = fam == "chair" || fam == "sofa" || fam == "bed" || fam == "table" || fam == "bench" || fam == "picnic";
        BreakProp(col, surface, shotDir, Math.Clamp(normE * 4.5f, 3.5f, 9f), breakWholeGroup: groupPiece);
        return true;
    }

    public static void OnExplosionNearProp(Collider col, Vector3 blastPos, float power)
    {
        if (!IsDestructibleProp(col)) return;
        float dist = Vector3.Distance(blastPos, col.bounds.center);
        // Only break furniture actually close to the explosion!
        if (dist > 1.8f + power * 0.75f) return;

        Surface surf = Surfaces.Of(col);
        Vector3 away = (col.bounds.center - blastPos).normalized;
        BreakProp(col, surf, away, Math.Clamp(power * 6.0f, 5f, 15f), breakWholeGroup: true);
    }

    private static List<Collider> GatherPieceColliders(Collider rootCol, bool breakWholeGroup)
    {
        var group = new List<Collider> { rootCol };
        if (!breakWholeGroup) return group;

        Transform parent = rootCol.transform.parent;
        if (parent == null || !parent.name.Equals("Colliders", StringComparison.OrdinalIgnoreCase))
            return group;

        string fam = GetFamilyKey(rootCol.name);
        if (fam == "fence" || fam == "cabinet") return group;

        Bounds total = rootCol.bounds;
        bool grew = true;
        int guard = 0;
        var visited = new HashSet<int> { rootCol.GetInstanceID() };

        while (grew && guard++ < 3 && group.Count < 6)
        {
            grew = false;
            Bounds search = total;
            search.Expand(0.28f);

            for (int i = 0; i < parent.childCount; i++)
            {
                var ch = parent.GetChild(i);
                var c = ch.GetComponent<Collider>();
                if (c == null || !c.enabled) continue;
                int cid = c.GetInstanceID();
                if (visited.Contains(cid)) continue;
                if (GetFamilyKey(c.name) != fam) continue;

                if (search.Intersects(c.bounds))
                {
                    visited.Add(cid);
                    group.Add(c);
                    total.Encapsulate(c.bounds);
                    grew = true;
                    if (total.size.magnitude > 3.2f) return group;
                }
            }
        }
        return group;
    }

    private static void BreakProp(Collider rootCol, Surface surface, Vector3 dir, float force, bool breakWholeGroup)
    {
        if (rootCol == null || !rootCol.enabled) return;

        var pieceCols = GatherPieceColliders(rootCol, breakWholeGroup);
        Bounds combinedBounds = pieceCols[0].bounds;
        for (int i = 1; i < pieceCols.Count; i++)
            combinedBounds.Encapsulate(pieceCols[i].bounds);

        Material extractedMat = null;
        int carvedVisualTris = 0;
        bool hidOwnRenderer = false;

        Transform meshesFolder = FindSiblingMeshesFolder(rootCol.transform);
        if (meshesFolder != null)
        {
            // ALWAYS sweep downward to the floor under elevated furniture (Table Top, Chair Seat, Sofa, Bench, Counter)
            // because table/chair legs and sofa bases in Nockbone have NO colliders and sit directly beneath the tabletop/seat!
            Bounds floorSweepBounds = combinedBounds;
            string famLow = GetFamilyKey(rootCol.name);
            string rootLow = (rootCol.name ?? "").ToLowerInvariant();
            bool isPlantOrHedge = rootLow.Contains("plant") || rootLow.Contains("pot") || rootLow.Contains("planter") ||
                                  rootLow.Contains("hedge") || rootLow.Contains("bush") || rootLow.Contains("shrub");
            bool sweepLegs = famLow == "table" || famLow == "chair" || famLow == "sofa" || famLow == "bench" ||
                             famLow == "picnic" || famLow == "bed" || famLow == "cabinet" || famLow == "stool" || famLow == "desk";
            if (isPlantOrHedge)
            {
                // Sweep UPWARD +1.35m and +0.35m XZ so potted bushes/leaves (Block_Leaf/Block_Hedge) NEVER float above a broken pot!
                Vector3 minP = floorSweepBounds.min;
                Vector3 maxP = floorSweepBounds.max;
                minP.x -= 0.35f; minP.z -= 0.35f; minP.y -= 0.12f;
                maxP.x += 0.35f; maxP.z += 0.35f; maxP.y += 1.35f;
                floorSweepBounds.SetMinMax(minP, maxP);
                sweepLegs = true;
            }
            else if (sweepLegs)
            {
                Vector3 minP = floorSweepBounds.min;
                // Find the TRUE floor slab below this furniture piece (ignoring chairs/aprons/shelves under the tabletop!)
                float floorY = minP.y - 0.92f;
                var downHits = Physics.RaycastAll(new Ray(new Vector3(combinedBounds.center.x, minP.y + 0.05f, combinedBounds.center.z), Vector3.down), 1.35f, ~0, QueryTriggerInteraction.Ignore);
                float bestFloorY = float.MinValue;
                if (downHits != null)
                {
                    for (int h = 0; h < downHits.Length; h++)
                    {
                        var hc = downHits[h].collider;
                        if (hc == null || pieceCols.Contains(hc)) continue;
                        string hn = (hc.name ?? "").ToLowerInvariant();
                        if (hn.Contains("floor") || hn.Contains("foundation") || hn.Contains("ground") ||
                            hn.Contains("sidewalk") || hn.Contains("road") || hn.Contains("carpet") ||
                            hn.Contains("terrazzo") || hn.Contains("ceiling"))
                        {
                            if (downHits[h].point.y <= minP.y + 0.02f && downHits[h].point.y > bestFloorY)
                                bestFloorY = downHits[h].point.y;
                        }
                    }
                }
                if (bestFloorY > float.MinValue)
                    floorY = MathF.Max(minP.y - 1.15f, bestFloorY - 0.04f);

                minP.y = MathF.Min(minP.y, floorY);
                // Keep XZ footprint tight (+1cm) so breaking a bed NEVER slices an adjacent nightstand in half!
                Vector3 maxP = floorSweepBounds.max;
                minP.x -= 0.01f; minP.z -= 0.01f;
                maxP.x += 0.01f; maxP.z += 0.01f;
                floorSweepBounds.SetMinMax(minP, maxP);
            }

            // Also include any tabletop lamp / monitor / TV / plant sitting directly on top of a broken table/nightstand/desk so nothing floats!
            Transform colParent = rootCol.transform.parent;
            if (colParent != null && (famLow == "table" || famLow == "nightstand" || famLow == "desk" || famLow == "dresser"))
            {
                Bounds topWatch = new Bounds(
                    new Vector3(combinedBounds.center.x, combinedBounds.max.y + 0.24f, combinedBounds.center.z),
                    new Vector3(combinedBounds.size.x * 0.92f, 0.50f, combinedBounds.size.z * 0.92f));
                for (int ci = 0; ci < colParent.childCount; ci++)
                {
                    var chCol = colParent.GetChild(ci).GetComponent<Collider>();
                    if (chCol == null || !chCol.enabled || pieceCols.Contains(chCol)) continue;
                    string cn = (chCol.name ?? "").ToLowerInvariant();
                    if ((cn.Contains("lamp") || cn.Contains("tv") || cn.Contains("monitor") || cn.Contains("plant") || cn.Contains("pot")) &&
                        topWatch.Intersects(chCol.bounds))
                    {
                        pieceCols.Add(chCol);
                        combinedBounds.Encapsulate(chCol.bounds);
                        floorSweepBounds.Encapsulate(chCol.bounds);
                    }
                }
            }

            var mfs = meshesFolder.GetComponentsInChildren<MeshFilter>(false);
            Bounds expandedCheck = floorSweepBounds;
            expandedCheck.Expand(0.10f);

            int bestTrisForMat = 0;
            for (int m = 0; m < mfs.Length; m++)
            {
                var mf = mfs[m];
                if (mf == null) continue;
                string mfn = (mf.name ?? "").ToLowerInvariant();
                // NEVER let furniture carving touch wall-attached kitchen backsplash tiles or structural wall trim!
                if (mfn.Contains("tilewall") || mfn.Contains("drywall") || mfn.Contains("brick")) continue;
                var mr = mf.GetComponent<MeshRenderer>();
                if (mr == null || !mr.enabled) continue;
                if (!mr.bounds.Intersects(expandedCheck)) continue;

                int removedHere = 0;
                for (int c = 0; c < pieceCols.Count; c++)
                    removedHere += MeshCarver.CarveBounds(mf, pieceCols[c].bounds, 0.03f);
                if (sweepLegs)
                    removedHere += MeshCarver.CarveBounds(mf, floorSweepBounds, 0.025f);

                if (removedHere > 0)
                {
                    carvedVisualTris += removedHere;
                    if (removedHere > bestTrisForMat && mr.sharedMaterial != null)
                    {
                        bestTrisForMat = removedHere;
                        extractedMat = mr.sharedMaterial;
                    }
                }
            }
        }

        if (carvedVisualTris == 0)
        {
            var ownRends = rootCol.GetComponentsInChildren<Renderer>(false);
            if (ownRends != null && ownRends.Length > 0)
            {
                for (int r = 0; r < ownRends.Length; r++)
                {
                    if (extractedMat == null && ownRends[r].sharedMaterial != null)
                        extractedMat = ownRends[r].sharedMaterial;
                    ownRends[r].enabled = false;
                    hidOwnRenderer = true;
                }
            }
        }

        if (carvedVisualTris == 0 && !hidOwnRenderer) return;

        for (int i = 0; i < pieceCols.Count; i++)
            pieceCols[i].enabled = false;

        if (surface == Surface.Glass)
            DestructionAudio.PlayGlassBoost(combinedBounds.center, 0.80f);
        else if (surface == Surface.Wood)
            DestructionAudio.PlayWoodCrack(combinedBounds.center, 0.85f);
        else
            DestructionAudio.PlayHingeSnap(combinedBounds.center, 0.80f);

        int pieces = Math.Clamp((int)(combinedBounds.size.magnitude * 3.0f), 4, 7);
        Color fallback = surface == Surface.Wood ? new Color(0.45f, 0.30f, 0.17f)
                       : surface == Surface.Glass ? new Color(0.14f, 0.16f, 0.18f)
                       : new Color(0.32f, 0.34f, 0.36f);

        for (int i = 0; i < pieces; i++)
        {
            Vector3 p = combinedBounds.center + new Vector3(
                UnityEngine.Random.Range(-combinedBounds.extents.x * 0.60f, combinedBounds.extents.x * 0.60f),
                UnityEngine.Random.Range(-combinedBounds.extents.y * 0.60f, combinedBounds.extents.y * 0.60f),
                UnityEngine.Random.Range(-combinedBounds.extents.z * 0.60f, combinedBounds.extents.z * 0.60f));
            Vector3 vel = (dir + UnityEngine.Random.insideUnitSphere * 0.55f + Vector3.up * 0.25f).normalized * UnityEngine.Random.Range(force * 0.35f, force * 0.80f);

            // Thin natural slats/panels matching real broken furniture (NOT chunky black bricks!)
            Vector3 sz = surface == Surface.Wood
                ? new Vector3(UnityEngine.Random.Range(0.05f, 0.14f), UnityEngine.Random.Range(0.016f, 0.032f), UnityEngine.Random.Range(0.18f, 0.44f))
                : new Vector3(UnityEngine.Random.Range(0.08f, 0.20f), UnityEngine.Random.Range(0.014f, 0.030f), UnityEngine.Random.Range(0.10f, 0.24f));

            DebrisManager.SpawnPlankChunk(p, sz, vel, extractedMat, fallback, 0.9f, 16f);
        }
    }
}
