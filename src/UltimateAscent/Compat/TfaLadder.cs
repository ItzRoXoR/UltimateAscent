using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;

namespace UltimateAscent.Compat;

/// <summary>
/// True Final Ascent asks for the list of the ascents at every change of the boarding pass, and has the patching library look
/// through every type of the game and the mods for "AscentData" each time: the picture stood still for 45 ms at each click on an
/// arrow, and for twice as long as the pass opened first. It gets the same type at once.
/// </summary>
[HarmonyPatch]
internal static class TfaLadder
{
    private static MethodBase ladder;

    private static bool Prepare() => ladder != null || (Tfa.Present && (ladder = Find()) != null);

    private static MethodBase TargetMethod() => ladder;

    private static MethodBase Find()
    {
        Type difficulty = OtherMods.Find("TrueFinalAscent.FinalAscentDifficulty");
        return difficulty != null ? AccessTools.Method(difficulty, "Ladder", Type.EmptyTypes) : null;
    }

    private static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> code) =>
        code.MethodReplacer(AccessTools.Method(typeof(AccessTools), nameof(AccessTools.TypeByName)), AccessTools.Method(typeof(TfaLadder), nameof(Named)));

    private static Type Named(string name) => OtherMods.Find(name) ?? AccessTools.TypeByName(name);
}
