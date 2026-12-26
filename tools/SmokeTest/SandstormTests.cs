using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using UltimateAscent.Core;
using UltimateAscent.Features;
using UltimateAscent.Features.Weather;
using UnityEngine;
using Status = CharacterAfflictions.STATUSTYPE;

namespace UltimateAscent.SmokeTest;

/// <summary>Ascent 25's snowstorm, which by day is a sandstorm.</summary>
internal sealed partial class Runner
{
    /// <summary>
    /// "-Only citadelstorms" (25, a map with a Citadel): how far ascent 25's storms reach into it. For thousands of places one can stand at, how much of a
    /// storm the game lets through there (0 to 1); and a picture of one blowing at the most open place of each kind.
    /// </summary>
    private IEnumerator CitadelStorms()
    {
        bool there = false;
        yield return ToTheCitadel(t => there = t);
        Character local = Local;
        if (!there || !ArrowRain.Tower(out Vector3 axis, out float topRoom))
        {
            Info("the storms in the Citadel are skipped", $"no Citadel here ({Map.CurrentPlace})");
            yield break;
        }
        yield return UntilUp(local);
        Protect(true);
        foreach (LavaRising rising in LavaRising.ALL_LAVA.ToArray())
        {
            rising.enabled = false;
        }
        while (WeatherGrace.Blocking)
        {
            yield return null;
        }
        WindChillZone[] storms = FindObjectsByType<WindChillZone>(FindObjectsSortMode.None).Where(z => z.isActiveAndEnabled && WeatherPhases.IsStorm(z)).OrderBy(z => z.name).ToArray();
        Info("the storms", string.Join("; ", storms.Select(z => $"{z.name}: from {z.lightVolumeSampleThreshold_lower:0.###} of the light on, whole from {z.lightVolumeSampleThreshold_lower + z.lightVolumeSampleThreshold_margin:0.###}")));
        Info("the scout's own place", $"{local.Center:F0}, {Vector3.ProjectOnPlane(local.Center - axis, Vector3.up).magnitude:0} m from the tower's middle: {string.Join(", ", storms.Select(z => $"{z.name} {Reaches(z, local.Center):0.00}"))}");
        string Kind(Vector3 at)
        {
            float far = Vector3.ProjectOnPlane(at - axis, Vector3.up).magnitude;
            return at.y > topRoom + 12f ? "on top of the mountain" : far < 19f ? at.y > topRoom - 2f ? "in the top room" : "inside the tower" : far < 39f ? "in the ring round the tower" : "past the outer walls";
        }
        Dictionary<string, List<Vector3>> places = new Dictionary<string, List<Vector3>>();
        for (int i = 0; i < 60000; i++)
        {
            if (i % 600 == 599)
            {
                yield return null;
            }
            Vector2 aside = UnityEngine.Random.insideUnitCircle * 75f;
            Vector3 from = new Vector3(axis.x + aside.x, UnityEngine.Random.Range(local.Center.y - 5f, topRoom + 40f), axis.z + aside.y);
            // (Not out of something solid, onto ground one can stand on, with room for a scout.)
            if (Physics.CheckSphere(from, 0.5f, HelperFunctions.terrainMapMask, QueryTriggerInteraction.Ignore)
                || !Physics.Raycast(from, Vector3.down, out RaycastHit floor, 25f, HelperFunctions.terrainMapMask, QueryTriggerInteraction.Ignore) || floor.normal.y < 0.7f
                || Physics.CheckSphere(floor.point + Vector3.up * 1.2f, 0.5f, HelperFunctions.terrainMapMask, QueryTriggerInteraction.Ignore))
            {
                continue;
            }
            Vector3 stands = floor.point + Vector3.up * 1.1f;
            string kind = Kind(stands);
            if (!places.TryGetValue(kind, out List<Vector3> list))
            {
                places[kind] = list = new List<Vector3>();
            }
            list.Add(stands);
        }
        foreach ((string kind, List<Vector3> list) in places.OrderBy(p => p.Key))
        {
            Info($"storms {kind}", $"{list.Count} places; " + string.Join("; ", storms.Select(z =>
            {
                float[] open = list.Select(p => Reaches(z, p)).ToArray();
                return $"{z.name}: none of it at {open.Count(o => o <= 0f) * 100f / open.Length:0} %, some at {open.Count(o => o > 0f && o < 1f) * 100f / open.Length:0} %, all of it at {open.Count(o => o >= 1f) * 100f / open.Length:0} %";
            })));
            // Where a tornado would come up for a scout who stands there: one gets at scouts within 25 m of it.
            int asked = 0, came = 0, level = 0;
            foreach (Vector3 p in list.OrderBy(_ => UnityEngine.Random.value).Take(120))
            {
                asked++;
                if (ExtraTornadoes.Boundary.TrySpawn(p, out Vector3 whirls))
                {
                    came++;
                    level += Mathf.Abs(whirls.y - p.y) < 25f ? 1 : 0;
                }
            }
            Info($"tornadoes {kind}", $"for {asked} places: one finds ground at {came}, on the scout's own height (within 25 m) at {level}");
            yield return null;
            WindChillZone any = storms[0];
            Info($"storms {kind}, by height", string.Join(", ", list.GroupBy(p => Mathf.FloorToInt((p.y - axis.y) / 22.5f)).OrderBy(g => g.Key).Select(g => $"{g.Min(p => p.y):0}-{g.Max(p => p.y):0} m: {g.Average(p => Reaches(any, p)) * 100f:0} % of {g.Count()}")));
        }
        RealCalm(true);
        costEye = gameObject.AddComponent<FixedEye>();
        costEye.enabled = false;
        try
        {
            foreach ((string kind, List<Vector3> list) in places.OrderBy(p => p.Key))
            {
                Vector3 at = list.OrderByDescending(p => Reaches(storms.First(z => z.name == "SnowStorm"), p)).First();
                yield return HangAt(at + Vector3.up * 0.5f, Vector3.ProjectOnPlane(axis - at, Vector3.up) + Vector3.up * 0.5f);
                DayNightManager.instance.timeOfDay = 12f;
                Blow("snow", true, 300f);
                yield return new WaitForSeconds(6f);
                WindChillZone storm = A25_AllWeather.Snowstorm;
                Info($"the sandstorm {kind}", $"at {at:F0}: {storm.windPlayerFactor:0.00} of it reaches the scout (the game's own {Reaches(storm, local.Center):0.00})");
                Screenshot($"citadelstorm-{kind.Replace(' ', '-')}");
                yield return null;
                yield return null;
                Blow("snow", false, 100000f);
                yield return new WaitForSeconds(1f);
            }
        }
        finally
        {
            LandFlight();
            Destroy(costEye);
            RealCalm(false);
            Protect(true);
        }
    }

    /// <summary>How much of a storm the game lets through to a place: by the light that comes in there from the sky.</summary>
    private static float Reaches(WindChillZone zone, Vector3 at) => WindChillZone.GetWindIntensityAtPoint(at, zone.lightVolumeSampleThreshold_lower, zone.lightVolumeSampleThreshold_margin);

    private WindChillZone sandy;

    /// <summary>Ascent 25's snowstorm is snow by day too, as it was before the sandstorm.</summary>
    private void SnowByDay(bool on)
    {
        if (on)
        {
            sandy = A25_AllWeather.Snowstorm;
            AccessTools.Method(typeof(Sandstorm), "Undress").Invoke(null, null);
        }
        AccessTools.PropertySetter(typeof(A25_AllWeather), "Snowstorm").Invoke(null, new object[] { on ? null : sandy });
    }

    /// <summary>
    /// "-Only sandlook" (25): the snowstorm as it was by day, and ways for the sandstorm to look, from the same places: "sand-place-view-way".
    /// </summary>
    private IEnumerator SandLook()
    {
        if (!Rules.Enabled(Lvl.AllWeather))
        {
            Info("the sandstorm's looks are skipped", $"testing ascent {target}");
            yield break;
        }
        Character local = Local;
        Protect(true);
        yield return UntilUp(local);
        while (WeatherGrace.Blocking)
        {
            yield return null;
        }
        RealCalm(true);
        float savedTime = DayNightManager.instance.timeOfDay;
        costEye = gameObject.AddComponent<FixedEye>();
        costEye.enabled = false;
        bool going = true;
        IEnumerator Noon()
        {
            while (going)
            {
                DayNightManager.instance.timeOfDay = 12f;
                yield return null;
            }
        }
        StartCoroutine(Noon());
        ParticleSystem dust = null;
        Material dustLook = null;
        try
        {
            foreach (Segment segment in new[] { Segment.Beach, Segment.Tropics, Segment.Alpine, Segment.Caldera })
            {
                if (segment != Segment.Beach)
                {
                    costEye.enabled = false;
                    MapHandler.JumpToSegment(segment);
                    yield return new WaitForSeconds(8f);
                    yield return UntilUp(local);
                    Protect(true);
                }
                Blow("snow", true, 300f);
                yield return new WaitForSeconds(5f);
                string where = Map.CurrentPlace.ToString();
                ParticleSystem grains = Sandstorm.Grains;
                Material look = Sandstorm.Look;
                Check($"the sandstorm blows by day ({where}, 25)", grains != null && look != null && Sandstorm.Share == 1f && grains.particleCount > 100,
                    $"share {Sandstorm.Share:0.00}, by day {Sandstorm.ByDay}, {(grains != null ? grains.particleCount : -1)} of sand, {Sandstorm.Flakes?.Sum(f => f.particleCount) ?? -1} of snow; "
                    + (look != null ? $"its look: texture {look.GetTexture("_Texture")?.name} x{look.GetTextureScale("_Texture")}, cut {look.GetFloat("_Cuttof"):0.###}, grey {look.GetFloat("_MixToGray"):0.##}, sun {look.GetFloat("_SunPower"):0.#}, value {look.GetFloat("_Value"):0.##}" : "no look"));
                if (grains == null || look == null)
                {
                    yield break;
                }
                if (dust == null)
                {
                    // Clouds of dust: big soft puffs of the same storm.
                    Material soft = (Material)AccessTools.Field(typeof(StormFactory), "windMaterial").GetValue(null);
                    if (soft != null)
                    {
                        dust = Instantiate(grains, grains.transform.parent);
                        dust.name = "UltimateAscent Dust";
                        dustLook = new Material(soft) { name = "SmokeTest dust (snow)" };
                        dust.GetComponent<ParticleSystemRenderer>().sharedMaterial = dustLook;
                        ParticleSystem.MainModule all = dust.main;
                        all.simulationSpeed = 4f;
                        all.startSize = new ParticleSystem.MinMaxCurve(12f, 26f);
                        dust.Play();
                    }
                    Info("dust", dust != null ? "made from the wind's look" : "no wind's look on this map");
                }
                Color sand = new Color(0.802f, 0.583f, 0.306f, 1f);
                void Set(float cut, float gray, float value, Color tint, float scale, float stretch, float small, float big, Color dark, Color light, Color haze, float dustAlpha, float dustRate)
                {
                    look.SetFloat("_Cuttof", cut);
                    look.SetFloat("_MixToGray", gray);
                    look.SetFloat("_Value", value);
                    look.SetColor("_Tint", tint);
                    look.SetTextureScale("_Texture", Vector2.one * scale);
                    ParticleSystemRenderer drawn = grains.GetComponent<ParticleSystemRenderer>();
                    drawn.renderMode = stretch > 1f ? ParticleSystemRenderMode.Stretch : ParticleSystemRenderMode.Billboard;
                    drawn.lengthScale = stretch;
                    drawn.velocityScale = 0f;
                    ParticleSystem.MainModule all = grains.main;
                    all.startSize = new ParticleSystem.MinMaxCurve(small, big);
                    all.startColor = new ParticleSystem.MinMaxGradient(dark, light);
                    Sandstorm.Haze.windTint = haze;
                    if (dust != null)
                    {
                        dustLook.SetColor("_Tint", new Color(sand.r, sand.g, sand.b, dustAlpha));
                        dustLook.SetFloat("_Value", 1.2f);
                        dustLook.SetFloat("_MixToGray", 0.6f);
                        ParticleSystem.EmissionModule emission = dust.emission;
                        emission.rateOverTimeMultiplier = dustRate;
                    }
                }
                Vector2 own = Sandstorm.Flakes[0].GetComponent<ParticleSystemRenderer>().sharedMaterial.GetTextureScale("_Texture");
                Color white = Color.white, brown = new Color(0.5f, 0.42f, 0.36f, 1f), pale = new Color(1f, 0.93f, 0.82f, 1f);
                (string name, Action set)[] ways =
                {
                    ("1plain", () => Set(0.32f, 0.8f, 1f, sand, own.x, 1f, 10f, 15f, white, white, sand, 0f, 0f)),
                    ("2bright", () => Set(0.32f, 0.8f, 1.35f, sand, own.x, 2.5f, 8f, 12f, white, white, sand, 0f, 0f)),
                    ("3mixed", () => Set(0.25f, 0.8f, 1.2f, sand, own.x * 1.5f, 3f, 8f, 13f, brown, pale, new Color(0.72f, 0.54f, 0.31f), 0f, 0f)),
                    ("4fine", () => Set(0.2f, 0.8f, 1.2f, sand, own.x * 2f, 4f, 8f, 13f, brown, pale, new Color(0.80f, 0.60f, 0.36f), 0f, 0f)),
                    ("5dust", () => Set(0.25f, 0.8f, 1.2f, sand, own.x * 1.5f, 3f, 8f, 13f, brown, pale, new Color(0.76f, 0.57f, 0.34f), 0.22f, 20f)),
                    ("6dustmore", () => Set(0.25f, 0.8f, 1.2f, sand, own.x * 1.5f, 3f, 8f, 13f, brown, pale, new Color(0.76f, 0.57f, 0.34f), 0.5f, 40f)),
                };
                Vector3 eye = local.Head + Vector3.up * 0.6f;
                (string name, Vector3 along)[] views = { ("up", new Vector3(0.25f, 0.12f, 1f)), ("across", new Vector3(1f, 0.05f, 0.3f)) };
                foreach ((string view, Vector3 along) in views)
                {
                    costEye.At = eye;
                    costEye.To = eye + along.normalized * 10f;
                    costEye.enabled = true;
                    foreach ((string way, Action set) in ways)
                    {
                        set();
                        yield return new WaitForSeconds(1f);
                        Screenshot($"sand-{where}-{view}-{way}");
                        yield return null;
                        yield return null;
                    }
                    // The snowstorm as it was by day.
                    SnowByDay(true);
                    if (dust != null)
                    {
                        ParticleSystem.EmissionModule emission = dust.emission;
                        emission.rateOverTimeMultiplier = 0f;
                    }
                    yield return new WaitForSeconds(1f);
                    Screenshot($"sand-{where}-{view}-0snow");
                    yield return null;
                    yield return null;
                    SnowByDay(false);
                    yield return new WaitForSeconds(4.5f);
                    grains = Sandstorm.Grains;
                    look = Sandstorm.Look;
                }
                Blow("snow", false, 100000f);
                yield return new WaitForSeconds(1f);
            }
        }
        finally
        {
            going = false;
            Destroy(costEye);
            if (dust != null)
            {
                Destroy(dust.gameObject);
            }
            DayNightManager.instance.timeOfDay = savedTime;
            RealCalm(false);
        }
    }

    /// <summary>
    /// "-Only sandstorm" (25): in every place of the map ascent 25's snowstorm is a sandstorm by day and a snowstorm at night, but in the Alps, where
    /// it snows by day too; what it puts on the bar is what it did. One that blows at dusk turns within 4 s, as its heat turns into cold.
    /// With "sandwas" too: by day a picture of each place as it is, and one as it was. With "part2" and the like: only these parts of the mountain.
    /// </summary>
    private IEnumerator SandstormCheck()
    {
        if (!Rules.Enabled(Lvl.AllWeather))
        {
            Info("ascent 25's sandstorm is skipped", $"testing ascent {target}");
            yield break;
        }
        Character local = Local;
        Protect(true);
        yield return UntilUp(local);
        while (WeatherGrace.Blocking)
        {
            yield return null;
        }
        RealCalm(true);
        float savedTime = DayNightManager.instance.timeOfDay;
        float hour = 12f;
        bool going = true;
        IEnumerator Clock()
        {
            while (going)
            {
                if (hour >= 0f)
                {
                    DayNightManager.instance.timeOfDay = hour;
                }
                yield return null;
            }
        }
        StartCoroutine(Clock());
        costEye = gameObject.AddComponent<FixedEye>();
        costEye.enabled = false;
        Action calm = CalmForMeasuring();
        int Flying(ParticleSystem[] all) => all == null ? -1 : all.Where(p => p != null).Sum(p => p.particleCount);
        string Hue(Color c) => $"({c.r:0.00}, {c.g:0.00}, {c.b:0.00})";
        try
        {
            Segment?[] parts = { Segment.Beach, Segment.Tropics, Segment.Alpine, Segment.Caldera, Segment.TheKiln, null };
            Segment?[] only = parts.Where(p => p != null && AskedFor("part" + (int)p.Value)).ToArray();
            foreach (Segment? segment in only.Length > 0 ? only : parts)
            {
                costEye.enabled = false;
                LandFlight();
                Protect(true);
                if (segment == null)
                {
                    Transform summit = PeakHill.Summit();
                    if (summit == null || !Physics.Raycast(summit.position + Vector3.up * 80f, Vector3.down, out RaycastHit top, 200f, HelperFunctions.terrainMapMask))
                    {
                        Fail("the Peak's summit");
                        continue;
                    }
                    yield return WarpOnto(top.point + Vector3.up * 1.5f);
                }
                else if (segment != Segment.Beach)
                {
                    MapHandler.JumpToSegment(segment.Value);
                    yield return new WaitForSeconds(8f);
                    yield return UntilUp(local);
                    Protect(true);
                    foreach (LavaRising rising in LavaRising.ALL_LAVA.ToArray())
                    {
                        rising.enabled = false;
                    }
                }
                Place place = Map.CurrentPlace;
                string where = segment == null ? "on the Peak" : "in the " + place;
                bool upper = A25_AllWeather.UpperMountain(place);
                yield return HangAt(local.Center + Vector3.up * 1.5f, new Vector3(0.25f, 0.12f, 1f));
                foreach (bool night in new[] { false, true })
                {
                    hour = night ? 23f : 12f;
                    yield return new WaitForSeconds(1f);
                    Blow("snow", true, 300f);
                    // (Its cold and its heat build up over its first 5 s.)
                    yield return new WaitForSeconds(6f);
                    WindChillZone zone = A25_AllWeather.Snowstorm;
                    bool sand = !night && place != Place.Alpine;
                    string named = $"{(night ? "at night" : "by day")} {where}";
                    int grains = Flying(new[] { Sandstorm.Grains }), flakes = Flying(Sandstorm.Flakes);
                    Color haze = Sandstorm.Haze != null ? Sandstorm.Haze.windTint : Color.clear;
                    Check($"ascent 25's storm is a {(sand ? "sandstorm" : "snowstorm")} {named} (25)", zone != null && zone.windActive && Sandstorm.Share == (sand ? 1f : 0f)
                        && (sand ? grains > 100 && flakes == 0 : flakes > 100 && grains == 0) && (haze == Sandstorm.HazeOfSnow) != sand,
                        $"{grains} of sand and {flakes} of snow in the air, its haze {Hue(haze)} (the snowstorm's {Hue(Sandstorm.HazeOfSnow)})");
                    Protect(false);
                    ClearStatuses(Afflictions);
                    Meter hot = new Meter(Status.Hot), cold = new Meter(Status.Cold);
                    float exposure = 0f;
                    int looks = 0;
                    for (float until = Time.time + 4f; Time.time < until;)
                    {
                        exposure += zone != null ? zone.windPlayerFactor : 0f;
                        looks++;
                        yield return null;
                    }
                    hot.Stop();
                    cold.Stop();
                    Protect(true);
                    exposure /= Mathf.Max(looks, 1);
                    // The rule: 1 a second outside the Alps and 7 in them; as heat by day but in the Alps, else a fifth more as cold; nothing from the Caldera and the Gloom on.
                    bool chills = night || place == Place.Alpine;
                    float a = exposure * (place == Place.Alpine ? 0.07f : 0.01f) * 100f;
                    float wantsHot = upper || chills ? 0f : a * A15_StrongerAilments.Factor(Status.Hot), wantsCold = upper || !chills ? 0f : a * 1.2f * A15_StrongerAilments.Factor(Status.Cold);
                    float hots = hot.Total * 100f / hot.Seconds, colds = cold.Total * 100f / cold.Seconds;
                    Check($"and it does to a scout what the rule says {named} (18, 25)", Mathf.Abs(hots - wantsHot) <= 0.1f + wantsHot * 0.1f && Mathf.Abs(colds - wantsCold) <= 0.1f + wantsCold * 0.1f,
                        $"{hots:0.00} heat and {colds:0.00} cold a second (the rule: {wantsHot:0.00} and {wantsCold:0.00} at exposure {exposure:0.00})");
                    Screenshot($"storm-{place}{(segment == null ? "-top" : "")}-{(night ? "night" : "day")}");
                    yield return null;
                    yield return null;
                    if (sand && AskedFor("sandways"))
                    {
                        yield return SandWays($"{place}{(segment == null ? "-top" : "")}");
                    }
                    if (sand && AskedFor("sandwas"))
                    {
                        // As it is, and from the same spot as it was: snow by day.
                        yield return new WaitForSeconds(2f);
                        Screenshot($"storm-{place}{(segment == null ? "-top" : "")}-day-now");
                        yield return null;
                        yield return null;
                        SnowByDay(true);
                        yield return new WaitForSeconds(1f);
                        Screenshot($"storm-{place}{(segment == null ? "-top" : "")}-day-was");
                        yield return null;
                        yield return null;
                        SnowByDay(false);
                        yield return new WaitForSeconds(Sandstorm.TurnSeconds + 0.5f);
                    }
                    if (segment == Segment.Beach && !night)
                    {
                        yield return DuskInTheStorm(h => hour = h);
                    }
                    Blow("snow", false, 100000f);
                    yield return new WaitForSeconds(1f);
                    Check($"and nothing of it is left once it is over, {named} (25)", Flying(new[] { Sandstorm.Grains }) == 0 && Flying(Sandstorm.Flakes) == 0,
                        $"{Flying(new[] { Sandstorm.Grains })} of sand, {Flying(Sandstorm.Flakes)} of snow");
                }
            }
        }
        finally
        {
            going = false;
            calm();
            LandFlight();
            Destroy(costEye);
            DayNightManager.instance.timeOfDay = savedTime;
            RealCalm(false);
            Protect(true);
        }
    }

    /// <summary>"-Only sandstorm,sandways": colours for the sand and its haze, each in a picture of the same place ("sandways-place-colour").</summary>
    private IEnumerator SandWays(string where)
    {
        Material look = Sandstorm.Look;
        ParticleSystem grains = Sandstorm.Grains;
        ParticleSystemRenderer drawn = grains.GetComponent<ParticleSystemRenderer>();
        ParticleSystem.MainModule all = grains.main;
        ParticleSystem.MinMaxGradient ownColour = all.startColor;
        Color ownTint = look.GetColor("_Tint"), ownHaze = Sandstorm.Haze.windTint, white = Color.white, brown = new Color(0.45f, 0.33f, 0.25f, 1f);
        float ownValue = look.GetFloat("_Value"), ownLength = drawn.lengthScale;
        foreach ((string name, Color tint, float value, Color dark, float length, Color haze) in new[]
        {
            ("1deep", new Color(1f, 0.55f, 0.2f), 1.2f, white, 2.5f, new Color(0.84f, 0.55f, 0.29f)),
            ("2deeper", new Color(0.9f, 0.42f, 0.1f), 1.1f, white, 2.5f, new Color(0.86f, 0.52f, 0.26f)),
            ("3mix", new Color(1f, 0.62f, 0.28f), 1.35f, brown, 2.5f, new Color(0.78f, 0.53f, 0.30f)),
            ("4mixlong", new Color(1f, 0.55f, 0.2f), 1.35f, brown, 3.5f, new Color(0.90f, 0.60f, 0.34f)),
        })
        {
            look.SetColor("_Tint", new Color(tint.r, tint.g, tint.b, 1f));
            look.SetFloat("_Value", value);
            all.startColor = new ParticleSystem.MinMaxGradient(dark, white);
            drawn.lengthScale = length;
            Sandstorm.Haze.windTint = haze;
            yield return new WaitForSeconds(1f);
            Screenshot($"sandways-{where}-{name}");
            yield return null;
            yield return null;
        }
        look.SetColor("_Tint", ownTint);
        look.SetFloat("_Value", ownValue);
        all.startColor = ownColour;
        drawn.lengthScale = ownLength;
        Sandstorm.Haze.windTint = ownHaze;
    }

    /// <summary>The sandstorm blowing as the night falls: it turns into snow within 4 s, from the moment its heat turns into cold on.</summary>
    private IEnumerator DuskInTheStorm(Action<float> clock)
    {
        clock(-1f);
        DayNightManager.instance.timeOfDay = DayNightManager.instance.dayEnd - 0.05f;
        Protect(false);
        float nightAt = float.NaN, begins = float.NaN, whole = float.NaN, lastHeat = float.NaN, firstCold = float.NaN;
        int both = 0;
        for (float from = Time.time; Time.time - from < 25f && !(Time.time - whole > 2f);)
        {
            // (Cold melts the heat on the bar first.)
            ClearStatuses(Afflictions);
            Meter hot = new Meter(Status.Hot), cold = new Meter(Status.Cold);
            yield return null;
            hot.Stop();
            cold.Stop();
            float now = Time.time;
            nightAt = float.IsNaN(nightAt) && Map.IsNight ? now : nightAt;
            begins = float.IsNaN(begins) && Sandstorm.Share < 1f ? now : begins;
            whole = float.IsNaN(whole) && Sandstorm.Share <= 0f ? now : whole;
            lastHeat = hot.Total > 0f ? now : lastHeat;
            firstCold = float.IsNaN(firstCold) && cold.Total > 0f ? now : firstCold;
            both += Sandstorm.Grains.particleCount > 20 && Sandstorm.Flakes.Sum(f => f.particleCount) > 20 ? 1 : 0;
            if (float.IsNaN(whole) && now - begins > 1.9f && now - begins < 2.1f)
            {
                Screenshot("storm-dusk-halfway");
            }
        }
        Protect(true);
        Check("a sandstorm that blows as the night falls turns into snow within 4 s, from when its heat turns into cold on (25)", Mathf.Abs(begins - nightAt) < 0.2f && Mathf.Abs(firstCold - nightAt) < 0.3f
            && Mathf.Abs(lastHeat - nightAt) < 0.3f && Mathf.Abs(whole - begins - Sandstorm.TurnSeconds) < 0.3f && both > 30,
            $"night fell: the last heat {lastHeat - nightAt:+0.00;-0.00} s, the first cold {firstCold - nightAt:+0.00;-0.00} s, the turn began {begins - nightAt:+0.00;-0.00} s and took {whole - begins:0.0} s, {both} frames with both");
        clock(12f);
        yield return new WaitForSeconds(5f);
        Check("and back into sand by day (25)", Sandstorm.Share == 1f, $"share {Sandstorm.Share:0.00}");
    }
}
