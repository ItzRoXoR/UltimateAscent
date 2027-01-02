using System;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.CompilerServices;
using HarmonyLib;
using UltimateAscent.Core;
using UltimateAscent.Features.Weather;
using UnityEngine;
using Zorro.Core;

namespace UltimateAscent.Features;

/// <summary>
/// Ascent 25 (13DDA): all weather is present everywhere, at slightly less effect.
/// <list type="bullet">
/// <item>Every run has rain, wind and snowstorms, whichever biome variants the map rolled. Each daily
/// map only contains the storms of its own variants (Tropics: rain, Roots: wind, Alpine: snow), which
/// is why 13DDA only ever had one of rain or wind. Storms a map has are woken up and moved out of
/// their biome so they run everywhere; storms a map lacks are rebuilt (see <see cref="StormFactory"/>). In a custom run
/// those switched off on its screen stay away.</item>
/// <item>The storms and the fog take turns, one or two at a time (see <see cref="WeatherRotation"/>).</item>
/// <item>Every storm covers the whole mountain and makes the ground slippery. Outside the Alpine the snowstorm is gentler (see A18_ExtremeWeather's storms,
/// which apply it with or without ascent 18), and by day, when it scorches, a sandstorm to look at (see
/// <see cref="Sandstorm"/>). One storm of each kind blows: where True Final Ascent's Builder repeats a biome, its copies'
/// own storms stay calm.</item>
/// <item>Extra tornadoes roam near the scouts (see <see cref="ExtraTornadoes"/>).</item>
/// <item>The Gloom's upper fog comes everywhere (see <see cref="GloomUpperFog"/>), and the Caldera's eruptions break out
/// everywhere but there, blue and cold by night (see <see cref="StrayEruptions"/>).</item>
/// <item>From the Caldera and the Gloom up to the Peak (the Kiln and the Citadel too) the storms bring neither cold nor
/// heat, and the wind and the snowstorm never blow together; only the Nadir keeps its normal weather.</item>
/// <item>In the Kiln and the Citadel the storms blow inside too (see <see cref="StormsInside"/>).</item>
/// <item>Neither the storms nor the fog come in the first 25 s after waking up (see <see cref="WeatherGrace"/>) and after lighting a campfire (see
/// <see cref="WeatherRotation.CampfireLit"/>). The eruptions wait for the first 30 s after waking up; the tornadoes roam all along.</item>
/// <item>With True Final Ascent's Apocalypse mode, TFA's weather events run as TFA runs them; between
/// them this ascent's rain, wind and snowstorms run as above (TFA would keep the game's storms quiet the
/// whole time, so its hush steps aside then). The extra tornadoes roam throughout. A weather another mod
/// starts through TFA (TFA 3.0 on) runs the same way, in any climb: this ascent's storms, its fog and its eruptions keep
/// calm meanwhile.</item>
/// </list>
/// </summary>
internal static class A25_AllWeather
{
    private sealed class Marker
    {
    }

    private sealed class Detached
    {
        internal WindChillZone zone;
        internal Transform parent;
        internal bool wasActive;
    }

    private static readonly StormKind[] Kinds = { StormKind.Rain, StormKind.Wind, StormKind.Snow };

    private static ConditionalWeakTable<WindChillZone, Marker> covered = new ConditionalWeakTable<WindChillZone, Marker>();
    private static readonly List<Detached> detached = new List<Detached>();
    private static readonly List<WindChillZone> created = new List<WindChillZone>();

    /// <summary>The storms this ascent runs, one of each kind (woken or rebuilt).</summary>
    private static readonly HashSet<WindChillZone> chosen = new HashSet<WindChillZone>();

    /// <summary>The snowstorm among them, which by day is a sandstorm (see <see cref="Sandstorm"/>).</summary>
    internal static WindChillZone Snowstorm { get; private set; }

    /// <summary>The wind storm among them (see <see cref="StormFactory.Tick"/>).</summary>
    internal static WindChillZone Windstorm { get; private set; }

    private static MapHandler inspectedMap;
    private static float nextEnsure;

    private static bool On => Rules.Enabled(Lvl.AllWeather);

    /// <summary>The Nadir keeps its normal weather.</summary>
    internal static bool Excluded => On && Map.Ready && Map.InNadir;

    /// <summary>
    /// From the Caldera and the Gloom on, up to the Peak (no day or night there): storms bring neither cold nor heat, and the
    /// wind and the snowstorm never blow together.
    /// </summary>
    internal static bool UpperMountain(Place place) =>
        place == Place.Caldera || place == Place.Gloom || place == Place.Kiln || place == Place.Citadel || place == Place.Peak;

    /// <summary>True while this mod drives the vanilla storm zones (with TFA's Apocalypse: between its weather events).</summary>
    internal static bool DrivesVanillaWeather => On && !Excluded && !TfaWeather;

    /// <summary>
    /// TFA is running one of its weathers (an Apocalypse event, or another mod's through TFA): the weather is TFA's alone.
    /// </summary>
    private static bool TfaWeather => Compat.Tfa.WeatherRunning;

    /// <summary>With TFA's Apocalypse, between its weather events: this ascent's storms run, and TFA's hush of the game's storms stands aside.</summary>
    internal static bool RunsInApocalypseBreak => DrivesVanillaWeather && Compat.Tfa.ApocalypseActive;

    internal static bool IsCreated(WindChillZone zone) => zone != null && created.Contains(zone);

    /// <summary>A storm of a kind this ascent already runs (another copy of a biome's storm, with True Final Ascent's Builder).</summary>
    private static bool Double(WindChillZone zone) => inspectedMap != null && WeatherPhases.Handles(zone) && !chosen.Contains(zone);

    /// <summary>Returns true when the zone must stay calm right now (grace period or excluded segment).</summary>
    internal static bool SuppressZone(WindChillZone zone)
    {
        if (zone == null || !On)
        {
            return false;
        }
        if (TfaWeather)
        {
            // With its Apocalypse TFA keeps the game's storms quiet itself; while another mod's weather runs through
            // TFA, this ascent's storms keep calm.
            if (Compat.Tfa.ApocalypseActive || !A18_ExtremeWeather.IsStorm(zone))
            {
                return false;
            }
            WeatherGrace.Calm(zone);
            return true;
        }
        if (WeatherGrace.Suppress(zone))
        {
            return true;
        }
        if (Double(zone))
        {
            WeatherGrace.Calm(zone);
            return true;
        }
        if (!Excluded)
        {
            return false;
        }
        WeatherGrace.Calm(zone);
        return true;
    }

    /// <summary>
    /// How big a storm's zone is, so that it covers the whole mountain (13DDA grew the zones by 3000 units). True Final
    /// Ascent's Builder stacks climbs of up to 50 km, some 31,000 units, and the zone lies at their foot.
    /// </summary>
    internal const float ZoneSize = 200000f;

    private static void Cover(WindChillZone zone)
    {
        if (zone == null || covered.TryGetValue(zone, out _) || !DrivesVanillaWeather || Double(zone))
        {
            return;
        }
        covered.Add(zone, new Marker());
        Bounds bounds = zone.windZoneBounds;
        bounds.size = Vector3.Max(bounds.size + Vector3.one * 3000f, Vector3.one * ZoneSize);
        Overrides.Set(zone, nameof(WindChillZone.windZoneBounds), bounds);
        Overrides.Set(zone, nameof(WindChillZone.setSlippy), true);
        Plugin.Log.LogInfo("Ascent 25: " + zone.name + " now covers the whole mountain.");
    }

    internal static void Reset()
    {
        foreach (WindChillZone zone in created)
        {
            if (zone != null)
            {
                zone.gameObject.SetActive(false);
                UnityEngine.Object.Destroy(zone.gameObject);
            }
        }
        created.Clear();
        foreach (Detached entry in detached)
        {
            if (entry.zone != null && entry.parent != null)
            {
                entry.zone.transform.SetParent(entry.parent, worldPositionStays: true);
                entry.zone.gameObject.SetActive(entry.wasActive);
            }
        }
        detached.Clear();
        chosen.Clear();
        Snowstorm = Windstorm = null;
        inspectedMap = null;
        nextEnsure = 0f;
        covered = new ConditionalWeakTable<WindChillZone, Marker>();
    }

    /// <summary>Called every frame: makes sure rain, wind and snow all exist and run (checked about once a second).</summary>
    internal static void Tick()
    {
        if (!DrivesVanillaWeather || Time.unscaledTime < nextEnsure || !MapHandler.ExistsAndInitialized)
        {
            return;
        }
        nextEnsure = Time.unscaledTime + 1f;
        MapHandler map = Singleton<MapHandler>.Instance;
        if (inspectedMap == map)
        {
            foreach (Detached entry in detached)
            {
                // A biome switching itself off later must not take its storm along.
                if (entry.zone != null && !entry.zone.gameObject.activeInHierarchy)
                {
                    entry.zone.gameObject.SetActive(true);
                }
            }
            return;
        }
        Reset();
        inspectedMap = map;
        nextEnsure = Time.unscaledTime + 1f;
        WindChillZone[] zones = map.GetComponentsInChildren<WindChillZone>(includeInactive: true);
        foreach (StormKind kind in Kinds)
        {
            if (!Rules.Hazard(StormFactory.Threat(kind)))
            {
                // Switched off in this custom run: the map's own is left to the game, which puts it out, and none is added.
                continue;
            }
            string name = StormFactory.ZoneName(kind);
            WindChillZone native = Array.Find(zones, z => z != null && z.name == name);
            if (native != null)
            {
                Choose(kind, native);
                Wake(map, native);
                continue;
            }
            try
            {
                WindChillZone zone = StormFactory.Create(kind, map.transform);
                if (zone != null)
                {
                    created.Add(zone);
                    Choose(kind, zone);
                    zone.gameObject.SetActive(true);
                    Cover(zone);
                    Plugin.Log.LogInfo($"Ascent 25: this map has no {name}, so one was added.");
                }
            }
            catch (Exception ex)
            {
                Plugin.Log.LogError($"Ascent 25: could not add the {name}: {ex}");
            }
        }
    }

    private static void Choose(StormKind kind, WindChillZone zone)
    {
        chosen.Add(zone);
        if (kind == StormKind.Snow)
        {
            Snowstorm = zone;
        }
        else if (kind == StormKind.Wind)
        {
            Windstorm = zone;
        }
    }

    /// <summary>Storms sleep with their biome until the scouts get there; move them to the map root so they run everywhere.</summary>
    private static void Wake(MapHandler map, WindChillZone zone)
    {
        if (zone.transform.parent != map.transform)
        {
            detached.Add(new Detached { zone = zone, parent = zone.transform.parent, wasActive = zone.gameObject.activeSelf });
            zone.transform.SetParent(map.transform, worldPositionStays: true);
        }
        if (!zone.gameObject.activeSelf)
        {
            zone.gameObject.SetActive(true);
        }
        Cover(zone);
    }

    [HarmonyPatch(typeof(WindChillZone), nameof(WindChillZone.Awake))]
    private static class ZoneAwake
    {
        private static void Postfix(WindChillZone __instance)
        {
            Cover(__instance);
        }
    }

    /// <summary>Rebuilt storms have no network view; their timing is handled by <see cref="WeatherPhases"/>.</summary>
    [HarmonyPatch(typeof(WindChillZone), nameof(WindChillZone.Start))]
    private static class ZoneStart
    {
        private static bool Prefix(WindChillZone __instance)
        {
            return !IsCreated(__instance);
        }
    }

    [HarmonyPatch(typeof(WindChillZone), nameof(WindChillZone.Update))]
    private static class ZoneUpdate
    {
        private static bool Prefix(WindChillZone __instance)
        {
            Cover(__instance);
            return !SuppressZone(__instance);
        }
    }

    [HarmonyPatch(typeof(WindChillZone), nameof(WindChillZone.HandleTime))]
    private static class ZoneTiming
    {
        private static bool Prefix(WindChillZone __instance)
        {
            if (SuppressZone(__instance))
            {
                return false;
            }
            if (WeatherPhases.Handles(__instance))
            {
                WeatherPhases.Apply(__instance);
                return false;
            }
            if (IsCreated(__instance))
            {
                // Without this mod driving it (e.g. Apocalypse switched on), a rebuilt storm stays calm.
                WeatherGrace.Calm(__instance);
                return false;
            }
            return true;
        }
    }

    [HarmonyPatch(typeof(WindChillZone), nameof(WindChillZone.FixedUpdate))]
    private static class ZonePhysics
    {
        private static bool Prefix(WindChillZone __instance)
        {
            if (SuppressZone(__instance))
            {
                return false;
            }
            if (WeatherPhases.Handles(__instance))
            {
                WeatherPhases.Apply(__instance);
            }
            return true;
        }
    }

    /// <summary>
    /// With TFA's Apocalypse, TFA keeps every one of the game's storms quiet ("only one weather"): it
    /// skips their clock, statuses, push and updates while this says so, and switches off any that blows
    /// (<see cref="TfaSweep"/>). Between its weather events this ascent's storms run instead.
    /// </summary>
    [HarmonyPatch]
    private static class TfaHush
    {
        private static MethodBase TargetMethod()
        {
            Type quiet = Compat.Tfa.Present ? Compat.OtherMods.Find("TrueFinalAscent.FinalAscentWindStormQuiet") : null;
            return quiet != null ? AccessTools.PropertyGetter(quiet, "Hushed") : null;
        }

        private static bool Prepare() => TargetMethod() != null;

        private static void Postfix(ref bool __result)
        {
            if (__result && RunsInApocalypseBreak)
            {
                __result = false;
            }
        }
    }

    [HarmonyPatch]
    private static class TfaSweep
    {
        private static MethodBase TargetMethod()
        {
            Type storm = Compat.Tfa.Present ? Compat.OtherMods.Find("TrueFinalAscent.FinalAscentWindStorm") : null;
            return storm != null ? AccessTools.Method(storm, "HushVanilla") : null;
        }

        private static bool Prepare() => TargetMethod() != null;

        private static bool Prefix()
        {
            return !RunsInApocalypseBreak;
        }
    }

    /// <summary>The game's own storm toggles would fight the shared phases; ignore them while we drive the zone.</summary>
    [HarmonyPatch(typeof(WindChillZone), nameof(WindChillZone.RPCA_ToggleWind))]
    private static class ZoneToggle
    {
        private static bool Prefix(WindChillZone __instance)
        {
            return !SuppressZone(__instance) && !WeatherPhases.Handles(__instance);
        }
    }

}
