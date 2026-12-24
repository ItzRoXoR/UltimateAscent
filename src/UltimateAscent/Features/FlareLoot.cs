using HarmonyLib;

namespace UltimateAscent.Features;

/// <summary>
/// From ascent 8 luggage holds no Flares (the user's): lit at the peak they no longer call the rescue helicopter there, a
/// climb being won only in the Nadir. It follows the game's own rule for that (<see cref="Ascents.shouldRequireNadir"/>),
/// so it goes for a custom run on such an ascent too, and with the config's "Ascent 8" off (<see cref="Ascent8Switch"/>)
/// luggage holds Flares as in the game: they call the helicopter again then, and from ascent 4 the peak has none of its
/// own. The game leaves out what may not spawn before it picks, so luggage holds as many items as ever.
/// </summary>
internal static class FlareLoot
{
    [HarmonyPatch(typeof(Item), nameof(Item.IsValidToSpawn))]
    private static class OnlyWhereTheyCallTheHelicopter
    {
        private static void Postfix(Item __instance, ref bool __result)
        {
            if (__result && Ascents.shouldRequireNadir && __instance.TryGetComponent(out Flare _))
            {
                __result = false;
            }
        }
    }
}
