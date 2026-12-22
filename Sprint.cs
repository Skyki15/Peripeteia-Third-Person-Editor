using System;
using UnityEngine;

namespace ThirdPerson;

/// <summary>
/// 1.4.0: in third person the sprint key only works while she moves forward (straight or diagonally: the move-forward
/// key held). The game (PlayerMovement.Update) sets IsSprinting from the sprint key whatever the direction (held:
/// Keybind.down; toggle mode: flips on Keybind.justNowDown) before it reads the movement keys, and turns her the way she
/// runs, so sprinting backwards or sideways she ran facing away from the crosshair, and her head and the dual-wield
/// pistol arm twisted round toward it (the user's videos, 2026-12-10; the user's idea: "you can only sprint forward").
///
/// Here, at the start of the game's update, the move-forward axis (PlayerMovement.verticalBind, + = forward; the game
/// moves her along camRot * forward * it) is read; when it isn't forward, the sprint key reads as not pressed for the
/// rest of the frame (Keybind.down / justNowDown prefixes, only for PlayerMovement.sprintBind), so she walks at her normal
/// speed, facing the crosshair. In toggle mode a sprint that is on is switched off (press the key again, moving forward).
/// Not in first person, photo mode, conversations, cinematic shots, drone or possess modes.
/// </summary>
internal static class Sprint
{
    private static IntPtr _bind; // the sprint key (PlayerMovement.sprintBind)
    private static bool _hold;   // this frame: the sprint key reads as not pressed
    private static bool _logged;

    /// <summary>PlayerMovement.Update prefix: decides for this frame.</summary>
    public static void Before(PlayerMovement pm)
    {
        _hold = false;
        var bind = pm.sprintBind;
        _bind = bind is null ? IntPtr.Zero : bind.Pointer;
        if (_bind == IntPtr.Zero || !Plugin.Enabled.Value || !Plugin.SprintForwardOnly.Value || pm.onMainMenu) return;
        var cp = pm.camPivot;
        if (!Util.Alive(cp) || cp.isInFirstPerson || cp.photoMode || cp.CinematicCamera || cp.convo || cp.droneMode || cp.possessMode) return;
        var vertical = pm.verticalBind;
        if (vertical is null) return;
        float forward = vertical.getValue();
        if (forward > 0.1f) return; // moving forward, also diagonally: sprint as usual

        // Once, the first time the key is really pressed (read before it's held back) while she moves backwards or
        // sideways: what was held back, for the log.
        if (!_logged)
        {
            float side = pm.horizontalBind?.getValue() ?? 0f;
            if ((forward < -0.1f || Mathf.Abs(side) > 0.1f) && bind.down())
            {
                _logged = true;
                Plugin.L.LogInfo($"Sprint: only forward in third person - the sprint key is held back while she moves " +
                                 $"{(forward < -0.1f ? "backwards" : "sideways")} (forward {Util.Num(forward, "0.00")}, " +
                                 $"side {Util.Num(side, "0.00")}; logged once).");
            }
        }

        _hold = true;
        if (pm.sprintToggle && pm.IsSprinting) pm.IsSprinting = false; // toggle mode: the sprint stops
    }

    /// <summary>Whether this key is the sprint key and reads as not pressed this frame.</summary>
    public static bool Holds(Keybind bind) => _hold && bind is not null && bind.Pointer == _bind;
}
