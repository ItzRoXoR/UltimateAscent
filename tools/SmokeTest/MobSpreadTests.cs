using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using UltimateAscent.Core;
using UltimateAscent.Features;
using UnityEngine;
using Zorro.Core;

namespace UltimateAscent.SmokeTest;

/// <summary>Where the crabs and the goats live along their part of the map, measured (mobspread, only when asked).</summary>
internal sealed partial class Runner
{
    /// <summary>
    /// As for the ground snakes (see SnakeSpreadCheck): the shape of the land and how much of it the mob's rule (the crabs'
    /// NewMobs.OnTheClimb, by the names of the map's terrain; the goats' Goats.OnTheMountain, by height) calls the climb at each height, the places fit to live at each
    /// height, where the mobs out now live, and ten more draws of their spots (nothing spawned).
    /// </summary>
    private IEnumerator MobSpreadProbe()
    {
        Protect(true);
        try
        {
            WaterZone[] water = UnityEngine.Object.FindObjectsByType<WaterZone>(FindObjectsSortMode.None);
            Transform beach = Singleton<MapHandler>.Instance.segments[0].segmentParent.transform;
            for (float until = Time.time + 10f; Time.time < until && Map.CurrentPlace == Place.Shore && Crabs.Spawned == 0;)
            {
                yield return null;
            }
            if (Map.CurrentPlace == Place.Shore && Crabs.Way(out Vector3 a, out Vector3 b, beach))
            {
                yield return MeasureSpread("crabs", a, b, Crabs.SpotSpread, BeachCrabs().Select(c => c.startPos).ToList(), () => CrabSpots(beach), NewMobs.OnTheClimb,
                    hit => Vector3.Angle(hit.normal, Vector3.up) <= Crabs.SpotSlope && !NewMobs.ByCampfire(hit.point) && Map.TryGetBiome(hit.collider, out Biome.BiomeType biome) && biome == Biome.BiomeType.Shore
                        && Crabs.LevelAround(hit.point) && !GroundItems.InWater(hit.point, water));
            }
            else
            {
                Info("the crabs are not measured", $"{Map.CurrentPlace}");
            }

            MapHandler.JumpToSegment(Segment.Alpine);
            yield return new WaitForSeconds(8f);
            for (float until = Time.time + 10f; Time.time < until && (Piecemeal.Busy || Goats.All.Count == 0);)
            {
                yield return null;
            }
            Transform alps = Singleton<MapHandler>.Instance.segments[(int)Segment.Alpine].segmentParent.transform;
            if (Map.CurrentPlace == Place.Alpine && Map.WayThrough(alps, (int)Segment.Alpine, out Vector3 from, out Vector3 to))
            {
                water = UnityEngine.Object.FindObjectsByType<WaterZone>(FindObjectsSortMode.None);
                yield return MeasureSpread("goats", from, to, Goats.SpotSpread, Goats.All.Where(g => g != null).Select(g => g.Home).ToList(), () => GoatSpots(alps), Goats.OnTheMountain,
                    hit => Vector3.Angle(hit.normal, Vector3.up) <= Goats.SpotSlope && Map.TryGetBiome(hit.collider, out Biome.BiomeType biome) && biome == Biome.BiomeType.Alpine
                        && !NewMobs.ByCampfire(hit.point) && Goats.Flat(hit.point, from) >= Goats.AwayFromEnds && Goats.Flat(hit.point, to) >= Goats.AwayFromEnds
                        && Goat.RoomAt(hit.point) && Goats.LevelAround(hit.point) && !GroundItems.InWater(hit.point, water));
            }
            else
            {
                Info("the goats are not measured", $"{Map.CurrentPlace}; a map with the Alps");
            }
            Info("maps with the Alps", AlpsMaps(10));
        }
        finally
        {
            Protect(false);
        }
    }

    /// <summary>Groups as the goats spawn in: one or two, up to the most.</summary>
    private static List<int> GoatGroups()
    {
        List<int> groups = new List<int>();
        for (int count = 0; count < Goats.MaxGoats;)
        {
            int size = UnityEngine.Random.value < 0.5f && count + 2 <= Goats.MaxGoats ? 2 : 1;
            groups.Add(size);
            count += size;
        }
        return groups;
    }

    private IEnumerator MeasureSpread(string who, Vector3 a, Vector3 b, float side, List<Vector3> now, Func<List<Vector3>> draw, Func<Vector3, bool> rule, Func<RaycastHit, bool> fits)
    {
        Info($"{who}: their way", $"{a:F0} to {b:F0}: {b.y - a.y:0} m up, {Goats.Flat(a, b):0} m along");
        Info($"{who}: the land on it", ClimbProfile(a, b));
        yield return null;

        // What there is to choose from, by tenths of the height: the surface seen from above (all the mobs' own search looks
        // at), what of it is fit, what of that the rule calls the climb; and the fit places on every surface down the line.
        Vector3 along = Vector3.ProjectOnPlane(b - a, Vector3.up);
        Vector3 across = Vector3.Cross(Vector3.up, along.normalized);
        float top = Mathf.Max(a.y, b.y) + 250f, depth = top - Mathf.Min(a.y, b.y) + 150f;
        List<float> land = new List<float>(), landWall = new List<float>(), fit = new List<float>(), fitWall = new List<float>(), below = new List<float>();
        for (int i = 0; i < 6000; i++)
        {
            Vector3 over = a + along * UnityEngine.Random.value + across * UnityEngine.Random.Range(-side, side);
            List<RaycastHit> surfaces = Goat.Surfaces(new Vector3(over.x, top, over.z), depth, 6);
            for (int s = 0; s < surfaces.Count; s++)
            {
                RaycastHit hit = surfaces[s];
                bool good = fits(hit);
                if (s > 0)
                {
                    if (good && (who == "goats" && hit.point.y >= NewMobs.MountainBetween(a, b).foot ? NewMobs.InTheOpen(hit.point) : !NewMobs.UnderTheMap(hit.point)))
                    {
                        below.Add(hit.point.y);
                    }
                    continue;
                }
                bool wall = rule(hit.point);
                land.Add(hit.point.y);
                if (wall)
                {
                    landWall.Add(hit.point.y);
                }
                if (good)
                {
                    fit.Add(hit.point.y);
                    if (wall)
                    {
                        fitWall.Add(hit.point.y);
                    }
                }
            }
            if (i % 500 == 499)
            {
                yield return null;
            }
        }
        string By(IEnumerable<float> heights) => string.Join(" ", Tenths(heights, a, b));
        Info($"{who}: the land from above, by tenths of the height", $"all: {By(land)}; called the climb: {By(landWall)}");
        Info($"{who}: places fit to live, by tenths of the height", $"seen from above: {By(fit)} ({fit.Count}); called the climb: {By(fitWall)} ({fitWall.Count}); under something: {By(below)} ({below.Count})");
        Info($"{who}: out now", MobSpots(now, a, b, rule));
        foreach (Vector3 home in now.OrderBy(h => h.y))
        {
            Info($"{who}: a spot", $"{home:F0}, {Up(home, a, b):0.00} of the way up, {Along(home, a, b):0.00} along, {(rule(home) ? "the climb" : "the way to it")} by the rule");
        }
        int[] total = new int[10];
        int meant = 0, foot = 0, middle = 0, high = 0;
        List<float> took = new List<float>();
        List<string> wrong = new List<string>();
        (float foot, float top) mountain = NewMobs.MountainBetween(a, b);
        int[] room = new int[5], drawsWith = new int[5];
        foreach (float height in fit.Concat(below).Where(y => y >= mountain.foot))
        {
            room[NewMobs.BandOf(height, mountain, 5)]++;
        }
        for (int d = 0; d < 10; d++)
        {
            System.Diagnostics.Stopwatch clock = System.Diagnostics.Stopwatch.StartNew();
            List<Vector3> spots = draw();
            took.Add((float)clock.Elapsed.TotalMilliseconds);
            List<Vector3> onIt = spots.Where(s => s.y >= mountain.foot).ToList();
            foreach (int fifth in onIt.Select(s => NewMobs.BandOf(s.y, mountain, 5)).Distinct())
            {
                drawsWith[fifth]++;
            }
            if (Mathf.Abs(onIt.Count - NewMobs.OnClimb(spots.Count)) > 1 || spots.Any(NewMobs.UnderTheMap) || who == "goats" && (spots.Any(BuriedSpot) || onIt.Any(s => Looks(s + Vector3.up * 0.3f).sky < 3)))
            {
                wrong.Add($"draw {d + 1}: {onIt.Count} of {spots.Count} on the mountain, {spots.Count(NewMobs.UnderTheMap)} under the map, {spots.Count(BuriedSpot)} buried under another surface, {onIt.Count(s => Looks(s + Vector3.up * 0.3f).sky < 3)} with next to no sky over them");
            }
            int[] tenths = Tenths(spots.Select(s => s.y), a, b);
            for (int t = 0; t < 10; t++)
            {
                total[t] += tenths[t];
            }
            // Those put on the climb by the rule: how many of them are really at its foot (or by the camp before it, or lower).
            foreach (float up in spots.Where(rule).Select(s => Up(s, a, b)))
            {
                meant++;
                foot += up < 0.1f ? 1 : 0;
                middle += up >= 0.2f && up < 0.7f ? 1 : 0;
                high += up >= 0.7f ? 1 : 0;
            }
            Info($"{who}: draw {d + 1}", MobSpots(spots, a, b, rule));
            yield return null;
        }
        Info($"{who}: ten draws together, by tenths of the height", $"{string.Join(" ", total)} (of {total.Sum()}); of the {meant} on the climb by the rule: {foot} below a tenth of the height, {middle} from 20% to 70% of it, {high} above that; a draw took {took.Average():0} ms, {took.Max():0} at most");
        if (who == "goats")
        {
            Info("goats with next to no sky over their spot, if such spots were taken (as before)", NoSky(() => draw().Where(s => s.y >= mountain.foot).ToList()));
            Check("seven in ten of the goats live on the mountain between the Alps' campfires, none under the map, every draw (17)", wrong.Count == 0, wrong.Count == 0 ? "all ten draws" : string.Join("; ", wrong));
            Check("every fifth of the Alps' mountain with places to live has goats in most draws (17)", Enumerable.Range(0, 5).All(f => room[f] < 4 || drawsWith[f] >= 7),
                $"draws of ten with goats there, from the foot: {string.Join(" ", drawsWith)}; places there: {string.Join(" ", room)}");
        }
    }

    /// <summary>The spots the host would find for the ground snakes, and for the goats, now: looked for at once.</summary>
    private static List<Vector3> SnakeSpots(Transform segment)
    {
        List<Vector3> spots = new List<Vector3>();
        Piecemeal.AtOnce(Snakes.GroundSpots(spots, segment, Snakes.GroundCount));
        return spots;
    }

    private static List<Vector3> CrabSpots(Transform beach)
    {
        List<Vector3> places = new List<Vector3>();
        Piecemeal.AtOnce(Crabs.Places(beach, places));
        return places;
    }

    private static List<Vector3> GoatSpots(Transform segment)
    {
        List<Vector3[]> places = new List<Vector3[]>();
        Piecemeal.AtOnce(Goats.Places(places, GoatGroups(), segment));
        return places.SelectMany(p => p).ToList();
    }

    /// <summary>The search for places for these took a little of many frames: none held the game up.</summary>
    private void NeverHeldUp(string search)
    {
        List<double> steps = LayoutTimes.StepsOf(search);
        Check($"the search for places for {search} never holds the game up", steps.Count > 0 && steps.Max() < 60.0,
            $"{steps.Count} frames, the longest {string.Join(", ", steps.OrderByDescending(s => s).Take(4).Select(s => s.ToString("0")))} ms, {steps.Sum():0} ms in all; {LayoutTimes.Report()}");
    }

    private static string MobSpots(List<Vector3> spots, Vector3 a, Vector3 b, Func<Vector3, bool> rule)
    {
        if (spots.Count < 2)
        {
            return $"{spots.Count}";
        }
        List<float> next = spots.Select((s, i) => spots.Where((_, j) => j != i).Min(o => Vector3.Distance(o, s))).OrderBy(d => d).ToList();
        return $"{spots.Count} by tenths of the height: {string.Join(" ", Tenths(spots.Select(s => s.y), a, b))}; by tenths along: {string.Join(" ", AlongTenths(spots, a, b))}; {spots.Count(rule)} on the climb by the rule, "
            + $"{spots.Count(s => Up(s, a, b) >= 0.05f)} above a twentieth of the height; the nearest other {next[0]:0}-{next[next.Count - 1]:0} m off, {next[next.Count / 2]:0} in the middle; at most {spots.Max(s => spots.Count(o => Vector3.Distance(o, s) <= 25f))} within 25 m of one";
    }

    private static int[] AlongTenths(IEnumerable<Vector3> spots, Vector3 a, Vector3 b)
    {
        int[] tenths = new int[10];
        foreach (Vector3 spot in spots)
        {
            tenths[Mathf.Clamp(Mathf.FloorToInt(Along(spot, a, b) * 10f), 0, 9)]++;
        }
        return tenths;
    }

    /// <summary>Some of the game's maps with the Alps, from all over its list (to run this on: -Biome and the number).</summary>
    private static string AlpsMaps(int most)
    {
        MapBaker baker = SingletonAsset<MapBaker>.Instance;
        int maps = baker.ScenePaths.Length;
        List<string> with = new List<string>();
        for (int i = 0; i < maps && with.Count < most; i++)
        {
            int map = i * 23 % maps;
            if ((MapFiles.Biomes(Application.streamingAssetsPath + "/maps", baker.GetLevel(map)) ?? "").Contains("A"))
            {
                with.Add(System.IO.Path.GetFileNameWithoutExtension(baker.ScenePaths[map]).Replace("Level_", ""));
            }
        }
        return string.Join(" ", with.Distinct());
    }
}
