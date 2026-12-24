using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;

namespace UltimateAscent.Features;

/// <summary>
/// On every ascent with scout statues: a statue brings back only the dead. The game's counts a scout who is knocked out,
/// the death timer still running, as one to revive too, so a statue used meanwhile revived them instead of handing out its
/// item. Now a knocked-out scout is no reason to revive: with nobody dead the statue gives its item (and says so when
/// looked at), and with someone dead it revives the dead and leaves the knocked-out to their teammates.
/// </summary>
internal static class StatueRevives
{
    /// <summary>Any scout is dead (the game's <see cref="Character.PlayerIsDeadOrDown"/> without the knocked-out).</summary>
    private static bool PlayerIsDead()
    {
        foreach (Character scout in Character.AllCharacters)
        {
            if (scout.data.dead)
            {
                return true;
            }
        }
        return false;
    }

    /// <summary>In place of "is knocked out" where the statue picks whom to revive ("is dead" is asked before it).</summary>
    private static bool KnockedOutCounts(CharacterData data) => false;

    /// <summary>What the statue says when looked at, whether it revives or gives its item, and whom it revives.</summary>
    [HarmonyPatch]
    internal static class OnlyTheDead
    {
        internal static IEnumerable<MethodBase> TargetMethods()
        {
            yield return AccessTools.Method(typeof(RespawnChest), nameof(RespawnChest.GetInteractionText));
            yield return AccessTools.Method(typeof(RespawnChest), nameof(RespawnChest.SpawnItems));
            yield return AccessTools.Method(typeof(RespawnChest), nameof(RespawnChest.RespawnAllPlayersHere));
        }

        private static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions, MethodBase original)
        {
            MethodInfo deadOrDown = AccessTools.Method(typeof(Character), nameof(Character.PlayerIsDeadOrDown));
            FieldInfo knockedOut = AccessTools.Field(typeof(CharacterData), nameof(CharacterData.fullyPassedOut));
            int replaced = 0;
            foreach (CodeInstruction instruction in instructions)
            {
                string instead = instruction.Calls(deadOrDown) ? nameof(PlayerIsDead) : instruction.LoadsField(knockedOut) ? nameof(KnockedOutCounts) : null;
                if (instead == null)
                {
                    yield return instruction;
                    continue;
                }
                replaced++;
                yield return new CodeInstruction(OpCodes.Call, AccessTools.Method(typeof(StatueRevives), instead)).MoveLabelsFrom(instruction).MoveBlocksFrom(instruction);
            }
            if (replaced != 1)
            {
                Plugin.Log.LogWarning($"Scout statues: RespawnChest.{original.Name} is not as expected ({replaced} places changed); it may still count the knocked-out.");
            }
        }
    }
}
