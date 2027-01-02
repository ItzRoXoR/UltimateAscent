using System.Collections.Generic;
using System.Diagnostics;
using UnityEngine;

namespace UltimateAscent.Features;

/// <summary>
/// A snake after a scout it cannot crawl straight at (up a tree, on a vine, on a ledge): it looks for a way there over
/// everything it can lie on (the ground, rock, trunks, branches, the game's vines), across gaps shorter than itself, and
/// follows it. Before, it crawled to the spot right beneath them and stayed on it, its body winding up into a point. With
/// no way there it slithers round beneath them. Its hunt over while it is up there, it lets go and drops.
/// The search is an A* over places half a metre apart on those surfaces, a twentieth of a frame (1-3 ms) for all the
/// snakes together, on the host only and only while a snake is held up.
/// </summary>
internal sealed partial class Snake
{
    /// <summary>For the tests: the ways off (the crawl straight at the scout of before); the ways taken, the most places a search looked at, the longest the searches took in a frame, how the last one went.</summary>
    internal static bool FindsWays = true;
    internal static int WaysTaken;
    internal static int MostLookedAt;
    internal static double MostMilliseconds;
    internal string LastSearch = "";
    internal bool OnRoute => route != null;

    /// <summary>For the tests: whether the memory was cleaned up (the game's, at any time) in the frame the searches took longest.</summary>
    internal static bool MostHadCleanup;
    /// <summary>For the tests: what the searches did in that frame; the same for the very first search (its code is made ready in it), and the longest a way found took to be laid out.</summary>
    internal static string MostWhile = "";
    internal static double MostInFirst;
    internal static double MostToLay;
    private static int searchesBegun;

    /// <summary>The searches' time in a frame: a twentieth of it, so that they take no longer where the game runs slower.</summary>
    private static double SearchMilliseconds => Mathf.Clamp(Time.unscaledDeltaTime * 1000f * 0.05f, 1f, 3f);
    /// <summary>Held up: no further than this for that long, or no nearer to a scout who stays about where they are for this long.</summary>
    private const float HeldUpWithin = 0.6f;
    private const float HeldUpSeconds = 0.8f;
    private const float NoNearerSeconds = 3f;
    /// <summary>This near to right beneath (or over) the scout it looks for a way at once.</summary>
    private const float Beneath = 0.6f;
    /// <summary>The scout this far from where they were: looked for anew.</summary>
    private const float MovedOn = 2f;
    /// <summary>It lies still this long while it looks for a way, then slithers round meanwhile.</summary>
    private const float LooksStill = 1.5f;
    /// <summary>A way that does not lead all the way is taken only if it ends at least this much nearer.</summary>
    private const float WorthIt = 1.5f;
    private const float JoinSeconds = 4f;
    /// <summary>It reaches across a gap this much of its length wide (from a branch to the next, from a trunk to a crown that stands free of it).</summary>
    private const float ReachesAcross = 0.85f;

    private Route route;
    /// <summary>One search for all the snakes, one after the other: whose it is now.</summary>
    private static WaySearch searcher;
    private static Snake searchOf;
    private bool searching;
    private float searchingSince;
    private static double searchCost;
    /// <summary>When it last went on: a snake that stopped in the middle of it (every scout far off) loses its turn.</summary>
    private static float searchedAt;
    private const float TurnLapses = 1f;
    /// <summary>How far along its route the way being looked for goes on from (-1: from where it lies).</summary>
    private float junction = -1f;
    private float routeAt;
    private bool joined;
    private float joinUntil;
    private Vector3 routeFrom;
    private float sway = 1f;

    private bool pursuing;
    private Vector3 soughtFor;
    private Vector3 stillAt;
    private float stillSince;
    private float nearestYet;
    private float nearerSince;
    private float nextSearch;
    private float nextStraight;
    private bool comesBack;
    private int failed;
    /// <summary>No way found: it keeps off beneath them; at the end of a way that went only part of the way: it waits there.</summary>
    private bool waiting;
    private bool stays;

    /// <summary>On a vine (nothing under it but the vine), and on a trunk or a vine rather than rock, as its route took it.</summary>
    private bool onVine;
    private bool offRock;

    /// <summary>A way along the surfaces: its points, which way the surface faces at each and what it is, and how far along each is.</summary>
    private sealed class Route
    {
        internal readonly List<Vector3> At = new List<Vector3>();
        internal readonly List<Vector3> Up = new List<Vector3>();
        internal readonly List<Collider> On = new List<Collider>();
        internal readonly List<float> Along = new List<float>();
        internal bool Whole;
        internal float Length => Along[Along.Count - 1];

        internal void Add(Vector3 at, Vector3 up, Collider on)
        {
            Along.Add(At.Count == 0 ? 0f : Along[At.Count - 1] + Vector3.Distance(At[At.Count - 1], at));
            At.Add(at);
            Up.Add(up);
            On.Add(on);
        }

        /// <summary>The first point this far along or further.</summary>
        internal int After(float along)
        {
            int i = 1;
            while (i < Along.Count - 1 && Along[i] < along)
            {
                i++;
            }
            return i;
        }

        internal void CutTo(int count)
        {
            At.RemoveRange(count, At.Count - count);
            Up.RemoveRange(count, Up.Count - count);
            On.RemoveRange(count, On.Count - count);
            Along.RemoveRange(count, Along.Count - count);
        }
    }

    /// <summary>It strikes from ground, a branch's top or a ledge, and from the upper side of a vine; not from a cliff or a trunk.</summary>
    private static bool StrikesFrom(Vector3 up, bool vine) => up.y >= Snakes.SteepNormal || (vine && up.y >= 0.2f);

    /// <summary>On its way to them it strikes only with nothing between (a branch, the rock it comes round): the way leads on to where that is so.</summary>
    private bool InTheOpen() => route == null || !Physics.Linecast(head + wallNormal * 0.1f, target.Center, HelperFunctions.terrainMapMask, QueryTriggerInteraction.Ignore);

    /// <summary>How far the scout counts as being for its giving them up: on a way round, from where it set off (the way may lead further off before it leads to them).</summary>
    private float LedAway(float away) => route != null ? Vector3.Distance(routeFrom, target.Center) : away;

    /// <summary>After its scout: straight at them while it gets on, else along a way it finds.</summary>
    private void Pursue(float away)
    {
        Vector3 to = target.Center;
        float speed = Snakes.ChaseSpeed(IsTree);
        if (!FindsWays)
        {
            Crawl(to, speed);
            return;
        }
        float now = Now;
        if (searching && searchOf != this)
        {
            // Its turn went to another snake meanwhile.
            searching = false;
            junction = -1f;
        }
        if (!pursuing || (to - soughtFor).sqrMagnitude > MovedOn * MovedOn)
        {
            GoesForThemThere(to, now);
        }
        if (route != null && now >= nextStraight)
        {
            nextStraight = now + 0.4f;
            if (!onWall && !onVine && StraightTo(to))
            {
                LeaveRoute();
            }
        }
        if (route != null)
        {
            if (searching && Search())
            {
                if (searcher.Found)
                {
                    route.CutTo(route.After(junction) + 1);
                    Append(route, searcher);
                }
                junction = -1f;
            }
            FollowRoute(speed);
            return;
        }

        if ((head - stillAt).sqrMagnitude > HeldUpWithin * HeldUpWithin)
        {
            stillAt = head;
            stillSince = now;
        }
        if (away < nearestYet - 0.3f)
        {
            nearestYet = away;
            nearerSince = now;
        }
        // On a trunk or a vine with no way to follow: it holds on while it looks for one.
        bool holdsOn = onVine || (onWall && offRock);
        bool beneath = !onWall && Flat(head, to) < Beneath && away > Snakes.LungeFrom;
        bool heldUp = beneath || holdsOn || waiting || stays || now - stillSince > HeldUpSeconds || now - nearerSince > NoNearerSeconds;
        if (heldUp && !searching && now >= nextSearch && MaySearch() && StandsOn(out Vector3 at, out Vector3 up, out Collider on))
        {
            StartSearch(at, up, on);
        }
        if (searching && Search())
        {
            if (searcher.Found)
            {
                route = new Route();
                Append(route, searcher);
                routeFrom = head;
                routeAt = 0f;
                joined = false;
                joinUntil = now + JoinSeconds;
                waiting = stays = false;
                WaysTaken++;
                FollowRoute(speed);
                return;
            }
            failed++;
            nextSearch = now + Mathf.Min(4f * failed, 16f);
            waiting = true;
            if (holdsOn && !stays)
            {
                // Nothing to go on to from there: down.
                LetGoOfAll();
                return;
            }
        }
        if (holdsOn || stays || (searching && failed == 0 && now - searchingSince < LooksStill))
        {
            Vector3 flat = Vector3.ProjectOnPlane(to - head, Vector3.up);
            if (flat.sqrMagnitude > 0.25f)
            {
                facing = Vector3.Slerp(facing, flat.normalized, Time.deltaTime * 3f).normalized;
            }
            return;
        }
        if (waiting && !onWall && now >= nextStraight)
        {
            nextStraight = now + 0.4f;
            waiting = !StraightTo(to);
        }
        if ((waiting || searching || beneath) && !onWall && Flat(head, to) <= Snakes.CircleRadius + 1f)
        {
            // No way to them (yet): round beneath them, never on the spot; back up to them where that leads it off down a slope.
            if (!comesBack && away > nearestYet + 2f)
            {
                comesBack = true;
                circleSide = -circleSide;
            }
            else if (away < nearestYet + 0.7f || Flat(head, to) < 1.5f)
            {
                comesBack = false;
            }
            if (!comesBack)
            {
                Circle();
                return;
            }
            Crawl(to, Snakes.CircleSpeed);
            return;
        }
        Crawl(to, speed);
    }

    /// <summary>It goes for its scout, or they moved on: straight at them (again); on its way to them already, that way goes on to where they are now.</summary>
    private void GoesForThemThere(Vector3 to, float now)
    {
        if (!pursuing)
        {
            pursuing = true;
            stillAt = head;
            stillSince = now;
        }
        if (route != null && joined && !MaySearch())
        {
            // (Another snake is looking: on along its way until it is its turn.)
            return;
        }
        soughtFor = to;
        nearestYet = float.MaxValue;
        nearerSince = now;
        waiting = stays = false;
        failed = 0;
        nextSearch = now;
        searching = false;
        if (route == null)
        {
            return;
        }
        if (!joined)
        {
            LeaveRoute();
            return;
        }
        int from = route.After(routeAt + 2f);
        StartSearch(route.At[from], route.Up[from], route.On[from]);
        junction = route.Along[from];
    }

    private void StartSearch(Vector3 at, Vector3 up, Collider on)
    {
        searcher ??= new WaySearch();
        searchOf = this;
        searchCost = 0.0;
        searchesBegun++;
        searcher.Begin(at, up, on, target.Center, radius, length * ReachesAcross);
        searching = true;
        searchingSince = Now;
        searchedAt = Time.time;
        junction = -1f;
    }

    private bool MaySearch() => searchOf == null || searchOf == this || !searchOf.searching || Time.time - searchedAt > TurnLapses;

    private static int searchFrame = -1;
    private static double searchedThisFrame;
    private static readonly Stopwatch clock = new Stopwatch();

    /// <summary>The search goes on for its share of the frame; true once it is done.</summary>
    private bool Search()
    {
        if (searchFrame != Time.frameCount)
        {
            searchFrame = Time.frameCount;
            searchedThisFrame = 0.0;
        }
        searchedAt = Time.time;
        int cleanups = System.GC.CollectionCount(0);
        double most = SearchMilliseconds;
        int steps = 0, longestStep = 0, places = searcher.Places, placesThen = 0;
        double spent = 0.0, longest = 0.0;
        clock.Restart();
        while (!searcher.Finished && searchedThisFrame + spent < most)
        {
            searcher.Step();
            steps++;
            double by = clock.Elapsed.TotalMilliseconds;
            if (by - spent > longest)
            {
                longest = by - spent;
                longestStep = steps;
                placesThen = searcher.Places;
            }
            spent = by;
        }
        searchedThisFrame += spent;
        searchCost += spent;
        if (searchesBegun == 1)
        {
            MostInFirst = System.Math.Max(MostInFirst, searchedThisFrame);
        }
        else if (searchedThisFrame > MostMilliseconds)
        {
            MostMilliseconds = searchedThisFrame;
            MostHadCleanup = System.GC.CollectionCount(0) != cleanups;
            MostWhile = $"search {searchesBegun}, {steps} steps of {most:0.0} ms allowed, places {places} to {searcher.Places}; the longest step the {longestStep}., {longest:0.00} ms, at {placesThen} places";
        }
        if (!searcher.Finished)
        {
            return false;
        }
        searching = false;
        MostLookedAt = Mathf.Max(MostLookedAt, searcher.Looked);
        LastSearch = $"{(searcher.Whole ? "a way" : searcher.Found ? "part of the way" : "no way")}, {searcher.Looked} places in {Now - searchingSince:0.0} s ({searchCost:0} ms of work)";
        return true;
    }

    /// <summary>The way found, its corners eased, on from the end of a route.</summary>
    private void Append(Route to, WaySearch found)
    {
        clock.Restart();
        List<(Vector3 at, Vector3 up, Collider on)> points = found.Points();
        for (int pass = 0; pass < 2; pass++)
        {
            for (int i = 1; i < points.Count - 1; i++)
            {
                Vector3 eased = (points[i - 1].at + points[i].at * 2f + points[i + 1].at) * 0.25f;
                Vector3 outward = points[i].up;
                if (Snakes.Meets(eased + outward * 0.3f, -outward, out RaycastHit under, 0.6f + radius, true) && Vector3.Dot(under.normal, outward) > 0.5f)
                {
                    points[i] = (under.point + under.normal * radius, under.normal, under.collider);
                }
            }
        }
        foreach ((Vector3 at, Vector3 up, Collider on) in points)
        {
            if (to.At.Count == 0 || (to.At[to.At.Count - 1] - at).sqrMagnitude > 1e-4f)
            {
                to.Add(at, up, on);
            }
        }
        if (to.At.Count == 1)
        {
            to.Add(to.At[0] + facing * 0.01f, to.Up[0], to.On[0]);
        }
        to.Whole = found.Whole;
        MostToLay = WaysTaken > 0 ? System.Math.Max(MostToLay, clock.Elapsed.TotalMilliseconds) : 0.0;
    }

    /// <summary>On along its route: at its chasing speed on the flat, its climbing speed where it is steep, winding to either side as it goes.</summary>
    private void FollowRoute(float speed)
    {
        float now = Now;
        if (!joined)
        {
            // It slithered on while it looked: back to the way first.
            int nearest = 0;
            for (int i = 1; i < route.At.Count; i++)
            {
                if ((route.At[i] - head).sqrMagnitude < (route.At[nearest] - head).sqrMagnitude)
                {
                    nearest = i;
                }
            }
            if ((route.At[nearest] - head).sqrMagnitude > 0.16f)
            {
                if (now > joinUntil)
                {
                    LeaveRoute();
                    waiting = true;
                    nextSearch = now;
                    return;
                }
                Crawl(route.At[0], speed);
                return;
            }
            joined = true;
            routeAt = route.Along[nearest];
        }
        int next = route.After(routeAt);
        Collider on = route.On[next];
        if (on == null)
        {
            // What it led along is gone (a bridge that broke).
            LetGoOfAll();
            return;
        }
        float between = Mathf.InverseLerp(route.Along[next - 1], route.Along[next], routeAt);
        Vector3 up = Vector3.Slerp(route.Up[next - 1], route.Up[next], between).normalized;
        Vector3 at = Vector3.Lerp(route.At[next - 1], route.At[next], between);
        Vector3 dir = (route.At[next] - route.At[next - 1]).normalized;
        bool vine = Snakes.IsVine(on);
        bool across = route.Along[next] - route.Along[next - 1] > 0.9f;
        bool steep = across || !StrikesFrom(up, vine);
        float pace = steep ? Mathf.Min(speed, WallSpeed) : speed;
        wave += Time.deltaTime * pace * SerpentPace * WavesPerLength / length * Mathf.PI * 2f;
        // As wide as its S-curves on the ground (half that where it is steep), less where the branch or the vine is narrower.
        float wide = length / WavesPerLength / (Mathf.PI * 2f) * 0.72f * (steep ? 0.5f : 1f) * sway;
        Vector3 aside = Vector3.Cross(up, dir).normalized * (Mathf.Sin(wave) * wide);
        RaycastHit under = default;
        bool held = !across && Snakes.Meets(at + aside + up * 0.3f, -up, out under, 0.6f + radius, true) && Vector3.Dot(under.normal, up) > 0.3f;
        held = held && !Snakes.IntoRock(at, under.point + under.normal * radius) && !NewMobs.ByCampfire(under.point + under.normal * radius);
        Vector3 want = held ? under.point + under.normal * radius : at;
        sway = Mathf.MoveTowards(sway, held ? 1f : 0f, Time.deltaTime * (held ? 1f : 8f));
        head = Vector3.MoveTowards(head, want, pace * 2f * Time.deltaTime);
        if ((head - want).sqrMagnitude < 0.04f)
        {
            routeAt = Mathf.Min(routeAt + pace * Time.deltaTime, junction >= 0f ? junction : route.Length);
        }
        Vector3 flat = Vector3.ProjectOnPlane(dir, Vector3.up);
        if (flat.sqrMagnitude > 0.04f)
        {
            facing = Vector3.Slerp(facing, flat.normalized, Time.deltaTime * 8f).normalized;
        }
        wallNormal = up;
        onWall = steep;
        onVine = vine;
        offRock = !Climbable(on);
        clinging = true;
        fallSpeed = 0f;
        wallStuck = 0f;
        if (routeAt >= route.Length - 0.01f && !searching)
        {
            // There (or as near as there is a way).
            stays = !route.Whole;
            nextSearch = now + (route.Whole ? 0.5f : 6f);
            LeaveRoute();
        }
    }

    /// <summary>Off its route, where it is: on the ground (or a branch) again, or holding on to what it is on.</summary>
    private void LeaveRoute()
    {
        route = null;
        searching = false;
        junction = -1f;
        clinging = onWall || onVine;
    }

    /// <summary>Lets go of a trunk or a vine: it drops to what is below (on rock it holds on, as it does there).</summary>
    private void LetGoOfAll()
    {
        onVine = false;
        LeaveRoute();
        if (offRock)
        {
            LetGo();
        }
        offRock = false;
    }

    /// <summary>At the end of each turn: after nobody any more, its route is over (on a vine it stays to strike, then drops).</summary>
    private void EndPursuit()
    {
        if (state == State.Chasing || !pursuing)
        {
            return;
        }
        if (state == State.Rearing && onVine)
        {
            LeaveRoute();
            return;
        }
        pursuing = false;
        LetGoOfAll();
    }

    /// <summary>What it lies on or holds on to now, to look for a way from; false in the air.</summary>
    private bool StandsOn(out Vector3 at, out Vector3 up, out Collider on)
    {
        at = head;
        up = onWall || onVine ? wallNormal : Vector3.up;
        on = null;
        if (!Snakes.Meets(head + up * 0.3f, -up, out RaycastHit under, 0.6f + radius, true))
        {
            return false;
        }
        at = under.point + under.normal * radius;
        up = under.normal;
        on = under.collider;
        return true;
    }

    /// <summary>Up a tree, with somewhere lower down to go (not while it keeps off a scout up there): off its edge, and down.</summary>
    private bool DropsAfter(Vector3 towards) => state != State.Resting && (state != State.Chasing || (!waiting && head.y - towards.y >= ClimbFor)) && UpSomething();

    /// <summary>On a tree (or anything else that is not the map's ground or rock), where it does not stay.</summary>
    private bool UpSomething()
    {
        return Physics.Raycast(head + Vector3.up * 0.3f, Vector3.down, out RaycastHit under, 0.3f + radius + 0.5f, HelperFunctions.terrainMapMask)
            && !Climbable(under.collider) && !Foreign(under.collider);
    }

    /// <summary>A plain crawl over the ground from here to the scout, about level: no ledge, no gap, no campfire, nothing in the way.</summary>
    private bool StraightTo(Vector3 to)
    {
        float far = Flat(head, to);
        if (Mathf.Abs(to.y - head.y) > 2.2f || far > 15f)
        {
            return false;
        }
        Vector3 at = head;
        int steps = Mathf.Max(1, Mathf.CeilToInt(far / 0.4f));
        for (int i = 1; i <= steps; i++)
        {
            Vector3 over = Vector3.Lerp(head, to, i / (float)steps);
            over.y = at.y + 0.6f;
            if (!Physics.Raycast(over, Vector3.down, out RaycastHit ground, 1.4f, HelperFunctions.terrainMapMask) || ground.normal.y < Snakes.SteepNormal || Foreign(ground.collider) || NewMobs.ToCampfire(head, ground.point)
                || ground.point.y + radius - at.y > StepUp || Physics.Linecast(at + Vector3.up * 0.1f, ground.point + Vector3.up * (radius + 0.1f), HelperFunctions.terrainMapMask))
            {
                return false;
            }
            at = ground.point + Vector3.up * radius;
        }
        return to.y - at.y < Snakes.LungeFrom - 0.2f && to.y - at.y > -0.5f;
    }

    /// <summary>
    /// The shortest way for a snake over the surfaces round it to somewhere it can strike the scout from, or, with none, to
    /// the nearest place to them where it can lie. Looked for from the scout back to the snake: a branch, a trunk or a vine
    /// leads down to it, while from the snake the whole jungle floor lies open.
    /// </summary>
    private sealed class WaySearch
    {
        /// <summary>Places are this far apart.</summary>
        private const float Pace = 0.5f;
        private const float Cell = 0.45f;
        private const int Most = 16000;
        /// <summary>It looks no further than this from the scout.</summary>
        private const float Reach = 30f;
        /// <summary>It can strike from this near (a little less than where it rears up); with nowhere to strike from, the places it could lie this near the scout are tried.</summary>
        private const float Near = Snakes.LungeFrom - 0.3f;
        private const float Round = 4.5f;
        /// <summary>This near to the snake, on the same side of things: there.</summary>
        private const float There = 0.65f;
        /// <summary>A metre on a steep face, and on the underside of something, counts as this many on the flat.</summary>
        private const float Steep = 2f;
        private const float Hanging = 4f;
        private const float Across = 4f;

        private struct Place
        {
            internal Vector3 At, Up;
            internal Collider On;
            internal int From;
            internal float Cost;
            internal bool Done;
        }

        /// <summary>The looks round the scout for somewhere to strike from: straight down, and all round at each of these slants.</summary>
        private static readonly Vector3[] Looks = MakeLooks();

        private static Vector3[] MakeLooks()
        {
            List<Vector3> looks = new List<Vector3> { Vector3.down, Vector3.up };
            foreach (float slant in new[] { 65f, 45f, 25f, 5f, -25f, -45f, -70f })
            {
                for (int turn = 0; turn < 360; turn += 45)
                {
                    looks.Add(Quaternion.Euler(slant, turn + slant, 0f) * Vector3.forward);
                }
            }
            return looks.ToArray();
        }

        /// <summary>The looks across a gap: along the axes and between them.</summary>
        private static readonly Vector3[] Gaps =
        {
            Vector3.down, Vector3.up, Vector3.forward, Vector3.back, Vector3.left, Vector3.right,
            new Vector3(1f, 1f, 1f).normalized, new Vector3(1f, 1f, -1f).normalized, new Vector3(-1f, 1f, 1f).normalized, new Vector3(-1f, 1f, -1f).normalized,
            new Vector3(1f, -1f, 1f).normalized, new Vector3(1f, -1f, -1f).normalized, new Vector3(-1f, -1f, 1f).normalized, new Vector3(-1f, -1f, -1f).normalized,
        };

        // (Room for the longest search at once: grown on the way, they cost a pause.)
        private readonly List<Place> places = new List<Place>(Most * 2);
        private readonly Dictionary<(int, int, int, int), int> known = new Dictionary<(int, int, int, int), int>(Most * 2);
        private readonly List<(float rank, int place)> open = new List<(float, int)>(Most * 2);
        /// <summary>Where there are vines near: the only places their rays are cast from.</summary>
        private const float VineCell = 4f;
        private readonly HashSet<(int, int, int)> vines = new HashSet<(int, int, int)>();
        private readonly HashSet<(int, int, int)> vineCells = new HashSet<(int, int, int)>();
        private readonly Collider[] vineParts = new Collider[1024];
        private Vector3 scout;
        private Vector3 snake;
        private Vector3 snakeUp;
        private Collider snakeOn;
        private float radius;
        private float gap;
        /// <summary>Looking across gaps from the places found so far: the next of them, and up to which.</summary>
        private int acrossFrom;
        private int acrossTo;
        private bool partWay;
        private int last;
        /// <summary>The start of a search, a little each step: the vines near the scout (found, gone through), then the looks round them.</summary>
        private int vinesFound;
        private int vinesSeen;
        private int looksDone;

        internal int Looked { get; private set; }
        internal int Places => places.Count;
        /// <summary>It looks at this many places at most (more for the tests only).</summary>
        internal int Limit = Most;
        internal bool Finished { get; private set; }
        /// <summary>There is a way; and it leads to where it can strike the scout from.</summary>
        internal bool Found { get; private set; }
        internal bool Whole => Found && !partWay;
        /// <summary>From the snake to the scout.</summary>
        internal float Far { get; private set; }

        internal void Begin(Vector3 from, Vector3 up, Collider on, Vector3 to, float thick, float across)
        {
            places.Clear();
            known.Clear();
            open.Clear();
            scout = to;
            snake = from;
            snakeUp = up;
            snakeOn = on;
            radius = thick;
            gap = across;
            acrossFrom = acrossTo = 0;
            Looked = 0;
            Finished = Found = partWay = false;
            Far = Vector3.Distance(from, to);
            vinesFound = -1;
            vinesSeen = looksDone = 0;
        }

        private static (int, int, int) VineKey(Vector3 at) => (Mathf.FloorToInt(at.x / VineCell), Mathf.FloorToInt(at.y / VineCell), Mathf.FloorToInt(at.z / VineCell));

        private bool VinesBy(Vector3 at) => vines.Count > 0 && vines.Contains(VineKey(at));

        private void FindVines()
        {
            if (vinesFound < 0)
            {
                vines.Clear();
                vineCells.Clear();
                vinesFound = Physics.OverlapSphereNonAlloc(scout, Reach, vineParts, 1 << Snakes.VineLayer, QueryTriggerInteraction.Collide);
                return;
            }
            for (int until = Mathf.Min(vinesSeen + 32, vinesFound); vinesSeen < until; vinesSeen++)
            {
                Collider part = vineParts[vinesSeen];
                if (part == null)
                {
                    // (Gone since: a vine that was taken down.)
                    continue;
                }
                (int x, int y, int z) = VineKey(part.bounds.center);
                if (vineCells.Contains((x, y, z)) || !Snakes.IsVine(part))
                {
                    continue;
                }
                vineCells.Add((x, y, z));
                for (int near = 0; near < 27; near++)
                {
                    vines.Add((x + near % 3 - 1, y + near / 3 % 3 - 1, z + near / 9 - 1));
                }
            }
        }

        /// <summary>One look round the scout for the places the search starts from.</summary>
        private void LookRound(Vector3 look)
        {
            if (!Snakes.Meets(scout, look, out RaycastHit hit, partWay ? Round : Near, true))
            {
                return;
            }
            if (StrikesFrom(hit.normal, Snakes.IsVine(hit.collider)))
            {
                StartFrom(hit);
            }
            else if (Snakes.Meets(hit.point + look * 0.05f + Vector3.up, Vector3.down, out RaycastHit top, 1.3f, true) && StrikesFrom(top.normal, Snakes.IsVine(top.collider)))
            {
                // Its side or underside seen: on top of it (the vine they hang from).
                StartFrom(top);
            }
        }

        private void StartFrom(RaycastHit on)
        {
            Vector3 at = on.point + on.normal * radius;
            float off = Vector3.Distance(at, scout);
            if (Foreign(on.collider) || (partWay ? off > Far - WorthIt : off > Near || Physics.Linecast(at + on.normal * 0.1f, scout, HelperFunctions.terrainMapMask, QueryTriggerInteraction.Ignore)))
            {
                return;
            }
            Open(new Place { At = at, Up = on.normal, On = on.collider, From = -1, Cost = partWay ? off * 2f : 0f });
        }

        /// <summary>How much the distance left to the snake weighs: the more, the straighter it looks towards it (and the less sure the way found is the shortest).</summary>
        internal float Weight = 1.3f;

        private float Guess(Vector3 at) => Vector3.Distance(at, snake) * Weight;

        /// <summary>A place: its cell, and whether it is on top of something, on its side or under it.</summary>
        private static (int, int, int, int) Key(Vector3 at, Vector3 up) =>
            (Mathf.RoundToInt(at.x / Cell), Mathf.RoundToInt(at.y / Cell), Mathf.RoundToInt(at.z / Cell), up.y >= Snakes.SteepNormal ? 1 : up.y >= -0.3f ? 0 : -1);

        /// <summary>From a place across a gap to whatever is near there (nothing more hangs together with the places found).</summary>
        private void LookAcross(int index)
        {
            Place here = places[index];
            bool vinesBy = VinesBy(here.At);
            foreach (Vector3 look in Gaps)
            {
                if (Vector3.Dot(look, here.Up) < 0.1f || !Snakes.Meets(here.At, look, out RaycastHit hit, gap, vinesBy) || Foreign(hit.collider))
                {
                    continue;
                }
                Vector3 at = hit.point + hit.normal * radius;
                if (!known.ContainsKey(Key(at, hit.normal)) && (at - scout).sqrMagnitude < Reach * Reach)
                {
                    Open(new Place { At = at, Up = hit.normal, On = hit.collider, From = index, Cost = here.Cost + hit.distance * Across });
                }
            }
        }

        internal void Step()
        {
            if (vinesFound < 0 || vinesSeen < vinesFound)
            {
                FindVines();
                return;
            }
            if (looksDone < Looks.Length)
            {
                LookRound(Looks[looksDone++]);
                return;
            }
            if (acrossFrom < acrossTo)
            {
                LookAcross(acrossFrom++);
                return;
            }
            int next = -1;
            while (open.Count > 0 && next < 0)
            {
                int place = Pop();
                next = places[place].Done ? -1 : place;
            }
            if (next < 0 && acrossTo < places.Count && Looked < Limit)
            {
                acrossTo = places.Count;
                return;
            }
            if (next < 0 && !partWay && Looked < Limit)
            {
                // Nowhere to strike from that leads to it: as near as it can lie.
                partWay = true;
                looksDone = 0;
                return;
            }
            if (next < 0 || Looked >= Limit)
            {
                Finished = true;
                return;
            }
            Looked++;
            Place here = places[next];
            here.Done = true;
            places[next] = here;
            if ((here.At - snake).sqrMagnitude < There * There && Vector3.Dot(here.Up, snakeUp) > 0.3f)
            {
                last = next;
                Found = Finished = true;
                return;
            }
            if ((here.At - snake).sqrMagnitude < gap * gap && !Physics.Linecast(here.At + here.Up * 0.05f, snake + snakeUp * 0.05f, HelperFunctions.terrainMapMask, QueryTriggerInteraction.Ignore))
            {
                // Near enough for the snake to reach across to there, nothing between: what it lies on does not always hang
                // together with the rest (a step, a crack between two rocks). Dearer than a way along the surfaces.
                Open(new Place { At = snake, Up = snakeUp, On = snakeOn, From = next, Cost = here.Cost + Vector3.Distance(here.At, snake) * Across });
            }
            bool vinesBy = VinesBy(here.At);
            Vector3 ahead = Vector3.ProjectOnPlane(Mathf.Abs(here.Up.y) > 0.9f ? Vector3.forward : Vector3.up, here.Up).normalized;
            for (int turn = 0; turn < 8; turn++)
            {
                Vector3 dir = Quaternion.AngleAxis(turn * 45f, here.Up) * ahead;
                if (known.ContainsKey(Key(here.At + dir * Pace, here.Up)))
                {
                    continue;
                }
                Vector3 at = here.At, up = here.Up;
                if (Snakes.StepOnSurface(ref at, ref up, dir, Pace, radius, out Collider on, vinesBy) && !Foreign(on) && (at - scout).sqrMagnitude < Reach * Reach && !Snakes.IntoRock(here.At, at))
                {
                    float dear = up.y < -0.3f ? Hanging : StrikesFrom(up, Snakes.IsVine(on)) ? 1f : Steep;
                    Open(new Place { At = at, Up = up, On = on, From = next, Cost = here.Cost + Vector3.Distance(here.At, at) * dear });
                }
            }
        }

        private void Open(Place place)
        {
            if (NewMobs.ToCampfire(snake, place.At))
            {
                // Nearer to a campfire than snakes go.
                return;
            }
            (int, int, int, int) key = Key(place.At, place.Up);
            if (known.TryGetValue(key, out int there))
            {
                if (!places[there].Done && places[there].Cost > place.Cost)
                {
                    places[there] = place;
                    Push(place.Cost + Guess(place.At), there);
                }
                return;
            }
            known[key] = places.Count;
            Push(place.Cost + Guess(place.At), places.Count);
            places.Add(place);
        }

        /// <summary>The way found, from where the snake lay.</summary>
        internal List<(Vector3 at, Vector3 up, Collider on)> Points()
        {
            List<(Vector3, Vector3, Collider)> points = new List<(Vector3, Vector3, Collider)> { (snake, snakeUp, snakeOn) };
            for (int at = last; at >= 0; at = places[at].From)
            {
                points.Add((places[at].At, places[at].Up, places[at].On));
            }
            return points;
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
}
