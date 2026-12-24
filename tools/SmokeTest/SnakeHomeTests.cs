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

/// <summary>A tree snake's way home (snakehome, 17), and ground snakes left to wander (snakeunder, 17).</summary>
internal sealed partial class Runner
{
    /// <summary>To the Tropics, and its snakes out.</summary>
    private static IEnumerator ToTheSnakes()
    {
        if (Singleton<MapHandler>.Instance.currentSegment < (int)Segment.Tropics)
        {
            MapHandler.JumpToSegment(Segment.Tropics);
            yield return new WaitForSeconds(8f);
        }
        for (float until = Time.time + 10f; Time.time < until && (Piecemeal.Busy || Snakes.All.Count == 0);)
        {
            yield return null;
        }
    }

    /// <summary>Ground right beneath a tree snake's way, where the way is highest above it (3-12 m).</summary>
    private static Vector3? BeneathWay(Snake snake, out float highest)
    {
        highest = 3f;
        Vector3? beneath = null;
        foreach (Vector3 point in snake.way)
        {
            RaycastHit under = Goat.Surfaces(point + Vector3.down * 0.3f, 20f).FirstOrDefault(g => Snake.Climbable(g.collider));
            if (under.collider != null && under.normal.y >= Snakes.SteepNormal && point.y - under.point.y > highest && point.y - under.point.y < 12f && !NewMobs.UnderTheMap(under.point))
            {
                highest = point.y - under.point.y;
                beneath = under.point;
            }
        }
        return beneath;
    }

    /// <summary>
    /// A tree snake on the ground, its hunt over: from near the foot of its tree, and from right beneath its way where that
    /// is high above the ground, it crawls to the foot and climbs home, never put there and never winding up into a point.
    /// </summary>
    private IEnumerator SnakeHomeCheck()
    {
        Character local = Local;
        yield return ToTheSnakes();
        // The longest way that can be gone (1 m/s) well within the two minutes after which a snake nobody sees is put back.
        // One with ground right beneath its way first, so that both starts are tried.
        Snake snake = Snakes.All.Where(s => s != null && s.IsTree && s.way != null && s.WayLength >= 5f && s.WayLength <= 45f)
            .OrderBy(s => BeneathWay(s, out _).HasValue ? 0 : 1).ThenByDescending(s => s.WayLength).FirstOrDefault();
        if (Map.CurrentPlace != Place.Tropics || snake == null)
        {
            Info("the check of a tree snake's way home is skipped", $"no tree snake with a way of 5-45 m ({Map.CurrentPlace}); the ways: {string.Join(", ", Snakes.All.Where(s => s != null && s.IsTree).Select(s => $"{s.WayLength:0}"))} m");
            yield break;
        }
        List<(string from, Vector3 at, Vector3[] way)> starts = new List<(string, Vector3, Vector3[])>();
        Vector3[] ownWay = snake.way, ownOut = snake.wayFacesOut;
        float[] ownAt = snake.wayAt;
        Vector3? byFoot = StandNear(snake.way[0], 2.5f, 5f) ?? StandNear(snake.way[0], 2f, 6f, firm: false);
        if (byFoot.HasValue)
        {
            starts.Add(("near the foot of its tree", byFoot.Value, null));
            // The foot of its way up over the ground it comes by, as up on a ledge: right under it the snake gets no nearer
            // by crawling, with nothing in its way.
            Vector3 ledge = byFoot.Value + Vector3.up * 4f;
            starts.Add(("below the foot of its way, 4 m up over open ground", StandNear(byFoot.Value, 2f, 4f, firm: false) ?? byFoot.Value,
                new[] { ledge }.Concat(ownWay.Where((p, i) => p.y > ledge.y || i == ownWay.Length - 1)).ToArray()));
        }
        Vector3? beneath = BeneathWay(snake, out float highest);
        if (beneath.HasValue)
        {
            starts.Add(($"right beneath its way, {highest:0.0} m under it", beneath.Value, null));
        }
        else
        {
            Info("a tree snake's way home from right beneath its way is not checked", "no ground 3-12 m under any way of 5-45 m");
        }
        Protect(true);
        Action undo = CalmForMeasuring();
        A17_BeeAmbush.HeldOff = true;
        List<Snake> snakes = Snakes.All.Where(s => s != null).ToList();
        foreach (Snake other in snakes)
        {
            other.Ignore();
        }
        try
        {
            if (starts.Count == 0)
            {
                Info("the check of a tree snake's way home is skipped", "no ground by its tree");
            }
            foreach ((string from, Vector3 at, Vector3[] way) in starts)
            {
                snake.way = way ?? ownWay;
                snake.wayFacesOut = way != null ? null : ownOut;
                snake.wayAt = ownAt;
                if (way != null)
                {
                    snake.wayAt = new float[way.Length];
                    for (int i = 1; i < way.Length; i++)
                    {
                        snake.wayAt[i] = snake.wayAt[i - 1] + Vector3.Distance(way[i - 1], way[i]);
                    }
                }
                float stuck = 0f;
                Vector3 stuckAt = Vector3.zero;
                Vector3 watch = StandNear(at, 5f, 12f, firm: false) ?? at + Vector3.forward * 3f;
                local.photonView.RPC("WarpPlayerRPC", RpcTarget.All, watch + Vector3.up * 1.2f, false);
                yield return new WaitForSeconds(1.5f);
                snake.PlaceAt(at + Vector3.up * snake.radius, snake.way[0]);
                snake.onWay = snake.toFoot = false;
                snake.state = snake.lastState = Snake.State.Returning;
                float start = Time.time, home = -1f, jump = 0f, smallest = float.MaxValue, bunched = 0f, nextTrace = 0f;
                snake.returningSince = start;
                Vector3 was = snake.Head;
                List<string> trace = new List<string>();
                while (Time.time - start < 110f && home < 0f)
                {
                    yield return null;
                    float since = Time.time - start;
                    // (Long frames left out: how far it gets in a frame is what tells a crawl from being put somewhere.)
                    if (Time.deltaTime < 0.1f)
                    {
                        jump = Mathf.Max(jump, Vector3.Distance(snake.Head, was));
                    }
                    was = snake.Head;
                    if (snake.stuckFor > stuck)
                    {
                        stuck = snake.stuckFor;
                        stuckAt = snake.Head;
                    }
                    if (snake.Doing == "Returning" && since > 1f)
                    {
                        float across = AcrossOf(snake);
                        smallest = Mathf.Min(smallest, across);
                        bunched += across < snake.Length * 0.25f ? Time.deltaTime : 0f;
                    }
                    if (since >= nextTrace)
                    {
                        nextTrace += 2f;
                        trace.Add($"{snake.Head:F1}{(snake.AlongWay >= 0f ? $" {snake.AlongWay:0} m up its way" : snake.toFoot ? " to the foot" : "")}{(snake.CrawlStop.Length > 0 ? $" [{snake.CrawlStop}]" : "")}");
                        snake.CrawlStop = "";
                    }
                    if (snake.Doing == "Sleeping")
                    {
                        home = since;
                    }
                }
                Check($"a tree snake goes home from {from.Split(',')[0]}, up its tree (17)", home >= 0f && jump < 1f && Vector3.Distance(snake.Head, snake.Home) < 0.3f,
                    $"from {from}, {Vector3.Distance(at, snake.Home):0.0} m from its spot, its way {snake.WayLength:0} m long: {(home >= 0f ? $"asleep there after {home:0} s" : $"not there in 110 s ({snake.Doing} at {snake.Head:F1}, its spot {snake.Home:F1})")}; never more than {jump:0.00} m in a frame; every 2 s: {string.Join("; ", trace)}");
                Info($"from {from.Split(',')[0]}, the longest it got no nearer by crawling", $"{stuck:0.0} s{(stuck > 0f ? $", at {stuckAt:F1}, {Goats.Flat(stuckAt, snake.way[0]):0.00} m beside and {snake.way[0].y - stuckAt.y:0.0} m under the foot of its way" : "")}");
                Check($"going home from {from.Split(',')[0]} it does not shrink into a point (17)", bunched < 0.2f,
                    $"its body at the least {smallest:0.00} m across (it is {snake.Length:0.0} m long), under a quarter of its length for {bunched:0.0} s");
            }
        }
        finally
        {
            foreach (Snake other in snakes.Where(s => s != null))
            {
                other.Unaware = false;
            }
            snake.way = ownWay;
            snake.wayFacesOut = ownOut;
            snake.wayAt = ownAt;
            snake.GoHomeNow();
            A17_BeeAmbush.HeldOff = false;
            undo();
            Protect(true);
        }
    }

    /// <summary>
    /// Five ground snakes with their spot by a tight crack in the rock (Level_139, by (-19, 357, 277)), left to wander: one
    /// there was put back at its spot again and again, taken for inside the rock while it crawled in the crack. Looked at
    /// each frame: how often the look from a little way out alone would say so, and how often it is so.
    /// </summary>
    private IEnumerator SnakeRockCheck()
    {
        Character local = Local;
        yield return ToTheSnakes();
        Vector3 about = new Vector3(-19f, 357f, 277f);
        List<Snake> five = Snakes.All.Where(s => s != null && !s.IsTree).OrderBy(s => Vector3.Distance(s.Home, about)).Take(5).ToList();
        List<RaycastHit> grounds = Goat.Surfaces(about + Vector3.up * 2f, 4f).Where(g => g.normal.y >= Snakes.SteepNormal && Snake.Climbable(g.collider)).ToList();
        if (Map.CurrentPlace != Place.Tropics || five.Count == 0 || grounds.Count == 0)
        {
            Info("the check of snakes by a tight crack is skipped", $"{five.Count} ground snakes, {grounds.Count} grounds by {about:F1} ({Map.CurrentPlace}; it is for Level_139)");
            yield break;
        }
        // Where a snake that had its spot there was put back 18 times in a row.
        Vector3 buried = new Vector3(13.8f, 345.4f, 295.4f);
        Info("over the spot where a snake was put back again and again (Level_139)", string.Join("; ", new[] { Vector3.zero, Vector3.right * 0.04f, Vector3.left * 0.04f, Vector3.forward * 0.04f, Vector3.back * 0.04f }
            .Select(off => string.Join(", ", Goat.Surfaces(buried + off + Vector3.up * 3f, 3.3f).Select(h => $"{h.collider.name} {h.point.y - buried.y:+0.00;-0.00} m")))));
        Collider crown = Goat.Surfaces(buried + Vector3.up * 3f, 3.3f).Select(h => h.collider).FirstOrDefault();
        string path = "";
        for (Transform part = crown != null ? crown.transform : null; part != null; part = part.parent)
        {
            path += (path.Length > 0 ? " < " : "") + part.name;
        }
        Info("what that spot is part of", $"{path}; rock to a snake {(crown != null ? Snake.Climbable(crown).ToString() : "-")}");
        Collider[] crowns = UnityEngine.Object.FindObjectsByType<Collider>(FindObjectsSortMode.None).Where(c => c.name.IndexOf("TreeCrown", StringComparison.OrdinalIgnoreCase) >= 0).ToArray();
        Check("no tree's crown is rock to a snake (17)", crowns.Length > 0 && !crowns.Any(Snake.Climbable), $"{crowns.Count(Snake.Climbable)} of {crowns.Length}");
        Vector3[] own = five.Select(s => s.Home).ToArray();
        Vector3 spot = grounds.OrderBy(g => Mathf.Abs(g.point.y - about.y)).First().point;
        Protect(true);
        Action undo = CalmForMeasuring();
        A17_BeeAmbush.HeldOff = true;
        try
        {
            Vector3 watch = StandNear(spot, 4f, 12f, firm: false) ?? spot + Vector3.forward * 3f;
            local.photonView.RPC("WarpPlayerRPC", RpcTarget.All, watch + Vector3.up * 1.2f, false);
            yield return new WaitForSeconds(1.5f);
            foreach (Snake snake in five)
            {
                snake.home = spot + Vector3.up * snake.radius;
                snake.PlaceAt(snake.home, snake.home + Vector3.forward);
                snake.WanderAlone();
            }
            yield return null;
            int steps = five.Sum(s => s.WallSteps), falls = five.Sum(s => s.WallFalls), traced = 0;
            string[] stood = five.Select(_ => "").ToArray();
            int[] putBacks = five.Select(s => s.PutBacks).ToArray();
            int atFirst = putBacks.Sum(), inCrack = 0;
            Vector3[] was = five.Select(s => s.Head).ToArray();
            float[] insideFor = new float[five.Count], crackFor = new float[five.Count];
            float longest = 0f, longestInCrack = 0f, jump = 0f, start = Time.time;
            while (Time.time - start < 150f)
            {
                yield return null;
                for (int i = 0; i < five.Count; i++)
                {
                    Snake snake = five[i];
                    Vector3 head = snake.Head, outward = snake.OnWall ? snake.WallNormal : Vector3.up;
                    if (snake.PutBacks == putBacks[i] && Time.deltaTime < 0.1f)
                    {
                        jump = Mathf.Max(jump, Vector3.Distance(head, was[i]));
                    }
                    putBacks[i] = snake.PutBacks;
                    was[i] = head;
                    bool outwardSays = NewMobs.SeenFromBelow(head + outward.normalized * Snake.HeadLift, Snake.Climbable) >= NewMobs.InsideLooks;
                    inCrack += outwardSays && crackFor[i] == 0f ? 1 : 0;
                    crackFor[i] = outwardSays ? crackFor[i] + Time.deltaTime : 0f;
                    string stands = $"{head:F2}{(snake.OnWall ? $" on rock facing {snake.WallNormal:F1}" : "")} on {OnWhat(snake)}";
                    if (NewMobs.InsideRock(head, outward) && insideFor[i] == 0f && ++traced <= 3)
                    {
                        Info($"snake {i} got inside a rock after {Time.time - start:0} s", $"from {stood[i]} to {stands}");
                    }
                    stood[i] = stands;
                    insideFor[i] = NewMobs.InsideRock(head, outward) ? insideFor[i] + Time.deltaTime : 0f;
                    longestInCrack = Mathf.Max(longestInCrack, crackFor[i]);
                    longest = Mathf.Max(longest, insideFor[i]);
                }
            }
            int sentHome = five.Sum(s => s.PutBacks) - atFirst;
            string result = $"five snakes for {Time.time - start:0} s by {spot:F1}: the look from a little way out alone would have said so {inCrack} times, for {longestInCrack:0.0} s at the longest; inside the rock for {longest:0.0} s at the longest; put back {sentHome} times; never more than {jump:0.00} m in a frame; {five.Sum(s => s.WallSteps) - steps} steps on the rock, {five.Sum(s => s.WallFalls) - falls} holds lost";
            // (Measured only: now and then one does get into the rock there, from one side of the crack to the other.)
            Info("snakes by a tight crack", result);
        }
        finally
        {
            for (int i = 0; i < five.Count; i++)
            {
                if (five[i] != null)
                {
                    five[i].home = own[i];
                    five[i].PlaceAt(own[i], own[i] + Vector3.forward);
                    five[i].Unaware = false;
                }
            }
            A17_BeeAmbush.HeldOff = false;
            undo();
            Protect(true);
        }
    }

    /// <summary>What a snake's head lies on.</summary>
    private static string OnWhat(Snake snake)
    {
        Vector3 outward = snake.OnWall ? snake.WallNormal : Vector3.up;
        return Physics.Raycast(snake.Head + outward * 0.02f, -outward, out RaycastHit on, 0.5f, HelperFunctions.terrainMapMask, QueryTriggerInteraction.Ignore) ? on.collider.name : "nothing";
    }

    /// <summary>What a spot lies on.</summary>
    private static string Lies(Vector3 spot) =>
        Physics.Raycast(spot + Vector3.up * 0.04f, Vector3.down, out RaycastHit on, 0.2f, HelperFunctions.terrainMapMask) ? on.collider.name : "nothing";

    /// <summary>Whether a mob's spot is buried: another surface less than a metre over it.</summary>
    private static bool BuriedSpot(Vector3 spot) =>
        Physics.Raycast(spot + Vector3.up * NewMobs.Buried, Vector3.down, out RaycastHit over, NewMobs.Buried + 0.05f, HelperFunctions.terrainMapMask) && over.point.y - spot.y > 0.06f;

    /// <summary>
    /// Ground snakes left to wander for 90 s by the scout, those nearest to where some were found under the map before
    /// (Level_139, by (-31, 514, 427)): how often one gets under it, and for each that does, the way it went there and what it saw above it.
    /// </summary>
    private IEnumerator SnakeUnderCheck()
    {
        Character local = Local;
        yield return ToTheSnakes();
        Vector3 spot = new Vector3(-31.5f, 514.2f, 427.5f);
        List<Snake> near = Snakes.All.Where(s => s != null && !s.IsTree).OrderBy(s => Vector3.Distance(s.Home, spot)).Take(8).ToList();
        if (Map.CurrentPlace != Place.Tropics || near.Count == 0)
        {
            Info("the check of wandering snakes is skipped", $"no ground snakes ({Map.CurrentPlace})");
            yield break;
        }
        // Where a chasing one was put back once (on this map): whether it really was under the ground or in a rock there.
        Vector3 chased = new Vector3(-85.3f, 213.1f, 140.5f);
        Info("where a chasing snake was put back once (Level_139)", $"{chased:F1}: under the map {NewMobs.UnderTheMap(chased, Vector3.up, terrainOnly: true, lift: Snake.HeadLift)}, {Looks(chased).sky} looks up see the sky, inside a rock {NewMobs.InsideRock(chased, Vector3.up)}; {SeenFromBelow(chased, Snake.HeadLift)}; "
            + $"down the line there: {string.Join(", ", Goat.Surfaces(chased + Vector3.up * 40f, 60f).Select(h => $"{h.collider.name} at {h.point.y:0.0}{(NewMobs.IsTerrain(h.collider) ? " (terrain)" : "")}"))}");
        Info("the snakes nearest to where some got under the map", string.Join("; ", near.Select((s, i) => $"{i}: {s.Home:F1}, {Vector3.Distance(s.Home, spot):0} m off{(NewMobs.UnderTheMap(s.Home) ? ", its spot UNDER the map" : "")}")));
        Protect(true);
        Action undo = CalmForMeasuring();
        A17_BeeAmbush.HeldOff = true;
        List<string>[] traces = near.Select(_ => new List<string>()).ToArray();
        int[] before = near.Select(s => s.PutBacks).ToArray();
        int lost = 0;
        string which = "";
        try
        {
            Vector3 watch = StandNear(near[0].Home, 4f, 12f, firm: false) ?? near[0].Home + Vector3.forward * 3f;
            local.photonView.RPC("WarpPlayerRPC", RpcTarget.All, watch + Vector3.up * 1.2f, false);
            yield return new WaitForSeconds(1.5f);
            foreach (Snake snake in near)
            {
                snake.PlaceAt(snake.Home, snake.Home + Vector3.forward);
                snake.WanderAlone();
            }
            float start = Time.time, nextTrace = 0f;
            while (Time.time - start < 90f)
            {
                yield return null;
                bool sample = Time.time - start >= nextTrace;
                nextTrace += sample ? 0.25f : 0f;
                for (int i = 0; i < near.Count; i++)
                {
                    Snake snake = near[i];
                    if (snake.PutBacks > before[i])
                    {
                        before[i] = snake.PutBacks;
                        lost++;
                        which += $"{i} after {Time.time - start:0} s; ";
                        if (lost <= 4)
                        {
                            Info($"snake {i} got under the map, its last 10 s", string.Join("; ", traces[i]));
                        }
                        traces[i].Clear();
                    }
                    if (sample)
                    {
                        Physics.Raycast(snake.Head + Vector3.up * 0.3f, Vector3.down, out RaycastHit on, 1.5f, HelperFunctions.terrainMapMask);
                        traces[i].Add($"{snake.Head:F1}{(snake.OnWall ? $" on rock (facing {snake.WallNormal.y:0.0} up)" : "")} on {(on.collider != null ? on.collider.name : "nothing")}{(snake.UpSomething() ? ", up on something" : "")}{(snake.CrawlStop.Length > 0 ? $" [{snake.CrawlStop}]" : "")}{SeenFromBelow(snake)}");
                        snake.CrawlStop = "";
                        if (traces[i].Count > 40)
                        {
                            traces[i].RemoveAt(0);
                        }
                    }
                }
            }
        }
        finally
        {
            foreach (Snake snake in near.Where(s => s != null))
            {
                snake.Unaware = false;
            }
            A17_BeeAmbush.HeldOff = false;
            undo();
            Protect(true);
        }
        // Between two pieces of the map (a rock and the cliff behind it) a crawling snake can slip in; what counts is that none stays there.
        yield return new WaitForSeconds(2.5f);
        Info("ground snakes left to wander: found under the map and put back", $"{near.Count} snakes for 90 s: {lost} times ({which.TrimEnd(' ', ';')})");
    }

    /// <summary>What of the map's own ground and walls a snake sees from below, looking up as the mod's check does (nothing in the open).</summary>
    private static string SeenFromBelow(Snake snake)
    {
        bool backfaces = Physics.queriesHitBackfaces;
        Physics.queriesHitBackfaces = true;
        try
        {
            List<string> seen = new List<string>();
            Vector3 from = snake.Head + (snake.OnWall ? snake.WallNormal : Vector3.up) * 0.3f;
            foreach (Vector3 look in NewMobs.SkyLooks)
            {
                if (Physics.Raycast(from, look, out RaycastHit hit, 400f, HelperFunctions.terrainMapMask, QueryTriggerInteraction.Ignore) && Vector3.Dot(hit.normal, look) > 0f && NewMobs.IsTerrain(hit.collider))
                {
                    seen.Add($"{hit.collider.name} {hit.distance:0.0} m");
                }
            }
            return seen.Count == 0 ? "" : $" (from below {seen.Count}: {string.Join(", ", seen.Take(3))})";
        }
        finally
        {
            Physics.queriesHitBackfaces = backfaces;
        }
    }
}
