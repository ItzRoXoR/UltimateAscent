using System;
using System.Collections.Generic;
using System.Globalization;
using UltimateAscent.Core;
using UnityEngine;
using Object = UnityEngine.Object;

namespace UltimateAscent.Features;

/// <summary>
/// Ascent 18: the rain of arrows on the outside of the Citadel (the user's, 2026-12-25). 30-45 s after the announcement that its fog
/// has begun to rise, and every 55 s from then on (80 s until 1.7.2), it is announced on the screen as the fog is (<see cref="Announcement"/>); 3 s later
/// arrows begin to fall, for 8 s. It falls in the ring round the tower and past the outer walls, never inside the tower nor in the
/// entrance corridor. It is over for good as soon as every living scout is up in the round room on top of the tower, the one with the
/// stairs to the peak, or higher. After each rain its arrows go; only those that hit a scout stay, in them, until they are pulled out.
/// <para>It falls in 14 waves, 0.4 s apart. The sky is cut into sections of 3 by 3 m. Each lets arrows go in five of the waves and
/// never in two that follow one another, so every wave comes out of sections the last one left alone. A section has 49 spots with
/// one arrow a rain for each: 5.4 to the square metre. Seen from above a standing scout covers half of one: in the open they are hit
/// two or three times on average, and by none once or twice in a hundred rains.</para>
/// <para>An arrow sets off in the air 50 m over a scout's head, falls at 20 m a second (a trap's arrow has no speed to go by: it hits
/// in the moment it is shot) and stays in the first thing it meets. So whatever is over a scout, rock, beam or floor, is a roof to
/// stand under, however high up it is (the user, 2026-12-25, when arrows still came out of the undersides of what was over them: "The
/// arrows are passing through obstacles."). To a scout it does what a trap's arrow does.</para>
/// <para>The host shares when it rains, and the dice, in a room property. Every game lets the same rain fall round the scout its
/// player sees through, and in a smaller circle round the others near them, and looks after its own scout.</para>
/// </summary>
internal static class ArrowRain
{
    internal const string RoomKey = Net.Prefix + "arrowrain";

    /// <summary>The first rain is announced this long after the fog.</summary>
    internal const float FirstFrom = 30f;
    internal const float FirstTo = 45f;

    /// <summary>One is announced this long after the other (the tests shorten it).</summary>
    internal static float Every = 55f;

    /// <summary>From the announcement to the first arrow; and from that until the last one from the highest up is down.</summary>
    internal const float Warning = 3f;
    internal const float Seconds = 8f;

    internal const int Waves = 14;
    internal const float WaveGap = 0.4f;

    /// <summary>A wave's arrows set off within this long.</summary>
    private const float WaveSpread = 0.2f;

    /// <summary>A section of the sky: this wide both ways, with this many spots, and in how many of the waves it takes part (a fifth of its spots each time).</summary>
    internal const float Section = 3f;
    private const int Across = 7;
    private const int Along = 7;
    internal const int Spots = Across * Along;
    internal const int Turns = 5;

    /// <summary>How far off the middle of its spot an arrow falls, as a share of the way to the next one.</summary>
    private const float OffSpot = 0.3f;

    internal const float Speed = 20f;

    /// <summary>An arrow sets off this high over a scout's head, and is followed no deeper under it than the second. What would stick higher over it than the third is left out: from below it could not be seen.</summary>
    internal const float Highest = 50f;
    private const float Deepest = 40f;
    private const float InSight = 25f;

    /// <summary>All of the rain falls this close to the scout one sees through, and some of it (this share) as far as that.</summary>
    internal const float AllWithin = 12f;
    private const float SomeWithin = 22f;
    private const float Some = 0.4f;

    /// <summary>Round the other scouts it falls this far, if they are this near.</summary>
    private const float RoundOthers = 6f;
    private const float OthersWithin = 60f;

    /// <summary>This close to the scout one sees through, an arrow in the air looks at every step what is in its way.</summary>
    private const float Watched = 14f;

    /// <summary>It rains from the tower's wall on, this far from its middle, and this far out: well past the outer walls.</summary>
    internal const float TowerWall = 19f;
    private const float Wide = 80f;

    /// <summary>Past the outer walls, this far from the tower's middle, it does not rain as low as in the entrance corridor, whose ceiling is not quite this high over the sleeping fog.</summary>
    private const float OuterWall = 39f;
    private const float CorridorHigh = 12f;

    /// <summary>How deep under its sleeping fog the Citadel ends; and the top room's floor, over the foot of the tower's top (the same on all of the game's maps), and over the height the fog rises to.</summary>
    private const string Top = "Central Tower Exit";
    private const float UnderFog = 4f;
    private const float RoomOverTop = 19f;
    private const float RoomOverFog = 10.3f;

    /// <summary>A scout's middle is this far over the floor of the top room at least when they are in it.</summary>
    private const float InRoom = 0.3f;

    /// <summary>The look back up begins this far over what the arrow would stick in.</summary>
    private const float OverGround = 0.02f;

    /// <summary>A wave is worked out this long before it falls (two frames are enough); one that comes too late by more than this is left out.</summary>
    private const float Ahead = 0.15f;
    private const float TooLate = 0.25f;

    /// <summary>A wave is heard from no higher over the ears than this, however high up it comes from.</summary>
    private const float HeardFrom = 12f;

    /// <summary>Whoever joins later than this after an announcement does not see it any more.</summary>
    private const float Told = 2f;

    private const float LookForEnd = 0.25f;

    /// <summary>The arrows' own colour on the stamina bar.</summary>
    internal static readonly Color Colour = new Color32(0xD1, 0xA0, 0x72, 0xFF);

    /// <summary>
    /// It is announced with trumpets (the user's sound, 2026-12-26), 1.5 times as loud as the game's own announcements (the user,
    /// 2026-12-28; just as loud until 1.7.2). Those are a deep rumble, which the ear hears much less than trumpets: to be as loud,
    /// they are played at 0.7 of the volume the game gives its own (measured in the game: the smoke test's "fanfare").
    /// </summary>
    private const string FanfareResource = "UltimateAscent.Arrow_rain_fanfare.wav";
    private const float FanfareVolume = 0.7f * 1.5f;
    private static AudioClip fanfare;
    private static bool fanfareFailed;

    /// <summary>What an arrow sticks in: what a trap's arrow does, but for ropes.</summary>
    private static readonly int Solid = LayerMask.GetMask("Terrain", "Map", "Default");
    private static readonly int ScoutLayer = LayerMask.NameToLayer("Character");

    /// <summary>The Citadel the scouts are in.</summary>
    private sealed class Citadel
    {
        internal LavaRising fog;
        internal int number;
        internal Vector3 tower;
        internal float foot;

        /// <summary>As high as the entrance corridor's ceiling.</summary>
        internal float corridor;

        /// <summary>The floor of the round room on top.</summary>
        internal float roof;
        internal ArrowShooter trap;
    }

    /// <summary>What the host has settled for it: when the first rain begins (on the room's clock), the dice, and whether it is all over.</summary>
    private sealed class Order
    {
        internal string climb;
        internal int citadel;
        internal double first;
        internal int dice;
        internal bool over;
    }

    /// <summary>An arrow being worked out.</summary>
    private struct Fall
    {
        internal Vector3 from;
        internal float level;

        /// <summary>How far down it is looked for something to stick in; and then how far it falls, whether to that, and what it is if it can move.</summary>
        internal float reach;
        internal bool lands;
        internal Transform on;
        internal float late;
        internal Quaternion turn;
        internal long spot;
    }

    private enum Work
    {
        None,

        /// <summary>The looks down are under way, answered, and the looks back up are under way.</summary>
        Down,
        Landed,
        Up
    }

    private static Citadel here;
    private static Order order;
    private static object read;
    private static float nextLook;

    /// <summary>The rain that falls or is about to, the next wave of it, and whether the player was told.</summary>
    private static int rain = -1;
    private static int wave;
    private static bool told;

    private static Work work;
    private static float sets;
    private static readonly List<Fall> falls = new List<Fall>();
    private static readonly Dictionary<long, float> grounds = new Dictionary<long, float>();
    private static readonly int[] shuffled = new int[Spots];
    private static readonly Rays ups = new Rays(Solid), downs = new Rays(Solid), steps = new Rays(LayerMask.GetMask("Terrain", "Map", "Default", "Character"));
    private static readonly List<(RainArrows.Quiver quiver, int arrow)> stepping = new List<(RainArrows.Quiver, int)>();

    private static float soundAt = float.PositiveInfinity;
    private static Vector3 soundFrom;

    private static LastInTheFrame late;

    /// <summary>For the tests: how often this player's scout was hit, the arrows sent and the waves of the rain so far, and what it took on the processor in the last frame (ms).</summary>
    internal static int Hits { get; private set; }
    internal static int Sent { get; private set; }
    internal static int WavesFallen { get; private set; }
    internal static double Milliseconds { get; private set; }
    internal static int Number => rain;
    internal static float Roof => here != null ? here.roof : float.NaN;
    internal static bool Over => order != null && order.over;

    /// <summary>Seconds since the last announcement (negative: before the first).</summary>
    internal static double Into => order != null ? Since(order.first) - Math.Max(0, rain) * (double)Every : double.NaN;

    private static bool On => Rules.Enabled(Lvl.ExtremeWeather) && Map.InCitadel && Rules.Hazard(RunSettings.SETTINGTYPE.Hazard_ArrowTraps);

    internal static void Reset()
    {
        ups.Clear();
        downs.Clear();
        steps.Clear();
        stepping.Clear();
        falls.Clear();
        if (late != null)
        {
            Object.Destroy(late.gameObject);
        }
        late = null;
        here = null;
        asked = default;
        askAt = 0f;
        order = null;
        read = null;
        rain = -1;
        wave = 0;
        told = false;
        work = Work.None;
        soundAt = float.PositiveInfinity;
        Hits = Sent = WavesFallen = 0;
        RainArrows.Reset();
        Announcement.Reset();
    }

    internal static void Tick()
    {
        long started = System.Diagnostics.Stopwatch.GetTimestamp();
        LavaRising fog = On ? Fog() : null;
        if (fog == null)
        {
            here = null;
        }
        else
        {
            if (here == null || here.fog != fog)
            {
                here = Survey(fog);
            }
            Announcement.Prepare();
            Fanfare();
            RainArrows.Prepare(here.trap != null ? here.trap.arrowPrefab : null);
            Hear();
            if (Rules.IsHost)
            {
                Decide();
            }
            KeepTime();
        }
        if (soundAt <= Time.time)
        {
            soundAt = float.PositiveInfinity;
            Sound();
        }
        Fly();
        RainArrows.Raining = Falling;
        RainArrows.Tick();
        Milliseconds = (System.Diagnostics.Stopwatch.GetTimestamp() - started) * 1000.0 / System.Diagnostics.Stopwatch.Frequency;
    }

    // ---- When ----

    /// <summary>The rising fog of the Citadel the scouts are in.</summary>
    private static LavaRising Fog() => Fog(LavaRising.ALL_LAVA);

    private static LavaRising Fog(List<LavaRising> among)
    {
        Compat.Tfa.Stage block = Compat.Tfa.CurrentStage;
        foreach (LavaRising fog in among)
        {
            if (IsHere(fog, block))
            {
                return fog;
            }
        }
        return null;
    }

    private static bool IsHere(LavaRising fog, Compat.Tfa.Stage block) =>
        fog != null && fog.risingFieldType == LavaRising.RisingFieldType.Gloom && fog.requiredSegment == Map.CurrentSegment
        && (block == null || (block.Terrain != null && OwnTrees.IsBelow(fog.transform, block.Terrain.transform)) || (block.Root != null && OwnTrees.IsBelow(fog.transform, block.Root.transform)));

    /// <summary>The tower last asked for, by the fog in it, and when to look for one again.</summary>
    private static (LavaRising fog, Vector3 axis, float topRoom) asked;
    private static float askAt;
    private const float AskEvery = 5f;

    /// <summary>
    /// The tower of the Citadel the scouts are in: a place on its axis, and the floor of the round room on top. False outside of a
    /// Citadel. (Known with this rain switched off too, and where the fog never rises, as a Custom Run can have it: the game
    /// switches the fog itself off there, and its own list of them forgets it.)
    /// </summary>
    internal static bool Tower(out Vector3 axis, out float topRoom)
    {
        bool found = false;
        if (Map.InCitadel)
        {
            found = IsHere(asked.fog, Compat.Tfa.CurrentStage);
            if (!found && Time.time >= askAt)
            {
                LavaRising fog = Fog(WholeMap.Networked<LavaRising>());
                Transform top = fog != null ? TopOf(fog) : null;
                found = top != null;
                asked = found ? (fog, top.position, top.position.y + RoomOverTop) : default;
                askAt = found ? 0f : Time.time + AskEvery;
            }
        }
        axis = asked.axis;
        topRoom = asked.topRoom;
        return found;
    }

    private static Transform TopOf(LavaRising fog) => (OwnTrees.Above(fog.transform) ?? fog.transform).Find(Top);

    private static Citadel Survey(LavaRising fog)
    {
        Transform all = OwnTrees.Above(fog.transform) ?? fog.transform;
        Transform top = TopOf(fog);
        Vector3 middle = top != null ? top.position : fog.topTransform.position;
        float low = fog.started ? fog.startHeight : fog.lava.transform.position.y;
        Citadel found = new Citadel
        {
            fog = fog,
            number = fog.photonView != null ? fog.photonView.ViewID : 0,
            tower = middle,
            foot = low - UnderFog,
            corridor = low + CorridorHigh,
            roof = top != null ? middle.y + RoomOverTop : fog.topTransform.position.y + RoomOverFog,
            trap = all.GetComponentInChildren<ArrowShooter>(true),
        };
        if (top == null)
        {
            Plugin.Log.LogWarning($"The rain of arrows does not know this Citadel's top room; taken to be {RoomOverFog} m over the height its fog rises to.");
        }
        if (late == null)
        {
            late = new GameObject("UltimateAscent Arrow Rain Late").AddComponent<LastInTheFrame>();
        }
        return found;
    }

    /// <summary>What the room says. (The host knows: until its own word has come back from the room, that still says the one before.)</summary>
    private static void Hear()
    {
        object said = Net.GetRoom(RoomKey);
        if (said == null || said.Equals(read) || (Rules.IsHost && Settled))
        {
            return;
        }
        read = said;
        string[] parts = said.ToString().Split('|');
        if (parts.Length == 5 && int.TryParse(parts[1], out int citadel) && double.TryParse(parts[2], NumberStyles.Float, CultureInfo.InvariantCulture, out double first) && Net.Finite(first)
            && int.TryParse(parts[3], out int dice))
        {
            order = new Order { climb = parts[0], citadel = citadel, first = first, dice = dice, over = parts[4] == "1" };
        }
    }

    private static bool Settled => order != null && here != null && order.citadel == here.number && order.climb == Net.RunKey;

    /// <summary>The host settles the first rain as the fog begins to rise, and the end once all are up.</summary>
    private static void Decide()
    {
        if (Net.RunKey == null)
        {
            return;
        }
        if (!Settled)
        {
            if (here.fog.started)
            {
                order = new Order { climb = Net.RunKey, citadel = here.number, first = Net.Clock + UnityEngine.Random.Range(FirstFrom, FirstTo), dice = UnityEngine.Random.Range(1, int.MaxValue) };
                Share();
            }
            return;
        }
        if (!order.over && Time.time >= nextLook)
        {
            nextLook = Time.time + LookForEnd;
            if (AllUp())
            {
                order.over = true;
                Share();
            }
        }
    }

    private static void Share()
    {
        string said = string.Join("|", order.climb, order.citadel, order.first.ToString("R", CultureInfo.InvariantCulture), order.dice, order.over ? "1" : "0");
        read = said;
        Net.SetRoom(RoomKey, said);
    }

    /// <summary>Every living scout is in the top room or higher.</summary>
    private static bool AllUp()
    {
        bool any = false;
        foreach (Character scout in Character.AllCharacters)
        {
            if (scout == null || scout.isBot || scout.data.dead)
            {
                continue;
            }
            any = true;
            if (scout.Center.y < here.roof + InRoom)
            {
                return false;
            }
        }
        return any;
    }

    /// <summary>Seconds since a moment on the room's clock, negative before it (the clock starts anew every 50 days).</summary>
    private static double Since(double then)
    {
        double since = Net.Clock - then;
        return since < -2147483.648 ? since + 4294967.296 : since > 2147483.648 ? since - 4294967.296 : since;
    }

    /// <summary>It rains right now, or will in the next moment (its first arrows are made a little ahead).</summary>
    internal static bool Falling
    {
        get
        {
            double since = Settled && !order.over ? Since(order.first) : -1.0, into = since % Every;
            return since >= 0.0 && into >= Warning - Ahead && into < Warning + Seconds;
        }
    }

    /// <summary>This scout is in the Citadel, and not up in its top room yet: a rain concerns them.</summary>
    internal static bool Concerns(Character scout)
    {
        if (here == null || scout == null || scout.data.dead || Compat.Tfa.RestSpares(scout))
        {
            return false;
        }
        Vector3 at = scout.Center;
        float x = at.x - here.tower.x, z = at.z - here.tower.z;
        return at.y > here.foot && at.y < here.roof && x * x + z * z < Wide * Wide;
    }

    private static void KeepTime()
    {
        if (work == Work.Landed)
        {
            LookUp();
            return;
        }
        if (work != Work.None || !Settled || order.over)
        {
            return;
        }
        double since = Since(order.first);
        if (since < 0.0)
        {
            return;
        }
        int number = (int)Math.Floor(since / Every);
        if (number != rain)
        {
            rain = number;
            wave = 0;
            told = false;
        }
        float into = (float)(since - number * (double)Every), next = Warning + wave * WaveGap;
        bool resting = Compat.Tfa.RestPaused;
        if (!told)
        {
            told = true;
            if (into < Told && !resting && !RainArrows.Failed && Concerns(Character.observedCharacter))
            {
                Announce();
            }
        }
        if (wave >= Waves || into < next - Ahead)
        {
            return;
        }
        if (into < next + TooLate && !resting && RainArrows.Ready)
        {
            Gather(Time.time + next - into);
        }
        wave++;
    }

    // ---- Where ----

    /// <summary>In which of a section's turns a wave is (-1: it leaves this wave out): five of the fourteen, never two in a row.</summary>
    internal static int TurnOf(ref Dice dice, int wave)
    {
        // Five of the first ten numbers, each moved on by how many came before it, are never neighbours.
        int turn = -1;
        for (int number = 0, chosen = 0; number < Waves - Turns + 1; number++)
        {
            if (dice.Below(Waves - Turns + 1 - number) < Turns - chosen)
            {
                if (number + chosen == wave)
                {
                    turn = chosen;
                }
                chosen++;
            }
        }
        return turn;
    }

    /// <summary>A section's dice for a rain, the same in every game.</summary>
    internal static Dice DiceOf(int seed, int rain, int x, int z) => new Dice(seed, rain, x, z);

    /// <summary>The next wave: which spots over which scouts, and the look down from each.</summary>
    private static void Gather(float at)
    {
        falls.Clear();
        downs.Clear();
        grounds.Clear();
        Character seen = Character.observedCharacter;
        if (seen == null)
        {
            return;
        }
        if (Concerns(seen))
        {
            Round(seen, AllWithin, SomeWithin);
        }
        foreach (Character other in Character.AllCharacters)
        {
            if (other != null && other != seen && !other.isBot && Concerns(other) && (other.Center - seen.Center).sqrMagnitude < OthersWithin * OthersWithin)
            {
                Round(other, RoundOthers, 0f);
            }
        }
        WavesFallen++;
        if (falls.Count == 0)
        {
            return;
        }
        sets = at;
        downs.Go();
        work = Work.Down;
    }

    /// <summary>Whether it rains there (seen from the tower's middle; give or take so much), for a scout whose head is that high: not in the tower, nor in the entrance corridor.</summary>
    private static bool Outside(float x, float z, float level, float give)
    {
        float far = Mathf.Sqrt(x * x + z * z);
        return far >= TowerWall - give && far <= Wide && (far <= OuterWall + give || level > here.corridor);
    }

    private static void Round(Character scout, float all, float some)
    {
        Vector3 middle = scout.Center;
        float level = scout.Head.y, far = Mathf.Max(all, some);
        int x1 = Mathf.FloorToInt((middle.x + far) / Section), z1 = Mathf.FloorToInt((middle.z + far) / Section);
        for (int x = Mathf.FloorToInt((middle.x - far) / Section); x <= x1; x++)
        {
            for (int z = Mathf.FloorToInt((middle.z - far) / Section); z <= z1; z++)
            {
                float offX = (x + 0.5f) * Section - here.tower.x, offZ = (z + 0.5f) * Section - here.tower.z;
                if (!Outside(offX, offZ, level, Section * 0.75f))
                {
                    continue;
                }
                Dice dice = DiceOf(order.dice, rain, x, z);
                int turn = TurnOf(ref dice, wave);
                if (turn < 0)
                {
                    continue;
                }
                for (int i = 0; i < Spots; i++)
                {
                    shuffled[i] = i;
                }
                for (int i = Spots - 1; i > 0; i--)
                {
                    int with = dice.Below(i + 1);
                    (shuffled[i], shuffled[with]) = (shuffled[with], shuffled[i]);
                }
                for (int i = turn * Spots / Turns; i < (turn + 1) * Spots / Turns; i++)
                {
                    int spot = shuffled[i];
                    Dice own = new Dice(order.dice ^ (spot + 1) * 7919, rain, x, z);
                    float atX = (x + (spot % Across + 0.5f + own.Swing * OffSpot) / Across) * Section;
                    float atZ = (z + (spot / Across + 0.5f + own.Swing * OffSpot) / Along) * Section;
                    float share = own.Value, dx = atX - middle.x, dz = atZ - middle.z, off = dx * dx + dz * dz;
                    if (off > all * all && (off > some * some || share >= Some) || !Outside(atX - here.tower.x, atZ - here.tower.z, level, 0f))
                    {
                        continue;
                    }
                    // As a trap's arrow: up to 5 degrees off, any way round.
                    Quaternion turned = Quaternion.LookRotation(Vector3.down, Vector3.forward) * Quaternion.Euler(own.Swing * 5f, own.Swing * 5f, own.Value * 360f);
                    Vector3 from = new Vector3(atX, level + Highest, atZ);
                    falls.Add(new Fall { from = from, level = level, reach = Highest + Deepest, late = own.Value * WaveSpread, turn = turned, spot = ((long)x << 36) ^ ((long)(z & 0xFFFFFFF) << 8) ^ (long)spot });
                    downs.Add(from, Vector3.down, Highest + Deepest);
                }
            }
        }
    }

    /// <summary>
    /// What each would stick in is known: the look back up from there. A look down does not see what it begins inside of, nor what
    /// has a face on its underside only: one of the two tells whether anything solid is between an arrow and the open air.
    /// </summary>
    private static void LookUp()
    {
        ups.Clear();
        int kept = 0;
        for (int i = 0; i < falls.Count; i++)
        {
            Fall fall = falls[i];
            fall.lands = Stops(fall.from, Vector3.down, fall.reach, downs[i], out RaycastHit ground, out Rigidbody body);
            if (fall.lands)
            {
                // Nor does any come down in the top room, or higher.
                if (ground.point.y > fall.level + InSight || (here != null && ground.point.y > here.roof - 0.5f))
                {
                    continue;
                }
                fall.reach = fall.from.y - ground.point.y;
                fall.on = body != null ? ground.collider.transform : null;
            }
            falls[kept++] = fall;
            ups.Add(fall.from + Vector3.down * (fall.reach - OverGround), Vector3.up, fall.reach - OverGround);
        }
        falls.RemoveRange(kept, falls.Count - kept);
        if (kept == 0)
        {
            work = Work.None;
            return;
        }
        ups.Go();
        work = Work.Up;
    }

    private static readonly Comparison<Fall> Shorter = (a, b) => a.reach.CompareTo(b.reach), Longer = (a, b) => b.reach.CompareTo(a.reach);

    /// <summary>The wave is worked out: its arrows are ready to set off.</summary>
    private static void SetOff()
    {
        Character seen = Character.observedCharacter;
        Vector3 ear = seen != null ? seen.Center : Vector3.zero;
        float nearest = float.PositiveInfinity;
        int kept = 0;
        for (int i = 0; i < falls.Count; i++)
        {
            Fall fall = falls[i];
            float end = fall.from.y - fall.reach;
            // Under something solid; or over two scouts at once, who share one arrow (unless something between them has one of its own).
            if (Stops(fall.from + Vector3.down * (fall.reach - OverGround), Vector3.up, fall.reach - OverGround, ups[i], out _, out _)
                || (grounds.TryGetValue(fall.spot, out float other) && Mathf.Abs(other - end) < 0.5f))
            {
                continue;
            }
            grounds[fall.spot] = end;
            falls[kept++] = fall;
        }
        falls.RemoveRange(kept, falls.Count - kept);
        // Those that fall about as far come out of one quiver: it is done with sooner. (The next wave begins with such as this one ends with.)
        falls.Sort(WavesFallen % 2 == 0 ? Shorter : Longer);
        foreach (Fall fall in falls)
        {
            RainArrows.Launch(fall.from, fall.turn, sets + fall.late, fall.reach, fall.lands, fall.on);
            Sent++;
            float dx = fall.from.x - ear.x, dz = fall.from.z - ear.z, off = dx * dx + dz * dz;
            if (off < nearest && off > 1f)
            {
                nearest = off;
                soundFrom = new Vector3(fall.from.x, Mathf.Min(fall.from.y, ear.y + HeardFrom), fall.from.z);
            }
        }
        if (nearest < SomeWithin * SomeWithin)
        {
            soundAt = sets;
        }
    }

    /// <summary>
    /// What an arrow would stop at on its way, if anything: the first look's answer, or what is behind it where that does not
    /// count: a fog wall, or something loose that will hardly lie there still by then (an arrow close by finds out on its way).
    /// </summary>
    private static bool Stops(Vector3 from, Vector3 way, float length, RaycastHit first, out RaycastHit hit, out Rigidbody body)
    {
        hit = first;
        body = null;
        float gone = 0f;
        for (int tries = 0; tries < 8 && Rays.Met(hit); tries++)
        {
            Collider what = hit.collider;
            body = what != null ? what.attachedRigidbody : null;
            if (what != null && (body == null || body.isKinematic) && !Map.IsFogWall(what))
            {
                return true;
            }
            gone += hit.distance + 0.01f;
            if (gone >= length || !Physics.Raycast(from + way * gone, way, out hit, length - gone, Solid, QueryTriggerInteraction.Ignore))
            {
                break;
            }
        }
        body = null;
        return false;
    }

    // ---- In the air ----

    /// <summary>All arrows in the air move on; those near the scout look what is in their way (the answers come before the frame is drawn).</summary>
    private static void Fly()
    {
        steps.Clear();
        stepping.Clear();
        if (RainArrows.Out.Count == 0)
        {
            return;
        }
        float now = Time.time;
        Character seen = Character.observedCharacter;
        Vector3 middle = seen != null ? seen.Center : Vector3.one * 1e6f;
        foreach (RainArrows.Quiver quiver in RainArrows.Out)
        {
            for (int i = 0; i < quiver.used && quiver.flying > 0; i++)
            {
                ref RainArrows.Arrow arrow = ref quiver.arrows[i];
                if (arrow.state != RainArrows.State.Flying || now < arrow.sets)
                {
                    continue;
                }
                Vector3 was = arrow.from;
                was.y -= arrow.fallen;
                float fallen = Mathf.Min((now - arrow.sets) * Speed, arrow.down), step = fallen - arrow.fallen;
                arrow.fallen = fallen;
                RainArrows.Move(quiver, i);
                float dx = was.x - middle.x, dy = was.y - middle.y, dz = was.z - middle.z;
                if (dx * dx + dy * dy + dz * dz < Watched * Watched)
                {
                    steps.Add(was, Vector3.down, step + 0.02f);
                    stepping.Add((quiver, i));
                }
                else if (fallen >= arrow.down)
                {
                    Down(quiver, i);
                }
            }
        }
        if (stepping.Count > 0)
        {
            steps.Go();
        }
    }

    /// <summary>An arrow has come to where its way was to end.</summary>
    private static void Down(RainArrows.Quiver quiver, int i)
    {
        if (!quiver.arrows[i].lands)
        {
            RainArrows.Remove(quiver, i);
        }
        else if (quiver.on[i] != null)
        {
            RainArrows.Ride(quiver, i, quiver.on[i]);
        }
        else
        {
            RainArrows.Stick(quiver, i);
        }
    }

    private static void Meet()
    {
        for (int k = 0; k < stepping.Count; k++)
        {
            (RainArrows.Quiver quiver, int i) = stepping[k];
            ref RainArrows.Arrow arrow = ref quiver.arrows[i];
            if (arrow.state != RainArrows.State.Flying)
            {
                // Gone with the rest as the rain ended in this very frame.
                continue;
            }
            RaycastHit hit = steps[k];
            Collider what = Rays.Met(hit) ? hit.collider : null;
            Character scout = null;
            bool scouts = what != null && CharacterRagdoll.TryGetCharacterFromCollider(what, out scout);
            if (what == null || Map.IsFogWall(what) || (!scouts && what.gameObject.layer == ScoutLayer))
            {
                if (arrow.fallen >= arrow.down)
                {
                    if (arrow.lands && what == null)
                    {
                        // What was to be there has gone: on to what is below.
                        FallOn(quiver, i);
                    }
                    else
                    {
                        Down(quiver, i);
                    }
                }
                continue;
            }
            arrow.fallen = arrow.from.y - hit.point.y;
            RainArrows.Move(quiver, i);
            if (scouts)
            {
                RainArrows.Remove(quiver, i);
                if (scout == Character.localCharacter)
                {
                    Hurt(scout, hit.point);
                }
            }
            else if (what.attachedRigidbody != null)
            {
                RainArrows.Ride(quiver, i, what.transform);
            }
            else
            {
                RainArrows.Stick(quiver, i);
            }
        }
    }

    private static void FallOn(RainArrows.Quiver quiver, int i)
    {
        ref RainArrows.Arrow arrow = ref quiver.arrows[i];
        Vector3 at = arrow.from + Vector3.down * arrow.fallen;
        Physics.Raycast(at, Vector3.down, out RaycastHit first, Deepest, Solid, QueryTriggerInteraction.Ignore);
        arrow.lands = Stops(at, Vector3.down, Deepest, first, out RaycastHit ground, out Rigidbody body);
        arrow.down = arrow.fallen + (arrow.lands ? at.y - ground.point.y : Deepest);
        quiver.on[i] = body != null ? ground.collider.transform : null;
    }

    /// <summary>What a trap's arrow does to the scout it hits: it sticks in them, and pushes them on its way.</summary>
    private static void Hurt(Character scout, Vector3 at)
    {
        if (scout.data.dead)
        {
            return;
        }
        Hits++;
        scout.refs.afflictions.AddArrow(at, Vector3.up);
        float push = here != null && here.trap != null ? here.trap.knockback : 30f;
        scout.AddForceAtPosition(Vector3.down * push * (Rules.Enabled(Lvl.Hazards) ? 2f : 1f), at, 400f);
    }

    internal static void Announce() => Announcement.Show("ARROWS RAIN DOWN", "ДОЖДЬ ИЗ СТРЕЛ", Colour, Fanfare(), FanfareVolume);

    /// <summary>The trumpets; without them it is announced with the game's own sound. Read once, ahead of the climb (<see cref="WarmUp"/>) or as the scouts come to the Citadel.</summary>
    internal static AudioClip Fanfare()
    {
        if (fanfare == null && !fanfareFailed)
        {
            try
            {
                fanfare = ClimbingChalkItem.ReadWav(ClimbingChalkModel.Resource(FanfareResource), "UltimateAscent Fanfare");
            }
            catch (Exception ex)
            {
                fanfareFailed = true;
                Plugin.Log.LogError("The fanfare of the rain of arrows could not be loaded: " + ex.Message);
            }
        }
        return fanfare;
    }

    /// <summary>Each wave is heard once, from the nearest section it comes out of: the sound of a trap's shot.</summary>
    private static void Sound()
    {
        if (here == null || here.trap == null || here.trap.shotSFX == null)
        {
            return;
        }
        foreach (SFX_Instance sound in here.trap.shotSFX)
        {
            if (sound != null)
            {
                sound.Play(soundFrom);
            }
        }
    }

    /// <summary>The looks begun in this frame are answered while the other processors work on them, and are all in before it is drawn.</summary>
    private static void Late()
    {
        if (work == Work.Down)
        {
            downs.Wait();
            work = Work.Landed;
        }
        else if (work == Work.Up)
        {
            ups.Wait();
            work = Work.None;
            SetOff();
        }
        if (stepping.Count > 0)
        {
            steps.Wait();
            Meet();
            stepping.Clear();
        }
    }

    [DefaultExecutionOrder(20000)]
    private sealed class LastInTheFrame : MonoBehaviour
    {
        private void LateUpdate()
        {
            long started = System.Diagnostics.Stopwatch.GetTimestamp();
            try
            {
                Late();
                Milliseconds += (System.Diagnostics.Stopwatch.GetTimestamp() - started) * 1000.0 / System.Diagnostics.Stopwatch.Frequency;
            }
            catch (Exception ex)
            {
                Plugin.Log.LogError($"A wave of the rain of arrows went wrong: {ex}");
                ups.Clear();
                downs.Clear();
                steps.Clear();
                stepping.Clear();
                falls.Clear();
                work = Work.None;
            }
        }
    }

    /// <summary>Dice that fall the same in every game.</summary>
    internal struct Dice
    {
        private ulong state;

        internal Dice(int seed, int rain, int x, int z)
        {
            state = unchecked((ulong)(uint)seed * 0x9E3779B97F4A7C15UL ^ (ulong)(uint)rain * 0xC2B2AE3D27D4EB4FUL ^ (ulong)(uint)x * 0x165667B19E3779F9UL ^ (ulong)(uint)z * 0xD6E8FEB86659FD93UL);
            Next();
        }

        private ulong Next()
        {
            unchecked
            {
                ulong mixed = state += 0x9E3779B97F4A7C15UL;
                mixed = (mixed ^ (mixed >> 30)) * 0xBF58476D1CE4E5B9UL;
                mixed = (mixed ^ (mixed >> 27)) * 0x94D049BB133111EBUL;
                return mixed ^ (mixed >> 31);
            }
        }

        /// <summary>From 0 up to, not including, this.</summary>
        internal int Below(int most) => (int)((Next() >> 32) * (ulong)most >> 32);

        /// <summary>From 0 to 1.</summary>
        internal float Value => (Next() >> 40) / 16777216f;

        /// <summary>From -1 to 1.</summary>
        internal float Swing => Value * 2f - 1f;
    }
}
