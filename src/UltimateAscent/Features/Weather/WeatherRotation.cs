using System;
using HarmonyLib;
using UltimateAscent.Core;
using UnityEngine;
using Random = UnityEngine.Random;

namespace UltimateAscent.Features.Weather;

/// <summary>Ascent 25's weather that takes turns. (The storm is the snowstorm, by day a sandstorm.)</summary>
internal enum WeatherKind
{
    Rain,
    Storm,
    Wind,
    Fog
}

/// <summary>
/// Ascent 25: the rain, the storm, the wind and the fog take turns (the user's rules, 2026-12-29). As soon as none of them is there any more, one
/// time in four after a pause of 15 s, the host draws the next one. How likely each is starts out as its rarity; whenever one comes, it gets
/// 10-15 % less likely than it was, and the others likelier: the longer one has not come, the better its chance. None comes again before its
/// cooldown is over, which after every third time one has come is four times as long, once.
/// <para>As one comes, it is settled whether a second one joins it, and when: half the time, at any moment while it lasts. There are never more than
/// two. If the two are there together for more than 6 s, no other joins the one that lasts longer, and after it none comes for 30 s. Otherwise
/// another may join it once it is alone, as likely as before.</para>
/// <para>In the first 25 s after the scouts wake up (<see cref="WeatherGrace"/>) and after they light a campfire there is none (the user's, 2027-01-01, as
/// are both pauses): what is there as the fire is lit ends then.</para>
/// <para>Each lasts as long as in the game where it is at home (the rain in the Tropics, the storm in the Alps, the wind in the Roots, the fog in the
/// Gloom), elsewhere mostly less. What there is in one place only follows its own rules and does not count here: the Citadel's rain of arrows and
/// the Kiln's hot ash. Neither do the tornadoes and the eruptions, which are always about. From the Caldera and the Gloom on, the wind and the
/// storm still never blow together. Where a custom run has one of them switched off, its turns are calm.</para>
/// <para>Shared as one room property: what is there, since when and for how long, by the clock all players share, and all that another host needs to
/// go on. So late joiners, and players who missed a message, have the same weather.</para>
/// </summary>
internal static class WeatherRotation
{
    private const string RoomKey = Net.Prefix + "wx.turns";
    private const int Kinds = 4;

    /// <summary>How likely each is at first, against the others (percent).</summary>
    internal static readonly float[] Rarity = { 35f, 25f, 20f, 20f };

    /// <summary>By so much of what it was one's chance falls as it comes.</summary>
    internal const float LosesFrom = 0.10f, LosesTo = 0.15f;

    /// <summary>For so long after it is over, one does not come again (seconds).</summary>
    internal static readonly float[] Cooldown = { 10f, 15f, 20f, 20f };

    /// <summary>After every third time one has come, its cooldown is so many times as long, this once.</summary>
    internal const int LongEvery = 3;
    internal const float LongCooldown = 4f;

    /// <summary>How long each lasts (seconds), and where it is at home.</summary>
    internal static readonly Vector2[] Usual = { new Vector2(15f, 30f), new Vector2(15f, 20f), new Vector2(7f, 15f), Vector2.one * GloomUpperFog.SecondsElsewhere };
    internal static readonly Vector2[] AtHome = { new Vector2(20f, 40f), new Vector2(15f, 25f), new Vector2(7.5f, 15f), Vector2.one * GloomUpperFog.Seconds };
    internal static readonly Place[] Home = { Place.Tropics, Place.Alpine, Place.Roots, Place.Gloom };

    /// <summary>How likely a second one joins the one that is there.</summary>
    internal const float JoinChance = 0.5f;

    /// <summary>Two that are there together for longer than this bring a rest of so long after them (seconds).</summary>
    internal const float TogetherLong = 6f, Rest = 30f;

    /// <summary>How likely there is a pause between two of them, and how long it is (seconds).</summary>
    internal const float PauseChance = 0.25f, Pause = 15f;

    /// <summary>Two that are over within this long of each other end together: none joins the later one any more (seconds).</summary>
    internal const float SameTime = 2f;

    /// <summary>For the tests: none begins by itself.</summary>
    internal static bool Held;

    private sealed class State
    {
        internal string run;

        /// <summary>When each came last, for how long (0: it has not come in this climb yet) and which way it blows (1 or -1).</summary>
        internal double[] began = new double[Kinds];
        internal float[] lasts = new float[Kinds];
        internal int[] way = new int[Kinds];
        internal float[] chance = (float[])Rarity.Clone();

        /// <summary>How often each has come in this climb.</summary>
        internal int[] times = new int[Kinds];

        /// <summary>From when on the next one may come, all before it being over; and when another joins the one that is there (NaN: none does).</summary>
        internal double next;
        internal double joins = double.NaN;
    }

    private static State state;
    private static object received;

    internal static void Reset()
    {
        state = null;
        received = null;
    }

    /// <summary>
    /// How long ago one came the last time, for how long, and which way it blows (false: it has not come in this climb yet). It is there while
    /// <paramref name="into"/> is less than <paramref name="lasts"/>.
    /// </summary>
    internal static bool Last(WeatherKind kind, out float into, out float lasts, out int way)
    {
        int i = (int)kind;
        bool came = state != null && state.lasts[i] > 0f && state.run == Net.RunKey;
        into = came ? Mathf.Max(0f, (float)Net.Since(state.began[i])) : 0f;
        lasts = came ? state.lasts[i] : 0f;
        way = came ? state.way[i] : 1;
        return came;
    }

    /// <summary>Called every frame: the host sees to what comes next, the others read it.</summary>
    internal static void Tick()
    {
        string run = Rules.Enabled(Lvl.AllWeather) ? Net.RunKey : null;
        if (run == null)
        {
            return;
        }
        if (!Rules.IsHost || state == null || state.run != run)
        {
            Receive();
        }
        // While the scouts rest at one of True Final Ascent's Builder's rest stops, or by a campfire just lit in its Apocalypse, none begins (as TFA
        // holds the game's storms, and its own weathers).
        if (!Rules.IsHost || Held || !A25_AllWeather.DrivesVanillaWeather || !Map.Ready || WeatherGrace.Blocking || Compat.Tfa.RestPaused)
        {
            return;
        }
        if (state == null || state.run != run)
        {
            state = new State { run = run, next = Net.Clock };
        }
        if (Net.Since(state.next) >= 0.0)
        {
            Next();
        }
        else if (Net.Since(state.joins) >= 0.0)
        {
            Join();
        }
    }

    /// <summary>The next one, now that none is there.</summary>
    private static void Next()
    {
        // (While all four have their cooldown, it is tried again: then it is the first that may come.)
        if (!Draw(null, out WeatherKind kind))
        {
            return;
        }
        float lasts = Come(kind);
        state.joins = Random.value < JoinChance ? Net.Clock + Random.Range(0f, lasts) : double.NaN;
        state.next = Net.Clock + lasts + PauseAfter();
        Share(Came(kind));
    }

    /// <summary>Another one, while one is there.</summary>
    private static void Join()
    {
        WeatherKind? there = null;
        float left = 0f;
        for (int i = 0; i < Kinds; i++)
        {
            if (!Last((WeatherKind)i, out float into, out float whole, out _) || into >= whole)
            {
                continue;
            }
            if (there != null)
            {
                // The first of the two is over in the next frame.
                return;
            }
            there = (WeatherKind)i;
            left = whole - into;
        }
        // (While all the others have their cooldown, it is tried again until this one is over.)
        if (there == null || !Draw(there, out WeatherKind kind))
        {
            return;
        }
        float lasts = Come(kind), together = Mathf.Min(left, lasts), alone = Mathf.Max(left, lasts) - together;
        bool rest = together > TogetherLong;
        state.joins = !rest && alone >= SameTime && Random.value < JoinChance ? Net.Clock + together + Random.Range(0f, alone) : double.NaN;
        state.next = Net.Clock + together + alone + (rest ? Rest : PauseAfter());
        Share(Came(kind));
    }

    /// <summary>A campfire has just been lit: the host ends what is there, and none comes for 25 s, or until the rest after two that were together for long is over.</summary>
    internal static void CampfireLit()
    {
        string run = Rules.IsHost && Rules.Enabled(Lvl.AllWeather) ? Net.RunKey : null;
        if (run == null)
        {
            return;
        }
        if (state == null || state.run != run)
        {
            state = new State { run = run, next = Net.Clock };
        }
        int there = 0;
        float left = 0f, together = float.MaxValue;
        for (int i = 0; i < Kinds; i++)
        {
            if (Last((WeatherKind)i, out float into, out float lasts, out _) && into < lasts)
            {
                there++;
                left = Mathf.Max(left, lasts - into);
                together = Mathf.Min(together, into);
                // (Nothing at all would mean that it has not come in this climb yet.)
                state.lasts[i] = Mathf.Max(into, 0.001f);
            }
        }
        // The pause already settled for after them begins now. (Not the rest, if the two have not been together for long enough yet.)
        double pause = there == 2 && together <= TogetherLong ? 0.0 : -Net.Since(state.next) - left;
        state.joins = double.NaN;
        state.next = Net.Clock + Math.Max(WeatherGrace.Seconds, pause);
        Share($"a campfire has been lit, {there} ended");
    }

    /// <summary>To a player who joins, and as a saved climb goes on, the game tells of a fire that burns already; and a Portable Stove burns from the start.</summary>
    [HarmonyPatch(typeof(Campfire), nameof(Campfire.Light_Rpc))]
    private static class FireIsLit
    {
        private static void Postfix(bool updateSegment)
        {
            if (updateSegment)
            {
                CampfireLit();
            }
        }
    }

    private static float PauseAfter() => Random.value < PauseChance ? Pause : 0f;

    /// <summary>One of those that may come now, by their chances (false: none may).</summary>
    private static bool Draw(WeatherKind? with, out WeatherKind kind)
    {
        float all = 0f;
        for (int i = 0; i < Kinds; i++)
        {
            all += MayCome((WeatherKind)i, with) ? state.chance[i] : 0f;
        }
        float at = Random.Range(0f, all);
        kind = default;
        for (int i = 0; i < Kinds && at >= 0f; i++)
        {
            if (MayCome((WeatherKind)i, with))
            {
                kind = (WeatherKind)i;
                at -= state.chance[i];
            }
        }
        return all > 0f;
    }

    private static bool MayCome(WeatherKind kind, WeatherKind? with)
    {
        bool apart = (kind == WeatherKind.Wind && with == WeatherKind.Storm || kind == WeatherKind.Storm && with == WeatherKind.Wind)
            && A25_AllWeather.UpperMountain(Map.CurrentPlace);
        return !apart && (!Last(kind, out float into, out float lasts, out _) || into >= lasts + CooldownNow((int)kind));
    }

    /// <summary>How long one does not come again after the last time it came (seconds).</summary>
    private static float CooldownNow(int i) => Cooldown[i] * (state.times[i] > 0 && state.times[i] % LongEvery == 0 ? LongCooldown : 1f);

    /// <summary>It comes now, and gives a little of its chance to the others, by their rarity. Returns how long it lasts.</summary>
    private static float Come(WeatherKind kind)
    {
        int i = (int)kind;
        Vector2 range = IsAtHome(kind) ? AtHome[i] : Usual[i];
        state.began[i] = Net.Clock;
        state.lasts[i] = Random.Range(range.x, range.y);
        state.way[i] = Random.value < 0.5f ? 1 : -1;
        state.times[i]++;
        float loses = state.chance[i] * Random.Range(LosesFrom, LosesTo);
        for (int o = 0; o < Kinds; o++)
        {
            state.chance[o] += o == i ? -loses : loses * Rarity[o] / (100f - Rarity[i]);
        }
        return state.lasts[i];
    }

    /// <summary>One is at home where the scouts are now. (The stairs up to the Citadel are no longer the Gloom, once all of them have reached them.)</summary>
    private static bool IsAtHome(WeatherKind kind) => Map.CurrentPlace == Home[(int)kind]
        && (kind != WeatherKind.Fog || Character.AllCharacters.Exists(scout => scout != null && !scout.isBot && !scout.data.dead && !GloomStairs.Reached(scout)));

    private static string Came(WeatherKind kind) => $"{kind} for {state.lasts[(int)kind]:0.0} s, its cooldown {CooldownNow((int)kind):0} s";

    private static void Share(string news)
    {
        object[] value =
        {
            state.run, (double[])state.began.Clone(), (float[])state.lasts.Clone(), (int[])state.way.Clone(), (float[])state.chance.Clone(), state.next, state.joins,
            (int[])state.times.Clone()
        };
        received = value;
        Net.SetRoom(RoomKey, value);
        Plugin.Debug($"Ascent 25 weather: {news}; {(double.IsNaN(state.joins) ? "none joins" : $"another joins in {-Net.Since(state.joins):0.0} s")}, the next comes in {-Net.Since(state.next):0.0} s.");
    }

    private static void Receive()
    {
        object value = Net.GetRoom(RoomKey);
        if (value == null || ReferenceEquals(value, received))
        {
            return;
        }
        received = value;
        if (value is object[] d && d.Length == 8 && d[0] is string run && d[1] is double[] began && d[2] is float[] lasts && d[3] is int[] way && d[4] is float[] chance
            && d[5] is double next && d[6] is double joins && d[7] is int[] times && began.Length == Kinds && lasts.Length == Kinds && way.Length == Kinds
            && chance.Length == Kinds && times.Length == Kinds
            && Array.TrueForAll(began, Net.Finite) && Net.Finite(next))
        {
            state = new State
            {
                run = run, began = (double[])began.Clone(), lasts = (float[])lasts.Clone(), way = (int[])way.Clone(), chance = (float[])chance.Clone(), next = next, joins = joins,
                times = (int[])times.Clone()
            };
        }
    }
}
