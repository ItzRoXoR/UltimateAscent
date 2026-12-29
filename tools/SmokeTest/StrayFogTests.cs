using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using UltimateAscent.Core;
using UltimateAscent.Features;
using UltimateAscent.Features.Weather;
using UnityEngine;
using StatusFieldGloom = global::Peak.StatusFieldGloom;

namespace UltimateAscent.SmokeTest;

/// <summary>
/// "-Only strayfog" (25): ascent 25's fog alone, in every place: as its turn comes it lasts 25 s in the Gloom, 15 s elsewhere and from the stairs to
/// the Citadel on, and one sees 4 m in it; below 25 the Gloom's still comes by the room's clock, 25 s of every 60.
/// </summary>
internal sealed partial class Runner
{
    /// <summary>The room's clock put to this second of 240 (the Gloom's fog begins anew at 240).</summary>
    private static void ClockAt(double wanted)
    {
        ClockShift.By = 0.0;
        ClockShift.By = (wanted - Net.Clock % 240.0 + 240.0) % 240.0 + 240.0;
    }

    /// <summary>The fog's turn, by the mod's own draw: when it comes, is whole, begins to clear and is gone.</summary>
    private IEnumerator FogTurn(string what, float seconds)
    {
        AllCalm();
        yield return new WaitForSeconds(GloomUpperFog.FadeSeconds + 0.7f);
        float comes = float.NaN, whole = float.NaN, clears = float.NaN, gone = float.NaN, before = GloomUpperFog.Drawn, began = before;
        FogIsNext();
        double zero = Net.Clock;
        while (Net.Clock - zero < seconds + GloomUpperFog.FadeSeconds + 2.0)
        {
            yield return null;
            // (No other after it.)
            WeatherRotation.Held |= Turns().lasts[3] > 0f;
            float now = GloomUpperFog.Drawn, at = (float)(Net.Clock - zero);
            comes = float.IsNaN(comes) && now > 0f ? at : comes;
            whole = float.IsNaN(whole) && now >= 1f ? at : whole;
            clears = float.IsNaN(clears) && before >= 1f && now < 1f ? at : clears;
            gone = float.IsNaN(gone) && before > 0f && now <= 0f ? at : gone;
            before = now;
        }
        bool Near(float at, float wanted) => at > wanted - 0.1f && at < wanted + 0.4f;
        Check($"{what}: as its turn comes it is there for {seconds:0} s (25)", began <= 0f && Near(comes, 0f) && Near(whole, GloomUpperFog.FadeSeconds) && Near(clears, seconds) && Near(gone, seconds + GloomUpperFog.FadeSeconds),
            $"{Map.CurrentPlace}: comes at {comes:0.0} s, is whole at {whole:0.0}, begins to clear at {clears:0.0}, is gone at {gone:0.0}");
    }

    /// <summary>A whole round of the fog that comes here, by the room's clock alone.</summary>
    private IEnumerator FogRound(string what, float period, float seconds)
    {
        ClockAt(48.0);
        yield return new WaitForSeconds(GloomUpperFog.FadeSeconds + 0.7f);
        ClockAt(237.0);
        double zero = Net.Clock + 3.0;
        float comes = float.NaN, whole = float.NaN, clears = float.NaN, gone = float.NaN, again = float.NaN, before = GloomUpperFog.Drawn;
        float began = before;
        while (Net.Clock - zero < period + 3.0)
        {
            yield return null;
            float now = GloomUpperFog.Drawn, at = (float)(Net.Clock - zero);
            if (before <= 0f && now > 0f)
            {
                (comes, again) = float.IsNaN(comes) ? (at, again) : (comes, float.IsNaN(again) ? at : again);
            }
            whole = float.IsNaN(whole) && now >= 1f ? at : whole;
            clears = float.IsNaN(clears) && before >= 1f && now < 1f ? at : clears;
            gone = float.IsNaN(gone) && before > 0f && now <= 0f ? at : gone;
            before = now;
        }
        bool Near(float at, float wanted) => at > wanted - 0.1f && at < wanted + 0.4f;
        Check($"{what}: {seconds:0} s of every {period:0} s", began <= 0f && Near(comes, 0f) && Near(whole, GloomUpperFog.FadeSeconds) && Near(clears, seconds) && Near(gone, seconds + GloomUpperFog.FadeSeconds) && Near(again, period),
            $"{Map.CurrentPlace}: comes at {comes:0.0} s, is whole at {whole:0.0}, begins to clear at {clears:0.0}, is gone at {gone:0.0}, comes again at {again:0.0}");
    }

    private IEnumerator StrayFogCheck()
    {
        Character local = Local;
        if (!Rules.Enabled(Lvl.AllWeather))
        {
            Info("ascent 25's fog is skipped", $"testing ascent {target}");
            yield break;
        }
        Harmony clock = new Harmony("UltimateAscent.SmokeTest.strayfog");
        clock.CreateClassProcessor(typeof(ClockShift)).Patch();
        GameObject stage = null;
        try
        {
            Protect(true);
            yield return UntilUp(local);
            StrayEruptions.Held = true;
            GloomUpperFog.ForTests = GloomUpperFog.ElsewhereForTests = null;
            while (WeatherGrace.Blocking)
            {
                yield return null;
            }
            yield return FogTurn("ascent 25's fog on the Shore", 15f);
            foreach (Segment? segment in new Segment?[] { Segment.Beach, Segment.Tropics, Segment.Alpine, Segment.Caldera, Segment.TheKiln, null })
            {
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
                }
                if (Map.CurrentPlace != Place.Gloom)
                {
                    yield return FogsHere(segment == null ? "on the Peak" : "in the " + Map.CurrentPlace, 15f, Map.CurrentPlace == Place.Citadel);
                    continue;
                }
                float surface = GloomUpperFog.SleepyFogTop;
                GloomStairs.Flight flight = StairsHere(surface);
                Vector3? swamp = flight != null ? BeforeTheStairs(flight, surface) : null, over = flight != null ? OnTheStairs(flight, surface + 9f) : null;
                if (swamp == null || over == null)
                {
                    Fail("spots before the stairs to the Citadel and on them");
                    continue;
                }
                GloomSpirits.Wait = 600f;
                yield return WarpOnto(swamp.Value);
                yield return FogsHere("in the Gloom before the stairs", 25f, true);
                yield return FogTurn("ascent 25's fog in the Gloom", 25f);
                int climbed = Ascents._currentAscent;
                try
                {
                    Ascents._currentAscent = Lvl.AllWeather - 1;
                    HostOptions.Invalidate();
                    yield return FogRound("the Gloom's own fog on 24, as from 18 on", 60f, 25f);
                }
                finally
                {
                    Ascents._currentAscent = climbed;
                    HostOptions.Invalidate();
                    ClockShift.By = 0.0;
                }

                // How far one sees in it: open air over the swamp, on a platform of one's own.
                Vector3 start = Vector3.zero, way = Vector3.forward;
                IEnumerable<Vector3> floors = FindObjectsByType<StatusFieldGloom>(FindObjectsSortMode.None).Where(f => f.isActiveAndEnabled).Select(f => f.transform.position)
                    .Concat(FindObjectsByType<Item>(FindObjectsSortMode.None).Where(i => i.gameObject.name.StartsWith("Glizzy_CattailVariant")).Select(i => i.transform.position));
                if (floors.Any(near => GhostLane(near, 5f, out start, out way, out _, at => at.y + 1.8f < surface)))
                {
                    GloomSpirits.Wait = 600f;
                    Vector3 high = new Vector3(start.x, surface + 20f, start.z);
                    stage = TestBlock("high stage", high + Vector3.down * 0.25f, new Vector3(14f, 0.5f, 14f), way);
                    yield return WarpOnto(high + Vector3.up * 1.1f);
                    local.data.lookValues = new Vector2(Quaternion.LookRotation(way).eulerAngles.y, 0f);
                    AllCalm();
                    yield return new WaitForSeconds(3.5f);
                    float none = GloomUpperFog.Drawn;
                    yield return ReadCards(true);
                    Blow("fog", true, 25f, 8f);
                    yield return new WaitForSeconds(3.5f);
                    float all = GloomUpperFog.Drawn, light = GloomUpperFog.Light(local.Center);
                    yield return ReadCards(false, "strayfog-gloom-sight");
                    Check("one sees 4 m in the Gloom's fog at 25, too", none <= 0f && all >= 1f && light <= 0f && CardsBetween(1.5f, 3f, 0.8f, 1.1f, 4) && CardsBetween(3.3f, 3.3f, 0.6f, 1f, 1) && CardsBetween(4f, 15f, -0.08f, 0.08f, 11),
                        $"of it {none:0.0} and {all:0.0}, light {light:0.00}; left of the difference between white and black, in %: {CardsText()}");
                }
                else
                {
                    Fail("open ground in the sleepy fog");
                }
                yield return WarpOnto(over.Value);
                yield return FogsHere("on the stairs to the Citadel", 15f, true);
                yield return FogTurn("ascent 25's fog on the stairs to the Citadel", 15f);
            }
        }
        finally
        {
            ClockShift.By = 0.0;
            clock.UnpatchSelf();
            TurnsGoOn();
            StrayEruptions.Held = true;
            GloomUpperFog.ElsewhereForTests = false;
            if (stage != null)
            {
                Destroy(stage);
            }
            Protect(true);
        }
    }
}
