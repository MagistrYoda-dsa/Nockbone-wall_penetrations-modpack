using System;
using System.Collections.Generic;
using HarmonyLib;
using Nockbone.Audio;
using Nockbone.Items;
using Nockbone.Medical;
using Nockbone.Player;
using Nockbone.Ragdoll;
using Nockbone.UI;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

namespace NockboneChigurhMod;

/// <summary>
/// Comprehensive Medical Overhaul + Tactical Splint [163]:
/// 1. Bandages [6] & Gauze [41]: 100% stop external bleeding on wrapped/dressed zones AND genuinely heal wounds & recover blood over time!
/// 2. Gauze [41]: Works reliably on BOTH self and Pips/friends (with LMB)!
/// 3. Blood Syringe [21]: Immediately restores +1.20 L blood volume & lowers shock on both self and Pips/friends!
/// 4. Tactical Splint [163] ("Шина"): Stabilizes broken legs/arms so they remain partially usable (walk with limp / aim & shoot)!
/// </summary>
public static class MedicalFixes
{
    public const int BandageIndex = 6;
    public const int BloodSyringeIndex = 21;
    public const int GauzeIndex = 41;

    private static readonly Dictionary<int, HashSet<int>> _dressedZones = new();
    private static readonly HashSet<long> _splintedLegs = new(); // key = ((long)injId << 2) | side
    private static readonly HashSet<long> _splintedArms = new();

    private static ulong _lastSceneRaw = ulong.MaxValue;
    private static int _lastProcessedFrame = -1;
    private static bool _lmbWasDown;
    private static bool _rmbWasDown;
    private static float _lastGauzeTime = -10f;
    private static float _lastBloodDoseTime = -10f;
    private static float _lastBloodFallbackTime = -10f;

    // Splint first-person wrap animation (driven in WeaponHandling.LateUpdate on wh.Root!)
    private static bool _splintAnimActive;
    private static bool _splintAnimApplied;
    private static float _splintAnimStart;
    private const float SplintAnimDuration = 0.65f;
    public static float LastSplintAnimOffset { get; private set; }

    // Subtle HUD prompt & confirmation toast
    private static GameObject _hudRoot;
    private static GameObject _promptPill;
    private static Text _promptText;
    private static GameObject _toastPill;
    private static Text _toastText;
    private static float _toastUntil = -10f;

    public static bool IsSplintAnimating => _splintAnimActive;

    private static long LimbKey(int injId, int side) => ((long)injId << 2) | (long)(side & 3);

    public static bool IsLegSplinted(PipInjuries inj, int side)
        => inj != null && _splintedLegs.Contains(LimbKey(inj.GetInstanceID(), side));

    public static bool IsArmSplinted(PipInjuries inj, int side)
        => inj != null && _splintedArms.Contains(LimbKey(inj.GetInstanceID(), side));

    public static bool IsHoldingSplint()
    {
        var inv = PenetrationSystem.GetLocalInventory();
        return inv != null && Plugin.SplintIndex >= 0 && inv.HeldItem == Plugin.SplintIndex;
    }

    public static void MarkZoneDressed(PipInjuries inj, int zone)
    {
        if (inj == null || zone < 0) return;
        int id = inj.GetInstanceID();
        if (!_dressedZones.TryGetValue(id, out var set))
        {
            set = new HashSet<int>();
            _dressedZones[id] = set;
        }
        set.Add(zone);
        StopBleedingInZone(inj, zone);
    }

    public static bool IsZoneDressed(PipInjuries inj, int zone)
    {
        if (inj == null) return false;
        if (_dressedZones.TryGetValue(inj.GetInstanceID(), out var set) && set.Contains(zone))
            return true;
        try { if (inj.WrapOf(zone) > 0.05f) return true; } catch { }
        return false;
    }

    private static bool MatchesZone(PipInjuries inj, PipRegion region, int side, int dressedZone)
    {
        // Map PipRegion + side to standard Nockbone body zones (0=Pelvis, 1=Chest, 2=Head, 3/4=UpperArm, 5/6=LowerArm, 7/8=Hand, 9/10=Thigh, 11/12=Shin)
        string rn = region.ToString().ToLowerInvariant();
        if (rn.Contains("pelvis") || rn.Contains("hip") || rn.Contains("groin") || rn.Contains("abdom"))
            return dressedZone == 0 || dressedZone == 1;
        if (rn.Contains("chest") || rn.Contains("torso") || rn.Contains("neck") || rn.Contains("back"))
            return dressedZone == 1;
        if (rn.Contains("head") || rn.Contains("skull") || rn.Contains("face") || rn.Contains("scalp"))
            return dressedZone == 2;
        if (rn.Contains("arm") || rn.Contains("shoulder") || rn.Contains("elbow") || rn.Contains("hand") || rn.Contains("wrist"))
        {
            bool isRight = side == 1;
            return isRight ? (dressedZone == 4 || dressedZone == 6 || dressedZone == 8)
                           : (dressedZone == 3 || dressedZone == 5 || dressedZone == 7);
        }
        if (rn.Contains("leg") || rn.Contains("thigh") || rn.Contains("shin") || rn.Contains("knee") || rn.Contains("foot") || rn.Contains("ankle"))
        {
            bool isRight = side == 1;
            return isRight ? (dressedZone == 10 || dressedZone == 12)
                           : (dressedZone == 9 || dressedZone == 11);
        }
        return false;
    }

    private static void StopBleedingInZone(PipInjuries inj, int zone)
    {
        if (inj == null) return;
        try
        {
            var hr = inj.holeRate;
            if (hr != null && zone >= 0 && zone < hr.Length) hr[zone] = 0f;
            var hi = inj.holeInside;
            if (hi != null && zone >= 0 && zone < hi.Length) hi[zone] = 0f;

            var zones = inj.Zones;
            if (zones != null && zone >= 0 && zone < zones.Length)
            {
                var zInj = zones[zone];
                if (zInj != null)
                {
                    zInj.Flow = 0;
                    zInj.LastFlow = 0f;
                    zInj.Pressed = 1f;
                }
            }

            var state = inj.woundsFacade;
            if (state == null)
            {
                var mb = inj.GetComponentInParent<MedicalBody>();
                if (mb != null) state = mb.State;
            }
            if (state != null && state.wounds != null)
            {
                for (int i = 0; i < state.wounds.Count; i++)
                {
                    var sw = state.wounds[i];
                    if (sw == null) continue;
                    int pIdx = -1;
                    try { pIdx = PipInjuries.PartIndex(sw.region); } catch { }
                    if (pIdx == zone || (zone == 1 && (pIdx == 0 || pIdx == 1)))
                    {
                        sw.bleedRate = 0f;
                        sw.compression = 1f;
                    }
                }
            }
        }
        catch { }
    }

    private static void AdvanceDressedHealing(PipInjuries inj, float dt)
    {
        if (inj == null || dt <= 0f) return;
        int id = inj.GetInstanceID();

        // Sync any natively wrapped zones into our tracked set
        try
        {
            for (int z = 0; z <= 12; z++)
            {
                if (inj.WrapOf(z) > 0.05f)
                {
                    if (!_dressedZones.TryGetValue(id, out var s))
                    {
                        s = new HashSet<int>();
                        _dressedZones[id] = s;
                    }
                    s.Add(z);
                }
            }
        }
        catch { }

        if (!_dressedZones.TryGetValue(id, out var dressed) || dressed.Count == 0)
            return;

        try
        {
            var mb = inj.GetComponentInParent<MedicalBody>();
            var state = inj.woundsFacade ?? (mb != null ? mb.State : null);
            if (state != null && !state.isAlive)
            {
                // Clean up stale entries on death so respawned bodies start fresh
                _dressedZones.Remove(id);
                _splintedLegs.Remove(LimbKey(id, 0));
                _splintedLegs.Remove(LimbKey(id, 1));
                _splintedArms.Remove(LimbKey(id, 0));
                _splintedArms.Remove(LimbKey(id, 1));
                return;
            }

            // 1. Keep all bandaged/gauzed zones at ZERO external bleed
            var hr = inj.holeRate;
            var hi = inj.holeInside;
            foreach (int z in dressed)
            {
                if (hr != null && z >= 0 && z < hr.Length) hr[z] = 0f;
                if (hi != null && z >= 0 && z < hi.Length) hi[z] = 0f;
            }

            // 2. Actively heal bandaged/gauzed injuries over time!
            bool anyRemainingBleed = false;
            var zones = inj.Zones;
            if (zones != null)
            {
                for (int z = 0; z < zones.Length; z++)
                {
                    var w = zones[z];
                    if (w == null) continue;

                    if (dressed.Contains(z))
                    {
                        w.Flow = 0;
                        w.LastFlow = 0f;
                        w.Pressed = 1f;
                        // Call native PipInjuries.Heal + smoothly restore Integrity & fade pain/opening (~14s to full heal!)
                        try { PipInjuries.Heal(w, 1.4f, dt); } catch { }
                        w.Integrity = Mathf.MoveTowards(w.Integrity, 1.0f, dt * 0.075f);
                        w.Hurt = Mathf.MoveTowards(w.Hurt, 0f, dt * 0.18f);
                        w.PainFloor = Mathf.MoveTowards(w.PainFloor, 0f, dt * 0.14f);
                        w.Opened = Mathf.MoveTowards(w.Opened, 0f, dt * 0.12f);
                        w.Torn = Mathf.MoveTowards(w.Torn, 0f, dt * 0.10f);
                    }
                    else if (w.Flow > 0 || w.LastFlow > 0.0002f)
                    {
                        anyRemainingBleed = true;
                    }
                }
            }

            if (state != null && state.wounds != null)
            {
                for (int i = 0; i < state.wounds.Count; i++)
                {
                    var sw = state.wounds[i];
                    if (sw == null) continue;
                    int pIdx = -1;
                    try { pIdx = PipInjuries.PartIndex(sw.region); } catch { }
                    if (dressed.Contains(pIdx) || (dressed.Contains(1) && (pIdx == 0 || pIdx == 1)))
                    {
                        sw.bleedRate = 0f;
                        sw.compression = 1f;
                    }
                    else if (sw.bleedRate > 0.0002f)
                    {
                        anyRemainingBleed = true;
                    }
                }
            }

            if (!anyRemainingBleed)
            {
                inj._TotalFlow_k__BackingField = 0f;
                inj._ActiveRate_k__BackingField = 0f;
                inj._ActiveWounds_k__BackingField = 0;
                inj._WorstFlow_k__BackingField = 0;
                inj._WorstActiveFlow_k__BackingField = 0;

                // Natural physiological blood & shock recovery once bleeding is fully stopped!
                if (state != null && state.circulation != null && state.isAlive)
                {
                    var c = state.circulation;
                    if (c.bloodVolume < c.maxBloodVolume)
                        c.bloodVolume = MathF.Min(c.maxBloodVolume, c.bloodVolume + dt * 0.042f);
                    if (c.shock > 0f)
                        c.shock = MathF.Max(0f, c.shock - dt * 0.095f);
                }
            }
        }
        catch { }
    }

    public static void ApplyBloodTransfusion(MedicalBody body, float doseAmount = 1.0f, bool isLocal = false)
    {
        if (body == null || body.State == null || body.State.circulation == null) return;
        try
        {
            var c = body.State.circulation;
            float before = c.bloodVolume;
            float addLiters = 1.20f * Math.Clamp(doseAmount, 0.5f, 2.0f);
            c.bloodVolume = MathF.Min(c.maxBloodVolume, c.bloodVolume + addLiters);
            c.shock = MathF.Max(0f, c.shock - 0.38f);
            if (c.perfusion < 0.85f) c.perfusion = MathF.Min(1f, c.perfusion + 0.30f);
            if (c.brainPerfusion < 0.85f) c.brainPerfusion = MathF.Min(1f, c.brainPerfusion + 0.30f);
            float gained = c.bloodVolume - before;
            Plugin.LogSource?.LogInfo($"[MedicalFixes] Blood transfusion on {body.name}: {before:F2}L -> {c.bloodVolume:F2}L (+{gained:F2}L)");
            if (isLocal || (Gun.Local != null && body == Gun.Local.Own))
                ShowToast(gained > 0.02f ? $"ПЕРЕЛИВАНИЕ КРОВИ · +{gained:F2} Л" : "КРОВЬ ПОЛНОСТЬЮ ВОСПОЛНЕНА");
        }
        catch { }
    }

    public static bool ApplyGauze(MedicalBody target, int preferredZone = -1)
    {
        if (target == null || target.Injuries == null) return false;
        var inj = target.Injuries;
        var state = target.State;

        var zonesToDress = new List<int>();
        if (preferredZone >= 0 && preferredZone <= 12)
            zonesToDress.Add(preferredZone);

        // Find all actively bleeding zones on this body
        try
        {
            if (inj.holeRate != null)
            {
                for (int z = 0; z < inj.holeRate.Length && z <= 12; z++)
                {
                    if (inj.holeRate[z] > 0.0001f && !zonesToDress.Contains(z))
                        zonesToDress.Add(z);
                }
            }
            if (state != null && state.wounds != null)
            {
                for (int i = 0; i < state.wounds.Count; i++)
                {
                    var sw = state.wounds[i];
                    if (sw != null && sw.bleedRate > 0.0001f)
                    {
                        int p = PipInjuries.PartIndex(sw.region);
                        if (p >= 0 && p <= 12 && !zonesToDress.Contains(p))
                            zonesToDress.Add(p);
                    }
                }
            }
        }
        catch { }

        if (zonesToDress.Count == 0)
            return false;

        int dressedCount = 0;
        for (int i = 0; i < zonesToDress.Count; i++)
        {
            int z = zonesToDress[i];
            try
            {
                inj.SetDressing(z, 1.0f, 1.0f);
                inj.SetWrap(z, 1.0f);
                MarkZoneDressed(inj, z);
                var wrap = LimbWrap.Add(target, z, LimbWrap.Kind.Gauze);
                if (wrap != null)
                {
                    try { wrap.SetBandage(0.6f, 1.0f, 0.5f); } catch { }
                }
                dressedCount++;
            }
            catch
            {
                MarkZoneDressed(inj, z);
                dressedCount++;
            }
        }

        if (dressedCount > 0)
        {
            PlayStrapSound(0.60f);
            bool isSelf = Gun.Local != null && target == Gun.Local.Own;
            ShowToast(isSelf ? "МАРЛЯ НАЛОЖЕНА · Кровотечение остановлено" : $"МАРЛЯ НАЛОЖЕНА ({target.name})");
            Plugin.LogSource?.LogInfo($"[MedicalFixes] Gauze applied to {target.name} across {dressedCount} bleeding zone(s).");
            return true;
        }
        return false;
    }

    public static bool ApplySplint(MedicalBody target, int aimedPart = -1)
    {
        if (target == null || target.Injuries == null) return false;
        var inj = target.Injuries;
        int id = inj.GetInstanceID();

        bool splintedAny = false;
        var splintedNames = new List<string>();

        // Check legs (side 0 = Left, side 1 = Right)
        for (int side = 0; side <= 1; side++)
        {
            bool broken = false;
            try
            {
                broken = inj.LegFractured(side) || inj.LegUnsound(side) || inj.LegUntrusted(side) || inj.Leg(side) < 0.65f;
            }
            catch { }

            if (broken && !_splintedLegs.Contains(LimbKey(id, side)))
            {
                _splintedLegs.Add(LimbKey(id, side));
                splintedAny = true;
                splintedNames.Add(side == 0 ? "Л. нога" : "П. нога");
                int zone = side == 0 ? 11 : 12; // ShinL / ShinR
                TryAttachSplintVisual(target, zone);
            }
        }

        // Check arms (side 0 = Left, side 1 = Right)
        for (int side = 0; side <= 1; side++)
        {
            bool broken = false;
            try
            {
                broken = inj.ArmUnsound(side) || inj.ArmGrade(side) > 0 || inj.Arm(side) < 0.68f;
            }
            catch { }

            if (broken && !_splintedArms.Contains(LimbKey(id, side)))
            {
                _splintedArms.Add(LimbKey(id, side));
                splintedAny = true;
                splintedNames.Add(side == 0 ? "Л. рука" : "П. рука");
                int zone = side == 0 ? 5 : 6; // LowerArmL / LowerArmR
                TryAttachSplintVisual(target, zone);
            }
        }

        // Fallback: if boneStage / boneDamage shows any limb fracture not yet reflected in side flags, splint limbs
        if (!splintedAny)
        {
            bool hasBoneBreak = false;
            try
            {
                var bs = inj.boneStage;
                if (bs != null)
                {
                    for (int b = 0; b < bs.Length; b++)
                        if (bs[b] >= 2) { hasBoneBreak = true; break; }
                }
            }
            catch { }

            if (hasBoneBreak)
            {
                _splintedLegs.Add(LimbKey(id, 0));
                _splintedLegs.Add(LimbKey(id, 1));
                _splintedArms.Add(LimbKey(id, 0));
                _splintedArms.Add(LimbKey(id, 1));
                splintedAny = true;
                splintedNames.Add("перелом");
                TryAttachSplintVisual(target, aimedPart >= 3 && aimedPart <= 12 ? aimedPart : 11);
            }
        }

        if (splintedAny)
        {
            try { inj.Splint(0.90f); } catch { }
            PlayStrapSound(0.75f);
            string list = string.Join(", ", splintedNames);
            ShowToast($"ШИНА НАЛОЖЕНА ({list}) · Конечность частично работает");
            Plugin.LogSource?.LogInfo($"[MedicalFixes] Tactical Splint applied to {target.name}: {list}");
            return true;
        }

        ShowToast("ПЕРЕЛОМОВ КОНЕЧНОСТЕЙ НЕ ОБНАРУЖЕНО");
        return false;
    }

    private static void TryAttachSplintVisual(MedicalBody target, int zone)
    {
        try
        {
            var wrap = LimbWrap.Add(target, zone, LimbWrap.Kind.Bandage);
            if (wrap != null) wrap.SetBandage(0.5f, 1.0f, 0.5f);
        }
        catch { }
    }

    private static bool TryGetAimedMedicalBody(float maxDist, out MedicalBody body, out int partIdx)
    {
        body = null;
        partIdx = -1;
        try
        {
            var cam = Camera.main;
            if (cam == null) return false;
            var own = Gun.Local != null ? Gun.Local.Own : null;
            Transform ownRoot = own != null ? own.transform.root : null;

            var hits = Physics.RaycastAll(new Ray(cam.transform.position, cam.transform.forward), maxDist, ~0, QueryTriggerInteraction.Ignore);
            if (hits == null) return false;
            float best = float.MaxValue;
            for (int i = 0; i < hits.Length; i++)
            {
                var h = hits[i];
                if (h.collider == null || h.distance >= best) continue;
                if (ownRoot != null && h.collider.transform.root == ownRoot) continue;
                var mb = h.collider.GetComponentInParent<MedicalBody>();
                if (mb != null)
                {
                    best = h.distance;
                    body = mb;
                    var hb = h.collider.GetComponent<BodyPartHitbox>() ?? h.collider.GetComponentInParent<BodyPartHitbox>();
                    partIdx = hb != null ? hb.part : -1;
                }
            }
            return body != null;
        }
        catch { return false; }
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
                    _dressedZones.Clear();
                    _splintedLegs.Clear();
                    _splintedArms.Clear();
                    _splintAnimActive = false;
                    _hudRoot = null;
                    _promptPill = null;
                    _promptText = null;
                    _toastPill = null;
                    _toastText = null;
                }
            }

            var inv = PenetrationSystem.GetLocalInventory();
            int held = inv != null ? inv.HeldItem : -1;
            bool holdingSplint = Plugin.SplintIndex >= 0 && held == Plugin.SplintIndex;
            bool holdingGauze = held == GauzeIndex;
            bool holdingBlood = held == BloodSyringeIndex;

            // Advance Tactical Splint wrap animation
            if (_splintAnimActive)
            {
                float progress = (Time.time - _splintAnimStart) / SplintAnimDuration;
                if (!_splintAnimApplied && progress >= 0.50f)
                {
                    _splintAnimApplied = true;
                    if (TryGetAimedMedicalBody(2.6f, out var aimedBody, out int aimedPart))
                        ApplySplint(aimedBody, aimedPart);
                    else if (Gun.Local != null && Gun.Local.Own != null)
                        ApplySplint(Gun.Local.Own, -1);
                }
                if (progress >= 1.0f)
                    _splintAnimActive = false;
            }

            RefreshHud(holdingSplint, holdingGauze, holdingBlood);

            var mouse = Mouse.current;
            bool lmbDown = mouse != null && mouse.leftButton.isPressed;
            bool lmbPressed = (mouse != null && mouse.leftButton.wasPressedThisFrame) || (lmbDown && !_lmbWasDown);
            _lmbWasDown = lmbDown;

            bool rmbDown = mouse != null && mouse.rightButton.isPressed;
            bool rmbPressed = (mouse != null && mouse.rightButton.wasPressedThisFrame) || (rmbDown && !_rmbWasDown);
            _rmbWasDown = rmbDown;

            if (PauseMenu.Showing || SpawnMenu.IsOpen || MedicalView.IsOpen || PlayerController.ClicksTaken) return;

            // 1. Tactical Splint [163]: LMB starts realistic wrap animation + native cloth wrap sound!
            if (holdingSplint && lmbPressed && !_splintAnimActive)
            {
                _splintAnimActive = true;
                _splintAnimApplied = false;
                _splintAnimStart = Time.time;
                PlayNativeMedicalSound(Sounds.Wrap, 0.72f);
                return;
            }

            // 2. Gauze [41]: LMB reliably applies gauze dressing to aimed friend/Pip OR local player!
            if (holdingGauze && lmbPressed && Time.time - _lastGauzeTime >= 0.55f)
            {
                _lastGauzeTime = Time.time;
                if (TryGetAimedMedicalBody(2.6f, out var aimedBody, out int aimedPart))
                    ApplyGauze(aimedBody, aimedPart);
                else if (Gun.Local != null && Gun.Local.Own != null)
                    ApplyGauze(Gun.Local.Own, -1);
                return;
            }

            // 3. Blood Syringe [21]: RMB (self) or LMB (aimed friend/Pip) guaranteed transfusion if vanilla Dose didn't trigger!
            if (holdingBlood && (rmbPressed || lmbPressed) && Time.time - _lastBloodFallbackTime >= 0.90f)
            {
                if (Time.time - _lastBloodDoseTime > 0.15f)
                {
                    MedicalBody target = null;
                    if (lmbPressed && TryGetAimedMedicalBody(2.6f, out var aimedBody, out _))
                        target = aimedBody;
                    else if (rmbPressed && Gun.Local != null && Gun.Local.Own != null)
                        target = Gun.Local.Own;

                    if (target != null && target.State != null && target.State.circulation != null &&
                        target.State.circulation.bloodVolume < target.State.circulation.maxBloodVolume - 0.02f)
                    {
                        _lastBloodFallbackTime = Time.time;
                        var chem = BodyChemistry.Of(target);
                        if (chem != null && BloodSyringes.Blood != null)
                            chem.Dose(BloodSyringes.Blood, 1.0f, true);
                        else
                            ApplyBloodTransfusion(target, 1.0f, Gun.Local != null && target == Gun.Local.Own);
                    }
                }
            }
        }
        catch { }
    }

    /// <summary>
    /// Visible first-person wrapping animation for Tactical Splint [163] driven in WeaponHandling.LateUpdate on wh.Root!
    /// Two crisp cloth-wrapping strokes across the view + firm buckle press down!
    /// </summary>
    public static void ApplySplintPoseLate(WeaponHandling wh)
    {
        if (!_splintAnimActive || wh == null) { LastSplintAnimOffset = 0f; return; }
        var lg = Gun.Local;
        if (lg == null || wh.transform.root != lg.transform.root) return;

        float p = Math.Clamp((Time.time - _splintAnimStart) / SplintAnimDuration, 0f, 1f);
        float env = MathF.Sin(p * MathF.PI);
        float wrapStroke = MathF.Sin(p * MathF.PI * 3.0f) * env;

        Vector3 posDelta = new Vector3(
            -0.14f * env + 0.09f * wrapStroke,
            -0.12f * env + 0.05f * MathF.Abs(wrapStroke),
            0.14f * env);
        Quaternion rotDelta = Quaternion.Euler(
            26f * env + 14f * wrapStroke,
            -38f * env + 28f * wrapStroke,
            52f * env - 25f * wrapStroke);

        LastSplintAnimOffset = posDelta.magnitude;

        Transform root = wh.Root;
        if (root != null)
        {
            root.localPosition += posDelta;
            root.localRotation = root.localRotation * rotDelta;
        }
        else
        {
            var models = wh.Models;
            if (models != null && Plugin.SplintIndex >= 0 && Plugin.SplintIndex < models.Length && models[Plugin.SplintIndex]?.root != null)
            {
                models[Plugin.SplintIndex].root.localPosition += posDelta;
                models[Plugin.SplintIndex].root.localRotation = models[Plugin.SplintIndex].root.localRotation * rotDelta;
            }
        }
    }

    private static void ShowToast(string msg)
    {
        EnsureHud();
        if (_toastText != null) _toastText.text = msg;
        _toastUntil = Time.time + 2.6f;
        if (_toastPill != null) _toastPill.SetActive(true);
    }

    private static void EnsureHud()
    {
        if (_hudRoot != null) return;
        try
        {
            var canvasGo = new GameObject("MedicalFixes_HUDCanvas");
            UnityEngine.Object.DontDestroyOnLoad(canvasGo);
            var canvas = canvasGo.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = 141;

            var scaler = canvasGo.AddComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920f, 1080f);
            scaler.matchWidthOrHeight = 0.5f;

            Font font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf") ?? Resources.GetBuiltinResource<Font>("Arial.ttf");

            _promptPill = MakePill(canvasGo.transform, font, new Vector2(0f, 138f), new Vector2(440f, 32f),
                new Color(0.08f, 0.09f, 0.11f, 0.85f), new Color(0.95f, 0.96f, 0.98f, 1f), out _promptText);

            _toastPill = MakePill(canvasGo.transform, font, new Vector2(0f, 180f), new Vector2(470f, 34f),
                new Color(0.06f, 0.14f, 0.10f, 0.90f), new Color(0.36f, 0.98f, 0.60f, 1f), out _toastText);

            _hudRoot = canvasGo;
        }
        catch { }
    }

    private static GameObject MakePill(Transform parent, Font font, Vector2 pos, Vector2 size, Color bgCol, Color txtCol, out Text outTxt)
    {
        var go = new GameObject("MedPill");
        go.transform.SetParent(parent, false);
        var rt = go.AddComponent<RectTransform>();
        rt.anchorMin = new Vector2(0.5f, 0f);
        rt.anchorMax = new Vector2(0.5f, 0f);
        rt.pivot = new Vector2(0.5f, 0f);
        rt.anchoredPosition = pos;
        rt.sizeDelta = size;

        var img = go.AddComponent<Image>();
        img.color = bgCol;
        img.raycastTarget = false;

        var txtGo = new GameObject("Txt");
        txtGo.transform.SetParent(go.transform, false);
        var trt = txtGo.AddComponent<RectTransform>();
        trt.anchorMin = Vector2.zero;
        trt.anchorMax = Vector2.one;
        trt.offsetMin = new Vector2(10f, 2f);
        trt.offsetMax = new Vector2(-10f, -2f);
        var txt = txtGo.AddComponent<Text>();
        txt.font = font;
        txt.fontSize = 14;
        txt.fontStyle = FontStyle.Bold;
        txt.alignment = TextAnchor.MiddleCenter;
        txt.color = txtCol;
        txt.raycastTarget = false;
        outTxt = txt;

        go.SetActive(false);
        return go;
    }

    private static void RefreshHud(bool holdingSplint, bool holdingGauze, bool holdingBlood)
    {
        bool showToast = Time.time < _toastUntil;
        if (!holdingSplint && !holdingGauze && !holdingBlood && !showToast && _hudRoot == null) return;
        EnsureHud();

        if (_toastPill != null) _toastPill.SetActive(showToast);

        if (_promptPill != null)
        {
            bool showPrompt = (holdingSplint || holdingGauze || holdingBlood) && !SpawnMenu.IsOpen && !MedicalView.IsOpen;
            _promptPill.SetActive(showPrompt);
            if (showPrompt && _promptText != null)
            {
                if (holdingSplint) _promptText.text = "[ЛКМ] Наложить шину на перелом (себе / игроку)";
                else if (holdingGauze) _promptText.text = "[ЛКМ] Наложить марлю (себе / игроку)";
                else if (holdingBlood) _promptText.text = "[ЛКМ] Влить игроку · [ПКМ] Перелить кровь себе";
            }
        }
    }

    private static void PlayNativeMedicalSound(Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppReferenceArray<AudioClip> clips, float vol)
    {
        try
        {
            if (clips == null || clips.Length == 0) return;
            var clip = clips[UnityEngine.Random.Range(0, clips.Length)];
            if (clip == null) return;
            Vector3 pos = Camera.main != null ? Camera.main.transform.position : Vector3.zero;
            var go = new GameObject("Med_NativeSfx");
            go.transform.position = pos;
            var src = go.AddComponent<AudioSource>();
            src.clip = clip;
            src.volume = vol;
            src.pitch = UnityEngine.Random.Range(0.95f, 1.05f);
            src.spatialBlend = 0f;
            src.Play();
            UnityEngine.Object.Destroy(go, clip.length + 0.1f);
        }
        catch { }
    }

    private static void PlayStrapSound(float vol)
    {
        // Play Nockbone's authentic native bandage wrap-finish + strap buckle sounds (NO synthetic buzz!)
        PlayNativeMedicalSound(Sounds.WrapDone ?? Sounds.Wrap, vol);
        PlayNativeMedicalSound(Sounds.Buckle ?? Sounds.BeltBuckle ?? Sounds.AttachClick, vol * 0.72f);
    }

    // ==================== HARMONY PATCHES ====================

    // 1. Bandages & Gauze: full pressure + 100% bleeding stop
    [HarmonyPatch(typeof(PipInjuries), nameof(PipInjuries.SetWrap))]
    public static class BandageFullWrapPatch
    {
        public static void Prefix(ref float press)
        {
            if (press > 0.05f) press = MathF.Max(press, 1.0f);
        }

        public static void Postfix(PipInjuries __instance, int zone, float press)
        {
            if (press > 0.05f)
                MarkZoneDressed(__instance, zone);
        }
    }

    [HarmonyPatch(typeof(PipInjuries), nameof(PipInjuries.SetDressing))]
    public static class GauzeFullDressingPatch
    {
        public static void Prefix(ref float gauze, ref float cover)
        {
            if (gauze > 0.02f || cover > 0.02f)
            {
                gauze = MathF.Max(gauze, 1.0f);
                cover = MathF.Max(cover, 1.0f);
            }
        }

        public static void Postfix(PipInjuries __instance, int zone, float gauze, float cover)
        {
            if (gauze > 0.02f || cover > 0.02f)
            {
                MarkZoneDressed(__instance, zone);
                try { if (__instance.WrapOf(zone) < 0.95f) __instance.SetWrap(zone, 1.0f); } catch { }
            }
        }
    }

    [HarmonyPatch(typeof(LimbWrap), nameof(LimbWrap.SetBandage))]
    public static class LimbWrapBandagePatch
    {
        public static void Postfix(LimbWrap __instance)
        {
            if (__instance != null && __instance.injuries != null)
            {
                MarkZoneDressed(__instance.injuries, __instance.zone);
                try { __instance.injuries.SetWrap(__instance.zone, 1.0f); } catch { }
            }
        }
    }

    [HarmonyPatch(typeof(LimbWrap), nameof(LimbWrap.SetPatch))]
    public static class LimbWrapPatchFix
    {
        public static void Postfix(LimbWrap __instance)
        {
            if (__instance != null && __instance.injuries != null)
            {
                MarkZoneDressed(__instance.injuries, __instance.zone);
                try { __instance.injuries.SetDressing(__instance.zone, 1.0f, 1.0f); } catch { }
            }
        }
    }

    [HarmonyPatch(typeof(PipInjuries), nameof(PipInjuries.PressedRate))]
    public static class ZeroBleedWhenBandagedPatch
    {
        public static void Postfix(float press, ref float __result)
        {
            if (press >= 0.45f)
                __result = 0f; // Bandaged/gauzed wounds stop bleeding 100%!
        }
    }

    [HarmonyPatch(typeof(PipInjuries), nameof(PipInjuries.AdvanceBleeding))]
    public static class AdvanceBleedingHealPatch
    {
        public static void Postfix(PipInjuries __instance, float dt)
        {
            AdvanceDressedHealing(__instance, dt);
        }
    }

    [HarmonyPatch(typeof(PipInjuries), nameof(PipInjuries.Step))]
    public static class StepHealPatch
    {
        public static void Postfix(PipInjuries __instance, float dt)
        {
            AdvanceDressedHealing(__instance, dt);
        }
    }

    // 2. Blood Syringe [21]: immediate blood volume restoration + shock relief
    [HarmonyPatch(typeof(BodyChemistry), nameof(BodyChemistry.Dose))]
    public static class BloodSyringeDosePatch
    {
        public static void Postfix(BodyChemistry __instance, ChemicalDef chemical, float amount)
        {
            if (__instance == null || chemical == null || __instance.body == null) return;
            bool isBlood = chemical.Id == 4 ||
                           chemical == BloodSyringes.Blood ||
                           (chemical.displayName != null && chemical.displayName.StartsWith("Blood", StringComparison.OrdinalIgnoreCase));
            if (isBlood)
            {
                _lastBloodDoseTime = Time.time;
                ApplyBloodTransfusion(__instance.body, amount, __instance.local);
            }
        }
    }

    // 3. Tactical Splint [163]: partial limb usability for splinted broken legs & arms
    [HarmonyPatch(typeof(PipInjuries), nameof(PipInjuries.LegUnsound))]
    public static class SplintLegUnsoundPatch
    {
        public static void Postfix(PipInjuries __instance, int side, ref bool __result)
        {
            if (IsLegSplinted(__instance, side)) __result = false;
        }
    }

    [HarmonyPatch(typeof(PipInjuries), nameof(PipInjuries.LegUntrusted))]
    public static class SplintLegUntrustedPatch
    {
        public static void Postfix(PipInjuries __instance, int side, ref bool __result)
        {
            if (IsLegSplinted(__instance, side)) __result = false;
        }
    }

    [HarmonyPatch(typeof(PipInjuries), nameof(PipInjuries.LegRisk))]
    public static class SplintLegRiskPatch
    {
        public static void Postfix(PipInjuries __instance, int side, ref float __result)
        {
            if (IsLegSplinted(__instance, side)) __result *= 0.12f;
        }
    }

    [HarmonyPatch(typeof(PipInjuries), nameof(PipInjuries.Leg))]
    public static class SplintLegStrengthPatch
    {
        public static void Postfix(PipInjuries __instance, int side, ref float __result)
        {
            if (IsLegSplinted(__instance, side)) __result = MathF.Max(__result, 0.68f);
        }
    }

    [HarmonyPatch(typeof(PipInjuries), nameof(PipInjuries.ArmUnsound))]
    public static class SplintArmUnsoundPatch
    {
        public static void Postfix(PipInjuries __instance, int side, ref bool __result)
        {
            if (IsArmSplinted(__instance, side)) __result = false;
        }
    }

    [HarmonyPatch(typeof(PipInjuries), nameof(PipInjuries.ArmGrade))]
    public static class SplintArmGradePatch
    {
        public static void Postfix(PipInjuries __instance, int side, ref int __result)
        {
            if (IsArmSplinted(__instance, side)) __result = Math.Min(__result, 1);
        }
    }

    [HarmonyPatch(typeof(PipInjuries), nameof(PipInjuries.Arm))]
    public static class SplintArmStrengthPatch
    {
        public static void Postfix(PipInjuries __instance, int side, ref float __result)
        {
            if (IsArmSplinted(__instance, side)) __result = MathF.Max(__result, 0.72f);
        }
    }

    [HarmonyPatch(typeof(PipInjuries), nameof(PipInjuries.FractureMovePain))]
    public static class SplintFractureMovePainPatch
    {
        public static void Prefix(PipInjuries __instance, int side, ref float amount)
        {
            if (IsLegSplinted(__instance, side)) amount *= 0.25f;
        }
    }

    [HarmonyPatch(typeof(PipInjuries), nameof(PipInjuries.LegGivePain))]
    public static class SplintLegGivePainPatch
    {
        public static void Prefix(PipInjuries __instance, int side, ref float amount)
        {
            if (IsLegSplinted(__instance, side)) amount *= 0.20f;
        }
    }
}
