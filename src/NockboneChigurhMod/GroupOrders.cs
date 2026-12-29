using System;
using Nockbone.Medical;
using Nockbone.Ragdoll;
using Nockbone.UI;
using UnityEngine;
using UnityEngine.InputSystem;

namespace NockboneChigurhMod;

/// <summary>
/// Allows giving any OrderMenu command to a whole group of Pips at once!
/// - Hold Shift while issuing an order -> applies to all living Pips within 18m.
/// - Press F8 to cycle mode: Single (default) -> Group (18m) -> All Pips on map.
/// Works in both Singleplayer and Multiplayer (uses PipOrders.Send).
/// </summary>
public static class GroupOrders
{
    // 0 = Single, 1 = Group (18m), 2 = All on map
    public static int Mode = 0;
    private const float GroupRadius = 18f;
    private static bool _f8WasDown;
    private static bool _sendingGroup;

    public static void UpdateHotkey(OrderMenu menu)
    {
        try
        {
            var kb = Keyboard.current;
            if (kb == null) return;
            bool down = kb.f8Key.isPressed;
            if (down && !_f8WasDown)
            {
                Mode = (Mode + 1) % 3;
                string msg = Mode switch
                {
                    1 => "Приказы: ГРУППЕ (в радиусе 18 м)",
                    2 => "Приказы: ВСЕМ ПИПАМ НА КАРТЕ",
                    _ => "Приказы: ОДНОМУ ПИПУ (обычно)"
                };
                menu?.Hint(msg);
                Plugin.LogSource?.LogInfo($"[GroupOrders] Mode -> {Mode} ({msg})");
            }
            _f8WasDown = down;
        }
        catch { }
    }

    public static void OnOrderGiven(OrderMenu menu, PipOrder order, Vector3 point, MedicalBody target)
    {
        if (_sendingGroup || menu == null || order == PipOrder.None) return;

        bool shiftHeld = false;
        try
        {
            var kb = Keyboard.current;
            if (kb != null) shiftHeld = kb.leftShiftKey.isPressed || kb.rightShiftKey.isPressed;
        }
        catch { }

        int effectiveMode = shiftHeld && Mode == 0 ? 1 : Mode;
        if (effectiveMode == 0) return;

        var primary = menu.Directed;
        var all = MedicalBody.all;
        if (all == null || all.Count == 0) return;

        Vector3 center = primary != null
            ? primary.transform.position
            : (Camera.main != null ? Camera.main.transform.position : Vector3.zero);

        _sendingGroup = true;
        int sent = 0;
        try
        {
            for (int i = 0; i < all.Count; i++)
            {
                var mb = all[i];
                if (mb == null || mb == primary || mb == target) continue;
                if (!OrderMenu.Orderable(mb)) continue;

                if (effectiveMode == 1)
                {
                    if (Vector3.Distance(mb.transform.position, center) > GroupRadius)
                        continue;
                }

                PipOrders.Send(mb, order, point, target);
                sent++;
            }

            if (sent > 0)
            {
                int total = sent + (primary != null ? 1 : 0);
                menu.Hint($"Приказ отдан группе ({total} чел.)");
                Plugin.LogSource?.LogInfo($"[GroupOrders] Sent {order} to {total} Pips (mode={effectiveMode})");
            }
        }
        catch (Exception ex)
        {
            Plugin.LogSource?.LogWarning($"[GroupOrders] Error: {ex.Message}");
        }
        finally
        {
            _sendingGroup = false;
        }
    }
}
