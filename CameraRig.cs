using System;
using System.Globalization;
using UnityEngine;

namespace ThirdPerson;

/// <summary>
/// How the game places the third-person camera (CameraPivot.Update):
///  - first or third person: ZoomLevel runs 1 to 5 in steps of 0.5 (the zoom keys = and -); 5 is first person, 4.5 the
///    closest third person, 1 the farthest. Aiming with AimZoomLevel 1 is first person too (aim zoomed in);
///  - shoulder: CameraPivot.switchPercent slides between -1 and +1 (15 per second) toward the side RightShoulder says
///    (the lean keys; holding Fluid Lean adds the mouse); the camera's origin is moved transform.right * switchPercent,
///    i.e. up to 1 m sideways, cut short by walls (a 0.2 m sphere cast);
///  - offset: from there, the camera's rotation * Lerp(outPosition / ZoomLevel, aimPosition, aimPercent), again cut short
///    by walls (0.15 m sphere cast); aimPosition is not divided by the zoom;
///  - the camera eases to that spot (CameraPivot.toPos, with unscaledDeltaTime, so also with the game stopped); field of
///    view: Lerp(HipFov, the weapon's aiming FOV, aimPercent);
///  - running lag: the origin is also moved by LerpedMovementDirectionModifier, which eases (Slerp, unscaledDeltaTime * 0.5)
///    toward MovementDirectionModifier while she moves faster than 0.1 m/s and toward 0 when she stands. That one sums up
///    -velocity * 0.2 every update, kept within 0.5 m and never reset, velocity up and down included: so the camera trails
///    up to 0.5 m behind her while she runs, and after she has dropped down it also rises while she runs.
/// So this changes the game's own numbers right before its update: outPosition and aimPosition (from the values the game
/// started with), and HipFov for the update only (put back right after, so the game's options never see it). The game
/// then places the camera itself: wall collision, smoothing, zoom keys, shoulder switching and the crosshair's aim all
/// stay its own.
///
/// Shoulder: the game's own sideways shift is switchPercent * 1 m. ShoulderOffset adds switchPercent * offset on top; the
/// other shoulder adds -2 * switchPercent * 1 m (mirroring the whole shift), eased in and out, and only while she isn't
/// leaning, so leaning still puts the camera on the side she leans to. The sideways part of outPosition is scaled by
/// ZoomLevel because the game divides outPosition by it.
///
/// 1.3.0: the editor shows and sets these as metres from her (side, height, behind) as the camera is now: the Shown/Set
/// pairs below convert between them and the settings, and the editor holds the aim here while it shows the aiming camera.
/// </summary>
internal static class CameraRig
{
    private static IntPtr _cp;
    private static Vector3 _out = new(0f, 2f, -10f), _aim = new(0f, 0.65f, -2.5f); // the game's own offsets (this camera)
    private static bool _applied;
    private static float _mirror;      // 0..1, how far over the other shoulder (eases)
    private static float _sign = 1f;   // -1 over the other shoulder, 1 over the game's
    private static float _fovWas, _fovSet = float.NaN;
    private static bool _stickyWas, _stickySet;
    private static bool _lagLogged;

    /// <summary>The game's camera (the last one that updated).</summary>
    public static CameraPivot Pivot { get; private set; }

    public static void Before(CameraPivot cp)
    {
        if (!Util.Alive(cp)) return;
        if (cp.Pointer != _cp) Capture(cp);
        if (Editor.Open) HoldForEditor(cp);

        var key = Plugin.SwapKey.Value;
        if (key != KeyCode.None && Input.GetKeyDown(key))
        {
            Plugin.OtherShoulder.Value = !Plugin.OtherShoulder.Value;
            if (!Editor.Dirty) // kept for the next game (unsaved editor changes wait for Save)
            {
                Plugin.Cfg.Save();
                Editor.Snapshot();
            }
            Plugin.L.LogInfo($"Shoulder swapped ({(Plugin.OtherShoulder.Value ? "other shoulder" : "the game's shoulder")}).");
        }

        if (!Plugin.Enabled.Value)
        {
            if (_applied)
            {
                cp.outPosition = _out;
                cp.aimPosition = _aim;
                _applied = false;
            }
            _mirror = 0f;
            _sign = 1f;
            return;
        }

        // Shoulder (last frame's switchPercent: the game moves it at most a quarter of the way in a frame).
        float s = cp.switchPercent;
        bool leaning = cp.fluidLean;
        try
        {
            var lean = cp.leanBind;
            if (lean is not null && Mathf.Abs(lean.getValue()) > 0.2f) leaning = true;
        }
        catch { }
        float target = Plugin.OtherShoulder.Value && !leaning ? 1f : 0f;
        _mirror = Mathf.MoveTowards(_mirror, target, Time.unscaledDeltaTime * 8f);
        float sign = 1f - 2f * Mathf.SmoothStep(0f, 1f, _mirror);
        _sign = sign;

        float zoom = Mathf.Max(0.1f, cp.ZoomLevel);
        float side = s * (sign * (1f + Plugin.Shoulder.Value) - 1f);       // sideways metres on top of the game's own
        float aimSide = s * (sign * (1f + Plugin.AimShoulder.Value) - 1f);
        cp.outPosition = new Vector3(_out.x + side * zoom, _out.y + Plugin.Height.Value, _out.z * Plugin.Distance.Value);
        cp.aimPosition = new Vector3(_aim.x + aimSide, _aim.y + Plugin.AimHeight.Value, _aim.z * Plugin.AimDistance.Value);
        _applied = true;

        // 1.0.0: no running lag, the camera stays where it's set (user's video, 2026-12-10: it rose while she ran round).
        // The game adds this one to the origin before it eases it again later in the update, so 0 here = no lag this frame.
        cp.LerpedMovementDirectionModifier = Vector3.zero;

        // Field of view, for this update only.
        float fov = Plugin.Fov.Value;
        if (Mathf.Abs(fov) > 0.01f && !cp.isInFirstPerson)
        {
            _fovWas = cp.HipFov;
            cp.HipFov = Mathf.Clamp(_fovWas + fov, 20f, 150f);
            _fovSet = cp.HipFov;
        }
        else _fovSet = float.NaN;
    }

    public static void After(CameraPivot cp)
    {
        if (!Util.Alive(cp)) return;
        if (_stickySet)
        {
            _stickySet = false;
            cp.stickyAim = _stickyWas;
        }
        if (!float.IsNaN(_fovSet))
        {
            if (Mathf.Abs(cp.HipFov - _fovSet) < 1e-4f) cp.HipFov = _fovWas; // the game's own value back
            _fovSet = float.NaN;
        }
        if (Plugin.Enabled.Value && Plugin.HeadFollowsCrosshair.Value) AimHead(cp);
        if (Plugin.Enabled.Value && !_lagLogged) NoteLag(cp);
    }

    /// <summary>Logs once how far the game's running lag would move the camera now (Before keeps it at 0).</summary>
    private static void NoteLag(CameraPivot cp)
    {
        var lag = cp.MovementDirectionModifier;                                    // where the game's lag heads
        bool moving = cp.LerpedMovementDirectionModifier.sqrMagnitude > 1e-12f;   // the game eased toward it this update
        if (!moving || lag.magnitude < 0.25f) return;
        _lagLogged = true;
        Plugin.L.LogInfo($"Camera: kept where it's set while she runs (the game would move it {Util.Num(lag.magnitude, "0.00")} m, " +
                         $"{Util.Num(lag.y, "0.00")} m of that upward).");
    }

    /// <summary>
    /// While the editor is open (its input blocks the game's keys): aiming stays third person (AimZoomLevel 0, the zoomed
    /// aim is first person), and while the editor shows the aiming camera the aim is held without faking the aim key - for
    /// this update the camera is in "sticky aim" (aiming only changes on a fresh press of the aim key, which reads "not
    /// pressed") and already aiming; the player's own sticky setting comes back right after (After). With the game stopped
    /// the aim doesn't rise by itself (it moves with game time), so it's put where the editor holds it.
    /// The same way as the Weapon HUD Editor holds it.
    /// </summary>
    private static void HoldForEditor(CameraPivot cp)
    {
        cp.AimZoomLevel = 0;
        if (Editor.HoldAim)
        {
            _stickyWas = cp.stickyAim;
            _stickySet = true;
            cp.stickyAim = true;
            cp.aiming = true;
        }
        if (Editor.TimeStopped) cp.aimPercent = Editor.HoldAim ? 1f : 0f;
    }

    /// <summary>
    /// Her head's look-at target (IKControl.lookObj; IKControl.OnAnimatorIK looks at its position, with the head turning
    /// up to 90 degrees from her body): the game puts it at the camera (CameraPivot.IKLookat = the camera's local
    /// position) and swings it round to the front (IKLookatPivot turned 179 degrees) only while the camera looks within
    /// 90 degrees of the way she faces - beyond that she looks into the camera. Here it goes on the crosshair's line
    /// instead, every frame (after the game's update, before the animation), so she always looks where you aim. Not in
    /// first person, photo mode, conversations or cinematic shots, where the game's own target is wanted.
    /// </summary>
    private static void AimHead(CameraPivot cp)
    {
        if (cp.isInFirstPerson || cp.photoMode || cp.convo || cp.CinematicCamera) return;
        var cam = cp.AttachedCam;
        if (!Util.Alive(cam)) return;
        var pm = cp.movementScript;
        var ik = Util.Alive(pm) ? pm.IK : null;
        var target = Util.Alive(ik) && Util.Alive(ik.lookObj) ? ik.lookObj : cp.IKLookat;
        if (!Util.Alive(target)) return;
        var view = cam.transform;
        target.position = view.position + view.forward * 30f;
        if (_describedHead) return;
        _describedHead = true;
        bool same = Util.Alive(cp.IKLookat) && target.Pointer == cp.IKLookat.Pointer;
        Plugin.L.LogInfo($"Head: looking along the crosshair (look target '{target.name}'{(same ? ", the camera's own" : "")}).");
    }

    private static bool _describedHead;

    /// <summary>The game's own offsets for this camera (a new one comes with each level), logged once.</summary>
    private static void Capture(CameraPivot cp)
    {
        _cp = cp.Pointer;
        Pivot = cp;
        _out = cp.outPosition;
        _aim = cp.aimPosition;
        _applied = false;
        _mirror = Plugin.OtherShoulder.Value ? 1f : 0f;
        Plugin.L.LogInfo($"Third-person camera (the game's own): offset {V(_out)}, aiming {V(_aim)}, zoom {cp.ZoomLevel:F1} (5 = first person, 4.5 = closest third person, 1 = farthest), " +
                         $"field of view {cp.HipFov:F0}, shoulder {cp.switchPercent:F2} ({(cp.RightShoulder ? "right" : "left")}).");
    }

    // ------------------------------------------------------------------ the editor's numbers (1.3.0)
    // Metres from her, in the camera's own frame: x = to the side (toward the shoulder it's over), y = up, z = behind her.
    // Not aiming they're as the camera is at the zoom level now (the game divides outPosition by it), the side excepted
    // (the game's 1 m shoulder shift isn't zoomed, nor is ShoulderOffset).

    /// <summary>The zoom level now (1 = farthest, 4.5 = closest third person).</summary>
    public static float Zoom => Util.Alive(Pivot) ? Mathf.Max(0.1f, Pivot.ZoomLevel) : 4.5f;

    /// <summary>Which way "toward her shoulder" is on the screen: 1 = right, -1 = left (the camera over her left shoulder).</summary>
    public static float SideSign
    {
        get
        {
            float s = Util.Alive(Pivot) ? Pivot.switchPercent : 1f;
            return s * _sign < -0.05f ? -1f : 1f;
        }
    }

    public static Vector3 HipOwn() => new(1f, _out.y / Zoom, -_out.z / Zoom);

    public static Vector3 HipShown()
    {
        float z = Zoom;
        return new Vector3(1f + Plugin.Shoulder.Value, (_out.y + Plugin.Height.Value) / z, -_out.z * Plugin.Distance.Value / z);
    }

    public static void SetHipShown(Vector3 v)
    {
        float z = Zoom;
        Plugin.Shoulder.Value = v.x - 1f;
        Plugin.Height.Value = v.y * z - _out.y;
        if (Mathf.Abs(_out.z) > 1e-4f) Plugin.Distance.Value = Mathf.Max(0f, v.z) * z / -_out.z;
    }

    public static Vector3 AimOwn() => new(1f, _aim.y, -_aim.z);

    public static Vector3 AimShown() =>
        new(1f + Plugin.AimShoulder.Value, _aim.y + Plugin.AimHeight.Value, -_aim.z * Plugin.AimDistance.Value);

    public static void SetAimShown(Vector3 v)
    {
        Plugin.AimShoulder.Value = v.x - 1f;
        Plugin.AimHeight.Value = v.y - _aim.y;
        if (Mathf.Abs(_aim.z) > 1e-4f) Plugin.AimDistance.Value = Mathf.Max(0f, v.z) / -_aim.z;
    }

    /// <summary>The game's field of view (its option; the editor is never open during the camera's update).</summary>
    public static float FovOwn() => Util.Alive(Pivot) ? Pivot.HipFov : 60f;

    public static float FovShown() => FovOwn() + Plugin.Fov.Value;

    public static void SetFovShown(float v) => Plugin.Fov.Value = v - FovOwn();

    /// <summary>How far the camera is aimed now (0 at the hip, 1 aimed).</summary>
    public static float AimPercent => Util.Alive(Pivot) ? Mathf.Clamp01(Pivot.aimPercent) : 0f;

    private static string V(Vector3 v) => string.Create(CultureInfo.InvariantCulture, $"({v.x:F2}, {v.y:F2}, {v.z:F2})");
}
