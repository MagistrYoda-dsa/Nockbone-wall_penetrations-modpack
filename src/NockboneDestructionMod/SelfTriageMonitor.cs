using System;
using System.Runtime.InteropServices;
using Il2CppInterop.Runtime;
using Nockbone.Medical;
using Nockbone.Player;
using Nockbone.Settings;
using Nockbone.UI;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.SceneManagement;

namespace NockboneDestructionMod;

/// <summary>
/// Opens/closes Nockbone's native PATIENT / TRIAGE panel (MedicalMonitor — identical to inspecting a patient with MMB)
/// bound directly to the LOCAL player's own MedicalBody when pressing 'J'!
/// - Safe for Unity 6000.6 SceneHandle (uses GetRawData() instead of unimplemented EntityId->int implicit cast!).
/// - Multiplayer-safe: NEVER hijacked by remote players joining (resolves strictly local Player/SelfAssess/Gun/FirstPerson)!
/// - Works in BOTH English and Russian keyboard layouts via Keyboard.current.jKey, GameSettings.Pressed(Bind.Assess),
///   AND Win32 GetAsyncKeyState(0x4A) fallback!
/// - Works even when empty-handed, ragdolled, bleeding out, or unconscious (LateUpdate fallback keeps card visible!).
/// - Pressing 'J' toggles open/close (or switches from an inspected Pip/friend straight to yourself); 'M' opens full 3D chart!
/// </summary>
public static class SelfTriageMonitor
{
    [DllImport("user32.dll")]
    private static extern short GetAsyncKeyState(int vKey);

    private const int VK_J = 0x4A;

    private static MedicalMonitor _localMonitor;
    private static ulong _lastSceneRaw = ulong.MaxValue;
    private static int _lastInputFrame = -1;
    private static bool _anyJWasDown;
    private static bool _selfOpen;
    private static float _nextSelfRefresh;
    private static bool _loggedInputError;
    private static bool _loggedLateError;
    private const string CardFooterHint = "Middle click: select / close   ·   M: full medical view";

    private static bool SameObj(UnityEngine.Object a, UnityEngine.Object b)
    {
        if (a == null || b == null) return false;
        return a.Pointer == b.Pointer;
    }

    public static void RegisterMonitor(MedicalMonitor monitor)
    {
        if (monitor == null) return;
        // ONLY cache if it belongs to the TRUE local player (never overwrite with a remote friend's monitor in Multiplayer!)
        if (IsLocalMonitor(monitor))
            _localMonitor = monitor;
    }

    private static bool IsLocalMonitor(MedicalMonitor monitor)
    {
        if (monitor == null || !monitor.gameObject.activeInHierarchy) return false;
        if (monitor.canvas == null || monitor.panel == null) return false;

        try
        {
            var sa = SelfAssess.Local;
            if (sa != null && SameObj(monitor.transform.root, sa.transform.root)) return true;
        }
        catch { }

        try
        {
            var lg = Gun.Local;
            if (lg != null && SameObj(monitor.transform.root, lg.transform.root)) return true;
        }
        catch { }

        try
        {
            var pb = monitor.GetComponentInParent<PlayerBody>() ?? monitor.transform.root.GetComponentInChildren<PlayerBody>(true);
            if (pb != null && pb.FirstPerson) return true;
        }
        catch { }

        return false;
    }

    public static void HideSelfAssessPanel(SelfAssess sa)
    {
        try
        {
            if (sa == null) return;
            sa.Checking = false;
            if (sa.panel != null)
            {
                sa.panel.alpha = 0f;
                if (sa.panel.gameObject.activeSelf)
                    sa.panel.gameObject.SetActive(false);
            }
        }
        catch { }
    }

    public static void UpdateInput()
    {
        try
        {
            // Strictly once per Unity frame (prevents double-toggle in Multiplayer with multiple Hud/Monitor instances!)
            int frame = Time.frameCount;
            if (frame == _lastInputFrame) return;
            _lastInputFrame = frame;

            var scene = SceneManager.GetActiveScene();
            if (scene.IsValid())
            {
                ulong raw = scene.handle.GetRawData();
                if (raw != _lastSceneRaw)
                {
                    _lastSceneRaw = raw;
                    _localMonitor = null;
                    _selfOpen = false;
                    _anyJWasDown = false;
                }
            }

            bool jKeyDown = false;
            bool jKeyWasPressed = false;
            bool bindPressed = false;

            var kb = Keyboard.current;
            if (kb != null)
            {
                var jk = kb.jKey;
                if (jk != null)
                {
                    jKeyDown = jk.isPressed;
                    jKeyWasPressed = jk.wasPressedThisFrame;
                }
                try { bindPressed = GameSettings.Pressed(kb, Bind.Assess); } catch { }
            }

            bool winJDown = false;
            if (Application.isFocused)
            {
                try { winJDown = (GetAsyncKeyState(VK_J) & 0x8000) != 0; } catch { }
            }

            bool anyDown = jKeyDown || winJDown;
            bool triggered = !_anyJWasDown && (jKeyWasPressed || bindPressed || anyDown);
            _anyJWasDown = anyDown;

            if (!triggered) return;

            // Do not open while typing in chat, paused, or in spawn/admin/full-medical menus
            if (PauseMenu.Showing || SpawnMenu.IsOpen || ChatBox.IsOpen || AdminPanel.IsOpen || MedicalView.IsOpen)
                return;

            ToggleSelfMonitor();
        }
        catch (Exception ex)
        {
            if (!_loggedInputError)
            {
                _loggedInputError = true;
                Plugin.LogSource?.LogError($"[SelfTriage] UpdateInput error: {ex}");
            }
        }
    }

    public static MedicalBody ResolveLocalBody(MedicalMonitor monitor = null)
    {
        try
        {
            var sa = SelfAssess.Local;
            if (sa != null && sa.body != null && sa.body.Medical != null)
                return sa.body.Medical;
        }
        catch { }

        try
        {
            if (Gun.Local != null && Gun.Local.Own != null)
                return Gun.Local.Own;
        }
        catch { }

        try
        {
            var allPb = PlayerBody.all;
            if (allPb != null)
            {
                for (int i = 0; i < allPb.Count; i++)
                {
                    var pb = allPb[i];
                    if (pb != null && pb.FirstPerson && pb.Medical != null)
                        return pb.Medical;
                }
            }
        }
        catch { }

        try
        {
            if (monitor != null)
            {
                var mb = monitor.transform.root.GetComponentInChildren<MedicalBody>(true);
                if (mb != null) return mb;
            }
        }
        catch { }

        return null;
    }

    public static MedicalMonitor ResolveMonitor()
    {
        if (_localMonitor != null && _localMonitor.gameObject != null && _localMonitor.gameObject.activeInHierarchy && _localMonitor.panel != null)
            return _localMonitor;

        _localMonitor = null;

        try
        {
            var sa = SelfAssess.Local;
            if (sa != null)
            {
                var m = sa.GetComponent<MedicalMonitor>() ?? sa.transform.root.GetComponentInChildren<MedicalMonitor>(true);
                if (m != null && m.panel != null) { _localMonitor = m; return m; }
            }
        }
        catch { }

        try
        {
            var lg = Gun.Local;
            if (lg != null)
            {
                var m = lg.transform.root.GetComponentInChildren<MedicalMonitor>(true);
                if (m != null && m.panel != null) { _localMonitor = m; return m; }
            }
        }
        catch { }

        try
        {
            var found = UnityEngine.Object.FindObjectsOfType(Il2CppType.Of<MedicalMonitor>());
            if (found != null && found.Length > 0)
            {
                MedicalMonitor fallback = null;
                for (int i = 0; i < found.Length; i++)
                {
                    var m = found[i].TryCast<MedicalMonitor>();
                    if (m == null || !m.gameObject.activeInHierarchy || m.panel == null) continue;
                    if (IsLocalMonitor(m)) { _localMonitor = m; return m; }
                    if (fallback == null && m.canvas != null) fallback = m;
                }
                if (fallback != null) { _localMonitor = fallback; return fallback; }
            }
        }
        catch { }

        return null;
    }

    public static bool ToggleSelfMonitor()
    {
        try
        {
            MedicalMonitor monitor = ResolveMonitor();
            MedicalBody own = ResolveLocalBody(monitor);
            if (monitor == null || own == null)
            {
                Plugin.LogSource?.LogWarning($"[SelfTriage] Could not resolve local monitor ({monitor != null}) or body ({own != null})");
                return false;
            }

            if (SameObj(monitor.Selected, own))
            {
                _selfOpen = false;
                monitor.Select(null);
                Plugin.LogSource?.LogInfo("[SelfTriage] Closed self medical monitor (J)");
            }
            else
            {
                _selfOpen = true;
                monitor.Select(own);
                monitor.nextRead = 0f; // Force immediate vitals & injury refresh on this exact frame!
                _nextSelfRefresh = 0f;
                RefreshCardNow(monitor, own);
                if (monitor.canvas != null && !monitor.canvas.enabled)
                    monitor.canvas.enabled = true;
                Plugin.LogSource?.LogInfo($"[SelfTriage] Opened self medical monitor (J) for '{own.name}'");
            }
            return true;
        }
        catch (Exception ex)
        {
            Plugin.LogSource?.LogWarning($"[SelfTriage] Toggle failed: {ex.Message}");
            return false;
        }
    }

    public static bool IsSelfMonitorActive(MedicalMonitor monitor)
    {
        if (!_selfOpen || monitor == null || !SameObj(monitor, _localMonitor)) return false;
        var own = ResolveLocalBody(monitor);
        if (own == null || !SameObj(monitor.Selected, own))
        {
            _selfOpen = false;
            return false;
        }
        return true;
    }

    private static void RefreshCardNow(MedicalMonitor monitor, MedicalBody own)
    {
        try
        {
            if (monitor == null || own == null || monitor.Report == null || monitor.card == null) return;
            monitor.Report.Read(own);
            monitor.card.Refresh(monitor.Report, own, CardFooterHint);
            _nextSelfRefresh = Time.unscaledTime + 0.10f;
        }
        catch { }
    }

    /// <summary>
    /// Ensures the native MedicalMonitor card stays visible, live-updated, and properly sized when the player explicitly
    /// opened it for themselves on 'J' — in BOTH Singleplayer and Hosted/Joined Multiplayer, even if unconscious or bleeding out!
    /// Never interferes with PauseMenu, SpawnMenu, MedicalView, FreeCam, or normal MMB Pip inspection.
    /// </summary>
    public static void EnsureVisibleOnLateUpdate(MedicalMonitor monitor)
    {
        try
        {
            if (!IsSelfMonitorActive(monitor)) return;
            if (PauseMenu.Showing || SpawnMenu.IsOpen || MedicalView.IsOpen || FreeCam.HidesUi) return;
            if (monitor.group == null || monitor.panel == null) return;

            var own = monitor.Selected;
            if (own != null && monitor.card != null && (monitor.card.Height < 120f || Time.unscaledTime >= _nextSelfRefresh))
                RefreshCardNow(monitor, own);

            // If vanilla LateUpdate already drew & laid out the panel normally, don't interfere!
            if (monitor.group.alpha > 0.02f && monitor.panel.sizeDelta.x >= 200f && monitor.card != null && monitor.card.Height >= 120f)
                return;

            // Only step in when vanilla LateUpdate exited early (e.g. player unconscious/dying or HUD part hidden)
            if (monitor.canvas != null && !monitor.canvas.enabled)
                monitor.canvas.enabled = true;
            if (!monitor.panel.gameObject.activeSelf)
                monitor.panel.gameObject.SetActive(true);

            if (monitor.shown < 1f)
                monitor.shown = Math.Min(1f, monitor.shown + Math.Clamp(Time.unscaledDeltaTime, 0.008f, 0.05f) * 5.5f);

            float t = Math.Clamp(monitor.shown, 0f, 1f);
            float eased = UiTheme.EaseOut(t);

            float cardW = 380f;
            float cardH = (monitor.card != null && monitor.card.Height > 120f) ? monitor.card.Height : 590f;
            float margin = MedicalMonitor.Margin > 1f ? MedicalMonitor.Margin : 16f;
            float slide = MedicalMonitor.SlideIn > 0f ? MedicalMonitor.SlideIn : 24f;

            // Fit cleanly inside canvas height
            float scale = 1f;
            if (monitor.canvas != null)
            {
                var cRt = monitor.canvas.GetComponent<RectTransform>();
                if (cRt != null && cRt.rect.height > 200f)
                {
                    float maxH = cRt.rect.height - margin * 2f - 120f;
                    if (cardH > maxH && maxH > 200f)
                        scale = Math.Clamp(maxH / cardH, MedicalMonitor.LeastScale, 1f);
                }
            }

            monitor.panel.sizeDelta = new Vector2(cardW, cardH);
            monitor.panel.localScale = new Vector3(scale, scale, 1f);
            monitor.panel.anchoredPosition = new Vector2(margin - slide * (1f - eased), -margin);
            monitor.group.alpha = eased;

            if (monitor.card != null && monitor.Selected != null && monitor.Report != null)
                monitor.card.Tick(monitor.Selected, monitor.Report, Time.deltaTime, eased);
        }
        catch (Exception ex)
        {
            if (!_loggedLateError)
            {
                _loggedLateError = true;
                Plugin.LogSource?.LogError($"[SelfTriage] EnsureVisibleOnLateUpdate error: {ex}");
            }
        }
    }
}
