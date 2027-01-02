using HarmonyLib;
using UltimateAscent.Core;

namespace UltimateAscent.Features.Fixes;

/// <summary>
/// The dead fell ill (the user, 2027-01-02). Their bodies wait for a revival far off the mountain, and to the rising fog whoever is outside its circle is in it:
/// all the time they were dead it gave them cold (from ascent 18 on 5.5 poison a second), the nights chilled them too, and from ascent 22 on their injuries
/// grew. In the game a revival wipes all that, but from ascent 15 on it leaves a quarter (<see cref="A14_WorseItems"/>): up to 45 after a long wait.
/// <para>Now they keep what they died with, on every ascent, and what passes by itself still does. Only the curse for a teammate's death reaches them
/// (<see cref="A11_RuleZero"/>), and what is put back on their bar, as after rejoining (<c>fromRPC</c>).</para>
/// </summary>
[HarmonyPatch(typeof(CharacterAfflictions), nameof(CharacterAfflictions.AddStatus))]
internal static class DeadScouts
{
    /// <summary>For the tests: they fall ill as in the game.</summary>
    internal static bool AsInTheGame;

    [HarmonyPriority(Priority.First)]
    private static bool Prefix(CharacterAfflictions __instance, CharacterAfflictions.STATUSTYPE statusType, bool fromRPC, ref bool __result)
    {
        if (fromRPC || statusType == CharacterAfflictions.STATUSTYPE.Curse || !__instance.character.data.dead || !Rules.Owns(__instance.character) || AsInTheGame)
        {
            return true;
        }
        __result = false;
        return false;
    }
}
