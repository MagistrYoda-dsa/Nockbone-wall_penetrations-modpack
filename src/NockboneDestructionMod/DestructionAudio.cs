using System;
using UnityEngine;

namespace NockboneDestructionMod;

public enum RicochetKind
{
    PistolSmg,
    Shotgun,
    Rifle,
    HeavySniper
}

public static class DestructionAudio
{
    private static AudioClip[] _ricPistol;
    private static AudioClip[] _ricShotgun;
    private static AudioClip[] _ricRifle;
    private static AudioClip[] _ricHeavy;
    private static AudioClip[] _woodCrack;
    private static AudioClip[] _hingeSnap;
    private static AudioClip[] _wallCrumble;
    private static AudioClip[] _glassBoost;
    private static readonly System.Random _rng = new();

    // Zero-allocation pooled 3D AudioSources (12 slots, prefers idle slot so active clips never teleport/cut off!)
    private static readonly AudioSource[] _sfxPool = new AudioSource[12];
    private static int _sfxCursor;
    private static float _lastRicSfx = -10f;
    private static float _lastWoodSfx = -10f;
    private static float _lastGlassSfx = -10f;

    private static AudioSource GetPooledSource()
    {
        for (int i = 0; i < _sfxPool.Length; i++)
        {
            int idx = (_sfxCursor + i) % _sfxPool.Length;
            var s = _sfxPool[idx];
            if (s != null && !s.isPlaying)
            {
                _sfxCursor = (idx + 1) % _sfxPool.Length;
                return s;
            }
        }
        int slot = _sfxCursor++ % _sfxPool.Length;
        var src = _sfxPool[slot];
        if (src == null)
        {
            var go = new GameObject($"Destr_PooledSfx_{slot}");
            UnityEngine.Object.DontDestroyOnLoad(go);
            src = go.AddComponent<AudioSource>();
            src.playOnAwake = false;
            src.rolloffMode = AudioRolloffMode.Logarithmic;
            _sfxPool[slot] = src;
        }
        return src;
    }

    private static AudioClip PickAlive(ref AudioClip[] bank, Func<AudioClip[]> builder)
    {
        if (bank == null || bank.Length == 0 || bank[0] == null)
            bank = builder();
        if (bank == null || bank.Length == 0) return null;
        var c = bank[_rng.Next(bank.Length)];
        if (c == null)
        {
            bank = builder();
            if (bank != null && bank.Length > 0) c = bank[0];
        }
        return c;
    }

    private static void SafePlayAtPoint(AudioClip clip, Vector3 pos, float vol)
    {
        if (clip == null) return;
        try { AudioSource.PlayClipAtPoint(clip, pos, vol); } catch { }
    }

    public static void PlayRicochet(RicochetKind kind, Vector3 pos, float vol = 1.0f)
    {
        float now = Time.time;
        if (now - _lastRicSfx < 0.055f) return;
        _lastRicSfx = now;

        AudioClip clip = kind switch
        {
            RicochetKind.PistolSmg => PickAlive(ref _ricPistol, () => new[]
            {
                BuildBallisticRicochet(111, 2500f, 1180f, 0.115f, 52f, 0.38f),
                BuildBallisticRicochet(112, 2850f, 1340f, 0.105f, 64f, 0.34f)
            }),
            RicochetKind.Shotgun => PickAlive(ref _ricShotgun, () => new[]
            {
                BuildShotgunSpatter(211),
                BuildShotgunSpatter(212)
            }),
            RicochetKind.HeavySniper => PickAlive(ref _ricHeavy, () => new[]
            {
                BuildBallisticRicochet(411, 1520f, 430f, 0.225f, 38f, 0.92f),
                BuildBallisticRicochet(412, 1340f, 390f, 0.240f, 34f, 0.96f)
            }),
            _ => PickAlive(ref _ricRifle, () => new[]
            {
                BuildBallisticRicochet(311, 2150f, 790f, 0.155f, 46f, 0.65f),
                BuildBallisticRicochet(312, 1920f, 710f, 0.165f, 42f, 0.68f)
            })
        };
        PlayLoud3D(clip, pos, vol, 5.5f, 55f, 0.65f);
    }

    public static void PlayLoud3D(AudioClip clip, Vector3 pos, float vol = 1.0f, float minDist = 4.5f, float maxDist = 45f, float spatial = 0.72f)
    {
        if (clip == null) return;
        try
        {
            var src = GetPooledSource();
            src.transform.position = pos;
            src.spatialBlend = spatial;
            src.minDistance = minDist;
            src.maxDistance = maxDist;
            src.volume = Math.Clamp(vol, 0.05f, 1.0f);
            src.PlayOneShot(clip, 1.0f);
        }
        catch
        {
            SafePlayAtPoint(clip, pos, vol);
        }
    }

    public static void PlayGlassBoost(Vector3 pos, float vol = 0.80f)
    {
        float now = Time.time;
        if (now - _lastGlassSfx < 0.06f) return;
        _lastGlassSfx = now;
        var clip = PickAlive(ref _glassBoost, () => new[] { BuildGlassShatter(701), BuildGlassShatter(702) });
        PlayLoud3D(clip, pos, vol, 4.0f, 35f, 0.75f);
    }

    public static void PlayWoodCrack(Vector3 pos, float vol = 0.72f)
    {
        float now = Time.time;
        if (now - _lastWoodSfx < 0.065f) return;
        _lastWoodSfx = now;
        var clip = PickAlive(ref _woodCrack, () => new[] { BuildWoodCrack(401, 1.0f), BuildWoodCrack(402, 1.15f) });
        PlayLoud3D(clip, pos, vol, 3.5f, 30f, 0.75f);
    }

    public static void PlayHingeSnap(Vector3 pos, float vol = 0.90f)
    {
        var clip = PickAlive(ref _hingeSnap, () => new[] { BuildHingeSnap(501), BuildHingeSnap(502) });
        PlayLoud3D(clip, pos, vol, 4.0f, 35f, 0.75f);
    }

    public static void PlayWallCrumble(Vector3 pos, float vol = 0.94f)
    {
        var clip = PickAlive(ref _wallCrumble, () => new[] { BuildWallCrumble(601), BuildWallCrumble(602) });
        PlayLoud3D(clip, pos, vol, 6.0f, 55f, 0.70f);
    }

    /// <summary>
    /// Realistic ballistic ricochet:
    /// 1) Ultra-dry 8ms concrete/steel impact slap + short crisp metallic grain transient
    /// 2) Deformed tumbling bullet air-rip: moderate-Q swept bandpass noise modulated by physical tumble rate (35-65Hz)
    ///    (Sounds gritty and physical like real footage — ZERO cartoonish laser/cowboy sine whistle!)
    /// </summary>
    private static AudioClip BuildBallisticRicochet(int seed, float fStart, float fEnd, float dur, float tumbleHz, float weight)
    {
        const int sr = 44100;
        int len = (int)(sr * dur);
        var data = new float[len];
        var rng = new System.Random(seed);

        // Two cascaded moderate-Q biquad-style resonators (gritty turbulent bandpassed buzz, not pure sine!)
        float y1 = 0f, y2 = 0f;
        float z1 = 0f, z2 = 0f;
        float hp = 0f, prev = 0f;

        for (int i = 0; i < len; i++)
        {
            float t = (float)i / sr;
            float n = (float)(rng.NextDouble() * 2.0 - 1.0);

            // 1. Dry microsecond impact slap (0-10ms)
            hp = 0.72f * (hp + n - prev);
            prev = n;
            float crack = hp * MathF.Exp(-t * 280f) * (1.35f + weight * 0.45f);
            float bodyHit = MathF.Sin(2f * MathF.PI * (260f - 90f * weight) * t) * MathF.Exp(-t * 170f) * (0.35f + weight * 0.40f);

            // 2. Tumbling bullet air-rip (broadband noise shaped by moderate-Q swept bandpass + tumble AM)
            float u = Math.Clamp(t / dur, 0f, 1f);
            float freq = fEnd + (fStart - fEnd) * MathF.Pow(1f - u, 1.85f);
            float r1 = 0.945f + 0.016f * weight; // Moderate Q => gritty air-tear, NOT whistling sine!
            float w1 = 2f * MathF.PI * freq / sr;
            float a1 = -2f * r1 * MathF.Cos(w1);
            float a2 = r1 * r1;

            float env = MathF.Min(1f, t * 320f) * MathF.Exp(-t * (4.8f / dur));
            // Physical tumble flutter (flattened bullet spinning end-over-end in air)
            float tumble = 0.65f + 0.35f * MathF.Sin(2f * MathF.PI * tumbleHz * t);
            float drive = n * env * tumble;

            float y = drive - a1 * y1 - a2 * y2;
            y2 = y1; y1 = y;

            // Second higher air-hiss harmonic band (~1.65x freq, lower Q)
            float r2 = 0.89f;
            float w2 = 2f * MathF.PI * MathF.Min(freq * 1.65f, 8500f) / sr;
            float z = drive - (-2f * r2 * MathF.Cos(w2)) * z1 - (r2 * r2) * z2;
            z2 = z1; z1 = z;

            float whiz = (y * 0.105f + z * 0.062f) * (0.90f + weight * 0.45f);
            float airHiss = hp * env * 0.18f;

            data[i] = MathF.Tanh((crack + bodyHit + whiz + airHiss) * 1.40f) * 0.97f;
        }
        return MakeClip($"Destr_BallRic_{seed}", data, sr);
    }

    private static AudioClip BuildShotgunSpatter(int seed)
    {
        const int sr = 44100;
        int len = (int)(sr * 0.095f);
        var data = new float[len];
        var rng = new System.Random(seed);
        float hp = 0f, prev = 0f, y1 = 0f, y2 = 0f;
        float[] offs = { 0f, 0.011f, 0.024f };

        for (int i = 0; i < len; i++)
        {
            float t = (float)i / sr;
            float n = (float)(rng.NextDouble() * 2.0 - 1.0);
            hp = 0.68f * (hp + n - prev);
            prev = n;

            float snaps = 0f;
            for (int k = 0; k < offs.Length; k++)
            {
                if (t >= offs[k])
                {
                    float dt = t - offs[k];
                    snaps += hp * MathF.Exp(-dt * 260f) * (0.95f - k * 0.22f);
                }
            }

            float freq = 1900f - 850f * (t / 0.095f);
            float r = 0.92f;
            float w = 2f * MathF.PI * freq / sr;
            float y = (n * MathF.Exp(-t * 36f)) - (-2f * r * MathF.Cos(w)) * y1 - (r * r) * y2;
            y2 = y1; y1 = y;

            data[i] = MathF.Tanh((snaps + y * 0.08f) * 1.15f) * 0.90f;
        }
        return MakeClip($"Destr_ShotRic_{seed}", data, sr);
    }

    private static AudioClip BuildGlassShatter(int seed)
    {
        const int sr = 44100;
        int len = (int)(sr * 0.48f);
        var data = new float[len];
        var rng = new System.Random(seed);
        float hp = 0f, prev = 0f;
        var shardT = new float[10];
        var shardF = new float[10];
        for (int k = 0; k < 10; k++)
        {
            shardT[k] = k == 0 ? 0f : (float)(rng.NextDouble() * 0.26);
            shardF[k] = 3200f + (float)(rng.NextDouble() * 5500f);
        }
        for (int i = 0; i < len; i++)
        {
            float t = (float)i / sr;
            float n = (float)(rng.NextDouble() * 2.0 - 1.0);
            hp = 0.58f * (hp + n - prev);
            prev = n;
            float crash = hp * MathF.Exp(-t * 17f) * 1.15f;
            float chimes = 0f;
            for (int k = 0; k < 10; k++)
            {
                if (t >= shardT[k])
                {
                    float dt = t - shardT[k];
                    chimes += MathF.Sin(2f * MathF.PI * shardF[k] * dt) * MathF.Exp(-dt * 42f) * 0.22f;
                }
            }
            data[i] = MathF.Tanh((crash + chimes) * 1.18f) * 0.94f;
        }
        return MakeClip($"Destr_Glass_{seed}", data, sr);
    }

    private static AudioClip BuildWoodCrack(int seed, float pitch)
    {
        const int sr = 44100;
        int len = (int)(sr * 0.19f);
        var data = new float[len];
        var rng = new System.Random(seed);
        float lp = 0f;
        for (int i = 0; i < len; i++)
        {
            float t = (float)i / sr;
            float n = (float)(rng.NextDouble() * 2.0 - 1.0);
            lp += (n - lp) * 0.32f;
            float snap1 = lp * MathF.Exp(-t * 45f) * 1.1f;
            float snap2 = (t > 0.030f) ? n * MathF.Exp(-(t - 0.030f) * 68f) * 0.65f : 0f;
            float thud = MathF.Sin(2f * MathF.PI * 195f * pitch * t) * MathF.Exp(-t * 38f) * 0.45f;
            data[i] = MathF.Tanh((snap1 + snap2 + thud) * 1.15f) * 0.88f;
        }
        return MakeClip($"Destr_Wood_{seed}", data, sr);
    }

    private static AudioClip BuildHingeSnap(int seed)
    {
        const int sr = 44100;
        int len = (int)(sr * 0.38f);
        var data = new float[len];
        var rng = new System.Random(seed);
        float lp = 0f;
        for (int i = 0; i < len; i++)
        {
            float t = (float)i / sr;
            float n = (float)(rng.NextDouble() * 2.0 - 1.0);
            lp += (n - lp) * 0.22f;
            float metal = (MathF.Sin(2f * MathF.PI * 1850f * t) + 0.7f * MathF.Sin(2f * MathF.PI * 3120f * t)) * MathF.Exp(-t * 50f) * 0.65f;
            float thump = MathF.Sin(2f * MathF.PI * (120f * MathF.Exp(-t * 15f) + 55f) * t) * MathF.Exp(-t * 12f) * 0.75f;
            float crunch = lp * MathF.Exp(-t * 14f) * 0.85f;
            data[i] = MathF.Tanh((metal + thump + crunch) * 1.15f) * 0.92f;
        }
        return MakeClip($"Destr_Hinge_{seed}", data, sr);
    }

    private static AudioClip BuildWallCrumble(int seed)
    {
        const int sr = 44100;
        int len = (int)(sr * 0.92f);
        var data = new float[len];
        var rng = new System.Random(seed);
        float lp = 0f;
        for (int i = 0; i < len; i++)
        {
            float t = (float)i / sr;
            float n = (float)(rng.NextDouble() * 2.0 - 1.0);
            lp += (n - lp) * 0.14f;
            float crack = MathF.Sin(2f * MathF.PI * 82f * t) * MathF.Exp(-t * 9f) * 0.7f;
            float rumble = lp * MathF.Exp(-t * 3.2f) * 1.2f;
            float pebbles = (rng.NextDouble() > 0.985 && t > 0.12f) ? n * MathF.Exp(-t * 2.2f) * 0.9f : 0f;
            data[i] = MathF.Tanh((crack + rumble + pebbles) * 1.1f) * 0.92f;
        }
        return MakeClip($"Destr_Wall_{seed}", data, sr);
    }

    private static AudioClip MakeClip(string name, float[] data, int sr)
    {
        var clip = AudioClip.Create(name, data.Length, 1, sr, false);
        clip.SetData(data, 0);
        clip.hideFlags = HideFlags.DontUnloadUnusedAsset;
        UnityEngine.Object.DontDestroyOnLoad(clip);
        return clip;
    }
}
