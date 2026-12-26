using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using UltimateAscent.Features;
using UnityEngine;

namespace UltimateAscent.SmokeTest;

/// <summary>How often the storms push somebody, and how many of those pushes went through the network's library.</summary>
[HarmonyPatch(typeof(Character), nameof(Character.AddForceAtPosition))]
internal static class ForceCalls
{
    internal static long All, Sent, Empty;

    internal static void Clear() => All = Sent = Empty = 0;

    [HarmonyPriority(Priority.First)]
    private static void Prefix(Vector3 force)
    {
        All++;
        Empty += force == Vector3.zero ? 1 : 0;
    }

    private static void Postfix(bool __runOriginal) => Sent += __runOriginal ? 1 : 0;
}

internal sealed partial class Runner
{
    /// <summary>
    /// The weather of ascent 25 as in play, but calm: the storms are there and work in every step of the physics, only nothing blows, no tornado and no
    /// upper fog comes. (Held weather, as most checks want it, has no storms at all: what they do in calm weather is missing from a measurement then.)
    /// </summary>
    private static void RealCalm(bool on)
    {
        AllCalm();
        HeldWeather.Hold(!on);
        HeldWeather.NoTornadoes = on;
        ExtraTornadoes.untilNext = 100000f;
        GloomUpperFog.ForTests = GloomUpperFog.ElsewhereForTests = on ? false : (bool?)null;
        StrayEruptions.Held = on;
    }

    /// <summary>What the storms do for nothing, as in version 1.7.0.</summary>
    private static void StormsAsBefore(bool on) => StormSavings.Off = SnowstormShelter.EveryStep = on;

    /// <summary>
    /// The wind's streaks as the game draws them: how many points they have, and with how many fewer, how far off, they would be with a point only every so
    /// many metres.
    /// </summary>
    private void StreakPoints(string where)
    {
        foreach (StormVisual storm in FindObjectsByType<StormVisual>(FindObjectsSortMode.None).Where(s => s.stormType == StormVisual.StormType.Wind && s.part != null))
        {
            LinePoints(where, storm.part.Where(p => p != null && p.trails.enabled && p.particleCount > 0), 0.2f, 0.5f, 1f, 1.5f, 2f);
        }
    }

    /// <summary>How many points the lines behind these particles have, and with how many fewer, how far off, they would be with a point only every so far.</summary>
    private void LinePoints(string where, IEnumerable<ParticleSystem> parts, params float[] steps1)
    {
        FieldInfo Of(string name) => AccessTools.Field(typeof(ParticleSystem.Trails), name);
        {
            foreach (ParticleSystem part in parts)
            {
                object trails = part.GetTrails();
                List<Vector4> all = (List<Vector4>)Of("positions").GetValue(trails);
                List<int> front = (List<int>)Of("frontPositions").GetValue(trails), back = (List<int>)Of("backPositions").GetValue(trails), counts = (List<int>)Of("positionCounts").GetValue(trails);
                int room = (int)Of("maxPositionsPerTrailCount").GetValue(trails);
                float scale = part.transform.lossyScale.x;
                List<List<Vector3>> streaks = new List<List<Vector3>>();
                for (int t = 0; t < counts.Count && room > 0; t++)
                {
                    List<Vector3> points = new List<Vector3>();
                    for (int i = 0; i < counts[t]; i++)
                    {
                        int at = t * room + (back[t] + i) % room;
                        if (at < all.Count)
                        {
                            points.Add((Vector3)all[at] * scale);
                        }
                    }
                    if (points.Count > 2)
                    {
                        streaks.Add(points);
                    }
                }
                List<float> steps = streaks.SelectMany(s => s.Skip(1).Select((p, i) => Vector3.Distance(p, s[i]))).OrderBy(d => d).ToList();
                string told = string.Join("; ", steps1.Select(apart =>
                {
                    int kept = 0;
                    float most = 0f;
                    double sum = 0;
                    foreach (List<Vector3> s in streaks)
                    {
                        int last = 0;
                        kept++;
                        for (int i = 1; i < s.Count; i++)
                        {
                            if (Vector3.Distance(s[i], s[last]) < apart * scale && i < s.Count - 1)
                            {
                                continue;
                            }
                            Vector3 way = s[i] - s[last];
                            for (int k = last + 1; k < i; k++)
                            {
                                float off = Vector3.Cross(s[k] - s[last], way.normalized).magnitude;
                                most = Mathf.Max(most, off);
                                sum += off;
                            }
                            last = i;
                            kept++;
                        }
                    }
                    return $"one every {apart * scale:0.0} m {kept} points, off by {100f * most:0.00} cm at most and {100 * sum / Math.Max(1, streaks.Sum(s => s.Count)):0.000} cm on average";
                }));
                Info($"streaks: {where}", $"'{part.name}' ({part.main.simulationSpace}, scale {scale:0.##}, points at least {part.trails.minVertexDistance} apart): {part.particleCount} streaks, {streaks.Sum(s => s.Count)} points (room for {room} each); "
                    + (steps.Count > 0 ? $"from one to the next {steps[0]:0.00}, {steps[steps.Count / 2]:0.00}, {steps[steps.Count - 1]:0.00} m; " : "") + told
                    + (streaks.Count > 0 ? $"; the first is {Vector3.Distance(streaks[0][0], streaks[0][streaks[0].Count - 1]):0} m long, front {front[0]}, back {back[0]}, {counts[0]} points" : ""));
            }
        }
    }

    /// <summary>The light over the amulets' statues as in the game, or drawn through fewer points: all of it at once, not only what is still to come.</summary>
    private static void StatueLights(bool asInTheGame)
    {
        SmallSavings.LightsOff = asInTheGame;
        LightPoints(asInTheGame ? 0.2f : SmallSavings.LightPointsApart);
    }

    private static void LightPoints(float apart)
    {
        foreach (ParticleSystem light in SmallSavings.Lights.Where(l => l.gameObject.activeInHierarchy))
        {
            ParticleSystem.TrailModule ribbons = light.trails;
            ribbons.minVertexDistance = apart;
            light.Simulate(25f, false, true, true);
            light.Play(false);
        }
    }

    /// <summary>The light over an amulet's statue, drawn through fewer points: two that flew alike, one after the game's way, by turns from near and far.</summary>
    private IEnumerator StatueLightLooksTheSame(string where)
    {
        ParticleSystem light = SmallSavings.Lights.Where(l => l.gameObject.activeInHierarchy).OrderBy(l => Vector3.Distance(l.transform.position, costEye.At)).FirstOrDefault();
        if (light == null)
        {
            Info($"statue: {where}", "no light over a statue here");
            yield break;
        }
        ParticleSystem Copy(float apart)
        {
            ParticleSystem copy = Instantiate(light, light.transform.parent);
            copy.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
            copy.useAutoRandomSeed = false;
            copy.randomSeed = 77;
            ParticleSystem.TrailModule ribbons = copy.trails;
            ribbons.minVertexDistance = apart;
            copy.Simulate(40f, false, true, true);
            copy.Pause(false);
            return copy;
        }
        ParticleSystem game = Copy(0.2f), lean = Copy(SmallSavings.LightPointsApart);
        LinePoints($"{where}, the light over the statue as in the game", new[] { game }, 0.2f, 0.5f, 1f, 2f);
        LinePoints($"{where}, the light over the statue", new[] { lean }, SmallSavings.LightPointsApart);
        Vector3 foot = light.transform.position;
        Info($"statue: {where}", $"at {foot}, {Vector3.Distance(foot, costEye.At):0} m from here; {SmallSavings.Lights.Count()} on this map");
        int solid = HelperFunctions.GetMask(HelperFunctions.LayerType.TerrainMap);
        List<(string, Vector3, Vector3)> places = new List<(string, Vector3, Vector3)>();
        foreach (float away in new[] { 2f, 5f, 10f, 20f, 40f, 80f })
        {
            for (int side = 0; side < 24; side++)
            {
                Vector3 to = foot + Vector3.up * (2f + away * 0.3f), eye = to + Quaternion.Euler(0f, side * 15f, 0f) * Vector3.forward * away;
                if (!Physics.CheckSphere(eye, 0.4f, solid, QueryTriggerInteraction.Ignore) && !Physics.Linecast(eye, to, solid, QueryTriggerInteraction.Ignore))
                {
                    places.Add(($"{away:0} m away", eye, to));
                    break;
                }
            }
        }
        Vector3 wasAt = costEye.At, wasTo = costEye.To;
        light.GetComponent<ParticleSystemRenderer>().enabled = false;
        ParticleSystemRenderer one = game.GetComponent<ParticleSystemRenderer>(), other = lean.GetComponent<ParticleSystemRenderer>();
        yield return SameFrom(where, places, on =>
        {
            one.enabled = on;
            other.enabled = !on;
        }, "the picture of the light over the statue", 5, true, 8);
        costEye.At = wasAt;
        costEye.To = wasTo;
        Destroy(game.gameObject);
        Destroy(lean.gameObject);
        light.GetComponent<ParticleSystemRenderer>().enabled = true;
    }

    /// <summary>
    /// The zombies of the peak in ascent 25's weather, which pushes each of them in every step of the physics: calm and in a gust, as it is and with the
    /// storms' work as in the game; and how many pushes went to the network's library.
    /// </summary>
    private IEnumerator BodiesInTheWeather(List<MushroomZombie> zombies, string how)
    {
        RealCalm(true);
        yield return new WaitForSeconds(2f);
        Harmony watch = new Harmony("ultimateascent.smoketest.forcecalls");
        watch.CreateClassProcessor(typeof(ForceCalls)).Patch();
        Dictionary<string, (long all, long sent, long empty, float seconds)> pushed = new Dictionary<string, (long, long, long, float)>();
        Coroutine care = StartCoroutine(NoNeedlesLeft());
        try
        {
            (string, Action, Action) Way(string what, Action begin, Action end)
            {
                float since = 0f;
                return (what, () => { begin?.Invoke(); ForceCalls.Clear(); since = Time.time; }, () =>
                {
                    pushed.TryGetValue(what, out var had);
                    pushed[what] = (had.all + ForceCalls.All, had.sent + ForceCalls.Sent, had.empty + ForceCalls.Empty, had.seconds + Time.time - since);
                    end?.Invoke();
                });
            }

            void Gust(bool blows) => Blow("wind", blows, blows ? NextGust() : 100000f);
            int before = zombies.Count(z => z != null);
            yield return InTurns($"{zombies.Count} zombies awake, {how}, in ascent 25's weather", new List<(string, Action, Action)>
            {
                Way("calm", null, null),
                Way("calm, the storms' work as in the game", () => StormsAsBefore(true), () => StormsAsBefore(false)),
                Way("a gust", () => Gust(true), () => Gust(false)),
                Way("a gust, the storms' work as in the game", () => { StormsAsBefore(true); Gust(true); }, () => { Gust(false); StormsAsBefore(false); }),
            }, 5, 4f, 3f);
            Info($"body cost: {how}: pushes a second", string.Join("; ", pushed.Select(p => $"{p.Key}: {p.Value.all / p.Value.seconds:0}, of them {p.Value.empty / p.Value.seconds:0} without force, {p.Value.sent / p.Value.seconds:0} through the network's library"))
                + $"; zombies {before} before, {zombies.Count(z => z != null)} after");
            Check($"{how}: in calm weather the storms push nobody", pushed["calm"].all == 0 && pushed["calm, the storms' work as in the game"].all > 0, $"{pushed["calm"].all} and {pushed["calm, the storms' work as in the game"].all} pushes");
        }
        finally
        {
            StopCoroutine(care);
            StormsAsBefore(false);
            watch.UnpatchSelf();
            RealCalm(false);
        }
    }
}
