using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using UltimateAscent.Core;
using UnityEngine;

namespace UltimateAscent.Features.Weather;

/// <summary>
/// Ascent 25: by day the snowstorm is a sandstorm. By day it scorches (see <see cref="A18_ExtremeWeather"/>), which is nothing snow does; so while
/// the sun is up it carries sand, and snow again at night. In the Alps, where it chills by day too, it always snows. From the Caldera and the Gloom
/// on, where it neither chills nor scorches, it goes by the sky.
/// <para>Only the picture changes: the storm's own flakes give way to a copy of them that is sand, and its haze takes on the sand's colour. When it
/// blows, how hard, what shelters from it and what it does to a scout stay the snowstorm's, which it still is to everything else.</para>
/// </summary>
internal static class Sandstorm
{
    /// <summary>How long a storm that is blowing takes to turn from the one into the other (s).</summary>
    internal const float TurnSeconds = 4f;

    /// <summary>
    /// The colours of the sand and of its haze, picked by eye in every place: the Mesa's own sand, as the game has it, gives a haze that is almost
    /// green, and grains that look like sleet before the Gloom's sky.
    /// </summary>
    private static readonly Color Sand = new Color(1f, 0.55f, 0.2f, 1f), HazeOfSand = new Color(0.86f, 0.52f, 0.26f, 1f);

    /// <summary>
    /// Sand is driven along the wind, where flakes float: its sheets are drawn out that way, and a little brighter than the snow's, or they are lost
    /// in the haze. A sheet that is longer covers more of the picture; so they are smaller and fewer, that the storm costs no more to draw.
    /// </summary>
    private const float DrawnOut = 2.5f, Brighter = 1.2f, SmallSheet = 8f, LargeSheet = 12f, Fewer = 0.75f;

    /// <summary>The snowstorms' pictures met so far (they hang out of the map's own tree later on, so they are kept from the beginning).</summary>
    private static readonly List<StormVisual> pictures = new List<StormVisual>();

    private static WindChillZone storm;
    private static StormVisual picture;
    private static ParticleSystem[] flakes;
    private static float[] flakesBefore;
    private static float grainsAll;
    private static float share;
    private static float shown;

    /// <summary>How much of it is sand right now, 0 (snow) to 1.</summary>
    internal static float Share => share;

    /// <summary>The sand, what it is drawn with, and the storm's haze with the colour it has in the snowstorm (for the tests).</summary>
    internal static ParticleSystem Grains { get; private set; }
    internal static Material Look { get; private set; }
    internal static FogConfig Haze { get; private set; }
    internal static Color HazeOfSnow { get; private set; }
    internal static ParticleSystem[] Flakes => flakes;

    /// <summary>
    /// The storm carries sand: by day, where it does not chill as in the Alps. Below the Caldera and the Gloom day and night are those of its heat and
    /// its cold, so that the two always change together. (Without ascent 18's rule it chills all day: then it is a snowstorm all day.)
    /// </summary>
    internal static bool ByDay
    {
        get
        {
            Place place = Map.CurrentPlace;
            DayNightManager clock = DayNightManager.instance;
            if (!Rules.Enabled(Lvl.AllWeather) || !Rules.Enabled(Lvl.ExtremeWeather) || !Map.Ready || clock == null || place == Place.Alpine)
            {
                return false;
            }
            return A25_AllWeather.UpperMountain(place) ? clock.isDay >= 0.5f : !Map.IsNight;
        }
    }

    /// <summary>Called every frame.</summary>
    internal static void Tick()
    {
        WindChillZone zone = A25_AllWeather.Snowstorm;
        if (zone == null || zone != storm && !Dress(zone))
        {
            return;
        }
        float aim = ByDay ? 1f : 0f;
        share = zone.windActive ? Mathf.MoveTowards(share, aim, Time.deltaTime / TurnSeconds) : aim;
        if (share != shown)
        {
            shown = share;
            Show();
        }
    }

    private static void Show()
    {
        for (int i = 0; i < flakes.Length; i++)
        {
            Emit(flakes[i], flakesBefore[i] * (1f - share));
        }
        Emit(Grains, grainsAll * share);
        if (Haze != null)
        {
            Haze.windTint = Color.Lerp(HazeOfSnow, HazeOfSand, share);
        }
    }

    private static void Emit(ParticleSystem particles, float rate)
    {
        if (particles != null)
        {
            ParticleSystem.EmissionModule emission = particles.emission;
            emission.rateOverTimeMultiplier = rate;
        }
    }

    /// <summary>The sand is put beside the storm's snow, where the game starts and stops them both.</summary>
    private static bool Dress(WindChillZone zone)
    {
        StormVisual found = pictures.FirstOrDefault(p => p != null && p.zone == zone);
        if (found == null || found.part == null)
        {
            return false;
        }
        Undress();
        storm = zone;
        picture = found;
        flakes = found.part.Where(p => p != null).ToArray();
        flakesBefore = flakes.Select(p => p.emission.rateOverTimeMultiplier).ToArray();
        Haze = found.fogConfig;
        HazeOfSnow = Haze != null ? Haze.windTint : Color.white;
        if (flakes.Length > 0)
        {
            Grains = Object.Instantiate(flakes[0], flakes[0].transform.parent);
            Grains.name = "UltimateAscent Sand";
            MakeSand();
            found.part = found.part.Append(Grains).ToArray();
        }
        share = shown = 0f;
        Show();
        return true;
    }

    private static void MakeSand()
    {
        ParticleSystemRenderer drawn = Grains.GetComponent<ParticleSystemRenderer>();
        // (True Final Ascent looks for a storm's particles by their material's name: this one is the snow's.)
        Look = new Material(drawn.sharedMaterial) { name = "UltimateAscent Sand of the Snowstorm" };
        Look.SetColor("_Tint", Sand);
        Look.SetFloat("_Value", Look.GetFloat("_Value") * Brighter);
        drawn.sharedMaterial = Look;
        drawn.renderMode = ParticleSystemRenderMode.Stretch;
        drawn.lengthScale = DrawnOut;
        drawn.velocityScale = drawn.cameraVelocityScale = 0f;
        ParticleSystem.MainModule all = Grains.main;
        all.startSize = new ParticleSystem.MinMaxCurve(SmallSheet, LargeSheet);
        grainsAll = Grains.emission.rateOverTimeMultiplier * Fewer;
    }

    private static void Undress()
    {
        if (picture != null)
        {
            if (picture.part != null)
            {
                picture.part = picture.part.Where(p => p != Grains).ToArray();
            }
            share = 0f;
            Show();
        }
        if (Grains != null)
        {
            Object.Destroy(Grains.gameObject);
        }
        if (Look != null)
        {
            Object.Destroy(Look);
        }
        storm = null;
        picture = null;
        flakes = null;
        flakesBefore = null;
        Grains = null;
        Look = null;
        Haze = null;
        share = shown = 0f;
    }

    internal static void Reset()
    {
        Undress();
        pictures.RemoveAll(p => p == null);
    }

    [HarmonyPatch(typeof(StormVisual), nameof(StormVisual.Start))]
    private static class Began
    {
        private static void Postfix(StormVisual __instance)
        {
            if (__instance.stormType == StormVisual.StormType.Snow && !pictures.Contains(__instance))
            {
                pictures.Add(__instance);
            }
        }
    }
}
