using System;
using System.Collections.Generic;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using Nockbone.World;
using UnityEngine;

namespace NockboneDestructionMod;

/// <summary>
/// High-quality physical door destruction + REALISTIC ORGANIC CIRCULAR/JAGGED 3D SEE-THROUGH HOLES!
/// - ZERO Minecraft square voxels! Uses adaptive radial triangle subdivision (down to ~8mm tris!)
///   directly on the door's front & back faces to punch authentic jagged-circular see-through bullet holes,
///   lined with a 12-sided dark splintered-wood 3D inner thickness rim spanning the full 5cm door thickness!
/// - ZERO vanilla black opaque decals on doors (suppressed cleanly in BulletHoles.Add Prefix!).
/// - NEVER jams door opening: splinters have NO collider, and door flex NEVER corrupts Door.hinge!
/// - High durability (LeafHp = 150): detaches ONLY if BOTH top & bottom hinges are shot off or on explosion!
/// </summary>
public static class DoorDestruction
{
    private class DoorState
    {
        public float TopHingeHp = 5.5f;
        public float BottomHingeHp = 5.5f;
        public float LeafHp = 240.0f;
        public float FlexAngle;
        public float FlexVel;
        public bool TopBroken;
        public bool BottomBroken;
        public bool LockBroken;
        public float LockAjarAngle = 22f;
        public float SwingVel;
        public float SwingPhase;
        public bool Detached;
        public bool Shattered;

        public bool MeshReady;
        public bool ThinIsX;
        public float Width;
        public float Height;
        public float Thickness;
        public Vector3 BoxMin;
        public Vector3 BoxSize;
        public MeshFilter LeafMf;
        public MeshRenderer LeafMr;
        public Material OrigMat;
        public Mesh DynamicMesh;

        // Editable face triangles (submesh 0) + inner 3D wooden hole walls (submesh 1)
        public readonly List<Vector3> Verts = new();
        public readonly List<Vector3> Norms = new();
        public readonly List<Vector2> Uvs = new();
        public readonly List<int> FaceTris = new();
        public readonly List<int> RimTris = new();
        public readonly List<(float u, float v, float r, float seed)> Holes = new();
        public int HoleCount;
        public bool MeshDirty;
        public float LastCommitTime = -10f;

        // Spatial dedup within 55ms so entry+exit never double-punch, while shotgun pellets punch every hole!
        public readonly List<(float u, float v, float t)> RecentHits = new();
    }

    private static readonly Dictionary<int, DoorState> _states = new();
    private static Material _innerWoodMat;
    private static float _lastDoorFxTime = -10f;

    private static Material GetInnerWoodMat()
    {
        if (_innerWoodMat == null)
        {
            _innerWoodMat = DebrisManager.CreateColorMat(new Color(0.24f, 0.15f, 0.08f, 1f));
            if (_innerWoodMat.HasProperty("_Smoothness")) _innerWoodMat.SetFloat("_Smoothness", 0.05f);
        }
        return _innerWoodMat;
    }

    private static DoorState GetState(Door door)
    {
        int id = door.GetInstanceID();
        if (!_states.TryGetValue(id, out var st))
        {
            st = new DoorState();
            _states[id] = st;
        }
        return st;
    }

    /// <summary>
    /// TRUE only for doors actually detached or destroyed by our mod (or deactivated).
    /// NEVER checks Door.enabled because Nockbone disables idle stationary doors (enabled=false) to save FixedUpdate CPU!
    /// </summary>
    public static bool IsDoorDestroyedOrDetached(Door door)
    {
        if (door == null || !door.gameObject.activeInHierarchy) return true;
        if (_states.TryGetValue(door.GetInstanceID(), out var st))
            return st.Detached || st.Shattered;
        return false;
    }

    private static readonly List<Door> _flexingDoors = new();

    public static bool IsLockBroken(Door door)
    {
        if (door == null) return false;
        return _states.TryGetValue(door.GetInstanceID(), out var st) && st.LockBroken && !st.Detached && !st.Shattered;
    }

    /// <summary>
    /// TRUE when the door should NOT show an 'F — Открыть' button (detached, shattered, OR lock blown out!).
    /// Note: Door.Of still resolves lock-broken doors so bullets still punch 3D holes and push them!
    /// </summary>
    public static bool IsDoorNonInteractable(Door door)
    {
        if (door == null || !door.gameObject.activeInHierarchy) return true;
        if (_states.TryGetValue(door.GetInstanceID(), out var st))
            return st.Detached || st.Shattered || st.LockBroken;
        return false;
    }

    private static readonly List<Door> _lockBrokenDoors = new();

    /// <summary>
    /// Blows out the door's lock cylinder (Chigurh Air Tank Stunner or close-range Shotgun blast to the lock):
    /// removes 'F' interact prompt completely, unlocks, spawns sparks + flying brass cylinder,
    /// and puts the door into free-swinging loose-hinge physics (sways, pushed open by walking into it, never latches shut)!
    /// </summary>
    public static bool BlowOutLock(Door door, Vector3 hitPoint, Vector3 shotDir)
    {
        if (door == null || door.leaf == null) return false;
        var st = GetState(door);
        if (st.Detached || st.Shattered) return false;

        bool firstBreak = !st.LockBroken;
        st.LockBroken = true;
        door.Locked = false;
        door.byHand = false;
        door.autoClose = 0f;
        door.enabled = false; // Hand full smooth hinge physics over to TickLockBrokenSwing()!

        float openSign = door.openAngle >= 0f ? 1f : -1f;
        st.LockAjarAngle = openSign * 24f;
        st.SwingPhase = (door.GetInstanceID() & 255) * 0.13f;

        if (!_lockBrokenDoors.Contains(door))
            _lockBrokenDoors.Add(door);

        // Determine push direction relative to door leaf normal
        float pushDot = Vector3.Dot(shotDir, door.leaf.transform.forward);
        float kickSign = MathF.Abs(pushDot) > 0.1f ? (pushDot >= 0f ? openSign : -openSign) : openSign;
        if (!door.bothWays) kickSign = openSign;

        if (firstBreak)
        {
            RemoveFromInteractableDoors(door);
            DestructionAudio.PlayHingeSnap(hitPoint, 0.92f);
            DebrisManager.SpawnSparkShower(hitPoint, -shotDir, shotDir, 3);

            // Spawn flying brass/steel lock cylinder chunk!
            Material brassMat = DebrisManager.CreateColorMat(new Color(0.68f, 0.56f, 0.24f, 1f));
            Vector3 vel = shotDir * 8.5f + Vector3.up * 1.8f + UnityEngine.Random.insideUnitSphere * 1.2f;
            DebrisManager.SpawnPlankChunk(hitPoint + shotDir * 0.08f, new Vector3(0.035f, 0.035f, 0.065f), vel, brassMat, new Color(0.68f, 0.56f, 0.24f), 0.25f, 18f);

            // Launch door swinging freely off the latch!
            if (MathF.Abs(door.angle) < 10f)
                door.angle = openSign * 14f;
            st.SwingVel = kickSign * 155f;
            door.Pose();
            Plugin.LogSource?.LogInfo($"[Door] Lock cylinder BLOWN OUT on {door.name} — 'F' prompt removed, door now swings freely!");
        }
        else
        {
            st.SwingVel = Math.Clamp(st.SwingVel + kickSign * 110f, -240f, 240f);
        }
        return true;
    }

    public static void KeepLockBrokenDoorsAjar()
    {
        if (_lockBrokenDoors.Count == 0) return;
        float dt = Math.Clamp(Time.deltaTime, 0.001f, 0.04f);
        float now = Time.time;

        Vector3 localCamPos = Camera.main != null ? Camera.main.transform.position : new Vector3(0f, -999f, 0f);
        var players = Nockbone.Player.PlayerBody.all;

        for (int i = _lockBrokenDoors.Count - 1; i >= 0; i--)
        {
            var door = _lockBrokenDoors[i];
            if (door == null || door.leaf == null || !door.gameObject.activeInHierarchy)
            {
                _lockBrokenDoors.RemoveAt(i);
                continue;
            }
            if (!_states.TryGetValue(door.GetInstanceID(), out var st) || st.Detached || st.Shattered || !st.LockBroken)
            {
                _lockBrokenDoors.RemoveAt(i);
                continue;
            }

            door.Locked = false;
            door.byHand = false;
            door.autoClose = 0f;
            if (door.enabled) door.enabled = false;

            float openSign = door.openAngle >= 0f ? 1f : -1f;
            float minAngle = door.bothWays ? -95f : (openSign > 0f ? 6f : -95f);
            float maxAngle = door.bothWays ? 95f : (openSign > 0f ? 95f : -6f);

            // 1. Subtle natural draft/loose-hinge sway so the unlatched door gently creaks & bobs!
            float draftTorque = MathF.Sin(now * 1.25f + st.SwingPhase) * 14f + MathF.Sin(now * 2.7f + st.SwingPhase * 1.9f) * 6f;
            st.SwingVel += draftTorque * dt;

            // 2. Smooth body push when local player or any friend walks right into the unlatched door!
            Bounds lb = door.leaf.bounds;
            Vector3 leafCenter = lb.center;
            Vector3 leafNorm = door.leaf.transform.forward;

            void ApplyPusher(Vector3 pPos)
            {
                if (MathF.Abs(pPos.y - leafCenter.y) > 1.35f) return;
                Vector3 toLeaf = leafCenter - pPos;
                toLeaf.y = 0f;
                float d = toLeaf.magnitude;
                if (d > 0.05f && d < 0.82f)
                {
                    float side = Vector3.Dot(toLeaf.normalized, leafNorm) >= 0f ? 1f : -1f;
                    float strength = (1f - d / 0.82f) * 340f;
                    st.SwingVel = Math.Clamp(st.SwingVel + side * openSign * strength * dt, -220f, 220f);
                }
            }

            ApplyPusher(localCamPos);
            if (players != null)
            {
                for (int p = 0; p < players.Count; p++)
                {
                    var pb = players[p];
                    if (pb != null && pb.Medical != null)
                        ApplyPusher(pb.Medical.Position + Vector3.up * 0.9f);
                }
            }

            // 3. Damped angular integration
            st.SwingVel *= MathF.Exp(-1.45f * dt);
            float nextAngle = door.angle + st.SwingVel * dt;

            // Never latch closed at 0° — gently bounce off door frame ajar!
            if (!door.bothWays)
            {
                if (openSign > 0f && nextAngle < 10f)
                {
                    nextAngle = 10f;
                    st.SwingVel = MathF.Max(MathF.Abs(st.SwingVel) * 0.45f, 22f);
                }
                else if (openSign < 0f && nextAngle > -10f)
                {
                    nextAngle = -10f;
                    st.SwingVel = -MathF.Max(MathF.Abs(st.SwingVel) * 0.45f, 22f);
                }
            }
            else if (MathF.Abs(nextAngle) < 8f && MathF.Abs(st.SwingVel) < 28f)
            {
                // Soft repulsion out of the closed latch zone when moving slowly
                float nudge = nextAngle >= 0f ? 1f : -1f;
                st.SwingVel += nudge * 42f * dt;
            }

            // Soft bounce at full open stop (±95°)
            if (nextAngle > maxAngle)
            {
                nextAngle = maxAngle;
                st.SwingVel = -MathF.Abs(st.SwingVel) * 0.38f;
            }
            else if (nextAngle < minAngle)
            {
                nextAngle = minAngle;
                st.SwingVel = MathF.Abs(st.SwingVel) * 0.38f;
            }

            door.angle = nextAngle;
            door.Pose();
        }
    }

    /// <summary>
    /// Subtle spring vibration driven from Hud.Update (works even while Nockbone keeps idle doors at enabled=false!),
    /// applied ONLY to Leaf localRotation (NEVER corrupting Door.hinge so Door ALWAYS opens smoothly!).
    /// </summary>
    public static void TickAllFlex()
    {
        KeepLockBrokenDoorsAjar();
        if (_flexingDoors.Count == 0) return;
        float dt = Math.Clamp(Time.deltaTime, 0.001f, 0.05f);
        for (int i = _flexingDoors.Count - 1; i >= 0; i--)
        {
            var door = _flexingDoors[i];
            if (door == null || door.leaf == null || !door.gameObject.activeInHierarchy)
            {
                _flexingDoors.RemoveAt(i);
                continue;
            }
            if (!_states.TryGetValue(door.GetInstanceID(), out var st) || st.Detached || st.Shattered)
            {
                _flexingDoors.RemoveAt(i);
                continue;
            }

            // Flush any batched rapid-fire door holes cleanly at ~13Hz instead of 50Hz GPU uploads!
            if (st.MeshDirty && Time.time - st.LastCommitTime >= 0.075f)
            {
                CommitDoorMesh(st);
                st.MeshDirty = false;
                st.LastCommitTime = Time.time;
            }

            if (!st.MeshDirty && MathF.Abs(st.FlexAngle) < 0.01f && MathF.Abs(st.FlexVel) < 0.01f)
            {
                st.FlexAngle = 0f;
                st.FlexVel = 0f;
                if (door.leaf.transform.localRotation != Quaternion.identity)
                    door.leaf.transform.localRotation = Quaternion.identity;
                _flexingDoors.RemoveAt(i);
                continue;
            }
            float springForce = -260f * st.FlexAngle - 26f * st.FlexVel;
            st.FlexVel += springForce * dt;
            st.FlexAngle = Math.Clamp(st.FlexAngle + st.FlexVel * dt, -3.5f, 3.5f);
            door.leaf.transform.localRotation = Quaternion.Euler(0f, st.FlexAngle, 0f);
        }
    }

    public static void TickFlex(Door door)
    {
        if (door == null || door.leaf == null) return;
        int id = door.GetInstanceID();
        if (!_states.TryGetValue(id, out var st) || st.Detached || st.Shattered) return;
        if (MathF.Abs(st.FlexAngle) < 0.01f && MathF.Abs(st.FlexVel) < 0.01f)
        {
            if (door.leaf.transform.localRotation != Quaternion.identity)
                door.leaf.transform.localRotation = Quaternion.identity;
            return;
        }

        float dt = Time.fixedDeltaTime;
        float springForce = -260f * st.FlexAngle - 26f * st.FlexVel;
        st.FlexVel += springForce * dt;
        st.FlexAngle = Math.Clamp(st.FlexAngle + st.FlexVel * dt, -3.5f, 3.5f);
        door.leaf.transform.localRotation = Quaternion.Euler(0f, st.FlexAngle, 0f);
    }

    public static void OnBulletHitDoor(Door door, RaycastHit hit, float energy, Vector3 shotDir)
    {
        if (door == null || door.leaf == null) return;
        var st = GetState(door);
        if (st.Shattered) return;

        bool hitLeaf = hit.collider == door.leaf || hit.collider.transform.IsChildOf(door.leaf.transform);
        if (!hitLeaf) return;

        float normE = energy > 25f ? energy / 1000f : energy;
        normE = Math.Clamp(normE, 0.25f, 4.5f);

        EnsureMeshReady(door, st);
        if (!st.MeshReady) return;

        // Convert world hit point to physical door plane coords (u in [0..Width], v in [0..Height])
        Transform leafTr = door.leaf.transform;
        Vector3 lp = leafTr.InverseTransformPoint(hit.point);
        float uNorm = st.ThinIsX
            ? (lp.z - st.BoxMin.z) / MathF.Max(0.001f, st.BoxSize.z)
            : (lp.x - st.BoxMin.x) / MathF.Max(0.001f, st.BoxSize.x);
        float vNorm = (lp.y - st.BoxMin.y) / MathF.Max(0.001f, st.BoxSize.y);

        float uMeters = Math.Clamp(uNorm, 0.03f, 0.97f) * st.Width;
        float vMeters = Math.Clamp(vNorm, 0.02f, 0.98f) * st.Height;

        // Spatial dedup within 60ms & 4cm (prevents entry+exit double punch, lets all shotgun pellets punch!)
        float now = Time.time;
        for (int i = st.RecentHits.Count - 1; i >= 0; i--)
        {
            var rh = st.RecentHits[i];
            if (now - rh.t > 0.08f) { st.RecentHits.RemoveAt(i); continue; }
            float du = rh.u - uMeters, dv = rh.v - vMeters;
            if (du * du + dv * dv < 0.0016f) return;
        }
        st.RecentHits.Add((uMeters, vMeters, now));

        Material doorMat = st.OrigMat != null ? st.OrigMat : GetDoorMaterial(door);

        // 1. CARVE A REALISTIC JAGGED CIRCULAR 3D SEE-THROUGH HOLE!
        // Tap-fire commits IMMEDIATELY (0ms latency); 50-RPS Minigun batches GPU uploads to every 75ms!
        if (st.HoleCount < 55)
        {
            float holeRad = normE <= 0.40f ? 0.015f
                          : normE <= 0.70f ? 0.021f
                          : normE <= 1.55f ? 0.027f
                          : 0.034f;
            CarveCircularDoorHole(st, uMeters, vMeters, holeRad);
            st.HoleCount++;
            if (now - st.LastCommitTime >= 0.075f)
            {
                CommitDoorMesh(st);
                st.MeshDirty = false;
                st.LastCommitTime = now;
            }
            else
            {
                st.MeshDirty = true;
                if (!_flexingDoors.Contains(door)) _flexingDoors.Add(door);
            }
            WallDestruction.DisableSceneOcclusionCulling();
        }

        if (st.Detached)
        {
            var rb = hit.rigidbody ?? door.leaf.GetComponent<Rigidbody>();
            if (rb != null)
                rb.AddForceAtPosition(shotDir * normE * 12f, hit.point, ForceMode.Impulse);
            if (now - _lastDoorFxTime >= 0.07f)
            {
                _lastDoorFxTime = now;
                DebrisManager.SpawnWoodSplinters(hit.point, -shotDir, doorMat, 2);
            }
            return;
        }

        // 2. Crisp physical vibration (strictly on Leaf, NEVER breaks Door.hinge!)
        float sign = Vector3.Dot(shotDir, door.transform.forward) >= 0f ? 1f : -1f;
        st.FlexVel += sign * Math.Clamp(normE * 20f, 8f, 40f);
        if (!_flexingDoors.Contains(door)) _flexingDoors.Add(door);

        // 3. Throttled zero-collider wood splinters & audio (ZERO lag on Minigun / full-auto!)
        if (now - _lastDoorFxTime >= 0.07f)
        {
            _lastDoorFxTime = now;
            DebrisManager.SpawnWoodSplinters(hit.point, -shotDir, doorMat, 1);
            DebrisManager.SpawnWoodSplinters(hit.point + shotDir * 0.06f, shotDir, doorMat, 1);
            DestructionAudio.PlayWoodCrack(hit.point, 0.62f);
        }

        // 4. Precision hinge detection (ONLY detaches from gunfire if BOTH hinges are deliberately shot off!)
        Transform hinge = door.hinge != null ? door.hinge : door.transform;
        Bounds b = door.leaf.bounds;
        float distToHingeXZ = Vector2.Distance(
            new Vector2(hit.point.x, hit.point.z),
            new Vector2(hinge.position.x, hinge.position.z));
        float relY = b.size.y > 0.1f ? (hit.point.y - b.min.y) / b.size.y : 0.5f;

        bool nearHingeEdge = distToHingeXZ < 0.14f;
        if (nearHingeEdge && relY >= 0.72f && !st.TopBroken)
        {
            st.TopHingeHp -= normE;
            DebrisManager.SpawnSparkShower(hit.point, hit.normal, -shotDir, 2);
            if (st.TopHingeHp <= 0f)
            {
                st.TopBroken = true;
                DestructionAudio.PlayHingeSnap(hit.point, 0.86f);
                Plugin.LogSource?.LogInfo("[Door] Top hinge SHOT OFF!");
            }
        }
        else if (nearHingeEdge && relY <= 0.28f && !st.BottomBroken)
        {
            st.BottomHingeHp -= normE;
            DebrisManager.SpawnSparkShower(hit.point, hit.normal, -shotDir, 2);
            if (st.BottomHingeHp <= 0f)
            {
                st.BottomBroken = true;
                DestructionAudio.PlayHingeSnap(hit.point, 0.86f);
                Plugin.LogSource?.LogInfo("[Door] Bottom hinge SHOT OFF!");
            }
        }

        // If door lock was blown out, bullets kick the loose swinging door realistically on its hinges!
        if (st.LockBroken)
        {
            float openSign = door.openAngle >= 0f ? 1f : -1f;
            float hitSign = Vector3.Dot(shotDir, door.leaf.transform.forward) >= 0f ? openSign : -openSign;
            st.SwingVel = Math.Clamp(st.SwingVel + hitSign * normE * 95f, -240f, 240f);
        }

        // Enable soft shadow on nearest room light so crisp light beams shine through the 3D door hole!
        SceneFixes.EnableShadowOnNearestRoomLight(hit.point);

        st.LeafHp -= normE * 0.25f;
        if ((st.TopBroken && st.BottomBroken) || st.LeafHp <= 0f)
            DetachDoor(door, st, hit.point, shotDir, Math.Clamp(normE * 9f, 5f, 18f));
    }

    private static void EnsureMeshReady(Door door, DoorState st)
    {
        if (st.MeshReady) return;
        var mf = door.leaf.GetComponent<MeshFilter>();
        var mr = door.leaf.GetComponent<MeshRenderer>();
        if (mf == null || mr == null) return;

        st.LeafMf = mf;
        st.LeafMr = mr;
        st.OrigMat = mr.sharedMaterial;

        Bounds mb = mf.sharedMesh != null ? mf.sharedMesh.bounds : new Bounds(door.leaf.center, door.leaf.size);
        st.BoxMin = mb.min;
        st.BoxSize = mb.size;
        Vector3 ws = Vector3.Scale(st.BoxSize, door.leaf.transform.lossyScale);
        st.ThinIsX = MathF.Abs(ws.x) < MathF.Abs(ws.z);
        st.Width = st.ThinIsX ? MathF.Abs(ws.z) : MathF.Abs(ws.x);
        st.Height = MathF.Abs(ws.y);
        st.Thickness = st.ThinIsX ? MathF.Abs(ws.x) : MathF.Abs(ws.z);

        // Build clean initial 8x16 subdivided door mesh (256 front/back tris + 8 perimeter edge tris)
        BuildInitialDoorMesh(st);

        var mats = new Il2CppReferenceArray<Material>(2);
        mats[0] = st.OrigMat != null ? st.OrigMat : DebrisManager.CreateColorMat(new Color(0.45f, 0.42f, 0.38f));
        mats[1] = GetInnerWoodMat();
        mr.sharedMaterials = mats;
        // Cast TwoSided shadows so crisp realistic light beams & shadows pass through every 3D door bullet hole!
        mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.TwoSided;

        st.MeshReady = true;
    }

    private static Vector3 ToLocalPt(DoorState st, float uMeters, float vMeters, float tNorm)
    {
        float uNorm = uMeters / MathF.Max(0.001f, st.Width);
        float vNorm = vMeters / MathF.Max(0.001f, st.Height);
        float y = st.BoxMin.y + vNorm * st.BoxSize.y;
        if (st.ThinIsX)
            return new Vector3(st.BoxMin.x + tNorm * st.BoxSize.x, y, st.BoxMin.z + uNorm * st.BoxSize.z);
        else
            return new Vector3(st.BoxMin.x + uNorm * st.BoxSize.x, y, st.BoxMin.z + tNorm * st.BoxSize.z);
    }

    private static Vector2 LocalToDoorMeters(DoorState st, Vector3 lp)
    {
        float uNorm = st.ThinIsX
            ? (lp.z - st.BoxMin.z) / MathF.Max(0.001f, st.BoxSize.z)
            : (lp.x - st.BoxMin.x) / MathF.Max(0.001f, st.BoxSize.x);
        float vNorm = (lp.y - st.BoxMin.y) / MathF.Max(0.001f, st.BoxSize.y);
        return new Vector2(uNorm * st.Width, vNorm * st.Height);
    }

    private static void AddQuadAutoWind(DoorState st, List<int> triList, Vector3 p0, Vector3 p1, Vector3 p2, Vector3 p3, Vector3 n, Vector2 uv0, Vector2 uv1, Vector2 uv2, Vector2 uv3)
    {
        int b = st.Verts.Count;
        st.Verts.Add(p0); st.Verts.Add(p1); st.Verts.Add(p2); st.Verts.Add(p3);
        st.Norms.Add(n); st.Norms.Add(n); st.Norms.Add(n); st.Norms.Add(n);
        st.Uvs.Add(uv0); st.Uvs.Add(uv1); st.Uvs.Add(uv2); st.Uvs.Add(uv3);
        if (Vector3.Dot(Vector3.Cross(p1 - p0, p2 - p0), n) < 0f)
        {
            triList.Add(b); triList.Add(b + 2); triList.Add(b + 1);
            triList.Add(b); triList.Add(b + 3); triList.Add(b + 2);
        }
        else
        {
            triList.Add(b); triList.Add(b + 1); triList.Add(b + 2);
            triList.Add(b); triList.Add(b + 2); triList.Add(b + 3);
        }
    }

    private static void BuildInitialDoorMesh(DoorState st)
    {
        st.Verts.Clear(); st.Norms.Clear(); st.Uvs.Clear();
        st.FaceTris.Clear(); st.RimTris.Clear();

        const int nx = 8, ny = 16;
        Vector3 nFront = st.ThinIsX ? Vector3.right : Vector3.forward;
        Vector3 nBack = -nFront;
        Vector3 nPosU = st.ThinIsX ? Vector3.forward : Vector3.right;
        Vector3 nNegU = -nPosU;

        for (int iy = 0; iy < ny; iy++)
        {
            float v0 = (iy / (float)ny) * st.Height, v1 = ((iy + 1) / (float)ny) * st.Height;
            float tv0 = iy / (float)ny, tv1 = (iy + 1) / (float)ny;
            for (int ix = 0; ix < nx; ix++)
            {
                float u0 = (ix / (float)nx) * st.Width, u1 = ((ix + 1) / (float)nx) * st.Width;
                float tu0 = ix / (float)nx, tu1 = (ix + 1) / (float)nx;

                // Front (+thick) & Back (-thick)
                AddQuadAutoWind(st, st.FaceTris,
                    ToLocalPt(st, u0, v0, 1f), ToLocalPt(st, u0, v1, 1f), ToLocalPt(st, u1, v1, 1f), ToLocalPt(st, u1, v0, 1f),
                    nFront, new(tu0, tv0), new(tu0, tv1), new(tu1, tv1), new(tu1, tv0));
                AddQuadAutoWind(st, st.FaceTris,
                    ToLocalPt(st, u1, v0, 0f), ToLocalPt(st, u1, v1, 0f), ToLocalPt(st, u0, v1, 0f), ToLocalPt(st, u0, v0, 0f),
                    nBack, new(tu1, tv0), new(tu1, tv1), new(tu0, tv1), new(tu0, tv0));
            }
        }

        // Solid outer perimeter edges of the door
        Vector2 z0 = Vector2.zero, z1 = Vector2.right, z2 = Vector2.one, z3 = Vector2.up;
        AddQuadAutoWind(st, st.FaceTris, ToLocalPt(st, 0, 0, 0), ToLocalPt(st, 0, st.Height, 0), ToLocalPt(st, 0, st.Height, 1), ToLocalPt(st, 0, 0, 1), nNegU, z0, z3, z2, z1);
        AddQuadAutoWind(st, st.FaceTris, ToLocalPt(st, st.Width, 0, 1), ToLocalPt(st, st.Width, st.Height, 1), ToLocalPt(st, st.Width, st.Height, 0), ToLocalPt(st, st.Width, 0, 0), nPosU, z0, z3, z2, z1);
        AddQuadAutoWind(st, st.FaceTris, ToLocalPt(st, 0, st.Height, 0), ToLocalPt(st, st.Width, st.Height, 0), ToLocalPt(st, st.Width, st.Height, 1), ToLocalPt(st, 0, st.Height, 1), Vector3.up, z0, z1, z2, z3);
        AddQuadAutoWind(st, st.FaceTris, ToLocalPt(st, 0, 0, 1), ToLocalPt(st, st.Width, 0, 1), ToLocalPt(st, st.Width, 0, 0), ToLocalPt(st, 0, 0, 0), Vector3.down, z0, z1, z2, z3);
    }

    private static float JaggedHoleRadius(float du, float dv, float baseRad, float seed)
    {
        float ang = MathF.Atan2(dv, du);
        // Natural splintered wood bullet hole shape (round with subtle radial splinters, ZERO square edges!)
        float jag = MathF.Sin(ang * 5f + seed) * 0.14f + MathF.Cos(ang * 9f - seed * 1.7f) * 0.10f;
        // Slight vertical wood-grain elongation
        float grain = 1f + 0.12f * MathF.Abs(MathF.Sin(ang));
        return baseRad * grain * (1f + jag);
    }

    private static bool PointInHole(Vector2 pt, Vector2 center, float baseRad, float seed)
    {
        float du = pt.x - center.x, dv = pt.y - center.y;
        float r = JaggedHoleRadius(du, dv, baseRad, seed);
        return (du * du + dv * dv) <= r * r;
    }

    /// <summary>
    /// Adaptively subdivides ONLY the door face triangles touching the bullet impact down to ~8mm fine triangles,
    /// carves an organic jagged-circular see-through hole through BOTH faces, and builds a 12-sided dark wood
    /// 3D inner thickness ring lining the inside of the hole!
    /// </summary>
    private static void CarveCircularDoorHole(DoorState st, float cu, float cv, float holeRad)
    {
        Vector2 center = new(cu, cv);
        float seed = cu * 137.3f + cv * 91.7f;
        float broadR = holeRad * 1.38f;
        float minEdgeSq = 0.000085f; // ~9mm fine resolution -> smooth jagged circle, ZERO pixelation!

        var nextFaceTris = new List<int>(st.FaceTris.Count + 256);

        void SubdivideAndCarve(int ia, int ib, int ic, Vector2 ma, Vector2 mb, Vector2 mc, Vector3 faceNorm, int depth)
        {
            // Broad AABB rejection in door-plane meters
            if (MathF.Max(ma.x, MathF.Max(mb.x, mc.x)) < cu - broadR || MathF.Min(ma.x, MathF.Min(mb.x, mc.x)) > cu + broadR ||
                MathF.Max(ma.y, MathF.Max(mb.y, mc.y)) < cv - broadR || MathF.Min(ma.y, MathF.Min(mb.y, mc.y)) > cv + broadR)
            {
                nextFaceTris.Add(ia); nextFaceTris.Add(ib); nextFaceTris.Add(ic);
                return;
            }

            bool inA = PointInHole(ma, center, holeRad, seed);
            bool inB = PointInHole(mb, center, holeRad, seed);
            bool inC = PointInHole(mc, center, holeRad, seed);

            if (inA && inB && inC) return; // Carved out -> SEE-THROUGH!

            float e0 = (mb - ma).sqrMagnitude;
            float e1 = (mc - mb).sqrMagnitude;
            float e2 = (ma - mc).sqrMagnitude;
            float maxE = MathF.Max(e0, MathF.Max(e1, e2));

            if (depth < 5 && maxE > minEdgeSq)
            {
                int AddMid(int p, int q)
                {
                    int idx = st.Verts.Count;
                    st.Verts.Add((st.Verts[p] + st.Verts[q]) * 0.5f);
                    st.Norms.Add(faceNorm);
                    st.Uvs.Add((st.Uvs[p] + st.Uvs[q]) * 0.5f);
                    return idx;
                }

                int mab = AddMid(ia, ib);
                int mbc = AddMid(ib, ic);
                int mca = AddMid(ic, ia);
                Vector2 mmab = (ma + mb) * 0.5f;
                Vector2 mmbc = (mb + mc) * 0.5f;
                Vector2 mmca = (mc + ma) * 0.5f;

                SubdivideAndCarve(ia, mab, mca, ma, mmab, mmca, faceNorm, depth + 1);
                SubdivideAndCarve(mab, ib, mbc, mmab, mb, mmbc, faceNorm, depth + 1);
                SubdivideAndCarve(mca, mbc, ic, mmca, mmbc, mc, faceNorm, depth + 1);
                SubdivideAndCarve(mab, mbc, mca, mmab, mmbc, mmca, faceNorm, depth + 1);
                return;
            }

            Vector2 cent = (ma + mb + mc) * 0.333333f;
            if (PointInHole(cent, center, holeRad, seed)) return; // Carved out -> SEE-THROUGH!

            nextFaceTris.Add(ia); nextFaceTris.Add(ib); nextFaceTris.Add(ic);
        }

        Vector3 nFront = st.ThinIsX ? Vector3.right : Vector3.forward;

        for (int i = 0; i < st.FaceTris.Count; i += 3)
        {
            int i0 = st.FaceTris[i], i1 = st.FaceTris[i + 1], i2 = st.FaceTris[i + 2];
            Vector3 fn = st.Norms[i0];
            // Only carve front & back door faces (leave 4 outer door edges untouched!)
            if (MathF.Abs(Vector3.Dot(fn, nFront)) < 0.8f)
            {
                nextFaceTris.Add(i0); nextFaceTris.Add(i1); nextFaceTris.Add(i2);
                continue;
            }

            Vector2 m0 = LocalToDoorMeters(st, st.Verts[i0]);
            Vector2 m1 = LocalToDoorMeters(st, st.Verts[i1]);
            Vector2 m2 = LocalToDoorMeters(st, st.Verts[i2]);

            SubdivideAndCarve(i0, i1, i2, m0, m1, m2, fn, 0);
        }

        st.FaceTris.Clear();
        st.FaceTris.AddRange(nextFaceTris);

        // Remove any old inner-rim triangles that now fall INSIDE this new overlapping hole so merged holes stay 100% open!
        var keptRimTris = new List<int>(st.RimTris.Count + 48);
        for (int i = 0; i < st.RimTris.Count; i += 3)
        {
            int a = st.RimTris[i], b = st.RimTris[i + 1], c = st.RimTris[i + 2];
            Vector2 mid = LocalToDoorMeters(st, (st.Verts[a] + st.Verts[b] + st.Verts[c]) * 0.333333f);
            if (!PointInHole(mid, center, holeRad * 0.96f, seed))
            {
                keptRimTris.Add(a); keptRimTris.Add(b); keptRimTris.Add(c);
            }
        }
        st.RimTris.Clear();
        st.RimTris.AddRange(keptRimTris);

        // Add a 12-sided 3D dark splintered-wood inner thickness rim ONLY along segments outside any earlier overlapping hole!
        const int segs = 12;
        for (int s = 0; s < segs; s++)
        {
            float a0 = (s / (float)segs) * MathF.PI * 2f;
            float a1 = ((s + 1) / (float)segs) * MathF.PI * 2f;
            float r0 = JaggedHoleRadius(MathF.Cos(a0), MathF.Sin(a0), holeRad * 1.02f, seed);
            float r1 = JaggedHoleRadius(MathF.Cos(a1), MathF.Sin(a1), holeRad * 1.02f, seed);

            float u0 = Math.Clamp(cu + MathF.Cos(a0) * r0, 0.005f, st.Width - 0.005f);
            float v0 = Math.Clamp(cv + MathF.Sin(a0) * r0, 0.005f, st.Height - 0.005f);
            float u1 = Math.Clamp(cu + MathF.Cos(a1) * r1, 0.005f, st.Width - 0.005f);
            float v1 = Math.Clamp(cv + MathF.Sin(a1) * r1, 0.005f, st.Height - 0.005f);

            // Skip rim segment if its midpoint lies inside an already-punched neighboring hole
            Vector2 segMid = new((u0 + u1) * 0.5f, (v0 + v1) * 0.5f);
            bool insidePrev = false;
            for (int h = 0; h < st.Holes.Count; h++)
            {
                var ph = st.Holes[h];
                if (PointInHole(segMid, new Vector2(ph.u, ph.v), ph.r * 0.96f, ph.seed)) { insidePrev = true; break; }
            }
            if (insidePrev) continue;

            float midA = (a0 + a1) * 0.5f;
            Vector3 inward = st.ThinIsX
                ? new Vector3(0f, -MathF.Sin(midA), -MathF.Cos(midA)).normalized
                : new Vector3(-MathF.Cos(midA), -MathF.Sin(midA), 0f).normalized;

            AddQuadAutoWind(st, st.RimTris,
                ToLocalPt(st, u0, v0, 0f), ToLocalPt(st, u1, v1, 0f),
                ToLocalPt(st, u1, v1, 1f), ToLocalPt(st, u0, v0, 1f),
                inward, Vector2.zero, Vector2.right, Vector2.one, Vector2.up);
        }
        st.Holes.Add((cu, cv, holeRad, seed));
    }

    private static void CommitDoorMesh(DoorState st)
    {
        if (st.DynamicMesh == null)
        {
            st.DynamicMesh = new Mesh();
            st.DynamicMesh.name = "Destr_OrganicDoorMesh";
        }
        else st.DynamicMesh.Clear();

        if (st.Verts.Count > 65000) st.DynamicMesh.indexFormat = UnityEngine.Rendering.IndexFormat.UInt32;
        st.DynamicMesh.vertices = new Il2CppStructArray<Vector3>(st.Verts.ToArray());
        st.DynamicMesh.normals = new Il2CppStructArray<Vector3>(st.Norms.ToArray());
        st.DynamicMesh.uv = new Il2CppStructArray<Vector2>(st.Uvs.ToArray());
        st.DynamicMesh.subMeshCount = 2;
        st.DynamicMesh.SetTriangles(new Il2CppStructArray<int>(st.FaceTris.ToArray()), 0);
        st.DynamicMesh.SetTriangles(new Il2CppStructArray<int>(st.RimTris.ToArray()), 1);
        st.DynamicMesh.RecalculateBounds();
        st.LeafMf.sharedMesh = st.DynamicMesh;
    }

    public static void OnExplosionNearDoor(Door door, Vector3 blastPos, float power)
    {
        if (door == null) return;
        var st = GetState(door);
        if (st.Shattered) return;

        Vector3 doorPos = door.leaf != null ? door.leaf.bounds.center : door.transform.position;
        float dist = Vector3.Distance(blastPos, doorPos);
        // Never detach doors on other floors or across distant rooms through solid walls!
        if (MathF.Abs(doorPos.y - blastPos.y) > 2.2f) return;

        float shatterR = Math.Clamp(1.15f + power * 0.22f, 1.25f, 1.95f);
        float detachR = Math.Clamp(1.90f + power * 0.26f, 2.05f, 2.85f);
        if (dist > detachR) return;

        Vector3 toDoor = doorPos - blastPos;
        Vector3 away = toDoor.sqrMagnitude > 0.001f ? toDoor.normalized : Vector3.forward;

        // If separated by a solid wall between blast and door (> 0.9m), don't detach doors in neighboring rooms!
        if (dist > 0.95f)
        {
            var hits = Physics.RaycastAll(new Ray(blastPos, away), dist - 0.15f, ~4, QueryTriggerInteraction.Ignore);
            if (hits != null)
            {
                for (int i = 0; i < hits.Length; i++)
                {
                    var c = hits[i].collider;
                    if (c == null || c.name.StartsWith("Destr_")) continue;
                    if (Door.Of(c) == door) continue;
                    string cn = (c.name ?? "").ToLowerInvariant();
                    if (cn.Contains("wall") || cn.Contains("floor") || cn.Contains("ceiling"))
                        return;
                }
            }
        }

        if (dist <= shatterR)
            ShatterDoor(door, st, doorPos, away, Math.Clamp(power * 8f, 9f, 24f));
        else if (!st.Detached)
            DetachDoor(door, st, doorPos, away, Math.Clamp(power * 5.2f, 7f, 16f));
    }

    private static void RemoveFromInteractableDoors(Door door)
    {
        try
        {
            door.enabled = false;
            if (Door.all != null) Door.all.Remove(door);
        }
        catch { }
    }

    private static void DetachDoor(Door door, DoorState st, Vector3 hitPoint, Vector3 impulseDir, float force)
    {
        if (st.Detached) return;
        st.Detached = true;

        DestructionAudio.PlayHingeSnap(hitPoint, 0.90f);
        DebrisManager.SpawnSparkShower(hitPoint, Vector3.up, impulseDir, 3);
        RemoveFromInteractableDoors(door);

        GameObject leafObj = door.leaf != null ? door.leaf.gameObject : (door.hinge != null ? door.hinge.gameObject : door.gameObject);
        leafObj.name = "Destr_DetachedDoor";

        try
        {
            if (door.handles != null)
                for (int i = 0; i < door.handles.Length; i++)
                    if (door.handles[i] != null && !door.handles[i].IsChildOf(leafObj.transform))
                        door.handles[i].SetParent(leafObj.transform, true);

            if (door.hinge != null && door.hinge.gameObject != leafObj)
            {
                var toMove = new List<Transform>();
                for (int i = 0; i < door.hinge.childCount; i++)
                {
                    var ch = door.hinge.GetChild(i);
                    if (ch != null && ch.gameObject != leafObj) toMove.Add(ch);
                }
                for (int i = 0; i < toMove.Count; i++)
                    toMove[i].SetParent(leafObj.transform, true);
            }
        }
        catch { }

        leafObj.transform.SetParent(null, true);

        var rb = leafObj.GetComponent<Rigidbody>();
        if (rb == null) rb = leafObj.AddComponent<Rigidbody>();
        rb.isKinematic = false;
        rb.mass = 26f;
        rb.linearDamping = 0.25f;
        rb.angularDamping = 0.35f;
        rb.AddForceAtPosition(impulseDir * force + Vector3.up * 2.0f, hitPoint, ForceMode.Impulse);
        rb.AddTorque(UnityEngine.Random.insideUnitSphere * 4.5f, ForceMode.Impulse);

        Plugin.LogSource?.LogInfo($"[Door] DETACHED {door.name} (with handles, tagged Destr_DetachedDoor)!");
    }

    /// <summary>
    /// Removes the entire Door Frame (Post L, Post R, Head) AND disables the Door object completely
    /// when an explosion breaches the wall holding that doorway — ZERO immortal floating frames & ZERO floating 'F'/'o' prompts!
    /// </summary>
    public static void DestroyDoorFrameAndPrompts(Door door, Vector3? blastPos = null)
    {
        if (door == null) return;
        try
        {
            var st = GetState(door);
            bool wasAlreadyHidden = !door.gameObject.activeInHierarchy;
            RemoveFromInteractableDoors(door);

            Material frameMat = null;
            var postMr = door.transform.Find("Post L")?.GetComponent<MeshRenderer>();
            if (postMr != null) frameMat = postMr.sharedMaterial;
            Vector3 center = door.transform.position + Vector3.up * 1.05f;

            // Detach or hide leaf/handles/posts/head so NOTHING floats in the doorway breach!
            if (door.leaf != null && !st.Detached)
                door.leaf.gameObject.SetActive(false);
            if (door.hinge != null && !st.Detached)
                door.hinge.gameObject.SetActive(false);

            var childCols = door.GetComponentsInChildren<Collider>(true);
            for (int i = 0; i < childCols.Length; i++)
                if (childCols[i] != null && !childCols[i].name.StartsWith("Destr_"))
                    childCols[i].enabled = false;

            var childRends = door.GetComponentsInChildren<MeshRenderer>(true);
            for (int i = 0; i < childRends.Length; i++)
                if (childRends[i] != null && !childRends[i].name.StartsWith("Destr_"))
                    childRends[i].enabled = false;

            door.gameObject.SetActive(false);
            st.Shattered = true;
            st.Detached = true;

            if (!wasAlreadyHidden)
            {
                Vector3 away = blastPos.HasValue ? (center - blastPos.Value).normalized : Vector3.up;
                if (away.sqrMagnitude < 0.01f) away = Vector3.up;
                for (int i = 0; i < 3; i++)
                {
                    Vector3 vel = (away + UnityEngine.Random.insideUnitSphere * 0.55f + Vector3.up * 0.25f).normalized * UnityEngine.Random.Range(4.0f, 9.0f);
                    Vector3 sz = new Vector3(0.08f, UnityEngine.Random.Range(0.35f, 0.72f), 0.14f);
                    DebrisManager.SpawnPlankChunk(center + UnityEngine.Random.insideUnitSphere * 0.45f, sz, vel, frameMat, new Color(0.18f, 0.18f, 0.19f), 2.0f, 14f);
                }
            }
        }
        catch { }
    }

    private static void ShatterDoor(Door door, DoorState st, Vector3 center, Vector3 blastDir, float force)
    {
        if (st.Shattered) return;
        st.Shattered = true;
        st.Detached = true;

        Material mat = st.OrigMat != null ? st.OrigMat : GetDoorMaterial(door);
        Bounds b = door.leaf != null ? door.leaf.bounds : new Bounds(center, new Vector3(0.9f, 2.0f, 0.08f));
        DestructionAudio.PlayHingeSnap(b.center, 0.95f);
        DestructionAudio.PlayWoodCrack(b.center, 0.88f);
        RemoveFromInteractableDoors(door);

        // Hide the entire Door INCLUDING its frame (Post L, Post R, Head) so ZERO floating door frame or floating 'F' interact dot remains!
        var childCols = door.GetComponentsInChildren<Collider>(true);
        for (int i = 0; i < childCols.Length; i++)
            if (childCols[i] != null) childCols[i].enabled = false;
        door.gameObject.SetActive(false);

        for (int i = 0; i < 6; i++)
        {
            Vector3 offset = new Vector3(
                UnityEngine.Random.Range(-b.extents.x * 0.7f, b.extents.x * 0.7f),
                UnityEngine.Random.Range(-b.extents.y * 0.8f, b.extents.y * 0.8f),
                UnityEngine.Random.Range(-b.extents.z * 0.5f, b.extents.z * 0.5f));
            Vector3 vel = (blastDir + UnityEngine.Random.insideUnitSphere * 0.55f + Vector3.up * 0.25f).normalized * UnityEngine.Random.Range(force * 0.45f, force * 0.95f);
            Vector3 plankSize = new Vector3(
                UnityEngine.Random.Range(0.10f, 0.26f),
                UnityEngine.Random.Range(0.28f, 0.60f),
                UnityEngine.Random.Range(0.025f, 0.05f));
            DebrisManager.SpawnPlankChunk(b.center + offset, plankSize, vel, mat, new Color(0.46f, 0.32f, 0.18f), 2.2f, 16f);
        }
    }

    private static Material GetDoorMaterial(Door door)
    {
        var rend = door.leaf != null ? door.leaf.GetComponentInChildren<Renderer>() : door.GetComponentInChildren<Renderer>();
        return rend != null ? rend.sharedMaterial : null;
    }
}
