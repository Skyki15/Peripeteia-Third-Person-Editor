using System;
using System.Collections.Generic;
using UnityEngine;

namespace ThirdPerson;

/// <summary>
/// The editor's panel on the left of the screen, drawn like the Weapon HUD Editor's. This game build was stripped of most
/// of Unity's IMGUI (layouts, text fields, DrawTexture, click handling), so GUI is only used to PAINT, in the Repaint
/// event, with labels on coloured backgrounds; clicks are hit-tested in Update against what was painted last frame.
///
/// Top: whether the mod is on, the zoom, and switches for holding the aim, the game's speed, a crosshair and the mod.
/// Then one line per setting (the camera places with X/Y/Z boxes in red/green/blue). Below: what the picked line is,
/// the game's own value, the buttons, and how to drag.
/// </summary>
internal static class Panel
{
    private const float W = 500f, X0 = 16f, Y0 = 56f, Pad = 10f, TitleH = 28f, LineH = 25f, LabelW = 150f, FieldW = 100f;
    private const float InfoH = 74f, HelpH = 62f;

    private static Rect _panel;
    private static Vector2 _mouse;
    private static int _top, _maxTop, _visible = 1;

    private struct Click { public Rect R; public Action Do; }
    private struct Field { public Rect R; public int Row, Comp; }

    private static readonly List<Click> Clicks = new();
    private static readonly List<Field> Fields = new();

    public static float Scale() =>
        Mathf.Clamp(Screen.height / 1080f, 0.75f, 3f) * Mathf.Clamp(Plugin.UiScale.Value, 0.5f, 2.5f);

    public static Vector2 MouseGui()
    {
        float s = Scale();
        var m = Input.mousePosition;
        return new Vector2(m.x / s, (Screen.height - m.y) / s);
    }

    public static bool Contains(Vector2 m) => _panel.Contains(m);

    public static void OnOpen() => _top = Mathf.Clamp(_top, 0, _maxTop);

    public static void Scroll(int lines) => _top = Mathf.Clamp(_top + lines, 0, _maxTop);

    /// <summary>Scrolls so the given line is in view.</summary>
    public static void Reveal(int row)
    {
        if (row < _top) _top = row;
        else if (row >= _top + _visible) _top = row - _visible + 1;
        _top = Mathf.Clamp(_top, 0, Math.Max(0, Editor.Rows.Count - _visible));
    }

    // ------------------------------------------------------------------ clicks (Update)

    public static void Press(Vector2 m)
    {
        foreach (var f in Fields)
        {
            if (!f.R.Contains(m)) continue;
            var r = Editor.Rows[f.Row];
            if (!r.Numeric)
            {
                Editor.Select(f.Row, -1);
                Editor.Activate(r); // switches, the choice and the key change with one click
            }
            else if (f.Row == Editor.Selected && f.Comp == Editor.Component && !Editor.Typing) Editor.BeginTyping(f.Row, f.Comp);
            else Editor.Select(f.Row, f.Comp);
            return;
        }
        Editor.CommitTyping();
        for (int i = Clicks.Count - 1; i >= 0; i--)
        {
            if (!Clicks[i].R.Contains(m)) continue;
            try { Clicks[i].Do(); }
            catch (Exception e) { Util.Warn("click", e); }
            return;
        }
    }

    // ------------------------------------------------------------------ painting (OnGUI, Repaint only)

    public static void Paint()
    {
        var ev = Event.current;
        if (ev == null || ev.type != EventType.Repaint) return;
        try
        {
            Styles.Ensure();
            BlockedShot.Paint(); // 1.1.0, in screen pixels
            if (Editor.Open && Editor.Crosshair) DrawCrosshair();
            float s = Scale();
            var prev = GUI.matrix;
            GUI.matrix = Matrix4x4.TRS(Vector3.zero, Quaternion.identity, new Vector3(s, s, 1f));
            _mouse = MouseGui();
            Clicks.Clear();
            Fields.Clear();
            if (Editor.Open) Draw(s);
            else _panel = Rect.zero;
            if (!Editor.Open && Time.unscaledTime < Editor.ToastUntil)
            {
                float w = 600f;
                GUI.Label(new Rect((Screen.width / s - w) / 2f, 40f, w, 34f), Editor.ToastText, Styles.Toast);
            }
            GUI.matrix = prev;
        }
        catch (Exception e) { Util.Warn("paint", e); }
    }

    /// <summary>Thin lines through the middle of the screen (where the crosshair is), to frame her against.</summary>
    private static void DrawCrosshair()
    {
        float cx = Mathf.Round(Screen.width / 2f), cy = Mathf.Round(Screen.height / 2f);
        GUI.Label(new Rect(0f, cy, Screen.width, 1f), "", Styles.Line);
        GUI.Label(new Rect(cx, 0f, 1f, Screen.height), "", Styles.Line);
        GUI.Label(new Rect(cx - 2f, cy - 2f, 5f, 5f), "", Styles.Dot);
    }

    private static void Draw(float s)
    {
        var rows = Editor.Rows;
        float screenH = Screen.height / s;
        float fixedH = TitleH + 46f + 32f + InfoH + 34f + 22f + HelpH + Pad * 3f;
        _visible = Mathf.Max(3, Mathf.Min(rows.Count, Mathf.FloorToInt((screenH - Y0 - 16f - fixedH) / LineH)));
        _maxTop = Math.Max(0, rows.Count - _visible);
        _top = Mathf.Clamp(_top, 0, _maxTop);
        float h = fixedH + _visible * LineH;
        _panel = new Rect(X0, Y0, W, h);

        GUI.Label(_panel, "", Styles.WindowBg);
        GUI.Label(new Rect(X0, Y0, W, TitleH), "THIRD PERSON EDITOR", Styles.Title);
        GUI.Label(new Rect(X0, Y0, W - 8f, TitleH), $"{Plugin.EditorKey.Value} / Esc = close", Styles.TitleHint);

        float y = Y0 + TitleH + 6f;
        bool on = Plugin.Enabled.Value;
        GUI.Label(new Rect(X0 + Pad, y, W - 2f * Pad, 22f),
            on ? "Your third person" : "Mod off: the game's own third person (M)", on ? Styles.Heading : Styles.Warn);
        y += 22f;
        bool dirty = Editor.Dirty;
        string unsaved = dirty ? "   ·   unsaved changes" : "";
        GUI.Label(new Rect(X0 + Pad, y, W - 2f * Pad, 18f),
            $"zoom {Util.Num(CameraRig.Zoom, "0.#")} (1 = farthest, 4.5 = closest)   ·   aiming {Mathf.RoundToInt(CameraRig.AimPercent * 100f)}%{unsaved}",
            dirty ? Styles.Warn : Styles.Dim);
        y += 24f;

        // switches
        float bw = (W - 2f * Pad - 12f) / 4f;
        Button(new Rect(X0 + Pad, y, bw, 24f), Editor.HoldAim ? "Aim: held (H)" : "Aim: free (H)", () => Editor.SetHoldAim(!Editor.HoldAim), Editor.HoldAim);
        Button(new Rect(X0 + Pad + bw + 4f, y, bw, 24f), $"Time: {Editor.TimeNames[Editor.TimeMode]} (T)", Editor.CycleTime, Editor.TimeMode != 0);
        Button(new Rect(X0 + Pad + 2f * (bw + 4f), y, bw, 24f), Editor.Crosshair ? "Crosshair: on (C)" : "Crosshair: off (C)",
            () => Editor.Crosshair = !Editor.Crosshair, Editor.Crosshair);
        Button(new Rect(X0 + Pad + 3f * (bw + 4f), y, bw, 24f), on ? "Mod: on (M)" : "Mod: off (M)", Editor.ToggleMod, on);
        y += 32f;

        // the lines
        for (int i = 0; i < _visible && _top + i < rows.Count; i++)
        {
            int idx = _top + i;
            DrawRow(rows[idx], idx, new Rect(X0 + Pad, y, W - 2f * Pad, LineH - 2f));
            y += LineH;
        }
        if (_maxTop > 0)
            GUI.Label(new Rect(X0 + W - 6f, Y0 + TitleH + 6f + 46f + 32f + (_visible * LineH) * _top / Mathf.Max(1, rows.Count), 3f,
                _visible * LineH * _visible / Mathf.Max(1, rows.Count)), "", Styles.Thumb);
        y += 4f;

        // the picked line
        DrawInfo(new Rect(X0 + Pad, y, W - 2f * Pad, InfoH));
        y += InfoH + 4f;

        float b4 = (W - 2f * Pad - 12f) / 4f;
        Button(new Rect(X0 + Pad, y, b4, 26f), "Reset line (R)", Editor.ResetRow);
        Button(new Rect(X0 + Pad + (b4 + 4f), y, b4, 26f), "Reset all", Editor.ResetAll);
        Button(new Rect(X0 + Pad + 2f * (b4 + 4f), y, b4, 26f), "Back to saved", Editor.Revert);
        Button(new Rect(X0 + Pad + 3f * (b4 + 4f), y, b4, 26f), "Save (Ctrl+S)", Editor.Save, dirty);
        y += 32f;

        if (Time.unscaledTime < Editor.FlashUntil)
            GUI.Label(new Rect(X0 + Pad, y, W - 2f * Pad, 20f), Editor.FlashText, Styles.Flash);
        y += 22f;

        const string help =
            "Drag in the view: left button = move the camera (side, up/down), right button or wheel = closer/further, " +
            "middle button = look around. Shift x10, Alt x50, Ctrl x0.1. Click X/Y/Z to change one number (drag up/down " +
            "or = / -); click it again or Enter to type. Up/Down = line.";
        GUI.Label(new Rect(X0 + Pad, y, W - 2f * Pad, HelpH), help, Styles.Help);
    }

    private static void DrawRow(Row r, int idx, Rect rect)
    {
        bool sel = idx == Editor.Selected;
        if (sel) GUI.Label(rect, "", Styles.RowSel);
        else if (rect.Contains(_mouse)) GUI.Label(rect, "", Styles.RowHover);
        var labelR = new Rect(rect.x, rect.y, LabelW, rect.height);
        GUI.Label(labelR, r.Label, Editor.IsChanged(r) ? Styles.NameChanged : sel ? Styles.NameSel : Styles.Name);
        Clicks.Add(new Click { R = labelR, Do = () => Editor.Select(idx, -1) });

        float x = rect.x + LabelW + 4f;
        var box = new Rect(x, rect.y + 1f, FieldW * 1.5f, rect.height - 2f);
        switch (r.Kind)
        {
            case RowKind.Vector:
            {
                var v = Editor.GetVector(r);
                var looks = new[] { Styles.BoxX, Styles.BoxY, Styles.BoxZ };
                for (int c = 0; c < 3; c++)
                    DrawField(new Rect(x + c * (FieldW + 4f), rect.y + 1f, FieldW, rect.height - 2f), idx, c, Util.Num(v[c], "0.000"), looks[c]);
                break;
            }
            case RowKind.Value:
                DrawField(box, idx, 0, Util.Num(Editor.GetValue(r), r.Format), Styles.Box1);
                break;
            default:
            {
                bool waiting = r.Kind == RowKind.Key && Editor.Capturing;
                var look = waiting ? Styles.BoxFocus : box.Contains(_mouse) ? Styles.ButtonHover : Editor.SwitchOn(r) ? Styles.ButtonOn : Styles.Box1;
                GUI.Label(box, Editor.Text(r), look);
                Fields.Add(new Field { R = box, Row = idx, Comp = 0 });
                break;
            }
        }
    }

    private static void DrawField(Rect r, int row, int comp, string text, GUIStyle look)
    {
        bool typing = Editor.Typing && Editor.EditRow == row && (Editor.EditComponent == comp || Editor.EditComponent < 0);
        bool picked = row == Editor.Selected && (Editor.Component == comp || Editor.Component < 0);
        if (typing)
        {
            bool caret = (int)(Time.unscaledTime * 2f) % 2 == 0;
            string shown = Editor.EditComponent < 0 && comp > 0 ? "" : Editor.EditText + (caret ? "|" : "");
            GUI.Label(r, shown, Styles.BoxFocus);
        }
        else GUI.Label(r, text, picked && Editor.Component == comp ? Styles.BoxPicked : look);
        Fields.Add(new Field { R = r, Row = row, Comp = comp });
    }

    private static void DrawInfo(Rect r)
    {
        GUI.Label(r, "", Styles.Panel);
        var row = Editor.Rows[Editor.Selected];
        string title, now;
        switch (row.Id)
        {
            case "camera":
                title = "Camera: side, height, behind her (metres)";
                now = $"the game's own: {Util.Vec(Editor.OwnVector(row), "0.00")} at zoom {Util.Num(CameraRig.Zoom, "0.#")}   ·   " +
                      $"now: {Util.Vec(Editor.GetVector(row), "0.00")}";
                break;
            case "aim":
                title = "Aiming camera: side, height, behind her (metres)";
                int pct = Mathf.RoundToInt(CameraRig.AimPercent * 100f);
                now = $"the game's own: {Util.Vec(Editor.OwnVector(row), "0.00")}   ·   aimed now: {pct}%" +
                      (Editor.HoldAim && pct < 50 ? " (hold a gun to aim)" : "");
                break;
            case "fov":
                title = "Field of view (degrees)";
                now = $"the game's own (your setting): {Util.Num(CameraRig.FovOwn(), "0.#")}   ·   now: {Util.Num(Editor.GetValue(row), "0.#")}";
                break;
            case "turn":
                title = "Turn speed (degrees per second)";
                now = $"default: {Util.Num((float)Plugin.TurnSpeed.DefaultValue, "0")}   ·   now: {Util.Num(Editor.GetValue(row), "0")}";
                break;
            default:
                title = row.Label;
                now = $"default: {Editor.DefaultText(row)}   ·   now: {Editor.Text(row)}";
                break;
        }
        GUI.Label(new Rect(r.x + 6f, r.y + 2f, r.width - 12f, 18f), title, Styles.InfoTitle);
        GUI.Label(new Rect(r.x + 6f, r.y + 20f, r.width - 12f, 16f), now, Styles.Info);
        GUI.Label(new Rect(r.x + 6f, r.y + 36f, r.width - 12f, r.height - 38f), row.Help, Styles.Help);
    }

    private static void Button(Rect r, string text, Action onClick, bool on = false)
    {
        GUI.Label(r, text, r.Contains(_mouse) ? Styles.ButtonHover : on ? Styles.ButtonOn : Styles.Button);
        Clicks.Add(new Click { R = r, Do = onClick });
    }
}

/// <summary>
/// Dark green styles, like the Mod Configurator and the Weapon HUD Editor: every part is a label with a coloured
/// background (the game build's IMGUI can't be relied on for more). Falls back to Unity's default look if anything fails.
/// </summary>
internal static class Styles
{
    public static GUIStyle WindowBg, Title, TitleHint, Heading, Dim, Warn, Panel, RowSel, RowHover, Name, NameSel, NameChanged,
        BoxX, BoxY, BoxZ, Box1, BoxPicked, BoxFocus, Button, ButtonOn, ButtonHover, Thumb, Info, InfoTitle, Help, Flash, Toast,
        Line, Dot;

    private static Texture2D _keepAlive;

    public static void Ensure()
    {
        if (WindowBg != null && Util.Alive(_keepAlive)) return;
        try
        {
            var green = new Color(0.45f, 1f, 0.55f);
            var text = new Color(0.86f, 0.92f, 0.87f);
            var dim = new Color(0.58f, 0.68f, 0.6f);
            var amber = new Color(1f, 0.83f, 0.4f);

            var bg = Tex(new Color(0.02f, 0.045f, 0.035f, 0.9f));
            _keepAlive = bg;
            WindowBg = Plain(bg);
            Title = Text(green, 14, TextAnchor.MiddleLeft, FontStyle.Bold, Tex(new Color(0.04f, 0.09f, 0.06f, 1f)));
            Title.padding = Pad(10, 6, 0, 0);
            TitleHint = Text(dim, 11, TextAnchor.MiddleRight, FontStyle.Normal, null);
            Heading = Text(Color.white, 14, TextAnchor.MiddleLeft, FontStyle.Bold, null);
            Heading.clipping = TextClipping.Clip;
            Dim = Text(dim, 11, TextAnchor.MiddleLeft, FontStyle.Normal, null);
            Dim.clipping = TextClipping.Clip;
            Warn = Text(amber, 11, TextAnchor.MiddleLeft, FontStyle.Bold, null);
            Warn.clipping = TextClipping.Clip;
            Panel = Plain(Tex(new Color(0.045f, 0.085f, 0.06f, 1f)));
            RowSel = Plain(Tex(new Color(0.1f, 0.3f, 0.15f, 0.9f)));
            RowHover = Plain(Tex(new Color(0.45f, 1f, 0.55f, 0.07f)));
            Name = Text(text, 12, TextAnchor.MiddleLeft, FontStyle.Normal, null);
            Name.clipping = TextClipping.Clip;
            NameSel = Text(Color.white, 12, TextAnchor.MiddleLeft, FontStyle.Bold, null);
            NameSel.clipping = TextClipping.Clip;
            NameChanged = Text(amber, 12, TextAnchor.MiddleLeft, FontStyle.Bold, null);
            NameChanged.clipping = TextClipping.Clip;

            BoxX = Text(new Color(1f, 0.72f, 0.7f), 12, TextAnchor.MiddleCenter, FontStyle.Normal, Tex(new Color(0.2f, 0.05f, 0.05f, 1f)));
            BoxY = Text(new Color(0.72f, 1f, 0.72f), 12, TextAnchor.MiddleCenter, FontStyle.Normal, Tex(new Color(0.05f, 0.17f, 0.06f, 1f)));
            BoxZ = Text(new Color(0.72f, 0.82f, 1f), 12, TextAnchor.MiddleCenter, FontStyle.Normal, Tex(new Color(0.05f, 0.08f, 0.22f, 1f)));
            Box1 = Text(text, 12, TextAnchor.MiddleCenter, FontStyle.Normal, Tex(new Color(0.03f, 0.07f, 0.05f, 1f)));
            BoxPicked = Text(Color.white, 12, TextAnchor.MiddleCenter, FontStyle.Bold, Tex(new Color(0.16f, 0.45f, 0.24f, 1f)));
            BoxFocus = Text(Color.white, 12, TextAnchor.MiddleLeft, FontStyle.Normal, Tex(new Color(0.09f, 0.26f, 0.14f, 1f)));
            BoxFocus.padding = Pad(6, 4, 0, 0);
            foreach (var b in new[] { BoxX, BoxY, BoxZ, Box1, BoxPicked, BoxFocus }) b.clipping = TextClipping.Clip;

            Button = Text(text, 11, TextAnchor.MiddleCenter, FontStyle.Normal, Tex(new Color(0.08f, 0.2f, 0.12f, 1f)));
            ButtonOn = Text(Color.white, 11, TextAnchor.MiddleCenter, FontStyle.Bold, Tex(new Color(0.12f, 0.42f, 0.2f, 1f)));
            ButtonHover = Text(Color.white, 11, TextAnchor.MiddleCenter, FontStyle.Normal, Tex(new Color(0.16f, 0.4f, 0.22f, 1f)));
            foreach (var b in new[] { Button, ButtonOn, ButtonHover }) b.clipping = TextClipping.Clip;
            Thumb = Plain(Tex(new Color(0.3f, 0.75f, 0.4f, 1f)));

            InfoTitle = Text(green, 12, TextAnchor.MiddleLeft, FontStyle.Bold, null);
            InfoTitle.clipping = TextClipping.Clip;
            Info = Text(text, 11, TextAnchor.MiddleLeft, FontStyle.Normal, null);
            Info.clipping = TextClipping.Clip;
            Help = Text(dim, 11, TextAnchor.UpperLeft, FontStyle.Normal, null);
            Help.wordWrap = true;
            Help.clipping = TextClipping.Clip;
            Flash = Text(amber, 12, TextAnchor.MiddleLeft, FontStyle.Bold, null);
            Flash.clipping = TextClipping.Clip;
            Toast = Text(amber, 13, TextAnchor.MiddleCenter, FontStyle.Bold, Tex(new Color(0.02f, 0.045f, 0.035f, 0.9f)));
            Line = Plain(Tex(new Color(1f, 0.83f, 0.4f, 0.45f)));
            Dot = Plain(Tex(new Color(1f, 0.35f, 0.3f, 0.95f)));
        }
        catch (Exception e)
        {
            Util.Warn("styles", e);
            WindowBg = Title = Panel = RowSel = RowHover = BoxX = BoxY = BoxZ = Box1 = BoxPicked = BoxFocus = Button = ButtonOn =
                ButtonHover = Thumb = Toast = Line = Dot = GUI.skin.box;
            TitleHint = Heading = Dim = Warn = Name = NameSel = NameChanged = Info = InfoTitle = Help = Flash = GUI.skin.label;
        }
    }

    private static GUIStyle Text(Color color, int size, TextAnchor align, FontStyle font, Texture2D background)
    {
        var s = new GUIStyle(GUI.skin.label);
        s.normal.textColor = color;
        s.fontSize = size;
        s.alignment = align;
        s.fontStyle = font;
        s.padding = Pad(4, 4, 0, 0);
        s.margin = Pad(0, 0, 0, 0);
        if (background != null) s.normal.background = background;
        return s;
    }

    /// <summary>A flat coloured block (stands in for GUI.DrawTexture, which is broken in this build).</summary>
    internal static GUIStyle Plain(Texture2D tex)
    {
        var s = new GUIStyle(GUI.skin.label);
        s.normal.background = tex;
        s.padding = Pad(0, 0, 0, 0);
        s.margin = Pad(0, 0, 0, 0);
        return s;
    }

    // RectOffset's (left, right, top, bottom) constructor was stripped from the game build.
    private static RectOffset Pad(int left, int right, int top, int bottom)
    {
        var r = new RectOffset();
        r.left = left;
        r.right = right;
        r.top = top;
        r.bottom = bottom;
        return r;
    }

    private static Texture2D Tex(Color c)
    {
        var t = new Texture2D(1, 1, TextureFormat.RGBA32, false);
        t.SetPixel(0, 0, c);
        t.Apply();
        t.hideFlags = HideFlags.HideAndDontSave;
        return t;
    }
}
