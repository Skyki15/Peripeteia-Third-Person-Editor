using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using BepInEx.Configuration;
using UnityEngine;

namespace ThirdPerson;

internal enum RowKind { Vector, Value, Switch, Choice, Key }

/// <summary>One line of the panel: a camera place (side, height, behind), a number, a switch, a choice or a key.</summary>
internal sealed class Row
{
    public string Id, Label, Help, Format = "0.###";
    public RowKind Kind;
    public float Step; // a number's change per pixel of drag
    public int Width => Kind == RowKind.Vector ? 3 : 1;
    public bool Numeric => Kind is RowKind.Vector or RowKind.Value;
}

/// <summary>
/// 1.3.0: the Third Person Editor (the user's wish, 2026-12-10: "an editor just like the Weapon HUD Editor, so people can
/// edit the third person positions comfortably in real time"). PageUp opens it; the camera moves as you edit.
///
/// Works like the Weapon HUD Editor:
///  - drag anywhere outside the panel: with the left button the picked camera moves in the plane of the screen (side and
///    height), with the right button closer/further (the wheel too); the middle button looks around (the camera turns as
///    the mouse would turn it, which the editor's blocked input otherwise stops). The cursor is put back where the drag
///    began every frame (endless drag), and the drag is scaled to a 1080p screen;
///  - with one of X/Y/Z picked, dragging up/down (or = / -) changes only that number;
///  - Shift = x10, Alt = x50, Ctrl = x0.1; click a picked X/Y/Z box again (or Enter) to type a number;
///  - switches, the facing choice and the swap key change with a click on their box (or Enter).
/// Picking the aiming camera holds the aim (H by hand). Opened in first person it goes to the closest third person and
/// back on closing. Changes are live and written to the .cfg file only on Save (Revert = back to the file).
/// </summary>
internal static class Editor
{
    public static bool Open { get; private set; }
    public static bool HoldAim;
    public static bool Crosshair = true;
    public static int TimeMode; // 0 normal, 1 slow, 2 stopped
    public static readonly string[] TimeNames = { "normal", "slow", "stopped" };
    public static bool TimeStopped => Open && TimeMode == 2;
    private static readonly float[] TimeScales = { 1f, 0.2f, 0f };
    private static float _timeWas = 1f;

    // The zoom when opened: first person (zoom 5) goes to the closest third person (4.5) while the editor is open.
    private static float _zoomWas;
    private static int _aimZoomWas;
    private static bool _zoomSet;

    public static readonly List<Row> Rows = new()
    {
        new Row
        {
            Id = "camera", Kind = RowKind.Vector, Label = "Camera",
            Help = "Where the camera sits when not aiming. X = to the side, toward the shoulder it's over (the game's own: 1 m), " +
                   "Y = height, Z = how far behind her. As the camera is at this zoom: the game's zoom keys (- and =) still take " +
                   "it closer or further in proportion. Walls still push it in."
        },
        new Row
        {
            Id = "aim", Kind = RowKind.Vector, Label = "Aiming camera",
            Help = "Where the camera sits while aiming (held aimed while this line is picked; H by hand). X = to the side, " +
                   "Y = height, Z = how far behind her. The zoom keys don't change it."
        },
        new Row
        {
            Id = "fov", Kind = RowKind.Value, Label = "Field of view", Format = "0.#", Step = 0.05f,
            Help = "How wide the view is in third person, in degrees. The game's own is your field of view setting; while " +
                   "aiming the view goes over to the gun's aiming view as usual."
        },
        new Row
        {
            Id = "other", Kind = RowKind.Switch, Label = "Other shoulder",
            Help = "Camera over her other shoulder. Leaning (Q/E) still puts it on the side you lean to."
        },
        new Row
        {
            Id = "swapkey", Kind = RowKind.Key, Label = "Swap shoulder key",
            Help = "A key that swaps shoulders while you play (turns Other shoulder on and off). Click the box, then press a " +
                   "key; Backspace = no key, Esc = keep the old one."
        },
        new Row
        {
            Id = "face", Kind = RowKind.Choice, Label = "Face the crosshair",
            Help = "Her whole body turns to face where the crosshair points. Always = also while walking (she walks sideways " +
                   "and backwards); Standing = only when she stands still; Off = the game's own (she only turns when she " +
                   "walks). Running with the sprint key, she faces the way she runs; holding it standing still, she keeps facing the crosshair."
        },
        new Row
        {
            Id = "turn", Kind = RowKind.Value, Label = "Turn speed", Format = "0", Step = 2f,
            Help = "How fast she turns to face the crosshair, in degrees per second."
        },
        new Row
        {
            Id = "sprint", Kind = RowKind.Switch, Label = "Sprint only forward",
            Help = "The sprint key only works while you move forward (also diagonally forward). Moving backwards or sideways " +
                   "she walks, facing the crosshair. Off = the game's own: she sprints any way, turned the way she runs."
        },
        new Row
        {
            Id = "head", Kind = RowKind.Switch, Label = "Head follows crosshair",
            Help = "Her head always turns toward where the crosshair points (as far as her neck goes). Off = the game's own: " +
                   "with the camera swung round in front of her, she looks into the camera."
        },
        new Row
        {
            Id = "blocked", Kind = RowKind.Switch, Label = "Blocked shot X",
            Help = "A red X where her shot would hit a wall or cover instead of what the crosshair is on (guns). The camera " +
                   "over her shoulder can see past cover that her gun is still behind."
        },
    };

    public static int Selected;
    public static int Component = -1; // -1: the whole line; 0..2: X, Y or Z

    // typing a number
    public static bool Typing => _editRow >= 0;
    public static int EditRow => _editRow;
    public static int EditComponent => _editComp;
    public static string EditText = "";
    private static int _editRow = -1, _editComp = -1;

    // waiting for the swap shoulder key
    public static bool Capturing { get; private set; }
    private static KeyCode[] _allKeys;

    // dragging
    public static bool Dragging => _dragButton >= 0;
    private static int _dragButton = -1;
    private static bool _warp, _toldClick;
    private static Point _anchor;
    private static Vector2 _lastMouse;

    // messages
    public static string FlashText = "";
    public static float FlashUntil;
    public static string ToastText = "";
    public static float ToastUntil;

    public static void Flash(string text)
    {
        FlashText = text;
        FlashUntil = Time.unscaledTime + 6f;
    }

    private static void Toast(string text)
    {
        if (!Plugin.ScreenMessages.Value) return;
        ToastText = text;
        ToastUntil = Time.unscaledTime + 4f;
        if (Util.Alive(Plugin.Painter)) Plugin.Painter.enabled = true;
    }

    // ------------------------------------------------------------------ saved or not

    private static ConfigEntryBase[] _entries;
    private static readonly Dictionary<ConfigEntryBase, object> Saved = new();

    /// <summary>The settings the editor sets.</summary>
    private static ConfigEntryBase[] Entries => _entries ??= new ConfigEntryBase[]
    {
        Plugin.Enabled, Plugin.Shoulder, Plugin.Height, Plugin.Distance, Plugin.AimShoulder, Plugin.AimHeight, Plugin.AimDistance,
        Plugin.Fov, Plugin.OtherShoulder, Plugin.SwapKey, Plugin.BodyFace, Plugin.TurnSpeed, Plugin.SprintForwardOnly, Plugin.HeadFollowsCrosshair,
        Plugin.BlockedShotMarker,
    };

    /// <summary>Notes the values as they are in the file (after loading, saving or going back to it).</summary>
    public static void Snapshot()
    {
        Saved.Clear();
        foreach (var e in Entries) Saved[e] = e.BoxedValue;
    }

    /// <summary>Something differs from the .cfg file.</summary>
    public static bool Dirty
    {
        get
        {
            if (Saved.Count == 0) return false;
            foreach (var e in Entries)
                if (Saved.TryGetValue(e, out var v) && !Same(e.BoxedValue, v)) return true;
            return false;
        }
    }

    private static bool Same(object a, object b) =>
        a is float fa && b is float fb ? Mathf.Abs(fa - fb) < 1e-4f : Equals(a, b);

    private static ConfigEntryBase[] EntriesOf(Row r) => r.Id switch
    {
        "camera" => new ConfigEntryBase[] { Plugin.Shoulder, Plugin.Height, Plugin.Distance },
        "aim" => new ConfigEntryBase[] { Plugin.AimShoulder, Plugin.AimHeight, Plugin.AimDistance },
        "fov" => new ConfigEntryBase[] { Plugin.Fov },
        "other" => new ConfigEntryBase[] { Plugin.OtherShoulder },
        "swapkey" => new ConfigEntryBase[] { Plugin.SwapKey },
        "face" => new ConfigEntryBase[] { Plugin.BodyFace },
        "turn" => new ConfigEntryBase[] { Plugin.TurnSpeed },
        "sprint" => new ConfigEntryBase[] { Plugin.SprintForwardOnly },
        "head" => new ConfigEntryBase[] { Plugin.HeadFollowsCrosshair },
        "blocked" => new ConfigEntryBase[] { Plugin.BlockedShotMarker },
        _ => Array.Empty<ConfigEntryBase>(),
    };

    /// <summary>The line isn't the game's own / the default (its name shows in amber).</summary>
    public static bool IsChanged(Row r)
    {
        foreach (var e in EntriesOf(r))
            if (!Same(e.BoxedValue, e.DefaultValue)) return true;
        return false;
    }

    // ------------------------------------------------------------------ open / close

    public static void Toggle()
    {
        if (Open) Close();
        else TryOpen();
    }

    private static void TryOpen()
    {
        var cp = CameraRig.Pivot;
        PlayerMovement pm = null;
        try { pm = Util.Alive(cp) ? cp.movementScript : null; } catch { }
        if (!Util.Alive(cp) || !Util.Alive(pm) || pm.onMainMenu)
        {
            Toast("Third Person Editor: start or load a game first.");
            return;
        }
        if (cp.photoMode || cp.convo || cp.CinematicCamera || cp.droneMode || cp.possessMode)
        {
            Toast("Third Person Editor: not now (photo mode, a conversation, a cutscene or a drone).");
            return;
        }
        if (Saved.Count == 0) Snapshot();
        _zoomWas = cp.ZoomLevel;
        _aimZoomWas = cp.AimZoomLevel;
        _zoomSet = false;
        if (cp.ZoomLevel > 4.75f)
        {
            cp.ZoomLevel = 4.5f; // first person: the closest third person
            _zoomSet = true;
        }
        _timeWas = Time.timeScale > 0f ? Time.timeScale : 1f;
        Selected = Mathf.Clamp(Selected, 0, Rows.Count - 1);
        Component = Math.Min(Component, Rows[Selected].Width - 1);
        HoldAim = Rows[Selected].Id == "aim";
        Open = true;
        Blocker.SetOpen(true);
        ApplyTime();
        if (Util.Alive(Plugin.Painter)) Plugin.Painter.enabled = true;
        Panel.OnOpen();
        Plugin.L.LogInfo($"Third Person Editor open: zoom {Util.Num(cp.ZoomLevel, "0.#")}{(_zoomSet ? " (from first person)" : "")}, " +
                         $"camera ({Util.Vec(CameraRig.HipShown(), "0.##")}), aiming ({Util.Vec(CameraRig.AimShown(), "0.##")}), " +
                         $"field of view {Util.Num(CameraRig.FovShown(), "0.#")}, mod {(Plugin.Enabled.Value ? "on" : "off")}.");
    }

    public static void Close()
    {
        if (!Open) return;
        CommitTyping();
        Capturing = false;
        EndDrag();
        Open = false;
        if (TimeMode != 0) Time.timeScale = _timeWas;
        Blocker.SetOpen(false);
        var cp = CameraRig.Pivot;
        if (Util.Alive(cp))
        {
            try
            {
                if (HoldAim && cp.stickyAim) cp.aiming = false; // the held aim let go
                cp.AimZoomLevel = _aimZoomWas;
                if (_zoomSet && Mathf.Abs(cp.ZoomLevel - 4.5f) < 0.01f) cp.ZoomLevel = _zoomWas; // back to first person
            }
            catch (Exception e) { Util.Warn("close", e); }
        }
        if (Dirty) Toast("Third Person Editor: the changes stay until you quit the game; Save in the editor keeps them.");
        else if (Util.Alive(Plugin.Painter)) Plugin.Painter.enabled = Time.unscaledTime < ToastUntil;
        Plugin.L.LogInfo($"Third Person Editor closed: camera ({Util.Vec(CameraRig.HipShown(), "0.##")}), aiming " +
                         $"({Util.Vec(CameraRig.AimShown(), "0.##")}), field of view {Util.Num(CameraRig.FovShown(), "0.#")}" +
                         $"{(Dirty ? ", not saved" : "")}.");
    }

    // ------------------------------------------------------------------ every frame while open

    public static void Update()
    {
        Blocker.Bypass = true;
        try { ReadInput(); }
        catch (Exception e) { Util.Warn("input", e); }
        finally { Blocker.Bypass = false; }
    }

    public static void LateTick()
    {
        if (!Util.Alive(Plugin.Painter)) return;
        // OnGUI only while there's something to show: the editor, a message, or the blocked-shot X (1.1.0).
        bool want = Open || Time.unscaledTime <= ToastUntil || BlockedShot.Visible;
        if (Plugin.Painter.enabled != want) Plugin.Painter.enabled = want;
    }

    private static void ReadInput()
    {
        var cp = CameraRig.Pivot;
        if (!Util.Alive(cp) || cp.photoMode || cp.convo || cp.CinematicCamera || cp.droneMode || cp.possessMode)
        {
            Close();
            Toast("Third Person Editor closed.");
            return;
        }

        if (Capturing)
        {
            CaptureKey();
            return;
        }
        if (Typing) TypeKeys();
        else if (Input.GetKeyDown(KeyCode.Escape))
        {
            Close();
            return;
        }
        else Keys();

        var m = Panel.MouseGui();
        bool overPanel = Panel.Contains(m);
        if (!Dragging)
        {
            if (Input.GetMouseButtonDown(0))
            {
                if (overPanel) Panel.Press(m);
                else BeginDrag(0);
            }
            else if (Input.GetMouseButtonDown(1) && !overPanel) BeginDrag(1);
            else if (Input.GetMouseButtonDown(2) && !overPanel) BeginDrag(2);
        }
        if (Dragging)
        {
            if (!Input.GetMouseButton(_dragButton)) EndDrag();
            else DragStep();
        }
        float wheel = Input.mouseScrollDelta.y;
        if (wheel != 0f && overPanel) Panel.Scroll(-Math.Sign(wheel));
        else if (wheel != 0f) Wheel(wheel);
    }

    private static bool Ctrl => Input.GetKey(KeyCode.LeftControl) || Input.GetKey(KeyCode.RightControl);
    private static bool Shift => Input.GetKey(KeyCode.LeftShift) || Input.GetKey(KeyCode.RightShift);
    private static bool Alt => Input.GetKey(KeyCode.LeftAlt) || Input.GetKey(KeyCode.RightAlt);

    /// <summary>The step multiplier: Shift x10, Alt x50, Ctrl x0.1.</summary>
    public static float Mult => (Shift ? 10f : 1f) * (Alt ? 50f : 1f) * (Ctrl ? 0.1f : 1f);

    private static void Keys()
    {
        if (Ctrl && Input.GetKeyDown(KeyCode.S)) { Save(); return; }
        if (Input.GetKeyDown(KeyCode.UpArrow)) Select(Selected - 1, -1);
        if (Input.GetKeyDown(KeyCode.DownArrow)) Select(Selected + 1, -1);
        if (Input.GetKeyDown(KeyCode.LeftArrow)) Component = Math.Max(-1, Component - 1);
        if (Input.GetKeyDown(KeyCode.RightArrow)) Component = Math.Min(Rows[Selected].Width - 1, Component + 1);
        if (Input.GetKeyDown(KeyCode.Return) || Input.GetKeyDown(KeyCode.KeypadEnter))
        {
            if (Rows[Selected].Numeric) BeginTyping(Selected, Component);
            else Activate(Rows[Selected]);
        }
        if (!Ctrl && Input.GetKeyDown(KeyCode.H)) SetHoldAim(!HoldAim);
        if (!Ctrl && Input.GetKeyDown(KeyCode.T)) CycleTime();
        if (!Ctrl && Input.GetKeyDown(KeyCode.C)) Crosshair = !Crosshair;
        if (!Ctrl && Input.GetKeyDown(KeyCode.M)) ToggleMod();
        if (!Ctrl && (Input.GetKeyDown(KeyCode.R) || Input.GetKeyDown(KeyCode.Delete))) ResetRow();
        int nudge = 0;
        if (Input.GetKeyDown(KeyCode.KeypadPlus) || Input.GetKeyDown(KeyCode.Equals)) nudge = 1;
        if (Input.GetKeyDown(KeyCode.KeypadMinus) || Input.GetKeyDown(KeyCode.Minus)) nudge = -1;
        if (nudge != 0) Nudge(nudge);
    }

    public static void Select(int row, int component)
    {
        CommitTyping();
        Selected = (row % Rows.Count + Rows.Count) % Rows.Count;
        Component = Math.Min(component, Rows[Selected].Width - 1);
        // The line chooses the aim: the aiming camera is shown aimed, the camera at the hip.
        var r = Rows[Selected];
        if (r.Id == "aim") SetHoldAim(true);
        else if (r.Id == "camera") SetHoldAim(false);
        Panel.Reveal(Selected);
    }

    public static void SetHoldAim(bool on)
    {
        if (HoldAim == on) return;
        HoldAim = on;
        if (on) return;
        try
        {
            var cp = CameraRig.Pivot;
            if (Util.Alive(cp) && cp.stickyAim) cp.aiming = false; // (not sticky: the game lets go by itself)
        }
        catch { }
    }

    public static void CycleTime()
    {
        TimeMode = (TimeMode + 1) % TimeScales.Length;
        ApplyTime();
    }

    private static void ApplyTime()
    {
        if (!Open) return;
        Time.timeScale = TimeMode == 0 ? _timeWas : TimeScales[TimeMode];
    }

    public static void ToggleMod()
    {
        Plugin.Enabled.Value = !Plugin.Enabled.Value;
        Flash(Plugin.Enabled.Value
            ? "Mod on: your camera, body and head settings."
            : "Mod off: the game's own third person, to compare (M = back on).");
    }

    // ------------------------------------------------------------------ dragging

    [StructLayout(LayoutKind.Sequential)]
    private struct Point { public int X, Y; }

    [DllImport("user32.dll")] private static extern bool GetCursorPos(out Point p);
    [DllImport("user32.dll")] private static extern bool SetCursorPos(int x, int y);

    private static void BeginDrag(int button)
    {
        CommitTyping();
        _dragButton = button;
        _toldClick = false;
        _lastMouse = Input.mousePosition;
        try { _warp = GetCursorPos(out _anchor); }
        catch { _warp = false; }
    }

    private static void EndDrag() => _dragButton = -1;

    /// <summary>The mouse's move since last frame (pixels; y down), the cursor put back at the drag's start.</summary>
    private static Vector2 CursorDelta()
    {
        if (_warp)
        {
            try
            {
                if (GetCursorPos(out var p))
                {
                    var d = new Vector2(p.X - _anchor.X, p.Y - _anchor.Y);
                    if (d != Vector2.zero) SetCursorPos(_anchor.X, _anchor.Y);
                    return d;
                }
            }
            catch { _warp = false; }
        }
        Vector2 mp = Input.mousePosition;
        var dd = new Vector2(mp.x - _lastMouse.x, -(mp.y - _lastMouse.y));
        _lastMouse = mp;
        return dd;
    }

    private static void DragStep()
    {
        var d = CursorDelta();
        if (d == Vector2.zero) return;
        d *= 1080f / Mathf.Max(480f, Screen.height); // the same feel on any screen
        if (_dragButton == 2) Look(d);
        else Change(Rows[Selected], _dragButton, d, Mult);
    }

    private const float MoveStep = 0.002f; // metres per pixel
    private const float LookStep = 0.15f;  // degrees per pixel

    /// <summary>The middle button turns the camera, the way the mouse does in play (it's blocked while the editor is open).</summary>
    private static void Look(Vector2 d)
    {
        var cp = CameraRig.Pivot;
        if (!Util.Alive(cp)) return;
        cp.yaw += d.x * LookStep;
        cp.pitch = Mathf.Clamp(cp.pitch + d.y * LookStep, -85f, 85f);
    }

    private static void Change(Row row, int button, Vector2 d, float mult)
    {
        switch (row.Kind)
        {
            case RowKind.Vector:
            {
                var v = GetVector(row);
                if (Component >= 0) v[Component] += -d.y * MoveStep * mult;      // up = more
                else if (button == 0)
                {
                    v.x += d.x * MoveStep * mult * CameraRig.SideSign;           // the camera goes the way you drag
                    v.y += -d.y * MoveStep * mult;
                }
                else v.z += d.y * MoveStep * mult;                               // up = closer, down = further
                SetVector(row, v);
                return;
            }
            case RowKind.Value:
                SetValue(row, GetValue(row) - d.y * row.Step * mult);
                return;
            default:
                if (_toldClick) return;
                _toldClick = true;
                Flash($"{row.Label}: click its box (or Enter) to change it.");
                return;
        }
    }

    /// <summary>The wheel outside the panel: the picked camera closer (up) or further (down); a number up or down.</summary>
    private static void Wheel(float wheel)
    {
        var row = Rows[Selected];
        if (row.Kind == RowKind.Vector)
        {
            var v = GetVector(row);
            v.z = Mathf.Max(0f, v.z - wheel * 0.05f * Mult);
            SetVector(row, v);
        }
        else if (row.Kind == RowKind.Value) SetValue(row, GetValue(row) + Math.Sign(wheel) * 10f * row.Step * Mult);
    }

    private static void Nudge(int sign)
    {
        var row = Rows[Selected];
        if (row.Kind == RowKind.Vector && Component < 0)
        {
            Flash("Pick X, Y or Z first (click it, or Left/Right).");
            return;
        }
        if (!row.Numeric)
        {
            Activate(row);
            return;
        }
        // 10 pixels' worth per press.
        Change(row, 0, new Vector2(0f, -10f * sign), Mult);
    }

    // ------------------------------------------------------------------ values

    public static Vector3 GetVector(Row r) => r.Id == "aim" ? CameraRig.AimShown() : CameraRig.HipShown();

    public static Vector3 OwnVector(Row r) => r.Id == "aim" ? CameraRig.AimOwn() : CameraRig.HipOwn();

    private static void SetVector(Row r, Vector3 v)
    {
        if (r.Id == "aim") CameraRig.SetAimShown(v);
        else CameraRig.SetHipShown(v);
        Changed();
    }

    public static float GetValue(Row r) => r.Id == "fov" ? CameraRig.FovShown() : Plugin.TurnSpeed.Value;

    private static void SetValue(Row r, float v)
    {
        if (r.Id == "fov") CameraRig.SetFovShown(v);
        else Plugin.TurnSpeed.Value = v; // (the setting keeps it within its range)
        Changed();
    }

    /// <summary>What a switch, choice or key line shows.</summary>
    public static string Text(Row r) => r.Id switch
    {
        "other" => Plugin.OtherShoulder.Value ? "on" : "off",
        "head" => Plugin.HeadFollowsCrosshair.Value ? "on" : "off",
        "sprint" => Plugin.SprintForwardOnly.Value ? "on" : "off",
        "blocked" => Plugin.BlockedShotMarker.Value ? "on" : "off",
        "face" => Plugin.BodyFace.Value.ToString(),
        "swapkey" => Capturing ? "press a key..." : KeyName(Plugin.SwapKey.Value),
        _ => "",
    };

    public static bool SwitchOn(Row r) => r.Id switch
    {
        "other" => Plugin.OtherShoulder.Value,
        "head" => Plugin.HeadFollowsCrosshair.Value,
        "sprint" => Plugin.SprintForwardOnly.Value,
        "blocked" => Plugin.BlockedShotMarker.Value,
        "face" => Plugin.BodyFace.Value != FaceMode.Off,
        "swapkey" => Plugin.SwapKey.Value != KeyCode.None,
        _ => false,
    };

    public static string KeyName(KeyCode k) => k == KeyCode.None ? "(none)" : k.ToString();

    /// <summary>A switch, choice or key line's default, as its box would show it.</summary>
    public static string DefaultText(Row r) => r.Id switch
    {
        "other" => (bool)Plugin.OtherShoulder.DefaultValue ? "on" : "off",
        "head" => (bool)Plugin.HeadFollowsCrosshair.DefaultValue ? "on" : "off",
        "sprint" => (bool)Plugin.SprintForwardOnly.DefaultValue ? "on" : "off",
        "blocked" => (bool)Plugin.BlockedShotMarker.DefaultValue ? "on" : "off",
        "face" => Plugin.BodyFace.DefaultValue.ToString(),
        "swapkey" => KeyName((KeyCode)Plugin.SwapKey.DefaultValue),
        _ => "",
    };

    /// <summary>A click on a switch, choice or key line's box.</summary>
    public static void Activate(Row r)
    {
        switch (r.Id)
        {
            case "other":
                Plugin.OtherShoulder.Value = !Plugin.OtherShoulder.Value;
                break;
            case "head":
                Plugin.HeadFollowsCrosshair.Value = !Plugin.HeadFollowsCrosshair.Value;
                break;
            case "sprint":
                Plugin.SprintForwardOnly.Value = !Plugin.SprintForwardOnly.Value;
                break;
            case "blocked":
                Plugin.BlockedShotMarker.Value = !Plugin.BlockedShotMarker.Value;
                break;
            case "face":
                Plugin.BodyFace.Value = (FaceMode)(((int)Plugin.BodyFace.Value + 1) % 3);
                break;
            case "swapkey":
                Capturing = true;
                Flash("Press the key for swapping shoulders (Backspace = no key, Esc = keep the old one).");
                return;
            default:
                return;
        }
        Changed();
    }

    /// <summary>Waiting for the swap shoulder key (the editor's other keys wait meanwhile).</summary>
    private static void CaptureKey()
    {
        if (Input.GetKeyDown(KeyCode.Escape))
        {
            Capturing = false;
            Flash($"Swap shoulder key kept: {KeyName(Plugin.SwapKey.Value)}.");
            return;
        }
        if (Input.GetKeyDown(KeyCode.Backspace) || Input.GetKeyDown(KeyCode.Delete))
        {
            Capturing = false;
            Plugin.SwapKey.Value = KeyCode.None;
            Changed();
            Flash("No swap shoulder key.");
            return;
        }
        _allKeys ??= (KeyCode[])Enum.GetValues(typeof(KeyCode));
        foreach (var k in _allKeys)
        {
            if (k == KeyCode.None || k == KeyCode.Mouse0 || k == KeyCode.Mouse1 || !Input.GetKeyDown(k)) continue;
            if (k == Plugin.EditorKey.Value)
            {
                Flash($"{k} opens and closes this editor: press another key.");
                return;
            }
            Capturing = false;
            Plugin.SwapKey.Value = k;
            Changed();
            Flash($"Swap shoulder key: {k}.");
            return;
        }
    }

    /// <summary>An edit: the mod is switched on if it was off (or the edit wouldn't show).</summary>
    private static void Changed()
    {
        if (Plugin.Enabled.Value) return;
        Plugin.Enabled.Value = true;
        Flash("The mod was off, so it's on now (M switches it off, to compare with the game's own).");
    }

    // ------------------------------------------------------------------ typing

    public static void BeginTyping(int row, int comp)
    {
        if (row < 0 || row >= Rows.Count || !Rows[row].Numeric) return;
        var r = Rows[row];
        _editRow = row;
        _editComp = r.Kind == RowKind.Value ? 0 : comp;
        if (r.Kind == RowKind.Value) EditText = Util.Num(GetValue(r), "0.###");
        else if (comp >= 0) EditText = Util.Num(GetVector(r)[comp], "0.###");
        else EditText = Util.Vec(GetVector(r), "0.###");
    }

    private static void TypeKeys()
    {
        foreach (char c in Input.inputString ?? "")
        {
            if (c == '\b')
            {
                if (EditText.Length > 0) EditText = EditText.Substring(0, EditText.Length - 1);
            }
            else if (c == '\n' || c == '\r')
            {
                CommitTyping();
                return;
            }
            else if (!char.IsControl(c) && EditText.Length < 60) EditText += c;
        }
        if (Input.GetKeyDown(KeyCode.Escape)) _editRow = -1; // typed value dropped
    }

    public static void CommitTyping()
    {
        int row = _editRow, comp = _editComp;
        _editRow = -1;
        if (row < 0 || row >= Rows.Count) return;
        var r = Rows[row];
        if (r.Kind == RowKind.Value)
        {
            if (Util.TryNum(EditText, out float f)) SetValue(r, f);
            else Flash($"\"{EditText}\" isn't a number.");
            return;
        }
        var v = GetVector(r);
        if (comp >= 0)
        {
            if (!Util.TryNum(EditText, out float f))
            {
                Flash($"\"{EditText}\" isn't a number.");
                return;
            }
            v[comp] = f;
        }
        else if (!Util.TryVec(EditText, out v))
        {
            Flash($"\"{EditText}\" isn't three numbers (side, height, behind).");
            return;
        }
        SetVector(r, v);
    }

    // ------------------------------------------------------------------ buttons

    public static void ResetRow()
    {
        var r = Rows[Selected];
        foreach (var e in EntriesOf(r)) e.BoxedValue = e.DefaultValue;
        Changed();
        Flash($"{r.Label}: back to {(r.Numeric ? "the game's own" : "the default")}.");
    }

    public static void ResetAll()
    {
        foreach (var e in Entries) e.BoxedValue = e.DefaultValue;
        Flash("Everything back to the game's own camera and this mod's defaults (Save to keep it that way).");
    }

    public static void Revert()
    {
        CommitTyping();
        try
        {
            Plugin.Cfg.Reload();
            Snapshot();
            Flash("Back to the saved settings.");
        }
        catch (Exception e) { Flash($"Couldn't read the settings file: {e.Message}"); }
    }

    public static void Save()
    {
        CommitTyping();
        try
        {
            Plugin.Cfg.Save();
            Snapshot();
            Flash($"Saved to BepInEx\\config\\{Path.GetFileName(Plugin.Cfg.ConfigFilePath)}");
            Plugin.L.LogInfo($"Saved: camera ({Util.Vec(CameraRig.HipShown(), "0.##")}) at zoom {Util.Num(CameraRig.Zoom, "0.#")}, " +
                             $"aiming ({Util.Vec(CameraRig.AimShown(), "0.##")}), field of view {Util.Num(CameraRig.FovShown(), "0.#")}.");
        }
        catch (Exception e) { Flash($"Couldn't save: {e.Message}"); }
    }
}
