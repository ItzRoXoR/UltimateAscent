using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using Peak;
using UltimateAscent.Core;
using UltimateAscent.Features;
using UnityEngine;
using Zorro.Core;

namespace UltimateAscent.SmokeTest;

/// <summary>
/// A custom Mini Run that starts in the Gloom (the user, 2026-12-28: a spirit came right after spawning, before anyone had
/// been in the fog). The host wakes on the beach and is moved up to the campfire when the map is there already; the beach lies
/// far below the fog's surface, but it is not in the fog.
/// </summary>
internal sealed partial class Runner
{
    /// <summary>"-Only spiritstart": the climb is a custom Mini Run that starts in the fourth part (a Gloom).</summary>
    private const string SpiritStart = "spiritstart";

    private struct StartFrame
    {
        internal float lasted;
        internal Vector3 at;
        internal bool below;
        internal int around;
    }

    /// <summary>Every frame from the map's jump into the fourth part on, until the check begins.</summary>
    private static readonly List<StartFrame> startFrames = new List<StartFrame>();
    private static bool startDrawn;
    private Harmony startWatch;

    /// <summary>The shortest first draw there can be, for the first frame in the fourth part, and every check brings one: whatever counts as the fog brings a spirit at once.</summary>
    private static void SpiritDraw()
    {
        if (!startDrawn && Map.InGloom && Character.localCharacter != null)
        {
            startDrawn = true;
            GloomSpirits.Sure = true;
            GloomSpirits.Wait = 0.01f;
        }
    }

    private static void SpiritFrame()
    {
        Character scout = Character.localCharacter;
        if (startDrawn && Map.InGloom && scout != null)
        {
            startFrames.Add(new StartFrame { lasted = Time.deltaTime, at = scout.Center, below = scout.Center.y < GloomUpperFog.SleepyFogTop, around = GloomSpirits.Around.Count });
        }
    }

    /// <summary>In the airport, before the departure.</summary>
    private void WatchSpiritStart()
    {
        startWatch = new Harmony("UltimateAscent.SmokeTest.spiritstart");
        startWatch.Patch(AccessTools.Method(typeof(GloomSpirits), nameof(GloomSpirits.Tick)), prefix: new HarmonyMethod(typeof(Runner), nameof(SpiritDraw)), postfix: new HarmonyMethod(typeof(Runner), nameof(SpiritFrame)));
    }

    /// <summary>
    /// The ground lower than the sleepy fog's surface, all over a Gloom and 60 m beyond its ends: on how much of it (a grid of
    /// 8 m) a scout counts as in the fog, and where not.
    /// </summary>
    private static (int low, int covered, string bare) LowGround(float surface)
    {
        int low = 0, covered = 0;
        List<Vector3> bare = new List<Vector3>();
        foreach (StatusFieldGloom field in FindObjectsByType<StatusFieldGloom>(FindObjectsSortMode.None).Where(f => f.isActiveAndEnabled))
        {
            Vector3 middle = field.transform.position;
            float side = Mathf.Min(160f, field.size.x / 2f + 60f), length = field.size.z / 2f + 60f;
            for (float x = -side; x <= side; x += 8f)
            {
                for (float z = -length; z <= length; z += 8f)
                {
                    if (Physics.Raycast(new Vector3(middle.x + x, surface - 0.5f, middle.z + z), Vector3.down, out RaycastHit ground, 200f, HelperFunctions.terrainMapMask, QueryTriggerInteraction.Ignore) && ground.normal.y > 0.7f)
                    {
                        low++;
                        if (GloomUpperFog.InSleepyFog(ground.point + Vector3.up))
                        {
                            covered++;
                        }
                        else
                        {
                            bare.Add(ground.point);
                        }
                    }
                }
            }
        }
        return (low, covered, bare.Count == 0 ? "none left out" : $"left out from {bare.Min(b => b.x):0}/{bare.Min(b => b.y):0}/{bare.Min(b => b.z):0} to {bare.Max(b => b.x):0}/{bare.Max(b => b.y):0}/{bare.Max(b => b.z):0}, for example {string.Join(" ", bare.Where((_, i) => i % (bare.Count / 6 + 1) == 0).Select(b => b.ToString("0")))}");
    }

    /// <summary>As if the scout had only just come to the Gloom, though another step has been in it: by the campfire before it, and no spirit has ever come for them here.</summary>
    private IEnumerator NewToTheGloom()
    {
        yield return ToTheGloom();
        if (Map.InGloom && GloomSpirits.known != null)
        {
            SpiritsGone();
            GloomSpirits.BlindUntil = 0f;
            yield return WarpOnto(MapHandler.CurrentBaseCampSpawnPoint.position + Vector3.up * 1.2f);
            GloomSpirits.known = null;
        }
    }

    private IEnumerator SpiritStartCheck()
    {
        Character local = Local;
        Action calm = CalmForMeasuring();
        Protect(true);
        IEnumerator Waits(float seconds, Func<bool> done)
        {
            for (float until = Time.time + seconds; Time.time < until && !done();)
            {
                GhostBallSpawner.Instance.tick = 0f;
                yield return null;
            }
        }
        try
        {
            yield return UntilUp(local);
            if (!Map.InGloom || !RunSettings.IsCustomRun || startFrames.Count == 0)
            {
                Fail("the custom Mini Run starts in a Gloom", $"custom {RunSettings.IsCustomRun}, {Map.CurrentPlace}, {startFrames.Count} frames");
                yield break;
            }
            yield return Waits(6f, () => false);
            float surface = GloomUpperFog.SleepyFogTop;
            List<StartFrame> under = startFrames.Where(f => f.below).ToList();
            StartFrame first = startFrames.FirstOrDefault(f => f.around > 0);
            int most = startFrames.Max(f => f.around);
            Check("in a custom run that starts in the Gloom no spirit comes before its scout has been in the fog, and the countdown waits (17)",
                most == 0 && GloomSpirits.Wait == 0.01f && local.Center.y > surface,
                $"the shortest draw there is, every check brings one: at most {most} there{(most > 0 ? $", first with the scout at {first.at:0}" : "")}, {GloomSpirits.Wait:0.00} s left of 0.01; {startFrames.Count} frames since the map's jump, "
                + $"{under.Count} of them lower than the fog's surface but not in it ({under.Sum(f => f.lasted):0.00} s, {(under.Count > 0 ? $"at {under[0].at:0}" : "none")}); by the campfire now, {local.Center.y - surface:0} m over it");
            (int low, int covered, string bare) = LowGround(surface);
            Info("the ground lower than the fog's surface", $"in the game's own fog on {covered} of {low} places; {bare}");
            Vector3 floor = Vector3.zero;
            IEnumerable<Vector3> spots = FindObjectsByType<StatusFieldGloom>(FindObjectsSortMode.None).Where(f => f.isActiveAndEnabled).Select(f => f.transform.position)
                .Concat(FindObjectsByType<Item>(FindObjectsSortMode.None).Where(i => i.gameObject.name.StartsWith("Glizzy_CattailVariant")).Select(i => i.transform.position));
            if (!spots.Any(near => GhostLane(near, 6f, out floor, out _, out _, at => at.y + 3f < surface)))
            {
                Fail("open ground in the sleepy fog");
                yield break;
            }
            yield return WarpOnto(floor + Vector3.up * 1.1f);
            float entered = Time.time;
            yield return Waits(3f, () => GloomSpirits.Around.Count > 0);
            Check("and in the fog the first one comes for them (17)", GloomSpirits.Around.Count == 1, $"{GloomSpirits.Around.Count} came, {Time.time - entered:0.0} s after the scout was put into it, {surface - local.Center.y:0.0} m under its surface");
        }
        finally
        {
            startWatch?.UnpatchSelf();
            GloomSpirits.Sure = false;
            GloomSpirits.Wait = 60f;
            GloomSpirits.BlindUntil = 0f;
            SpiritsGone();
            calm();
        }
    }
}
