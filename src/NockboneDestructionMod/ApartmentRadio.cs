using System;
using System.IO;
using BepInEx;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace NockboneDestructionMod;

/// <summary>
/// Spawns a vintage wooden tabletop radio inside a 1st-floor apartment of Maple Court Apartments
/// on "The Block" ("Кварталы"), continuously playing the boosted opera music track in loud 3D audio.
/// Shooting or blowing up the radio shatters it with sparks and stops the music!
/// </summary>
public static class ApartmentRadio
{
    public const string RadioName = "ApartmentRadio_Prop";

    private static AudioClip _musicClip;
    private static bool _clipLoadAttempted;
    private static GameObject _radioRoot;
    private static AudioSource _radioSource;
    private static bool _destroyedInThisScene;
    private static ulong _lastSceneRaw = ulong.MaxValue;
    private static float _nextCheckTime;
    private static bool _loggedTickError;

    public static GameObject CurrentRadio => _radioRoot;
    public static AudioSource CurrentAudio => _radioSource;

    public static void Tick()
    {
        try
        {
            var scene = SceneManager.GetActiveScene();
            if (!scene.IsValid()) return;

            ulong raw = scene.handle.GetRawData();
            if (raw != _lastSceneRaw)
            {
                _lastSceneRaw = raw;
                _radioRoot = null;
                _radioSource = null;
                _destroyedInThisScene = false;
                _nextCheckTime = 0f;
            }

            if (_destroyedInThisScene) return;
            if (_radioRoot != null)
            {
                // Keep looping playback alive & apply strict single-room volume + wall/door occlusion!
                if (_radioSource != null)
                {
                    if (!_radioSource.isPlaying && _musicClip != null)
                        _radioSource.Play();
                    UpdateSingleRoomAudio();
                }
                return;
            }

            if (Time.unscaledTime < _nextCheckTime) return;
            _nextCheckTime = Time.unscaledTime + 1.25f;

            string sName = (scene.name ?? "").ToLowerInvariant();
            if (!sName.Contains("block")) return;

            EnsureSpawned();
        }
        catch (Exception ex)
        {
            if (!_loggedTickError)
            {
                _loggedTickError = true;
                Plugin.LogSource?.LogError($"[ApartmentRadio] Tick error: {ex}");
            }
        }
    }

    public static void EnsureSpawned()
    {
        if (_radioRoot != null || _destroyedInThisScene) return;

        try
        {
            AudioClip clip = GetOrLoadMusicClip();
            Vector3 tableSpot = FindMapleCourtTableSpot(out Quaternion tableRot);

            var root = new GameObject(RadioName);
            root.transform.position = tableSpot;
            root.transform.rotation = tableRot;

            // Main hitbox collider (named ApartmentRadio_Prop, NOT Destr_, so firearm raycasts hit it cleanly!)
            var box = root.AddComponent<BoxCollider>();
            box.center = new Vector3(0f, 0.105f, 0f);
            box.size = new Vector3(0.38f, 0.21f, 0.19f);

            BuildRadioVisuals(root.transform);

            var src = root.AddComponent<AudioSource>();
            src.clip = clip;
            src.loop = true;
            src.playOnAwake = false;
            src.volume = 0.0f;                 // Smoothly driven by UpdateSingleRoomAudio() (uniform inside room, 0 outside!)
            src.pitch = 1.0f;
            src.spatialBlend = 0.25f;          // Mostly uniform inside room (no jagged cutoffs when walking around table/door!)
            src.rolloffMode = AudioRolloffMode.Linear;
            src.minDistance = 6.5f;
            src.maxDistance = 12.0f;
            if (clip != null) src.Play();

            _radioRoot = root;
            _radioSource = src;

            Plugin.LogSource?.LogInfo($"[ApartmentRadio] Spawned tabletop radio at {tableSpot} (clip={(clip != null ? clip.length.ToString("F1") + "s" : "NULL")}).");
        }
        catch (Exception ex)
        {
            Plugin.LogSource?.LogWarning($"[ApartmentRadio] Spawn error: {ex.Message}");
        }
    }

    /// <summary>
    /// Plays the radio UNIFORMLY everywhere inside its Maple Court 1st-floor room (no buggy doorway/table raycast cutoffs!),
    /// and smoothly fades to 0.0 outside the room walls / on other floors.
    /// Room measured bounds around (20.20, 1.06, -20.25): X=[18.06..24.84], Y=[0.0..3.22], Z=[-21.94..-16.05].
    /// </summary>
    public static void UpdateSingleRoomAudio()
    {
        if (_radioRoot == null || _radioSource == null) return;
        var cam = Camera.main;
        if (cam == null) { _radioSource.volume = 0f; return; }

        Vector3 rPos = _radioRoot.transform.position;
        Vector3 p = cam.transform.position;

        // Exact room box centered on the spawned radio (adapts if table moves slightly)
        float minX = rPos.x - 2.16f;
        float maxX = rPos.x + 4.66f;
        float minY = rPos.y - 1.15f;
        float maxY = rPos.y + 2.15f;
        float minZ = rPos.z - 1.72f;
        float maxZ = rPos.z + 4.22f;

        // Distance outside the room box (0.0 anywhere inside the room -> 100% uniform volume!)
        float dx = p.x < minX ? (minX - p.x) : (p.x > maxX ? (p.x - maxX) : 0f);
        float dy = p.y < minY ? (minY - p.y) : (p.y > maxY ? (p.y - maxY) : 0f);
        float dz = p.z < minZ ? (minZ - p.z) : (p.z > maxZ ? (p.z - maxZ) : 0f);

        float targetVol;
        if (dy > 0.25f)
        {
            // Different floor (2nd floor or basement) -> completely silent!
            targetVol = 0f;
        }
        else
        {
            float outDist = MathF.Sqrt(dx * dx + dz * dz);
            if (outDist <= 0.01f)
            {
                // Strictly inside the radio room -> clean, uniform tabletop volume everywhere in the room!
                targetVol = 0.34f;
            }
            else if (outDist < 1.15f)
            {
                // Smooth gentle fade right outside the doorway/wall (zero abrupt pop!)
                float t = 1f - (outDist / 1.15f);
                targetVol = 0.34f * t * t;
            }
            else
            {
                targetVol = 0f;
            }
        }

        float step = Math.Clamp(Time.unscaledDeltaTime, 0.005f, 0.1f) * 2.2f;
        _radioSource.volume = Mathf.MoveTowards(_radioSource.volume, targetVol, step);
    }

    private static Vector3 FindMapleCourtTableSpot(out Quaternion rot)
    {
        // Verified 1st-floor Maple Court Apartments dining table on The Block:
        // The Block/Buildings/Maple Court Apartments/Furnishings/Colliders/Table Top
        // center=(20.06, 1.04, -20.19), maxY=1.060, size=(1.20, 0.04, 0.80)
        Vector3 targetHint = new Vector3(20.06f, 1.04f, -20.19f);
        rot = Quaternion.Euler(0f, 22f, 0f);

        try
        {
            var colParent = GameObject.Find("The Block/Buildings/Maple Court Apartments/Furnishings/Colliders");
            if (colParent != null)
            {
                Transform best = null;
                float bestDist = float.MaxValue;
                var boxes = colParent.GetComponentsInChildren<BoxCollider>(false);
                for (int i = 0; i < boxes.Length; i++)
                {
                    var b = boxes[i];
                    if (b == null) continue;
                    string n = (b.name ?? "").ToLowerInvariant();
                    if (!n.Contains("table")) continue;
                    Vector3 c = b.bounds.center;
                    if (c.y > 2.2f) continue; // 1st floor only!
                    float d = (c - targetHint).sqrMagnitude;
                    if (d < bestDist)
                    {
                        bestDist = d;
                        best = b.transform;
                    }
                }

                if (best != null)
                {
                    var b = best.GetComponent<BoxCollider>();
                    Vector3 pos = new Vector3(b.bounds.center.x + 0.14f, b.bounds.max.y + 0.002f, b.bounds.center.z - 0.06f);
                    rot = Quaternion.Euler(0f, best.eulerAngles.y + 18f, 0f);
                    return pos;
                }
            }
        }
        catch { }

        return new Vector3(20.20f, 1.062f, -20.25f);
    }

    private static void BuildRadioVisuals(Transform parent)
    {
        Material walnutMat = DebrisManager.CreateColorMat(new Color(0.30f, 0.17f, 0.09f, 1f));
        Material darkTrimMat = DebrisManager.CreateColorMat(new Color(0.11f, 0.10f, 0.10f, 1f));
        Material grilleMat = DebrisManager.CreateColorMat(new Color(0.19f, 0.16f, 0.13f, 1f));
        Material dialMat = DebrisManager.CreateColorMat(new Color(0.92f, 0.84f, 0.62f, 1f));
        Material needleMat = DebrisManager.CreateColorMat(new Color(0.86f, 0.16f, 0.12f, 1f));
        Material chromeMat = DebrisManager.CreateColorMat(new Color(0.76f, 0.78f, 0.81f, 1f));
        Material ledMat = DebrisManager.CreateColorMat(new Color(1.0f, 0.62f, 0.12f, 1f));

        // Main vintage wooden body
        AddPart(parent, "Body", PrimitiveType.Cube, new Vector3(0f, 0.105f, 0f), new Vector3(0.36f, 0.19f, 0.17f), Quaternion.identity, walnutMat);
        // Dark front bezel recess
        AddPart(parent, "Bezel", PrimitiveType.Cube, new Vector3(0f, 0.105f, 0.083f), new Vector3(0.33f, 0.16f, 0.012f), Quaternion.identity, darkTrimMat);
        // Left woven speaker grille
        AddPart(parent, "Speaker", PrimitiveType.Cube, new Vector3(-0.065f, 0.105f, 0.088f), new Vector3(0.175f, 0.135f, 0.008f), Quaternion.identity, grilleMat);
        // Horizontal grille slats
        for (int s = -2; s <= 2; s++)
            AddPart(parent, "Slat", PrimitiveType.Cube, new Vector3(-0.065f, 0.105f + s * 0.025f, 0.093f), new Vector3(0.175f, 0.005f, 0.005f), Quaternion.identity, walnutMat);

        // Right illuminated tuning dial + red frequency needle
        AddPart(parent, "Dial", PrimitiveType.Cube, new Vector3(0.092f, 0.132f, 0.089f), new Vector3(0.115f, 0.044f, 0.007f), Quaternion.identity, dialMat);
        AddPart(parent, "Needle", PrimitiveType.Cube, new Vector3(0.102f, 0.132f, 0.094f), new Vector3(0.005f, 0.040f, 0.004f), Quaternion.identity, needleMat);
        // Tiny warm amber power indicator
        AddPart(parent, "PowerLED", PrimitiveType.Sphere, new Vector3(0.048f, 0.165f, 0.092f), new Vector3(0.012f, 0.012f, 0.008f), Quaternion.identity, ledMat);

        // Two rotary chrome/black tuning & volume knobs
        AddPart(parent, "KnobVol", PrimitiveType.Cylinder, new Vector3(0.062f, 0.068f, 0.095f), new Vector3(0.032f, 0.014f, 0.032f), Quaternion.Euler(90f, 0f, 0f), chromeMat);
        AddPart(parent, "KnobTune", PrimitiveType.Cylinder, new Vector3(0.122f, 0.068f, 0.095f), new Vector3(0.032f, 0.014f, 0.032f), Quaternion.Euler(90f, 0f, 0f), chromeMat);

        // Rubber feet
        AddPart(parent, "FootFL", PrimitiveType.Cube, new Vector3(-0.14f, 0.006f, 0.06f), new Vector3(0.035f, 0.012f, 0.035f), Quaternion.identity, darkTrimMat);
        AddPart(parent, "FootFR", PrimitiveType.Cube, new Vector3(0.14f, 0.006f, 0.06f), new Vector3(0.035f, 0.012f, 0.035f), Quaternion.identity, darkTrimMat);
        AddPart(parent, "FootBL", PrimitiveType.Cube, new Vector3(-0.14f, 0.006f, -0.06f), new Vector3(0.035f, 0.012f, 0.035f), Quaternion.identity, darkTrimMat);
        AddPart(parent, "FootBR", PrimitiveType.Cube, new Vector3(0.14f, 0.006f, -0.06f), new Vector3(0.035f, 0.012f, 0.035f), Quaternion.identity, darkTrimMat);

        // Top carrying handle & tilted telescoping chrome antenna
        AddPart(parent, "Handle", PrimitiveType.Cube, new Vector3(0f, 0.212f, 0f), new Vector3(0.18f, 0.014f, 0.022f), Quaternion.identity, darkTrimMat);
        AddPart(parent, "Antenna", PrimitiveType.Cylinder, new Vector3(-0.15f, 0.34f, -0.055f), new Vector3(0.006f, 0.16f, 0.006f), Quaternion.Euler(0f, 0f, 16f), chromeMat);
        AddPart(parent, "AntennaTip", PrimitiveType.Sphere, new Vector3(-0.194f, 0.492f, -0.055f), new Vector3(0.014f, 0.014f, 0.014f), Quaternion.identity, chromeMat);
    }

    private static void AddPart(Transform parent, string name, PrimitiveType type, Vector3 pos, Vector3 scale, Quaternion rot, Material mat)
    {
        var go = GameObject.CreatePrimitive(type);
        go.name = "Destr_Radio_" + name;
        go.layer = 2; // Ignore Raycast (root BoxCollider handles hits cleanly)
        var col = go.GetComponent<Collider>();
        if (col != null) UnityEngine.Object.Destroy(col);
        go.transform.SetParent(parent, false);
        go.transform.localPosition = pos;
        go.transform.localRotation = rot;
        go.transform.localScale = scale;
        var mr = go.GetComponent<MeshRenderer>();
        if (mr != null && mat != null) mr.sharedMaterial = mat;
    }

    public static bool OnBulletHit(Collider col, Vector3 hitPoint)
    {
        if (_radioRoot == null || col == null) return false;
        if (col.gameObject != _radioRoot && !col.transform.IsChildOf(_radioRoot.transform))
            return false;

        DestroyRadio(hitPoint, Vector3.up * 2.5f);
        return true;
    }

    public static void OnExplosion(Vector3 pos, float power)
    {
        if (_radioRoot == null) return;
        float blastDist = Math.Clamp(2.5f + power * 0.7f, 3.0f, 7.5f);
        Vector3 rPos = _radioRoot.transform.position;
        if ((rPos - pos).sqrMagnitude <= blastDist * blastDist)
            DestroyRadio(rPos, (rPos - pos).normalized * 6.5f + Vector3.up * 3.0f);
    }

    private static void DestroyRadio(Vector3 hitPoint, Vector3 pushVel)
    {
        try
        {
            _destroyedInThisScene = true;
            if (_radioSource != null) _radioSource.Stop();

            // Sparks + wood/metal shatter chunks + metallic crunch sound
            DebrisManager.SpawnSparkShower(hitPoint, Vector3.up, Vector3.up, 3);
            DestructionAudio.PlayHingeSnap(hitPoint, 0.90f);
            DestructionAudio.PlayWoodCrack(hitPoint, 0.80f);

            Color walnutCol = new Color(0.30f, 0.17f, 0.09f, 1f);
            Color metalCol = new Color(0.22f, 0.22f, 0.24f, 1f);
            Material walnutMat = DebrisManager.CreateColorMat(walnutCol);
            Material metalMat = DebrisManager.CreateColorMat(metalCol);
            for (int i = 0; i < 6; i++)
            {
                Vector3 off = new Vector3(
                    UnityEngine.Random.Range(-0.14f, 0.14f),
                    UnityEngine.Random.Range(0.04f, 0.18f),
                    UnityEngine.Random.Range(-0.08f, 0.08f));
                Vector3 sz = new Vector3(
                    UnityEngine.Random.Range(0.05f, 0.11f),
                    UnityEngine.Random.Range(0.03f, 0.07f),
                    UnityEngine.Random.Range(0.03f, 0.08f));
                Vector3 vel = pushVel + new Vector3(
                    UnityEngine.Random.Range(-2.5f, 2.5f),
                    UnityEngine.Random.Range(1.2f, 3.6f),
                    UnityEngine.Random.Range(-2.5f, 2.5f));
                DebrisManager.SpawnPlankChunk(hitPoint + off, sz, vel, i < 4 ? walnutMat : metalMat, i < 4 ? walnutCol : metalCol, 0.35f, 22f);
            }

            if (_radioRoot != null)
            {
                // Disable collider & GameObject IMMEDIATELY so bullets/pellets on the same frame pass cleanly through to the table!
                var col = _radioRoot.GetComponent<Collider>();
                if (col != null) col.enabled = false;
                _radioRoot.SetActive(false);
                UnityEngine.Object.Destroy(_radioRoot);
                _radioRoot = null;
                _radioSource = null;
            }
            Plugin.LogSource?.LogInfo("[ApartmentRadio] Radio destroyed — music stopped.");
        }
        catch { }
    }

    private static AudioClip GetOrLoadMusicClip()
    {
        if (_musicClip != null) return _musicClip;
        if (_clipLoadAttempted) return null;
        _clipLoadAttempted = true;

        try
        {
            string wavPath = Path.Combine(Paths.PluginPath, "apartment_radio.wav");
            if (!File.Exists(wavPath))
            {
                Plugin.LogSource?.LogWarning($"[ApartmentRadio] Music WAV not found: {wavPath}");
                return null;
            }

            byte[] bytes = File.ReadAllBytes(wavPath);
            _musicClip = ParsePcm16Wav("ApartmentRadioMusic", bytes);
            if (_musicClip != null)
                _musicClip.hideFlags = HideFlags.DontUnloadUnusedAsset;
            return _musicClip;
        }
        catch (Exception ex)
        {
            Plugin.LogSource?.LogWarning($"[ApartmentRadio] Failed to load WAV: {ex.Message}");
            return null;
        }
    }

    private static AudioClip ParsePcm16Wav(string name, byte[] wav)
    {
        if (wav == null || wav.Length < 44) return null;
        int channels = 1;
        int sampleRate = 22050;
        int bitsPerSample = 16;
        int dataOffset = -1;
        int dataSize = 0;

        int pos = 12;
        while (pos + 8 <= wav.Length)
        {
            string id = "" + (char)wav[pos] + (char)wav[pos + 1] + (char)wav[pos + 2] + (char)wav[pos + 3];
            int chunkSize = BitConverter.ToInt32(wav, pos + 4);
            pos += 8;
            if (chunkSize < 0 || pos + chunkSize > wav.Length) break;

            if (id == "fmt " && chunkSize >= 16)
            {
                channels = BitConverter.ToInt16(wav, pos + 2);
                sampleRate = BitConverter.ToInt32(wav, pos + 4);
                bitsPerSample = BitConverter.ToInt16(wav, pos + 14);
            }
            else if (id == "data")
            {
                dataOffset = pos;
                dataSize = chunkSize;
                break;
            }

            pos += chunkSize + (chunkSize & 1);
        }

        if (dataOffset < 0 || dataSize <= 0 || bitsPerSample != 16 || channels <= 0) return null;

        int totalSamples = Math.Min(dataSize, wav.Length - dataOffset) / 2;
        int frames = totalSamples / channels;
        var clip = AudioClip.Create(name, frames, channels, sampleRate, false);
        UnityEngine.Object.DontDestroyOnLoad(clip);

        // Stream PCM16 -> float in 65536-sample (256 KB) chunks so IL2CPP NEVER allocates a giant 22 MB array!
        const int chunkSamples = 65536;
        const float inv32768 = 1f / 32768f;
        var managedBuf = new float[chunkSamples];
        int offset = 0;
        while (offset < totalSamples)
        {
            int count = Math.Min(chunkSamples, totalSamples - offset);
            float[] buf = (count == chunkSamples) ? managedBuf : new float[count];
            for (int i = 0; i < count; i++)
            {
                int bi = dataOffset + (offset + i) * 2;
                short s = (short)(wav[bi] | (wav[bi + 1] << 8));
                buf[i] = s * inv32768;
            }
            clip.SetData(buf, offset / channels);
            offset += count;
        }
        return clip;
    }
}
