using System;
using System.IO;
using System.Reflection;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using UnityEngine;

namespace NockboneChigurhMod;

public static class ChigurhAudio
{
    private static Il2CppReferenceArray<AudioClip> _shotgunClips;
    private static Il2CppReferenceArray<AudioClip> _boltClips;

    public static Il2CppReferenceArray<AudioClip> SuppressedShotgunClips
    {
        get
        {
            if (_shotgunClips == null || _shotgunClips.Length == 0 || _shotgunClips[0] == null)
                _shotgunClips = BuildShotgunVariants();
            return _shotgunClips;
        }
    }

    public static Il2CppReferenceArray<AudioClip> CaptiveBoltClips
    {
        get
        {
            if (_boltClips == null || _boltClips.Length == 0 || _boltClips[0] == null)
                _boltClips = BuildCaptiveBoltVariants();
            return _boltClips;
        }
    }
    private static readonly System.Random _playRng = new();

    public static void PlayShot3D(int weaponIndex, Vector3 pos, float volume = 0.92f)
    {
        try
        {
            AudioClip clip = null;
            if (weaponIndex == Plugin.ShotgunIndex)
            {
                var arr = SuppressedShotgunClips;
                if (arr != null && arr.Length > 0) clip = arr[_playRng.Next(arr.Length)];
            }
            else if (weaponIndex == Plugin.AirBoltIndex)
            {
                var arr = CaptiveBoltClips;
                if (arr != null && arr.Length > 0) clip = arr[_playRng.Next(arr.Length)];
            }
            if (clip != null)
                AudioSource.PlayClipAtPoint(clip, pos, volume);
        }
        catch { }
    }

    private static Il2CppReferenceArray<AudioClip> BuildShotgunVariants()
    {
        float[] pcm = LoadEmbeddedWavPcm("chigurh_shotgun.wav", out int sr);
        var arr = new Il2CppReferenceArray<AudioClip>(3);
        if (pcm != null && pcm.Length > 0)
        {
            arr[0] = CreateResampledClip("Chigurh_MovieShot_0", pcm, sr, 1.00f);
            arr[1] = CreateResampledClip("Chigurh_MovieShot_1", pcm, sr, 0.97f);
            arr[2] = CreateResampledClip("Chigurh_MovieShot_2", pcm, sr, 1.03f);
            Plugin.LogSource?.LogInfo($"Loaded embedded movie shotgun WAV ({pcm.Length} samples @ {sr}Hz)");
        }
        else
        {
            arr[0] = BuildMovieSuppressedShotgun(1187, 1.00f);
            arr[1] = BuildMovieSuppressedShotgun(1980, 0.96f);
            arr[2] = BuildMovieSuppressedShotgun(2007, 1.04f);
        }
        return arr;
    }

    private static float[] LoadEmbeddedWavPcm(string suffix, out int sampleRate)
    {
        sampleRate = 44100;
        try
        {
            var asm = Assembly.GetExecutingAssembly();
            string resName = null;
            foreach (var n in asm.GetManifestResourceNames())
                if (n.EndsWith(suffix, StringComparison.OrdinalIgnoreCase)) { resName = n; break; }
            if (resName == null) return null;

            using var stream = asm.GetManifestResourceStream(resName);
            using var br = new BinaryReader(stream);
            byte[] bytes = br.ReadBytes((int)stream.Length);
            if (bytes.Length < 44) return null;

            sampleRate = BitConverter.ToInt32(bytes, 24);
            // Find 'data' chunk
            int pos = 12;
            while (pos + 8 <= bytes.Length)
            {
                string id = System.Text.Encoding.ASCII.GetString(bytes, pos, 4);
                int chunkSize = BitConverter.ToInt32(bytes, pos + 4);
                if (id == "data")
                {
                    int dataStart = pos + 8;
                    int sampleCount = Math.Min(chunkSize, bytes.Length - dataStart) / 2;
                    var pcm = new float[sampleCount];
                    for (int i = 0; i < sampleCount; i++)
                        pcm[i] = BitConverter.ToInt16(bytes, dataStart + i * 2) / 32768f;
                    return pcm;
                }
                pos += 8 + chunkSize;
            }
        }
        catch (Exception ex)
        {
            Plugin.LogSource?.LogWarning($"Failed to load embedded WAV: {ex.Message}");
        }
        return null;
    }

    private static AudioClip CreateResampledClip(string name, float[] src, int sr, float rate)
    {
        int outLen = Math.Max(1, (int)(src.Length / rate));
        var data = new float[outLen];
        for (int i = 0; i < outLen; i++)
        {
            float p = i * rate;
            int idx = (int)p;
            float frac = p - idx;
            float s0 = idx < src.Length ? src[idx] : 0f;
            float s1 = (idx + 1) < src.Length ? src[idx + 1] : s0;
            data[i] = s0 + (s1 - s0) * frac;
        }
        var clip = AudioClip.Create(name, outLen, 1, sr, false);
        clip.SetData(data, 0);
        clip.hideFlags = HideFlags.DontUnloadUnusedAsset;
        UnityEngine.Object.DontDestroyOnLoad(clip);
        return clip;
    }

    private static Il2CppReferenceArray<AudioClip> BuildCaptiveBoltVariants()
    {
        var arr = new Il2CppReferenceArray<AudioClip>(3);
        arr[0] = BuildMovieCaptiveBolt(3001, 1.00f);
        arr[1] = BuildMovieCaptiveBolt(3002, 0.97f);
        arr[2] = BuildMovieCaptiveBolt(3003, 1.03f);
        return arr;
    }

    /// <summary>
    /// Anton Chigurh's Remington 11-87 Suppressed Shotgun (No Country for Old Men):
    /// Tight, dry, compressed pneumatic "PHHUT-CHHK" baffle chuff + crisp semi-auto bolt clack.
    /// Zero boomy sub-bass / grenade-launcher thoomp!
    /// </summary>
    private static AudioClip BuildMovieSuppressedShotgun(int seed, float pitchMul)
    {
        const int sr = 44100;
        const float duration = 0.28f;
        int len = (int)(sr * duration);
        var data = new float[len];
        var rng = new System.Random(seed);

        // Two-pole bandpass / highpass filter state to keep sound tight & dry (no sub-bass boom!)
        float lp1 = 0f, hp1 = 0f, prevIn1 = 0f;
        float lp2 = 0f, hp2 = 0f, prevIn2 = 0f;

        for (int i = 0; i < len; i++)
        {
            float t = (float)i / sr;
            float n = (float)(rng.NextDouble() * 2.0 - 1.0);

            // 1. Fast compressed pneumatic pop (180Hz -> 95Hz, decays in ~28ms, ZERO long sub-bass!)
            float popFreq = (175f * MathF.Exp(-t * 55f) + 92f) * pitchMul;
            float popEnv = MathF.Min(1f, t * 500f) * MathF.Exp(-t * 48f);
            float pop = MathF.Sin(2f * MathF.PI * popFreq * t) * popEnv * 0.58f;

            // 2. Iconic hollow baffle chuff ("PHHUT / CHHFF"): bandpass ~500-1700 Hz
            lp1 += (n - lp1) * (0.22f * pitchMul);
            hp1 = 0.88f * (hp1 + lp1 - prevIn1);
            prevIn1 = lp1;
            float chuffEnv = MathF.Min(1f, t * 400f) * MathF.Exp(-t * 24f);
            float chuff = hp1 * chuffEnv * 1.45f;

            // 3. Dry pressurized high-mid air spit ("TSSH") right at muzzle exit (~1800-4500 Hz)
            lp2 += (n - lp2) * 0.55f;
            hp2 = 0.72f * (hp2 + lp2 - prevIn2);
            prevIn2 = lp2;
            float spitEnv = MathF.Exp(-t * 36f);
            float spit = hp2 * spitEnv * 0.52f;

            // 4. Crisp Remington 11-87 semi-auto mechanical bolt cycle ("CLACK-SHIK") at 52ms and 92ms
            float mech = 0f;
            if (t >= 0.052f && t < 0.088f)
            {
                float bt = t - 0.052f;
                float m1 = MathF.Sin(2f * MathF.PI * 2350f * pitchMul * bt) + 0.6f * MathF.Sin(2f * MathF.PI * 3900f * bt);
                mech += m1 * MathF.Exp(-bt * 165f) * 0.24f;
            }
            if (t >= 0.092f && t < 0.130f)
            {
                float bt = t - 0.092f;
                float m2 = MathF.Sin(2f * MathF.PI * 2850f * pitchMul * bt) + 0.5f * MathF.Sin(2f * MathF.PI * 4400f * bt);
                mech += m2 * MathF.Exp(-bt * 185f) * 0.19f;
            }

            float sample = pop + chuff + spit + mech;
            // Soft saturation clip for punchy realism
            data[i] = MathF.Tanh(sample * 1.15f) * 0.92f;
        }

        var clip = AudioClip.Create($"Chigurh_Shotgun_{seed}", len, 1, sr, false);
        clip.SetData(data, 0);
        clip.hideFlags = HideFlags.DontUnloadUnusedAsset;
        UnityEngine.Object.DontDestroyOnLoad(clip);
        return clip;
    }

    /// <summary>
    /// Anton Chigurh's Pneumatic Captive Bolt Stunner (No Country for Old Men):
    /// Sharp high-pressure compressed-air hiss "PSSSH-TKK!" + fast metallic piston punch.
    /// Zero explosive boom!
    /// </summary>
    private static AudioClip BuildMovieCaptiveBolt(int seed, float pitchMul)
    {
        const int sr = 44100;
        const float duration = 0.26f;
        int len = (int)(sr * duration);
        var data = new float[len];
        var rng = new System.Random(seed);

        float hp = 0f, prev = 0f;
        float bp = 0f;

        for (int i = 0; i < len; i++)
        {
            float t = (float)i / sr;
            float n = (float)(rng.NextDouble() * 2.0 - 1.0);

            // 1. Crisp valve snap (0-10ms)
            float valve = (MathF.Sin(2f * MathF.PI * 3400f * pitchMul * t) * 0.5f +
                           MathF.Sin(2f * MathF.PI * 5200f * pitchMul * t) * 0.35f) * MathF.Exp(-t * 260f);

            // 2. Tight steel rod "TUK" impact (390Hz -> 165Hz, ultra-short 16ms)
            float rodFreq = (380f * MathF.Exp(-t * 90f) + 160f) * pitchMul;
            float rod = MathF.Sin(2f * MathF.PI * rodFreq * t) * MathF.Exp(-t * 85f) * 0.65f;

            // 3. Signature high-pressure air tank burst ("PSSSSSHH!") — high-passed crisp air rush
            hp = 0.62f * (hp + n - prev);
            prev = n;
            bp += (hp - bp) * 0.68f;
            float hissEnv = MathF.Min(1f, t * 650f) * MathF.Exp(-t * 16.5f);
            float hiss = bp * hissEnv * 1.65f;

            // 4. Pneumatic piston return click at ~115ms
            float ret = 0f;
            if (t >= 0.115f && t < 0.145f)
            {
                float rt = t - 0.115f;
                ret = MathF.Sin(2f * MathF.PI * 2600f * rt) * MathF.Exp(-rt * 220f) * 0.18f;
            }

            float sample = valve + rod + hiss + ret;
            data[i] = MathF.Tanh(sample * 1.1f) * 0.94f;
        }

        var clip = AudioClip.Create($"Chigurh_CaptiveBolt_{seed}", len, 1, sr, false);
        clip.SetData(data, 0);
        clip.hideFlags = HideFlags.DontUnloadUnusedAsset;
        UnityEngine.Object.DontDestroyOnLoad(clip);
        return clip;
    }
}
