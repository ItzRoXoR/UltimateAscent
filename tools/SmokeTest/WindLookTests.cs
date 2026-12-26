using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using UltimateAscent.Core;
using UltimateAscent.Features;
using UltimateAscent.Features.Weather;
using UnityEngine;
using UnityEngine.Rendering;
using Zorro.Core;

namespace UltimateAscent.SmokeTest;

internal sealed partial class Runner
{
    /// <summary>
    /// "-Only windlook" (25): the wind the mod makes for maps without the Roots looks and sounds like the game's own. Of each storm this map has itself one is
    /// made too, and every setting of the two is compared. On a map with the Roots (142) pictures of both winds are taken from one spot; on one without (143)
    /// pictures of the made one in the open, as it was and as it is. Then on both pictures inside the Citadel or the Kiln.
    /// </summary>
    private IEnumerator WindLook()
    {
        if (!Rules.Enabled(Lvl.AllWeather))
        {
            Info("the look of ascent 25's wind is skipped", $"testing ascent {target}");
            yield break;
        }
        Character local = Local;
        Protect(true);
        yield return UntilUp(local);
        while (WeatherGrace.Blocking)
        {
            yield return null;
        }
        MapHandler map = Singleton<MapHandler>.Instance;
        MapHandler.JumpToSegment(Segment.Tropics);
        yield return new WaitForSeconds(8f);
        yield return UntilUp(local);
        Protect(true);
        RealCalm(true);
        foreach (LavaRising rising in LavaRising.ALL_LAVA.ToArray())
        {
            rising.enabled = false;
        }
        costEye = gameObject.AddComponent<FixedEye>();
        costEye.enabled = false;
        float savedTime = DayNightManager.instance.timeOfDay, hour = 12f;
        bool going = true;
        IEnumerator Clock()
        {
            while (going)
            {
                DayNightManager.instance.timeOfDay = hour;
                yield return null;
            }
        }
        StartCoroutine(Clock());
        Action calm = CalmForMeasuring();
        WindDebris.OnlySent = true;
        WindChillZone Storm(string name) => FindObjectsByType<WindChillZone>(FindObjectsSortMode.None).FirstOrDefault(z => z.isActiveAndEnabled && z.name == name);
        // (Its picture may hang by itself: see OwnTrees.)
        StormVisual PictureOf(WindChillZone storm) => storm == null ? null : FindObjectsByType<StormVisual>(FindObjectsInactive.Include, FindObjectsSortMode.None).FirstOrDefault(v => v.zone == storm);
        ParticleSystem Flying(StormVisual picture) => picture.part.FirstOrDefault(p => p != null && p.name == "Broad Wind") ?? picture.part.First(p => p != null);
        // (Of each kind only one storm blows, the one ascent 25 has chosen.)
        HashSet<WindChillZone> chosen = (HashSet<WindChillZone>)AccessTools.Field(typeof(A25_AllWeather), "chosen").GetValue(null);
        List<WindChillZone> created = (List<WindChillZone>)AccessTools.Field(typeof(A25_AllWeather), "created").GetValue(null);
        WindChillZone made = null;
        // (And this one is heard: as if the scout had just come into the climb and found none.)
        void Hear(WindChillZone storm)
        {
            AccessTools.PropertySetter(typeof(A25_AllWeather), "Windstorm").Invoke(null, new object[] { storm });
            local.refs.animations.stormAudio.windVisual = null;
        }
        Harmony quiet = new Harmony("UltimateAscent.SmokeTest.windlook");
        quiet.CreateClassProcessor(typeof(NoArrowTraps)).Patch();
        try
        {
            WindChillZone here = Storm("WindStorm");
            StormVisual its = PictureOf(here);
            bool roots = Map.CurrentPlace == Place.Roots;
            Info("the wind of this map", here == null ? "none" : $"{HierarchyPath(here.transform)}, {(roots ? "the game's own" : "made by the mod")}; in the {Map.CurrentPlace}");
            if (here == null || its == null)
            {
                Fail("a wind on this map");
                yield break;
            }
            // (High up in the open, away from what stands about, looking past the mountain.)
            Vector3 high = local.Center + Vector3.up * 14f;
            for (int tries = 0; tries < 300 && Physics.CheckSphere(high, 7f, HelperFunctions.terrainMapMask, QueryTriggerInteraction.Ignore); tries++)
            {
                high = local.Center + Vector3.up * UnityEngine.Random.Range(10f, 24f) + Vector3.ProjectOnPlane(UnityEngine.Random.insideUnitSphere * 25f, Vector3.up);
            }
            yield return HangAt(high, new Vector3(0.45f, 0.02f, 1f));

            // Of every storm this map has itself, one made like those for the maps without it.
            foreach ((string name, StormKind kind) in new[] { ("RainStorm", StormKind.Rain), ("SnowStorm", StormKind.Snow), ("WindStorm", StormKind.Wind) })
            {
                WindChillZone own = Storm(name);
                if (own == null || A25_AllWeather.IsCreated(own))
                {
                    Info($"the {name} of this map", own == null ? "none" : "made by the mod");
                    continue;
                }
                if (kind == StormKind.Snow)
                {
                    // (By day it is ascent 25's sandstorm.)
                    hour = 23f;
                    yield return new WaitForSeconds(6f);
                }
                WindChillZone other = StormFactory.Create(kind, map.transform);
                StormVisual real = PictureOf(own), copy = other.GetComponentInChildren<StormVisual>(true);
                // (Begun like the other: what ascent 25 and Smoother Game change of a storm, they change of both.)
                created.Add(other);
                chosen.Remove(own);
                chosen.Add(other);
                other.gameObject.SetActive(true);
                yield return new WaitForSeconds(1.5f);
                chosen.Remove(other);
                chosen.Add(own);
                for (float until = Time.time + 10f; Time.time < until && !StormFactory.Dressed;)
                {
                    yield return null;
                }
                List<string> differs = new List<string>();
                Compare(Flying(real), Flying(copy), differs);
                FogConfig haze = real.GetComponentInParent<FogConfig>(true), ours = copy.GetComponentInParent<FogConfig>(true);
                foreach (FieldInfo field in typeof(FogConfig).GetFields(BindingFlags.Public | BindingFlags.Instance).Where(f => f.Name != "zone"))
                {
                    Same("haze." + field.Name, field.GetValue(haze), field.GetValue(ours), differs);
                }
                foreach (string value in new[] { "useWindChillZoneIntensity", "windchillZoneMult", "windParticleMult", "usePhotosensitiveMode", "stormType", "tag" })
                {
                    if (value == "windchillZoneMult" && !real.useWindChillZoneIntensity && !copy.useWindChillZoneIntensity)
                    {
                        continue;
                    }
                    Same("picture." + value, Traverse.Create(real).Field(value).GetValue() ?? Traverse.Create(real).Property(value).GetValue(), Traverse.Create(copy).Field(value).GetValue() ?? Traverse.Create(copy).Property(value).GetValue(), differs);
                }
                foreach (string value in new[] { "grabStaminaMultiplierDuringWind", "lightVolumeSampleThreshold_lower", "lightVolumeSampleThreshold_margin", "statusType", "forceRadius", "delayBeforeForce", "ragdolledWindForceMult",
                    "windMovesItems", "statusApplicationPerSecond", "windForce", "setSlippy", "windIntensityCurve", "useIntensityCurve", "useRaycast", "maxRaycastDistance", "minRaycastDistance", "disableIfSettingDisabled" })
                {
                    FieldInfo field = AccessTools.Field(typeof(WindChillZone), value);
                    if (field != null && (value != "windIntensityCurve" || own.useIntensityCurve || other.useIntensityCurve))
                    {
                        Same("zone." + value, field.GetValue(own), field.GetValue(other), differs);
                    }
                }
                Check($"a {name} made by the mod has the game's own settings, every one (25)", differs.Count == 0, (differs.Count == 0 ? "particles, material, haze and force" : string.Join("; ", differs)) + $"; the game's has {real.part.Length} kinds of particles: "
                    + string.Join(", ", real.part.Select(p => p == null ? "none" : $"{p.name} {(p.gameObject.activeInHierarchy ? "on" : "off")}")) + $"; a pane before the camera: {(real.quadRend == null ? "none" : real.quadRend.name + " " + real.quadRend.sharedMaterial.name)}");
                if (kind == StormKind.Rain)
                {
                    // The game's rain, the one made here as it was up to 1.7.0, and as it is now.
                    foreach (string look in new[] { "own", "was", "made" })
                    {
                        StormVisual shown = look == "own" ? real : copy, hidden = look == "own" ? copy : real;
                        chosen.Remove(look == "own" ? other : own);
                        chosen.Add(look == "own" ? own : other);
                        shown.enabled = true;
                        hidden.enabled = false;
                        foreach (Renderer drawnBy in hidden.part.Select(p => p.GetComponent<Renderer>()).Append(hidden.quadRend).Where(r => r != null))
                        {
                            drawnBy.forceRenderingOff = true;
                        }
                        foreach (Renderer drawnBy in shown.part.Select(p => p.GetComponent<Renderer>()).Append(shown.quadRend).Where(r => r != null))
                        {
                            drawnBy.forceRenderingOff = false;
                        }
                        ParticleSystemRenderer drops = Flying(copy).GetComponent<ParticleSystemRenderer>();
                        Material nowLook = drops.sharedMaterial;
                        Texture nowHaze = ours.windTexture;
                        if (look == "was")
                        {
                            drops.sharedMaterial = new Material(nowLook);
                            drops.sharedMaterial.SetTexture("_Texture", ((GameObject)AccessTools.Field(typeof(StormFactory), "particlesPrefab").GetValue(null)).GetComponent<ParticleSystemRenderer>().sharedMaterial.GetTexture("_Texture"));
                            ours.windTexture = (Texture)AccessTools.Field(typeof(StormFactory), "fogTexture").GetValue(null);
                        }
                        Blow("rain", true, 300f + UnityEngine.Random.value);
                        yield return new WaitForSeconds(9f);
                        Time.captureDeltaTime = 1f / 60f;
                        for (int i = 1; i <= 4; i++)
                        {
                            Screenshot($"rain-{look}-{i}");
                            yield return null;
                        }
                        yield return null;
                        Time.captureDeltaTime = 0f;
                        Blow("rain", false, 100000f);
                        yield return new WaitForSeconds(6f);
                        drops.sharedMaterial = nowLook;
                        ours.windTexture = nowHaze;
                    }
                    chosen.Remove(other);
                    chosen.Add(own);
                    real.enabled = true;
                    foreach (Renderer drawnBy in real.part.Select(p => p.GetComponent<Renderer>()).Append(real.quadRend).Where(r => r != null))
                    {
                        drawnBy.forceRenderingOff = false;
                    }
                }
                if (kind == StormKind.Wind)
                {
                    made = other;
                }
                else
                {
                    created.Remove(other);
                    Destroy(other.gameObject);
                }
                hour = 12f;
            }
            if (roots && made != null)
            {
                StormVisual copy = PictureOf(made);
                Check("the made wind has got the game's own look out of the game's files (25)", StormFactory.Dressed, $"after {Time.time:0} s: material {Flying(copy).GetComponent<ParticleSystemRenderer>().trailMaterial.GetTexture("_Texture")?.name}, haze {copy.fogConfig.windTexture?.name}");

                // One after the other from the same spot.
                foreach ((string name, StormVisual shown, StormVisual hidden) in new[] { ("own", its, copy), ("made", copy, its) })
                {
                    WindChillZone blows = shown == copy ? made : here;
                    chosen.Remove(shown == copy ? here : made);
                    chosen.Add(blows);
                    Hear(blows);
                    hidden.enabled = false;
                    foreach (ParticleSystem part in hidden.part.Where(p => p != null))
                    {
                        part.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
                        part.GetComponent<Renderer>().forceRenderingOff = true;
                    }
                    shown.enabled = true;
                    foreach (ParticleSystem part in shown.part.Where(p => p != null))
                    {
                        part.GetComponent<Renderer>().forceRenderingOff = false;
                    }
                    if (shown.quadRend != null)
                    {
                        shown.quadRend.forceRenderingOff = false;
                    }
                    if (hidden.quadRend != null)
                    {
                        hidden.quadRend.forceRenderingOff = true;
                    }
                    yield return GustPictures($"wind-{name}");
                }
                if (its.quadRend != null)
                {
                    // The pane before the camera the game's own has besides, which the made one lacks: whether it draws anything.
                    copy.enabled = false;
                    its.enabled = true;
                    chosen.Remove(made);
                    chosen.Add(here);
                    Hear(here);
                    Blow("wind", true, NextGust());
                    yield return new WaitForSeconds(4f);
                    yield return SameFrom("the Roots in the wind", new List<(string, Vector3, Vector3)> { ("ahead", costEye.At, costEye.To) }, game => its.quadRend.forceRenderingOff = !game, "the wind without its pane before the camera");
                    its.quadRend.forceRenderingOff = false;
                    Blow("wind", false, 100000f);
                    yield return new WaitForSeconds(4f);
                }
            }
            else
            {
                ParticleSystem flying = Flying(its);
                ParticleSystemRenderer drawn = flying.GetComponent<ParticleSystemRenderer>();
                Check("the wind has got the game's own look out of the game's files (25)", StormFactory.Dressed && drawn.maxParticleSize == 0f, $"material {drawn.trailMaterial.GetTexture("_Texture")?.name}, haze {its.fogConfig.windTexture?.name}");

                // As it was up to 1.7.0.
                Material look = drawn.trailMaterial, was = new Material(look);
                was.SetTexture("_Texture", (Texture2D)AccessTools.Method(typeof(StormFactory), "CloudNoise").Invoke(null, null));
                foreach (string value in new[] { "_CavityMapBlend", "_DepthFadeBlend", "_SurfaceDepthBlend" })
                {
                    was.SetFloat(value, 0f);
                }
                Texture haze = its.fogConfig.windTexture;
                ParticleSystem.ColorOverLifetimeModule fades = flying.colorOverLifetime;
                ParticleSystem.MinMaxGradient fade = fades.color;
                Gradient late = new Gradient();
                late.SetKeys(fade.gradient.colorKeys, new[] { new GradientAlphaKey(0f, 0f), new GradientAlphaKey(1f, 0.1706f), new GradientAlphaKey(1f, 0.7706f), new GradientAlphaKey(0f, 1f) });
                drawn.maxParticleSize = 5f;
                drawn.sharedMaterial = drawn.trailMaterial = was;
                fades.color = new ParticleSystem.MinMaxGradient(late);
                its.fogConfig.windTexture = (Texture)AccessTools.Field(typeof(StormFactory), "fogTexture").GetValue(null);
                yield return GustPictures("wind-was");
                drawn.maxParticleSize = 0f;
                drawn.sharedMaterial = drawn.trailMaterial = look;
                fades.color = fade;
                its.fogConfig.windTexture = haze;
                yield return GustPictures("wind-now");
            }
            if (made != null)
            {
                chosen.Remove(made);
                created.Remove(made);
                chosen.Add(here);
                Hear(here);
                Destroy(made.gameObject);
                its.enabled = true;
                foreach (ParticleSystem part in its.part.Where(p => p != null))
                {
                    part.GetComponent<Renderer>().forceRenderingOff = false;
                }
            }

            // Inside.
            costEye.enabled = false;
            LandFlight();
            if (map.BiomeIsPresent(Biome.BiomeType.Swamp))
            {
                yield return ToTheCitadel(_ => { });
            }
            else
            {
                MapHandler.JumpToSegment(Segment.TheKiln);
                yield return new WaitForSeconds(8f);
            }
            yield return UntilUp(local);
            Protect(true);
            foreach (LavaRising rising in LavaRising.ALL_LAVA.ToArray())
            {
                rising.enabled = false;
            }
            Vector3 middle;
            bool tower = ArrowRain.Tower(out middle, out _);
            if (!tower && !KilnAsh.Shaft(out middle, out _))
            {
                Fail("the Citadel or the Kiln");
                yield break;
            }
            Vector3[] spots = tower ? new[] { new Vector3(middle.x + 6f, 960f, middle.z), new Vector3(middle.x, 1010f, middle.z - 29f) } : new[] { new Vector3(0f, 1121f, 2062f), new Vector3(26f, 984f, 2001f) };
            for (int i = 0; i < spots.Length; i++)
            {
                Vector3 at = spots[i];
                // (Somewhere with room round it.)
                for (int tries = 0; tries < 200 && Physics.CheckSphere(at, 2f, HelperFunctions.terrainMapMask, QueryTriggerInteraction.Ignore); tries++)
                {
                    at = spots[i] + UnityEngine.Random.insideUnitSphere * 8f;
                }
                yield return HangAt(at, Vector3.ProjectOnPlane(middle - at, Vector3.up).normalized + Vector3.up * 0.15f);
                yield return GustPictures($"wind-inside{i + 1}", 8, 0.6f);
            }
        }
        finally
        {
            going = false;
            quiet.UnpatchSelf();
            Time.captureDeltaTime = 0f;
            WindDebris.OnlySent = false;
            DayNightManager.instance.timeOfDay = savedTime;
            if (made != null)
            {
                chosen.Remove(made);
                created.Remove(made);
                Destroy(made.gameObject);
            }
            calm();
            LandFlight();
            Destroy(costEye);
            RealCalm(false);
            Protect(true);
        }
    }

    /// <summary>Pictures of a gust at its height, a sixtieth of a second apart or more, and how it sounds; then calm again.</summary>
    private IEnumerator GustPictures(string name, int pictures = 4, float apart = 0f)
    {
        StormAudio sound = Local.refs.animations.stormAudio;
        float before = sound.loopWind.loop.volume;
        Blow("wind", true, NextGust());
        yield return new WaitForSeconds(apart > 0f ? 4.8f : 6f);
        AudioSource loop = sound.loopWind.loop;
        Check($"{name}: the wind is heard (25)", loop.isPlaying && loop.volume > 0.15f, $"it goes by {(sound.windVisual == null ? "no wind" : sound.windVisual.zone == null ? "one without a storm" : HierarchyPath(sound.windVisual.zone.transform))}; the loop {(loop.clip == null ? "without a sound" : loop.clip.name)} "
            + $"at {loop.volume:0.000} (before the gust {before:0.000}), {(loop.isPlaying ? "playing" : "not playing")}; the storm's {sound.loopStorm.loop.volume:0.000}");
        Time.captureDeltaTime = apart > 0f ? 0f : 1f / 60f;
        for (int i = 1; i <= pictures; i++)
        {
            Screenshot($"{name}-{i}");
            yield return apart > 0f ? new WaitForSeconds(apart) : null;
        }
        yield return null;
        Time.captureDeltaTime = 0f;
        Blow("wind", false, 100000f);
        yield return new WaitForSeconds(4f);
    }

    /// <summary>Every setting of two particle systems, of what draws them and of its material: what is not the same.</summary>
    private static void Compare(ParticleSystem own, ParticleSystem made, List<string> differs)
    {
        foreach (PropertyInfo part in typeof(ParticleSystem).GetProperties(BindingFlags.Public | BindingFlags.Instance).Where(p => p.PropertyType.IsNested && p.PropertyType.Name.EndsWith("Module", StringComparison.Ordinal)))
        {
            object a = part.GetValue(own), b = part.GetValue(made);
            PropertyInfo on = part.PropertyType.GetProperty("enabled");
            bool one = on == null || (bool)on.GetValue(a), other = on == null || (bool)on.GetValue(b);
            if (one != other)
            {
                differs.Add($"{part.Name}: {(one ? "on" : "off")} in the game's, {(other ? "on" : "off")} in ours");
            }
            if (!one || !other)
            {
                continue;
            }
            // (The emitter's velocity is no setting unless its mode is Custom: it is how fast the picture moves along with the scout just now.)
            foreach (PropertyInfo value in part.PropertyType.GetProperties(BindingFlags.Public | BindingFlags.Instance).Where(p => p.CanRead && p.Name != "emitterVelocity" && p.GetIndexParameters().Length == 0 && p.GetCustomAttribute<ObsoleteAttribute>() == null))
            {
                Same(part.Name + "." + value.Name, value.GetValue(a), value.GetValue(b), differs);
            }
        }
        ParticleSystemRenderer drawn = own.GetComponent<ParticleSystemRenderer>(), ours = made.GetComponent<ParticleSystemRenderer>();
        foreach (string name in new[] { "renderMode", "lengthScale", "velocityScale", "cameraVelocityScale", "normalDirection", "shadowBias", "sortingFudge", "minParticleSize", "maxParticleSize", "alignment", "pivot", "flip",
            "sortMode", "maskInteraction", "enableGPUInstancing", "allowRoll", "freeformStretching", "rotateWithStretchDirection", "shadowCastingMode", "receiveShadows", "sortingOrder", "renderingLayerMask" })
        {
            PropertyInfo value = typeof(ParticleSystemRenderer).GetProperty(name);
            if (value != null)
            {
                Same("drawn." + name, value.GetValue(drawn), value.GetValue(ours), differs);
            }
        }
        Same("size", own.transform.localScale, made.transform.localScale, differs);
        Same("turned", own.transform.localRotation, made.transform.localRotation, differs);
        Same("place", own.transform.localPosition, made.transform.localPosition, differs);
        Material look = own.trails.enabled ? drawn.trailMaterial : drawn.sharedMaterial, mine = own.trails.enabled ? ours.trailMaterial : ours.sharedMaterial;
        Same("material.renderQueue", look.renderQueue, mine.renderQueue, differs);
        Same("material.shader", look.shader.name, mine.shader.name, differs);
        Same("material.keywords", string.Join(" ", look.shaderKeywords.OrderBy(k => k)), string.Join(" ", mine.shaderKeywords.OrderBy(k => k)), differs);
        for (int i = 0; i < look.shader.GetPropertyCount(); i++)
        {
            string name = look.shader.GetPropertyName(i);
            if (!mine.HasProperty(name))
            {
                differs.Add($"material.{name}: missing in ours");
                continue;
            }
            object Value(Material of) => look.shader.GetPropertyType(i) switch
            {
                ShaderPropertyType.Color => of.GetColor(name),
                ShaderPropertyType.Vector => of.GetVector(name),
                ShaderPropertyType.Texture => $"{of.GetTexture(name)?.name} {of.GetTextureScale(name)} {of.GetTextureOffset(name)}",
                _ => of.GetFloat(name),
            };
            Same("material." + name, Value(look), Value(mine), differs);
        }
    }

    private static void Same(string what, object own, object made, List<string> differs)
    {
        string a = InWords(own), b = InWords(made);
        if (a != b)
        {
            differs.Add($"{what}: {a} in the game's, {b} in ours");
        }
    }

    private static string InWords(object value)
    {
        const string Digits = "0.###";
        switch (value)
        {
            case null:
                return "none";
            case float number:
                return number.ToString(Digits);
            case ParticleSystem.MinMaxCurve curve:
                return curve.mode == ParticleSystemCurveMode.Constant ? curve.constant.ToString(Digits) : curve.mode == ParticleSystemCurveMode.TwoConstants ? $"{curve.constantMin.ToString(Digits)}..{curve.constantMax.ToString(Digits)}"
                    : $"{curve.mode} " + string.Join("/", Enumerable.Range(0, 6).Select(i => $"{curve.Evaluate(i * 0.2f, 0f).ToString(Digits)}~{curve.Evaluate(i * 0.2f, 1f).ToString(Digits)}"));
            case ParticleSystem.MinMaxGradient gradient:
                return gradient.mode == ParticleSystemGradientMode.Color ? InWords(gradient.color) : $"{gradient.mode} " + string.Join("/", Enumerable.Range(0, 11).Select(i => InWords(gradient.Evaluate(i * 0.1f, 1f))));
            case AnimationCurve line:
                return string.Join("/", Enumerable.Range(0, 11).Select(i => line.Evaluate(i * 0.1f).ToString("0.##")));
            case Color colour:
                return $"({colour.r:0.##}, {colour.g:0.##}, {colour.b:0.##}, {colour.a:0.##})";
            case Vector2 flat:
                return flat.ToString("F3");
            case Vector3 vector:
                return (vector + Vector3.zero).ToString("F3").Replace("-0.000", "0.000").Replace("-0,000", "0,000");
            case Vector4 four:
                return four.ToString("F3");
            case Quaternion turn:
                return turn.ToString("F3");
            case UnityEngine.Object thing:
                return thing != null ? thing.name : "none";
            default:
                return value.ToString();
        }
    }
}
