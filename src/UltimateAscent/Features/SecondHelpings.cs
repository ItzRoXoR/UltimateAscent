using HarmonyLib;
using Peak.Afflictions;
using UnityEngine;
using SpeedDrink = UltimateAscent.Features.ToxicDrink.SpeedDrink;

namespace UltimateAscent.Features;

/// <summary>
/// A second helping starts its effect over, on every ascent: a drink drunk, a lollipop or a mushroom eaten while the
/// first one's effect still runs. The game does so itself for a Shroomberry's low gravity, invincibility, blindness and
/// numbness; three effects it left short:
/// <list type="bullet">
/// <item>the speed boost (the Energy Drink, the Toxic Drink, the Cherry Lollipop, a Shroomberry): it kept the running
/// one with its clock running on, only for the longer of the two times, so a second helping gave nothing;</item>
/// <item>the infinite stamina (the lollipops, a Shroomberry): it starts over, but without the seconds its clock first
/// waits while you don't climb (the Big Lollipop's 3 s, the Cherry Lollipop's 1 s);</item>
/// <item>the Weird Shroom's glow: as the speed boost.</item>
/// </list>
/// What comes after an effect is left as it is: two lollipops bring the drowsiness of both.
/// </summary>
internal static class SecondHelpings
{
    /// <summary>
    /// The new boost takes the running one's place and runs in full, never for less time than was left. Only a slower one
    /// leaves the running boost alone, as the game has it: a lollipop's or a mushroom's during a Toxic Drink's, from
    /// ascent 15 during an Energy Drink's too. The two drinks override each other, faster or not (the user's): the ended
    /// one's after-effect lands at once, the Energy Drink's crash or the Toxic Drink's poison.
    /// </summary>
    [HarmonyPatch(typeof(Affliction_FasterBoi), nameof(Affliction_FasterBoi.Stack))]
    private static class BoostStartsOver
    {
        private static bool Prefix(Affliction_FasterBoi __instance, Affliction incomingAffliction)
        {
            Character character = __instance.character;
            if (!(incomingAffliction is Affliction_FasterBoi incoming) || character == null || !character.IsLocal)
            {
                return true;
            }
            SpeedDrink running = ToxicDrink.CanOf(__instance);
            SpeedDrink drinking = ToxicDrink.Drinking;
            bool otherDrink = running != SpeedDrink.None && drinking != SpeedDrink.None && running != drinking;
            if (!otherDrink)
            {
                if (A14_WorseItems.ClimbingThatLands(incoming) < __instance.climbSpeedMod - 0.01f)
                {
                    return true;
                }
                float left = __instance.totalTime - __instance.timeElapsed;
                float full = Mathf.Max(incoming.totalTime + incoming.climbDelay, left + Mathf.Max(0f, __instance.bonusTime));
                incoming.totalTime = Mathf.Max(incoming.totalTime, left);
                incoming.climbDelay = full - incoming.totalTime;
                // An Energy Drink's crash comes once, at the end. A second can brings its own, and takes off more than the
                // first one's in this moment, so that need not flash up; a lollipop or a mushroom takes it over.
                if (drinking == SpeedDrink.None)
                {
                    incoming.drowsyOnEnd = Mathf.Max(incoming.drowsyOnEnd, __instance.drowsyOnEnd);
                }
                __instance.drowsyOnEnd = 0f;
            }
            CharacterAfflictions afflictions = character.refs.afflictions;
            // The game shares the new list with everyone once the new boost is in (as it does for every boost).
            afflictions.RemoveAffliction(__instance, fromRPC: false, pushAfflictions: false);
            if (running == SpeedDrink.Toxic)
            {
                ToxicDrink.PoisonFromNow();
            }
            incoming.character = character;
            afflictions.afflictionList.Add(incoming);
            incoming.OnApplied();
            return false;
        }
    }

    [HarmonyPatch(typeof(Affliction_InfiniteStamina), nameof(Affliction_InfiniteStamina.Stack))]
    private static class RushStartsOver
    {
        private static void Postfix(Affliction_InfiniteStamina __instance, Affliction incomingAffliction)
        {
            if (!(incomingAffliction is Affliction_InfiniteStamina incoming))
            {
                return;
            }
            // The game has set the clock to the longer of what was left and the newcomer's time; what is still missing to
            // the newcomer's full time is its wait.
            float wait = incoming.totalTime + incoming.climbDelay - (__instance.totalTime - __instance.timeElapsed);
            if (wait > __instance.bonusTime)
            {
                __instance.climbDelay = wait;
                __instance.bonusTime = wait;
            }
        }
    }

    [HarmonyPatch(typeof(Affliction_Glowing), nameof(Affliction_Glowing.Stack))]
    private static class GlowStartsOver
    {
        private static void Postfix(Affliction_Glowing __instance)
        {
            __instance.timeElapsed = 0f;
        }
    }
}
