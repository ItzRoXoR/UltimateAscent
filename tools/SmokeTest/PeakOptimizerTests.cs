using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using Peak.Settings;
using Photon.Pun;
using UltimateAscent.Core;
using UltimateAscent.Features;
using UnityEngine;
using Zorro.Core;
using Zorro.Settings;
using Object = UnityEngine.Object;

namespace UltimateAscent.SmokeTest;

/// <summary>
/// PeakOptimizer started by the mod ("-Only peakoptimizer" with "-WithMods reis637-PeakOptimizer"; on a Gloom map, from
/// ascent 17): its hooks and helpers are in, the game's Ambient Occlusion and Voice Effects switches work next to it, no
/// particles are hidden while you are in or beside them (a storm's least of all), and an arrow trap shoots as far as it
/// reaches. With the word "optbare" as well the mod's corrections are left out, to see what they are for: the checks fail then.
/// </summary>
internal sealed partial class Runner
{
    private static Type Opt(string name) => AccessTools.TypeByName("PeakOptimizer." + name);

    /// <summary>At the airport.</summary>
    private void OptimizerStarted()
    {
        if (!Compat.PeakOptimizer.Present)
        {
            Fail("PeakOptimizer is there", "run with -WithMods reis637-PeakOptimizer");
            return;
        }
        string[] hooked = Harmony.GetAllPatchedMethods().Where(m => Harmony.GetPatchInfo(m)?.Owners.Contains(Compat.PeakOptimizer.Guid) == true)
            .Select(m => m.DeclaringType.Name + "." + m.Name).OrderBy(n => n).ToArray();
        string[] helpers = { "Core.Physics.BatchPhysicsDispatcher", "Core.Lighting.AsyncLightVolumeCache", "Core.Rendering.HiZOcclusionCuller", "Core.Diagnostics.PeakTelemetryHUD" };
        string[] up = helpers.Where(h => AccessTools.Property(Opt(h), "Instance").GetValue(null) as Object != null).Select(h => h.Split('.').Last()).ToArray();
        Check("PeakOptimizer is started by the mod: all its parts, and the helpers its settings ask for",
            Compat.PeakOptimizer.Started == 21 && hooked.Contains("MainCamera.Update") && hooked.Contains("PostHandler.Start") && up.SequenceEqual(new[] { "BatchPhysicsDispatcher", "AsyncLightVolumeCache" }),
            $"{Compat.PeakOptimizer.Started} parts, {hooked.Length} of the game's methods ({string.Join(", ", hooked)}); helpers {string.Join(", ", up)}; lodBias {QualitySettings.lodBias}");
        if (only.Contains("optbare", StringComparer.OrdinalIgnoreCase))
        {
            foreach ((string type, string method) in new[] { ("HBAOOptimizationPatch", "Start_Postfix"), ("VoiceObscurancePatch", "Update_Prefix"),
                ("CitadelTrapsOptimizationPatch", "IsAnyPlayerNear"), ("AmbientParticleDistanceCullerPatch", "RegisterParticleSystem") })
            {
                new Harmony(Plugin.Guid).Unpatch(AccessTools.Method(Opt("Patches." + type), method), HarmonyPatchType.Prefix, Plugin.Guid);
            }
            Info("PeakOptimizer without the mod's corrections (optbare)", "the checks that follow show what they are for");
        }
    }

    private IEnumerator OptimizerCheck()
    {
        if (!Compat.PeakOptimizer.Present)
        {
            yield break;
        }
        Protect(true);
        yield return Guard("PeakOptimizer and the Ambient Occlusion switch", OptimizerAmbientOcclusion());
        yield return Guard("PeakOptimizer and the Voice Effects switch", OptimizerVoices());
        for (int part = 0; part < 5; part++)
        {
            if (part > 0)
            {
                yield return OnToPart(part);
                Protect(true);
            }
            yield return new WaitForSeconds(3f);
            OptimizerParticles();
            Screenshot($"peakoptimizer-{part}");
            yield return new WaitForSeconds(0.5f);
            yield return Guard("PeakOptimizer and this area's storm", OptimizerStorm(part));
        }
        yield return OptimizerArrowTrap();
    }

    /// <summary>The game's switch, on and off, against what is drawn (the camera's blended picture settings).</summary>
    private IEnumerator OptimizerAmbientOcclusion()
    {
        AOSetting setting = GameHandler.Instance.SettingsHandler.GetSetting<AOSetting>();
        OffOnMode was = setting.Value;
        Type kind = AccessTools.TypeByName("HorizonBasedAmbientOcclusion.Universal.HBAO");
        object Shown()
        {
            object manager = AccessTools.Property(AccessTools.TypeByName("UnityEngine.Rendering.VolumeManager"), "instance").GetValue(null);
            Component camera = MainCamera.instance.cam.GetComponent("UniversalAdditionalCameraData");
            object stack = (camera != null ? AccessTools.Property(camera.GetType(), "volumeStack").GetValue(camera) : null) ?? AccessTools.Property(manager.GetType(), "stack").GetValue(manager);
            return AccessTools.Method(stack.GetType(), "GetComponent", new[] { typeof(Type) }).Invoke(stack, new object[] { kind });
        }
        List<(OffOnMode mode, bool drawn, string how)> got = new List<(OffOnMode, bool, string)>();
        foreach (OffOnMode mode in new[] { OffOnMode.ON, OffOnMode.OFF, OffOnMode.ON })
        {
            setting.Value = mode;
            yield return new WaitForSeconds(0.5f);
            yield return new WaitForEndOfFrame();
            object ao = Shown();
            got.Add((mode, (bool)AccessTools.Method(kind, "IsActive").Invoke(ao, null),
                string.Join(", ", new[] { "GetAoMaxDistance", "GetResolution", "GetQuality" }.Select(g => $"{g.Substring(3)} {AccessTools.Method(kind, g).Invoke(ao, null)}"))));
        }
        setting.Value = was;
        Check("the game's Ambient Occlusion switch works next to PeakOptimizer, whose cheaper version it switches",
            got.All(g => g.drawn == (g.mode == OffOnMode.ON)) && got[0].how == "AoMaxDistance 35, Resolution Half, Quality Low",
            string.Join("; ", got.Select(g => $"{g.mode}: drawn {g.drawn} ({g.how})")));
    }

    /// <summary>Another scout 75 m away: with the game's Voice Effects on their voice echoes, off it does not.</summary>
    private IEnumerator OptimizerVoices()
    {
        VoiceEffectsSetting setting = GameHandler.Instance.SettingsHandler.GetSetting<VoiceEffectsSetting>();
        OffOnMode was = setting.Value;
        StandIn other = new StandIn();
        // (Made close by: a zombie made far from everyone goes away again at once.)
        yield return MakeStandIn(other, Local.Center + Vector3.right * 5f);
        other.Put(Local.Center + Vector3.ProjectOnPlane(MainCamera.instance.transform.forward, Vector3.up).normalized * 75f + Vector3.up * 5f);
        VoiceObscuranceFilter voice = other.Scout.GetComponentsInChildren<VoiceObscuranceFilter>(true).FirstOrDefault(v => v.isActiveAndEnabled);
        if (voice != null)
        {
            // (The zombie's own sounds listen from its head; a scout's voice from the camera.)
            voice.head = MainCamera.instance.transform;
        }
        List<(OffOnMode mode, float echo, float reverb)> got = new List<(OffOnMode, float, float)>();
        foreach (OffOnMode mode in new[] { OffOnMode.ON, OffOnMode.OFF, OffOnMode.ON })
        {
            setting.Value = mode;
            for (float until = Time.time + 5f; voice != null && Time.time < until;)
            {
                other.Stay();
                yield return null;
            }
            got.Add((mode, voice != null ? voice.echo.wetMix : -1f, voice != null ? voice.reverbAddition : -1f));
        }
        setting.Value = was;
        Check("the game's Voice Effects switch works next to PeakOptimizer",
            got.All(g => g.mode == OffOnMode.ON ? g.echo > 0.2f && g.reverb < voice.maxReverb - 0.05f : g.echo >= 0f && g.echo < 0.02f && Mathf.Approximately(g.reverb, voice.maxReverb)),
            $"a scout {Vector3.Distance(other.Scout.Center, Local.Center):0} m away: " + string.Join("; ", got.Select(g => $"{g.mode}: echo {g.echo:0.000}, reverb {g.reverb:0.00}")));
        other.Remove();
    }

    /// <summary>What it has put to sleep here: nothing you are in or beside.</summary>
    private void OptimizerParticles()
    {
        Vector3 eye = MainCamera.instance.transform.position;
        IList entries = (IList)AccessTools.Field(Opt("Patches.AmbientParticleDistanceCullerPatch"), "s_particles").GetValue(null);
        List<(string name, float moved, float size, float pivot, float near, bool asleep)> here = new List<(string, float, float, float, float, bool)>();
        foreach (object entry in entries)
        {
            Traverse of = Traverse.Create(entry);
            ParticleSystem system = of.Field("ParticleSys").GetValue<ParticleSystem>();
            if (system == null || !system.gameObject.activeInHierarchy)
            {
                continue;
            }
            Renderer drawn = system.GetComponent<Renderer>();
            Vector3 then = of.Field("CachedPosition").GetValue<Vector3>();
            here.Add((Clean(system.transform.parent != null ? system.transform.parent.name + "/" + system.name : system.name), Vector3.Distance(then, system.transform.position),
                drawn != null ? drawn.bounds.size.magnitude : 0f, Vector3.Distance(eye, then), drawn != null ? Mathf.Sqrt(drawn.bounds.SqrDistance(eye)) : 999f, of.Field("IsCulled").GetValue<bool>()));
        }
        string Told(IEnumerable<(string name, float moved, float size, float pivot, float near, bool asleep)> some) => string.Join("; ", some.GroupBy(s => s.name).OrderByDescending(g => g.Max(s => s.size))
            .Select(g => $"{g.Key} x{g.Count()} (up to {g.Max(s => s.size):0} m big, moved {g.Max(s => s.moved):0} m, asleep {g.Count(s => s.asleep)}, nearest {g.Min(s => s.near):0} m, its place {g.Min(s => s.pivot):0} m)").Take(40));
        Info($"{Map.CurrentPlace}: looping particles on PeakOptimizer's list", $"{here.Count} here of {entries.Count}, asleep {here.Count(h => h.asleep)}");
        Info($"{Map.CurrentPlace}: those that have moved", Told(here.Where(h => h.moved > 2f)));
        Info($"{Map.CurrentPlace}: the big ones (over 40 m)", Told(here.Where(h => h.size > 40f)));
        // The looping ones it does not have: things you carry or use, and those the mod keeps off its list (they travel, or are wide).
        HashSet<ParticleSystem> listed = new HashSet<ParticleSystem>(entries.Cast<object>().Select(e => Traverse.Create(e).Field("ParticleSys").GetValue<ParticleSystem>()).Where(p => p != null));
        Info($"{Map.CurrentPlace}: looping particles kept off its list by the mod", string.Join("; ", Object.FindObjectsByType<ParticleSystem>(FindObjectsSortMode.None)
            .Where(p => p.main.loop && !listed.Contains(p) && (Compat.PeakOptimizer.Travels(p) || Compat.PeakOptimizer.Reach(p) > 15f))
            .GroupBy(p => Clean(p.transform.parent != null ? p.transform.parent.name + "/" + p.name : p.name)).OrderByDescending(g => g.Count())
            .Select(g => $"{g.Key} x{g.Count()} ({(Compat.PeakOptimizer.Travels(g.First()) ? "travels" : $"reach {g.Max(p => Compat.PeakOptimizer.Reach(p)):0} m")}, really {g.Max(p => p.GetComponent<Renderer>() is Renderer r ? r.bounds.extents.magnitude : 0f):0} m)").Take(40)));
        List<(string name, float moved, float size, float pivot, float near, bool asleep)> wrong = here.Where(h => h.asleep && h.near < 40f).ToList();
        Check($"{Map.CurrentPlace}: PeakOptimizer hides no particles you are in or beside", wrong.Count == 0, wrong.Count == 0 ? $"asleep {here.Count(h => h.asleep)}" : Told(wrong));
    }

    /// <summary>This area's own storm, if it has one: its rain, snow or wind is drawn around you.</summary>
    private IEnumerator OptimizerStorm(int part)
    {
        WindChillZone[] zones = Object.FindObjectsByType<WindChillZone>(FindObjectsSortMode.None).Where(z => z.isActiveAndEnabled).ToArray();
        Info($"{Map.CurrentPlace}: storm zones about", string.Join("; ", zones.Select(z => $"{z.name}, {z.windZoneBounds.size:0} m, {Mathf.Sqrt(z.windZoneBounds.SqrDistance(Local.Center)):0} m away")));
        foreach (WindChillZone zone in zones.Where(z => z.windZoneBounds.SqrDistance(Local.Center) < 250f * 250f))
        {
            StormVisual look = zone.GetComponentInChildren<StormVisual>();
            if (look == null || look.part == null || look.part.Length == 0)
            {
                continue;
            }
            if (!zone.windZoneBounds.Contains(Local.Center))
            {
                // Into it, in the open air over the land, on a floor of its own.
                Vector3 edge = zone.windZoneBounds.ClosestPoint(Local.Center);
                Vector3 spot = edge + (zone.windZoneBounds.center - edge).normalized * 20f;
                for (int up = 0; up < 60 && (Physics.CheckSphere(spot, 4f, HelperFunctions.terrainMapMask) || Physics.Raycast(spot, Vector3.up, 60f, HelperFunctions.terrainMapMask)); up++)
                {
                    spot += Vector3.up * 5f;
                }
                TestBlock("Storm Floor", spot + Vector3.down * 1.3f, new Vector3(16f, 0.4f, 16f), Vector3.forward);
                yield return WarpOnto(spot);
                yield return new WaitForSeconds(2f);
            }
            // (The tests keep the map's weather calm: not now.)
            HeldWeather.Hold(false);
            zone.RPCA_ToggleWind(true, Vector3.right, 100000f);
            yield return new WaitForSeconds(8f);
            Vector3 eye = MainCamera.instance.transform.position;
            Check($"{Map.CurrentPlace}: the storm is drawn around you ({look.stormType})", zone.observedCharacterInsideBounds && look.part.All(p => p.isPlaying && p.particleCount > 0 && p.GetComponent<Renderer>().enabled),
                string.Join("; ", look.part.Select(p => $"{Clean(p.transform.parent.name)}/{p.name}: {p.particleCount} particles, drawn {p.GetComponent<Renderer>().enabled}, {Vector3.Distance(eye, p.transform.position):0} m from the camera")));
            Info($"{Map.CurrentPlace}: {zone.name} itself", $"blowing {zone.windActive} for {zone.hasBeenActiveFor:0} s, strength {zone.windIntensity:0.00}, the scout at {Local.Center:F0} inside {zone.observedCharacterInsideBounds} "
                + $"(its bounds {zone.windZoneBounds.min:F0} to {zone.windZoneBounds.max:F0}; watched: {(Character.observedCharacter != null ? Character.observedCharacter.Center.ToString("F0") : "nobody")}); "
                + $"its look {look.name} at {look.transform.position:F0}, on {look.isActiveAndEnabled}, its zone {(look.zone != null ? look.zone.name : "none")}, playing {string.Join("/", look.part.Select(p => p.isPlaying))}, by strength {look.useWindChillZoneIntensity}, the zone runs {zone.isActiveAndEnabled}");
            Screenshot($"peakoptimizer-storm-{part}-{zone.name}");
            yield return new WaitForSeconds(0.5f);
            HeldWeather.Hold(true);
            yield return new WaitForSeconds(2f);
        }
    }

    /// <summary>An arrow trap with a scout 70 m down its line (it reaches 80 m), first as PeakOptimizer has it alone.</summary>
    private IEnumerator OptimizerArrowTrap()
    {
        bool there = false;
        yield return ToTheCitadel(t => there = t);
        if (!there || target < Lvl.Hazards)
        {
            Info("the arrow trap 70 m away is skipped", $"traps there: {there}, ascent {target}");
            yield break;
        }
        Protect(true);
        Character local = Local;
        List<ArrowShooter> awake = Object.FindObjectsByType<ArrowShooter>(FindObjectsSortMode.None).Where(t => t.isActiveAndEnabled && !GameFixes.Bore(t).buried).ToList();
        // How far each one's line goes till the first wall.
        List<(ArrowShooter trap, float line)> lines = awake
            .Select(t => (t, Physics.Raycast(t.pos, t.forward, out RaycastHit wall, t.range, HelperFunctions.terrainMapMask, QueryTriggerInteraction.Ignore) ? wall.distance : t.range))
            .OrderByDescending(t => t.Item2).ToList();
        Info("the arrow traps' own lines", $"{lines.Count} traps that shoot; longer than 50 m: {lines.Count(l => l.line > 50f)}, 30 m: {lines.Count(l => l.line > 30f)}; the longest {string.Join(", ", lines.Take(8).Select(l => $"{l.line:0} m"))}");
        float far = 70f;
        ArrowShooter trap = null;
        Vector3 way = Vector3.zero;
        // In the open from its muzzle on: nothing ahead, and nothing but its own housing on the way back (a look that starts inside something does not see that).
        bool Free(ArrowShooter t, Vector3 d, float reach) =>
            !Physics.Raycast(t.pos, d, reach, HelperFunctions.AllPhysical, QueryTriggerInteraction.Ignore)
            && !Physics.CheckSphere(t.pos + d * 1.5f, 0.5f, HelperFunctions.AllPhysical, QueryTriggerInteraction.Ignore)
            && !Physics.SphereCast(t.pos + d * 1.5f, 0.5f, d, out RaycastHit _, reach - 1.5f, HelperFunctions.AllPhysical, QueryTriggerInteraction.Ignore)
            && Physics.RaycastAll(t.pos + d * reach, -d, reach, HelperFunctions.terrainMapMask, QueryTriggerInteraction.Ignore).All(h => h.collider.GetComponentInParent<ArrowShooter>() == t);
        // One whose own line is long enough, else one turned to where there is room.
        foreach ((ArrowShooter each, float line) in lines.Where(l => l.line >= 58f && !l.trap.empty))
        {
            if (Free(each, each.forward, Mathf.Min(70f, line - 2f) + 1f))
            {
                (trap, way, far) = (each, each.forward, Mathf.Min(70f, line - 2f));
                break;
            }
        }
        bool turned = trap == null;
        foreach (ArrowShooter each in turned ? awake.Where(t => !t.empty && t.range >= far + 5f).OrderBy(t => Vector3.Distance(t.pos, local.Center)) : Enumerable.Empty<ArrowShooter>())
        {
            way = Enumerable.Range(0, 96).Select(i => Quaternion.Euler(-5f - 10f * (i / 24), i * 15f, 0f) * Vector3.forward).FirstOrDefault(d => Free(each, d, far + 4f));
            if (way != Vector3.zero)
            {
                trap = each;
                break;
            }
        }
        if (trap == null)
        {
            Fail("an arrow trap has room for a scout 70 m away", $"none of {awake.Count}");
            yield break;
        }
        Vector3 own = trap.forward, home = local.Center;
        Vector3 at = trap.pos + way * far;
        trap.forward = way;
        GameObject floor = TestBlock("PeakOptimizer Floor", at + Vector3.down * 1.1f, new Vector3(1.2f, 0.4f, 0.8f), Vector3.ProjectOnPlane(way, Vector3.up).normalized);
        int Hits() => ArrowShots.HitsBy.TryGetValue(trap, out int n) ? n : 0;
        var asleepFar = AccessTools.Method(Opt("Patches.CitadelTrapsOptimizationPatch"), "IsAnyPlayerNear");
        Harmony ours = new Harmony(Plugin.Guid);
        int[] hits = new int[2];
        float away = 0f;
        string sees = "";
        try
        {
            for (int turn = 0; turn < 2; turn++)
            {
                if (turn == 0)
                {
                    ours.Unpatch(asleepFar, HarmonyPatchType.Prefix, Plugin.Guid);
                }
                else
                {
                    ours.CreateClassProcessor(typeof(Compat.PeakOptimizer).GetNestedType("TrapsWakeInReach", AccessTools.all)).Patch();
                }
                int before = Hits();
                for (float until = Time.time + 6f; Time.time < until && Hits() == before;)
                {
                    if (Vector3.Distance(local.Center, at) > 0.4f && !local.warping)
                    {
                        local.photonView.RPC("WarpPlayerRPC", RpcTarget.All, at + Vector3.up * 0.1f, false);
                        yield return new WaitForSeconds(0.4f);
                    }
                    yield return null;
                }
                away = Vector3.Distance(local.Center, trap.transform.position);
                hits[turn] = Hits() - before;
                sees = $"it meets {(Physics.Raycast(trap.pos, trap.forward, out RaycastHit first, trap.range, HelperFunctions.AllPhysical, QueryTriggerInteraction.Ignore) ? $"'{first.collider.name}' at {first.distance:0} m" : "nothing")}, "
                    + $"buried {GameFixes.Bore(trap).buried}, empty {trap.empty}, reloading {trap.reloading}, the scout {Vector3.Cross(local.Center - trap.pos, trap.forward).magnitude:0.0} m beside its line";
            }
        }
        finally
        {
            trap.forward = own;
            Object.Destroy(floor);
            local.refs.afflictions.RemoveAllThorns();
            local.photonView.RPC("WarpPlayerRPC", RpcTarget.All, home + Vector3.up, false);
        }
        Check("an arrow trap shoots as far as it reaches next to PeakOptimizer", hits[1] > 0 && hits[0] == 0,
            $"a scout {away:0} m from it ({(turned ? "turned for the check" : "in its own line")}): hit {hits[1]}x (as PeakOptimizer has it alone: {hits[0]}x); its reach {trap.range:0} m; {sees}");
    }
}
