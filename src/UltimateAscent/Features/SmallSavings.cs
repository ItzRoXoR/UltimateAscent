using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using Unity.Jobs.LowLevel.Unsafe;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace UltimateAscent.Features;

/// <summary>
/// "Smoother Game", the small things: work of the game's (and the engine's) that is done over and over for nothing.
/// <list type="bullet">
/// <item>Every sound that goes through the game's voice effects (six in one explosion of dynamite, two in each mushroom zombie)
/// looks through the whole scene, by name, for the Airport as it appears: 8 ms each. It is looked for once a scene.</item>
/// <item>The camera brings the overall volume up after loading, and then goes on setting it to what it is, every frame: 0.1-0.3 ms
/// each time, for the sound engine stops for it. Once it is all the way up, it is left alone.</item>
/// <item>The engine hands its small jobs out to a helper thread on every logical core. On a processor with many, waking them
/// takes longer than the jobs do: with one on every other core the game ran 6-7% faster in flight (a Ryzen 7 with 16: 15 of
/// them against 4-7). While a level loads, all of them are at work.</item>
/// <item>The game looks at every item on the map in every frame, whether its body is let go of, and at hundreds of plants and
/// the like, whether a scout is near (0.2-0.35 ms on the way to the Citadel): what lies there untouched, and those plants, are
/// looked at in every fourth frame. An item somebody takes is noticed at once, as in the game.</item>
/// </list>
/// </summary>
internal static class SmallSavings
{
    private const string AirportName = "Airport";

    /// <summary>With fewer helper threads than this there are none too many.</summary>
    private const int ManyHelpers = 8;
    private const int FewestHelpers = 4, MostHelpers = 8;

    private static GameObject airport;
    private static int lookedIn = -1;

    /// <summary>The number of helper threads this mod has set (0: the engine's own).</summary>
    private static int helpers;

    /// <summary>For the tests: how often the scene was looked through for the Airport, and how often it needn't be.</summary>
    internal static int LookedForAirport, KnewAirport;

    [HarmonyPatch]
    private static class AirportOnce
    {
        private static IEnumerable<MethodBase> TargetMethods()
        {
            yield return AccessTools.Method(typeof(VoiceObscuranceFilter), nameof(VoiceObscuranceFilter.Start));
            yield return AccessTools.Method(typeof(AmbienceAudio), nameof(AmbienceAudio.Start));
        }

        private static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
        {
            MethodInfo look = AccessTools.Method(typeof(GameObject), nameof(GameObject.Find), new[] { typeof(string) });
            return instructions.Select(i => i.Calls(look) ? new CodeInstruction(i) { operand = AccessTools.Method(typeof(SmallSavings), nameof(Find)) } : i);
        }
    }

    private static GameObject Find(string name)
    {
        if (name != AirportName || !Plugin.SmootherGame.Value)
        {
            return GameObject.Find(name);
        }
        int here = SceneManager.GetActiveScene().handle;
        if (here != lookedIn)
        {
            lookedIn = here;
            airport = GameObject.Find(name);
            LookedForAirport++;
        }
        else
        {
            KnewAirport++;
        }
        return airport;
    }

    [HarmonyPatch(typeof(MainCamera), nameof(MainCamera.Update))]
    private static class VolumeAllTheWayUp
    {
        private static bool Prefix()
        {
            if (!Plugin.SmootherGame.Value)
            {
                return true;
            }
            float volume = AudioListener.volume;
            if (volume != 1f && Mathf.Abs(1f - volume) < 0.002f)
            {
                // (It comes ever closer and never gets there; nobody hears a five-hundredth.)
                AudioListener.volume = volume = 1f;
            }
            return volume != 1f;
        }
    }

    [HarmonyPatch(typeof(Peak.ItemOptimizationManager), nameof(Peak.ItemOptimizationManager.Update))]
    private static class InTurns
    {
        [HarmonyPriority(Priority.Last)]
        private static bool Prefix(Peak.ItemOptimizationManager __instance, bool __runOriginal)
        {
            if (!__runOriginal || !Plugin.SmootherGame.Value)
            {
                return __runOriginal;
            }
            int turn = Time.frameCount & 3, number = 0;
            foreach (var each in Peak.ItemOptimizationManager.ITEM_DATA_LIST)
            {
                __instance.UpdateItemActivity(each.Value);
                if ((number++ & 3) == turn || each.Value.scriptsActive || each.Value.item.itemState != ItemState.Ground)
                {
                    __instance.UpdateItemScriptEnabled(each.Value);
                }
            }
            List<Peak.GenericOptimizer> others = Peak.ItemOptimizationManager.GENERIC_LIST;
            for (int i = turn; i < others.Count; i += 4)
            {
                others[i].UpdateOptimization();
            }
            return false;
        }
    }

    /// <summary>Every frame.</summary>
    internal static void Tick()
    {
        int wanted = 0;
        if (Plugin.SmootherGame.Value && !LoadingScreenHandler.loading && Character.localCharacter != null && JobsUtility.JobWorkerMaximumCount >= ManyHelpers)
        {
            wanted = Mathf.Clamp(Environment.ProcessorCount / 2 - 1, FewestHelpers, MostHelpers);
        }
        if (wanted == helpers)
        {
            return;
        }
        if (wanted > 0 && helpers == 0 && JobsUtility.JobWorkerCount != JobsUtility.JobWorkerMaximumCount)
        {
            // Somebody else has set it: it is theirs.
            return;
        }
        helpers = wanted;
        if (wanted > 0)
        {
            JobsUtility.JobWorkerCount = wanted;
        }
        else
        {
            JobsUtility.ResetJobWorkerCount();
        }
    }

    /// <summary>The engine's own number of helper threads again.</summary>
    internal static void GiveBack()
    {
        if (helpers != 0)
        {
            helpers = 0;
            JobsUtility.ResetJobWorkerCount();
        }
    }
}
