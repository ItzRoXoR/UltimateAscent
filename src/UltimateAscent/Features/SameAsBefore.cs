using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using UnityEngine;

namespace UltimateAscent.Features;

/// <summary>
/// "Smoother Game", what the engine is told anew in every frame though there is nothing new to be seen. The light of the day turns in every
/// frame by far less than can be seen, and each time every thing on the mountain is lit anew: here it is turned as soon as there is
/// something to be seen of it. (The pane the game draws its fog on: <see cref="ManyAtOnce"/>. The guidebook left behind on the beach,
/// its pages turned over and over by an animation long over: <see cref="FarAnimations"/>.)
/// </summary>
internal static class SameAsBefore
{
    /// <summary>A quarter of the smallest step from one brightness to the next that a screen can show.</summary>
    private const float Unseen = 0.25f / 255f;

    /// <summary>For the tests: as in the game; and how often there was nothing to tell.</summary>
    internal static bool LightOff;
    internal static int LightSame;

    [HarmonyPatch(typeof(AmbienceManager), nameof(AmbienceManager.Update))]
    private static class LightInSteps
    {
        private static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
        {
            MethodInfo turn = AccessTools.PropertySetter(typeof(RenderSettings), nameof(RenderSettings.ambientLight));
            return instructions.Select(i => i.Calls(turn) ? new CodeInstruction(i) { operand = AccessTools.Method(typeof(SameAsBefore), nameof(TurnLight)) } : i);
        }
    }

    private static void TurnLight(Color light)
    {
        if (Plugin.SmootherGame.Value && !LightOff)
        {
            Color now = RenderSettings.ambientLight;
            if (Mathf.Abs(light.r - now.r) < Unseen && Mathf.Abs(light.g - now.g) < Unseen && Mathf.Abs(light.b - now.b) < Unseen)
            {
                LightSame++;
                return;
            }
        }
        RenderSettings.ambientLight = light;
    }
}
