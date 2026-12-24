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

/// <summary>A snake after a scout who is above it, up a tree or on a vine (snakeabove, 17).</summary>
internal sealed partial class Runner
{
    /// <summary>Somewhere above the ground to be: on a tree (or whatever else a snake does not live on), or hanging on a vine.</summary>
    private sealed class HighSpot
    {
        internal Vector3 at;
        internal Vector3 under;
        internal string on = "";
        internal JungleVine vine;
        internal float High => at.y - under.y;
    }

    /// <summary>Places (on Level_139) where this once went wrong, tried first where the map has them: a crown it did not come down from, a vine it found no way up, a vine it wound up beside.</summary>
    private static readonly Vector3[] HardSpots = { new Vector3(48f, 527f, 363f), new Vector3(-59f, 258f, 307f), new Vector3(-96f, 222f, 302f) };

    /// <summary>A way longer than this takes a snake more than the time it is watched for (at most 1.5 m/s where it is steep).</summary>
    private const float LongestWay = 40f;

    private sealed class LongLook
    {
        /// <summary>The shortest way found (infinite with none).</summary>
        internal float far = float.PositiveInfinity;
        internal string how = "";
    }

    /// <summary>How far apart the two of its body's bones furthest from each other are.</summary>
    private static float AcrossOf(Snake snake)
    {
        float across = 0f;
        for (int b = 0; b < snake.bones.Length; b += 2)
        {
            for (int c = b + 2; c < snake.bones.Length; c += 2)
            {
                across = Mathf.Max(across, Vector3.Distance(snake.bones[b].position, snake.bones[c].position));
            }
        }
        return across;
    }

    private sealed class Above
    {
        internal float smallest = float.MaxValue;
        internal string smallestAt = "";
        internal float bunched;
        internal float underneath;
        internal float nearest = float.MaxValue;
        internal float bitAfter = -1f;
        internal string trace = "";
    }

    private IEnumerator SnakeAboveCheck()
    {
        Character local = Local;
        if (Singleton<MapHandler>.Instance.currentSegment < (int)Segment.Tropics)
        {
            MapHandler.JumpToSegment(Segment.Tropics);
            yield return new WaitForSeconds(8f);
        }
        for (float until = Time.time + 10f; Time.time < until && (Piecemeal.Busy || Snakes.All.Count == 0);)
        {
            yield return null;
        }
        List<Snake> snakes = Snakes.All.Where(s => s != null).ToList();
        Snake ground = snakes.FirstOrDefault(s => !s.IsTree), tree = snakes.FirstOrDefault(s => s.IsTree);
        if (Map.CurrentPlace != Place.Tropics || ground == null)
        {
            Info("the checks of a snake below a scout are skipped", $"no Tropics with snakes here ({Map.CurrentPlace})");
            yield break;
        }
        List<Vector3> round = snakes.Select(s => s.Home).ToList();
        List<HighSpot> trees = TreePerches(round, 4, out string looked), vines = VinePerches(3);
        Info("places above the ground to be", string.Join("; ", trees.Concat(vines).Select(p => $"{p.on} at {p.at:F0}, {p.High:0.0} m up")));
        Info("what there is above the ground there", looked);
        Protect(true);
        Action undo = CalmForMeasuring();
        A17_BeeAmbush.HeldOff = true;
        foreach (Snake snake in snakes)
        {
            snake.Ignore();
        }
        // The searches' time only while a snake is watched (the test's own long looks slow the game down after that).
        List<string> times = new List<string>();
        double most = 0.0;
        string mostWhile = "";
        try
        {
            List<(Snake snake, HighSpot perch)> cases = new List<(Snake, HighSpot)>();
            cases.AddRange(trees.Take(3).Select(p => (ground, p)));
            cases.AddRange(vines.Take(2).Select(p => (ground, p)));
            if (tree != null)
            {
                cases.AddRange(trees.Skip(Mathf.Min(3, trees.Count - 1)).Take(1).Select(p => (tree, p)));
                cases.AddRange(vines.Skip(Mathf.Min(2, vines.Count - 1)).Take(1).Select(p => (tree, p)));
            }
            int n = 0;
            foreach ((Snake snake, HighSpot perch) in cases)
            {
                n++;
                string kind = snake.IsTree ? "a tree snake" : "a ground snake";
                Vector3? start = StandNear(perch.under, 3f, 6f) ?? StandNear(perch.under, 2f, 6f, firm: false);
                if (!start.HasValue)
                {
                    Info($"{kind} below {perch.on} is not checked", "no ground round its foot");
                    continue;
                }
                EndSnakeBites(local);
                yield return GetOnto(local, perch);
                snake.Ignore();
                snake.PlaceAt(start.Value + Vector3.up * snake.radius, perch.at);
                yield return new WaitForSeconds(0.3f);
                snake.Unaware = false;
                snake.GoFor(local);
                snake.state = Snake.State.Chasing;
                Above seen = new Above();
                Snake.MostMilliseconds = 0.0;
                yield return WatchBelow(local, snake, perch, $"snake-below-{n}", seen);
                if (Snake.MostMilliseconds > most)
                {
                    most = Snake.MostMilliseconds;
                    mostWhile = $"{Snake.MostWhile}{(Snake.MostHadCleanup ? "; the game's memory was cleaned up in it" : "")}";
                }
                times.Add($"{Snake.MostMilliseconds:0.0}");
                LongLook look = new LongLook();
                if (seen.bitAfter < 0f)
                {
                    yield return WayThere(snake, local.Center, start.Value, look);
                    yield return WayThere(snake, local.Center, null, look);
                }
                Check($"{kind} gets to a scout {(perch.vine != null ? "on a vine" : "up a tree")} above it, if there is a way it can go in that time (17)", seen.bitAfter >= 0f || look.far > LongestWay,
                    $"{perch.on}, {perch.High:0.0} m up: {(seen.bitAfter >= 0f ? $"bit them after {seen.bitAfter:0.0} s" : $"did not get to them, {seen.nearest:0.0} m off at the nearest{look.how}")}");
                Check($"{kind} below a scout {(perch.vine != null ? "on a vine" : "up a tree")} does not shrink into a point (17)", seen.bunched < 0.2f,
                    $"{perch.on}: its body at the least {seen.smallest:0.00} m across ({seen.smallestAt}; it is {snake.Length:0.0} m long), under a quarter of its length for {seen.bunched:0.0} s; {seen.underneath:0.0} s right beneath them");
                Info($"its way {n}, every second", seen.trace);
                bool up = snake.Head.y - perch.under.y > 2f;
                string from = $"{snake.Head.y - perch.under.y:0.0} m up, {snake.Doing}";
                snake.returningSince = Time.time;
                snake.Ignore();
                if (up)
                {
                    float since = Time.time, downAfter = -1f, nextTrace = 0f;
                    string down = "";
                    while (Time.time - since < 40f && downAfter < 0f)
                    {
                        yield return null;
                        if (Time.time - since >= nextTrace)
                        {
                            nextTrace += 0.5f;
                            down += $"{snake.Doing} {snake.Head:F1}{(snake.Clinging ? " holding on" : "")}{(snake.CrawlStop.Length > 0 ? $" [{snake.CrawlStop}]" : "")}; ";
                            snake.CrawlStop = "";
                        }
                        // On the ground, or on rock (which it may crawl down).
                        if ((snake.OnWall && !snake.offRock) || (!snake.Clinging && Physics.Raycast(snake.Head + Vector3.up * 0.2f, Vector3.down, out RaycastHit under, 0.6f, HelperFunctions.terrainMapMask) && Snake.Climbable(under.collider)))
                        {
                            downAfter = Time.time - since;
                        }
                    }
                    Check($"its hunt over, {kind} comes down from {(perch.vine != null ? "a vine" : "a tree")} (17)", downAfter >= 0f,
                        $"{from}; on the ground after {downAfter:0.0} s; now {snake.Doing} at {snake.Head:F1}, holding on {snake.Clinging}; every half second: {down}");
                }
            }
        }
        finally
        {
            Info("the snakes' searches for a way", $"ways taken {Snake.WaysTaken}; at most {Snake.MostLookedAt} places looked at for one, {most:0.00} ms of it in a frame ({mostWhile}); chase by chase {string.Join(" ", times)} ms; in the very first search {Snake.MostInFirst:0.00} ms; a way laid out in {Snake.MostToLay:0.00} ms at most");
            foreach (Snake snake in snakes.Where(s => s != null))
            {
                snake.Unaware = false;
                snake.GoHomeNow();
                snake.state = snake.IsTree ? Snake.State.Sleeping : Snake.State.Wandering;
            }
            A17_BeeAmbush.HeldOff = false;
            Snakes.Venom.EndAll();
            undo();
            Protect(true);
        }
    }

    /// <summary>What a bite left behind ends (the poison, the collapses that would make them fall off where they are).</summary>
    private void EndSnakeBites(Character local)
    {
        Snakes.Venom.EndAll();
        ClearStatuses(local.refs.afflictions);
        local.data.fallSeconds = 0f;
    }

    /// <summary>One for all the tests' own looks (a new one each time is a lot of memory to clean up, in the frames that are timed).</summary>
    private static readonly Snake.WaySearch testSearch = new Snake.WaySearch();

    private static float Length(Snake.WaySearch search)
    {
        float far = 0f;
        List<(Vector3 at, Vector3 up, Collider on)> points = search.Points();
        for (int i = 1; i < points.Count; i++)
        {
            far += Vector3.Distance(points[i - 1].at, points[i].at);
        }
        return far;
    }

    /// <summary>For a scout it did not get to: whether there is a way at all, looked for with far more room than a snake has (60,000 places, not 16,000).</summary>
    private static IEnumerator WayThere(Snake snake, Vector3 scout, Vector3? ground, LongLook look)
    {
        // From where it was put, or from where it lies now.
        Vector3 from = ground.HasValue ? ground.Value + Vector3.up * snake.radius : snake.Head, up = Vector3.up;
        Collider on = null;
        if (!ground.HasValue && !snake.StandsOn(out from, out up, out on))
        {
            look.how += "; it lies on nothing now";
            yield break;
        }
        Snake.WaySearch search = testSearch;
        search.Limit = 60000;
        search.Weight = 1.3f;
        search.Begin(from, up, on, scout, snake.radius, snake.Length * 0.85f);
        while (!search.Finished)
        {
            System.Diagnostics.Stopwatch clock = System.Diagnostics.Stopwatch.StartNew();
            while (!search.Finished && clock.ElapsedMilliseconds < 40)
            {
                search.Step();
            }
            yield return null;
        }
        float far = search.Found ? Length(search) : 0f;
        if (search.Whole)
        {
            look.far = Mathf.Min(look.far, far);
        }
        look.how += $"; looked for with room for 60000 places from {(ground.HasValue ? "where it was put" : $"where it lies now ({(on != null ? on.name : "nothing")}, facing {up.y:0.0} up)")}: "
            + $"{(search.Whole ? $"a way, {far:0} m long" : search.Found ? $"part of the way, {far:0} m long" : $"no way, {search.places.Min(p => Vector3.Distance(p.At, from)):0.0} m from it at the nearest")}, after {search.Looked} places";
    }

    /// <summary>Up onto a perch: stood on it, or (a vine) taken hold of the game's way.</summary>
    private IEnumerator GetOnto(Character local, HighSpot perch)
    {
        if (local.data.isVineClimbing)
        {
            local.refs.vineClimbing.Stop();
        }
        local.data.currentStamina = 1f;
        local.photonView.RPC("WarpPlayerRPC", RpcTarget.All, perch.at + (perch.vine != null ? Vector3.right * 0.4f : Vector3.up * 1.2f), false);
        yield return new WaitForSeconds(0.2f);
        for (float until = Time.time + 4f; Time.time < until && local.warping;)
        {
            yield return null;
        }
        if (perch.vine != null)
        {
            local.refs.vineClimbing.lastInteractedVineTime = 0f;
            perch.vine.Interact(local);
        }
        yield return new WaitForSeconds(0.7f);
    }

    /// <summary>The snake after the scout, 30 s at most or until it bites: how small its body gets while it chases, how near it gets.</summary>
    private IEnumerator WatchBelow(Character local, Snake snake, HighSpot perch, string picture, Above seen)
    {
        int bites = Snakes.BitesTaken;
        float start = Time.time, nextTrace = 0f;
        bool pictured = false;
        List<string> trace = new List<string>();
        // (On its way to them after 30 s, or striking, it is watched until it has bitten, 20 s more at most.)
        while (Time.time - start < 30f || ((snake.OnRoute || snake.Doing == "Rearing" || snake.Doing == "Lunging") && Time.time - start < 50f))
        {
            yield return null;
            float since = Time.time - start;
            local.data.currentStamina = 1f;
            if (perch.vine == null ? Vector3.Distance(local.Center, perch.at) > 4f : !local.data.isVineClimbing)
            {
                // Slipped off it: back on.
                trace.Add($"{since:0} s: the scout came off it, put back");
                EndSnakeBites(local);
                yield return GetOnto(local, perch);
                start += Time.time - start - since;
                continue;
            }
            if (snake.Doing == "Chasing")
            {
                float across = AcrossOf(snake);
                if (across < seen.smallest)
                {
                    seen.smallest = across;
                    seen.smallestAt = $"at {since:0.0} s";
                }
                seen.bunched += across < snake.Length * 0.25f ? Time.deltaTime : 0f;
                seen.underneath += Goats.Flat(snake.Head, local.Center) < 0.5f && local.Center.y - snake.Head.y > Snakes.LungeFrom ? Time.deltaTime : 0f;
            }
            float away = Vector3.Distance(snake.Head, local.Center);
            seen.nearest = Mathf.Min(seen.nearest, away);
            if (since >= nextTrace)
            {
                nextTrace = since + 1f;
                trace.Add($"{snake.Doing}{(snake.OnRoute ? " on its way" : snake.searching ? " looking" : "")} {away:0.0} m off, {local.Center.y - snake.Head.y:0.0} below, {Goats.Flat(snake.Head, local.Center):0.0} across{(snake.Clinging ? $" holding on (facing {snake.WallNormal.y:0.0} up)" : "")}{(snake.CrawlStop.Length > 0 ? $" [{snake.CrawlStop}]" : "")}");
                snake.CrawlStop = "";
                if (snake.LastSearch.Length > 0)
                {
                    trace.Add("(" + snake.LastSearch + ")");
                    snake.LastSearch = "";
                }
            }
            if (!pictured && since > 9f)
            {
                pictured = true;
                LookAtPoint(local, snake.Head);
                yield return new WaitForSeconds(0.4f);
                Screenshot(picture);
            }
            if (Snakes.BitesTaken > bites)
            {
                seen.bitAfter = since;
                break;
            }
        }
        seen.trace = string.Join("; ", trace);
    }

    /// <summary>
    /// Places to stand up a tree (anything solid with a crown or a trunk that snakes do not live on), 3.5-16 m above the
    /// Tropics' ground right below, the trees nearest to some points first; each up another tree.
    /// </summary>
    private static List<HighSpot> TreePerches(List<Vector3> near, int most, out string looked)
    {
        Dictionary<string, int[]> things = new Dictionary<string, int[]>();
        List<HighSpot> found = new List<HighSpot>();
        List<Collider> trees = UnityEngine.Object.FindObjectsByType<Collider>(FindObjectsSortMode.None)
            .Where(c => !c.isTrigger && (HelperFunctions.terrainMapMask & (1 << c.gameObject.layer)) != 0 && !Snake.Climbable(c) && !Map.IsOtherBiome(c, Biome.BiomeType.Tropics)
                && new[] { "tree", "palm", "trunk", "branch" }.Any(w => $"{c.name} {c.transform.parent?.name}".IndexOf(w, StringComparison.OrdinalIgnoreCase) >= 0))
            .OrderBy(c => HardSpots.Any(h => c.bounds.SqrDistance(h) < 1f) ? 0 : 1).ThenBy(c => near.Min(p => Vector3.Distance(p, c.bounds.center))).ToList();
        foreach (Collider tree in trees)
        {
            if (found.Count >= most)
            {
                break;
            }
            string name = $"{tree.name} in {tree.transform.parent?.name}".Split('(')[0].Trim();
            if (!things.TryGetValue(name, out int[] seen))
            {
                things[name] = seen = new int[7];
            }
            for (int attempt = 0; attempt < 40; attempt++)
            {
                Vector3 over = new Vector3(UnityEngine.Random.Range(tree.bounds.min.x, tree.bounds.max.x), tree.bounds.max.y + 0.5f, UnityEngine.Random.Range(tree.bounds.min.z, tree.bounds.max.z));
                if (!tree.Raycast(new Ray(over, Vector3.down), out RaycastHit top, tree.bounds.size.y + 1f))
                {
                    seen[0]++;
                    continue;
                }
                RaycastHit under = Goat.Surfaces(top.point + Vector3.down * 0.05f, 20f).FirstOrDefault(g => Snake.Climbable(g.collider));
                float high = under.collider != null ? top.point.y - under.point.y : -1f;
                int why = high < 3.5f || high > 16f ? 1 : top.normal.y < 0.75f ? 2 : under.normal.y < 0.65f || NewMobs.UnderTheMap(under.point) ? 3
                    : Physics.CheckCapsule(top.point + Vector3.up * 0.55f, top.point + Vector3.up * 1.6f, 0.3f, HelperFunctions.terrainMapMask) ? 4 : Hazard(top.point + Vector3.up, 1.5f) ? 5 : 6;
                seen[why]++;
                if (why == 6 && found.All(f => Vector3.Distance(f.at, top.point) > 10f))
                {
                    found.Add(new HighSpot { at = top.point, under = under.point, on = name });
                    break;
                }
            }
        }
        looked = $"{trees.Count} trees' parts (missed / not 3.5-16 m up / too steep / no flat ground right below / no room / something harmful / good) " + string.Join("; ", things.Select(t => $"{t.Key}: {string.Join("/", t.Value)}"));
        return found;
    }

    /// <summary>Places on the hanging vines 3.5-9 m above the Tropics' ground right below.</summary>
    private static List<HighSpot> VinePerches(int most)
    {
        List<HighSpot> found = new List<HighSpot>();
        foreach (JungleVine vine in UnityEngine.Object.FindObjectsByType<JungleVine>(FindObjectsSortMode.None)
            .OrderBy(v => v.colliderRoot != null && v.colliderRoot.Cast<Transform>().Any(part => HardSpots.Any(h => Vector3.Distance(h, part.position) < 1.5f)) ? 0 : 1).ThenBy(_ => UnityEngine.Random.value))
        {
            if (found.Count >= most)
            {
                break;
            }
            if (vine.colliderType != JungleVine.ColliderType.Capsule || vine.colliderRoot == null || vine.colliderRoot.childCount < 20)
            {
                continue;
            }
            for (int i = 8; i < vine.colliderRoot.childCount - 8; i += 2)
            {
                Vector3 at = vine.colliderRoot.GetChild(i).position;
                if (Physics.Raycast(at, Vector3.down, out RaycastHit under, 12f, HelperFunctions.terrainMapMask) && under.distance > 4.5f && under.distance < 10f && under.normal.y > 0.75f
                    && Snake.Climbable(under.collider) && !Physics.CheckCapsule(at, at + Vector3.down * 2f, 0.4f, HelperFunctions.terrainMapMask) && !Hazard(at, 2f))
                {
                    Vector3 along = (vine.colliderRoot.GetChild(i + 1).position - at).normalized;
                    string ends = $"{Vector3.Distance(at, vine.colliderRoot.GetChild(0).position):0} and {Vector3.Distance(at, vine.colliderRoot.GetChild(vine.colliderRoot.childCount - 1).position):0} m from its ends";
                    found.Add(new HighSpot { at = at, under = under.point, vine = vine, on = $"{vine.name} (layer {vine.colliderRoot.GetChild(i).gameObject.layer}, {Mathf.Asin(Mathf.Abs(along.y)) * Mathf.Rad2Deg:0} degrees steep there, {ends})" });
                    break;
                }
            }
        }
        return found;
    }
}
