using System;
using System.Reflection;
using HarmonyLib;
using UnityEngine;

namespace ThirdPerson;

/// <summary>
/// Keeping the game (and other mods) from reacting to the keys and mouse used in the editor, as the Weapon HUD Editor
/// does. While it's open:
///  - Unity's Input.GetKey*/GetMouseButton*/GetAxis* answer "not pressed" / 0 to everyone but the editor (it reads
///    with Bypass set). The game's own controls (Keybind, Axisbind, the mouse look's "Mouse X"/"Mouse Y") read through
///    these, so she doesn't walk, shoot, look around, zoom or open menus, and the game's own code runs as usual;
///  - the cursor is kept free and visible (the cursor hooks).
/// The game's controls are NOT hooked themselves: answering them "not pressed" directly turned the world black in the
/// Weapon HUD Editor (2026-11-30). The game is not paused; the editor's Time setting slows or stops it.
/// Blocking lasts one frame past closing, so the Esc that closed it doesn't open the game's pause menu.
/// </summary>
internal static class Blocker
{
    public static bool Open { get; private set; }

    /// <summary>The editor itself is reading the keyboard and mouse.</summary>
    public static bool Bypass;

    private static int _closedFrame = -100;
    private static Harmony _harmony;

    public static bool Blocking => Open || Time.frameCount <= _closedFrame + 1;

    private static bool BlockUnityInput => Blocking && !Bypass;

    public static void Patch(Harmony h)
    {
        _harmony = h;
        int unity = 0;
        var key = new HarmonyMethod(typeof(Blocker), nameof(InputPrefix)) { priority = Priority.First };
        foreach (var n in new[] { "GetKey", "GetKeyDown", "GetKeyUp" })
            if (TryPatch(AccessTools.Method(typeof(Input), n, new[] { typeof(KeyCode) }), key)) unity++;
        foreach (var n in new[] { "GetMouseButton", "GetMouseButtonDown", "GetMouseButtonUp" })
            if (TryPatch(AccessTools.Method(typeof(Input), n, new[] { typeof(int) }), key)) unity++;
        var axisIn = new HarmonyMethod(typeof(Blocker), nameof(InputAxisPrefix)) { priority = Priority.First };
        foreach (var n in new[] { "GetAxis", "GetAxisRaw" })
            if (TryPatch(AccessTools.Method(typeof(Input), n, new[] { typeof(string) }), axisIn)) unity++;

        bool cursor = TryPatch(typeof(Cursor).GetProperty(nameof(Cursor.lockState))?.GetSetMethod(),
                          new HarmonyMethod(typeof(Blocker), nameof(LockStatePrefix)))
                      & TryPatch(typeof(Cursor).GetProperty(nameof(Cursor.visible))?.GetSetMethod(),
                          new HarmonyMethod(typeof(Blocker), nameof(VisiblePrefix)));

        Plugin.L.LogInfo($"Editor input hooks: Unity input {unity}/8, cursor {cursor}");
    }

    private static bool TryPatch(MethodBase method, HarmonyMethod prefix)
    {
        if (method == null) return false;
        try
        {
            _harmony.Patch(method, prefix);
            return true;
        }
        catch (Exception e)
        {
            Plugin.L.LogWarning($"Could not hook {method.DeclaringType?.Name}.{method.Name}: {e.Message}");
            return false;
        }
    }

    private static bool InputPrefix(ref bool __result)
    {
        if (!BlockUnityInput) return true;
        __result = false;
        return false;
    }

    private static bool InputAxisPrefix(ref float __result)
    {
        if (!BlockUnityInput) return true;
        __result = 0f;
        return false;
    }

    private static void LockStatePrefix(ref CursorLockMode value)
    {
        if (Open) value = CursorLockMode.None;
    }

    private static void VisiblePrefix(ref bool value)
    {
        if (Open) value = true;
    }

    public static void SetOpen(bool open)
    {
        if (open == Open) return;
        Open = open;
        if (open)
        {
            Cursor.lockState = CursorLockMode.None;
            Cursor.visible = true;
            return;
        }
        _closedFrame = Time.frameCount;
        try
        {
            if (Util.Alive(CameraRig.Pivot) && Time.timeScale > 0f)
            {
                Cursor.lockState = CursorLockMode.Locked;
                Cursor.visible = false;
            }
        }
        catch (Exception e) { Util.Warn("close", e); }
    }

    public static void LateTick()
    {
        if (!Open) return;
        Cursor.lockState = CursorLockMode.None;
        Cursor.visible = true;
    }
}
