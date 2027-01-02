using HarmonyLib;
using UltimateAscent.Core;

namespace UltimateAscent.Features;

/// <summary>
/// Ascent 24 (More Ascents): going unconscious is instant death (a checkpoint flag still saves you,
/// exactly like any other death). The faints True Final Ascent's Apocalypse events cause on purpose
/// (thunder, sand, burial, drowning, its wisps and Scoutmaster) stay faints.
/// A scout whom a flag will save does not pass out first: the flag saves them at once. (Passing out
/// fades the screen to black and, once that is done, knocks the scout down and drops their items,
/// which would happen after the save, at the flag.)
/// <para>Scouts also start with 15 curse (the game: 10 from ascent 7). That came at ascent 19 until 1.7.4 (the user moved it, 2027-01-02).</para>
/// </summary>
[HarmonyPatch(typeof(Character), nameof(Character.RPCA_PassOut))]
internal static class A24_NoUnconscious
{
    internal const float StartingCurse = 0.15f;

    private static bool Applies(Character character)
    {
        return Rules.Enabled(Lvl.NoUnconscious) && character.IsLocal && !character.data.dead && !Compat.Tfa.Causing;
    }

    private static bool Prefix(Character __instance)
    {
        if (Applies(__instance) && __instance.WillDoCheckpoint(out _))
        {
            __instance.DieInstantly();
            return false;
        }
        return true;
    }

    private static void Postfix(Character __instance)
    {
        // Only a scout who really passed out (no flag saved them in the prefix).
        if (Applies(__instance) && __instance.data.passedOut)
        {
            __instance.DieInstantly();
        }
    }

    [HarmonyPatch(typeof(Ascents), "get_" + nameof(Ascents.startingCurse))]
    private static class Start
    {
        private static void Postfix(ref float __result)
        {
            if (Rules.Enabled(Lvl.StartingCurse))
            {
                __result = StartingCurse;
            }
        }
    }
}
