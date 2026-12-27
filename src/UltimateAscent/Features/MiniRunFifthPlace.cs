using System.Collections;
using System.Linq;
using HarmonyLib;
using UltimateAscent.Core;

namespace UltimateAscent.Features;

/// <summary>
/// A custom run's Mini Run can start in a fifth place: at the last campfire, below the Kiln or the Citadel, whichever the
/// map has. The game offers the mountain's first four parts; its button on the Custom Run screen gets one more step,
/// "Biome 5", in the game's own words. The start is the game's own jump, as for the other four. With no campfire left to
/// end it the run ends where a climb does (on the Peak, from ascent 8 on in the Nadir), like the game's that starts in the
/// Caldera.
/// </summary>
internal static class MiniRunFifthPlace
{
    /// <summary>The setting's value: the part's number, as the game counts the four before it from the beach's 0.</summary>
    internal const int Value = (int)Segment.TheKiln;

    /// <summary>The button's text, and the game's own for the place before it (its row is copied: see <see cref="AscentCatalog"/>).</summary>
    internal const string LabelKey = "BIOME5";
    internal const string LabelBefore = "BIOME4";

    /// <summary>The game itself stops at the fourth place (should it ever get a fifth of its own, that one is used).</summary>
    private static bool ours;

    /// <summary>One step more for the setting, before the game loads the saved one (and before a lobby's is taken over).</summary>
    [HarmonyPatch(typeof(RunSettings), nameof(RunSettings.InitializeDefaultValues))]
    private static class OneMore
    {
        private static void Postfix()
        {
            if (RunSettings.defaultRunSettings.TryGetValue(nameof(RunSettings.SETTINGTYPE.MiniRunBiome), out RunSettings.RunSetting setting) && setting.maxValue == Value - 1)
            {
                setting.maxValue = Value;
                ours = true;
            }
        }
    }

    /// <summary>The button's text for it: the game reads the texts by the setting's value and has four.</summary>
    [HarmonyPatch(typeof(CustomOptionMulti), nameof(CustomOptionMulti.Refresh))]
    private static class Named
    {
        private static void Prefix(CustomOptionMulti __instance)
        {
            if (__instance.settingType == RunSettings.SETTINGTYPE.MiniRunBiome && __instance.labels != null && __instance.labels.Length == Value)
            {
                __instance.labels = __instance.labels.Append(LabelKey).ToArray();
            }
        }
    }

    /// <summary>The host's start: the game waits for the scout and the map, but only knows where to go for the four.</summary>
    [HarmonyPatch(typeof(RunManager), nameof(RunManager.JumpToMiniRunBiomeWhenReady))]
    private static class Starts
    {
        private static void Postfix(ref IEnumerator __result)
        {
            if (ours && RunSettings.GetValue(RunSettings.SETTINGTYPE.MiniRunBiome) == Value)
            {
                __result = ThenJump(__result);
            }
        }

        private static IEnumerator ThenJump(IEnumerator game)
        {
            while (game.MoveNext())
            {
                yield return game.Current;
            }
            MapHandler.JumpToSegment(Segment.TheKiln);
            Plugin.Log.LogInfo("Mini Run from the fifth place: the last campfire.");
        }
    }
}
