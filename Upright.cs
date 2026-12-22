using System;
using System.Collections.Generic;
using UnityEngine;

namespace ThirdPerson;

/// <summary>
/// Stands her upright again in third person after she lets go of a ledge (the user's screenshots, 2026-12-10: she stood
/// tipped over by the floor grate).
///
/// The game turns her whole body (PlayerMovement's own transform) toward PlayerMovement.lookRotation. That's level
/// everywhere except while she holds on to a ledge (LedgeGrab, PlayerMovement.Update): there it's
/// LookRotation(ledge point - her middle + 0.5 m up), eased at deltaTime * 5. The ledge comes from detectLedge, which
/// looks 0.3-0.6 m above her middle and 0.4-0.67 m ahead, so that turn tips her 50-70 degrees back (log: 50-53). That's
/// the game's hanging pose, its hang animation is made for it. Afterwards the game levels her only by
/// Lerp(rotation, lookRotation, deltaTime * currentSpeed), so standing still she stayed tipped.
///
/// 1.4.2: when she's let go, any tilt is eased out at Speed degrees per second, her heading kept.
/// 1.4.3 kept her level while she hangs too; the user found that hang odd, so 1.4.4 leaves the game's lean on while she
/// hangs again (user: looks about right). The tilt that still stayed (user's pictures by the grate, 1.4.2 and 1.4.4 on,
/// never in the log) wasn't her own but her body mesh's under her: Body turned 'UpperMesh' round the world's up while she
/// was still tipped back after a hang, and nothing ever took that out again; 1.4.5 fixes it in Body. A tilt that lasts
/// LongFor seconds in third person, hers or her body mesh's under her (from how it was first seen), is logged with what
/// she holds on to (the game's own PlayerMovement.holdingTo) and what's under her, or with why it isn't straightened.
/// Third person only; not in photo mode, conversations, cinematic shots, drone or possess modes, or when she's dead.
/// </summary>
internal static class Upright
{
    private const float Speed = 180f;   // degrees per second: a 25 degree tilt is gone in about 0.15 s
    private const int MaxLogs = 3;      // straightened tilts logged
    private const float LongTilt = 10f; // degrees: a tilt this big that lasts...
    private const float LongFor = 2f;   // ...this many seconds is logged, up to MaxLongLogs times
    private const int MaxLongLogs = 5;

    private static float _ledgeAt = -100f; // when she last held a ledge (Time.time)
    private static bool _tilted;           // straightening a tilt now (each one logged once, up to MaxLogs)
    private static int _logs, _longLogs;
    private static float _tiltSince = -1f; // since when she's been tilted LongTilt or more (Time.time; -1: she isn't)
    private static bool _longLogged;       // this long tilt has been logged
    private static bool _watchHanging;     // whether she hung when Watch last looked (a hang and what follows are logged apart)
    private static IntPtr _meshPtr;        // her body mesh (PlayerMovement.upperBody) as first seen...
    private static Quaternion _meshRest;   // ...and its local rotation then

    public static void After(PlayerMovement pm)
    {
        var ik = pm.IK;
        bool hanging = pm.LedgeGrab || (Util.Alive(ik) && ik.Shimmy);
        if (hanging) _ledgeAt = Time.time;
        var t = pm.transform;
        float tilt = Vector3.Angle(t.up, Vector3.up);
        string off = Off(pm, out bool seen);
        Watch(pm, t, tilt, MeshTilt(pm, t), seen, hanging, off);
        if (off != null) return;
        if (hanging)
        {
            _tilted = false; // 1.4.4: the game's own hanging lean
            return;
        }

        if (tilt < 0.01f)
        {
            _tilted = false;
            return;
        }
        if (!Level(t, out var level)) return;
        t.rotation = Quaternion.RotateTowards(t.rotation, level, Speed * Time.deltaTime);

        if (tilt < 3f || _tilted) return;
        _tilted = true;
        if (_logs >= MaxLogs) return;
        _logs++;
        float since = Time.time - _ledgeAt;
        Plugin.L.LogInfo($"Upright: she was tilted {Util.Num(tilt, "0")} degrees " +
                         (since < 3f ? $"({Util.Num(since, "0.0")} s after holding a ledge)" : "(no ledge grab just before)") +
                         $", standing her up again{(_logs == MaxLogs ? " (not logged again)" : "")}.");
    }

    /// <summary>Why her tilt is left as it is this frame (null: it isn't). seen: she's shown in third person.</summary>
    private static string Off(PlayerMovement pm, out bool seen)
    {
        seen = false;
        if (!Plugin.Enabled.Value) return "mod switched off";
        if (pm.onMainMenu) return "main menu";
        var cp = pm.camPivot;
        if (!Util.Alive(cp)) return "no camera";
        if (cp.isInFirstPerson) return "first person";
        var hp = pm.playerHP;
        if (!Util.Alive(hp) || hp.dead) return "dead";
        seen = true;
        if (pm.inConvertation || cp.convo) return "in a conversation";
        if (cp.photoMode) return "photo mode";
        if (cp.CinematicCamera) return "cinematic camera";
        if (cp.droneMode) return "drone mode";
        if (cp.possessMode) return "possess mode";
        return null;
    }

    /// <summary>How far her body mesh (PlayerMovement.upperBody, when part of her) leans under her, from how it was first seen.</summary>
    private static float MeshTilt(PlayerMovement pm, Transform root)
    {
        var m = pm.upperBody;
        if (!Util.Alive(m) || m.Pointer == root.Pointer || !Util.IsUnder(m, root)) return 0f;
        var local = m.localRotation;
        if (m.Pointer != _meshPtr)
        {
            _meshPtr = m.Pointer;
            _meshRest = local;
            return 0f;
        }
        return Vector3.Angle(local * Quaternion.Inverse(_meshRest) * Vector3.up, Vector3.up);
    }

    /// <summary>Logs a tilt that has lasted LongFor seconds in third person: the ledge she holds, or why it stays.</summary>
    private static void Watch(PlayerMovement pm, Transform t, float tilt, float mesh, bool seen, bool hanging, string off)
    {
        if (hanging != _watchHanging)
        {
            _watchHanging = hanging;
            _tiltSince = -1f;
            _longLogged = false;
        }
        float most = Math.Max(tilt, mesh);
        if (!seen || most < LongTilt)
        {
            _tiltSince = -1f;
            _longLogged = false;
            return;
        }
        if (_tiltSince < 0f) _tiltSince = Time.time;
        if (_longLogged || _longLogs >= MaxLongLogs || Time.time - _tiltSince < LongFor) return;
        _longLogged = true;
        _longLogs++;
        string what;
        try
        {
            what = hanging ? DescribeHang(pm, t)
                 : mesh >= LongTilt ? $"her body '{pm.upperBody.name}' leaning {Util.Num(mesh, "0")} degrees under her (she herself {Util.Num(tilt, "0")}): something turned it"
                 : off != null ? $"not holding a ledge, left as it is ({off})"
                 : "not holding a ledge; it's straightened every frame, but something keeps tipping her";
        }
        catch (Exception e) { what = $"(look-up failed: {e.GetType().Name})"; }
        Plugin.L.LogInfo($"Upright: she has been tilted {Util.Num(most, "0")} degrees for {Util.Num(LongFor, "0")} s, {what}." +
                         (_longLogs == MaxLongLogs ? " (not logged again)" : ""));
    }

    /// <summary>Her rotation without pitch or roll, the way she faces kept (face down or up: the way her head points).</summary>
    private static bool Level(Transform t, out Quaternion level)
    {
        level = Quaternion.identity;
        var f = t.forward;
        if (Mathf.Abs(f.y) > 0.99f) f = f.y < 0f ? t.up : -t.up;
        f.y = 0f;
        if (f.sqrMagnitude < 1e-6f) return false;
        level = Quaternion.LookRotation(f.normalized, Vector3.up);
        return true;
    }

    /// <summary>Where the ledge is and what it's on (the game's own holdingTo), what's under her, and the game's lean.</summary>
    private static string DescribeHang(PlayerMovement pm, Transform t)
    {
        var pos = t.position;
        var ledge = pm.ledgePoint;
        var d = ledge - pos;
        float ahead = new Vector2(d.x, d.z).magnitude;

        var on = new List<string>();
        var held = pm.holdingTo;
        if (Util.Alive(held)) on.Add(Name(held, t));
        else
        {
            var cols = Physics.OverlapSphere(ledge, 0.05f, ~0, QueryTriggerInteraction.Collide);
            for (int i = 0; cols is not null && i < cols.Length && on.Count < 3; i++)
                if (Util.Alive(cols[i])) on.Add(Name(cols[i], t));
        }

        var cc = pm.attachedCC;
        float feet = Util.Alive(cc) ? cc.height * 0.5f - cc.center.y : 1f; // her middle to the soles
        string ground = "no ground under her within 10 m";
        float groundAt = float.MaxValue;
        if (Physics.Raycast(pos, Vector3.down, out var hit, 10f, pm.jumpLayers.value, QueryTriggerInteraction.Ignore))
        {
            groundAt = hit.distance;
            ground = $"feet {Util.Num(hit.distance - feet, "0.00")} m off the ground ({Name(hit.collider, t)})";
        }
        // Anything solid nearer under her that the game doesn't count as ground (not on its jump layers).
        var under = Physics.RaycastAll(pos, Vector3.down, 10f, ~0, QueryTriggerInteraction.Ignore);
        Collider nearest = null;
        float nearestAt = groundAt - 0.05f;
        for (int i = 0; under is not null && i < under.Length; i++)
        {
            var c = under[i].collider;
            if (!Util.Alive(c) || Util.IsUnder(c.transform, t) || under[i].distance >= nearestAt) continue;
            nearest = c;
            nearestAt = under[i].distance;
        }
        if (nearest is not null)
            ground += $", but {Name(nearest, t)} is {Util.Num(nearestAt - feet, "0.00")} m under her feet";

        var aim = d + Vector3.up * 0.5f; // the game's own turn toward it
        float tip = Mathf.Atan2(aim.y, new Vector2(aim.x, aim.z).magnitude) * Mathf.Rad2Deg;
        return $"holding on to a ledge {Util.Num(d.y, "+0.00;-0.00")} m above her middle, {Util.Num(ahead, "0.00")} m ahead, " +
               $"on {(on.Count > 0 ? string.Join(", ", on) : "nothing found there")}; {ground}; the game leans her " +
               $"{Util.Num(Mathf.Abs(tip), "0")} degrees {(tip >= 0f ? "back" : "forward")} toward it";
    }

    private static string Name(Collider c, Transform her)
    {
        var parent = c.transform.parent;
        return $"'{c.name}'{(Util.Alive(parent) ? $" under '{parent.name}'" : "")} " +
               $"({(c.isTrigger ? "trigger" : "solid")}, layer {LayerMask.LayerToName(c.gameObject.layer)}" +
               $"{(Util.IsUnder(c.transform, her) ? ", part of her" : "")})";
    }
}
