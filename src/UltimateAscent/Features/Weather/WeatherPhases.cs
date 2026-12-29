using System.Collections.Generic;
using UltimateAscent.Core;
using UnityEngine;

namespace UltimateAscent.Features.Weather;

/// <summary>
/// Ascent 25: when each of the game's storms (the rain, the snowstorm and the wind) blows, and how far into it one is, goes by the turns the host
/// shares (<see cref="WeatherRotation"/>). Everybody derives it from the shared clock, so rebuilt storms, which have no network view of their own,
/// work in multiplayer too.
/// From the Caldera and the Gloom up to the Peak the wind and the snowstorm never blow together. The host lets neither join the other there; if
/// the scouts come up there with both of them blowing, the one that began later stays calm until the other is over.
/// </summary>
internal static class WeatherPhases
{
    /// <summary>The storms met so far: asking for a name makes a new text every time, and this is asked hundreds of times a second.</summary>
    private static readonly Dictionary<WindChillZone, WeatherKind> storms = new Dictionary<WindChillZone, WeatherKind>();

    private static WeatherKind? KindOf(WindChillZone zone)
    {
        if (storms.TryGetValue(zone, out WeatherKind known))
        {
            return known;
        }
        switch (zone.name)
        {
            case "WindStorm":
                return storms[zone] = WeatherKind.Wind;
            case "SnowStorm":
                return storms[zone] = WeatherKind.Storm;
            case "RainStorm":
                return storms[zone] = WeatherKind.Rain;
            default:
                return null;
        }
    }

    /// <summary>One of the game's three storms (wind, snow or rain).</summary>
    internal static bool IsStorm(WindChillZone zone) => KindOf(zone) != null;

    /// <summary>Zones whose timing this mod drives at ascent 25.</summary>
    internal static bool Handles(WindChillZone zone)
    {
        return zone != null && A25_AllWeather.DrivesVanillaWeather && KindOf(zone) != null;
    }

    internal static void Reset() => storms.Clear();

    internal static void Apply(WindChillZone zone)
    {
        if (!(KindOf(zone) is WeatherKind kind))
        {
            return;
        }
        bool came = WeatherRotation.Last(kind, out float into, out float lasts, out int way);
        bool blows = into < lasts;
        if (!came || blows && WaitsForTheOther(kind, into))
        {
            zone.windActive = false;
            zone.untilSwitch = zone.timeUntilNextWind = 1f;
            zone.hasBeenActiveFor = 0f;
            zone.currentForceMult = 0f;
            zone.windIntensity = zone.windPlayerFactor = 0f;
            return;
        }
        zone.windActive = blows;
        zone.untilSwitch = blows ? lasts - into : 1f;
        zone.timeUntilNextWind = blows ? lasts : 1f;
        // A little up the mountain, as the game's storms blow: where True Final Ascent's Builder goes down it, that is the other way. (And along the Citadel's corridor.)
        zone.currentWindDirection = StormsInside.Through(Vector3.Lerp(Vector3.right * way, Compat.Tfa.Descending ? Vector3.back : Vector3.forward, 0.2f).normalized);
        zone.hasBeenActiveFor = blows ? Mathf.Max(0f, into - Time.deltaTime) : 0f;
        zone.currentForceMult = Mathf.Clamp01(blows ? into : 1f - (into - lasts));
        zone.StormProgress = blows ? Mathf.Clamp01(into / lasts) : 0f;
        zone.timeUntilStorm = 0f;
        zone.windIntensity = blows && zone.windIntensityCurve != null ? zone.windIntensityCurve.Evaluate(zone.StormProgress) : 0f;
    }

    /// <summary>From the Caldera and the Gloom on, a wind or snowstorm that began while the other was blowing waits for it to end.</summary>
    private static bool WaitsForTheOther(WeatherKind kind, float into)
    {
        if (kind == WeatherKind.Rain || !A25_AllWeather.UpperMountain(Map.CurrentPlace))
        {
            return false;
        }
        WeatherKind other = kind == WeatherKind.Wind ? WeatherKind.Storm : WeatherKind.Wind;
        return WeatherRotation.Last(other, out float theirs, out float lasts, out _) && theirs < lasts && (theirs > into || theirs == into && other == WeatherKind.Storm);
    }
}
