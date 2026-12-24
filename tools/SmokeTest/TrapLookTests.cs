using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using HarmonyLib;
using UltimateAscent.Core;
using UltimateAscent.Features;
using UnityEngine;
using Zorro.Core;
using Tfa = UltimateAscent.Compat.Tfa;

namespace UltimateAscent.SmokeTest;

/// <summary>What the rule on the arrow traps' warning lines (17) costs, in the normal Citadel and in True Final Ascent's enlarged ones.</summary>
internal sealed partial class Runner
{
    /// <summary>"-Only traplook": on the Shore, then in the Citadel (with -Chain: in the chain's second block).</summary>
    private IEnumerator TrapLookCost()
    {
        Protect(true);
        yield return new WaitForSeconds(3f);
        TrapLooks("on the Shore");
        List<Tfa.Stage> stages = Tfa.BuilderActive ? Tfa.Stages().ToList() : new List<Tfa.Stage>();
        if (stages.Count > 1)
        {
            Campfire fire = stages[1].Before != null ? stages[1].Before.GetComponentInChildren<Campfire>(true) : null;
            if (fire == null)
            {
                Fail("a campfire before the second block");
                yield break;
            }
            yield return WarpOnto(fire.transform.position + Vector3.back * 1.6f + Vector3.up * 1.2f);
            Step("light the campfire before the second block", () => fire.Interact_CastFinished(Local));
            for (float until = Time.time + 25f; Time.time < until && (Tfa.CurrentStage == null || Tfa.CurrentStage.Terrain != stages[1].Terrain);)
            {
                yield return new WaitForSeconds(0.5f);
            }
        }
        else
        {
            MapHandler.JumpToSegment(Segment.TheKiln);
        }
        yield return new WaitForSeconds(10f);
        TrapLooks($"in the {Map.CurrentPlace}");
        // What a frame of the rule takes there, over ten seconds.
        PerfMeter.Whole.Clear();
        PerfMeter.Install(typeof(Plugin).Assembly, out _, out _);
        yield return null;
        PerfMeter.Clear();
        float shown = Time.realtimeSinceStartup;
        int counted = 0;
        while (Time.realtimeSinceStartup - shown < 10f)
        {
            yield return null;
            counted++;
        }
        Info($"a frame there ({Map.CurrentPlace})", $"{(Time.realtimeSinceStartup - shown) * 1000f / counted:0.0} ms, with the timers on; {PerfMeter.Report(counted, 14)}");
        Info("what took over 5 ms again and again there", PerfMeter.Often());
        Info("what took longest within one frame there", PerfMeter.Worst(8, _ => "there"));
        PerfMeter.Uninstall();
        Check("the warning lines never hold a frame up for 5 ms (17)", !PerfMeter.LastWorst.TryGetValue("A17_Traps.Tick (per-frame rule)", out double worst) || worst < 5.0, $"the longest {worst:0.0} ms");
    }

    private void TrapLooks(string where)
    {
        double Ms(Action act)
        {
            long ticks = Stopwatch.GetTimestamp();
            act();
            return (Stopwatch.GetTimestamp() - ticks) * 1000.0 / Stopwatch.Frequency;
        }
        List<ArrowShooter> traps = Resources.FindObjectsOfTypeAll<ArrowShooter>().Where(t => t != null && t.gameObject.scene.IsValid()).ToList();
        ICollection known = (ICollection)AccessTools.Field(typeof(A17_Traps), "arrowTraps").GetValue(null);
        IDictionary bores = (IDictionary)AccessTools.Field(typeof(GameFixes), "bores").GetValue(null);
        bores.Clear();
        List<(double ms, ArrowShooter trap)> each = traps.Select(t => (Ms(() => GameFixes.Bore(t)), t)).OrderByDescending(e => e.Item1).ToList();
        double again = Ms(() => traps.ForEach(t => GameFixes.Bore(t)));
        Info($"{where}: the arrow traps", $"{traps.Count} on the map, {traps.Count(t => t.isActiveAndEnabled)} of them awake, {known.Count} known to the rule; {Luggage.ALL_LUGGAGE.Count} suitcases; looking along all their lines anew {each.Sum(e => e.ms):0.00} ms ("
            + string.Join(", ", each.Take(5).Select(e => $"{e.ms:0.00} ms {(e.trap.isActiveAndEnabled ? "awake" : "asleep")}, {Hits(e.trap)} hits along {e.trap.range:0} m")) + $"), again at once {again:0.00} ms");
        string Hits(ArrowShooter t) => Physics.RaycastAll(t.pos, t.forward, t.range, HelperFunctions.terrainMapMask, QueryTriggerInteraction.Ignore).Length.ToString();
    }
}
