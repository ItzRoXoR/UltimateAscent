using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using Photon.Pun;
using UltimateAscent.Core;
using UltimateAscent.Features;
using UltimateAscent.Features.Weather;
using UnityEngine;
using Zorro.Core;

namespace UltimateAscent.SmokeTest;

/// <summary>
/// "-Only turns" (25): ascent 25's weather takes turns by the user's rules (2026-12-29). The mod's own code runs through hundreds of hours in every
/// place of the mountain, the room's clock wound on by hand, and each rule is checked on all that came, and on campfires lit at any moment.
/// "-Only firecalm" (25): the calm after waking up, and after real campfires, in the game itself.
/// </summary>
internal sealed partial class Runner
{
    private static readonly string[] TurnNames = { "rain", "snow", "wind", "fog" };

    /// <summary>The user's numbers of 2027-01-01: none comes for so long after two that were there together for more than 6 s, now and then between two others, and after waking up or lighting a campfire.</summary>
    private const double AfterTwo = 30.0, NowAndThen = 15.0, FireCalm = 25.0;

    private static WeatherRotation.State Turns()
    {
        if (WeatherRotation.state == null || WeatherRotation.state.run != Net.RunKey)
        {
            WeatherRotation.state = new WeatherRotation.State { run = Net.RunKey, next = Net.Clock };
        }
        return WeatherRotation.state;
    }

    /// <summary>
    /// One of ascent 25's storms ("rain", "snow", "wind") or its fog there for so long from now on (or since a while), or over; none begins by itself any
    /// more until <see cref="TurnsGoOn"/>.
    /// </summary>
    private static void Blow(string which, bool blows, float seconds, float ago = 0f)
    {
        WeatherRotation.Held = true;
        WeatherRotation.State turns = Turns();
        int i = Array.IndexOf(TurnNames, which);
        float into = (float)Net.Since(turns.began[i]);
        if (blows)
        {
            turns.began[i] = Net.Clock - ago;
            turns.lasts[i] = seconds;
            turns.way[i] = 1;
        }
        else if (into < turns.lasts[i])
        {
            // It ends here.
            turns.lasts[i] = Mathf.Max(into, 0.001f);
        }
    }

    private static void AllCalm()
    {
        foreach (string which in TurnNames)
        {
            Blow(which, false, 0f);
        }
    }

    /// <summary>The weather by itself again, from its beginning.</summary>
    private static void TurnsGoOn()
    {
        Net.SetRoom(WeatherRotation.RoomKey, null);
        WeatherRotation.Reset();
        WeatherRotation.Held = false;
    }

    /// <summary>The fog is the next to come, now, by the mod's own draw (all the chance there is).</summary>
    private static void FogIsNext()
    {
        WeatherRotation.state = new WeatherRotation.State { run = Net.RunKey, next = Net.Clock, chance = new[] { 0f, 0f, 0f, 100f } };
        WeatherRotation.Held = false;
    }

    /// <summary>The next one is due, and does not come all the same (as while the scouts rest in True Final Ascent's climbs).</summary>
    private static bool NextWaits()
    {
        WeatherRotation.State due = WeatherRotation.state = new WeatherRotation.State { run = Net.RunKey, next = Net.Clock - 1.0 };
        WeatherRotation.Held = false;
        WeatherRotation.Tick();
        bool waits = ReferenceEquals(WeatherRotation.state, due) && due.lasts.All(seconds => seconds == 0f);
        TurnsGoOn();
        return waits;
    }

    private sealed class Turn
    {
        internal int kind;
        internal double from, to;
        internal float[] before, after;
    }

    private IEnumerator TurnsCheck()
    {
        if (!Rules.Enabled(Lvl.AllWeather))
        {
            Info("the weather's turns are skipped", $"testing ascent {target}");
            yield break;
        }
        while (WeatherGrace.Blocking)
        {
            yield return null;
        }
        Harmony clock = new Harmony("UltimateAscent.SmokeTest.turns");
        clock.CreateClassProcessor(typeof(ClockShift)).Patch();
        int[] cool = { 10, 15, 20, 20 };
        (Place place, double hours)[] places =
        {
            (Place.Shore, 100), (Place.Tropics, 60), (Place.Roots, 60), (Place.Alpine, 60), (Place.Mesa, 60), (Place.Caldera, 60), (Place.Gloom, 60), (Place.Kiln, 60), (Place.Citadel, 60), (Place.Peak, 60)
        };
        double longestFrame = 0.0;
        try
        {
            foreach ((Place place, double hours) in places)
            {
                TurnsGoOn();
                List<Turn> all = new List<Turn>();
                double begins = Net.Clock, ends = begins + hours * 3600.0;
                float[] chance = { 35f, 25f, 20f, 20f };
                while (Net.Clock < ends)
                {
                    // (The mod asks where the scouts are once a frame. Between two of these it must not draw by itself, where the scout really is.)
                    _ = Map.CurrentPlace;
                    Map.placeCached = place;
                    WeatherRotation.Held = false;
                    for (int i = 0; i < 1500 && Net.Clock < ends; i++)
                    {
                        WeatherRotation.State had = WeatherRotation.state;
                        double[] began = had != null ? (double[])had.began.Clone() : new double[4];
                        WeatherRotation.Tick();
                        WeatherRotation.State now = WeatherRotation.state;
                        for (int k = 0; k < 4; k++)
                        {
                            if (now.lasts[k] > 0f && now.began[k] != began[k])
                            {
                                all.Add(new Turn { kind = k, from = now.began[k], to = now.began[k] + now.lasts[k], before = chance, after = (float[])now.chance.Clone() });
                                chance = (float[])now.chance.Clone();
                            }
                        }
                        ClockShift.By += ToTheNext(now);
                    }
                    WeatherRotation.Held = true;
                    // (The time a frame takes does not count: else what is due in it comes that much later.)
                    double at = Net.Clock;
                    yield return null;
                    longestFrame = Math.Max(longestFrame, Net.Clock - at);
                    ClockShift.By += at - Net.Clock;
                }
                TurnsWereRight(place, all, cool, (ends - begins) / 600.0, all.Count > 0 && all[0].from - begins < 0.1);
            }

            foreach (Place place in new[] { Place.Shore, Place.Gloom })
            {
                yield return TurnsByTheFire(place, 60.0);
            }

            // Another host goes on where this one stopped: all it needs is in the room.
            TurnsGoOn();
            for (int i = 0; i < 400; i++)
            {
                WeatherRotation.Tick();
                ClockShift.By += 0.25;
            }
            WeatherRotation.State mine = WeatherRotation.state;
            WeatherRotation.Reset();
            WeatherRotation.Receive();
            Info("the longest frame meanwhile, left out of the clock", $"{longestFrame * 1000.0:0} ms");
            WeatherRotation.State theirs = WeatherRotation.state;
            Check("another host goes on with the same turns: all it needs is shared (25)", theirs != null && !ReferenceEquals(mine, theirs) && theirs.run == mine.run && theirs.began.SequenceEqual(mine.began) && theirs.lasts.SequenceEqual(mine.lasts)
                && theirs.way.SequenceEqual(mine.way) && theirs.chance.SequenceEqual(mine.chance) && theirs.times.SequenceEqual(mine.times) && theirs.times.Sum() > 3 && theirs.next == mine.next && theirs.joins.Equals(mine.joins),
                theirs == null ? "nothing in the room" : $"chances {string.Join("/", theirs.chance.Select(c => c.ToString("0.0")))}, came {string.Join("/", theirs.times)} times");
        }
        finally
        {
            ClockShift.By = 0.0;
            clock.UnpatchSelf();
            TurnsGoOn();
        }
    }

    /// <summary>How far to wind the clock on: to shortly before the next thing that is due, and there in steps of a frame.</summary>
    private static double ToTheNext(WeatherRotation.State now)
    {
        double due = -Net.Since(now.next), joins = -Net.Since(now.joins);
        due = joins >= 0.0 && joins < due ? joins : due;
        for (int k = 0; k < 4 && joins < 0.0; k++)
        {
            // (A second one was due and none could come: it is the first whose cooldown is over.)
            double free = WeatherRotation.CooldownNow(k) - Net.Since(now.began[k] + now.lasts[k]);
            due = free > 0.0 && free < due ? free : due;
        }
        return due > 0.05 ? due - 0.02 : 0.015;
    }

    /// <summary>
    /// Campfires lit at any moment of hours of weather, now and then two shortly after each other: what is there ends at once, and none comes for 25 s, or until the
    /// 30 s after two that were there together for more than 6 s are over. All of it is reckoned here anew, from what came and when.
    /// </summary>
    private IEnumerator TurnsByTheFire(Place place, double hours)
    {
        const double Near = 0.03;
        TurnsGoOn();
        int[] cool = { 10, 15, 20, 20 }, times = new int[4];
        double[] to = { -1e9, -1e9, -1e9, -1e9 }, again = { -1e9, -1e9, -1e9, -1e9 };
        // From when to when the last two were together in the weather that was there last (not a number: there was no second one); when a fire was lit, and the next may come after it.
        double pairFrom = double.NaN, pairTo = double.NaN, lit = double.NaN, due = double.NaN, ends = Net.Clock + hours * 3600.0, lights = Net.Clock + 40.0;
        int fires = 0, came = 0, still = 0, unshared = 0, tooSoon = 0, rests = 0, cooling = 0;
        int[] found = new int[3];
        double soonest = 1e9, latest = 0.0;
        List<string> odds = new List<string>();
        while (Net.Clock < ends)
        {
            _ = Map.CurrentPlace;
            Map.placeCached = place;
            WeatherRotation.Held = false;
            for (int i = 0; i < 1500 && Net.Clock < ends; i++)
            {
                double at = Net.Clock;
                if (at >= lights)
                {
                    lights = at + 5.0 - 200.0 * Math.Log(Math.Max(1e-6, 1.0 - UnityEngine.Random.value));
                    int there = to.Count(end => end > at);
                    bool rest = Math.Min(at, pairTo) - pairFrom > 6.0;
                    double over = Math.Min(at, to.Max());
                    WeatherRotation.CampfireLit();
                    fires++;
                    found[Math.Min(2, there)]++;
                    for (int k = 0; k < 4; k++)
                    {
                        if (to[k] > at)
                        {
                            to[k] = at;
                            again[k] = at + cool[k] * (times[k] % 3 == 0 ? 4 : 1);
                        }
                        still += WeatherRotation.Last((WeatherKind)k, out float into, out float lasts, out _) && into < lasts ? 1 : 0;
                    }
                    WeatherRotation.State told = WeatherRotation.state;
                    object[] room = Net.GetRoom(WeatherRotation.RoomKey) as object[];
                    unshared += room != null && ((float[])room[2]).SequenceEqual(told.lasts) && ((double[])room[1]).SequenceEqual(told.began) && (double)room[5] == told.next && double.IsNaN((double)room[6]) ? 0 : 1;
                    lit = at;
                    due = Math.Max(at + FireCalm, rest ? over + AfterTwo : 0.0);
                    rests += rest && over + AfterTwo > at + FireCalm + Near ? 1 : 0;
                    pairTo = Math.Min(at, pairTo);
                }
                double[] began = WeatherRotation.state != null ? (double[])WeatherRotation.state.began.Clone() : new double[4];
                WeatherRotation.Tick();
                WeatherRotation.State now = WeatherRotation.state;
                for (int k = 0; k < 4; k++)
                {
                    if (now.lasts[k] <= 0f || now.began[k] == began[k])
                    {
                        continue;
                    }
                    double from = now.began[k], end = from + now.lasts[k], other = to.Max();
                    came++;
                    tooSoon += from < again[k] - Near ? 1 : 0;
                    if (!double.IsNaN(due))
                    {
                        // The first one after the fire. (While all four have their cooldown it is the first of them that may.)
                        double first = Math.Max(due, again.Min());
                        cooling += first > due + Near ? 1 : 0;
                        soonest = Math.Min(soonest, from - lit);
                        latest = Math.Max(latest, from - lit);
                        if (Math.Abs(from - first) > Near)
                        {
                            odds.Add($"{from - lit:0.00} s after the fire instead of {first - lit:0.00}");
                        }
                        due = double.NaN;
                    }
                    pairFrom = other > from ? from : double.NaN;
                    pairTo = other > from ? Math.Min(other, end) : double.NaN;
                    to[k] = end;
                    again[k] = end + cool[k] * (++times[k] % 3 == 0 ? 4 : 1);
                }
                ClockShift.By += Math.Min(ToTheNext(now), Math.Max(0.0, lights - Net.Clock) + 0.0001);
            }
            WeatherRotation.Held = true;
            double before = Net.Clock;
            yield return null;
            ClockShift.By += before - Net.Clock;
        }
        Check($"a campfire that is lit ends the weather and brings 25 s of calm, {place} (25)", fires > 500 && found.All(count => count > 20) && rests > 20 && still == 0 && unshared == 0 && tooSoon == 0 && odds.Count == 0 && soonest > FireCalm - Near,
            $"{fires} fires in {hours:0} hours, {came} turns; lit with none there {found[0]} times, with one {found[1]}, with two {found[2]}; still there afterwards {still}; the next came {soonest:0.00} to {latest:0.0} s after the fire, {rests} times later than 25 s for the 30 s "
            + $"after two, {cooling} times as all four had their cooldown; at another time than it should {odds.Count}{(odds.Count > 0 ? $" ({string.Join("; ", odds.Take(5))})" : "")}; before its cooldown was over {tooSoon}; not as shared {unshared}");
    }

    /// <summary>
    /// "-Only firecalm" (25): no weather in the first 25 s after waking up, and after campfires lit as the game lights them, by what the game itself shows: each
    /// storm's own state, and the fog as drawn. A Portable Stove brings no calm, and the eruptions keep to their 30 s after waking up.
    /// </summary>
    private IEnumerator FireCalmCheck()
    {
        if (!Rules.Enabled(Lvl.AllWeather))
        {
            Info("the calm by the fire is skipped", $"testing ascent {target}");
            yield break;
        }
        Character local = Local;
        Protect(true);
        yield return UntilUp(local);
        yield return Until("ascent 25's storms", 30f, () => A25_AllWeather.chosen.Count == 3);
        WindChillZone[] zones = new[] { "RainStorm", "SnowStorm", "WindStorm" }.Select(name => A25_AllWeather.chosen.First(zone => zone.name == name)).ToArray();
        bool[] There() => zones.Select(zone => zone.windActive).Append(GloomUpperFog.Drawn > 0f).ToArray();
        // What was there is over after so long, and the next one (which) is seen after so long.
        double[] over = new double[4];
        double came = double.NaN;
        int which = -1;
        IEnumerator TheNext(double since, float most)
        {
            bool[] was = There();
            over = was.Select(there => there ? double.NaN : 0.0).ToArray();
            came = double.NaN;
            while (Net.Since(since) < most && double.IsNaN(came))
            {
                yield return null;
                bool[] there = There();
                for (int k = 0; k < 4; k++)
                {
                    if (was[k] && !there[k])
                    {
                        over[k] = Net.Since(since);
                    }
                    else if (!was[k] && there[k])
                    {
                        came = Net.Since(since);
                        which = k;
                    }
                }
                was = there;
            }
        }
        // One there from now on, its end and what comes after it settled as the mod does; the fog joins it, if asked, by the mod's own draw.
        void Only(WeatherKind kind, float seconds, bool fogJoins)
        {
            double now = Net.Clock;
            WeatherRotation.State turns = new WeatherRotation.State { run = Net.RunKey, next = now + seconds, joins = fogJoins ? now : double.NaN };
            turns.chance = fogJoins ? new[] { 0f, 0f, 0f, 100f } : turns.chance;
            turns.began[(int)kind] = now;
            turns.lasts[(int)kind] = seconds;
            turns.way[(int)kind] = turns.times[(int)kind] = 1;
            WeatherRotation.state = turns;
            WeatherRotation.Held = false;
        }
        MapHandler map = Singleton<MapHandler>.Instance;
        Campfire Ahead()
        {
            GameObject part = map.segments[map.currentSegment].segmentCampfire;
            return part != null && part.activeInHierarchy ? part.GetComponentsInChildren<Campfire>().FirstOrDefault(fire => fire.state == Campfire.FireState.Off) : null;
        }
        HeldWeather.Hold(false);
        HeldWeather.NoTornado();
        try
        {
            // The climb's start, once more for the weather.
            TurnsGoOn();
            WeatherGrace.Reset();
            yield return Until("the scouts being awake", 5f, () => WeatherGrace.known);
            double awake = WeatherGrace.start, erupts = double.NaN;
            StartCoroutine(Erupts());
            IEnumerator Erupts()
            {
                while (!StrayEruptions.Wanted && Net.Since(awake) < 45.0)
                {
                    yield return null;
                }
                erupts = Net.Since(awake);
                StrayEruptions.Held = true;
            }
            yield return TheNext(awake, 40f);
            Check("the first weather comes 25 s after waking up (25)", came > FireCalm - 0.01 && came < FireCalm + 0.5, $"{(double.IsNaN(came) ? "none" : TurnNames[which])} after {came:0.00} s");
            for (float until = Time.time + 10f; Time.time < until && double.IsNaN(erupts);)
            {
                yield return null;
            }
            Check("the eruptions still wait for the first 30 s (25)", erupts > 29.99 && erupts < 30.5, $"after {erupts:0.00} s");

            foreach (bool two in new[] { false, true })
            {
                yield return Until("a campfire that is not lit yet", 60f, () => Ahead() != null && !Piecemeal.Busy && !SmoothArrival.Busy);
                Campfire fire = Ahead();
                if (fire == null)
                {
                    Fail("a campfire to light", $"in the {Map.CurrentPlace}");
                    yield break;
                }
                yield return WarpOnto(fire.transform.position + Vector3.back * 1.6f + Vector3.up * 1.2f);
                yield return new WaitForSeconds(1f);
                string where = Map.CurrentPlace.ToString();
                Only(WeatherKind.Rain, 60f, two);
                yield return new WaitForSeconds(two ? 8f : 2f);
                if (!two)
                {
                    GameObject stove = PhotonNetwork.InstantiateRoomObject("PortableStovetop_Placed", GroundUnder(local.Center + local.data.lookDirection_Flat * 1.5f), Quaternion.identity, 0);
                    yield return new WaitForSeconds(1.5f);
                    Campfire grill = stove != null ? stove.GetComponentInChildren<Campfire>() : null;
                    Check("setting up a Portable Stove ends no weather (25)", grill != null && grill.Lit && There()[0], $"it burns {grill != null && grill.Lit}, the rain is there {There()[0]}");
                    if (stove != null)
                    {
                        PhotonNetwork.Destroy(stove);
                    }
                }
                bool[] there = There();
                Screenshot("firecalm-" + (two ? "two" : "one") + "-before");
                yield return null;
                double lit = Net.Clock;
                fire.Interact_CastFinished(local);
                StartCoroutine(Picture());
                IEnumerator Picture()
                {
                    yield return new WaitForSeconds(6f);
                    Screenshot("firecalm-" + (two ? "two" : "one") + "-after");
                }
                yield return TheNext(lit, 50f);
                double calm = two ? AfterTwo : FireCalm;
                Check(two ? "lighting a campfire ends the rain and the fog, and none comes for 30 s, as the two had been there together for 8 s (25)" : "lighting a campfire ends the rain, and none comes for 25 s (25)",
                    fire.Lit && there[0] && there[3] == two && !there[1] && !there[2] && over[0] < 0.3 && over[3] < (two ? 3.2 : 0.01) && came > calm - 0.01 && came < calm + 0.6,
                    $"at the {where}'s campfire, lit {fire.Lit}; there before: {string.Join(" and ", TurnNames.Where((name, k) => there[k]))}; the rain over after {over[0]:0.00} s, the fog after {over[3]:0.00} s; the next, {(double.IsNaN(came) ? "none" : TurnNames[which])}, after {came:0.00} s");
                AllCalm();
            }
        }
        finally
        {
            TurnsGoOn();
            HeldWeather.Hold(true);
            Protect(true);
        }
    }

    /// <summary>Every rule on all that came in one place.</summary>
    private void TurnsWereRight(Place place, List<Turn> all, int[] cool, double tens, bool atOnce)
    {
        const double Near = 0.03;
        bool above = A25_AllWeather.UpperMountain(place);
        int tooSoon = 0, wrongLength = 0, wrongChance = 0, twice = 0;
        // From when on each may come again after this time: its cooldown, after its every third time four times that. And the least it stayed away after those and after the others.
        int[] times = new int[4];
        double[] free = new double[all.Count], again = { -1e9, -1e9, -1e9, -1e9 }, over = { -1e9, -1e9, -1e9, -1e9 }, least = { 1e9, 1e9, 1e9, 1e9 }, leastLong = { 1e9, 1e9, 1e9, 1e9 };
        for (int i = 0; i < all.Count; i++)
        {
            Turn turn = all[i];
            tooSoon += turn.from < again[turn.kind] - Near ? 1 : 0;
            if (times[turn.kind] > 0)
            {
                double[] stayed = times[turn.kind] % 3 == 0 ? leastLong : least;
                stayed[turn.kind] = Math.Min(stayed[turn.kind], turn.from - over[turn.kind]);
            }
            over[turn.kind] = turn.to;
            free[i] = again[turn.kind] = turn.to + cool[turn.kind] * (++times[turn.kind] % 3 == 0 ? 4 : 1);
            twice += i > 0 && all[i - 1].kind == turn.kind ? 1 : 0;
            // (Rain, storm, wind, fog: at home in the Tropics, the Alps, the Roots and the Gloom.)
            Vector2 lasts = place == new[] { Place.Tropics, Place.Alpine, Place.Roots, Place.Gloom }[turn.kind]
                ? new[] { new Vector2(20f, 40f), new Vector2(15f, 25f), new Vector2(7.5f, 15f), new Vector2(25f, 25f) }[turn.kind]
                : new[] { new Vector2(15f, 30f), new Vector2(15f, 20f), new Vector2(7f, 15f), new Vector2(15f, 15f) }[turn.kind];
            wrongLength += turn.to - turn.from < lasts.x - 0.001 || turn.to - turn.from > lasts.y + 0.001 ? 1 : 0;
            float lost = 1f - turn.after[turn.kind] / turn.before[turn.kind];
            bool othersGain = Enumerable.Range(0, 4).All(k => k == turn.kind || turn.after[k] > turn.before[k]);
            wrongChance += lost < 0.0999f || lost > 0.1501f || !othersGain || Mathf.Abs(turn.after.Sum() - 100f) > 0.05f ? 1 : 0;
        }

        // Stretch after stretch of weather: who joined whom, and how long none was there after it.
        int may = 0, nobody = 0, joined = 0, mustNot = 0, windAndStorm = 0, nothing = 0, pauses = 0, rests = 0, odd = 0, waits = 0;
        double longestWait = 0.0, longestCalm = 0.0;
        List<string> odds = new List<string>();
        List<double> moments = new List<double>(), waited = new List<double>();
        double[] mayFrom = { -1e9, -1e9, -1e9, -1e9 };
        // Another than this one may come before then (from the Caldera and the Gloom on, wind and storm never together).
        bool Another(Turn than, double before) => Enumerable.Range(0, 4).Any(k => k != than.kind && !(above && k != 0 && than.kind != 0 && k + than.kind == 3) && mayFrom[k] < before);
        for (int i = 0; i < all.Count;)
        {
            Turn there = all[i];
            mayFrom[there.kind] = free[i++];
            // From when to when that one is (or will be) there by itself.
            double alone = there.from, end = there.to;
            bool asks = true, rest = false;
            while (true)
            {
                bool could = asks && Another(there, end - 0.05), couldAllAlong = asks && Another(there, alone + 0.001);
                may += could ? 1 : 0;
                nobody += asks && !could ? 1 : 0;
                if (i >= all.Count || all[i].from >= end - 0.003)
                {
                    break;
                }
                Turn other = all[i];
                mayFrom[other.kind] = free[i++];
                joined++;
                mustNot += asks ? 0 : 1;
                if (couldAllAlong)
                {
                    moments.Add((other.from - alone) / (end - alone));
                }
                windAndStorm += there.kind + other.kind == 3 && there.kind != 0 && other.kind != 0 ? 1 : 0;
                alone = Math.Min(end, other.to);
                rest = alone - other.from > 6.0;
                there = other.to > end ? other : there;
                end = Math.Max(end, other.to);
                asks = !rest && end - alone >= 2.0;
            }
            if (i < all.Count)
            {
                // (While all four have their cooldown, none can come when one is due: then it is the first that may.)
                double comes = all[i].from, calm = comes - end, soonest = mayFrom.Min();
                if (!(rest ? new[] { AfterTwo } : new[] { 0.0, NowAndThen }).Any(due => Math.Abs(comes - Math.Max(end + due, soonest)) < Near))
                {
                    odd++;
                    odds.Add($"{calm:0.000} s of nothing after {(rest ? "a long" : "no long")} time of two together, the first cooldown over {soonest - end:0.000} s in");
                }
                else if (soonest > end + (rest ? AfterTwo : 0.0) + Near && Math.Abs(comes - soonest) < Near)
                {
                    waits++;
                    waited.Add(calm - (rest ? AfterTwo : 0.0));
                    longestWait = Math.Max(longestWait, waited.Last());
                }
                longestCalm = Math.Max(longestCalm, calm);
                rests += rest ? 1 : 0;
                pauses += !rest && soonest <= end && calm > 2.5 ? 1 : 0;
                nothing += !rest && soonest <= end && calm <= 2.5 ? 1 : 0;
            }
        }

        double[] atATime = new double[5];
        double before = all[0].from;
        int count = 0, most = 0;
        foreach ((double when, int by) in all.SelectMany(t => new[] { (t.from, 1), (t.to, -1) }).OrderBy(e => e.Item1).ThenBy(e => e.Item2))
        {
            atATime[Math.Min(4, count)] += when - before;
            before = when;
            count += by;
            most = Math.Max(most, count);
        }
        double whole = atATime.Sum();
        string table = string.Join("; ", Enumerable.Range(0, 4).Select(k =>
        {
            List<Turn> mine = all.Where(t => t.kind == k).ToList();
            List<double> away = mine.Zip(mine.Skip(1), (a, b) => b.from - a.to).OrderBy(s => s).ToList();
            return $"{(WeatherKind)k} {mine.Count / tens:0.0} times in 10 min, there {100.0 * mine.Sum(t => t.to - t.from) / whole:0} %, away for {away.Average():0} s ({away[away.Count / 20]:0}-{away[away.Count * 19 / 20]:0}, {away.Last():0} at most), its chance {mine.Average(t => t.before[k]):0} % as it comes";
        }));
        Info($"the weather's turns, {place}", $"{all.Count} in {tens / 6.0:0} hours; none {100.0 * atATime[0] / whole:0} %, one {100.0 * atATime[1] / whole:0} %, two {100.0 * atATime[2] / whole:0} % of the time; {table}; the same one twice in a row {100.0 * twice / all.Count:0.0} %; nothing for {longestCalm:0} s at most");
        double paused = 100.0 * pauses / (pauses + nothing), second = 100.0 * joined / may;
        bool longOnce = Enumerable.Range(0, 4).All(k => leastLong[k] > 4 * cool[k] - Near && leastLong[k] < 4 * cool[k] + 6 && least[k] > cool[k] - Near && least[k] < cool[k] + 3);
        Check($"the weather takes turns by the user's rules, {place} (25)", atOnce && most == 2 && tooSoon == 0 && longOnce && wrongLength == 0 && wrongChance == 0 && mustNot == 0 && odd == 0 && (!above || windAndStorm == 0)
            && (above || windAndStorm > 0) && paused > 22.0 && paused < 28.0 && second > 46.0 && second < 54.0,
            $"the first comes at once {atOnce}; at most {most} at a time; before its cooldown was over {tooSoon}; away for at least {string.Join("/", leastLong.Select(s => s.ToString("0.0")))} s after every third time, {string.Join("/", least.Select(s => s.ToString("0.0")))} s after the others; "
            + $"after a stretch nothing {nothing} times, {NowAndThen:0} s {pauses} times ({paused:0.0} %), {AfterTwo:0} s after more than 6 s of two together {rests} times, longer, as all four had their cooldown, {waits} times ({(waits > 0 ? waited.Average() : 0.0):0.0} s on average, {longestWait:0.0} at most), anything else {odd} times{(odds.Count > 0 ? $" ({string.Join("; ", odds.Take(5))})" : "")}; "
            + $"a second one joined {joined} of the {may} times one could ({second:0.0} %), {100.0 * moments.Average():0} % of the way in on average, and none could {nobody} times; joined though it must not {mustNot}; wind and storm together {windAndStorm}; wrong lengths {wrongLength}, wrong chances {wrongChance}");
    }
}
