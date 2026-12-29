using System;
using System.Collections.Generic;
using HarmonyLib;
using Nockbone.Audio;
using Nockbone.Net;
using Nockbone.Player;
using Nockbone.UI;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

namespace NockboneChigurhMod;

/// <summary>
/// Active Tactical Headset [161] & Tactical Shooting Glasses [162]:
/// - REAL visible first-person equip animation (driven in WeaponHandling.LateUpdate on Root so nothing overwrites it!).
/// - Equipping removes the item from your inventory (both SP & MP); press F6 (headset) / F7 (glasses) to take off back into inventory!
/// - Active Tactical Headset STRICTLY REDUCES gunshot & explosion volume (-70% via Sfx.Kind.Gunfire + blast filter)
///   and eliminates ear ringing / blast deafness — NEVER amplifies gunshots!
/// - Tactical Shooting Glasses ONLY eliminate screen flash / whiteout / flicker during explosions & gunshots
///   (zero unrealistic recoil/spread/shake buffs!).
/// - 3D worn Headset & Glasses models mounted directly onto PlayerBody Head bone (parts[2]) and synced over Multiplayer
///   via NetPlayer.RequestMods / ModsRpc / ItemModsRpc so friends see them on your head and you see theirs!
/// - Automatically resets & removes 3D worn gear on death or respawn!
/// </summary>
public static class TacticalGear
{
    public static bool HeadsetWorn { get; private set; }
    public static bool GlassesWorn { get; private set; }

    private static ulong _lastSceneRaw = ulong.MaxValue;
    private static int _lastBodyId = -1;
    private static int _lastProcessedFrame = -1;
    private static bool _lmbWasDown;
    private static bool _f6WasDown;
    private static bool _f7WasDown;
    private static bool _loggedInputError;

    // First-person equip animation state (applied in WeaponHandling.LateUpdate on wh.Root!)
    private static bool _animActive;
    private static int _animGearType; // 1 = headset, 2 = glasses
    private static bool _animToggled;
    private static float _animStart;
    private const float AnimDuration = 0.52f;

    // Smooth visor slide-in transition for Glasses
    private static float _visorTransition = 0f;
    private static float _headsetPulseUntil = -10f;
    private static float _rebroadcastAt = -1f;

    // Per-PlayerBody 3D worn head attachments (keyed by PlayerBody.GetInstanceID())
    private class WornVisuals
    {
        public bool Headset;
        public bool Glasses;
        public GameObject HeadsetObj;
        public GameObject GlassesObj;
    }
    private static readonly Dictionary<int, WornVisuals> _wornByBody = new();
    private static readonly Dictionary<ulong, (bool headset, bool glasses)> _remoteGearByNetId = new();

    private static GameObject _hudRoot;
    private static GameObject _headsetBadge;
    private static GameObject _glassesBadge;
    private static GameObject _amberTintOverlay;
    private static RectTransform _amberTintRt;
    private static Image _amberTintImg;
    private static Image _headsetFlashBar;
    private static GameObject _holdPromptPill;
    private static Text _holdPromptText;

    private static AudioClip _beepOnClip;
    private static AudioClip _beepOffClip;
    private static AudioClip _glassesClickClip;

    public static bool IsAnimating => _animActive;
    public static float LastAnimOffsetMagnitude { get; private set; }

    public static void SetHeadsetWorn(bool worn, bool playSound = false, bool syncNet = true)
    {
        HeadsetWorn = worn;
        if (worn) _headsetPulseUntil = Time.time + 0.35f;
        if (playSound) PlayGearSound(worn ? GetBeepOn() : GetBeepOff(), 0.72f);
        UpdateLocalBodyVisuals();
        if (syncNet) BroadcastLocalGearState(Plugin.HeadsetIndex, worn);
        RefreshHud(GetHeldGearType());
    }

    public static void SetGlassesWorn(bool worn, bool playSound = false, bool syncNet = true)
    {
        GlassesWorn = worn;
        if (playSound) PlayGearSound(GetGlassesClick(), 0.68f);
        UpdateLocalBodyVisuals();
        if (syncNet) BroadcastLocalGearState(Plugin.GlassesIndex, worn);
        RefreshHud(GetHeldGearType());
    }

    public static void StartEquipAnimation(int gearType)
    {
        if (gearType != 1 && gearType != 2) return;
        _animActive = true;
        _animGearType = gearType;
        _animToggled = false;
        _animStart = Time.time;
    }

    public static void ResetWornGear(string reason)
    {
        bool hadAny = HeadsetWorn || GlassesWorn || _animActive;
        bool hadHeadset = HeadsetWorn;
        bool hadGlasses = GlassesWorn;
        HeadsetWorn = false;
        GlassesWorn = false;
        _animActive = false;
        _animToggled = false;
        _visorTransition = 0f;
        UpdateLocalBodyVisuals();
        if (hadHeadset) BroadcastLocalGearState(Plugin.HeadsetIndex, false);
        if (hadGlasses) BroadcastLocalGearState(Plugin.GlassesIndex, false);
        if (hadAny)
        {
            RefreshHud(GetHeldGearType());
            Plugin.LogSource?.LogInfo($"[TacticalGear] Reset worn gear ({reason}).");
        }
    }

    private static void BroadcastLocalGearState(int itemIndex, bool worn)
    {
        if (itemIndex < 0) return;
        try
        {
            var localNet = NetPlayer.Local;
            if (localNet == null || !NetSession.Multiplayer) return;
            ushort val = worn ? (ushort)1 : (ushort)0;
            if (localNet.IsServer)
            {
                localNet.TellItemMods(itemIndex, val);
            }
            else
            {
                localNet.RequestMods(itemIndex, val);
            }
        }
        catch { }
    }

    private static void ConsumeEquippedItemFromInventory(int itemIndex)
    {
        try
        {
            var inv = PenetrationSystem.GetLocalInventory();
            if (inv != null && inv.HeldItem == itemIndex && inv.HeldSlot >= 0)
            {
                inv.RemoveAt(inv.HeldSlot);
            }
            // On Host/Server in MP, also remove from authoritative carried NetworkList!
            // (On Client, Server's ModsRpc handler calls TakeCarried automatically!)
            var localNet = NetPlayer.Local;
            if (localNet != null && NetSession.Multiplayer && localNet.IsServer)
            {
                try { localNet.TakeCarried(itemIndex); } catch { }
            }
        }
        catch { }
    }

    private static void ReturnUnequippedItemToInventory(int itemIndex)
    {
        try
        {
            var localNet = NetPlayer.Local;
            if (localNet != null && NetSession.Multiplayer)
            {
                if (localNet.IsServer)
                {
                    try { localNet.GiveItem(itemIndex); } catch { }
                }
                else
                {
                    // Client: RequestMods(item, 0) asks Server to give item back + update state; also add locally if needed
                    try { localNet.RequestGive(itemIndex); } catch { }
                }
            }
            else
            {
                var inv = PenetrationSystem.GetLocalInventory();
                if (inv != null) inv.Add(itemIndex);
            }
        }
        catch { }
    }

    private static int GetHeldGearType()
    {
        var inv = PenetrationSystem.GetLocalInventory();
        if (inv == null) return 0;
        int held = inv.HeldItem;
        if (Plugin.HeadsetIndex >= 0 && held == Plugin.HeadsetIndex) return 1;
        if (Plugin.GlassesIndex >= 0 && held == Plugin.GlassesIndex) return 2;
        return 0;
    }

    public static bool IsHoldingTacticalGear() => GetHeldGearType() != 0;

    private static void UpdateLocalBodyVisuals()
    {
        try
        {
            var allPb = PlayerBody.all;
            if (allPb == null) return;
            for (int i = 0; i < allPb.Count; i++)
            {
                var pb = allPb[i];
                if (pb == null) continue;
                if (pb.FirstPerson)
                {
                    SyncBodyVisuals(pb, HeadsetWorn, GlassesWorn);
                    break;
                }
            }
        }
        catch { }
    }

    private static void SyncAllRemoteVisuals()
    {
        try
        {
            var players = NetPlayer.All;
            if (players == null) return;
            for (int i = 0; i < players.Count; i++)
            {
                var np = players[i];
                if (np == null || np.IsOwner) continue;
                var pb = np.Body;
                if (pb == null) continue;

                ulong nid = np.NetworkObjectId;
                bool alive = pb.Medical == null || pb.Medical.State == null || pb.Medical.State.isAlive;
                if (!alive)
                {
                    _remoteGearByNetId.Remove(nid);
                    SyncBodyVisuals(pb, false, false);
                    continue;
                }

                if (_remoteGearByNetId.TryGetValue(nid, out var state))
                    SyncBodyVisuals(pb, state.headset, state.glasses);
            }
        }
        catch { }
    }

    public static void ApplyRemoteGearState(NetPlayer player, int itemIndex, bool worn)
    {
        if (player == null) return;
        ulong nid = player.NetworkObjectId;
        _remoteGearByNetId.TryGetValue(nid, out var cur);
        if (itemIndex == Plugin.HeadsetIndex) cur.headset = worn;
        else if (itemIndex == Plugin.GlassesIndex) cur.glasses = worn;
        _remoteGearByNetId[nid] = cur;

        var pb = player.Body;
        if (pb != null)
            SyncBodyVisuals(pb, cur.headset, cur.glasses);
    }

    public static void SyncBodyVisuals(PlayerBody pb, bool headset, bool glasses)
    {
        if (pb == null || pb.parts == null || pb.parts.Length <= 2) return;
        Transform head = pb.parts[2];
        if (head == null) return;

        int id = pb.GetInstanceID();
        if (!_wornByBody.TryGetValue(id, out var vis))
        {
            vis = new WornVisuals();
            _wornByBody[id] = vis;
        }

        vis.Headset = headset;
        vis.Glasses = glasses;
        bool visible = !pb.FirstPerson; // Visible to friends & 3rd-person, never blocks local FP camera!

        Material baseMat = WeaponSet.Instance != null ? WeaponSet.Instance.modelMaterial : null;

        // 1. 3D Active Tactical Headset mounted neatly over ears on Head bone
        if (headset)
        {
            if (vis.HeadsetObj == null)
            {
                vis.HeadsetObj = ChigurhModels.BuildActiveHeadsetModel(baseMat);
                vis.HeadsetObj.name = "Worn_ActiveHeadset_3D";
                vis.HeadsetObj.transform.SetParent(head, false);
                vis.HeadsetObj.transform.localPosition = new Vector3(0f, 0.015f, -0.005f);
                vis.HeadsetObj.transform.localRotation = Quaternion.identity;
                vis.HeadsetObj.transform.localScale = Vector3.one * 1.18f;
                StripColliders(vis.HeadsetObj);
            }
            if (vis.HeadsetObj.transform.parent != head)
            {
                vis.HeadsetObj.transform.SetParent(head, false);
                vis.HeadsetObj.transform.localPosition = new Vector3(0f, 0.015f, -0.005f);
                vis.HeadsetObj.transform.localRotation = Quaternion.identity;
                vis.HeadsetObj.transform.localScale = Vector3.one * 1.18f;
            }
            SetRenderersEnabled(vis.HeadsetObj, visible);
        }
        else if (vis.HeadsetObj != null)
        {
            UnityEngine.Object.Destroy(vis.HeadsetObj);
            vis.HeadsetObj = null;
        }

        // 2. 3D Tactical Shooting Glasses mounted neatly on face/bridge of nose on Head bone
        if (glasses)
        {
            if (vis.GlassesObj == null)
            {
                vis.GlassesObj = ChigurhModels.BuildTacticalGlassesModel(baseMat);
                vis.GlassesObj.name = "Worn_TacticalGlasses_3D";
                vis.GlassesObj.transform.SetParent(head, false);
                vis.GlassesObj.transform.localPosition = new Vector3(0f, 0.025f, 0.088f);
                vis.GlassesObj.transform.localRotation = Quaternion.identity;
                vis.GlassesObj.transform.localScale = Vector3.one * 1.22f;
                StripColliders(vis.GlassesObj);
            }
            if (vis.GlassesObj.transform.parent != head)
            {
                vis.GlassesObj.transform.SetParent(head, false);
                vis.GlassesObj.transform.localPosition = new Vector3(0f, 0.025f, 0.088f);
                vis.GlassesObj.transform.localRotation = Quaternion.identity;
                vis.GlassesObj.transform.localScale = Vector3.one * 1.22f;
            }
            SetRenderersEnabled(vis.GlassesObj, visible);
        }
        else if (vis.GlassesObj != null)
        {
            UnityEngine.Object.Destroy(vis.GlassesObj);
            vis.GlassesObj = null;
        }
    }

    private static void StripColliders(GameObject go)
    {
        if (go == null) return;
        var cols = go.GetComponentsInChildren<Collider>(true);
        for (int i = 0; i < cols.Length; i++)
            if (cols[i] != null) UnityEngine.Object.Destroy(cols[i]);
    }

    private static void SetRenderersEnabled(GameObject go, bool enabled)
    {
        if (go == null) return;
        var rends = go.GetComponentsInChildren<Renderer>(true);
        for (int i = 0; i < rends.Length; i++)
            if (rends[i] != null) rends[i].enabled = enabled;
    }

    public static void UpdateInput()
    {
        try
        {
            if (_lastProcessedFrame == Time.frameCount) return;
            _lastProcessedFrame = Time.frameCount;

            var scene = SceneManager.GetActiveScene();
            if (scene.IsValid())
            {
                ulong raw = scene.handle.GetRawData();
                if (raw != _lastSceneRaw)
                {
                    _lastSceneRaw = raw;
                    _lastBodyId = -1;
                    HeadsetWorn = false;
                    GlassesWorn = false;
                    _animActive = false;
                    _visorTransition = 0f;
                    _wornByBody.Clear();
                    _remoteGearByNetId.Clear();
                    _hudRoot = null;
                    _headsetBadge = null;
                    _glassesBadge = null;
                    _amberTintOverlay = null;
                    _amberTintRt = null;
                    _amberTintImg = null;
                    _headsetFlashBar = null;
                    _holdPromptPill = null;
                    _holdPromptText = null;
                }
            }

            // Re-broadcast worn gear for late-joining friends
            if (_rebroadcastAt > 0f && Time.time >= _rebroadcastAt)
            {
                _rebroadcastAt = -1f;
                if (HeadsetWorn) BroadcastLocalGearState(Plugin.HeadsetIndex, true);
                if (GlassesWorn) BroadcastLocalGearState(Plugin.GlassesIndex, true);
            }

            // Keep 3D worn gear synced on all friends' heads in MP
            if (Time.frameCount % 6 == 0)
                SyncAllRemoteVisuals();

            // Automatically clear worn headset & glasses on death OR player body respawn!
            var localGun = Gun.Local ?? PenetrationSystem.LocalGun;
            var ownBody = localGun != null ? localGun.Own : null;
            if (ownBody != null)
            {
                int bodyId = ownBody.GetInstanceID();
                if (_lastBodyId != -1 && bodyId != _lastBodyId)
                    ResetWornGear("respawn");
                _lastBodyId = bodyId;

                if (ownBody.State != null && !ownBody.State.isAlive)
                    ResetWornGear("player died");
            }

            // Advance active equip animation -> at peak of lift (0.55), equip & remove item from inventory!
            if (_animActive)
            {
                float progress = (Time.time - _animStart) / AnimDuration;
                if (!_animToggled && progress >= 0.55f)
                {
                    _animToggled = true;
                    if (_animGearType == 1)
                    {
                        SetHeadsetWorn(true, true, true);
                        ConsumeEquippedItemFromInventory(Plugin.HeadsetIndex);
                        Plugin.LogSource?.LogInfo("[TacticalGear] Equipped Active Tactical Headset (removed from inventory).");
                    }
                    else if (_animGearType == 2)
                    {
                        SetGlassesWorn(true, true, true);
                        ConsumeEquippedItemFromInventory(Plugin.GlassesIndex);
                        Plugin.LogSource?.LogInfo("[TacticalGear] Equipped Tactical Shooting Glasses (removed from inventory).");
                    }
                }
                if (progress >= 1.0f)
                {
                    _animActive = false;
                }
            }

            // Smooth visor drop-down animation when putting on / removing glasses
            float targetVisor = GlassesWorn ? 1f : 0f;
            if (MathF.Abs(_visorTransition - targetVisor) > 0.001f)
            {
                float step = MathF.Min(1f, Time.deltaTime * 5.2f);
                _visorTransition = Mathf.MoveTowards(_visorTransition, targetVisor, step);
            }

            int heldType = GetHeldGearType();
            RefreshHud(heldType);

            bool blockedByUi = PauseMenu.Showing || SpawnMenu.IsOpen || MedicalView.IsOpen || PlayerController.ClicksTaken;

            // F6 = take off worn Active Tactical Headset back into inventory; F7 = take off worn Glasses back into inventory
            var kb = Keyboard.current;
            if (kb != null)
            {
                bool f6Down = kb.f6Key.isPressed;
                bool f6Pressed = kb.f6Key.wasPressedThisFrame || (f6Down && !_f6WasDown);
                _f6WasDown = f6Down;

                bool f7Down = kb.f7Key.isPressed;
                bool f7Pressed = kb.f7Key.wasPressedThisFrame || (f7Down && !_f7WasDown);
                _f7WasDown = f7Down;

                if (!blockedByUi)
                {
                    if (f6Pressed && HeadsetWorn)
                    {
                        SetHeadsetWorn(false, true, true);
                        ReturnUnequippedItemToInventory(Plugin.HeadsetIndex);
                        Plugin.LogSource?.LogInfo("[TacticalGear] Removed Active Tactical Headset (returned to inventory).");
                    }
                    if (f7Pressed && GlassesWorn)
                    {
                        SetGlassesWorn(false, true, true);
                        ReturnUnequippedItemToInventory(Plugin.GlassesIndex);
                        Plugin.LogSource?.LogInfo("[TacticalGear] Removed Tactical Shooting Glasses (returned to inventory).");
                    }
                }
            }

            var mouse = Mouse.current;
            bool lmbDown = mouse != null && mouse.leftButton.isPressed;
            bool lmbPressed = (mouse != null && mouse.leftButton.wasPressedThisFrame) || (lmbDown && !_lmbWasDown);
            _lmbWasDown = lmbDown;

            if (heldType == 0 || !lmbPressed || _animActive || blockedByUi) return;

            // Already wearing this slot? Unequip current first so player doesn't waste duplicate
            if (heldType == 1 && HeadsetWorn)
            {
                SetHeadsetWorn(false, true, true);
                return;
            }
            if (heldType == 2 && GlassesWorn)
            {
                SetGlassesWorn(false, true, true);
                return;
            }

            StartEquipAnimation(heldType);
        }
        catch (Exception ex)
        {
            if (!_loggedInputError)
            {
                _loggedInputError = true;
                Plugin.LogSource?.LogError($"[TacticalGear] UpdateInput error: {ex}");
            }
        }
    }

    /// <summary>
    /// Applied in WeaponHandling.LateUpdate Postfix on the ACTUAL rendered weapon/hand root (wh.Root + active model.root)
    /// so NOTHING in Nockbone overwrites our first-person equip animation!
    /// </summary>
    public static void ApplyEquipPoseLate(WeaponHandling wh)
    {
        if (!_animActive || wh == null) { LastAnimOffsetMagnitude = 0f; return; }
        var lg = Gun.Local;
        if (lg == null || wh.transform.root != lg.transform.root) return;

        float p = Math.Clamp((Time.time - _animStart) / AnimDuration, 0f, 1f);
        // Smooth rise to face/ears (peaks cleanly at p = 0.52!)
        float lift = p < 0.55f
            ? MathF.Sin((p / 0.55f) * (MathF.PI * 0.5f))
            : MathF.Cos(((p - 0.55f) / 0.45f) * (MathF.PI * 0.5f));
        lift = Math.Clamp(lift, 0f, 1f);
        float ease = lift * lift * (3f - 2f * lift);

        Vector3 posDelta;
        Quaternion rotDelta;
        if (_animGearType == 1)
        {
            // Lift Active Tactical Headset cleanly UP & BACK onto ears!
            posDelta = new Vector3(-0.11f * ease, 0.27f * ease, -0.30f * ease);
            rotDelta = Quaternion.Euler(-32f * ease, 16f * ease, -14f * ease);
        }
        else
        {
            // Bring Tactical Shooting Glasses right up to eyes & turn lenses toward face!
            posDelta = new Vector3(-0.08f * ease, 0.17f * ease, -0.28f * ease);
            rotDelta = Quaternion.Euler(-14f * ease, 140f * ease, 0f);
        }

        LastAnimOffsetMagnitude = posDelta.magnitude;

        Transform root = wh.Root;
        if (root != null)
        {
            root.localPosition += posDelta;
            root.localRotation = root.localRotation * rotDelta;
        }
        else
        {
            var inv = PenetrationSystem.GetLocalInventory();
            int held = inv != null ? inv.HeldItem : -1;
            var models = wh.Models;
            if (models != null && held >= 0 && held < models.Length && models[held]?.root != null)
            {
                models[held].root.localPosition += posDelta;
                models[held].root.localRotation = models[held].root.localRotation * rotDelta;
            }
        }
    }

    private static void DimMuzzleFlashForGlasses(WeaponHandling wh)
    {
        if (!GlassesWorn || wh == null) return;
        try
        {
            var models = wh.Models;
            if (models == null) return;
            var inv = PenetrationSystem.GetLocalInventory();
            int held = inv != null ? inv.HeldItem : -1;
            if (held >= 0 && held < models.Length && models[held] != null && models[held].flash != null)
            {
                var fl = models[held].flash;
                if (fl.enabled && fl.intensity > 0.25f)
                    fl.intensity *= 0.12f;
            }
        }
        catch { }
    }

    private static void EnsureHud()
    {
        if (_hudRoot != null) return;
        try
        {
            var canvasGo = new GameObject("TacticalGear_HUDCanvas");
            UnityEngine.Object.DontDestroyOnLoad(canvasGo);
            var canvas = canvasGo.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = 140;

            var scaler = canvasGo.AddComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920f, 1080f);
            scaler.matchWidthOrHeight = 0.5f;

            // Clean anti-glare amber ballistic visor overlay (raycastTarget = false)
            _amberTintOverlay = new GameObject("AmberLensTint");
            _amberTintOverlay.transform.SetParent(canvasGo.transform, false);
            _amberTintRt = _amberTintOverlay.AddComponent<RectTransform>();
            _amberTintRt.anchorMin = Vector2.zero;
            _amberTintRt.anchorMax = Vector2.one;
            _amberTintRt.offsetMin = Vector2.zero;
            _amberTintRt.offsetMax = Vector2.zero;
            _amberTintImg = _amberTintOverlay.AddComponent<Image>();
            _amberTintImg.color = new Color(1.0f, 0.74f, 0.18f, 0.070f);
            _amberTintImg.raycastTarget = false;

            // Stylized ballistic frame rim
            MakeEdgeBar(_amberTintOverlay.transform, new Vector2(0f, 0.972f), new Vector2(1f, 1f), new Color(0.03f, 0.03f, 0.035f, 0.58f));
            MakeEdgeBar(_amberTintOverlay.transform, new Vector2(0f, 0.968f), new Vector2(1f, 0.972f), new Color(1.0f, 0.74f, 0.18f, 0.30f));
            MakeEdgeBar(_amberTintOverlay.transform, new Vector2(0f, 0f), new Vector2(1f, 0.018f), new Color(0.03f, 0.03f, 0.035f, 0.42f));
            MakeEdgeBar(_amberTintOverlay.transform, new Vector2(0f, 0f), new Vector2(0.012f, 1f), new Color(0.03f, 0.03f, 0.035f, 0.38f));
            MakeEdgeBar(_amberTintOverlay.transform, new Vector2(0.988f, 0f), new Vector2(1f, 1f), new Color(0.03f, 0.03f, 0.035f, 0.38f));

            // Subtle headset power-on flash strip at top edge
            var hFlash = new GameObject("HeadsetPowerFlash");
            hFlash.transform.SetParent(canvasGo.transform, false);
            var hfRt = hFlash.AddComponent<RectTransform>();
            hfRt.anchorMin = new Vector2(0.25f, 0.992f);
            hfRt.anchorMax = new Vector2(0.75f, 1f);
            hfRt.offsetMin = Vector2.zero;
            hfRt.offsetMax = Vector2.zero;
            _headsetFlashBar = hFlash.AddComponent<Image>();
            _headsetFlashBar.color = new Color(0.25f, 0.98f, 0.48f, 0f);
            _headsetFlashBar.raycastTarget = false;

            Font font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf") ?? Resources.GetBuiltinResource<Font>("Arial.ttf");

            // Compact tactical status pills (top-right below KEYS badge) with exact take-off hotkey hint!
            _headsetBadge = MakeStatusPill(
                canvasGo.transform, font,
                new Vector2(1f, 1f), new Vector2(1f, 1f), new Vector2(-24f, -84f), new Vector2(400f, 30f),
                new Color(0.07f, 0.14f, 0.09f, 0.88f),
                new Color(0.30f, 0.96f, 0.48f, 1f),
                "НАУШНИКИ ВКЛ · Тише выстрелы [F6 снять]", out _);

            _glassesBadge = MakeStatusPill(
                canvasGo.transform, font,
                new Vector2(1f, 1f), new Vector2(1f, 1f), new Vector2(-24f, -120f), new Vector2(400f, 30f),
                new Color(0.18f, 0.12f, 0.04f, 0.88f),
                new Color(1.00f, 0.78f, 0.22f, 1f),
                "ОЧКИ ВКЛ · Без вспышек экрана [F7 снять]", out _);

            // Clean bottom-center action prompt pill ONLY while holding headset or glasses
            _holdPromptPill = MakeStatusPill(
                canvasGo.transform, font,
                new Vector2(0.5f, 0f), new Vector2(0.5f, 0f), new Vector2(0f, 138f), new Vector2(350f, 32f),
                new Color(0.08f, 0.09f, 0.11f, 0.86f),
                new Color(0.95f, 0.96f, 0.98f, 1f),
                "[ЛКМ] Надеть", out _holdPromptText);
            if (_holdPromptText != null) _holdPromptText.alignment = TextAnchor.MiddleCenter;

            _hudRoot = canvasGo;
        }
        catch { }
    }

    private static void MakeEdgeBar(Transform parent, Vector2 anchorMin, Vector2 anchorMax, Color col)
    {
        var go = new GameObject("VisorEdge");
        go.transform.SetParent(parent, false);
        var rt = go.AddComponent<RectTransform>();
        rt.anchorMin = anchorMin;
        rt.anchorMax = anchorMax;
        rt.offsetMin = Vector2.zero;
        rt.offsetMax = Vector2.zero;
        var img = go.AddComponent<Image>();
        img.color = col;
        img.raycastTarget = false;
    }

    private static GameObject MakeStatusPill(Transform parent, Font font, Vector2 anchor, Vector2 pivot, Vector2 anchoredPos, Vector2 size, Color bgCol, Color accentCol, string label, out Text outText)
    {
        var go = new GameObject("StatusPill");
        go.transform.SetParent(parent, false);
        var rt = go.AddComponent<RectTransform>();
        rt.anchorMin = anchor;
        rt.anchorMax = anchor;
        rt.pivot = pivot;
        rt.anchoredPosition = anchoredPos;
        rt.sizeDelta = size;

        var bg = go.AddComponent<Image>();
        bg.color = bgCol;
        bg.raycastTarget = false;

        var bar = new GameObject("AccentBar");
        bar.transform.SetParent(go.transform, false);
        var barRt = bar.AddComponent<RectTransform>();
        barRt.anchorMin = new Vector2(0f, 0f);
        barRt.anchorMax = new Vector2(0f, 1f);
        barRt.pivot = new Vector2(0f, 0.5f);
        barRt.anchoredPosition = Vector2.zero;
        barRt.sizeDelta = new Vector2(4f, 0f);
        var barImg = bar.AddComponent<Image>();
        barImg.color = accentCol;
        barImg.raycastTarget = false;

        var txtGo = new GameObject("Label");
        txtGo.transform.SetParent(go.transform, false);
        var txtRt = txtGo.AddComponent<RectTransform>();
        txtRt.anchorMin = Vector2.zero;
        txtRt.anchorMax = Vector2.one;
        txtRt.offsetMin = new Vector2(12f, 2f);
        txtRt.offsetMax = new Vector2(-8f, -2f);
        var txt = txtGo.AddComponent<Text>();
        txt.font = font;
        txt.fontSize = 14;
        txt.fontStyle = FontStyle.Bold;
        txt.alignment = TextAnchor.MiddleLeft;
        txt.color = accentCol;
        txt.text = label;
        txt.raycastTarget = false;
        outText = txt;

        go.SetActive(false);
        return go;
    }

    private static void RefreshHud(int heldType)
    {
        if (!HeadsetWorn && !GlassesWorn && _visorTransition <= 0.001f && heldType == 0 && _hudRoot == null) return;
        EnsureHud();
        if (_headsetBadge != null) _headsetBadge.SetActive(HeadsetWorn);
        if (_glassesBadge != null) _glassesBadge.SetActive(GlassesWorn);

        if (_amberTintOverlay != null)
        {
            bool showVisor = GlassesWorn || _visorTransition > 0.005f;
            _amberTintOverlay.SetActive(showVisor);
            if (showVisor && _amberTintRt != null && _amberTintImg != null)
            {
                float slideY = (1f - _visorTransition) * 180f;
                _amberTintRt.anchoredPosition = new Vector2(0f, slideY);
                _amberTintImg.color = new Color(1.0f, 0.74f, 0.18f, 0.070f * _visorTransition);
            }
        }

        if (_headsetFlashBar != null)
        {
            float rem = _headsetPulseUntil - Time.time;
            _headsetFlashBar.color = rem > 0f
                ? new Color(0.25f, 0.98f, 0.48f, Math.Clamp(rem / 0.35f, 0f, 1f) * 0.72f)
                : new Color(0.25f, 0.98f, 0.48f, 0f);
        }

        if (_holdPromptPill != null)
        {
            bool showPrompt = heldType != 0 && !SpawnMenu.IsOpen && !MedicalView.IsOpen;
            _holdPromptPill.SetActive(showPrompt);
            if (showPrompt && _holdPromptText != null)
            {
                _holdPromptText.text = heldType == 1
                    ? (HeadsetWorn ? "[ЛКМ] Снять активные наушники" : "[ЛКМ] Надеть активные наушники")
                    : (GlassesWorn ? "[ЛКМ] Снять тактические очки" : "[ЛКМ] Надеть тактические очки");
            }
        }
    }

    private static void PlayGearSound(AudioClip clip, float vol)
    {
        if (clip == null) return;
        try
        {
            Vector3 pos = Camera.main != null ? Camera.main.transform.position : Vector3.zero;
            var go = new GameObject("TacticalGear_Sfx");
            go.transform.position = pos;
            var src = go.AddComponent<AudioSource>();
            src.clip = clip;
            src.volume = vol;
            src.spatialBlend = 0f;
            src.Play();
            UnityEngine.Object.Destroy(go, clip.length + 0.1f);
        }
        catch { }
    }

    private static AudioClip GetBeepOn()
    {
        if (_beepOnClip == null)
            _beepOnClip = CreateDualToneClip("ComTac_On", 1180f, 1620f, 0.055f, 0.025f, 0.070f);
        return _beepOnClip;
    }

    private static AudioClip GetBeepOff()
    {
        if (_beepOffClip == null)
            _beepOffClip = CreateDualToneClip("ComTac_Off", 1320f, 820f, 0.055f, 0.025f, 0.075f);
        return _beepOffClip;
    }

    private static AudioClip GetGlassesClick()
    {
        if (_glassesClickClip == null)
        {
            const int sr = 22050;
            int len = (int)(sr * 0.065f);
            var samples = new float[len];
            var rng = new System.Random(7731);
            for (int i = 0; i < len; i++)
            {
                float t = i / (float)sr;
                float env = MathF.Exp(-t * 90f);
                float snap = MathF.Sin(2f * MathF.PI * 2400f * t) * 0.50f + (float)(rng.NextDouble() * 2.0 - 1.0) * 0.35f;
                samples[i] = Math.Clamp(snap * env * 0.80f, -0.95f, 0.95f);
            }
            _glassesClickClip = AudioClip.Create("Glasses_Click", len, 1, sr, false);
            _glassesClickClip.SetData(samples, 0);
            _glassesClickClip.hideFlags = HideFlags.DontUnloadUnusedAsset;
            UnityEngine.Object.DontDestroyOnLoad(_glassesClickClip);
        }
        return _glassesClickClip;
    }

    private static AudioClip CreateDualToneClip(string name, float f1, float f2, float d1, float gap, float d2)
    {
        const int sr = 22050;
        float total = d1 + gap + d2;
        int len = (int)(sr * total);
        var samples = new float[len];
        for (int i = 0; i < len; i++)
        {
            float t = i / (float)sr;
            float v = 0f;
            if (t < d1)
            {
                float env = MathF.Sin((t / d1) * MathF.PI);
                v = MathF.Sin(2f * MathF.PI * f1 * t) * env * 0.55f;
            }
            else if (t >= d1 + gap)
            {
                float u = t - (d1 + gap);
                float env = MathF.Sin(Math.Clamp(u / d2, 0f, 1f) * MathF.PI);
                v = MathF.Sin(2f * MathF.PI * f2 * u) * env * 0.58f;
            }
            samples[i] = v;
        }
        var clip = AudioClip.Create(name, len, 1, sr, false);
        clip.SetData(samples, 0);
        clip.hideFlags = HideFlags.DontUnloadUnusedAsset;
        UnityEngine.Object.DontDestroyOnLoad(clip);
        return clip;
    }

    private static bool IsLoudGunshotOrBlastClip(AudioSource src, Sfx.Kind kind)
    {
        if (kind == Sfx.Kind.Gunfire) return true;
        if (src == null || src.clip == null) return false;
        string cn = (src.clip.name ?? "").ToLowerInvariant();
        return cn.Contains("shot") || cn.Contains("gun") || cn.Contains("blast") || cn.Contains("expl") ||
               cn.Contains("boom") || cn.Contains("bang") || cn.Contains("crack") || cn.Contains("grenade") ||
               cn.Contains("rpg") || cn.Contains("c4") || cn.Contains("mortar") || cn.Contains("shell") ||
               cn.Contains("firework") || cn.Contains("cannon") || cn.Contains("rifle") || cn.Contains("pistol") ||
               cn.Contains("smg") || cn.Contains("shotgun") || cn.Contains("chigurh") || cn.Contains("bolt") ||
               cn.Contains("thunder") || cn.Contains("nuke");
    }

    // ==================== HARMONY PATCHES ====================

    [HarmonyPatch(typeof(Hud), nameof(Hud.Update))]
    public static class TacticalGearHudTickPatch
    {
        public static void Postfix()
        {
            UpdateInput();
        }
    }

    /// <summary>
    /// Runs AFTER Nockbone's entire WeaponHandling pose pipeline every frame -> guarantees visible first-person
    /// equip animation for Headset & Glasses AND wrap animation for Tactical Splint!
    /// </summary>
    [HarmonyPatch(typeof(WeaponHandling), nameof(WeaponHandling.LateUpdate))]
    public static class GearAndSplintLateAnimPatch
    {
        public static void Postfix(WeaponHandling __instance)
        {
            ApplyEquipPoseLate(__instance);
            MedicalFixes.ApplySplintPoseLate(__instance);
            DimMuzzleFlashForGlasses(__instance);
        }
    }

    [HarmonyPatch(typeof(Gun), nameof(Gun.Fire))]
    public static class BlockGearFirePatch
    {
        public static bool Prefix(Gun __instance)
        {
            if (__instance == Gun.Local && (IsHoldingTacticalGear() || MedicalFixes.IsHoldingSplint())) return false;
            return true;
        }
    }

    [HarmonyPatch(typeof(Gun), nameof(Gun.Pull))]
    public static class BlockGearPullPatch
    {
        public static bool Prefix(Gun __instance, ref bool __result)
        {
            if (__instance == Gun.Local && (IsHoldingTacticalGear() || MedicalFixes.IsHoldingSplint()))
            {
                __result = false;
                return false;
            }
            return true;
        }
    }

    [HarmonyPatch(typeof(Gun), nameof(Gun.UpdateMelee))]
    public static class BlockGearMeleeSwingPatch
    {
        public static bool Prefix(Gun __instance)
        {
            if (__instance == Gun.Local && (IsHoldingTacticalGear() || MedicalFixes.IsHoldingSplint())) return false;
            return true;
        }
    }

    // --- MULTIPLAYER 3D GEAR VISIBILITY & INVENTORY SYNC ---

    [HarmonyPatch(typeof(NetPlayer), nameof(NetPlayer.ModsRpc))]
    public static class NetPlayerGearModsServerPatch
    {
        public static bool Prefix(NetPlayer __instance, int item, ushort mods)
        {
            if (item == Plugin.HeadsetIndex || item == Plugin.GlassesIndex)
            {
                bool worn = mods != 0;
                if (__instance != null)
                {
                    if (!__instance.IsOwner)
                        ApplyRemoteGearState(__instance, item, worn);
                    // Sync authoritative carried inventory for remote Client on equip/unequip!
                    if (__instance.IsServer && !__instance.IsOwner)
                    {
                        try
                        {
                            if (worn) __instance.TakeCarried(item);
                            else __instance.GiveItem(item);
                        }
                        catch { }
                    }
                    try { __instance.TellItemMods(item, mods); } catch { }
                }
                return false;
            }
            return true;
        }
    }

    [HarmonyPatch(typeof(NetPlayer), nameof(NetPlayer.ItemModsRpc))]
    public static class NetPlayerGearModsClientPatch
    {
        public static bool Prefix(NetPlayer __instance, int item, ushort mods)
        {
            if (item == Plugin.HeadsetIndex || item == Plugin.GlassesIndex)
            {
                if (__instance != null && !__instance.IsOwner)
                    ApplyRemoteGearState(__instance, item, mods != 0);
                return false;
            }
            return true;
        }
    }

    [HarmonyPatch(typeof(NetPlayer), nameof(NetPlayer.OnNetworkSpawn))]
    public static class NetPlayerRebroadcastGearOnJoinPatch
    {
        public static void Postfix()
        {
            if (HeadsetWorn || GlassesWorn)
                _rebroadcastAt = Time.time + 1.4f;
        }
    }

    // --- ACTIVE TACTICAL HEADSET PATCHES (STRICTLY REDUCES GUNSHOTS & EXPLOSIONS, ZERO RINGING!) ---

    [HarmonyPatch(typeof(Hearing), nameof(Hearing.Expose))]
    public static class HeadsetExposePatch
    {
        public static void Prefix(ref float dbAt1m)
        {
            if (HeadsetWorn)
                dbAt1m = MathF.Max(0f, dbAt1m - 58f);
        }
    }

    [HarmonyPatch(typeof(Hearing), nameof(Hearing.Ring))]
    public static class HeadsetNoRingPatch
    {
        public static bool Prefix(ref float strength)
        {
            if (HeadsetWorn)
            {
                strength = 0f;
                return false;
            }
            return true;
        }
    }

    [HarmonyPatch(typeof(Hearing), nameof(Hearing.Muffle), MethodType.Getter)]
    public static class HeadsetNoMufflePatch
    {
        public static void Postfix(ref float __result)
        {
            if (HeadsetWorn)
                __result *= 0.02f;
        }
    }

    /// <summary>
    /// Zero-argument Postfix on Sfx.Mix() AND 1-int Postfix on Sfx.Mix(int i):
    /// uses exact Sfx.kinds[i] == Sfx.Kind.Gunfire + blast clip filter to STRICTLY REDUCE
    /// gunshot & explosion volume by -72% (volume * 0.28) — NEVER amplifies gunshots!
    /// </summary>
    private static void ApplyHeadsetMixSlot(int i)
    {
        if (!HeadsetWorn) return;
        try
        {
            var pool = Sfx.pool;
            if (pool == null || i < 0 || i >= pool.Length) return;
            var src = pool[i];
            if (src == null || src.clip == null) return;
            if (!src.isPlaying && src.volume <= 0.0005f) return;

            var kinds = Sfx.kinds;
            Sfx.Kind k = (kinds != null && i < kinds.Length) ? kinds[i] : Sfx.Kind.Effect;
            if (IsLoudGunshotOrBlastClip(src, k))
            {
                // Cap directly from base level*gain*Master so multiple Mix calls never double-attenuate OR revert!
                float baseVol = src.volume;
                if (Sfx.level != null && i < Sfx.level.Length && Sfx.level[i] > 0.0001f)
                {
                    float g = (Sfx.gain != null && i < Sfx.gain.Length && Sfx.gain[i] > 0.0001f) ? Sfx.gain[i] : 1f;
                    baseVol = Sfx.level[i] * g * MathF.Max(0.05f, Sfx.Master);
                }
                src.volume = MathF.Min(src.volume, baseVol * 0.28f);
                if (Sfx.written != null && i < Sfx.written.Length) Sfx.written[i] = src.volume;
            }
            else if (k == Sfx.Kind.Effect && src.isPlaying && src.volume > 0.002f && src.volume < 0.13f)
            {
                // Gentle clarity lift ONLY for quiet non-gunshot effects (footsteps, doors)
                src.volume = MathF.Min(0.16f, src.volume * 1.24f);
                if (Sfx.written != null && i < Sfx.written.Length) Sfx.written[i] = src.volume;
            }
        }
        catch { }
    }

    [HarmonyPatch(typeof(Sfx), nameof(Sfx.Mix), new Type[0])]
    public static class HeadsetActiveMixCompressorPatch
    {
        public static void Postfix()
        {
            if (!HeadsetWorn) return;
            try
            {
                Sfx.duckEnv *= 0.18f;
                var pool = Sfx.pool;
                if (pool == null) return;
                for (int i = 0; i < pool.Length; i++)
                    ApplyHeadsetMixSlot(i);
            }
            catch { }
        }
    }

    [HarmonyPatch(typeof(Sfx), nameof(Sfx.Mix), new[] { typeof(int) })]
    public static class HeadsetActiveMixSlotCompressorPatch
    {
        public static void Postfix(int i)
        {
            ApplyHeadsetMixSlot(i);
        }
    }

    // --- TACTICAL SHOOTING GLASSES PATCHES (STRICTLY ANTI-FLASH / ANTI-SCREEN-FLICKER ONLY!) ---

    [HarmonyPatch(typeof(ScreenFlash), nameof(ScreenFlash.Show))]
    public static class GlassesAntiGlareShowPatch
    {
        public static bool Prefix(ref float strength)
        {
            if (GlassesWorn)
            {
                strength = 0f;
                return false; // Completely removes explosion/gunshot white screen flash!
            }
            return true;
        }
    }

    [HarmonyPatch(typeof(ScreenFlash), nameof(ScreenFlash.Blink))]
    public static class GlassesAntiGlareBlinkPatch
    {
        public static bool Prefix(ref float strength)
        {
            if (GlassesWorn)
            {
                strength = 0f;
                return false; // Completely removes gunshot/explosion screen flicker/blink!
            }
            return true;
        }
    }

    [HarmonyPatch(typeof(ScreenFlash), nameof(ScreenFlash.Update))]
    public static class GlassesClearResidualFlashPatch
    {
        public static void Postfix(ScreenFlash __instance)
        {
            if (!GlassesWorn || __instance == null) return;
            try
            {
                __instance.level = 0f;
                __instance.dark = 0f;
                if (__instance.white != null)
                {
                    var c = __instance.white.color;
                    if (c.a > 0.001f) __instance.white.color = new Color(c.r, c.g, c.b, 0f);
                }
            }
            catch { }
        }
    }

    [HarmonyPatch(typeof(Hearing), nameof(Hearing.NearMiss))]
    public static class GlassesNearMissAntiFlickerPatch
    {
        public static void Prefix(ref float closeness)
        {
            if (GlassesWorn)
                closeness *= 0.12f; // Eliminates harsh near-miss screen flicker/flinch!
        }
    }
}
