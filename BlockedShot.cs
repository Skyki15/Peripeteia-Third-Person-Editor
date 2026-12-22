using System;
using UnityEngine;

namespace ThirdPerson;

/// <summary>
/// 1.1.0 (user's wish, 2026-12-10, like the red X of over-the-shoulder shooters): a red X on screen where her shot would
/// hit something before it gets to what the crosshair is on.
///
/// How the game shoots (read from the disassembly): PlayerShootScript.Update moves the gun (Shoot.gunUpdate), casts a ray
/// from the camera through the crosshair against PlayerShootScript.ignoreLayers, at most 30 m long, keeps its end in
/// Shoot.shootDirection (a point, not a direction), then fires (PlayerShootScript.fire -> Shoot.Fire). Shoot.Fire starts
/// her shot at the muzzle pulled back along the gun's forward by the back-to-muzzle length (Shoot.back, the gun's back
/// end) and sends it toward that point plus the spread: insideUnitSphere x tan(recoilAmount + moddedConeRadius +
/// playerConeRadius degrees) x the muzzle's distance to the point (shotgun pellets add ConeRarius on top; a laser pointer
/// sends it straight to its own targetPoint, a sniping shot straight to the point). Shoot.shotData takes the first thing
/// one Physics.Raycast against the same layers hits. Only Shoot.ADS (aiming in first person; CameraPivot clears it in
/// third person) starts it at the camera. So in third person, aiming or not, whatever lies between the gun's back end
/// and the crosshair's point takes the shot: the camera over her shoulder sees past cover the gun is still behind.
///
/// 1.1.1 (user's video, 2026-12-10: leaning out past a wall edge, the X went away but the shot still hit the edge):
///  - worked out right after PlayerShootScript.Update, from the gun as the shot that update fired saw it. 1.1.0 looked
///    after the camera's update instead; in a lean Gunplay Overhaul turns the gun with her body after the game's logic
///    and gives it back at the start of her movement update, so by the order the scripts ran in, the X could look from
///    another place than the bullet (the gun's two places are some 0.2 m apart at a full lean);
///  - the spread counts near her: rays round its edge, up to RimReach (half way at most), since further out it only
///    scatters round what the crosshair is on (the floor in front of it, its sides), which isn't cover;
///  - the first shots, and any the X got wrong, are logged against it (where the bullet went, how far apart they were).
/// </summary>
internal static class BlockedShot
{
    private enum State { Off, Clear, Blocked }

    private const float Near = 0.3f;     // a hit this close to the crosshair's point is what the crosshair is on (m)
    private const float Hold = 0.1f;     // the X stays this long after the way clears (no flicker along edges)
    private const int Rim = 8;           // rays round the edge of the spread
    private const float RimReach = 3f;   // the spread's edge counts this far from the gun at most (m)
    private const int ShotLogs = 10;     // shots compared with the X in the log, a session (the first 3, then misses)

    private static Vector3 _point;       // where the shot would hit instead
    private static float _until;         // the X shows until then (unscaled time)
    private static Camera _cam;
    private static Texture2D _tex;
    private static GUIStyle _style;
    private static bool _logged;

    // The last check, for the shot log.
    private static IntPtr _gun;          // the gun it looked along (zero: none)
    private static Vector3 _from;
    private static int _shots, _shotLogs;

    /// <summary>The X is on screen (the painter has to run).</summary>
    public static bool Visible => Time.unscaledTime < _until;

    /// <summary>
    /// PlayerShootScript.Update postfix: the game has just moved the gun, set the crosshair's point and fired, if she
    /// fired, so the X looks along the line her next bullet takes, whatever runs before or after.
    /// </summary>
    public static void AfterShooter(PlayerShootScript ps)
    {
        switch (Check(ps, out var point, out var cam))
        {
            case State.Blocked:
                _point = point;
                _cam = cam;
                _until = Time.unscaledTime + Hold;
                break;
            case State.Off:
                _until = 0f;
                _gun = IntPtr.Zero;
                break;
        }
    }

    private static State Check(PlayerShootScript ps, out Vector3 point, out Camera cam)
    {
        point = default;
        cam = null;
        if (!Plugin.Enabled.Value || !Plugin.BlockedShotMarker.Value || !Util.Alive(ps)) return State.Off;
        var cp = ps.cameraScript;
        if (!Util.Alive(cp)) return State.Off;
        if (cp.isInFirstPerson || cp.photoMode || cp.convo || cp.CinematicCamera || cp.droneMode || cp.possessMode) return State.Off;
        if (cp.freeMouse && !Editor.Open) return State.Off; // a menu, the inventory... (the game frees the cursor then)
        var gun = ps.AttachedGun;
        if (!Util.Alive(gun) || !gun.gameObject.activeInHierarchy) return State.Off;
        if (Util.Alive(gun.melee) || gun.reloading || cp.sprintLower > 0.1f) return State.Off; // a melee weapon / can't shoot now
        var cross = ps.Crosshair;
        if (Util.Alive(cross) && !cross.gameObject.activeInHierarchy) return State.Off;         // the game hides its crosshair
        cam = ps.attachedCam;
        if (!Util.Alive(cam) || !Line(gun, out var from, out var to)) return State.Off;
        _gun = gun.Pointer;
        _from = from;
        if (gun.ADS) return State.Clear; // (aimed in first person: the shot starts at the camera)

        Vector3 d = to - from;
        float dist = d.magnitude;
        if (dist < 0.05f) return State.Clear;
        var dir = d / dist;
        int layers = ps.ignoreLayers; // (the game's name; it's the layers shots hit)

        // The middle of the spread: straight at the crosshair's point.
        if (Physics.Raycast(new Ray(from, dir), out var hit, dist, layers) && Short(hit, to, dist))
        {
            point = hit.point;
            if (!_logged) Log(hit.collider, hit.distance, dist, false);
            return State.Blocked;
        }

        // Its edge, near her: the shot goes anywhere within the spread round that line.
        float spread = dist < 1f ? 0f : Spread(gun, to, out _); // (under 1 m: right in front of her, the middle says it all)
        if (spread < 1e-4f) return State.Clear;
        float reach = Math.Min(RimReach, dist * 0.5f);
        var side = Vector3.Cross(dir, Vector3.up);
        if (side.sqrMagnitude < 1e-6f) side = Vector3.Cross(dir, Vector3.right);
        side.Normalize();
        var up = Vector3.Cross(side, dir);
        float best = float.MaxValue;
        Collider what = null;
        for (int i = 0; i < Rim; i++)
        {
            float a = i * (2f * MathF.PI / Rim);
            var e = d + (side * MathF.Cos(a) + up * MathF.Sin(a)) * spread;
            if (!Physics.Raycast(new Ray(from, e.normalized), out var h, reach, layers)) continue;
            if (h.distance >= best || Someone(h.collider)) continue;
            best = h.distance;
            point = h.point;
            what = h.collider;
        }
        if (best == float.MaxValue) return State.Clear;
        if (!_logged) Log(what, best, dist, true);
        return State.Blocked;
    }

    /// <summary>Where the game starts her shot and where it sends it (before the spread), from the gun as it is now.</summary>
    private static bool Line(Shoot gun, out Vector3 from, out Vector3 to)
    {
        from = to = default;
        Transform muzzle = gun.muzzle, back = gun.back;
        if (!Util.Alive(muzzle) || !Util.Alive(back)) return false;
        var m = muzzle.position;
        from = m - gun.transform.forward * (back.position - m).magnitude;
        to = gun.shootDirection;                     // the crosshair's point
        var laser = gun.currentLaserPointer;
        if (Util.Alive(laser)) to = laser.targetPoint;
        return true;
    }

    /// <summary>The spread's radius at the crosshair's point (m), as Shoot.Fire works it out; 0 where it goes straight.</summary>
    private static float Spread(Shoot gun, Vector3 to, out float deg)
    {
        deg = 0f;
        if (Util.Alive(gun.currentLaserPointer) || gun.sniping) return 0f;
        float a = gun.recoilAmount + gun.moddedConeRadius + gun.playerConeRadius;
        if (gun.ShotNumber > 1) a += gun.ConeRarius; // shotgun pellets round the shot's line
        if (!(a > 0f)) return 0f;
        deg = Math.Min(a, 45f);
        var muzzle = gun.muzzle;
        return Util.Alive(muzzle) ? MathF.Tan(deg * Mathf.Deg2Rad) * (to - muzzle.position).magnitude : 0f;
    }

    /// <summary>The hit is short of the crosshair's point (not what the crosshair is on), and not someone in the way.</summary>
    private static bool Short(RaycastHit hit, Vector3 to, float dist) =>
        (hit.point - to).magnitude >= Math.Max(Near, dist * 0.02f) && !Someone(hit.collider);

    /// <summary>A body part: someone in the way takes the shot.</summary>
    private static bool Someone(Collider c) => Util.Alive(c) && Util.Alive(c.GetComponent<HitBox>());

    private static void Log(Collider c, float at, float dist, bool edge)
    {
        _logged = true;
        Plugin.L.LogInfo($"Blocked shot X: her shot would hit {Name(c)} {Util.Num(at, "0.0")} m from her gun, " +
                         $"{Util.Num(dist - at, "0.0")} m before the crosshair's point" +
                         (edge ? " (at the edge of the gun's spread)" : "") + " (shown once a session).");
    }

    private static string Name(Collider c) => Util.Alive(c) ? $"'{c.name}' (layer {c.gameObject.layer})" : "something";

    // ------------------------------------------------------------------ the shot log (Shoot.Fire)

    /// <summary>Shoot.Fire prefix: her gun's ray before the call (a shot that goes off sets a new one).</summary>
    public static Ray BeforeFire(Shoot shoot)
    {
        if (_shotLogs >= ShotLogs || _gun == IntPtr.Zero || shoot.Pointer != _gun) return default;
        return shoot.direction;
    }

    /// <summary>Shoot.Fire postfix: where her bullet went, against the X she saw (the last check, a frame ago).</summary>
    public static void AfterFire(Shoot shoot, LayerMask layers, Ray before)
    {
        if (_shotLogs >= ShotLogs || _gun == IntPtr.Zero || shoot.Pointer != _gun || shoot.ADS) return;
        var ray = shoot.direction;
        if (ray.origin == before.origin && ray.direction == before.direction) return; // no shot went off
        _shots++;
        bool shown = Visible;
        if (!Line(shoot, out var from, out var to)) return;
        float dist = (to - ray.origin).magnitude;
        string went = "reached the crosshair's point";
        bool cover = false;
        int mask = layers;
        if (Physics.Raycast(ray, out var hit, shoot.EffectiveRange, mask))
        {
            if (Short(hit, to, dist))
            {
                cover = true;
                went = $"hit {Name(hit.collider)} {Util.Num(hit.distance, "0.0")} m from her gun, " +
                       $"{Util.Num(dist - hit.distance, "0.0")} m before the crosshair's point";
            }
            else if (Someone(hit.collider)) went = $"hit someone ({Name(hit.collider)})";
        }
        else went = "hit nothing";
        bool right = shown == cover;
        if (right && _shots > 3) return;
        _shotLogs++;
        Spread(shoot, to, out float deg);
        Plugin.L.LogInfo($"Blocked shot X, shot {_shots}: the X was {(shown ? "on" : "off")}; the bullet {went}" +
                         (right ? "" : " - the X got this one wrong") +
                         $". It left {Util.Num((ray.origin - _from).magnitude * 100f, "0.0")} cm from where the X looked from, " +
                         $"{Util.Num(Vector3.Angle(ray.direction, to - from), "0.00")} deg off the line to the crosshair's point " +
                         $"(spread up to {Util.Num(deg, "0.00")} deg).");
    }

    // ------------------------------------------------------------------ painting (OnGUI, Repaint)

    public static void Paint()
    {
        if (!Visible || !Util.Alive(_cam)) return;
        var v = _cam.WorldToViewportPoint(_point);
        if (v.z <= 0.01f) return;
        if (_style == null || !Util.Alive(_tex))
        {
            _tex = MakeX(64);
            _style = Styles.Plain(_tex);
        }
        float size = MathF.Round(30f * Math.Clamp(Screen.height / 1080f, 0.75f, 3f));
        float x = v.x * Screen.width, y = (1f - v.y) * Screen.height;
        GUI.Label(new Rect(MathF.Round(x - size / 2f), MathF.Round(y - size / 2f), size, size), "", _style);
    }

    /// <summary>A red X with a dark rim and smooth edges, painted once (GUI.DrawTexture is broken in this build).</summary>
    private static Texture2D MakeX(int n)
    {
        var t = new Texture2D(n, n, TextureFormat.RGBA32, false);
        t.hideFlags = HideFlags.HideAndDontSave;
        t.wrapMode = TextureWrapMode.Clamp;
        t.filterMode = FilterMode.Bilinear;
        float c = (n - 1) / 2f, arm = n * 0.34f, red = n * 0.07f, rim = red + n * 0.05f;
        for (int y = 0; y < n; y++)
            for (int x = 0; x < n; x++)
            {
                float px = x - c, py = y - c;
                float d = MathF.Min(Stroke(px, py, 1f, arm), Stroke(px, py, -1f, arm));
                float inRed = Math.Clamp(red + 0.5f - d, 0f, 1f);  // 1 inside, 0 outside, a pixel of blend
                float inRim = Math.Clamp(rim + 0.5f - d, 0f, 1f);
                float a = inRed + (1f - inRed) * 0.85f * inRim;
                t.SetPixel(x, y, new Color(1f * inRed, 0.16f * inRed, 0.12f * inRed, a));
            }
        t.Apply();
        return t;
    }

    /// <summary>Distance from (px, py) to the diagonal stroke along (1, s), arm long each way from the middle.</summary>
    private static float Stroke(float px, float py, float s, float arm)
    {
        const float r = 0.70710678f;
        float along = (px + s * py) * r, across = (s * px - py) * r;
        float over = MathF.Max(0f, MathF.Abs(along) - arm);
        return MathF.Sqrt(across * across + over * over);
    }
}
