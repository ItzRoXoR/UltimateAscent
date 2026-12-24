using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using Photon.Pun;
using UltimateAscent.Core;
using UltimateAscent.Features;
using UnityEngine;
using Zorro.Core;

namespace UltimateAscent.SmokeTest;

/// <summary>Where the ground snakes live between the Tropics' two campfires (snakespread, 17).</summary>
internal sealed partial class Runner
{
    /// <summary>
    /// Eight in ten of them on the mountain, no stretch of it that has room left empty, no crowds. Measured: the snakes' spots by height between the campfires and how near each other they are; the
    /// same for ten more draws of spots on this map; the places there are to live at each height, with and without plants
    /// near; the shape of the land from one campfire to the other; and how far the snakes stray from their spots in a minute.
    /// </summary>
    private IEnumerator SnakeSpreadCheck()
    {
        Character local = Local;
        yield return ToTheSnakes();
        List<Snake> snakes = Snakes.All.Where(s => s != null && !s.IsTree).ToList();
        Transform segment = Singleton<MapHandler>.Instance.segments[(int)Segment.Tropics].segmentParent.transform;
        if (Map.CurrentPlace != Place.Tropics || snakes.Count == 0 || !Map.WayThrough(segment, (int)Segment.Tropics, out Vector3 a, out Vector3 b))
        {
            Info("the measuring of where the snakes live is skipped", $"no ground snakes ({Map.CurrentPlace})");
            yield break;
        }
        Info("the Tropics' campfires", $"{a:F0} and {b:F0}: {b.y - a.y:0} m up, {Goats.Flat(a, b):0} m along");
        Info("the land between them", ClimbProfile(a, b));
        Info("the snakes out now", Spots(snakes.Select(s => s.Home).ToList(), a, b));
        foreach (Vector3 home in snakes.Select(s => s.Home).OrderBy(h => h.y))
        {
            Info("a snake's spot", $"{home:F0}, {Up(home, a, b):0.00} of the way up, {Along(home, a, b):0.00} along; {(Snakes.OnTheMountain(home) ? "the mountain" : "the way to it")}; the next snake {snakes.Min(s => s.Home == home ? float.MaxValue : Vector3.Distance(s.Home, home)):0} m off");
        }

        // Ten more draws (nothing spawned), and what there was to choose from.
        int[] total = new int[10];
        List<float> took = new List<float>();
        List<int> onMountain = new List<int>(), crowds = new List<int>();
        int noSky = 0;
        List<string> empty = new List<string>(), buried = new List<string>(), inTrees = new List<string>();
        for (int draw = 0; draw < 10; draw++)
        {
            System.Diagnostics.Stopwatch clock = System.Diagnostics.Stopwatch.StartNew();
            List<Vector3> spots = SnakeSpots(segment);
            took.Add((float)clock.Elapsed.TotalMilliseconds);
            onMountain.Add(spots.Count(Snakes.OnTheMountain));
            buried.AddRange(spots.Where(s => BuriedSpot(s) || NewMobs.InsideRock(s, Vector3.up)).Select(s => $"draw {draw + 1}: {s:F1}"));
            noSky += spots.Count(s => Snakes.OnTheMountain(s) && Looks(s + Vector3.up * 0.3f).sky < 3);
            inTrees.AddRange(spots.Select(s => (s, on: Lies(s))).Where(s => s.on.IndexOf("Tree", StringComparison.OrdinalIgnoreCase) >= 0).Select(s => $"draw {draw + 1}: {s.s:F1} on {s.on}"));
            crowds.Add(spots.Max(s => spots.Count(o => Vector3.Distance(o, s) <= 25f)) - 1);
            for (int fifth = 0; fifth < 5; fifth++)
            {
                int room = Snakes.ClimbCandidates.Count(p => Snakes.BandOf(p.height, 5) == fifth);
                if (room >= 4 && !spots.Any(s => Snakes.OnTheMountain(s) && Snakes.BandOf(s.y, 5) == fifth))
                {
                    empty.Add($"draw {draw + 1}: fifth {fifth + 1}, with {room} places");
                }
            }
            int[] tenths = Tenths(spots.Select(s => s.y), a, b);
            for (int t = 0; t < 10; t++)
            {
                total[t] += tenths[t];
            }
            Info($"draw {draw + 1}", Spots(spots, a, b));
            yield return null;
        }
        Info("ten draws together, by tenths of the height from the lower campfire", $"{string.Join(" ", total)} (of {total.Sum()}); a draw took {took.Average():0} ms, {took.Max():0} at most");
        Info("places on the mountain fit, by tenths of the height (the last draw)", $"all: {string.Join(" ", Tenths(Snakes.ClimbCandidates.Select(c => c.height), a, b))}; a plant within 6 m or grass: "
            + $"{string.Join(" ", Tenths(Snakes.ClimbCandidates.Where(c => c.blades || c.plant <= Snakes.PlantsNear).Select(c => c.height), a, b))}; a plant within 16 m or grass: "
            + $"{string.Join(" ", Tenths(Snakes.ClimbCandidates.Where(c => c.blades || !float.IsInfinity(c.plant)).Select(c => c.height), a, b))}");

        // Every draw: most of them on the mountain, in every fifth of its height that has places to live, none crowded.
        Check("eight in ten of the ground snakes live on the mountain between the Tropics' campfires, every draw (17)", onMountain.All(n => n == Snakes.OnMountain(Snakes.GroundCount)),
            $"on it, draw by draw: {string.Join(" ", onMountain)} of {Snakes.GroundCount}");
        Check("every fifth of the mountain's height with places to live has snakes, every draw (17)", empty.Count == 0,
            $"{(empty.Count == 0 ? "none was left empty" : string.Join("; ", empty))}");
        Check("no ground snake lives buried under another surface or inside a rock, every draw (17)", buried.Count == 0, buried.Count == 0 ? $"none of {total.Sum()}" : $"{buried.Count} of {total.Sum()}: {string.Join("; ", buried)}");
        Info("ground snakes with next to no sky over their spot, if such spots were taken (as before)", NoSky(() => SnakeSpots(segment).Where(Snakes.OnTheMountain).ToList()));
        Check("every ground snake up the mountain lives in the open, the sky over it, every draw (17)", noSky == 0, $"{noSky} of {onMountain.Sum()} with next to no sky over them");
        Check("no ground snake lives up in a tree's crown, every draw (17)", inTrees.Count == 0, inTrees.Count == 0 ? $"none of {total.Sum()}" : $"{inTrees.Count} of {total.Sum()}: {string.Join("; ", inTrees)}");
        Check("the ground snakes do not crowd: never more than three others within 25 m of one (17)", crowds.Max() <= 3, $"the most within 25 m of one, draw by draw: {string.Join(" ", crowds)}");
        Info("maps with the Tropics", TropicsMaps(10));

        // How far they stray: the scout halfway up, where most snakes are within the 120 m in which they move.
        Protect(true);
        Action undo = CalmForMeasuring();
        A17_BeeAmbush.HeldOff = true;
        try
        {
            Vector3 middle = snakes.Select(s => s.Home).OrderBy(h => Mathf.Abs(Up(h, a, b) - 0.5f)).First();
            Vector3 watch = StandNear(middle, 3f, 12f, firm: false) ?? middle;
            local.photonView.RPC("WarpPlayerRPC", RpcTarget.All, watch + Vector3.up * 1.2f, false);
            yield return new WaitForSeconds(1.5f);
            foreach (Snake snake in snakes)
            {
                snake.PlaceAt(snake.Home, snake.Home + Vector3.forward);
                snake.WanderAlone();
            }
            // As they wander, twice a second: whether a snake is inside a rock.
            float start = Time.time, nextLook = start;
            int looks = 0, inside = 0, putBack = snakes.Sum(s => s.PutBacks);
            Dictionary<Snake, float> since = new Dictionary<Snake, float>();
            float longest = 0f;
            string longestAt = "";
            List<string> where = new List<string>();
            while (Time.time - start < 60f)
            {
                yield return null;
                if (Time.time < nextLook)
                {
                    continue;
                }
                nextLook = Time.time + 0.5f;
                foreach (Snake snake in snakes.Where(s => s != null && Vector3.Distance(s.Home, local.Center) < 115f))
                {
                    looks++;
                    if (!NewMobs.InsideRock(snake.Head, snake.OnWall ? snake.WallNormal : Vector3.up))
                    {
                        since.Remove(snake);
                        continue;
                    }
                    inside++;
                    if (!since.ContainsKey(snake))
                    {
                        since[snake] = Time.time;
                        where.Add($"{Time.time - start:0} s: {snake.Head:F1}{(snake.OnWall ? " on a cliff" : "")}, {SeenFromBelow(snake.Head, Snake.HeadLift)}");
                    }
                    if (Time.time - since[snake] > longest)
                    {
                        longest = Time.time - since[snake];
                        longestAt = $"at {snake.Head:F1}, its spot {snake.Home:F1}";
                    }
                }
            }
            // (The snakes' own count: the crabs on the beach are put back too.)
            putBack = snakes.Where(s => s != null).Sum(s => s.PutBacks) - putBack;
            Check("wandering, ground snakes do not stay inside rock, and are not put back at their spots for nothing (17)", looks > 0 && longest < 5f && putBack <= 2, $"looked at {looks} times in 60 s, inside {inside} times, the longest {longest:0.0} s {longestAt}; put back {putBack}; each time one got in: {(where.Count == 0 ? "never" : string.Join(" | ", where.Take(8)))}");
            List<Snake> moved = snakes.Where(s => s != null && Vector3.Distance(s.Home, local.Center) < 115f).ToList();
            Info("how far they strayed in 60 s", $"{moved.Count} snakes: {string.Join("; ", moved.OrderBy(s => s.Home.y).Select(s => $"{s.Head.y - s.Home.y:+0.0;-0.0} m up, {Goats.Flat(s.Head, s.Home):0} m off"))}");
        }
        finally
        {
            foreach (Snake snake in snakes.Where(s => s != null))
            {
                snake.Unaware = false;
            }
            A17_BeeAmbush.HeldOff = false;
            undo();
            Protect(true);
        }
    }

    /// <summary>Some of the game's maps with the Tropics, from all over its list (to run this on: -Biome and the number).</summary>
    private static string TropicsMaps(int most)
    {
        MapBaker baker = SingletonAsset<MapBaker>.Instance;
        int maps = baker.ScenePaths.Length;
        List<string> with = new List<string>();
        for (int i = 0; i < maps && with.Count < most; i++)
        {
            int map = i * 23 % maps;
            if ((MapFiles.Biomes(Application.streamingAssetsPath + "/maps", baker.GetLevel(map)) ?? "").Contains("T"))
            {
                with.Add(System.IO.Path.GetFileNameWithoutExtension(baker.ScenePaths[map]).Replace("Level_", ""));
            }
        }
        return string.Join(" ", with.Distinct());
    }

    private static float Up(Vector3 at, Vector3 a, Vector3 b) => (at.y - a.y) / Mathf.Max(b.y - a.y, 1f);

    private static float Along(Vector3 at, Vector3 a, Vector3 b)
    {
        Vector3 way = Vector3.ProjectOnPlane(b - a, Vector3.up);
        return Vector3.Dot(at - a, way) / Mathf.Max(way.sqrMagnitude, 1f);
    }

    private static int[] Tenths(IEnumerable<float> heights, Vector3 a, Vector3 b)
    {
        int[] tenths = new int[10];
        foreach (float height in heights)
        {
            tenths[Mathf.Clamp(Mathf.FloorToInt((height - a.y) / Mathf.Max(b.y - a.y, 1f) * 10f), 0, 9)]++;
        }
        return tenths;
    }

    private static string Spots(List<Vector3> spots, Vector3 a, Vector3 b)
    {
        List<float> next = spots.Select((s, i) => spots.Where((_, j) => j != i).Select(o => Vector3.Distance(o, s)).DefaultIfEmpty(float.NaN).Min()).OrderBy(d => d).ToList();
        int crowded = spots.Max(s => spots.Count(o => Vector3.Distance(o, s) <= 25f));
        return $"{spots.Count} by tenths of the height: {string.Join(" ", Tenths(spots.Select(s => s.y), a, b))}; {spots.Count(Snakes.OnTheMountain)} on the mountain; the nearest other snake {next[0]:0}-{next[next.Count - 1]:0} m off, {next[next.Count / 2]:0} in the middle; at most {crowded} within 25 m of one";
    }

    /// <summary>At each twentieth of the way: the heights of the open ground across it (the lowest, the middle, the highest), and how much of it is the climb's wall.</summary>
    private static string ClimbProfile(Vector3 a, Vector3 b)
    {
        Vector3 along = Vector3.ProjectOnPlane(b - a, Vector3.up);
        Vector3 across = Vector3.Cross(Vector3.up, along.normalized);
        List<string> land = new List<string>();
        for (int step = 0; step <= 20; step++)
        {
            List<RaycastHit> tops = new List<RaycastHit>();
            for (float side = -60f; side <= 60f; side += 10f)
            {
                Vector3 over = a + along * (step / 20f) + across * side;
                if (Physics.Raycast(new Vector3(over.x, Mathf.Max(a.y, b.y) + 200f, over.z), Vector3.down, out RaycastHit top, 600f, HelperFunctions.terrainMapMask))
                {
                    tops.Add(top);
                }
            }
            if (tops.Count > 0)
            {
                List<float> heights = tops.Select(t => t.point.y - a.y).OrderBy(h => h).ToList();
                land.Add($"{step / 20f:0.00}: {heights[0]:0}/{heights[heights.Count / 2]:0}/{heights[heights.Count - 1]:0} m, {tops.Count(t => NewMobs.OnTheClimb(t.point)) * 100 / tops.Count}% wall");
            }
        }
        return string.Join("; ", land);
    }
}
