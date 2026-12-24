using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using BepInEx.Bootstrap;
using HarmonyLib;
using Peak.Afflictions;
using UltimateAscent.Core;
using UltimateAscent.Features;
using UnityEngine;
using Kind = Peak.Afflictions.Affliction.AfflictionType;
using Status = CharacterAfflictions.STATUSTYPE;

namespace UltimateAscent.SmokeTest;

/// <summary>
/// A second lollipop or mushroom while the first one's effect runs starts the effect over (secondhelping), on ascents 1
/// and 17: both lollipops, a Shroomberry's speed boost, the Weird Shroom's glow, and each of them mixed with an Energy
/// Drink. The drinks among themselves are in <see cref="SameDrinkAgain"/>.
/// </summary>
internal sealed partial class Runner
{
    /// <summary>When a timed effect reached the scout.</summary>
    [HarmonyPatch(typeof(CharacterAfflictions), nameof(CharacterAfflictions.AddAffliction))]
    private static class EffectsCame
    {
        internal static readonly List<(float at, Kind kind)> Seen = new List<(float, Kind)>();

        internal static int Count(Kind kind) => Seen.Count(e => e.kind == kind);

        private static void Postfix(CharacterAfflictions __instance, Affliction affliction, bool fromRPC)
        {
            if (!fromRPC && affliction != null && __instance.character != null && __instance.character.IsLocal)
            {
                Seen.Add((Time.time, affliction.GetAfflictionType()));
            }
        }
    }

    private struct HelpingFrame
    {
        internal float at, boost, rush, climb;
        internal bool infinite;
    }

    /// <summary>Two helpings, the second one's effect coming while the first one's still runs: the scout frame by frame.</summary>
    private sealed class TwoHelpings
    {
        internal readonly List<HelpingFrame> frames = new List<HelpingFrame>();
        internal readonly List<(float at, float crash)> ended = new List<(float, float)>();
        internal float first, second;
        internal float sleepy;
        internal bool stop;
        internal string failed;

        private HelpingFrame Before => frames.LastOrDefault(f => f.at < second);

        /// <summary>What was left of the first one's effects as the second one's came.</summary>
        internal float BoostLeft => Before.boost;
        internal float RushLeft => Before.rush;

        /// <summary>How long the speed boost and the infinite stamina ran on from then.</summary>
        internal float Boost => Ended(f => f.boost) - second;
        internal float Rush => Ended(f => f.rush) - second;

        private float Ended(Func<HelpingFrame, float> what)
        {
            foreach (HelpingFrame frame in frames)
            {
                if (frame.at > second && what(frame) <= 0f)
                {
                    return frame.at;
                }
            }
            return float.PositiveInfinity;
        }

        /// <summary>The slowest climbing between two moments counted from the second one's effect.</summary>
        internal float Slowest(float from, float to) => frames.Where(f => f.at >= second + from && f.at <= second + to).Select(f => f.climb).DefaultIfEmpty(-1f).Min();

        /// <summary>The infinite stamina was on in every frame up to then.</summary>
        internal bool InfiniteUntil(float to) => frames.Where(f => f.at > first + 0.05f && f.at <= second + to).All(f => f.infinite);

        internal string Crashes => ended.Count == 0 ? "none" : string.Join(", ", ended.Select(e => $"{e.crash * 100f:0.#} at {e.at - second:0.0} s"));

        internal string Times => failed ?? $"the second one's effect came with {BoostLeft:0.00} s of the speed boost and {RushLeft:0.00} s of the infinite stamina left; the boost ran on for {Boost:0.00} s, the infinite stamina for {Rush:0.00} s";
    }

    private IEnumerator TraceHelpings(TwoHelpings seen, float climb0)
    {
        Character local = Local;
        CharacterAfflictions afflictions = local.refs.afflictions;
        while (!seen.stop)
        {
            // Nothing else may weigh on the scout, the lollipops' drowsiness least of all (two of them knock you out).
            foreach (Status type in CareStatuses)
            {
                if (afflictions.GetCurrentStatus(type) > 0f)
                {
                    afflictions.SetStatus(type, 0f);
                }
            }
            seen.frames.Add(new HelpingFrame
            {
                at = Time.time,
                boost = TimeLeft(afflictions, Kind.FasterBoi),
                rush = TimeLeft(afflictions, Kind.InfiniteStamina),
                climb = local.refs.climbing.climbSpeedMod - climb0,
                infinite = local.infiniteStam,
            });
            yield return null;
        }
    }

    private static float TimeLeft(CharacterAfflictions afflictions, Kind kind)
    {
        return afflictions.HasAfflictionType(kind, out Affliction running) ? running.totalTime - running.timeElapsed + Mathf.Max(0f, running.bonusTime) : 0f;
    }

    /// <summary>
    /// Puts the clocks of the running speed boost and infinite stamina forward to where only <paramref name="left"/>
    /// seconds of them are left, as if the time had gone by (saves the test the wait).
    /// </summary>
    private static void SkipTo(CharacterAfflictions afflictions, float left)
    {
        foreach (Kind kind in new[] { Kind.FasterBoi, Kind.InfiniteStamina, Kind.Glowing })
        {
            if (TimeLeft(afflictions, kind) > left && afflictions.HasAfflictionType(kind, out Affliction running))
            {
                running.bonusTime = 0f;
                running.timeElapsed = running.totalTime - left;
            }
        }
    }

    /// <summary>
    /// Two items used one after the other as a player uses them; the second one's effect (<paramref name="watched"/>) comes
    /// with half a second of the first one's left. Watched until both effects are over.
    /// </summary>
    private IEnumerator EatTwo(TwoHelpings seen, Item first, Item second, Kind watched, bool secondCooked = false, float after = 0.3f)
    {
        Character local = Local;
        CharacterAfflictions afflictions = local.refs.afflictions;
        foreach (Kind kind in new[] { Kind.FasterBoi, Kind.InfiniteStamina, Kind.DrowsyOverTime })
        {
            afflictions.RemoveAffliction(kind);
        }
        ToxicDrink.Reset();
        yield return null;
        ClearStatuses(afflictions);
        EffectsCame.Seen.Clear();
        BoostsEnded.Seen.Clear();
        StartCoroutine(TraceHelpings(seen, local.refs.climbing.climbSpeedMod));
        yield return null;
        for (int i = 0; i < 2 && seen.failed == null; i++)
        {
            Item prefab = i == 0 ? first : second;
            yield return SpawnIntoHand(prefab);
            Item item = held;
            if (item == null)
            {
                seen.failed = $"item {i + 1} ({prefab.name}) never came into the hand";
                break;
            }
            if (i == 1 && secondCooked)
            {
                item.cooking.FinishCooking();
                yield return new WaitForSeconds(0.2f);
            }
            // A Shroomberry's colour gets its effect by chance each climb: here the speed boost, which comes 3 s after eating.
            Action_RandomMushroomEffect berry = item.GetComponent<Action_RandomMushroomEffect>();
            if (berry != null)
            {
                berry.useDebugEffect = true;
                berry.debugEffect = 1;
            }
            if (i == 1)
            {
                SkipTo(afflictions, item.usingTimePrimary + (berry != null ? 3f : 0f) + 0.5f);
            }
            // The first helping counts by whichever effect it has (an Energy Drink before a lollipop: the boost).
            Kind kind = i == 1 || HasEffect(prefab, watched) ? watched : Kind.FasterBoi;
            int came = EffectsCame.Count(kind);
            item.StartUsePrimary();
            for (float until = Time.realtimeSinceStartup + 9f; Time.realtimeSinceStartup < until && EffectsCame.Count(kind) == came;)
            {
                if (item != null && !item.finishedCast)
                {
                    item.ContinueUsePrimary();
                }
                yield return null;
            }
            held = null;
            if (EffectsCame.Count(kind) == came)
            {
                seen.failed = $"item {i + 1} ({prefab.name}) had no effect";
            }
            else if (i == 0)
            {
                seen.first = EffectsCame.Seen.Last(e => e.kind == kind).at;
                yield return new WaitForSeconds(0.3f);
            }
            else
            {
                seen.second = EffectsCame.Seen.Last(e => e.kind == kind).at;
            }
        }
        if (seen.failed == null)
        {
            for (float until = Time.time + 25f; Time.time < until && (TimeLeft(afflictions, Kind.FasterBoi) > 0f || TimeLeft(afflictions, Kind.InfiniteStamina) > 0f);)
            {
                yield return null;
            }
            // The lollipops' drowsiness begins as the infinite stamina ends.
            seen.sleepy = afflictions.HasAfflictionType(Kind.DrowsyOverTime, out Affliction sleepy) ? sleepy.totalTime : 0f;
            yield return new WaitForSeconds(after);
        }
        seen.stop = true;
        seen.ended.AddRange(BoostsEnded.Seen.Select(b => (b.at, b.crash)));
        yield return null;
        afflictions.RemoveAffliction(Kind.DrowsyOverTime);
        ClearStatuses(afflictions);
    }

    private static bool HasEffect(Item prefab, Kind kind)
    {
        return kind == Kind.FasterBoi && prefab.GetComponent<Action_RandomMushroomEffect>() != null
            || prefab.GetComponents<Action_ApplyAffliction>().Any(a => a.affliction != null && a.affliction.GetAfflictionType() == kind || (a.extraAfflictions ?? new Affliction[0]).Any(e => e != null && e.GetAfflictionType() == kind));
    }

    private IEnumerator SecondHelpingsCheck()
    {
        Item big = ItemByName(CherryLollipop.LollipopPrefab);
        Item cherry = CherryLollipop.Template;
        Item berry = ItemByName("Shroomberry_Red");
        Item weird = ItemByName(WildFoods.WeirdShroomPrefab);
        Item energy = ItemByName("Energy Drink");
        if (big == null || cherry == null || berry == null || weird == null || energy == null)
        {
            Fail("the lollipops, the mushrooms and the Energy Drink are in the item database",
                $"Big Lollipop {big != null}, Cherry Lollipop {cherry != null}, Shroomberry {berry != null}, Weird Shroom {weird != null}, Energy Drink {energy != null}");
            yield break;
        }
        // True Final Ascent makes any second speed boost 13 s of boost and infinite stamina.
        bool combo = Chainloader.PluginInfos.ContainsKey(UltimateAscent.Compat.Tfa.Guid);
        MethodInfo boostStack = AccessTools.Method(typeof(Affliction_FasterBoi), nameof(Affliction_FasterBoi.Stack));
        MethodInfo rushStack = AccessTools.Method(typeof(Affliction_InfiniteStamina), nameof(Affliction_InfiniteStamina.Stack));
        Harmony mod = new Harmony(UltimateAscent.Plugin.Guid);
        CharacterAfflictions afflictions = Afflictions;
        int climbed = Ascents._currentAscent;
        Action calm = CalmForMeasuring();
        Protect(false);
        try
        {
            foreach (int ascent in new[] { 1, 17 })
            {
                Ascents._currentAscent = ascent;
                HostOptions.Invalidate();
                yield return null;
                bool worse = Rules.Enabled(Lvl.WorseItems);
                float climbs = worse ? 0.7f : 1.5f;
                float sleepyOne = worse ? A14_Items.LollipopDrowsySeconds : 10f;

                // Two Cherry Lollipops: both effects.
                float full = (combo ? 13f : CherryLollipop.SecondsNow) + CherryLollipop.ClimbDelay;
                TwoHelpings seen = new TwoHelpings();
                yield return EatTwo(seen, cherry, cherry, Kind.FasterBoi, after: combo ? 11f : 0.3f);
                Check($"a second Cherry Lollipop starts the speed boost and the infinite stamina over{(combo ? " (True Final Ascent's combo, 13 s)" : "")} ({ascent})",
                    seen.failed == null && seen.BoostLeft > 0.1f && seen.BoostLeft < 1.2f && Mathf.Abs(seen.Boost - full) < 0.25f && Mathf.Abs(seen.Rush - full) < 0.25f
                    && Mathf.Abs(seen.Slowest(-0.4f, full - 0.1f) - climbs) < 0.01f && seen.InfiniteUntil(full - 0.1f),
                    $"{seen.Times} (its full time: {full:0.#} s); climbing at least +{seen.Slowest(-0.4f, full - 0.1f):0.##} all along, stamina infinite all along {seen.InfiniteUntil(full - 0.1f)}");
                if (!combo)
                {
                    Check($"the drowsiness of both lollipops follows, as in the game ({ascent})", Mathf.Abs(seen.sleepy - sleepyOne * 2f) < 0.1f,
                        $"{seen.sleepy:0.#} s of it (one lollipop's: {sleepyOne:0.#} s)");
                }

                // Two Shroomberries with the speed boost.
                full = combo ? 14f : 6f;
                seen = new TwoHelpings();
                yield return EatTwo(seen, berry, berry, Kind.FasterBoi, after: combo ? 11f : 0.3f);
                Check($"a second Shroomberry starts its speed boost over{(combo ? " (True Final Ascent's combo, 13 s)" : "")} ({ascent})",
                    seen.failed == null && seen.BoostLeft > 0.1f && seen.BoostLeft < 1.2f && Mathf.Abs(seen.Boost - full) < 0.25f && Mathf.Abs(seen.Slowest(-0.4f, full - 0.1f) - climbs) < 0.01f,
                    $"{seen.Times} (its full time: {full:0.#} s); climbing at least +{seen.Slowest(-0.4f, full - 0.1f):0.##} all along");
                if (combo)
                {
                    continue;
                }

                // Two Big Lollipops, the second one cooked below ascent 17 (there cooking ruins it).
                full = 8f + 3f;
                seen = new TwoHelpings();
                yield return EatTwo(seen, big, big, Kind.InfiniteStamina, secondCooked: !worse);
                Check($"a second Big Lollipop{(worse ? "" : ", a cooked one after a raw one,")} starts the infinite stamina over, its 3 s wait included ({ascent})",
                    seen.failed == null && seen.RushLeft > 0.1f && seen.RushLeft < 1.2f && Mathf.Abs(seen.Rush - full) < 0.25f && seen.InfiniteUntil(full - 0.1f)
                    && Mathf.Abs(seen.sleepy - sleepyOne * (worse ? 2f : 1f)) < 0.1f,
                    $"{seen.Times} (its full time: {full:0.#} s); {seen.sleepy:0.#} s of drowsiness after it (one lollipop's: {sleepyOne:0.#} s{(worse ? "" : ", a cooked one's: none")})");

                yield return TwoWeirdShrooms(weird, ascent);

                // A lollipop's boost, then an Energy Drink: the can's boost in full.
                full = worse ? A14_Items.EnergyDrinkSeconds : 8f + 3f;
                seen = new TwoHelpings();
                yield return EatTwo(seen, cherry, energy, Kind.FasterBoi);
                Check($"an Energy Drink during a Cherry Lollipop's boost gives its own in full ({ascent})",
                    seen.failed == null && seen.BoostLeft > 0.1f && Mathf.Abs(seen.Boost - full) < 0.25f && Mathf.Abs(seen.Slowest(0.05f, full - 0.1f) - 1.5f) < 0.01f && seen.ended.Count(e => e.crash > 0f) == 1,
                    $"{seen.Times} (the can's full time: {full:0.#} s); climbing at least +{seen.Slowest(0.05f, full - 0.1f):0.##} from the can on; drowsiness as a boost ended: {seen.Crashes}");

                // An Energy Drink's boost, then a lollipop: from ascent 15 the lollipop's is the slower one.
                seen = new TwoHelpings();
                yield return EatTwo(seen, energy, cherry, Kind.FasterBoi);
                full = CherryLollipop.SecondsNow + CherryLollipop.ClimbDelay;
                bool crashAtTheEnd = seen.ended.Count(e => e.crash > 0f) == 1 && Mathf.Abs(seen.ended.Last(e => e.crash > 0f).at - seen.second - seen.Boost) < 0.05f;
                if (worse)
                {
                    Check($"a slower Cherry Lollipop during an Energy Drink's boost neither slows it nor cuts it short ({ascent})",
                        seen.failed == null && Mathf.Abs(seen.Boost - seen.BoostLeft) < 0.15f && Mathf.Abs(seen.Slowest(-0.4f, seen.BoostLeft - 0.1f) - 1.5f) < 0.01f && Mathf.Abs(seen.Rush - full) < 0.25f && crashAtTheEnd,
                        $"{seen.Times}; climbing at least +{seen.Slowest(-0.4f, seen.BoostLeft - 0.1f):0.##} until then; drowsiness as a boost ended: {seen.Crashes}");
                }
                else
                {
                    Check($"a Cherry Lollipop during an Energy Drink's boost starts the boost over; the can's crash comes once, at the end ({ascent})",
                        seen.failed == null && Mathf.Abs(seen.Boost - full) < 0.25f && Mathf.Abs(seen.Slowest(-0.4f, full - 0.1f) - 1.5f) < 0.01f && crashAtTheEnd,
                        $"{seen.Times} (the lollipop's full time: {full:0.#} s); climbing at least +{seen.Slowest(-0.4f, full - 0.1f):0.##} all along; drowsiness as a boost ended: {seen.Crashes}");
                }

                // As the game has it: the mod's rules lifted.
                mod.Unpatch(boostStack, HarmonyPatchType.Prefix, UltimateAscent.Plugin.Guid);
                mod.Unpatch(rushStack, HarmonyPatchType.Postfix, UltimateAscent.Plugin.Guid);
                seen = new TwoHelpings();
                try
                {
                    yield return EatTwo(seen, cherry, cherry, Kind.FasterBoi);
                }
                finally
                {
                    mod.CreateClassProcessor(typeof(SecondHelpings.BoostStartsOver)).Patch();
                    mod.CreateClassProcessor(typeof(SecondHelpings.RushStartsOver)).Patch();
                }
                Check($"as the game has it, a second Cherry Lollipop adds nothing to the speed boost, and its infinite stamina misses the 1 s wait ({ascent})",
                    seen.failed == null && Mathf.Abs(seen.Boost - seen.BoostLeft) < 0.15f && Mathf.Abs(seen.Rush - CherryLollipop.SecondsNow) < 0.2f, seen.Times);
            }

            // What the game starts over by itself: a Shroomberry's other effects, each put on twice as the berry does.
            List<string> others = new List<string>();
            bool restarted = true;
            foreach (Func<Affliction> make in new Func<Affliction>[]
            {
                () => new Affliction_InfiniteStamina(4f), () => new Affliction_LowGravity(3, 8f), () => new Affliction_Invincibility { totalTime = 5f },
                () => new Affliction_Blind { totalTime = 120f }, () => new Affliction_Numb { totalTime = 120f },
            })
            {
                Affliction effect = make();
                Kind kind = effect.GetAfflictionType();
                afflictions.AddAffliction(effect);
                if (afflictions.HasAfflictionType(kind, out Affliction running))
                {
                    running.timeElapsed = running.totalTime - 0.5f;
                }
                afflictions.AddAffliction(make());
                float left = TimeLeft(afflictions, kind);
                restarted &= Mathf.Abs(left - effect.totalTime) < 0.01f;
                others.Add($"{kind} {left:0.#} of {effect.totalTime:0.#} s");
                afflictions.RemoveAffliction(kind);
            }
            Check("a Shroomberry's other effects start over by themselves (the game's)", restarted, "left after the second one: " + string.Join(", ", others));
        }
        finally
        {
            Ascents._currentAscent = climbed;
            HostOptions.Invalidate();
            foreach (Kind kind in new[] { Kind.FasterBoi, Kind.InfiniteStamina, Kind.DrowsyOverTime, Kind.Glowing })
            {
                afflictions.RemoveAffliction(kind);
            }
            ToxicDrink.Reset();
            ClearStatuses(afflictions);
            calm();
            Protect(true);
        }
    }

    /// <summary>Two Weird Shrooms, the second with a few seconds of the first one's glow left: 60 s again, one light, gone with the glow.</summary>
    private IEnumerator TwoWeirdShrooms(Item weird, int ascent)
    {
        CharacterAfflictions afflictions = Afflictions;
        afflictions.RemoveAffliction(Kind.Glowing);
        List<string> told = new List<string>();
        float before = 0f;
        float again = 0f;
        for (int i = 0; i < 2; i++)
        {
            yield return SpawnIntoHand(weird);
            if (held == null)
            {
                yield break;
            }
            int came = EffectsCame.Count(Kind.Glowing);
            if (i == 1)
            {
                SkipTo(afflictions, held.usingTimePrimary + 3f);
            }
            Item item = held;
            item.StartUsePrimary();
            for (float until = Time.realtimeSinceStartup + 6f; Time.realtimeSinceStartup < until && EffectsCame.Count(Kind.Glowing) == came;)
            {
                before = TimeLeft(afflictions, Kind.Glowing);
                if (item != null && !item.finishedCast)
                {
                    item.ContinueUsePrimary();
                }
                yield return null;
            }
            again = TimeLeft(afflictions, Kind.Glowing);
            told.Add($"glow {i + 1}: {before:0.0} s left before it, {again:0.0} s after it");
            held = null;
            yield return new WaitForSeconds(0.4f);
        }
        int glows = afflictions.afflictionList.OfType<Affliction_Glowing>().Count();
        Affliction_Glowing glow = afflictions.afflictionList.OfType<Affliction_Glowing>().FirstOrDefault();
        GameObject light = glow != null ? glow.pointLightInstance : null;
        bool lit = light != null;
        SkipTo(afflictions, 0.3f);
        yield return new WaitForSeconds(0.6f);
        bool gone = !afflictions.HasAfflictionType(Kind.Glowing, out _) && light == null;
        Check($"a second Weird Shroom starts its glow over: 60 s again ({ascent})",
            before > 0.5f && before < 5f && Mathf.Abs(again - 60f) < 0.3f && glows == 1 && lit && gone,
            $"{string.Join("; ", told)}; {glows} glow(s), lit {lit}, both gone once it is over {gone}");
    }
}
