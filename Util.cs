using System;
using System.Collections.Generic;
using System.Globalization;
using Il2CppInterop.Runtime.InteropTypes;

namespace ThirdPerson;

internal static class Util
{
    private static readonly Dictionary<string, float> LastWarn = new();

    /// <summary>True if the wrapper is usable and (for Unity objects) not destroyed.</summary>
    public static bool Alive(Il2CppObjectBase o)
    {
        if (o is null) return false;
        try
        {
            if (o.WasCollected) return false;
            if (o is UnityEngine.Object u) return u != null;
            return true;
        }
        catch
        {
            return false;
        }
    }

    /// <summary>True if <paramref name="t"/> is <paramref name="root"/> or one of its descendants.</summary>
    public static bool IsUnder(UnityEngine.Transform t, UnityEngine.Transform root)
    {
        if (root is null) return false;
        for (int i = 0; i < 64 && t is not null; i++, t = t.parent)
            if (t.Pointer == root.Pointer) return true;
        return false;
    }

    public static string Num(float v, string format = "0.###") => v.ToString(format, CultureInfo.InvariantCulture);

    public static string Vec(UnityEngine.Vector3 v, string format = "0.###") => $"{Num(v.x, format)}, {Num(v.y, format)}, {Num(v.z, format)}";

    public static bool TryNum(string text, out float f) =>
        float.TryParse((text ?? "").Trim().Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out f);

    /// <summary>Three numbers, apart by commas, semicolons or spaces.</summary>
    public static bool TryVec(string text, out UnityEngine.Vector3 v)
    {
        v = default;
        var parts = (text ?? "").Split(new[] { ',', ';', ' ' }, StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length != 3) return false;
        for (int i = 0; i < 3; i++)
        {
            if (!float.TryParse(parts[i], NumberStyles.Float, CultureInfo.InvariantCulture, out float f)) return false;
            v[i] = f;
        }
        return true;
    }

    /// <summary>Logs a warning at most once every 10 seconds per key (this runs every frame).</summary>
    public static void Warn(string key, Exception e)
    {
        float now = UnityEngine.Time.realtimeSinceStartup;
        if (LastWarn.TryGetValue(key, out var last) && now - last < 10f) return;
        LastWarn[key] = now;
        Plugin.L.LogWarning($"[{key}] {e.GetType().Name}: {e.Message}");
    }
}
