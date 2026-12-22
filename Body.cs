using System;
using UnityEngine;

namespace ThirdPerson;

/// <summary>
/// Her body's facing. The game (PlayerMovement.Update) turns her (its own transform) toward
/// PlayerMovement.lookRotation: LookRotation(MoveDirection) while she moves, and her current facing when she doesn't, so
/// standing still she never turns however far the camera goes round her; only her upper body twists toward the view
/// (IKControl BackRotation/BackTwist). Sprinting, she faces the way she runs. It never sets PlayerMovement.upperBody's
/// rotation (only reads it, for her weapons' upperPivot).
///
/// Here, after the game's update, she's turned toward the camera's heading at TurnSpeed (Always: also while walking;
/// Standing: only while she stands still). Walking turned away from where she goes, the walk animation's direction
/// ("Horizontal"/"Vertical") is set to the way she actually moves in her own frame, keeping the game's length, so her
/// legs step sideways and backwards. Left to the game: first person, running with the sprint key (1.4.0: in third person
/// only forward or diagonally forward, see Sprint), ledge grabs, conversations,
/// photo/cinematic/drone/possess modes, and whenever something holds her movement (menus, the slide and dodge mods).
/// </summary>
internal static class Body
{
    private static bool _described;

    public static void After(PlayerMovement pm)
    {
        var mode = Plugin.BodyFace.Value;
        if (!Plugin.Enabled.Value || mode == FaceMode.Off || pm.onMainMenu) return;
        var cp = pm.camPivot;
        if (!Util.Alive(cp) || cp.isInFirstPerson || cp.photoMode || cp.CinematicCamera || cp.convo || cp.droneMode || cp.possessMode) return;
        if (pm.LedgeGrab || pm.inConvertation || pm.noMovement || !pm.canMove) return;
        var hp = pm.playerHP;
        if (!Util.Alive(hp) || hp.dead) return;
        var cam = cp.AttachedCam;
        if (!Util.Alive(cam)) return;

        var cc = pm.attachedCC;
        var v = Util.Alive(cc) ? cc.velocity : Vector3.zero;
        v.y = 0f;
        bool moving = v.sqrMagnitude > 0.04f; // faster than 0.2 m/s
        // 1.3.1: the game's IsSprinting is only the sprint key held (and not aiming, ledge grabbing or held still), also
        // standing still, so with Shift held she stopped facing the crosshair (the user's video, 2026-12-10). Only
        // actually running is left to the game now (she faces the way she runs).
        if (pm.IsSprinting && moving) return;
        if (mode == FaceMode.Standing && moving) return;

        var f = cam.transform.forward;
        f.y = 0f;
        if (f.sqrMagnitude < 1e-4f) return;
        float yaw = Mathf.Atan2(f.x, f.z) * Mathf.Rad2Deg;
        float step = Math.Max(0f, Plugin.TurnSpeed.Value) * Time.deltaTime;

        var root = pm.transform;
        Turn(root, yaw, step);
        // 1.4.5: her upper/lower body is only turned on its own when it isn't part of her. Here it's 'UpperMesh', under
        // her, which turns with her anyway. Turned again round the world's up while she was still tipped back after a
        // ledge grab, it took on a tilt of its own that nothing ever took out (the game never sets its rotation), so she
        // stood tipped over by the grate (the user's screenshots, 2026-12-10).
        var upper = pm.upperBody;
        if (Util.Alive(upper) && !Util.IsUnder(upper, root)) Turn(upper, yaw, step);
        var lower = pm.lowerBody;
        if (Util.Alive(lower) && !Util.IsUnder(lower, root) && (!Util.Alive(upper) || lower.Pointer != upper.Pointer)) Turn(lower, yaw, step);

        if (!_described)
        {
            _described = true;
            Plugin.L.LogInfo($"Body: turning '{root.name}', upper body '{Name(upper)}'{(Util.Alive(upper) && Util.IsUnder(upper, root) ? " (part of it, turns with it)" : "")}, " +
                             $"lower body '{Name(lower)}'{(Util.Alive(lower) && Util.IsUnder(lower, root) ? " (part of it, turns with it)" : "")}.");
        }

        if (moving && mode == FaceMode.Always) Strafe(pm, root, v);
    }

    /// <summary>Turns a transform's heading toward <paramref name="yaw"/> (degrees) by at most <paramref name="step"/>.</summary>
    private static void Turn(Transform t, float yaw, float step)
    {
        var e = t.eulerAngles;
        float y = Mathf.MoveTowardsAngle(e.y, yaw, step);
        if (Mathf.Abs(Mathf.DeltaAngle(e.y, y)) < 1e-3f) return;
        t.rotation = Quaternion.Euler(e.x, y, e.z);
    }

    /// <summary>The walk animation's direction, in her own frame, at the length the game gave it.</summary>
    private static void Strafe(PlayerMovement pm, Transform root, Vector3 v)
    {
        var anims = pm.attachedAnimator;
        if (anims == null) return;
        var local = root.InverseTransformDirection(v.normalized);
        for (int i = 0; i < anims.Length; i++)
        {
            var a = anims[i];
            if (!Util.Alive(a) || !a.isActiveAndEnabled) continue;
            float h = a.GetFloat("Horizontal"), z = a.GetFloat("Vertical");
            float m = Mathf.Sqrt(h * h + z * z);
            if (m < 0.01f) continue;
            a.SetFloat("Horizontal", local.x * m);
            a.SetFloat("Vertical", local.z * m);
        }
    }

    private static string Name(Transform t) => Util.Alive(t) ? t.name : "-";
}
