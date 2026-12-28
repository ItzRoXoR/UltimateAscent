using HarmonyLib;

namespace UltimateAscent.Features.Fixes;

/// <summary>
/// What the map holds ready to be taken (the gem on a scout statue, a Napberry, a pile of snow, the Mesa's cactus balls)
/// goes to one scout, on every ascent (the user's, 2026-12-28). The host hands it out. When two scouts took it at the same
/// moment, its game put one into the second scout's slots too, looked only then whether the thing was still there, and told
/// them no. So they had a gem they could not hold, and on their game it stood on the statue again, to be taken as often as
/// they liked: the next ones, in an ordinary slot, were real. A cactus ball two scouts touched at once was back for
/// everyone, while it was already stuck to the first.
/// <list type="bullet">
/// <item>The host looks first now. Who asks for what is already taken gets nothing; on their game it has been hidden since
/// they reached for it, and it stays so.</item>
/// <item>The host's no puts nothing back that has been taken: with a host who plays without the mod (or with an older one)
/// the scout who came too late could go on taking it.</item>
/// </list>
/// A no for any other reason (no slot left while climbing) puts it back, as in the game.
/// </summary>
internal static class TakenOnce
{
    /// <summary>For the tests: off, everything goes the game's way (to compare).</summary>
    internal static bool Off;

    /// <summary>For the tests: scouts who came too late, and noes that would have put back what was taken.</summary>
    internal static int TooLate;
    internal static int KeptAway;

    private static bool IsTaken(FakeItemManager manager, int index) => !Off && manager.TryGetFakeItem(index, out FakeItem thing) && thing.pickedUp;

    [HarmonyPatch(typeof(FakeItemManager), nameof(FakeItemManager.RPC_RequestFakeItemPickup))]
    private static class HandedOutOnce
    {
        private static bool Prefix(FakeItemManager __instance, int fakeItemIndex)
        {
            if (!IsTaken(__instance, fakeItemIndex))
            {
                return true;
            }
            TooLate++;
            return false;
        }
    }

    [HarmonyPatch(typeof(FakeItemManager), nameof(FakeItemManager.RPC_RequestStickFakeItemToPlayer))]
    private static class StuckToOne
    {
        private static bool Prefix(FakeItemManager __instance, int fakeItemIndex)
        {
            if (!IsTaken(__instance, fakeItemIndex))
            {
                return true;
            }
            TooLate++;
            return false;
        }
    }

    [HarmonyPatch(typeof(FakeItemManager), nameof(FakeItemManager.RPC_DenyFakeItemPickup))]
    private static class StaysTaken
    {
        private static bool Prefix(FakeItemManager __instance, int fakeItemIndex)
        {
            if (!IsTaken(__instance, fakeItemIndex))
            {
                return true;
            }
            KeptAway++;
            return false;
        }
    }
}
