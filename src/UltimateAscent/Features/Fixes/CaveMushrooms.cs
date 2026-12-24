using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using Photon.Pun;
using UltimateAscent.Core;
using UnityEngine;

namespace UltimateAscent.Features.Fixes;

/// <summary>
/// On every ascent: the mines and bombs in the Roots' caves go off (the user's report: some could be walked over). A
/// mushroom a scout steps on (or an item hits) tells every game its number among its neighbours, and the relay above them
/// looks that number up among its own children. In the caves they hang deeper, inside the cave's own rock, so their
/// numbers meant the caves' rocks and nothing went off, for anyone: 45 to 175 of them on each of the 107 maps with the
/// Roots, one in six there, and none anywhere else (all 208 maps of PEAK 3.2 looked through). What hangs deeper now goes
/// by its number among everything below the relay that can go off, sent as a negative number, and that is where the relay
/// looks it up. The rest keep the game's numbers. The host's game sends it, so it is the host who needs this fix; a player
/// without it sees and feels what they did before: nothing.
/// </summary>
internal static class CaveMushrooms
{
    /// <summary>For the tests: the game's numbers again (to compare), and how many went off by this fix's.</summary>
    internal static bool Off;
    internal static int WentOff;

    /// <summary>The number that what was stepped on sends: the game's, or this fix's where the relay would look in the wrong place.</summary>
    internal static int NumberOf(Transform steppedOn)
    {
        int number = steppedOn.GetSiblingIndex();
        PhotonView view = Off || !Plugin.Ready || !Rules.InRun ? null : steppedOn.GetComponentInParent<PhotonView>();
        if (view == null || view.transform == steppedOn.parent || !view.TryGetComponent(out TriggerRelay relay))
        {
            return number;
        }
        int below = Array.IndexOf(relay.GetComponentsInChildren<TriggerEvent>(true), steppedOn.GetComponent<TriggerEvent>());
        return below >= 0 ? -1 - below : number;
    }

    [HarmonyPatch(typeof(TriggerEvent), nameof(TriggerEvent.TriggerEntered))]
    private static class NumberSent
    {
        private static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
        {
            List<CodeInstruction> code = instructions.ToList();
            MethodInfo games = AccessTools.Method(typeof(Transform), nameof(Transform.GetSiblingIndex));
            CodeInstruction asked = code.Find(i => i.Calls(games));
            if (asked == null)
            {
                Plugin.Log.LogWarning("What a scout steps on tells the others in another way now: the mines and bombs in the Roots' caves may not go off.");
                return code;
            }
            asked.opcode = OpCodes.Call;
            asked.operand = AccessTools.Method(typeof(CaveMushrooms), nameof(NumberOf));
            return code;
        }
    }

    /// <summary>On every game: a number of this fix's is looked up among everything below the relay that can go off.</summary>
    [HarmonyPatch(typeof(TriggerRelay), nameof(TriggerRelay.RPCA_Trigger))]
    private static class NumberLookedUp
    {
        private static bool Prefix(TriggerRelay __instance, int childID)
        {
            if (childID >= 0)
            {
                return true;
            }
            TriggerEvent[] below = __instance.GetComponentsInChildren<TriggerEvent>(true);
            int index = -1 - childID;
            if (index < below.Length)
            {
                WentOff++;
                below[index].Trigger();
            }
            return false;
        }
    }
}
