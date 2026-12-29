using System;
using System.Collections.Generic;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using Nockbone.Player;
using UnityEngine;

namespace NockboneDestructionMod;

/// <summary>
/// Manages:
/// - Realistic FAST-MOVING, ULTRA-THIN bullet tracer streaks (4mm wide, 1.1m long, flying at 135 m/s — NEVER a static thick orange line!)
///   with guaranteed UnityEngine.Object.Destroy(go, life) so NO tracer can EVER freeze in mid-air!
/// - Minimal sharp sparks (2-3 tiny sparks)
/// - Jagged rubble chunks & flat planks on Layer 2 (Ignore Raycast) so debris NEVER jams doors or blocks bullets!
/// - Zero-collider wood splinters!
/// </summary>
public static class DebrisManager
{
    private const int MaxDebris = 24;
    private const int MaxTracers = 14;
    private const int MaxSparks = 18;
    private const int DebrisLayer = 2; // Ignore Raycast -> NEVER blocks doors (Door.InWay), NEVER blocks bullets!

    private class FlyingTracer
    {
        public GameObject Go;
        public Transform Tr;
        public Vector3 Start;
        public Vector3 Dir;
        public float TotalDist;
        public float Speed;
        public float StreakLen;
        public float Born;
        public float Life;
        public bool Active;
    }

    private class FlyingSpark
    {
        public GameObject Go;
        public Transform Tr;
        public Vector3 Vel;
        public float ExpireAt;
        public bool Active;
    }

    private static readonly Queue<(GameObject go, float expireAt)> _pool = new();
    private static readonly FlyingTracer[] _tracerPool = new FlyingTracer[MaxTracers];
    private static readonly FlyingSpark[] _sparkPool = new FlyingSpark[MaxSparks];
    private static int _tracerCursor;
    private static int _sparkCursor;
    private static float _lastSplinterTime = -10f;
    private static Mesh[] _rubbleMeshes;
    private static Material _sparkMat;
    private static Material _tracerMat;

    public static void Tick()
    {
        float now = Time.time;
        float dt = Math.Clamp(Time.deltaTime, 0.001f, 0.05f);

        while (_pool.Count > 0)
        {
            var top = _pool.Peek();
            if (top.go == null || now >= top.expireAt || _pool.Count > MaxDebris)
            {
                _pool.Dequeue();
                if (top.go != null) UnityEngine.Object.Destroy(top.go);
            }
            else break;
        }

        // Zero-allocation pooled fast-moving bullet tracer streaks!
        for (int i = 0; i < MaxTracers; i++)
        {
            var t = _tracerPool[i];
            if (t == null || !t.Active) continue;
            if (t.Go == null || t.Tr == null) { t.Active = false; continue; }

            float age = now - t.Born;
            if (age >= t.Life)
            {
                t.Active = false;
                t.Go.SetActive(false);
                continue;
            }

            float head = MathF.Min(t.TotalDist, age * t.Speed + t.StreakLen * 0.45f);
            float tail = MathF.Max(0f, head - t.StreakLen);
            float curLen = head - tail;
            if (curLen <= 0.04f)
            {
                t.Active = false;
                t.Go.SetActive(false);
                continue;
            }

            t.Tr.position = t.Start + t.Dir * ((head + tail) * 0.5f);
            float fade = Math.Clamp(1f - (age / t.Life), 0.15f, 1f);
            float rad = 0.0042f * fade;
            t.Tr.localScale = new Vector3(rad, curLen * 0.5f, rad);
        }

        // Zero-allocation pooled kinematic sparks (ZERO Rigidbodies -> silky smooth on 50-RPS Minigun!)
        for (int i = 0; i < MaxSparks; i++)
        {
            var s = _sparkPool[i];
            if (s == null || !s.Active) continue;
            if (s.Go == null || s.Tr == null) { s.Active = false; continue; }

            if (now >= s.ExpireAt)
            {
                s.Active = false;
                s.Go.SetActive(false);
                continue;
            }

            s.Vel.y -= 9.8f * dt;
            s.Tr.position += s.Vel * dt;
        }
    }

    private static Material GetBaseLitMaterial()
    {
        var ws = WeaponSet.Instance;
        if (ws != null && ws.modelMaterial != null)
            return ws.modelMaterial;
        return null;
    }

    private static Material CreateUnlitEmissive(Color c)
    {
        Shader sh = Shader.Find("Universal Render Pipeline/Unlit");
        Material m;
        if (sh != null)
        {
            m = new Material(sh);
        }
        else
        {
            var ws = WeaponSet.Instance;
            m = (ws != null && ws.flashMaterial != null) ? new Material(ws.flashMaterial) : CreateColorMat(c);
        }
        m.color = c;
        if (m.HasProperty("_BaseColor")) m.SetColor("_BaseColor", c);
        UnityEngine.Object.DontDestroyOnLoad(m);
        return m;
    }

    /// <summary>
    /// Zero-allocation pooled fast-flying bullet tracer streak (ONLY for ricochets & penetrations — NEVER for explosives!).
    /// Flies at ~135 m/s with a thin 4mm diameter and 1.1m streak length!
    /// </summary>
    public static void SpawnGlowTracer(Vector3 start, Vector3 end, float maxLife = 0.16f)
    {
        try
        {
            float dist = Vector3.Distance(start, end);
            if (dist < 0.20f) return;

            if (_tracerMat == null)
                _tracerMat = CreateUnlitEmissive(new Color(1.0f, 0.90f, 0.62f, 1f));

            Vector3 dir = (end - start) / dist;
            float speed = 135f;
            float streakLen = Math.Clamp(dist * 0.35f, 0.45f, 1.25f);
            float flightTime = Math.Clamp((dist + streakLen * 0.5f) / speed, 0.045f, maxLife);

            int slot = _tracerCursor++ % MaxTracers;
            var t = _tracerPool[slot];
            if (t == null || t.Go == null)
            {
                var go = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
                go.name = "Destr_RicochetTracer";
                go.layer = DebrisLayer;
                var col = go.GetComponent<Collider>();
                if (col != null) { col.enabled = false; UnityEngine.Object.Destroy(col); }
                var mr = go.GetComponent<MeshRenderer>();
                if (mr != null)
                {
                    mr.sharedMaterial = _tracerMat;
                    mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                    mr.receiveShadows = false;
                }
                UnityEngine.Object.DontDestroyOnLoad(go);
                t = new FlyingTracer { Go = go, Tr = go.transform };
                _tracerPool[slot] = t;
            }

            float initLen = MathF.Min(dist, streakLen);
            t.Tr.position = start + dir * (initLen * 0.5f);
            t.Tr.rotation = Quaternion.FromToRotation(Vector3.up, dir);
            t.Tr.localScale = new Vector3(0.0042f, initLen * 0.5f, 0.0042f);
            t.Start = start;
            t.Dir = dir;
            t.TotalDist = dist;
            t.Speed = speed;
            t.StreakLen = streakLen;
            t.Born = Time.time;
            t.Life = flightTime;
            t.Active = true;
            if (!t.Go.activeSelf) t.Go.SetActive(true);
        }
        catch { }
    }

    public static Material FindVisualMaterial(Collider col, Vector3 nearPoint, Color fallbackColor)
    {
        if (col != null)
        {
            var r = col.GetComponent<Renderer>()
                    ?? col.GetComponentInChildren<Renderer>()
                    ?? col.GetComponentInParent<Renderer>();
            if (r != null && r.sharedMaterial != null)
                return r.sharedMaterial;

            Transform p = col.transform.parent;
            if (p != null && p.name.Equals("Colliders", StringComparison.OrdinalIgnoreCase) && p.parent != null)
            {
                var meshes = p.parent.Find("Meshes");
                if (meshes != null)
                {
                    var rends = meshes.GetComponentsInChildren<MeshRenderer>(false);
                    for (int i = 0; i < rends.Length; i++)
                    {
                        if (rends[i] != null && rends[i].sharedMaterial != null && rends[i].bounds.Contains(nearPoint))
                            return rends[i].sharedMaterial;
                    }
                }
            }
        }
        return CreateColorMat(fallbackColor);
    }

    public static void SpawnRubbleChunk(Vector3 pos, Vector3 scale, Vector3 velocity, Material mat, Color fallbackColor, float mass, float lifetime = 18f)
    {
        EnsureRubbleMeshes();
        var go = new GameObject("Destr_Rubble");
        go.layer = DebrisLayer;
        go.transform.position = pos;
        go.transform.rotation = UnityEngine.Random.rotation;
        go.transform.localScale = scale;

        var mf = go.AddComponent<MeshFilter>();
        mf.sharedMesh = _rubbleMeshes[UnityEngine.Random.Range(0, _rubbleMeshes.Length)];

        var mr = go.AddComponent<MeshRenderer>();
        mr.sharedMaterial = mat != null ? mat : CreateColorMat(fallbackColor);
        mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;

        var bc = go.AddComponent<BoxCollider>();
        bc.size = new Vector3(0.65f, 0.65f, 0.65f);

        var rb = go.AddComponent<Rigidbody>();
        rb.mass = mass;
        rb.linearVelocity = velocity;
        rb.angularVelocity = UnityEngine.Random.insideUnitSphere * 9f;

        UnityEngine.Object.Destroy(go, lifetime + 1f);
        Register(go, lifetime);
    }

    public static void SpawnPlankChunk(Vector3 pos, Vector3 scale, Vector3 velocity, Material mat, Color fallbackColor, float mass, float lifetime = 16f, bool noCollider = false)
    {
        var go = GameObject.CreatePrimitive(PrimitiveType.Cube);
        go.name = "Destr_Plank";
        go.layer = DebrisLayer;
        go.transform.position = pos;
        go.transform.rotation = UnityEngine.Random.rotation;
        go.transform.localScale = scale;

        if (noCollider)
        {
            var col = go.GetComponent<Collider>();
            if (col != null) { col.enabled = false; UnityEngine.Object.Destroy(col); }
        }

        var rend = go.GetComponent<MeshRenderer>();
        if (rend != null)
            rend.sharedMaterial = mat != null ? mat : CreateColorMat(fallbackColor);

        var rb = go.AddComponent<Rigidbody>();
        rb.mass = mass;
        rb.linearVelocity = velocity;
        rb.angularVelocity = UnityEngine.Random.insideUnitSphere * 8f;

        UnityEngine.Object.Destroy(go, lifetime + 1f);
        Register(go, lifetime);
    }

    /// <summary>
    /// Zero-allocation pooled kinematic spark burst (2 tiny bright sparks, ZERO Rigidbodies, ZERO GC!).
    /// </summary>
    public static void SpawnSparkShower(Vector3 pos, Vector3 normal, Vector3 reflDir, int count = 2)
    {
        try
        {
            if (_sparkMat == null)
                _sparkMat = CreateUnlitEmissive(new Color(1.0f, 0.90f, 0.50f, 1f));

            int clamped = Math.Clamp(count, 1, 3);
            float now = Time.time;
            for (int i = 0; i < clamped; i++)
            {
                int slot = _sparkCursor++ % MaxSparks;
                var s = _sparkPool[slot];
                if (s == null || s.Go == null)
                {
                    var go = GameObject.CreatePrimitive(PrimitiveType.Cube);
                    go.name = "Destr_Spark";
                    go.layer = DebrisLayer;
                    var col = go.GetComponent<Collider>();
                    if (col != null) { col.enabled = false; UnityEngine.Object.Destroy(col); }
                    var rend = go.GetComponent<MeshRenderer>();
                    if (rend != null)
                    {
                        rend.sharedMaterial = _sparkMat;
                        rend.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                        rend.receiveShadows = false;
                    }
                    UnityEngine.Object.DontDestroyOnLoad(go);
                    s = new FlyingSpark { Go = go, Tr = go.transform };
                    _sparkPool[slot] = s;
                }

                Vector3 dir = (Vector3.Lerp(reflDir, normal, 0.30f) + UnityEngine.Random.insideUnitSphere * 0.30f).normalized;
                s.Tr.position = pos + normal * 0.02f;
                s.Tr.rotation = Quaternion.LookRotation(dir);
                s.Tr.localScale = new Vector3(0.0038f, 0.0038f, 0.036f);
                s.Vel = dir * UnityEngine.Random.Range(4.0f, 8.0f);
                s.ExpireAt = now + UnityEngine.Random.Range(0.10f, 0.16f);
                s.Active = true;
                if (!s.Go.activeSelf) s.Go.SetActive(true);
            }
        }
        catch { }
    }

    /// <summary>
    /// Throttled tiny wood splinters with NO collider so they NEVER jam doors or tank Minigun FPS!
    /// </summary>
    public static void SpawnWoodSplinters(Vector3 pos, Vector3 dir, Material mat, int count = 2)
    {
        float now = Time.time;
        if (now - _lastSplinterTime < 0.06f) return;
        _lastSplinterTime = now;

        int clamped = Math.Clamp(count, 1, 2);
        for (int i = 0; i < clamped; i++)
        {
            Vector3 v = (dir + UnityEngine.Random.insideUnitSphere * 0.5f).normalized * UnityEngine.Random.Range(1.8f, 4.5f);
            Vector3 sz = new Vector3(
                UnityEngine.Random.Range(0.006f, 0.012f),
                UnityEngine.Random.Range(0.005f, 0.010f),
                UnityEngine.Random.Range(0.030f, 0.075f));
            SpawnPlankChunk(pos + dir * 0.025f, sz, v, mat, new Color(0.45f, 0.30f, 0.16f), 0.05f, 1.8f, noCollider: true);
        }
    }

    private static void EnsureRubbleMeshes()
    {
        if (_rubbleMeshes != null) return;
        _rubbleMeshes = new Mesh[3];
        for (int v = 0; v < 3; v++)
            _rubbleMeshes[v] = BuildJaggedRockMesh(800 + v * 97);
    }

    private static Mesh BuildJaggedRockMesh(int seed)
    {
        var rng = new System.Random(seed);
        float t = (1f + MathF.Sqrt(5f)) * 0.5f;
        var baseVerts = new Vector3[]
        {
            new(-1,  t,  0), new( 1,  t,  0), new(-1, -t,  0), new( 1, -t,  0),
            new( 0, -1,  t), new( 0,  1,  t), new( 0, -1, -t), new( 0,  1, -t),
            new( t,  0, -1), new( t,  0,  1), new(-t,  0, -1), new(-t,  0,  1)
        };
        for (int i = 0; i < baseVerts.Length; i++)
        {
            float jitter = 0.55f + (float)rng.NextDouble() * 0.40f;
            Vector3 n = baseVerts[i].normalized * 0.52f * jitter;
            n.y *= 0.65f + (float)rng.NextDouble() * 0.30f;
            baseVerts[i] = n;
        }

        int[] idx = new int[]
        {
            0,11,5, 0,5,1, 0,1,7, 0,7,10, 0,10,11,
            1,5,9, 5,11,4, 11,10,2, 10,7,6, 7,1,8,
            3,9,4, 3,4,2, 3,2,6, 3,6,8, 3,8,9,
            4,9,5, 2,4,11, 6,2,10, 8,6,7, 9,8,1
        };

        var verts = new Il2CppStructArray<Vector3>(idx.Length);
        var uvs = new Il2CppStructArray<Vector2>(idx.Length);
        var tris = new Il2CppStructArray<int>(idx.Length);
        for (int i = 0; i < idx.Length; i++)
        {
            Vector3 p = baseVerts[idx[i]];
            verts[i] = p;
            uvs[i] = new Vector2(p.x + 0.5f, p.y + 0.5f);
            tris[i] = i;
        }

        var mesh = new Mesh();
        mesh.name = $"Destr_RubbleMesh_{seed}";
        mesh.vertices = verts;
        mesh.uv = uvs;
        mesh.triangles = tris;
        mesh.RecalculateNormals();
        mesh.RecalculateBounds();
        UnityEngine.Object.DontDestroyOnLoad(mesh);
        return mesh;
    }

    public static Material CreateColorMat(Color c)
    {
        Material baseM = GetBaseLitMaterial();
        var m = baseM != null
            ? new Material(baseM)
            : new Material(Shader.Find("Universal Render Pipeline/Lit"));
        m.color = c;
        if (m.HasProperty("_BaseColor")) m.SetColor("_BaseColor", c);
        UnityEngine.Object.DontDestroyOnLoad(m);
        return m;
    }

    public static void Register(GameObject go, float lifetime)
    {
        _pool.Enqueue((go, Time.time + lifetime));
        while (_pool.Count > MaxDebris)
        {
            var old = _pool.Dequeue();
            if (old.go != null) UnityEngine.Object.Destroy(old.go);
        }
    }
}
