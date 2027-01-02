using System.Collections.Generic;
using System.Linq;
using Photon.Pun;
using UltimateAscent.Core;
using UltimateAscent.Features.Weather;
using UnityEngine;
using Zorro.Core;
using Random = UnityEngine.Random;

namespace UltimateAscent.Features;

/// <summary>
/// Ascent 25: the Caldera's eruptions break out all over the mountain (the user's, 2026-12-26), each on random ground within
/// 100 m of a random scout (150 m until 2026-12-29). One to six of them burn at any time, each as long as in the Caldera (35 s, in full from the 20th
/// on); before the last one is out, the next has come. By day they burn three quarters as hard as in the Caldera. While the
/// sky is dark (the Alps' long nights and the nights on the Peak included) their flames are blue, and they chill as much as
/// they burn by day.
/// <para>The ground lies in the open; in the Citadel, which stands in a hollow mountain, it may be any of its floors as well, inside
/// its tower too ("they should be able to appear in the inner area as well"). There an eruption stays in its room: its flames
/// end at the ceiling and the walls, and neither its heat nor its glow goes through them.</para>
/// <para>None break out in the Caldera and the Kiln, which have their own (on the Peak above the Kiln they do again), nor in the
/// Nadir; none within 20 m of a campfire (as in the Caldera), in the first 30 s of a climb, while True Final Ascent runs a
/// weather, freezes the world or lets the scouts rest, or with the Custom Run screen's Eruptions switched off.</para>
/// <para>The host chooses where and tells every game, which breaks out its own copy of the game's eruption and burns its own
/// scout with it.</para>
/// </summary>
internal static class StrayEruptions
{
    /// <summary>No farther from the scout than this, in a straight line.</summary>
    internal const float Reach = 100f;

    internal const int Most = 6;

    /// <summary>What they do to a scout, against the Caldera's.</summary>
    internal const float Strength = 0.75f;

    /// <summary>The next one comes after this long (three or so burn at a time), or this long before the last one is out.</summary>
    private const float EveryFrom = 2f;
    private const float EveryTo = 20f;
    private const float Overlap = 4f;

    /// <summary>None in the first seconds after the scouts wake up.</summary>
    private const float CalmAtFirst = 30f;

    /// <summary>No campfire this close (along the ground).</summary>
    internal const float KeepClear = CalderaPathEruptions.KeepClear;

    /// <summary>The ground is no steeper than this.</summary>
    private const float LeastLevel = 0.55f;

    /// <summary>
    /// A floor of the Citadel has this much room over it, and on all sides at a scout's height: so none comes in the narrow
    /// corridor one enters by, which it would fill. Under one another there are this many things at most.
    /// </summary>
    private const float RoomOver = 8f;
    private const float RoomAside = 4f;
    private const float AtHeight = 1.5f;
    private const int MostFloors = 60;

    /// <summary>
    /// A scout this far over the floor of the tower's top room is on the way to the Peak, where it is open ground again. For those
    /// in the top room, that ground (past the terrace round the tower's top) is none, and for those further down the terrace is
    /// none either: they would never see what burns up there, and nearly all would come there, so much open ground it is.
    /// </summary>
    private const float OverTopRoom = 8f;
    private const float Terrace = 45f;

    /// <summary>So high up their flames and their heat reach.</summary>
    private const float Tall = 42f;

    /// <summary>
    /// So many random places are looked at for each, a few every frame. Where hardly any of them will do (the Peak's small
    /// top, a face with few ledges), an eruption is left out rather than set on the same little ground again and again.
    /// </summary>
    private const int Looks = 12;
    private const int LooksAFrame = 3;

    /// <summary>In the Citadel most places round a scout lie past its walls, but its floors lie over one another: ground enough.</summary>
    internal const int LooksAtFloors = 80;

    /// <summary>
    /// But one burns at any time: when the last is nearly out, places are looked at frame after frame until one will do. After
    /// this many in vain there may be none here at all, and the next few looks come only after this long, again and again.
    /// </summary>
    private const int LooksForOne = 1000;
    private const float LookAgain = 0.5f;

    /// <summary>At dusk and at dawn the flames change their colour within this long.</summary>
    private const float TurnSeconds = 4f;

    private const string PrefabName = "Eruption";
    private const string Message = "stray eruption";

    /// <summary>A flame of the night against the red of the day's. (As bright as those, or half as bright, it burns out to white.)</summary>
    private static readonly Color Blue = new Color(0f, 0.05f, 0.2f);

    private static readonly int[] Colours = { Shader.PropertyToID("_BaseColor"), Shader.PropertyToID("_Color1"), Shader.PropertyToID("_Color2") };

    /// <summary>One of theirs that burns.</summary>
    internal sealed class Fire
    {
        internal GameObject eruption;
        internal RemoveAfterSeconds timer;

        /// <summary>In the Citadel it stays in its room: under this height, and between these walls. Its glow is made for that room.</summary>
        internal bool indoors;
        internal float ceiling = float.PositiveInfinity;
        internal readonly List<Plane> walls = new List<Plane>();
        internal Look glow;
    }

    /// <summary>One of the eruption's materials: all of these eruptions share one copy of it, which goes blue by night.</summary>
    internal sealed class Look
    {
        internal Material copy;
        internal (int id, Color day)[] colours;
    }

    private static readonly List<Fire> burning = new List<Fire>();
    private static readonly Dictionary<Material, Look> looks = new Dictionary<Material, Look>();
    private static readonly int Walls = LayerMask.GetMask("InvisWall");

    /// <summary>The Citadel's walls, floors and ceilings; what else stands, hangs, turns and shoots in there is on the map's other layer, but for a few by these names.</summary>
    private static readonly int Masonry = LayerMask.GetMask("Terrain");
    private static readonly string[] NoFloors = { "Track", "Shooter", "Zone", "Statue", "Decor" };

    /// <summary>The scouts one may come for right now.</summary>
    private static readonly List<Character> reached = new List<Character>();

    private static GameObject prefab;

    /// <summary>When the map is next asked for an eruption of its own (in True Final Ascent's climbs that goes through all of it).</summary>
    private static float askAt;
    private const float AskEvery = 5f;

    private static float nextAt;
    private static int looked;

    /// <summary>How far the flames have turned blue, 0 to 1, and how blue the materials are.</summary>
    private static float night;
    private static float shown;

    /// <summary>For the tests: none break out; those that burn, all that were made since the climb began, and how blue they are.</summary>
    internal static bool Held;
    internal static IReadOnlyList<Fire> Burning => burning;
    internal static int Made;
    internal static float Night => night;

    /// <summary>For the tests: day or night whatever the sky shows; and none stays in its room.</summary>
    internal static bool? NightForTests;
    internal static bool NoRooms;

    private static bool On => Rules.Enabled(Lvl.AllWeather) && Rules.Hazard(CustomRunThreats.Eruptions);

    /// <summary>They may break out where the climb is now, and nothing keeps the weather back.</summary>
    private static bool Wanted
    {
        get
        {
            if (Held || FastForward.On || LoadingScreenHandler.loading || !Map.Ready || A25_AllWeather.Excluded || Map.Ending)
            {
                return false;
            }
            Place place = Map.CurrentPlace;
            return place != Place.Caldera && place != Place.Nadir && place != Place.Unknown && !WeatherGrace.Within(CalmAtFirst)
                && !Compat.Tfa.WeatherRunning && !Compat.Tfa.RestPaused && !Compat.Tfa.FreezeHolds;
        }
    }

    /// <summary>One may come for this scout: not in the Kiln (to the game, the Peak above it is still a part of it).</summary>
    private static bool Reaches(Character scout) => scout != null && !scout.isBot && !scout.isScoutmaster && scout.data != null && !scout.data.dead
        && (Map.CurrentPlace != Place.Kiln || KilnAsh.AtTop(scout.Center));

    internal static void Reset()
    {
        foreach (Fire fire in burning)
        {
            Object.Destroy(fire.glow?.copy);
        }
        burning.Clear();
        foreach (Look look in looks.Values)
        {
            Object.Destroy(look.copy);
        }
        looks.Clear();
        prefab = null;
        askAt = nextAt = 0f;
        looked = 0;
        night = shown = 0f;
        Made = 0;
    }

    internal static void Listen()
    {
        Net.Handle(Message, args =>
        {
            if (args.Length > 0 && args[0] is Vector3 spot && On)
            {
                BreakOut(spot);
            }
        });
    }

    internal static void Tick()
    {
        for (int i = burning.Count - 1; i >= 0; i--)
        {
            if (burning[i].eruption == null)
            {
                Object.Destroy(burning[i].glow?.copy);
                burning.RemoveAt(i);
            }
        }
        if (!On || !Map.Ready)
        {
            return;
        }
        GameObject ready = Prefab();
        Turn();
        Burn();
        if (Rules.IsHost && ready != null)
        {
            Choose();
        }
    }

    /// <summary>
    /// The game's eruption: the map's own, or on a map without a Caldera the same one from the game's own files (see
    /// <see cref="GamePrefabs"/>). Null while it is on its way, or if there is none.
    /// </summary>
    internal static GameObject Prefab()
    {
        if (prefab == null && Time.time >= askAt)
        {
            askAt = Time.time + AskEvery;
            EruptionSpawner spawner = WholeMap.All<EruptionSpawner>().FirstOrDefault(each => each != null && each.eruption != null);
            prefab = spawner != null ? spawner.eruption : null;
        }
        if (prefab == null)
        {
            prefab = FromTheGame();
        }
        return prefab;
    }

    internal static GameObject FromTheGame() => GamePrefabs.Get<GameObject>(PrefabName, whole => whole.GetComponent<RemoveAfterSeconds>() != null && whole.GetComponentsInChildren<StatusEmitter>(true).Length > 0);

    /// <summary>In the airport already: where it lies in the game's own files is looked up.</summary>
    internal static void LookAhead() => GamePrefabs.LookFor(PrefabName);

    /// <summary>
    /// A climb's level is about to be read: if they come on its ascent, the eruption is asked for now (later it would wait for the
    /// whole level). True if it is on its way.
    /// </summary>
    internal static bool FetchAhead()
    {
        if (!Rules.ByAscent || Ascents._currentAscent < Lvl.AllWeather || !GamePrefabs.Known(PrefabName))
        {
            return false;
        }
        FromTheGame();
        return true;
    }

    /// <summary>It will be needed in this climb.</summary>
    internal static bool Expected => On;

    /// <summary>The host: when the next one is due, where it comes.</summary>
    private static void Choose()
    {
        if (!Wanted)
        {
            nextAt = 0f;
            looked = 0;
            return;
        }
        bool none = true;
        foreach (Fire fire in burning)
        {
            none &= fire.timer.seconds <= Overlap;
        }
        if (none && nextAt > Time.time + LookAgain)
        {
            nextAt = Time.time;
        }
        if (burning.Count >= Most || Time.time < nextAt)
        {
            return;
        }
        reached.Clear();
        foreach (Character scout in Character.AllCharacters)
        {
            if (Reaches(scout))
            {
                reached.Add(scout);
            }
        }
        if (reached.Count == 0)
        {
            nextAt = Time.time + LookAgain;
            return;
        }
        for (int i = 0; i < LooksAFrame; i++)
        {
            looked++;
            // A random place round a random scout, if an eruption can break out there.
            if (TrySpot(reached[Random.Range(0, reached.Count)].Center, Random.insideUnitCircle * Reach, out Vector3 spot))
            {
                looked = 0;
                nextAt = Time.time + Random.Range(EveryFrom, EveryTo);
                Net.SendAll(Message, spot);
                return;
            }
        }
        if (none && looked >= LooksForOne)
        {
            looked = LooksForOne - LooksAFrame;
            nextAt = Time.time + LookAgain;
        }
        else if (!none && looked >= (Map.InCitadel ? LooksAtFloors : Looks))
        {
            looked = 0;
            nextAt = Time.time + Random.Range(EveryFrom, EveryTo);
        }
    }

    /// <summary>An eruption can break out so far aside from this scout: on the first ground there from above, if it will do; in the Citadel, on any of the floors there that will.</summary>
    internal static bool TrySpot(Vector3 scout, Vector2 aside, out Vector3 spot)
    {
        // As much of the line through this place as is within reach, from the top.
        Vector3 across = new Vector3(aside.x, 0f, aside.y);
        float half = Mathf.Sqrt(Mathf.Max(0f, Reach * Reach - across.sqrMagnitude)), left = 2f * half;
        Vector3 from = scout + across + Vector3.up * half;
        bool floors = ArrowRain.Tower(out Vector3 tower, out float topRoom) && scout.y < topRoom + OverTopRoom;
        if (floors && (scout.y < topRoom || new Vector2(from.x - tower.x, from.z - tower.z).sqrMagnitude > Terrace * Terrace))
        {
            float over = Mathf.Max(0f, from.y - topRoom - OverTopRoom);
            from.y -= over;
            left -= over;
        }
        int fitting = 0;
        spot = Vector3.zero;
        for (int i = 0; i < MostFloors && left > 0f && Physics.Raycast(from, Vector3.down, out RaycastHit ground, left, HelperFunctions.terrainMapMask, QueryTriggerInteraction.Ignore); i++)
        {
            if (WillDo(ground, floors) && Random.Range(0, ++fitting) == 0)
            {
                spot = ground.point;
            }
            if (!floors)
            {
                break;
            }
            from = ground.point + Vector3.down * 0.05f;
            left -= ground.distance + 0.05f;
        }
        return fitting > 0 && !Physics.Raycast(scout + Vector3.up * 2f, across, across.magnitude, Walls, QueryTriggerInteraction.Collide);
    }

    private static bool WillDo(RaycastHit ground, bool floors)
    {
        Vector3 at = ground.point;
        return ground.normal.y >= LeastLevel && Ground(ground.collider, at) && !KeptClear(at) && !GroundItems.InWater(at)
            && (Map.CurrentPlace != Place.Kiln || !KilnAsh.InKiln(at) || KilnAsh.AtTop(at)) && (NewMobs.InTheOpen(at) || floors && Floor(ground.collider) && HasRoom(at) && NewMobs.InARoom(at));
    }

    /// <summary>In the Citadel: a floor of its own or a rock, not what stands and hangs about there.</summary>
    private static bool Floor(Collider surface) => (1 << surface.gameObject.layer & Masonry) != 0
        ? !NoFloors.Any(each => surface.name.IndexOf(each, System.StringComparison.OrdinalIgnoreCase) >= 0)
        : surface.name.StartsWith("Rock", System.StringComparison.Ordinal);

    private static bool HasRoom(Vector3 floor)
    {
        bool backs = Physics.queriesHitBackfaces;
        Physics.queriesHitBackfaces = true;
        try
        {
            bool room = !Physics.Raycast(floor + Vector3.up * 0.1f, Vector3.up, RoomOver, HelperFunctions.terrainMapMask, QueryTriggerInteraction.Ignore);
            for (int turn = 0; room && turn < 8; turn++)
            {
                room = !Physics.Raycast(floor + Vector3.up * AtHeight, Quaternion.Euler(0f, turn * 45f, 0f) * Vector3.forward, RoomAside, HelperFunctions.terrainMapMask, QueryTriggerInteraction.Ignore);
            }
            return room;
        }
        finally
        {
            Physics.queriesHitBackfaces = backs;
        }
    }

    private static bool KeptClear(Vector3 spot)
    {
        foreach (Campfire fire in Campfire.ALL_CAMPFIRES)
        {
            if (fire != null && new Vector2(fire.transform.position.x - spot.x, fire.transform.position.z - spot.z).sqrMagnitude < KeepClear * KeepClear)
            {
                return true;
            }
        }
        return false;
    }

    /// <summary>What grows or hangs on the mountain is no ground to break out of.</summary>
    private static readonly string[] Plants = { "Tree", "Vine", "Leaf", "Bush", "Rope", "Chain", "Shroom" };

    /// <summary>The mountain's own ground or rock (or what is built on it), not the Caldera's nor the Nadir's. (The Peak above the Kiln belongs to the volcano too.)</summary>
    private static bool Ground(Collider surface, Vector3 at)
    {
        if (Map.IsFogWall(surface) || Map.TryGetBiome(surface, out Biome.BiomeType biome) && biome == Biome.BiomeType.Volcano && !(Map.CurrentPlace == Place.Kiln && KilnAsh.AtTop(at)))
        {
            return false;
        }
        for (Transform part = surface.transform; part != null && part.GetComponent<Biome>() == null; part = part.parent)
        {
            string name = part.name;
            if (Plants.Any(plant => name.IndexOf(plant, System.StringComparison.OrdinalIgnoreCase) >= 0))
            {
                return false;
            }
            if (name.IndexOf("Rock", System.StringComparison.OrdinalIgnoreCase) >= 0)
            {
                // (The nearest name tells: rocks lie among the trees of some groups.)
                return true;
            }
        }
        return true;
    }

    /// <summary>One breaks out here, on this game.</summary>
    private static void BreakOut(Vector3 spot)
    {
        GameObject whole = Prefab();
        if (whole == null)
        {
            return;
        }
        GameObject eruption = Object.Instantiate(whole, spot, Quaternion.LookRotation(Vector3.up));
        // What it does to a scout is worked out here (see Burn).
        foreach (StatusEmitter zone in eruption.GetComponentsInChildren<StatusEmitter>(true))
        {
            zone.enabled = false;
        }
        Fire fire = new Fire { eruption = eruption, timer = eruption.GetComponent<RemoveAfterSeconds>(), indoors = Map.InCitadel && !NoRooms };
        if (fire.indoors)
        {
            Enclose(fire, spot);
        }
        foreach (Renderer part in eruption.GetComponentsInChildren<Renderer>(true))
        {
            if (part.sharedMaterial != null)
            {
                Look look = Shared(part.sharedMaterial);
                part.sharedMaterial = fire.indoors && part is MeshRenderer ? Fitted(fire, part.transform, look) : look.copy;
            }
        }
        burning.Add(fire);
        Made++;
        Plugin.Debug($"Ascent 25: an eruption broke out at {spot}; {burning.Count} burn now.");
    }

    /// <summary>A flame's picture is wider than what is seen of it: with this share of it at a ceiling or a wall it is out.</summary>
    private const float FlameShare = 0.5f;

    /// <summary>
    /// In the game the flames start 3 m down in the ground. Under a thin floor of the Citadel one would see them; there they start
    /// so much higher, right on the floor. The lower the ceiling, the slower they rise, so that as many as ever are seen.
    /// </summary>
    private const float StartUnder = 3f;
    private const float StartOver = 2f;
    private const float SlowestRise = 0.25f;

    /// <summary>The flames reach so far aside; so many walls can hold them (with the ceiling, as many as a particle system knows).</summary>
    private const float Wide = 13f;
    private const int MostWalls = 5;

    /// <summary>The room it breaks out in: its flames end at the ceiling and at the walls.</summary>
    private static void Enclose(Fire fire, Vector3 spot)
    {
        bool backs = Physics.queriesHitBackfaces;
        Physics.queriesHitBackfaces = true;
        try
        {
            fire.ceiling = CeilingOver(spot);
            FindWalls(fire, spot);
        }
        finally
        {
            Physics.queriesHitBackfaces = backs;
        }
        List<Plane> ends = new List<Plane>(fire.walls);
        if (!float.IsInfinity(fire.ceiling))
        {
            ends.Add(new Plane(Vector3.down, new Vector3(spot.x, fire.ceiling, spot.z)));
        }
        Transform[] shown = ends.Select(end =>
        {
            Transform plane = new GameObject("UltimateAscent End of the Flames").transform;
            plane.SetParent(fire.eruption.transform, worldPositionStays: false);
            plane.SetPositionAndRotation(end.ClosestPointOnPlane(spot), Quaternion.FromToRotation(Vector3.up, end.normal));
            return plane;
        }).ToArray();
        foreach (ParticleSystem flames in fire.eruption.GetComponentsInChildren<ParticleSystem>(true))
        {
            ParticleSystem.MainModule all = flames.main;
            float rise = fire.ceiling - spot.y - all.startSizeMultiplier / 2f * FlameShare;
            flames.transform.position += Vector3.up * (StartUnder + StartOver);
            all.startSpeedMultiplier *= float.IsInfinity(rise) ? 1f : Mathf.Clamp((rise - StartOver) / (rise + StartUnder), SlowestRise, 1f);
            ParticleSystem.CollisionModule end = flames.collision;
            end.enabled = ends.Count > 0;
            end.type = ParticleSystemCollisionType.Planes;
            end.bounce = 0f;
            end.dampen = 1f;
            end.lifetimeLoss = 1f;
            end.radiusScale = FlameShare;
            end.sendCollisionMessages = false;
            foreach (Transform plane in shown)
            {
                end.AddPlane(plane);
            }
        }
    }

    /// <summary>How high its ceiling is: over most of five places close together, for a single beam is none.</summary>
    internal static float CeilingOver(Vector3 spot)
    {
        float[] over = new float[5];
        for (int i = 0; i < over.Length; i++)
        {
            Vector3 aside = i == 0 ? Vector3.zero : Quaternion.Euler(0f, i * 90f, 0f) * Vector3.forward * 2.5f;
            over[i] = Physics.Raycast(spot + Vector3.up + aside, Vector3.up, out RaycastHit ceiling, Tall, Masonry, QueryTriggerInteraction.Ignore) ? ceiling.point.y : float.PositiveInfinity;
        }
        System.Array.Sort(over);
        return over[over.Length / 2];
    }

    /// <summary>
    /// Its walls: looks all round, low and higher up, and each plane they meet that shuts off nearly all that is beyond it (so a
    /// pillar is none), the nearest first.
    /// </summary>
    internal static void FindWalls(Fire fire, Vector3 spot)
    {
        const int Round = 16;
        List<(Vector3 from, Vector3 way, float far)> looks = new List<(Vector3, Vector3, float)>();
        List<Plane> met = new List<Plane>();
        foreach (float high in new[] { 2f, 7f })
        {
            for (int i = 0; i < Round && spot.y + high < fire.ceiling; i++)
            {
                Vector3 from = spot + Vector3.up * high, way = Quaternion.Euler(0f, i * 360f / Round, 0f) * Vector3.forward;
                bool any = Physics.Raycast(from, way, out RaycastHit wall, Wide, Masonry, QueryTriggerInteraction.Ignore);
                looks.Add((from, way, any ? wall.distance : float.PositiveInfinity));
                if (any && Mathf.Abs(wall.normal.y) < 0.4f)
                {
                    Vector3 toward = new Vector3(wall.normal.x, 0f, wall.normal.z).normalized;
                    met.Add(new Plane(Vector3.Dot(toward, way) > 0f ? -toward : toward, wall.point));
                }
            }
        }
        foreach (Plane wall in met.OrderBy(each => each.GetDistanceToPoint(spot)))
        {
            if (fire.walls.Count == MostWalls || wall.GetDistanceToPoint(spot) < 1f || fire.walls.Any(other => Vector3.Dot(other.normal, wall.normal) > 0.85f))
            {
                continue;
            }
            int across = 0, shut = 0;
            foreach ((Vector3 from, Vector3 way, float far) in looks)
            {
                float along = -Vector3.Dot(way, wall.normal), to = along > 0.2f ? wall.GetDistanceToPoint(from) / along : float.PositiveInfinity;
                if (to < Wide)
                {
                    across++;
                    shut += far < to + 1.5f ? 1 : 0;
                }
            }
            if (across >= 3 && shut >= across * 0.8f)
            {
                fire.walls.Add(wall);
            }
        }
    }

    /// <summary>
    /// The glow on everything round the flames is a ball as wide as <see cref="GlowWide"/> to each side, drawn out up and down by a
    /// value of its material (some 87 m in the game, right through the floors of the Citadel). Here it gets the room's own size,
    /// with its middle so high that it is bright on the floor, out at the ceiling, and hardly comes out under the floor.
    /// </summary>
    private static Material Fitted(Fire fire, Transform glow, Look shared)
    {
        Vector3 middle = fire.eruption.transform.position;
        float high = Mathf.Min(fire.ceiling - middle.y, Tall), wide = GlowWide;
        glow.position = middle + Vector3.up * (high * GlowBright / (GlowBright + GlowOut));
        for (int i = 0; i < 4; i++)
        {
            foreach (Plane wall in fire.walls)
            {
                glow.position += wall.normal * Mathf.Max(0f, GlowOffWalls - wall.GetDistanceToPoint(glow.position));
            }
        }
        foreach (Plane wall in fire.walls)
        {
            wide = Mathf.Min(wide, Mathf.Max(wall.GetDistanceToPoint(glow.position), GlowOffWalls / 2f) + 1f);
        }
        fire.glow = new Look { copy = new Material(shared.copy), colours = shared.colours };
        float aside = GlowWide / wide;
        fire.glow.copy.SetVector(DistanceMult, new Vector4(aside, GlowBall * (GlowBright + GlowOut) / high, aside, 1f));
        return fire.glow.copy;
    }

    /// <summary>The ball's radius, the shares of it at which the glow is still bright and at which it is out, and how far off a wall its middle is kept.</summary>
    private const float GlowBall = 25f;
    private const float GlowBright = 0.4f;
    private const float GlowOut = 0.72f;
    private const float GlowWide = GlowBall * GlowOut;
    private const float GlowOffWalls = 8f;
    private static readonly int DistanceMult = Shader.PropertyToID("_DistanceMult");

    /// <summary>In the Citadel: nothing of the masonry is between a scout's head and the flames, as high as the head is (or as near to it as they burn).</summary>
    private static bool InItsRoom(Fire fire, Vector3 head)
    {
        Vector3 foot = fire.eruption.transform.position;
        float top = Mathf.Min(fire.ceiling, foot.y + Tall);
        return head.y < top && !Physics.Linecast(head, new Vector3(foot.x, Mathf.Clamp(head.y, foot.y + AtHeight, top - 0.5f), foot.z), Masonry, QueryTriggerInteraction.Ignore);
    }

    private static Look Shared(Material original)
    {
        if (!looks.TryGetValue(original, out Look look))
        {
            looks[original] = look = new Look
            {
                copy = new Material(original) { name = "UltimateAscent " + original.name },
                colours = Colours.Where(original.HasProperty).Select(id => (id, original.GetColor(id))).ToArray(),
            };
            Paint(look);
        }
        return look;
    }

    /// <summary>The flames follow the sky.</summary>
    private static void Turn()
    {
        DayNightManager clock = DayNightManager.instance;
        bool dark = NightForTests ?? (clock != null && (clock.isDay < 0.5f || A18_AlpineNights.DarkQuarterNow(clock)));
        night = burning.Count == 0 ? (dark ? 1f : 0f) : Mathf.MoveTowards(night, dark ? 1f : 0f, Time.deltaTime / TurnSeconds);
        if (night != shown)
        {
            shown = night;
            foreach (Look look in looks.Values)
            {
                Paint(look);
            }
            foreach (Fire fire in burning)
            {
                if (fire.glow != null)
                {
                    Paint(fire.glow);
                }
            }
        }
    }

    private static void Paint(Look look)
    {
        foreach ((int id, Color day) in look.colours)
        {
            look.copy.SetColor(id, Color.Lerp(day, new Color(Blue.r * day.r, Blue.g * day.r, Blue.b * day.r, day.a), shown));
        }
    }

    /// <summary>What reaches the local scout: heat by day, by night the same as cold.</summary>
    private static void Burn()
    {
        Character local = Character.localCharacter;
        if (burning.Count == 0 || local == null || local.data.dead || Map.Ending || Compat.Tfa.RestSpares(local))
        {
            return;
        }
        float landing = Reaching(local.Center, local.Head);
        if (landing > 0f)
        {
            CharacterAfflictions.STATUSTYPE type = night >= 0.5f ? CharacterAfflictions.STATUSTYPE.Cold : CharacterAfflictions.STATUSTYPE.Hot;
            ExactStatus.Add(local.refs.afflictions, type, landing * Time.deltaTime, "stray eruption");
        }
    }

    /// <summary>What all of them together do in a second to a scout whose middle and head are there.</summary>
    internal static float Reaching(Vector3 middle, Vector3 head)
    {
        float landing = 0f;
        foreach (Fire fire in burning)
        {
            float heat = fire.eruption != null ? A17_Hazards.HeatAt(fire.eruption, middle, asleep: true) : 0f;
            if (heat > 0f && (!fire.indoors || InItsRoom(fire, head)))
            {
                landing += heat * Strength;
            }
        }
        return landing;
    }
}
