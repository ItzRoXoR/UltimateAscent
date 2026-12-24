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
using Status = CharacterAfflictions.STATUSTYPE;

namespace UltimateAscent.SmokeTest;

/// <summary>
/// A second Energy Drink or Toxic Drink while the first one's boost runs starts the boost over (drinkagain), the Toxic
/// Drink weighs 2.5 on every ascent (drinkweight), and what Item Stats and Effect Preview show of the two drinks
/// (drinkstats; run with -WithMods boxofbiscuits97-ItemStats and OnlyCook-Effect_Preview).
/// </summary>
internal sealed partial class Runner
{
    /// <summary>When a can's speed boost took effect on the scout.</summary>
    [HarmonyPatch(typeof(Action_ApplyAffliction), nameof(Action_ApplyAffliction.RunAction))]
    private static class CansDrunk
    {
        internal static readonly List<float> At = new List<float>();

        private static void Postfix(Action_ApplyAffliction __instance)
        {
            if (__instance.affliction is Affliction_FasterBoi && __instance.character != null && __instance.character.IsLocal)
            {
                At.Add(Time.time);
            }
        }
    }

    /// <summary>For the weights: a custom run's item weight setting (-1: items weigh nothing, 0, 1: 2.5 more), without touching the saved settings.</summary>
    [HarmonyPatch(typeof(Ascents), "get_" + nameof(Ascents.itemWeightModifier))]
    private static class WeightSetting
    {
        internal static int? Forced;

        private static void Postfix(ref int __result)
        {
            __result = Forced ?? __result;
        }
    }

    private struct BoostFrame
    {
        internal float at, left, climb, walk, drowsy, poison, effect;
    }

    /// <summary>Two cans, the second drunk while the first one's boost runs: when each took effect, and the scout frame by frame.</summary>
    private sealed class TwoCans
    {
        internal readonly List<BoostFrame> frames = new List<BoostFrame>();
        internal readonly List<(float at, float crash)> ended = new List<(float, float)>();
        internal float first, second, left, over;
        internal bool stop, keepAwake;
        internal string failed;

        /// <summary>How long the boost ran on after the second can.</summary>
        internal float Ran => over - second;

        internal int Crashes => ended.Count(e => e.crash > 0f);

        internal float Most(Func<BoostFrame, float> what, float from, float to) => frames.Where(f => f.at >= from && f.at <= to).Select(what).DefaultIfEmpty(-1f).Max();

        internal float Least(Func<BoostFrame, float> what, float from, float to) => frames.Where(f => f.at >= from && f.at <= to).Select(what).DefaultIfEmpty(-1f).Min();

        /// <summary>The poison that came on between two moments (what wears off meanwhile is not taken off).</summary>
        internal float Poison(float from, float to)
        {
            float sum = 0f;
            for (int i = 1; i < frames.Count; i++)
            {
                if (frames[i].at > from && frames[i].at <= to)
                {
                    sum += Mathf.Max(0f, frames[i].poison - frames[i - 1].poison);
                }
            }
            return sum;
        }

        internal string Times => failed ?? $"the second can took effect {second - first:0.0} s after the first with {left:0.00} s of its boost left, and the boost ran on for {Ran:0.00} s";
    }

    /// <summary>The scout's boost, drowsiness, poison and screen effect, every frame; every other status is kept off.</summary>
    private IEnumerator TraceBoost(TwoCans seen, float walk0, float climb0)
    {
        Character local = Local;
        CharacterAfflictions afflictions = local.refs.afflictions;
        Renderer screen = GUIManager.instance.energySVFX.renderer;
        while (!seen.stop)
        {
            foreach (Status type in CareStatuses)
            {
                if (type != Status.Poison && (type != Status.Drowsy || seen.keepAwake) && afflictions.GetCurrentStatus(type) > 0f)
                {
                    afflictions.SetStatus(type, 0f);
                }
            }
            Affliction_FasterBoi boost = afflictions.afflictionList.OfType<Affliction_FasterBoi>().FirstOrDefault();
            seen.frames.Add(new BoostFrame
            {
                at = Time.time,
                left = boost != null ? boost.totalTime - boost.timeElapsed + Mathf.Max(0f, boost.bonusTime) : 0f,
                climb = local.refs.climbing.climbSpeedMod - climb0,
                walk = local.refs.movement.movementModifier - walk0,
                drowsy = afflictions.GetCurrentStatus(Status.Drowsy),
                poison = afflictions.GetCurrentStatus(Status.Poison),
                effect = screen.gameObject.activeInHierarchy ? screen.material.GetFloat("_Intensity") : 0f,
            });
            yield return null;
        }
    }

    /// <summary>
    /// Two cans of the same drink, drunk as a player does; the second so that it takes effect with <paramref name="lead"/>
    /// seconds of the first one's boost left (below 0: as soon as it can). Watched until the boost is over, and
    /// <paramref name="after"/> seconds on.
    /// </summary>
    private IEnumerator DrinkTwo(TwoCans seen, Item can, bool firstCooked, bool secondCooked, float lead, float after)
    {
        Character local = Local;
        CharacterAfflictions afflictions = local.refs.afflictions;
        afflictions.RemoveAffliction(Affliction.AfflictionType.FasterBoi);
        ToxicDrink.Reset();
        yield return null;
        ClearStatuses(afflictions);
        // (An earlier boost's screen effect fades for half a second.)
        yield return new WaitForSeconds(0.8f);
        CansDrunk.At.Clear();
        BoostsEnded.Seen.Clear();
        StartCoroutine(TraceBoost(seen, local.refs.movement.movementModifier, local.refs.climbing.climbSpeedMod));
        yield return null;
        for (int i = 0; i < 2 && seen.failed == null; i++)
        {
            bool second = i == 1;
            yield return SpawnIntoHand(can);
            Item item = held;
            if (item == null)
            {
                seen.failed = $"can {i + 1} never came into the hand";
                break;
            }
            if (second ? secondCooked : firstCooked)
            {
                item.cooking.FinishCooking();
                yield return new WaitForSeconds(0.2f);
            }
            while (second && lead >= 0f && seen.frames[seen.frames.Count - 1].left > item.usingTimePrimary + lead)
            {
                yield return null;
            }
            int drunk = CansDrunk.At.Count;
            item.StartUsePrimary();
            for (float until = Time.realtimeSinceStartup + 6f; Time.realtimeSinceStartup < until && item != null && CansDrunk.At.Count == drunk;)
            {
                item.ContinueUsePrimary();
                yield return null;
            }
            held = null;
            if (CansDrunk.At.Count == drunk)
            {
                seen.failed = $"can {i + 1} was never drunk";
            }
            else if (!second)
            {
                yield return new WaitForSeconds(0.4f);
            }
        }
        if (seen.failed == null)
        {
            seen.first = CansDrunk.At[0];
            seen.second = CansDrunk.At[1];
            seen.left = seen.frames.Where(f => f.at < seen.second).Select(f => f.left).LastOrDefault();
            for (float until = Time.time + 25f; Time.time < until && afflictions.HasAfflictionType(Affliction.AfflictionType.FasterBoi, out _);)
            {
                yield return null;
            }
            seen.over = Time.time;
            yield return new WaitForSeconds(after);
        }
        seen.stop = true;
        seen.ended.AddRange(BoostsEnded.Seen.Select(b => (b.at, b.crash)));
        yield return null;
        ClearStatuses(afflictions);
    }

    /// <summary>
    /// The same drink again while its boost runs (every ascent, so on 1 and 17): the boost starts over at its full time
    /// without a break in the speed or the screen effect; an Energy Drink brings one crash, at the end; the first Toxic
    /// Drink's poison starts with the second can and the second one's after its own boost. A cooked Energy Drink and an
    /// uncooked one in turn: never less time than was left. The game's own way, to compare: the second can adds nothing.
    /// With True Final Ascent its combo of two drinks gives 13 s instead, from the second can on.
    /// </summary>
    private IEnumerator SameDrinkAgain()
    {
        Item energy = ItemByName("Energy Drink");
        Item toxic = ToxicDrink.Template;
        if (energy == null || toxic == null)
        {
            Fail("the Energy Drink and the Toxic Drink are in the item database", $"Energy Drink {energy != null}, Toxic Drink {toxic != null}");
            yield break;
        }
        bool combo = Chainloader.PluginInfos.ContainsKey(UltimateAscent.Compat.Tfa.Guid);
        MethodInfo stack = AccessTools.Method(typeof(Affliction_FasterBoi), nameof(Affliction_FasterBoi.Stack));
        // The screen effect fades in and out over this time.
        float fade = GUIManager.instance.energySVFX.duration;
        Harmony mod = new Harmony(UltimateAscent.Plugin.Guid);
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
                // Standing, the Energy Drink's clock waits its first 3 s below ascent 15 (the game's).
                float hold = worse ? 0f : 3f;
                float crash = worse ? 0.5f : 0.25f;

                // Two Energy Drinks, the second with half a second left.
                float full = (combo ? 13f : worse ? 6f : 8f) + hold;
                TwoCans seen = new TwoCans { keepAwake = combo };
                yield return DrinkTwo(seen, energy, false, false, 0.5f, combo ? 11f : Mathf.Max(1f, fade + 0.3f));
                float slowest = seen.Least(f => f.climb, seen.first + 0.05f, seen.over - 0.05f);
                float drowsy = seen.Most(f => f.drowsy, seen.first + 0.05f, seen.over - 0.05f);
                float drowsyAfter = seen.Most(f => f.drowsy, seen.over, seen.over + 0.9f);
                float brightest = seen.Most(f => f.effect, seen.first, seen.over);
                float dimmest = seen.Least(f => f.effect, seen.first + fade + 0.1f, seen.over - 0.05f);
                float effectAfter = seen.Least(f => f.effect, seen.over + fade, seen.over + fade + 0.25f);
                Check($"a second Energy Drink just before the first one's boost ends starts it over{(combo ? " (True Final Ascent's combo, 13 s)" : ", with one crash at its end")} ({ascent})",
                    seen.failed == null && seen.left > 0.1f && seen.left < 1.2f && Mathf.Abs(seen.Ran - full) < 0.25f && slowest > 1.49f && drowsy < 0.001f
                    && (combo || (seen.Crashes == 1 && Mathf.Abs(drowsyAfter - crash) < 0.011f)),
                    $"{seen.Times} (its full time: {full:0.#} s); climbing at least +{slowest:0.##} all along; drowsiness at most {drowsy * 100f:0.#} meanwhile, {drowsyAfter * 100f:0.#} after it; crashes {seen.Crashes}");
                Check($"the screen effect stays on through it without a break, and goes once the boost is over ({ascent})",
                    seen.failed == null && brightest > 0.1f && dimmest > brightest * 0.98f && effectAfter >= 0f && effectAfter < 0.05f,
                    $"once it has faded in ({fade:0.##} s) its strength is {dimmest:0.###} to {brightest:0.###} until the boost is over, {effectAfter:0.##} after it");

                // Two Toxic Drinks.
                full = combo ? 13f : ToxicDrink.SecondsNow;
                float dose = worse ? 0.35f : 0.2f;
                seen = new TwoCans { keepAwake = combo };
                yield return DrinkTwo(seen, toxic, false, false, 0.5f, combo ? 11f : ToxicDrink.PoisonSeconds + 0.6f);
                slowest = seen.Least(f => f.climb, seen.first + 0.05f, seen.over - 0.05f);
                float before = seen.Poison(seen.first, seen.second - 0.02f);
                float early = seen.Poison(seen.second - 0.02f, seen.second + ToxicDrink.PoisonSeconds + 0.3f);
                float between = seen.Poison(seen.second + ToxicDrink.PoisonSeconds + 0.3f, seen.over - 0.05f);
                float late = seen.Poison(seen.over - 0.05f, seen.over + ToxicDrink.PoisonSeconds + 0.5f);
                drowsyAfter = seen.Most(f => f.drowsy, seen.first, seen.over + 1f);
                Check($"a second Toxic Drink just before the first one's boost ends starts it over{(combo ? " (True Final Ascent's combo, 13 s)" : "")} ({ascent})",
                    seen.failed == null && seen.left > 0.1f && seen.left < 1.2f && Mathf.Abs(seen.Ran - full) < 0.25f && Mathf.Abs(slowest - (ToxicDrink.ClimbSpeedNow - 1f)) < 0.01f && drowsyAfter < 0.001f,
                    $"{seen.Times} (its full time: {full:0.#} s); climbing at least +{slowest:0.##} all along, drowsiness at most {drowsyAfter * 100f:0.#}");
                Check($"each can brings its {dose * 100f:0} poison: the first one's as the second is drunk, the second one's after its own boost ({ascent})",
                    seen.failed == null && before < 0.001f && Mathf.Abs(early - dose) < 0.026f && between < 0.001f && Mathf.Abs(late - dose) < 0.026f && Mathf.Abs(early + late - dose * 2f) < 0.026f,
                    $"poison before the second can {before * 100f:0.#}, in the 5 s after it {early * 100f:0.#}, then until the boost is over {between * 100f:0.#}, in the 5 s after that {late * 100f:0.#}");
                if (combo)
                {
                    continue;
                }

                // A cooked can and an uncooked one.
                seen = new TwoCans();
                if (!worse)
                {
                    yield return DrinkTwo(seen, energy, true, false, -1f, 1f);
                    drowsyAfter = seen.Most(f => f.drowsy, seen.over, seen.over + 0.9f);
                    Check($"an uncooked Energy Drink soon after a cooked one never leaves less time than was left; its crash comes at the end ({ascent})",
                        seen.failed == null && seen.left > 11f && seen.Ran > seen.left - 0.1f && seen.Ran < 12f + hold + 0.25f && seen.Crashes == 1 && Mathf.Abs(drowsyAfter - crash) < 0.011f,
                        $"{seen.Times}; crashes {seen.Crashes}, drowsiness after it {drowsyAfter * 100f:0.#}");
                }
                else
                {
                    yield return DrinkTwo(seen, energy, false, true, 0.5f, 1f);
                    drowsy = seen.Most(f => f.drowsy, seen.first + 0.05f, seen.over - 0.05f);
                    drowsyAfter = seen.Most(f => f.drowsy, seen.over, seen.over + 0.9f);
                    Check($"a cooked Energy Drink after an uncooked one gives its own longer time, with one crash at its end ({ascent})",
                        seen.failed == null && Mathf.Abs(seen.Ran - A14_Items.EnergyDrinkCookedSeconds) < 0.25f && seen.Crashes == 1 && drowsy < 0.001f && Mathf.Abs(drowsyAfter - crash) < 0.011f,
                        $"{seen.Times}; crashes {seen.Crashes}, drowsiness at most {drowsy * 100f:0.#} meanwhile, {drowsyAfter * 100f:0.#} after it");
                }

                // As the game has it: the mod's rule lifted.
                mod.Unpatch(stack, HarmonyPatchType.Prefix, UltimateAscent.Plugin.Guid);
                seen = new TwoCans();
                try
                {
                    yield return DrinkTwo(seen, worse ? toxic : energy, false, false, 0.5f, 0.5f);
                }
                finally
                {
                    mod.CreateClassProcessor(typeof(SecondHelpings.BoostStartsOver)).Patch();
                }
                Check($"as the game has it, the second {(worse ? "Toxic" : "Energy")} Drink adds nothing: the boost ends when the first one's would have ({ascent})",
                    seen.failed == null && seen.left > 0.1f && seen.left < 1.2f && Mathf.Abs(seen.Ran - seen.left) < 0.15f, seen.Times);
                ToxicDrink.Reset();
            }
        }
        finally
        {
            Ascents._currentAscent = climbed;
            HostOptions.Invalidate();
            Afflictions.RemoveAffliction(Affliction.AfflictionType.FasterBoi);
            ToxicDrink.Reset();
            ClearStatuses(Afflictions);
            calm();
            Protect(true);
        }
    }

    /// <summary>
    /// What a can in the hand adds to the weight on the bar, on ascents from the easiest to 25 (all read in one frame), and
    /// with a custom run's two other item weights: the Toxic Drink always 2.5, and nothing where items weigh nothing. The
    /// Energy Drink to compare (5 from ascent 3 on).
    /// </summary>
    private IEnumerator DrinkWeightCheck()
    {
        CharacterAfflictions afflictions = Afflictions;
        int climbed = Ascents._currentAscent;
        int[] ascents = { -1, 0, 1, 2, 3, 5, 8, 9, 14, 15, 17, 22, 25 };
        float[] Weigh()
        {
            try
            {
                List<float> weights = new List<float>();
                foreach (int ascent in ascents)
                {
                    Ascents._currentAscent = ascent;
                    HostOptions.Invalidate();
                    afflictions.UpdateWeight();
                    weights.Add(afflictions.GetCurrentStatus(Status.Weight) * 100f);
                }
                Ascents._currentAscent = climbed;
                HostOptions.Invalidate();
                foreach (int setting in new[] { -1, 1 })
                {
                    WeightSetting.Forced = setting;
                    afflictions.UpdateWeight();
                    weights.Add(afflictions.GetCurrentStatus(Status.Weight) * 100f);
                }
                return weights.ToArray();
            }
            finally
            {
                WeightSetting.Forced = null;
                Ascents._currentAscent = climbed;
                HostOptions.Invalidate();
                afflictions.UpdateWeight();
            }
        }
        Protect(false);
        try
        {
            Dictionary<string, float[]> cans = new Dictionary<string, float[]>();
            foreach (Item can in new[] { ToxicDrink.Template, ItemByName("Energy Drink") })
            {
                yield return PutAway(can);
                yield return new WaitForSeconds(0.2f);
                float[] bare = Weigh();
                yield return SpawnIntoHand(can);
                float[] with = Weigh();
                cans[can.GetName()] = with.Zip(bare, (w, b) => w - b).ToArray();
                yield return PutAway(can);
            }
            float[] toxic = cans.First().Value;
            float[] energy = cans.Last().Value;
            string List(float[] weights) => string.Join(", ", ascents.Select((a, i) => $"{a}: {weights[i]:0.##}"));
            Check("the Toxic Drink weighs 2.5 on every ascent", toxic.Take(ascents.Length).All(w => Mathf.Abs(w - 2.5f) < 0.01f),
                $"on ascent {List(toxic)}; the Energy Drink {List(energy)}");
            Check("in a custom run whose items weigh nothing it weighs nothing, and with heavier items still 2.5",
                Mathf.Abs(toxic[ascents.Length]) < 0.01f && Mathf.Abs(toxic[ascents.Length + 1] - 2.5f) < 0.01f,
                $"weightless items: {toxic[ascents.Length]:0.##} (the Energy Drink {energy[ascents.Length]:0.##}); heavier items: {toxic[ascents.Length + 1]:0.##} (the Energy Drink {energy[ascents.Length + 1]:0.##})");
        }
        finally
        {
            Protect(true);
        }
    }

    /// <summary>
    /// What Item Stats and Effect Preview show of the two drinks in the hand, fresh and cooked, on ascents 1, 9, 14 and 17:
    /// the Toxic Drink's drowsiness taken off (100, from ascent 15 at most 80), its poison and its weight; the Energy Drink
    /// still shows its crash (25, on 14 30, from 15 50; cooked only from 15), and on 14 it is measured too. Without the
    /// mod's part, Item Stats writes "+0%" over the drowsiness.
    /// </summary>
    private IEnumerator DrinkStatsCheck()
    {
        bool preview = Chainloader.PluginInfos.ContainsKey(UltimateAscent.Compat.EffectPreview.Guid);
        if (!UltimateAscent.Compat.ItemStats.Present)
        {
            Info("the check of Item Stats on the drinks needs Item Stats", "run with -WithMods boxofbiscuits97-ItemStats");
            yield break;
        }
        Dictionary<string, string> Shown() => GUIManager.instance.items.Append(GUIManager.instance.temporaryItem).Where(ui => ui != null)
            .SelectMany(ui => SlotStats(ui).Where(s => s.active)).GroupBy(s => s.name).ToDictionary(g => g.Key, g => g.First().text.Replace(',', '.'));
        string Of(Dictionary<string, string> shown, string stat) => shown.TryGetValue(stat, out string text) ? text : "none";
        float Previewed(Item can)
        {
            object result = AccessTools.Method(AccessTools.TypeByName("EffectPreview.Preview.ItemPreviewCalculator"), "Compute", new[] { typeof(Item), typeof(Character) }).Invoke(null, new object[] { can, Local });
            IDictionary less = (IDictionary)AccessTools.Field(result.GetType(), "StatusDecreases").GetValue(result);
            return less.Contains(Status.Drowsy) ? (float)less[Status.Drowsy] : 0f;
        }
        Item toxic = ToxicDrink.Template;
        Item energy = ItemByName("Energy Drink");
        int climbed = Ascents._currentAscent;
        Harmony mod = new Harmony(UltimateAscent.Plugin.Guid);
        try
        {
            foreach (int ascent in new[] { 1, 9, 14, 17 })
            {
                Ascents._currentAscent = ascent;
                HostOptions.Invalidate();
                foreach (Item drink in new[] { toxic, energy })
                {
                    foreach (bool cooked in new[] { false, true })
                    {
                        yield return PutAway(drink);
                        yield return SpawnIntoHand(drink);
                        Item can = held;
                        if (can == null)
                        {
                            continue;
                        }
                        if (cooked)
                        {
                            can.cooking.FinishCooking();
                        }
                        yield return new WaitForSeconds(1f);
                        Dictionary<string, string> shown = Shown();
                        bool isToxic = drink == toxic;
                        // (On 14, 1.3 times 25 is just short of 13 steps of 2.5: 12 land.)
                        string wakes = isToxic ? (ascent >= 15 ? "-80%" : "-100%") : ascent >= 15 ? "+50%" : cooked ? "-100%" : ascent == 14 ? "+30%" : "+25%";
                        string poison = !isToxic || cooked ? "none" : ascent >= 15 ? "+35%" : "+20%";
                        string weight = isToxic || ascent < 3 ? "+2.5%" : "+5%";
                        float off = preview ? Previewed(can) : -1f;
                        bool right = Of(shown, "sleepyStat") == wakes && Of(shown, "poisonStat") == poison && Of(shown, "weightStat") == weight
                            && (!preview || !isToxic || (ascent >= 15 ? Mathf.Abs(off - 0.8f) < 0.001f : off >= 1f));
                        Check($"Item Stats shows {(cooked ? "a cooked" : "the")} {(isToxic ? "Toxic" : "Energy")} Drink with {wakes} drowsiness, {(poison == "none" ? "no" : poison)} poison and {weight} weight{(preview && isToxic ? ", and Effect Preview the same drowsiness" : "")} ({ascent})",
                            right, string.Join(", ", shown.Select(s => $"{s.Key.Replace("Stat", "")} '{s.Value}'")) + (preview ? $"; Effect Preview takes off {off * 100f:0.#} drowsiness" : ""));
                        if (!isToxic && !cooked && ascent == 14)
                        {
                            Protect(false);
                            ClearStatuses(Afflictions);
                            yield return EatHeld();
                            Afflictions.RemoveAffliction(Affliction.AfflictionType.FasterBoi);
                            yield return null;
                            float crash = Afflictions.GetCurrentStatus(Status.Drowsy);
                            ClearStatuses(Afflictions);
                            Protect(true);
                            Check("the Energy Drink's crash on ascent 14 is what is shown, 30 (14)", Mathf.Abs(crash - 0.3f) < 0.001f, $"{crash * 100f:0.#} drowsiness as its boost ends");
                        }
                        if (isToxic && !cooked)
                        {
                            Screenshot($"drinkstats-toxic-{ascent}");
                            yield return new WaitForSeconds(0.3f);
                        }
                        if (isToxic && !cooked && ascent == 17)
                        {
                            MethodInfo rebuild = AccessTools.Method(AccessTools.TypeByName("ItemStats.ItemStats"), "SetItemPatch");
                            mod.Unpatch(rebuild, HarmonyPatchType.All, UltimateAscent.Plugin.Guid);
                            string own;
                            try
                            {
                                yield return new WaitForSeconds(0.3f);
                                own = Of(Shown(), "sleepyStat");
                            }
                            finally
                            {
                                mod.CreateClassProcessor(typeof(UltimateAscent.Compat.ItemStats.OnlyWhenChanged)).Patch();
                            }
                            yield return new WaitForSeconds(0.8f);
                            string back = Of(Shown(), "sleepyStat");
                            Check("Item Stats on its own writes the boost's missing crash over the drowsiness taken off (17)", own == "+0%" && back == wakes, $"on its own '{own}', with the mod's part again '{back}'");
                        }
                    }
                    yield return PutAway(drink);
                }
            }
        }
        finally
        {
            Ascents._currentAscent = climbed;
            HostOptions.Invalidate();
        }
    }
}
