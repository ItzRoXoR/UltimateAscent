using HarmonyLib;
using Peak.Afflictions;
using UnityEngine;

namespace UltimateAscent.Features;

/// <summary>
/// Blindness (a ghost's burst, a shroomberry, a clown chest's trick) is cured by the First Aid Kit and the Cure-All
/// (in Russian the Medkit and the Panacea): using one takes the blindness away along with what it heals, on every
/// ascent. The game's own effects of the two items are unchanged. The game blinds in two parts: the blindness effect,
/// and the glare on the screen ("BLIND"), which runs on its own timer; both go.
/// <para>A revival ends it as well, on every ascent (the user, 2027-01-02). The game takes the blindness away then, as it
/// does every effect, but left the glare on the screen for the rest of its time: up to 3 minutes after a flash plant from ascent 17 on.</para>
/// <para>The white fog of the Gloom's small spirits (17) clears with the Cure-All only (the user, 2027-01-02), however it
/// heals the scout: drunk, fed to them by another, or burst close by.</para>
/// </summary>
internal static class BlindnessCures
{
    internal const string FirstAidKitPrefab = "FirstAidKit";
    internal const string CureAllPrefab = "Cure-All";

    /// <summary>
    /// What a Cure-All bursts into when it is thrown hard enough or cooked: three areas in one, for most ailments, hunger and
    /// curse, all of the same reach (3 m). This is the first one's name.
    /// </summary>
    internal const string CureAllBurst = "AOE_CureAll";

    internal static bool Cures(Item item) => Is(item, FirstAidKitPrefab) || Is(item, CureAllPrefab);

    private static bool Is(Item item, string prefab) => item != null && item.gameObject.name.StartsWith(prefab, System.StringComparison.Ordinal);

    /// <summary>The glare's name; the game sets its time left to what it is given.</summary>
    private const string BlindScreen = "BLIND";

    /// <summary>Both items heal through status changes (each runs several); the first one takes the blindness away.</summary>
    [HarmonyPatch(typeof(Action_ModifyStatus), nameof(Action_ModifyStatus.RunAction))]
    private static class CuresBlindness
    {
        private static void Postfix(Action_ModifyStatus __instance)
        {
            Character character = __instance.item != null ? __instance.item.holderCharacter : null;
            if (character == null || !character.IsLocal || !Cures(__instance.item))
            {
                return;
            }
            CharacterAfflictions afflictions = character.refs.afflictions;
            while (afflictions.HasAfflictionType(Affliction.AfflictionType.Blind, out Affliction blind))
            {
                afflictions.RemoveAffliction(blind);
            }
            character.AddIllegalStatus(BlindScreen, 0f);
            if (Is(__instance.item, CureAllPrefab))
            {
                GloomSpirits.ClearWhiteFog();
            }
        }
    }

    /// <summary>For the tests: the glare stays on the screen after a revival, as in the game.</summary>
    internal static bool AsInTheGame;

    /// <summary>Whatever takes the blindness off this player's scout (a revival, the way into the Nadir) takes it off their screen too.</summary>
    [HarmonyPatch(typeof(Affliction_Blind), nameof(Affliction_Blind.OnRemoved))]
    private static class GoneFromTheScreenToo
    {
        private static void Postfix(Affliction_Blind __instance)
        {
            if (__instance.character != null && __instance.character.IsLocal && !AsInTheGame)
            {
                __instance.character.AddIllegalStatus(BlindScreen, 0f);
            }
        }
    }

    /// <summary>Ended early, the glare stays as strong as it was: the next one would be there at once instead of growing.</summary>
    [HarmonyPatch(typeof(IllegalScreenEffect), nameof(IllegalScreenEffect.AddStatus))]
    private static class GrowsAgain
    {
        private static void Postfix(IllegalScreenEffect __instance, string status, float duration)
        {
            if (duration <= 0f && __instance.mat != null && !AsInTheGame && string.Equals(status, __instance.statusName, System.StringComparison.OrdinalIgnoreCase))
            {
                __instance.mat.SetFloat(__instance.shaderVarName, 0f);
            }
        }
    }

    /// <summary>Every player's game heals its own scout when a Cure-All bursts; whom it heals, it also takes the white fog off.</summary>
    [HarmonyPatch(typeof(AOE), nameof(AOE.Explode))]
    private static class BurstClearsWhiteFog
    {
        private static void Postfix(AOE __instance)
        {
            Character scout = Character.localCharacter;
            if (scout == null || (GloomSpirits.Blind <= 0f && GloomSpirits.Around.Count == 0) || !__instance.name.StartsWith(CureAllBurst, System.StringComparison.Ordinal))
            {
                return;
            }
            float far = Vector3.Distance(__instance.transform.position, scout.Center);
            if (far <= __instance.range && __instance.GetFactor(far) >= __instance.minFactor)
            {
                GloomSpirits.ClearWhiteFog();
            }
        }
    }
}
