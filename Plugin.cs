using System;
using BepInEx;
using BepInEx.Configuration;
using BepInEx.Logging;
using BepInEx.Unity.IL2CPP;
using HarmonyLib;
using Il2CppInterop.Runtime.Injection;
using UnityEngine;

namespace ThirdPerson;

/// <summary>When her body turns to face where the crosshair points.</summary>
public enum FaceMode { Always, Standing, Off }

/// <summary>
/// Third Person Editor (was Third Person Configurator): camera place (side, height, distance), aiming camera, field of view, her other shoulder,
/// her body and head facing the crosshair. 1.3.0: all of it is set live in the Third Person Editor (PageUp), like the
/// Weapon HUD Editor (the user's wish, 2026-12-10); the Mod Configurator (F9) shows only the editor's own settings.
/// </summary>
[BepInPlugin(Guid, Name, Version)]
public class Plugin : BasePlugin
{
    public const string Guid = "community.peripeteia.thirdperson";
    public const string Name = "Third Person Editor"; // renamed at release (was Third Person Configurator; GUID kept)
    public const string Version = "1.0.1";

    /// <summary>Tag that keeps a setting out of the Mod Configurator (it stays in the .cfg file).</summary>
    private const string Hidden = "Hidden";

    internal static ManualLogSource L;
    internal static ConfigFile Cfg;
    internal static ConfigEntry<bool> Enabled, OtherShoulder, HeadFollowsCrosshair, ScreenMessages, SprintForwardOnly, BlockedShotMarker;
    internal static ConfigEntry<float> Distance, Height, Shoulder, Fov, AimDistance, AimHeight, AimShoulder, UiScale;
    internal static ConfigEntry<KeyCode> SwapKey, EditorKey;
    internal static ConfigEntry<FaceMode> BodyFace;
    internal static ConfigEntry<float> TurnSpeed;

    internal static GameObject Root;
    internal static EditorPainter Painter;

    public override void Load()
    {
        L = Log;
        Cfg = Config;

        EditorKey = Config.Bind("Editor", "Key", KeyCode.PageUp,
            "Key that opens and closes the Third Person Editor, where the camera and everything else of this mod is set " +
            "live (the game uses F1-F7, F10/F11, = and -; F8 is the cheat menu, F9 the Mod Configurator, Insert the " +
            "Weapon HUD Editor).");
        UiScale = Config.Bind("Editor", "UIScale", 1f, new ConfigDescription(
            "Size of the editor's panel. 1 = scaled to your screen resolution.", new AcceptableValueRange<float>(0.6f, 2f)));
        ScreenMessages = Config.Bind("Editor", "ScreenMessages", true,
            "Short messages at the top of the screen (editor closed, changes not saved yet...). Off = none of them show.");

        // Everything below is set in the editor (PageUp), so it stays out of the Mod Configurator.
        Enabled = Config.Bind("Camera", "Enabled", true, new ConfigDescription(
            "Use this mod's camera, body and head settings. Off = the game's own third person.", null, Hidden));
        Distance = Config.Bind("Camera", "Distance", 1f, new ConfigDescription(
            "How far behind her the camera sits, compared to the game's own (1 = unchanged, 1.5 = half again as far). " +
            "The game's zoom keys (= and -) still zoom in and out from there. Set in the editor in metres.",
            new AcceptableValueRange<float>(0f, 5f), Hidden));
        Height = Config.Bind("Camera", "Height", 0f, new ConfigDescription(
            "Camera higher (+) or lower (-) than the game's own, in metres at the farthest zoom (the game divides it by " +
            "the zoom level, 1 to 4.5 in third person). Set in the editor in metres at your zoom.",
            new AcceptableValueRange<float>(-15f, 15f), Hidden));
        Shoulder = Config.Bind("Camera", "ShoulderOffset", 0f, new ConfigDescription(
            "Camera further out to the side (+) or closer to straight behind her (-), in metres, on top of the game's own " +
            "shoulder offset (1 m). -1 = right behind her.", new AcceptableValueRange<float>(-4f, 4f), Hidden));
        OtherShoulder = Config.Bind("Camera", "OtherShoulder", false, new ConfigDescription(
            "Camera over her other shoulder. Leaning (the game's lean keys) still puts it on the side you lean to.", null, Hidden));
        SwapKey = Config.Bind("Camera", "SwapShoulderKey", KeyCode.None, new ConfigDescription(
            "Key that swaps shoulders (turns OtherShoulder on and off). None = no key.", null, Hidden));
        Fov = Config.Bind("Camera", "FieldOfView", 0f, new ConfigDescription(
            "Wider (+) or narrower (-) view in third person, in degrees, on top of the game's field of view (fades out while aiming down sights).",
            new AcceptableValueRange<float>(-40f, 60f), Hidden));
        BodyFace = Config.Bind("Body", "FaceCrosshair", FaceMode.Always, new ConfigDescription(
            "Her whole body turns to face where the crosshair points. Always = also while walking (she walks sideways and backwards); " +
            "Standing = only when she stands still (walking, she faces the way she walks, as in the game); Off = the game's own " +
            "(she only turns when she walks). Running with the sprint key, she faces the way she runs; holding it standing still, she keeps facing the crosshair.", null, Hidden));
        TurnSpeed = Config.Bind("Body", "TurnSpeed", 720f, new ConfigDescription(
            "How fast she turns to face the crosshair (degrees per second).", new AcceptableValueRange<float>(90f, 2000f), Hidden));
        SprintForwardOnly = Config.Bind("Body", "SprintForwardOnly", true, new ConfigDescription(
            "In third person the sprint key only works while you move forward (also diagonally forward). Moving backwards or " +
            "sideways she walks, facing the crosshair. Off = the game's own: she sprints any way, turned the way she runs.", null, Hidden));
        HeadFollowsCrosshair = Config.Bind("Head", "FollowCrosshair", true, new ConfigDescription(
            "Her head always turns toward where the crosshair points (as far as her neck goes). Off = the game's own: once you swing the " +
            "camera round in front of her (more than 90 degrees), she turns to look into the camera.", null, Hidden));
        BlockedShotMarker = Config.Bind("Crosshair", "BlockedShotMarker", true, new ConfigDescription(
            "A red X where her shot would hit a wall or cover instead of what the crosshair is on (third person, guns): the " +
            "camera over her shoulder can see past cover that her gun is still behind.", null, Hidden));

        AimDistance = Config.Bind("Aiming", "Distance", 1f, new ConfigDescription(
            "While aiming: how far behind her, compared to the game's own (1 = unchanged).", new AcceptableValueRange<float>(0f, 5f), Hidden));
        AimHeight = Config.Bind("Aiming", "Height", 0f, new ConfigDescription(
            "While aiming: camera higher (+) or lower (-), in metres.", new AcceptableValueRange<float>(-3f, 3f), Hidden));
        AimShoulder = Config.Bind("Aiming", "ShoulderOffset", 0f, new ConfigDescription(
            "While aiming: further out to the side (+) or closer to straight behind her (-), in metres.", new AcceptableValueRange<float>(-4f, 4f), Hidden));

        // The editor changes these live and writes the file only on Save (the Mod Configurator saves its own changes).
        Config.SaveOnConfigSet = false;
        Config.Save();
        Editor.Snapshot();

        Patches.Apply();

        ClassInjector.RegisterTypeInIl2Cpp<EditorController>();
        ClassInjector.RegisterTypeInIl2Cpp<EditorPainter>();
        Root = new GameObject("ThirdPersonEditor");
        UnityEngine.Object.DontDestroyOnLoad(Root);
        Root.hideFlags = HideFlags.HideAndDontSave;
        Root.AddComponent<EditorController>();
        Painter = Root.AddComponent<EditorPainter>();
        Painter.enabled = false; // OnGUI only while there's something to show

        Log.LogInfo($"{Name} {Version} loaded - press {EditorKey.Value} in third person for the editor.");
    }
}

internal static class Patches
{
    internal static Harmony Harmony;

    public static void Apply()
    {
        Harmony = new Harmony(Plugin.Guid);
        bool ok = false, body = false;
        try
        {
            var update = AccessTools.Method(typeof(CameraPivot), nameof(CameraPivot.Update));
            Harmony.Patch(update,
                new HarmonyMethod(typeof(Patches), nameof(Before)) { priority = Priority.First },
                new HarmonyMethod(typeof(Patches), nameof(After)) { priority = Priority.Last });
            ok = true;
        }
        catch (Exception e) { Plugin.L.LogWarning($"Could not hook CameraPivot.Update: {e.Message}"); }
        try
        {
            // Last among the postfixes: after the game (and the slide/dodge mods) have moved her this frame.
            Harmony.Patch(AccessTools.Method(typeof(PlayerMovement), nameof(PlayerMovement.Update)), null,
                new HarmonyMethod(typeof(Patches), nameof(AfterMove)) { priority = Priority.Last });
            body = true;
        }
        catch (Exception e) { Plugin.L.LogWarning($"Could not hook PlayerMovement.Update: {e.Message}"); }
        bool sprint = false;
        try
        {
            // 1.4.0: sprint only forward (Sprint): the game's update decides first, the sprint key reads as not pressed then.
            Harmony.Patch(AccessTools.Method(typeof(PlayerMovement), nameof(PlayerMovement.Update)),
                new HarmonyMethod(typeof(Patches), nameof(BeforeMove)) { priority = Priority.First });
            Harmony.Patch(AccessTools.Method(typeof(Keybind), nameof(Keybind.down)),
                new HarmonyMethod(typeof(Patches), nameof(KeyDown)));
            Harmony.Patch(AccessTools.Method(typeof(Keybind), nameof(Keybind.justNowDown)),
                new HarmonyMethod(typeof(Patches), nameof(KeyDown)));
            sprint = true;
        }
        catch (Exception e) { Plugin.L.LogWarning($"Could not hook the sprint key: {e.Message}"); }
        bool blocked = false;
        try
        {
            // 1.1.1: the blocked-shot X right after the update that fires (from the gun as the shot sees it), last among
            // the postfixes; the shot itself for the log that compares the two.
            Harmony.Patch(AccessTools.Method(typeof(PlayerShootScript), nameof(PlayerShootScript.Update)), null,
                new HarmonyMethod(typeof(Patches), nameof(AfterShooter)) { priority = Priority.Last });
            Harmony.Patch(AccessTools.Method(typeof(Shoot), nameof(Shoot.Fire),
                    new[] { typeof(Vector3), typeof(LayerMask), typeof(int), typeof(bool) }),
                new HarmonyMethod(typeof(Patches), nameof(BeforeFire)), new HarmonyMethod(typeof(Patches), nameof(AfterFire)));
            blocked = true;
        }
        catch (Exception e) { Plugin.L.LogWarning($"Could not hook the shot (blocked-shot X): {e.Message}"); }
        Blocker.Patch(Harmony);
        Plugin.L.LogInfo($"Hooks: camera={ok} body={body} sprint={sprint} blocked shot={blocked}");
    }

    private static void BeforeMove(PlayerMovement __instance)
    {
        try { Sprint.Before(__instance); }
        catch (Exception e) { Util.Warn("sprint", e); }
    }

    /// <summary>Keybind.down / justNowDown: the sprint key reads as not pressed while Sprint holds it back.</summary>
    private static bool KeyDown(Keybind __instance, ref bool __result)
    {
        if (!Sprint.Holds(__instance)) return true;
        __result = false;
        return false;
    }

    private static void AfterMove(PlayerMovement __instance)
    {
        try { Upright.After(__instance); } // 1.4.2/1.4.4: first stand her upright after a ledge (the game's lean while she hangs), then Body turns her (1.4.5: only her, not her body mesh on its own)
        catch (Exception e) { Util.Warn("upright", e); }
        try { Body.After(__instance); }
        catch (Exception e) { Util.Warn("body", e); }
    }

    private static void Before(CameraPivot __instance)
    {
        try { CameraRig.Before(__instance); }
        catch (Exception e) { Util.Warn("camera", e); }
    }

    private static void After(CameraPivot __instance)
    {
        try { CameraRig.After(__instance); }
        catch (Exception e) { Util.Warn("camera-after", e); }
    }

    private static void AfterShooter(PlayerShootScript __instance)
    {
        try { BlockedShot.AfterShooter(__instance); } // 1.1.0: the red X where a shot would hit cover
        catch (Exception e) { Util.Warn("blocked-shot", e); }
    }

    private static void BeforeFire(Shoot __instance, out Ray __state)
    {
        __state = default;
        try { __state = BlockedShot.BeforeFire(__instance); }
        catch (Exception e) { Util.Warn("blocked-shot-fire", e); }
    }

    private static void AfterFire(Shoot __instance, LayerMask layers, Ray __state)
    {
        try { BlockedShot.AfterFire(__instance, layers, __state); }
        catch (Exception e) { Util.Warn("blocked-shot-fire", e); }
    }
}

/// <summary>Always on: the editor's key, and the editor's input while it's open.</summary>
public class EditorController : MonoBehaviour
{
    public EditorController(IntPtr ptr) : base(ptr) { }

    public void Update()
    {
        try
        {
            bool toggle;
            Blocker.Bypass = true;
            try { toggle = !Editor.Typing && !Editor.Capturing && Input.GetKeyDown(Plugin.EditorKey.Value); }
            finally { Blocker.Bypass = false; }
            if (toggle) Editor.Toggle();
            else if (Editor.Open) Editor.Update();
        }
        catch (Exception e) { Util.Warn("update", e); }
    }

    public void LateUpdate()
    {
        try { Blocker.LateTick(); } catch (Exception e) { Util.Warn("late", e); }
        try { Editor.LateTick(); } catch (Exception e) { Util.Warn("editor-late", e); }
    }
}

/// <summary>Paints the panel and messages (enabled only while there's something to show).</summary>
public class EditorPainter : MonoBehaviour
{
    public EditorPainter(IntPtr ptr) : base(ptr) { }

    public void OnGUI() => Panel.Paint();
}
