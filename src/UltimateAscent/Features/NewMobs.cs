using System.Collections;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using UltimateAscent.Core;
using UnityEngine;
using Zorro.Core;

namespace UltimateAscent.Features;

/// <summary>
/// The mod's new creatures: the beach's crabs (<see cref="Crabs"/>), the Tropics' snakes (<see cref="Snakes"/>) and the
/// Alps' mountain goats (<see cref="Goats"/>). With the config's "New Mobs" on (the host's) they live in regular runs on
/// every ascent; custom runs have a switch for each among the Custom Run screen's threats, in its biome's group (on
/// any ascent the screen picks). Below ascent 17 (with its rule off, and in custom runs without a picked ascent, where
/// the ascents' rules are off) all they do to a scout is half
/// as strong: half the injury, poison and knockback, knocked down or paralysed half as long; and snakes chase a third
/// slower. Seven in ten of the crabs live on the climb itself (see <see cref="Place"/>) and of the goats on the mountain
/// (see Goats.Places), eight in ten of the ground snakes on it (see Snakes.GroundSpots), the rest on the way to it. All of
/// them keep away from the campfires (see <see cref="AwayFromCampfires"/>).
/// </summary>
internal static class NewMobs
{
    /// <summary>Their switches among the Custom Run screen's threats (see <see cref="CustomRunThreats"/>).</summary>
    internal static RunSettings.SETTINGTYPE CrabsThreat => CustomRunThreats.Threats[0].setting;
    internal static RunSettings.SETTINGTYPE SnakesThreat => CustomRunThreats.Threats[1].setting;
    internal static RunSettings.SETTINGTYPE GoatsThreat => CustomRunThreats.Threats[2].setting;

    /// <summary>The config's switch lets them live in this climb: a regular run on any ascent, unless the host switched them off.</summary>
    internal static bool On => NewItems.RegularRun && HostOptions.NewMobsOn;

    /// <summary>This one lives in this climb: in a regular run with the config's switch on; in a custom run with its threat on.</summary>
    internal static bool Allowed(RunSettings.SETTINGTYPE threat)
    {
        if (!Plugin.Ready || !Rules.InRun)
        {
            return false;
        }
        return RunSettings.IsCustomRun ? RunSettings.GetValue(threat) == 1 : HostOptions.NewMobsOn;
    }

    /// <summary>In full from ascent 17 (hazards are more dangerous), weaker below it.</summary>
    private static bool Full => Rules.Enabled(Lvl.Hazards);

    /// <summary>How hard they hit: in full from ascent 17, half below it.</summary>
    internal static float Strength => Full ? 1f : 0.5f;

    /// <summary>How fast snakes chase: in full from ascent 17, two thirds below it.</summary>
    internal static float SnakeChase => Full ? 1f : 2f / 3f;

    /// <summary>
    /// Of the crabs and the goats this share lives on the climb itself (the beach's wall up to its campfire, the Alps'
    /// mountain), the rest on the way to it; the snakes have their own (see Snakes.MountainShare).
    /// </summary>
    internal const float ClimbShare = 0.7f;

    /// <summary>How many of so many live on the climb itself.</summary>
    internal static int OnClimb(int count) => Mathf.RoundToInt(count * ClimbShare);

    /// <summary>In a block that True Final Ascent's Builder made larger, at most this many times as many live (the user's; each costs a little of the frame rate).</summary>
    internal const float MostTimes = 2f;

    /// <summary>
    /// How many more than the so many of a regular map live in this part of it: as many times more as TFA's Builder made it
    /// larger, up to twice as many in all; none anywhere else, nor in a block it made smaller.
    /// </summary>
    internal static int More(int count, Transform part) => Mathf.RoundToInt(count * (Mathf.Clamp(Compat.Tfa.BlockSize(part), 1f, MostTimes) - 1f));

    /// <summary>
    /// How many of so many, and of those more there (see <see cref="More"/>), live on the climb itself: this share of them;
    /// where TFA only made the climb higher, this share of the so many and all those more, as its foot is no larger.
    /// </summary>
    internal static int OnClimb(int count, int more, Transform part, float share = ClimbShare) =>
        Compat.Tfa.MadeHigher(part) ? Mathf.RoundToInt(count * share) + more : Mathf.RoundToInt((count + more) * share);

    /// <summary>
    /// They keep at least this far from every campfire of the map, whether it burns or not (the user's): none of them lives
    /// nearer to one or goes nearer, about its business or after a scout, and a scout who is nearer is left alone.
    /// </summary>
    internal const float AwayFromCampfires = 40f;

    /// <summary>
    /// Going round a campfire they keep this much further off, so as not to be held up at the edge of those 40 m; nearer to
    /// that edge than this they lean outwards, by up to so many degrees (uphill, every step takes them nearer to a campfire
    /// above them: one going right along the edge would turn back and forth there).
    /// </summary>
    internal const float EdgeRoom = 1f;
    private const float EdgeLean = 45f;

    /// <summary>For the tests whose places lie by a campfire: off, the campfires are nothing to them (as before).</summary>
    internal static bool MindCampfires = true;

    private static readonly Vector3[] NoCampfires = new Vector3[0];
    private static Vector3[] campfires = NoCampfires;
    private static MapHandler campfiresOf;
    private static int campfiresOn;

    /// <summary>A part's creatures are about to be placed: the campfires are looked for again (True Final Ascent's Builder puts a climb's parts together anew).</summary>
    internal static void LookForCampfires() => campfiresOn = -1;

    /// <summary>The map's campfires: looked for once a map, and again whenever one comes or goes (with a part of the map switched on or off).</summary>
    private static Vector3[] Campfires()
    {
        if (!MindCampfires)
        {
            return NoCampfires;
        }
        MapHandler map = MapHandler.ExistsAndInitialized ? Singleton<MapHandler>.Instance : null;
        if (map != campfiresOf || Campfire.ALL_CAMPFIRES.Count != campfiresOn)
        {
            campfiresOf = map;
            campfiresOn = Campfire.ALL_CAMPFIRES.Count;
            campfires = Map.Campfires();
        }
        return campfires;
    }

    /// <summary>Nearer to a campfire than they go.</summary>
    internal static bool ByCampfire(Vector3 at)
    {
        foreach (Vector3 fire in Campfires())
        {
            if ((at - fire).sqrMagnitude < AwayFromCampfires * AwayFromCampfires)
            {
                return true;
            }
        }
        return false;
    }

    /// <summary>How far off the nearest campfire is.</summary>
    internal static float FromCampfire(Vector3 at) => FromCampfire(at, out _);

    /// <summary>The same, and which way leads straight away from it, on the level.</summary>
    internal static float FromCampfire(Vector3 at, out Vector3 away)
    {
        float nearest = float.MaxValue;
        away = Vector3.zero;
        foreach (Vector3 fire in Campfires())
        {
            float off = (at - fire).sqrMagnitude;
            if (off < nearest)
            {
                nearest = off;
                away = new Vector3(at.x - fire.x, 0f, at.z - fire.z);
            }
        }
        away = away.sqrMagnitude > 0.01f ? away.normalized : Vector3.forward;
        return Mathf.Sqrt(nearest);
    }

    /// <summary>
    /// Whether a step from one place to another takes one of them nearer to a campfire than they go (or than that and so much
    /// more). One that is nearer already (dropped, kicked or fallen there) may go further off only.
    /// </summary>
    internal static bool ToCampfire(Vector3 from, Vector3 to, float more = 0f)
    {
        float least = (AwayFromCampfires + more) * (AwayFromCampfires + more);
        foreach (Vector3 fire in Campfires())
        {
            float off = (to - fire).sqrMagnitude;
            if (off < least && off < (from - fire).sqrMagnitude)
            {
                return true;
            }
        }
        return false;
    }

    /// <summary>
    /// What to make for on the way to a place, so as to go round a campfire rather than stop short of it: the place itself
    /// where the straight way there keeps far enough from them all (or the place lies too near to one, where the way ends
    /// at the edge), else a point off to the side on which that way passes the fire, the further off the nearer to the edge
    /// it is now; for one that is too near to a campfire itself, the place where that leads off from it, else straight away
    /// from it.
    /// </summary>
    internal static Vector3 RoundCampfires(Vector3 from, Vector3 to)
    {
        foreach (Vector3 fire in Campfires())
        {
            // At this height their 40 m round it are a circle this wide.
            float up = from.y - fire.y;
            if (Mathf.Abs(up) >= AwayFromCampfires)
            {
                continue;
            }
            float wide = Mathf.Sqrt(AwayFromCampfires * AwayFromCampfires - up * up);
            Vector3 toFire = new Vector3(fire.x - from.x, 0f, fire.z - from.z);
            Vector3 way = new Vector3(to.x - from.x, 0f, to.z - from.z);
            float off = toFire.magnitude, length = way.magnitude;
            if (off < wide)
            {
                return length > 0.1f && Vector3.Angle(way, toFire) > 120f ? to : from - (off > 0.1f ? toFire / off : Vector3.forward) * (wide - off + EdgeRoom);
            }
            float there = Goats.Flat(to, fire);
            if (length < 0.01f || there < wide || Vector3.Distance(to, fire) < AwayFromCampfires)
            {
                continue;
            }
            // It goes round this far off: a little outside that circle, or only as far as the place itself is, if that is less.
            float keep = Mathf.Clamp(there, wide + 0.1f, wide + EdgeRoom), aside;
            if (off >= keep)
            {
                if ((toFire - way * Mathf.Clamp01(Vector3.Dot(toFire, way) / way.sqrMagnitude)).magnitude >= keep - 0.01f)
                {
                    continue;
                }
                aside = Mathf.Asin(keep / off) * Mathf.Rad2Deg;
            }
            else
            {
                aside = 90f + EdgeLean * (keep - off) / (keep - wide);
                if (Vector3.Angle(way, toFire) >= aside)
                {
                    continue;
                }
            }
            Vector3 beside = from + Quaternion.Euler(0f, aside * (Vector3.Cross(toFire, way).y >= 0f ? 1f : -1f), 0f) * (toFire / off) * length;
            return new Vector3(beside.x, to.y, beside.z);
        }
        return to;
    }

    /// <summary>
    /// Whether a spot is on the beach's climb itself: the map's terrain nearest to it (under it, or beside it within 10 m,
    /// as the cliff's face beside a rock on it) is a wall (the game's "Wall..." meshes: the segment's wall, its top at the
    /// campfire, the props laid on them), not the ground the way to it runs over ("Ground"). Anything else counts as what
    /// lies under it; false where neither is found. Only for the beach: in the Tropics and the Alps these names mislead
    /// (see <see cref="MountainBetween"/>).
    /// </summary>
    internal static bool OnTheClimb(Vector3 spot)
    {
        // The nearest of the map's terrain: below the spot, or beside it (a rock on a cliff has the cliff's face beside
        // it, the ground far below).
        float nearest = float.PositiveInfinity;
        int nearestKind = -1;
        RaycastHit[] hits = Physics.RaycastAll(spot + Vector3.up * 0.5f, Vector3.down, 80f, HelperFunctions.terrainMapMask);
        System.Array.Sort(hits, (a, b) => a.distance.CompareTo(b.distance));
        foreach (RaycastHit hit in hits)
        {
            int kind = TerrainKind(hit.collider);
            if (kind >= 0)
            {
                nearest = Mathf.Max(0f, hit.distance - 0.5f);
                nearestKind = kind;
                break;
            }
        }
        for (int turn = 0; turn < 8; turn++)
        {
            Vector3 side = Quaternion.Euler(0f, turn * 45f, 0f) * Vector3.forward;
            foreach (RaycastHit hit in Physics.RaycastAll(spot + Vector3.up * 0.5f, side, Mathf.Min(nearest, BesideReach), HelperFunctions.terrainMapMask))
            {
                int kind = TerrainKind(hit.collider);
                if (kind >= 0 && hit.distance < nearest)
                {
                    nearest = hit.distance;
                    nearestKind = kind;
                }
            }
        }
        return nearestKind == 1;
    }

    /// <summary>How far beside a spot the map's terrain is looked for (see <see cref="OnTheClimb"/>).</summary>
    private const float BesideReach = 10f;

    /// <summary>
    /// The mountain of the Tropics and of the Alps, told by height: from this much of the rise between the part's two
    /// campfires up to the upper one, not by the names of the map's terrain (see <see cref="OnTheClimb"/>): the rock face
    /// is "Ground" there, while the land by the first campfire and the plateau below the last are "Wall", and the mobs
    /// meant for the climb all lived at its two ends. Less of a rise than this is no mountain (an endless foot). Where
    /// True Final Ascent's Builder goes down the mountain, the first campfire is the upper one.
    /// </summary>
    internal static (float foot, float top) MountainBetween(Vector3 a, Vector3 b)
    {
        float low = Mathf.Min(a.y, b.y);
        float rise = Mathf.Abs(b.y - a.y);
        return rise >= LeastRise ? (low + rise * MountainFoot, low + rise) : NoMountain;
    }

    internal static readonly (float foot, float top) NoMountain = (float.PositiveInfinity, float.PositiveInfinity);
    private const float MountainFoot = 0.05f;
    private const float LeastRise = 20f;

    /// <summary>Which band of the mountain's height (of so many) this height is in.</summary>
    internal static int BandOf(float height, (float foot, float top) mountain, int bands) =>
        Mathf.Clamp(Mathf.FloorToInt((height - mountain.foot) / (mountain.top - mountain.foot) * bands), 0, bands - 1);

    /// <summary>In a band of the mountain's height with fewer spots than this found, more are looked for (so many looks in all), this far round its faces already met.</summary>
    private const int EnoughInBand = 6;
    private const int MoreTries = 2400;
    private const float LedgeReach = 8f;

    /// <summary>Ground with another surface over it nearer than this is buried (the looks for room there start above such a layer).</summary>
    internal const float Buried = 1f;

    /// <summary>How many surfaces down each look are tried.</summary>
    private const int SurfacesDown = 6;

    /// <summary>
    /// Looks for spots along the way from one campfire to the next, this far to either side of it, from this high above
    /// both: straight down at so many places, then, as a rock face seen from above is thin and so are its ledges, at more
    /// round the faces met in the bands of the mountain's height with few spots. Each look goes on through every surface
    /// on its line, not only the first from above: the ledges of the climb under the rock above them, the ground under a
    /// tree's crown. Each surface is handed over with how far along the way it lies and whether it is the first from
    /// above; the answer is whether it is a spot. Tells at the end how many places were looked at. A search in pieces (see
    /// <see cref="Piecemeal"/>).
    /// </summary>
    internal static IEnumerator LookAlong(Vector3 a, Vector3 b, float side, float above, int tries, (float foot, float top) mountain, int bands, System.Func<RaycastHit, float, bool, bool> isSpot,
        System.Action<int> tell)
    {
        Vector3 along = b - a;
        along.y = 0f;
        float length = along.magnitude;
        along /= length;
        Vector3 across = Vector3.Cross(Vector3.up, along);
        float top = Mathf.Max(a.y, b.y) + above;
        float depth = top - Mathf.Min(a.y, b.y) + 150f;
        // In each band: the looks that met a surface there (steep or not), and how many spots were found.
        List<(float share, float off)>[] faces = Enumerable.Range(0, bands).Select(_ => new List<(float, float)>()).ToArray();
        int[] spots = new int[bands];
        int looked = 0;
        for (int i = 0; i < tries; i++)
        {
            if (Piecemeal.FrameUsedUp)
            {
                yield return null;
            }
            Look(Random.value, Random.Range(-side, side));
        }
        for (int i = 0; i < MoreTries; i++)
        {
            int band = i % bands;
            if (spots[band] < EnoughInBand && faces[band].Count > 0)
            {
                if (Piecemeal.FrameUsedUp)
                {
                    yield return null;
                }
                (float share, float off) = faces[band][Random.Range(0, faces[band].Count)];
                Look(Mathf.Clamp01(share + Random.Range(-LedgeReach, LedgeReach) / length), Mathf.Clamp(off + Random.Range(-LedgeReach, LedgeReach), -side, side));
            }
        }
        tell(looked);

        void Look(float share, float off)
        {
            looked++;
            Vector3 probe = a + along * (share * length) + across * off;
            List<RaycastHit> surfaces = Goat.Surfaces(new Vector3(probe.x, top, probe.z), depth, SurfacesDown);
            for (int s = 0; s < surfaces.Count; s++)
            {
                float height = surfaces[s].point.y;
                int band = height >= mountain.foot ? BandOf(height, mountain, bands) : -1;
                if (band >= 0)
                {
                    faces[band].Add((share, off));
                }
                if (s > 0 && surfaces[s - 1].point.y - height < Buried)
                {
                    // Right beneath another surface: ground buried under the ground that is seen.
                    continue;
                }
                if (isSpot(surfaces[s], share, s == 0) && band >= 0)
                {
                    spots[band]++;
                }
            }
        }
    }

    /// <summary>
    /// Whether a spot is under the map: on ground buried under the map's surface, inside the mountain, or below a gap
    /// between the map's pieces (a ray from above can fall through one). Looked at from the spot up into the sky,
    /// straight up and slanting up all round, the map's surface seen from below: its upper side, facing away. Ground
    /// under an overhang or in a cave is not under the map (its roof faces down at it, or the sky shows).
    /// </summary>
    internal static bool UnderTheMap(Vector3 spot) => UnderTheMap(spot, Vector3.up);

    /// <summary>
    /// The same, looked at from a little way out from the surface the spot is on (this way out: up from ground, out from a
    /// cliff's face); with only the map's own ground and walls seen (not its rocks and trees, whose open undersides an
    /// open-air spot under them sees from below too), for a mob found there to have fallen through the map. The little way
    /// out is the lift: next to none for a snake, whose head is off the surface already, and lies under rocks lower than that.
    /// </summary>
    internal static bool UnderTheMap(Vector3 spot, Vector3 outward, bool terrainOnly = false, float lift = 0.3f)
    {
        return SeenFromBelow(spot + outward.normalized * lift, terrainOnly ? IsTerrain : null) >= UnderLooks;
    }

    /// <summary>
    /// Whether a spot on a mountain is in the open, for a mob to live at: not under the map, and the sky seen from it. Behind
    /// their cliffs' rocks the mountains are hollow, with rock to stand on in there and ways in between the rocks: from there
    /// the looks up meet rock all round, and often too little of the map's ground from below to tell by that alone.
    /// </summary>
    internal static bool InTheOpen(Vector3 spot)
    {
        int under = SeenFromBelow(spot + Vector3.up * 0.3f, null, out int sky);
        return under < UnderLooks && (sky >= OpenLooks || !OpenOnly);
    }

    /// <summary>A spot under a roof is in a room, and not between a room's walls or in a rock: nothing over it is seen from its back.</summary>
    internal static bool InARoom(Vector3 spot) => SeenFromBelow(spot + Vector3.up * 0.3f, null, out _) <= RoomLooks;

    /// <summary>For the tests: spots with no sky over them taken too (as before).</summary>
    internal static bool OpenOnly = true;

    /// <summary>
    /// Whether a snake's head is inside a rock: nearly every look up from it sees a rock (or the map's ground) from within.
    /// Looked at both from a little way out from the surface it is on (at its spot its head lies right on it) and from the
    /// head itself (in a tight crack the little way out is in the rock across it).
    /// </summary>
    internal static bool InsideRock(Vector3 head, Vector3 outward) =>
        SeenFromBelow(head + outward.normalized * Snake.HeadLift, Snake.Climbable) >= InsideLooks && SeenFromBelow(head, Snake.Climbable) >= InsideLooks;

    /// <summary>How many of the looks up into the sky from a point see the map from below (only what counts, if told).</summary>
    private static int SeenFromBelow(Vector3 from, System.Func<Collider, bool> counts) => SeenFromBelow(from, counts, out _);

    private static int SeenFromBelow(Vector3 from, System.Func<Collider, bool> counts, out int sky)
    {
        sky = 0;
        bool backfaces = Physics.queriesHitBackfaces;
        Physics.queriesHitBackfaces = true;
        try
        {
            int under = 0;
            foreach (Vector3 look in SkyLooks)
            {
                if (!Physics.Raycast(from, look, out RaycastHit hit, 400f, HelperFunctions.terrainMapMask, QueryTriggerInteraction.Ignore))
                {
                    sky++;
                }
                else if (Vector3.Dot(hit.normal, look) > 0f && (counts == null || counts(hit.collider)))
                {
                    under++;
                }
            }
            return under;
        }
        finally
        {
            Physics.queriesHitBackfaces = backfaces;
        }
    }

    /// <summary>The looks up from a spot: straight up, and all round 30 and 60 degrees from it; this many seeing the map from below is under it.</summary>
    private static readonly Vector3[] SkyLooks = MakeSkyLooks();
    private const int UnderLooks = 5;
    private const int RoomLooks = 1;
    private const int OpenLooks = 3;
    private const int InsideLooks = 10;

    private static Vector3[] MakeSkyLooks()
    {
        List<Vector3> looks = new List<Vector3> { Vector3.up };
        foreach (float tilt in new[] { 30f, 60f })
        {
            for (int turn = 0; turn < 6; turn++)
            {
                looks.Add(Quaternion.Euler(0f, turn * 60f + tilt, 0f) * Quaternion.Euler(tilt, 0f, 0f) * Vector3.up);
            }
        }
        return looks.ToArray();
    }

    /// <summary>For the tests and the log: the new mobs found under the map (fallen through a gap) and put back at their spot.</summary>
    internal static int PutBack;

    /// <summary>The map's own ground or wall (its terrain), not a rock, a log, a tree or anything else laid on it.</summary>
    internal static bool IsTerrain(Collider collider) => collider != null && TerrainKind(collider) >= 0;

    private static readonly Dictionary<int, int> terrainKinds = new Dictionary<int, int>();

    /// <summary>The terrain a collider is part of: 1 a wall, 0 the ground, -1 neither (a prop, a tree, a test block). Remembered per collider.</summary>
    private static int TerrainKind(Collider collider)
    {
        int id = collider.GetInstanceID();
        if (terrainKinds.TryGetValue(id, out int kind))
        {
            return kind;
        }
        kind = -1;
        for (Transform part = collider.transform; part != null && part.GetComponent<Biome>() == null; part = part.parent)
        {
            if (part.name.StartsWith("Wall", System.StringComparison.Ordinal))
            {
                kind = 1;
                break;
            }
            if (part.name == "Ground" || part.name == "GroundMesh")
            {
                kind = 0;
                break;
            }
        }
        if (terrainKinds.Count > 8192)
        {
            terrainKinds.Clear();
        }
        terrainKinds[id] = kind;
        return kind;
    }

    /// <summary>
    /// So many spots out of those found along a part of the map's way (each with how far along it lies): this many of
    /// them on the climb itself, spread all the way up it (see <see cref="Split"/>), the rest on the way to it,
    /// spread along it, all this far apart; where one part has too little room, the other takes the rest.
    /// </summary>
    internal static List<Vector3> Place(List<(Vector3 spot, float share)> found, int count, int climbing, float apart, out int onClimb)
    {
        Split(found, OnTheClimb, out List<(Vector3 spot, float share)> climb, out List<(Vector3 spot, float share)> way);
        List<Vector3> taken = new List<Vector3>();
        List<Vector3> high = Spread(climb, climbing, apart, taken);
        List<Vector3> low = Spread(way, count - high.Count, apart, taken);
        high.AddRange(Spread(climb, count - high.Count - low.Count, apart, taken));
        onClimb = high.Count;
        LastClimbPlaced = high.Select(h => h.y).ToList();
        high.AddRange(low);
        return high;
    }

    /// <summary>
    /// The spots found, split into those on the climb itself and those on the way to it (told by the rule given).
    /// The climb's are measured by their height, so that spread (see <see cref="Spread"/>) they go all the way up it, from
    /// its foot through halfway up to its top; the way's by how far along the way they lie.
    /// </summary>
    internal static void Split(List<(Vector3 spot, float share)> found, System.Func<Vector3, bool> onTheClimb, out List<(Vector3 spot, float share)> climb, out List<(Vector3 spot, float share)> way)
    {
        climb = new List<(Vector3, float)>();
        way = new List<(Vector3, float)>();
        foreach ((Vector3 spot, float share) f in found)
        {
            if (onTheClimb(f.spot))
            {
                climb.Add((f.spot, f.spot.y));
            }
            else
            {
                way.Add(f);
            }
        }
        LastClimb = climb.Count > 0 ? (climb.Min(c => c.share), climb.Max(c => c.share)) : (0f, 0f);
        int[] bins = new int[10];
        float span = Mathf.Max(LastClimb.high - LastClimb.low, 1e-3f);
        foreach ((Vector3 spot, float height) c in climb)
        {
            bins[Mathf.Clamp((int)((c.height - LastClimb.low) / span * 10f), 0, 9)]++;
        }
        LastClimbSpots = string.Join(" ", bins);
    }

    /// <summary>For the tests: the heights of the lowest and the highest spot found on the climb, and how many were found in each tenth of its height, the last time spots were split.</summary>
    internal static (float low, float high) LastClimb;
    internal static string LastClimbSpots = "";

    /// <summary>For the tests: the heights of the spots put on the climb, the last time spots were placed (see <see cref="Place"/>).</summary>
    internal static List<float> LastClimbPlaced = new List<float>();

    /// <summary>
    /// Spots out of those found along a stretch of the way (each with how far along it lies): this many, one at each such
    /// share of the stretch they cover (the first near its start, the last near its end), each at least this far from
    /// those already taken (and added to them), never under the map (see <see cref="UnderTheMap"/>; such a spot is
    /// dropped and another taken). Fewer where there is no more room.
    /// </summary>
    internal static List<Vector3> Spread(List<(Vector3 spot, float share)> found, int count, float apart, List<Vector3> taken)
    {
        List<Vector3> picked = new List<Vector3>();
        if (found.Count == 0 || count <= 0)
        {
            return picked;
        }
        float from = found.Min(f => f.share);
        float length = Mathf.Max(found.Max(f => f.share) - from, 1e-3f);
        // Those far enough from every spot taken: fewer with each one taken.
        List<(Vector3 spot, float share)> open = found.Where(f => taken.All(t => Goats.Flat(t, f.spot) >= apart)).ToList();
        for (int c = 0; c < count; c++)
        {
            float wanted = from + (c + 0.5f) / count * length;
            float band = 0.5f / count * length;
            while (true)
            {
                List<(Vector3 spot, float share)> inBand = open.Where(f => Mathf.Abs(f.share - wanted) <= band).ToList();
                List<(Vector3 spot, float share)> pick = inBand.Count > 0 ? inBand : open.OrderBy(f => Mathf.Abs(f.share - wanted)).Take(5).ToList();
                if (pick.Count == 0)
                {
                    return picked;
                }
                (Vector3 spot, float share) chosen = pick[Random.Range(0, pick.Count)];
                if (UnderTheMap(chosen.spot))
                {
                    UnderMapSpots++;
                    open.Remove(chosen);
                    continue;
                }
                picked.Add(chosen.spot);
                taken.Add(chosen.spot);
                open.RemoveAll(f => Goats.Flat(chosen.spot, f.spot) < apart);
                break;
            }
        }
        return picked;
    }

    /// <summary>For the tests and the log: spots found for the new mobs that lay under the map, and were passed over.</summary>
    internal static int UnderMapSpots;
}
