using System.Collections.Generic;
using HarmonyLib;
using UnityEngine;

namespace UltimateAscent.Features;

/// <summary>
/// Ascent 17: the Scoutmaster walks round what is in his way. In the game he only ever walks straight at the scout, so with
/// a wall, a wreck or a rock he cannot climb between them he pushed against it for as long as the scout stood still. Held
/// up (hardly moved for 1.3 s, or no nearer for 3 s), he now looks for a path over the ground round him, with steps he can
/// jump up, walls he can climb, drops he can take and room for his body, and follows it to the scout, or to the foot of a
/// way up he has picked.
/// The search is an A* over places 1 m apart, about a millisecond of it a frame, on the host only and only while he is
/// held up.
/// </summary>
internal static partial class A17_ScoutmasterRoutes
{
    private const float HeldUpSeconds = 1.3f;
    private const float HeldUpWithin = 1f;
    private const float NoNearerSeconds = 3f;

    private const float Cell = 1f;
    /// <summary>From one place to the next: up at most this (a jump), down at most that.</summary>
    private const float StepUp = 1.05f;
    private const float DropDown = 5f;
    /// <summary>A wall to climb is at most this high, its top at most this many places on; a metre up it counts as this much walked, taking it as that much.</summary>
    private const float WallUp = 7f;
    private const int WallPlaces = 2;
    private const float WallCost = 1.5f;
    private const float WallExtra = 3f;
    /// <summary>The steepest ground to stand on: the game's 50°.</summary>
    private const float Standable = 0.64f;
    /// <summary>His body: this wide round, free from 0.55 m over the ground to 2.25 m.</summary>
    private const float BodyRadius = 0.35f;
    private const float BodyLow = 0.9f;
    private const float BodyHigh = 1.9f;

    private const int MostPlaces = 2500;
    private const double MillisecondsAFrame = 1.0;
    /// <summary>Straight stretches keep this much room round him (the places themselves need less): he is quick, and wide with his arms out.</summary>
    private const float Roomy = 0.65f;

    /// <summary>A path that does not lead all the way is taken only if it ends at least this much nearer.</summary>
    private const float WorthIt = 1.5f;
    /// <summary>At a path's point, this near across; no nearer to it for that long: snagged, another path round that spot.</summary>
    private const float AtPoint = 0.9f;
    /// <summary>Past a point (sprinting he cannot stop at it), at most this far from it: on to the next.</summary>
    private const float PastPoint = 2.2f;
    private const float SnagSeconds = 2.2f;
    private const float SnagKept = 30f;
    private const float SnagRadius = 0.9f;

    /// <summary>For the tests: his paths off (the straight walk of before), the paths he took, and the most places a search looked at.</summary>
    internal static bool FindsPaths = true;
    internal static int Paths;
    internal static int MostLookedAt;
    internal static double MostMilliseconds;
    private static readonly System.Diagnostics.Stopwatch searching = new System.Diagnostics.Stopwatch();

    private sealed class Walk
    {
        internal Vector3 Goal;
        internal PathSearch Search;
        internal List<Vector3> Points;
        internal Vector3 From;
        internal int At;
        internal float Best;
        internal float BetterAt;
        /// <summary>His nearest to the goal so far, and when.</summary>
        internal float Near = float.MaxValue;
        internal float NearerAt;
        internal float NextSearch;
        internal float NextStraight;
        internal int Failed;
        internal readonly List<(Vector3 at, float until)> Snags = new List<(Vector3, float)>();

        internal void Over()
        {
            Points = null;
            Search = null;
            Near = float.MaxValue;
            NearerAt = Time.time;
        }
    }

    /// <summary>Room for his body standing here, and ground he may stand on.</summary>
    private static bool Stands(RaycastHit ground, float radius = BodyRadius) => ground.normal.y >= Standable
        && !(ground.collider.TryGetComponent(out CollisionModifier modifier) && !modifier.standable)
        && !Physics.CheckCapsule(ground.point + Vector3.up * BodyLow, ground.point + Vector3.up * BodyHigh, radius, HelperFunctions.terrainMapMask, QueryTriggerInteraction.Ignore);

    private static Vector3 Ground(Character who)
    {
        return Physics.Raycast(who.Center, Vector3.down, out RaycastHit ground, 6f, HelperFunctions.terrainMapMask, QueryTriggerInteraction.Ignore) ? ground.point : who.Center + Vector3.down * 2f;
    }

    /// <summary>The shortest walk from one spot to another over places 1 m apart (or to the place nearest it).</summary>
    private sealed class PathSearch
    {
        private struct Place
        {
            internal Vector3 At;
            internal int From;
            internal float Cost;
            internal bool Done;
            internal int X, Z;
        }

        private readonly List<Place> places = new List<Place>(512);
        private readonly Dictionary<(int, int, int), int> known = new Dictionary<(int, int, int), int>(512);
        private readonly List<(float rank, int place)> open = new List<(float, int)>(256);
        private readonly Vector3 origin;
        private readonly Vector3 goal;
        private readonly List<(Vector3 at, float until)> snags;
        private readonly CharacterClimbing climbs;
        private readonly int most;
        private int nearest;
        private int looked;
        internal int Looked => looked;

        internal bool Finished { get; private set; }
        /// <summary>The path leads to within his grab of the goal.</summary>
        internal bool Whole { get; private set; }
        /// <summary>From its start, and from its end, to the goal.</summary>
        internal float Far { get; }
        internal float Left { get; private set; }

        internal PathSearch(Character him, Vector3 from, Vector3 to, List<(Vector3 at, float until)> avoid, int most = MostPlaces)
        {
            this.most = most;
            climbs = him.refs.climbing;
            origin = from;
            goal = to;
            snags = avoid;
            Far = Left = Vector3.Distance(from, to);
            places.Add(new Place { At = from, From = -1 });
            known[(0, 0, 0)] = 0;
            Push(Guess(from), 0);
        }

        private float Guess(Vector3 at) => 1.2f * (HelperFunctions.FlatDistance(at, goal) + Mathf.Abs(at.y - goal.y) * 0.5f);

        internal void Step(int count)
        {
            while (count-- > 0 && !Finished)
            {
                int next = -1;
                while (open.Count > 0 && next < 0)
                {
                    int place = Pop();
                    next = places[place].Done ? -1 : place;
                }
                if (next < 0 || looked >= most)
                {
                    Finished = true;
                    break;
                }
                looked++;
                Place here = places[next];
                here.Done = true;
                places[next] = here;
                float left = Vector3.Distance(here.At, goal);
                if (left < Left)
                {
                    Left = left;
                    nearest = next;
                }
                float up = goal.y - here.At.y;
                if (HelperFunctions.FlatDistance(here.At, goal) < 1.3f && up < 1.9f && up > -2f)
                {
                    nearest = next;
                    Whole = true;
                    Finished = true;
                    break;
                }
                Round(next, here);
            }
            MostLookedAt = Mathf.Max(MostLookedAt, looked);
        }

        private void Round(int index, Place here)
        {
            for (int dx = -1; dx <= 1; dx++)
            {
                for (int dz = -1; dz <= 1; dz++)
                {
                    if (dx == 0 && dz == 0)
                    {
                        continue;
                    }
                    // A walk there; with none, up the wall that way.
                    if (!Walks(index, here, here.X + dx, here.Z + dz))
                    {
                        for (int on = 1; on <= WallPlaces && !Climbs(index, here, here.X + dx * on, here.Z + dz * on); on++)
                        {
                        }
                    }
                }
            }
        }

        private bool Walks(int index, Place here, int x, int z)
        {
            int solid = HelperFunctions.terrainMapMask;
            Vector3 over = new Vector3(origin.x + x * Cell, here.At.y + 1.7f, origin.z + z * Cell);
            if (!Physics.Raycast(over, Vector3.down, out RaycastHit ground, 1.7f + DropDown, solid, QueryTriggerInteraction.Ignore) || ground.point.y - here.At.y > StepUp)
            {
                return false;
            }
            if (!Open(x, z, ground, out bool done))
            {
                return done;
            }
            if (!Free(here.At, ground.point))
            {
                return false;
            }
            float rise = ground.point.y - here.At.y;
            Reach(index, x, z, ground.point, here.Cost + Vector3.Distance(here.At, ground.point) + (rise > 0.5f ? 1f : rise < -1.5f ? 1.5f : 0f)
                + (Physics.CheckSphere(ground.point + Vector3.up * 1.2f, 0.95f, solid, QueryTriggerInteraction.Ignore) ? 1.5f : 0f));
            return true;
        }

        /// <summary>Up a wall before him: one he can hold all the way up, not leaning out over him, with room to stand on its top.</summary>
        private bool Climbs(int index, Place here, int x, int z)
        {
            int solid = HelperFunctions.terrainMapMask;
            Vector3 over = new Vector3(origin.x + x * Cell, here.At.y + WallUp + 1f, origin.z + z * Cell);
            if (!Physics.Raycast(over, Vector3.down, out RaycastHit top, WallUp, solid, QueryTriggerInteraction.Ignore))
            {
                return false;
            }
            float rise = top.point.y - here.At.y;
            if (rise <= StepUp || rise > WallUp || !Open(x, z, top, out _) || Physics.Raycast(here.At + Vector3.up, Vector3.up, rise + 1.25f, solid, QueryTriggerInteraction.Ignore))
            {
                return false;
            }
            Vector3 way = Vector3.ProjectOnPlane(top.point - here.At, Vector3.up);
            float before = 0f;
            float near = float.MaxValue;
            for (float high = Mathf.Min(1.2f, rise - 0.3f); high < rise - 0.1f; high += 0.5f)
            {
                if (!Physics.Raycast(here.At + Vector3.up * high, way.normalized, out RaycastHit wall, way.magnitude + 0.5f, solid, QueryTriggerInteraction.Ignore)
                    || wall.distance < before - 0.4f || !climbs.AcceptableGrabAngle(wall.normal, wall.collider)
                    || (wall.collider.TryGetComponent(out ClimbModifierSurface surface) && surface.onlySlideDown))
                {
                    return false;
                }
                before = wall.distance;
                near = Mathf.Min(near, wall.distance);
            }
            // His way up along it, nothing leaning out over him (an edge of the top, a wing).
            Vector3 foot = here.At + way.normalized * Mathf.Max(0f, near - 0.5f);
            if (Physics.SphereCast(foot + Vector3.up, 0.25f, Vector3.up, out _, rise + 0.75f, solid, QueryTriggerInteraction.Ignore)
                || Physics.Linecast(here.At + Vector3.up, foot + Vector3.up, solid, QueryTriggerInteraction.Ignore))
            {
                return false;
            }
            if (!Free(new Vector3(here.At.x, top.point.y, here.At.z), top.point))
            {
                return false;
            }
            Reach(index, x, z, top.point, here.Cost + way.magnitude + rise * WallCost + WallExtra);
            return true;
        }

        private (int, int, int) Key(int x, int z, float y) => (x, z, Mathf.RoundToInt((y - origin.y) / 1.5f));

        /// <summary>A place he may go to and that is not done with yet (<paramref name="done"/>: it is).</summary>
        private bool Open(int x, int z, RaycastHit ground, out bool done)
        {
            done = false;
            if (known.TryGetValue(Key(x, z, ground.point.y), out int there))
            {
                done = places[there].Done;
                return !done;
            }
            return Stands(ground) && !Snagged(ground.point);
        }

        /// <summary>Room for him between two places, at chest height over the higher one. (The line too: a ball that starts in touch with a wall, as he may at his start, goes through it.)</summary>
        private static bool Free(Vector3 from, Vector3 to)
        {
            float high = Mathf.Max(from.y, to.y) + 1.25f;
            from.y = to.y = high;
            Vector3 way = to - from;
            return !Physics.SphereCast(from, BodyRadius, way.normalized, out _, way.magnitude, HelperFunctions.terrainMapMask, QueryTriggerInteraction.Ignore)
                && !Physics.Linecast(from, to, HelperFunctions.terrainMapMask, QueryTriggerInteraction.Ignore);
        }

        private void Reach(int from, int x, int z, Vector3 at, float cost)
        {
            (int, int, int) key = Key(x, z, at.y);
            if (known.TryGetValue(key, out int there))
            {
                if (cost < places[there].Cost)
                {
                    Place better = places[there];
                    better.Cost = cost;
                    better.From = from;
                    places[there] = better;
                    Push(cost + Guess(better.At), there);
                }
                return;
            }
            known[key] = places.Count;
            Push(cost + Guess(at), places.Count);
            places.Add(new Place { At = at, From = from, Cost = cost, X = x, Z = z });
        }

        private bool Snagged(Vector3 at)
        {
            foreach ((Vector3 snag, float _) in snags)
            {
                if (Vector3.Distance(snag, at) < SnagRadius)
                {
                    return true;
                }
            }
            return false;
        }

        /// <summary>The path's points, the ones he can walk straight past left out.</summary>
        internal List<Vector3> Points()
        {
            List<Vector3> all = new List<Vector3>();
            for (int at = nearest; at >= 0; at = places[at].From)
            {
                all.Add(places[at].At);
            }
            all.Reverse();
            List<Vector3> kept = new List<Vector3>();
            for (int i = 0; i < all.Count - 1;)
            {
                int next = Mathf.Min(all.Count - 1, i + 5);
                while (next > i + 1 && !Straight(all[i], all[next]))
                {
                    next--;
                }
                kept.Add(all[next]);
                i = next;
            }
            return kept;
        }

        // A binary heap, the least rank first.
        private void Push(float rank, int place)
        {
            open.Add((rank, place));
            for (int i = open.Count - 1; i > 0;)
            {
                int up = (i - 1) / 2;
                if (open[up].rank <= open[i].rank)
                {
                    break;
                }
                (open[up], open[i]) = (open[i], open[up]);
                i = up;
            }
        }

        private int Pop()
        {
            int top = open[0].place;
            int last = open.Count - 1;
            open[0] = open[last];
            open.RemoveAt(last);
            for (int i = 0; ;)
            {
                int low = 2 * i + 1;
                if (low >= open.Count)
                {
                    break;
                }
                if (low + 1 < open.Count && open[low + 1].rank < open[low].rank)
                {
                    low++;
                }
                if (open[i].rank <= open[low].rank)
                {
                    break;
                }
                (open[low], open[i]) = (open[i], open[low]);
                i = low;
            }
            return top;
        }
    }

    /// <summary>A plain walk from one spot on the ground straight to another: no step, no gap, nothing in the way.</summary>
    private static bool Straight(Vector3 from, Vector3 to)
    {
        int steps = Mathf.CeilToInt(HelperFunctions.FlatDistance(from, to) / 0.7f);
        Vector3 at = from;
        for (int i = 1; i <= steps; i++)
        {
            Vector3 next = Vector3.Lerp(from, to, i / (float)steps);
            next.y = at.y + 1.2f;
            if (!Physics.Raycast(next, Vector3.down, out RaycastHit ground, 2.2f, HelperFunctions.terrainMapMask, QueryTriggerInteraction.Ignore)
                || Mathf.Abs(ground.point.y - at.y) > 0.6f || !Stands(ground, Roomy))
            {
                return false;
            }
            at = ground.point;
        }
        return Mathf.Abs(at.y - to.y) < 1.2f;
    }

    /// <summary>
    /// With his arm out the game pulls his hand toward the scout every physics step, however far they are. Walking away
    /// from them (the first stretch round a wall, or to a rope behind him) that pull held him on the spot: on a way of his
    /// it waits until they are near enough to grab.
    /// </summary>
    [HarmonyPatch(typeof(Scoutmaster), nameof(Scoutmaster.FixedUpdate))]
    private static class NoPullOnTheWay
    {
        private static bool Prefix(Scoutmaster __instance)
        {
            return !On || !FindsPaths || __instance.currentTarget == null || __instance.character == null || !pursuits.TryGetValue(__instance, out Pursuit pursuit)
                || (pursuit.Walk.Points == null && pursuit.Route == null)
                || Vector3.Distance(__instance.character.Center, __instance.currentTarget.Center) < GrabRange + 1f;
        }
    }

    /// <summary>For the tests: the point of his path he is walking to (far off: none).</summary>
    internal static Vector3 Heading(Scoutmaster scoutmaster) =>
        pursuits.TryGetValue(scoutmaster, out Pursuit pursuit) && pursuit.Walk.Points != null && pursuit.Walk.At < pursuit.Walk.Points.Count ? pursuit.Walk.Points[pursuit.Walk.At] : Vector3.one * 9999f;

    /// <summary>For the tests: whether there is any way over the ground for him from one spot to another at all, looked for far and wide.</summary>
    internal static string AnyWay(Character him, Vector3 from, Vector3 to)
    {
        PathSearch search = new PathSearch(him, from, to, new List<(Vector3, float)>(), 30000);
        while (!search.Finished)
        {
            search.Step(1000);
        }
        return $"{(search.Whole ? "a way" : $"none, {search.Left:0.0} m off at the nearest")} ({search.Looked} places)";
    }

    /// <summary>Where he is walking to now: the scout, or the foot of the way up he goes to; none while he is on it.</summary>
    private static bool WalksTo(Scoutmaster scoutmaster, Character him, Character target, Pursuit pursuit, out Vector3 goal)
    {
        goal = default;
        if (him.data.grabbedPlayer != null || him.data.isRopeClimbing || him.data.isVineClimbing)
        {
            return false;
        }
        Route route = pursuit.Route;
        if (route != null)
        {
            goal = route.Way == Way.Climb ? route.Stand : route.Way == Way.HighGround || route.Way == Way.Jump ? route.Start : GroundUnder(route.Start);
            return route.Leg == Leg.ToIt && HelperFunctions.FlatDistance(him.Center, goal) > 1.5f;
        }
        goal = Ground(target);
        float off = Vector3.Distance(him.Center, target.Center);
        // (Unseen by the scout and near, the game has him stand and watch.)
        return off > GrabRange && (off > 5f || scoutmaster.targetHasSeenMeCounter > 1f);
    }

    /// <summary>On a path round what is in his way: takes him along it this frame; false if there is none (he goes straight).</summary>
    private static bool WalksRound(Scoutmaster scoutmaster, Character him, Character target, Pursuit pursuit)
    {
        Walk walk = pursuit.Walk;
        float now = Time.time;
        if (!FindsPaths || !WalksTo(scoutmaster, him, target, pursuit, out Vector3 goal))
        {
            if (walk.Points != null || walk.Search != null)
            {
                walk.Over();
            }
            pursuit.StillSince = now;
            return false;
        }
        if (Vector3.Distance(goal, walk.Goal) > 2f)
        {
            // They moved on: the path so far is kept until there is a new one.
            walk.Goal = goal;
            walk.Near = float.MaxValue;
            walk.NearerAt = now;
            walk.Failed = 0;
            walk.Search = null;
            walk.NextSearch = walk.Points != null ? now : Mathf.Min(walk.NextSearch, now + 1f);
            if (walk.Points != null)
            {
                walk.Search = new PathSearch(him, Ground(him), goal, walk.Snags);
            }
        }
        float off = Vector3.Distance(him.Center, goal);
        if (off < walk.Near - Progress)
        {
            walk.Near = off;
            walk.NearerAt = now;
        }
        if (Vector3.Distance(him.Center, pursuit.StillAt) > HeldUpWithin)
        {
            pursuit.StillAt = him.Center;
            pursuit.StillSince = now;
        }

        if (walk.Search != null)
        {
            searching.Restart();
            do
            {
                walk.Search.Step(2);
            }
            while (!walk.Search.Finished && searching.Elapsed.TotalMilliseconds < MillisecondsAFrame);
            MostMilliseconds = System.Math.Max(MostMilliseconds, searching.Elapsed.TotalMilliseconds);
            if (walk.Search.Finished)
            {
                PathSearch done = walk.Search;
                walk.Search = null;
                if (done.Whole || done.Left < done.Far - WorthIt)
                {
                    walk.Points = done.Points();
                    walk.From = Ground(him);
                    walk.At = 0;
                    walk.Best = float.MaxValue;
                    walk.BetterAt = now;
                    walk.NextStraight = now + 1f;
                    Paths++;
                    Note($"walks round what is in his way, {walk.Points.Count} turn(s){(done.Whole ? "" : $", to {done.Left:0.0} m off it")}");
                }
                else
                {
                    walk.Points = null;
                    walk.Failed++;
                    walk.NextSearch = now + Mathf.Min(6f * walk.Failed, 24f);
                    Note($"finds no path round what is in his way ({done.Left:0.0} m off at the nearest, {off:0.0} m from here)");
                }
            }
        }
        else if (walk.Points == null && now >= walk.NextSearch
            && (now - pursuit.StillSince > HeldUpSeconds || (now - walk.NearerAt > NoNearerSeconds && !him.data.isClimbing)))
        {
            walk.Snags.RemoveAll(s => s.until < now);
            walk.Search = new PathSearch(him, Ground(him), goal, walk.Snags);
        }
        return walk.Points != null && Follow(scoutmaster, him, pursuit);
    }

    private static bool Follow(Scoutmaster scoutmaster, Character him, Pursuit pursuit)
    {
        Walk walk = pursuit.Walk;
        float now = Time.time;
        Vector3 feet = Ground(him);
        bool At(int index)
        {
            Vector3 there = walk.Points[index];
            Vector3 to = Vector3.ProjectOnPlane(there - him.Center, Vector3.up);
            Vector3 along = Vector3.ProjectOnPlane(there - (index > 0 ? walk.Points[index - 1] : walk.From), Vector3.up);
            return Mathf.Abs(feet.y - there.y) < 1.2f && (to.magnitude < AtPoint || (to.magnitude < PastPoint && Vector3.Dot(to, along) < 0f));
        }
        while (walk.At < walk.Points.Count && At(walk.At))
        {
            walk.At++;
            walk.Best = float.MaxValue;
            walk.BetterAt = now;
        }
        bool clear = false;
        if (now >= walk.NextStraight)
        {
            walk.NextStraight = now + 0.5f;
            clear = him.data.isGrounded && HelperFunctions.FlatDistance(feet, walk.Goal) < 15f && Straight(feet, walk.Goal);
        }
        if (walk.At >= walk.Points.Count || clear)
        {
            walk.Over();
            pursuit.StillSince = now;
            return false;
        }
        Vector3 point = walk.Points[walk.At];
        float left = Vector3.Distance(feet, point);
        if (left < walk.Best - 0.4f)
        {
            walk.Best = left;
            walk.BetterAt = now;
        }
        if (now - walk.BetterAt > SnagSeconds)
        {
            Vector3 ahead = Vector3.ProjectOnPlane(point - feet, Vector3.up).normalized;
            walk.Snags.Add((feet + ahead * Mathf.Min(Cell, left), now + SnagKept));
            if (point.y - feet.y > StepUp)
            {
                // (Up a wall: that one not again.)
                walk.Snags.Add((point, now + SnagKept));
            }
            Note($"is snagged on his path at {him.Center:F1}, on the way to {point:F1}{(him.data.isClimbing ? ", climbing" : "")}");
            walk.Over();
            walk.Failed++;
            walk.NextSearch = walk.Failed > 4 ? now + 6f : now;
            // (Held up as he is: the next search starts at once.)
            pursuit.StillSince = now - HeldUpSeconds;
            return false;
        }
        if (him.data.isClimbing)
        {
            if (point.y + 1f > him.Center.y)
            {
                scoutmaster.ClimbTowards(point + Vector3.up * 2f, 1f);
            }
            else
            {
                him.refs.climbing.StopClimbing();
            }
            return true;
        }
        float across = HelperFunctions.FlatDistance(him.Center, point);
        scoutmaster.LookAt(new Vector3(point.x, him.Head.y, point.z));
        him.input.movementInput = new Vector2(0f, 1f);
        him.input.sprintIsPressed = across > 2.5f;
        him.data.currentStamina = 1f;
        float rise = point.y - feet.y;
        if (rise > StepUp + 0.2f)
        {
            // Up the wall before him.
            him.refs.climbing.TryToStartWallClimb(forceAttempt: true, Vector3.ProjectOnPlane(point - him.Center, Vector3.up).normalized, botGrab: true, 1.4f);
        }
        else if (rise > 0.4f && across < 1.7f)
        {
            JumpUp(him, pursuit);
        }
        return true;
    }
}
