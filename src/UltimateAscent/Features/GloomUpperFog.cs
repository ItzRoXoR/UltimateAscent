using System.Collections.Generic;
using HarmonyLib;
using UltimateAscent.Core;
using UnityEngine;

namespace UltimateAscent.Features;

/// <summary>
/// Ascent 18: the Gloom's upper fog. Once a minute, for 25 s, a dense light-blue fog fills the whole Gloom above its
/// sleepy fog, as high as the mountain goes. It starts right at the sleepy fog's surface and never reaches below it: in the
/// sleepy fog all stays as it was, with the upper fog closing it off from above. It does nothing to a scout but hide the
/// world: one sees 4 m around oneself, and 9 m with a lit lamp (Lantern, Faerie Lantern, Torch, Candle; in the hand, in a
/// backpack or lying there) or a burning Portable Stove (or campfire) close by, which clear it as far as the game's
/// lanterns clear the rising fog: in full within 7.5 m of them, less and less up to 12.5 m.
/// Every player gets it at the same moment (the room's clock) and sees it around the scout they see through. For a scout who
/// has reached the stairs up to the Citadel it is gone until they come into the sleepy fog again (<see cref="GloomStairs"/>).
/// While True Final Ascent's Flash Freeze keeps the sleepy fog away, there is none either.
/// <para>How it is drawn: <see cref="DenseFog"/>. The sleepy fog covers its underside as it covers everything seen through it.</para>
/// </summary>
internal static class GloomUpperFog
{
    internal const float Period = 60f;
    internal const float Seconds = 25f;

    /// <summary>It closes in, and clears again, within this long.</summary>
    internal const float FadeSeconds = 2.5f;

    /// <summary>How far one sees in it, and with a lit lamp or a burning stove.</summary>
    internal const float Sight = 4f;
    internal const float LampSight = 9f;

    /// <summary>A lamp's clearing, as the game's lanterns clear the rising fog: in full this close to it, none from the second distance on.</summary>
    internal const float LampFull = 7.5f;
    internal const float LampReach = 12.5f;

    /// <summary>How quickly the sight widens and narrows with a lamp (metres a second).</summary>
    private const float LampPace = 6f;

    /// <summary>It closes in from this far away.</summary>
    private const float ComesFrom = 45f;

    /// <summary>Seen from the sleepy fog, the layers lie on its surface one above the other, the wall this high.</summary>
    private const float Underside = 1f;

    private static readonly int FogHeight = Shader.PropertyToID("HeightFogHeight");
    private static readonly int FogAmount = Shader.PropertyToID("HeightFogAmount");
    private static readonly int FogOpening = Shader.PropertyToID("GloomVisibiltyOffset");

    /// <summary>The lamps seen since the fog came, candles that are out too.</summary>
    private static readonly List<Behaviour> lamps = new List<Behaviour>();

    private static float sight = Sight;

    /// <summary>Its light blue, as the materials take it (linear light, before the game's grading).</summary>
    private static readonly DenseFog fog = new DenseFog("Upper Fog", new Vector4(0.26f, 0.60f, 1.08f, 1f), Draw);

    /// <summary>For the tests: its colour, whether its parts are to be seen, and its lowest point as drawn.</summary>
    internal static Vector4 Tint { get => fog.Tint; set => fog.Tint = value; }
    internal static bool WallShown => fog.WallShown;
    internal static bool LayersShown => fog.LayersShown;
    internal static float Lowest => fog.Lowest;

    /// <summary>For the tests: the fog up or gone whatever the time and the ascent.</summary>
    internal static bool? ForTests;

    /// <summary>How much of it there is right now, 0 to 1.</summary>
    internal static float Drawn { get; private set; }

    /// <summary>For the tests: how far one sees in it right now, the middle of the clear air, the height it starts at, and what drawing it took on the processor in the last frame.</summary>
    internal static float Radius { get; private set; }
    internal static Vector3 Centre { get; private set; }
    internal static float Floor { get; private set; }
    internal static double DrawMilliseconds { get; private set; }

    private static bool On => Rules.Enabled(Lvl.ExtremeWeather) && Map.InGloom;

    /// <summary>How high the sleepy fog reaches, as the game draws it (in the Gloom; its drowsiness ends there too).</summary>
    internal static float SleepyFogTop => Compat.Tfa.FreezeClearsFog ? float.NegativeInfinity : SleepyFogSurface;

    /// <summary>The height of its surface, also while there is no fog (True Final Ascent's Flash Freeze clears it for a while).</summary>
    internal static float SleepyFogSurface => Shader.GetGlobalFloat(FogHeight);

    /// <summary>The fog is up: the first 25 s of every minute of the clock the room shares.</summary>
    internal static bool Up => ForTests ?? (On && Net.Clock % Period < Seconds && !Compat.Tfa.FreezeClearsFog);

    internal static void Reset()
    {
        fog.Reset();
        lamps.Clear();
        Drawn = 0f;
        sight = Sight;
    }

    internal static void Tick()
    {
        if (Drawn > 0f || On)
        {
            DenseFog.Weave();
        }
        Character watched = Character.observedCharacter;
        Drawn = Mathf.MoveTowards(Drawn, Up && !GloomStairs.Reached(watched) ? 1f : 0f, Time.deltaTime / FadeSeconds);
        if (Drawn <= 0f)
        {
            sight = Sight;
            return;
        }
        fog.Run();
        sight = Mathf.MoveTowards(sight, Mathf.Lerp(Sight, LampSight, watched != null ? Light(watched.Center) : 0f), LampPace * Time.deltaTime);
    }

    /// <summary>How much a lit lamp or a burning fire near a point clears the fog there, 0 to 1.</summary>
    internal static float Light(Vector3 point)
    {
        float most = 0f;
        for (int i = lamps.Count - 1; i >= 0; i--)
        {
            Behaviour lamp = lamps[i];
            if (lamp == null || !lamp.isActiveAndEnabled)
            {
                lamps.RemoveAt(i);
            }
            else if (!(lamp is Candle candle) || candle.lit)
            {
                most = Mathf.Max(most, Light(lamp.transform.position, point));
            }
        }
        foreach (Campfire fire in Campfire.ALL_CAMPFIRES)
        {
            if (fire != null && fire.Lit)
            {
                most = Mathf.Max(most, Light(fire.transform.position, point));
            }
        }
        return most;
    }

    private static float Light(Vector3 lamp, Vector3 point) => Mathf.InverseLerp(LampReach, LampFull, Vector3.Distance(lamp, point));

    private static void Know(Behaviour lamp)
    {
        if (Drawn > 0f && !lamps.Contains(lamp))
        {
            lamps.Add(lamp);
        }
    }

    /// <summary>The game's fog-clearing field of a Lantern, a Faerie Lantern or a Torch is only there while it burns, in backpacks too.</summary>
    [HarmonyPatch(typeof(DispelFogField), nameof(DispelFogField.Update))]
    private static class Lanterns
    {
        private static void Prefix(DispelFogField __instance) => Know(__instance);
    }

    /// <summary>The Candle has no such field.</summary>
    [HarmonyPatch(typeof(Candle), nameof(Candle.Update))]
    private static class Candles
    {
        private static void Prefix(Candle __instance) => Know(__instance);
    }

    private static void Draw()
    {
        if (Drawn <= 0f || MainCamera.instance == null || !fog.Ready())
        {
            fog.Hide();
            return;
        }
        long started = System.Diagnostics.Stopwatch.GetTimestamp();
        Vector3 eye = MainCamera.instance.transform.position, ahead = MainCamera.instance.transform.forward;
        // Around one's own eyes, or around the scout one watches (the camera circles them at up to 5 m).
        Character watched = MainCameraMovement.specCharacter;
        Centre = watched != null ? watched.GetSpectatePosition() : eye;
        Floor = SleepyFogSurface;
        float close = 1f - (1f - Drawn) * (1f - Drawn);
        Radius = Mathf.Lerp(ComesFrom, sight, close);
        float open = Mathf.Clamp01(Drawn * 2.5f);
        bool under = eye.y < Floor;
        float rise = under ? Mathf.Min(Underside, Floor - eye.y) : 0f;
        // The game's sleepy fog closes round the eye from half a metre above its surface to half a metre below it.
        float above = Mathf.Clamp01(eye.y - Floor + 0.5f);
        float sunk = (1f - above * above * (3f - 2f * above)) * Mathf.Clamp01(Shader.GetGlobalFloat(FogAmount));
        float opening = sunk > 0f ? Shader.GetGlobalFloat(FogOpening) : 0f;
        fog.Show(eye, ahead, Centre, Radius, open, Floor, rise, under, sunk, opening);
        DrawMilliseconds = (System.Diagnostics.Stopwatch.GetTimestamp() - started) * 1000.0 / System.Diagnostics.Stopwatch.Frequency;
    }
}
