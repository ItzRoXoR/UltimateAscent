using System.Collections.Generic;
using HarmonyLib;
using UltimateAscent.Core;
using UnityEngine;

namespace UltimateAscent.Features.Weather;

/// <summary>
/// Ascent 25 (the user, 2026-12-26: "Rain, wind, snow, and sandstorms should all work inside the Citadel and Kiln"): the storms blow inside these two
/// as they do in the open. The game lets a storm reach a place, and shows it there, only as far as light from the sky comes in; in the Citadel and
/// the Kiln none does until just below the top. From the last campfire on every place in there counts as open: the storms push, blow items about,
/// make everything slippery, bring their needles, and show, haze and all. (Neither cold nor heat: they bring none from the Caldera and the Gloom on.)
/// <para>Shelter: with walls all around a scout would always have one on the storm's side, so in there only what stands close by shelters
/// (<see cref="ShelterWithin"/>, see <see cref="SnowstormShelter"/>).</para>
/// <para>In the narrow corridor into the Citadel the storms blow along it, into the hall, and not from wall to wall.</para>
/// </summary>
internal static class StormsInside
{
    /// <summary>
    /// How near something has to stand on the storm's side to shelter a scout or an item in there (m): as near as a wall has to be for the game's wind
    /// not to push a scout at all. In the open it is 60 m.
    /// </summary>
    internal const float ShelterWithin = 4f;

    /// <summary>
    /// How far round the middle of the tower, or of the Kiln's shaft, "inside" goes (m): to the last campfire, 113 m and 88 m from it, and a little on.
    /// </summary>
    private const float CitadelReach = 125f, KilnReach = 100f;

    /// <summary>How far up it goes: to under the terrace, this far over the floor of the Citadel's top room; to this far over where the Kiln's lava ends.</summary>
    private const float OverTopRoom = 12f, OverLava = 5f;

    /// <summary>Going into the corridor, the storm turns along it over this much of the way (m).</summary>
    private const float TurnsWithin = 4f;

    /// <summary>How long the picture takes to come and go as the scout one watches comes in or leaves (s).</summary>
    private const float FadeSeconds = 1f;

    /// <summary>
    /// The game's fog draws a storm's haze as thick as in the open where the view's place gets this much of the sky's light (from 0.15 on; below that
    /// the haze lies 250 m off instead of 50).
    /// </summary>
    private const float LightForHaze = 0.3f;

    private static readonly int LeastLight = Shader.PropertyToID("_AmbienceMin"), WeatherBlend = Shader.PropertyToID("_WeatherBlend"),
        ShowsInCaves = Shader.PropertyToID("_CavityMapBlend"), Tint = Shader.PropertyToID("_Tint");

    /// <summary>For the tests: as it was, the storms stay outside.</summary>
    internal static bool Off;

    /// <summary>
    /// The wind's picture is made for open country: its streaks set off up to 75 m from the scout, are up to 6 m wide and fly at 120 to 240 m/s. Between
    /// walls one saw only slices out of their middle, straight pale bands cut off at both ends. Inside, all of it is this much smaller, and as much slower:
    /// whole streaks fit in there, thin and curling as they are in the open.
    /// </summary>
    private const float RoomSize = 0.25f;

    /// <summary>...and this much less bright: they shine in the sky's colours, far too bright between dark walls.</summary>
    private const float RoomLight = 0.7f;

    /// <summary>How big each of the wind's pictures is in the open.</summary>
    private static readonly Dictionary<ParticleSystem, Vector3> sizes = new Dictionary<ParticleSystem, Vector3>();

    private static int lookedUp = -1;
    private static bool known;
    private static Vector3 middle;
    private static float reach, top;

    private static readonly List<StormVisual> pictures = new List<StormVisual>();
    private static Renderer fog;
    private static MaterialPropertyBlock block;
    private static float share, hazeShown;

    /// <summary>The picture of a storm, once that has begun (it may hang by itself: see <see cref="OwnTrees"/>).</summary>
    internal static StormVisual PictureOf(WindChillZone storm) => pictures.Find(p => p != null && p.zone == storm);

    /// <summary>How much of the storms' picture shows inside right now, 0 to 1, and how much of the sky's light the fog is made to see (for the tests).</summary>
    internal static float Share => share;
    internal static float HazeLight { get; private set; }

    /// <summary>A place inside the Citadel or the Kiln the scouts are in, from the last campfire before it to just below its top, while ascent 25 runs the storms.</summary>
    internal static bool Here(Vector3 point)
    {
        if (lookedUp != Time.frameCount)
        {
            lookedUp = Time.frameCount;
            known = !Off && Map.Ready && A25_AllWeather.DrivesVanillaWeather && LookUp();
        }
        if (!known || point.y > top)
        {
            return false;
        }
        float x = point.x - middle.x, z = point.z - middle.z;
        return x * x + z * z < reach * reach;
    }

    private static bool LookUp()
    {
        switch (Map.CurrentPlace)
        {
            case Place.Citadel:
                if (!ArrowRain.Tower(out middle, out float topRoom))
                {
                    return false;
                }
                reach = CitadelReach;
                top = topRoom + OverTopRoom;
                return true;
            case Place.Kiln:
                if (!KilnAsh.Shaft(out middle, out float lavaEnds))
                {
                    return false;
                }
                reach = KilnReach;
                top = lavaEnds + OverLava;
                return true;
            default:
                return false;
        }
    }

    /// <summary>Which way a storm blows round the scout one watches: in the Citadel's corridor along it, whichever end the wind is more toward.</summary>
    internal static Vector3 Through(Vector3 wind)
    {
        Character watched = Character.observedCharacter != null ? Character.observedCharacter : Character.localCharacter;
        if (watched == null || !Here(watched.Center) || !CitadelCorridor.Within(watched.Center, out Vector3 along, out float deep))
        {
            return wind;
        }
        return Vector3.Slerp(wind, Vector3.Dot(along, wind) < 0f ? -along : along, deep / TurnsWithin);
    }

    /// <summary>Called every frame: the picture of the storms, by where the scout one watches is.</summary>
    internal static void Tick()
    {
        Character watched = Character.observedCharacter;
        bool inside = watched != null && Here(watched.Center);
        if (!inside && share == 0f)
        {
            return;
        }
        float before = share;
        share = Mathf.MoveTowards(share, inside ? 1f : 0f, Time.deltaTime / FadeSeconds);
        // (Their sand is put beside the snow only as a storm is first met, so what is there is looked through again and again.)
        if (share != before || Time.frameCount % 60 == 0)
        {
            foreach (StormVisual picture in pictures)
            {
                Show(picture);
            }
        }
        // Only with a storm: the fog's own colour depends a little on that light.
        Haze(share * Mathf.Clamp01(Shader.GetGlobalFloat(WeatherBlend) * 4f));
    }

    /// <summary>A storm's flakes, drops and streaks are hidden where no light from the sky comes in; not so inside.</summary>
    private static void Show(StormVisual picture)
    {
        if (picture == null || picture.part == null)
        {
            return;
        }
        foreach (ParticleSystem part in picture.part)
        {
            bool streaks = picture.stormType == StormVisual.StormType.Wind;
            if (part != null && streaks)
            {
                Fit(part);
            }
            Renderer drawn = part != null ? part.GetComponent<ParticleSystemRenderer>() : null;
            Material look = drawn != null ? drawn.sharedMaterial : null;
            if (look == null || !look.HasProperty(ShowsInCaves))
            {
                continue;
            }
            if (share == 0f)
            {
                drawn.SetPropertyBlock(null);
                continue;
            }
            block ??= new MaterialPropertyBlock();
            block.Clear();
            block.SetFloat(ShowsInCaves, Mathf.Lerp(look.GetFloat(ShowsInCaves), 1f, share));
            if (streaks)
            {
                Color tint = look.GetColor(Tint);
                float light = Mathf.Lerp(1f, RoomLight, share);
                block.SetColor(Tint, new Color(tint.r * light, tint.g * light, tint.b * light, tint.a));
            }
            drawn.SetPropertyBlock(block);
        }
    }

    /// <summary>The wind's picture at the size of where the scout is.</summary>
    private static void Fit(ParticleSystem part)
    {
        Transform of = part.transform;
        if (!sizes.TryGetValue(part, out Vector3 size))
        {
            sizes[part] = size = of.localScale;
        }
        size *= share >= 0.5f ? RoomSize : 1f;
        if (of.localScale != size)
        {
            // (Those in the air would jump.)
            part.Clear();
            of.localScale = size;
        }
    }

    private static void Haze(float open)
    {
        if (fog == null || open == 0f && hazeShown == 0f)
        {
            return;
        }
        float least = Shader.GetGlobalFloat(LeastLight), light = Mathf.Lerp(least, Mathf.Max(least, LightForHaze), open);
        if (open != hazeShown || light != HazeLight)
        {
            hazeShown = open;
            HazeLight = light;
            if (open == 0f)
            {
                fog.SetPropertyBlock(null);
                return;
            }
            // (For this one thing that is drawn, and nothing else that goes by the same light.)
            block ??= new MaterialPropertyBlock();
            block.Clear();
            block.SetFloat(LeastLight, light);
            fog.SetPropertyBlock(block);
        }
    }

    internal static void Reset()
    {
        pictures.RemoveAll(p => p == null);
        foreach (KeyValuePair<ParticleSystem, Vector3> part in sizes)
        {
            if (part.Key != null)
            {
                part.Key.transform.localScale = part.Value;
            }
        }
        sizes.Clear();
        lookedUp = -1;
        known = false;
        share = hazeShown = HazeLight = 0f;
    }

    /// <summary>
    /// Inside, a storm reaches every place. (First of all: the shelter behind what stands close by comes after it. Only the three storms ask this, or
    /// True Final Ascent's own weathers, and while one of those runs this ascent's storms rest.)
    /// </summary>
    [HarmonyPatch(typeof(WindChillZone), nameof(WindChillZone.GetWindIntensityAtPoint))]
    private static class ReachesInside
    {
        [HarmonyPriority(Priority.First)]
        private static void Postfix(Vector3 point, ref float __result)
        {
            if (__result < 1f && Here(point))
            {
                __result = 1f;
            }
        }
    }

    [HarmonyPatch(typeof(StormVisual), nameof(StormVisual.Start))]
    private static class Began
    {
        private static void Postfix(StormVisual __instance)
        {
            if (!pictures.Contains(__instance))
            {
                pictures.Add(__instance);
            }
        }
    }

    /// <summary>The game's fog over the whole picture, which draws the storms' haze too.</summary>
    [HarmonyPatch(typeof(global::Peak.FogShaderParams), nameof(global::Peak.FogShaderParams.Start))]
    private static class FogBegan
    {
        private static void Postfix(global::Peak.FogShaderParams __instance)
        {
            fog = __instance.GetComponent<Renderer>();
            hazeShown = 0f;
        }
    }
}
