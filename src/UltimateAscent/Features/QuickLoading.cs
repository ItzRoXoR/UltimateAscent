using System;
using System.Collections;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;
using System.Threading.Tasks;
using HarmonyLib;
using UltimateAscent.Core;
using UnityEngine;
using UnityEngine.Audio;
using UnityEngine.SceneManagement;

namespace UltimateAscent.Features;

/// <summary>
/// Loading screens: much of their time went by with nothing being loaded. The game begins only 2 seconds after the key was pressed;
/// now what comes is read from that moment on, while the screen still closes, and put in place as soon as it is dark. The
/// aeroplane's flight in, eight seconds long, stood still with every long frame and had to be over before anything more was to be
/// seen, long after all was ready (it goes by a little faster now); and the airport was kept waiting for 3 seconds at the end,
/// though the game itself opens it at once after a lost climb. The long sounds of the maps are unpacked while the map is read on (<see cref="MapStream"/>). What is
/// to be seen and heard stays the same.
/// </summary>
internal static class QuickLoading
{
    /// <summary>A screen that covers so much of what is behind it is closed.</summary>
    private const float Dark = 0.999f;

    /// <summary>So much faster the aeroplane's flight in goes by from when the screen is dark, and what is left of it with everything ready.</summary>
    private const float Brisk = 1.5f, Hurry = 3f;

    private static bool On => Plugin.FasterLoading.Value;

    /// <summary>What the files with the maps are to be handed out as, worked out while the game starts.</summary>
    private static readonly ConcurrentDictionary<string, MapStream.Plan> plans = new ConcurrentDictionary<string, MapStream.Plan>(StringComparer.OrdinalIgnoreCase);

    /// <summary>The files that are open this way (the engine reads on in them for as long as the game runs), and those the engine did not take.</summary>
    private static readonly Dictionary<string, MapStream> open = new Dictionary<string, MapStream>(StringComparer.OrdinalIgnoreCase);
    private static readonly HashSet<string> refused = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

    /// <summary>For the tests: the files handed out this way, and their marked sounds; and how many scenes were read while the screen still closed.</summary>
    internal static readonly List<string> Said = new List<string>();
    internal static int Ahead { get; private set; }

    /// <summary>As the game starts.</summary>
    internal static void LookAhead()
    {
        if (!On)
        {
            return;
        }
        string folder = Application.streamingAssetsPath + "/maps";
        Task.Run(() =>
        {
            try
            {
                foreach (string path in Directory.GetFiles(folder, "*Levels*.assetBundle"))
                {
                    plans[path] = new MapStream.Plan(path);
                }
            }
            catch (Exception)
            {
                // (Each is looked at again as it is opened, and said to be wrong then.)
            }
        });
    }

    /// <summary>The game's own way of opening a file with maps goes through here.</summary>
    [HarmonyPatch]
    private static class OpenedAsStream
    {
        private static MethodBase TargetMethod()
        {
            Type steps = AccessTools.Method(typeof(MapBundleService.MapBundleData), nameof(MapBundleService.MapBundleData.Load))?.GetCustomAttribute<AsyncStateMachineAttribute>()?.StateMachineType;
            return steps != null ? AccessTools.Method(steps, "MoveNext") : null;
        }

        private static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> code)
        {
            MethodInfo from = AccessTools.Method(typeof(AssetBundle), nameof(AssetBundle.LoadFromFileAsync), new[] { typeof(string) });
            int found = 0;
            foreach (CodeInstruction one in code)
            {
                if (one.Calls(from))
                {
                    found++;
                    one.opcode = OpCodes.Call;
                    one.operand = AccessTools.Method(typeof(QuickLoading), nameof(Open));
                }
                yield return one;
            }
            if (found != 1)
            {
                Plugin.Log.LogWarning($"The maps' files are opened in {found} places instead of one.");
            }
        }
    }

    private static AssetBundleCreateRequest Open(string path)
    {
        if (On && !refused.Contains(path))
        {
            try
            {
                if (!plans.TryRemove(path, out MapStream.Plan plan))
                {
                    plan = new MapStream.Plan(path);
                }
                if (plan.Marked > 0)
                {
                    if (open.TryGetValue(path, out MapStream before))
                    {
                        // (Closed by the game, which does not happen, and opened again.)
                        before.Dispose();
                    }
                    MapStream stream = open[path] = plan.Open(path);
                    AssetBundleCreateRequest coming = AssetBundle.LoadFromStreamAsync(stream, 0u, 1u << 17);
                    coming.completed += _ =>
                    {
                        if (coming.assetBundle == null)
                        {
                            Plugin.Log.LogWarning($"The engine did not take {Path.GetFileName(path)} with its sounds marked; from now on it is opened the game's way.");
                            refused.Add(path);
                            open.Remove(path);
                            stream.Dispose();
                        }
                    };
                    Said.Add($"{Path.GetFileName(path)}: {plan.Marked} of {plan.Sounds} sounds marked");
                    return coming;
                }
                Plugin.Log.LogInfo($"{Path.GetFileName(path)} has no sounds this version knows how to mark; it is opened the game's way.");
            }
            catch (Exception ex)
            {
                Plugin.Log.LogWarning($"{Path.GetFileName(path)} could not be read ahead, it is opened the game's way: {ex.Message}");
            }
            refused.Add(path);
        }
        return AssetBundle.LoadFromFileAsync(path);
    }

    /// <summary>A loading screen of the kinds meant here is being made.</summary>
    private static bool loads;

    /// <summary>The scene the game has just said it will load, and in which frame it did.</summary>
    private static string next;
    private static int saidIn;

    /// <summary>The scene that is read while the screen still closes. The engine keeps it back until the game asks for it.</summary>
    private static string aheadOf;
    private static AsyncOperation ahead;

    internal static bool Level(string scene) => scene != null && scene.StartsWith(MapBaker.GeneratedLevelPrefix, StringComparison.Ordinal);

    [HarmonyPatch(typeof(LoadingScreenHandler), nameof(LoadingScreenHandler.Load))]
    private static class WhichScreen
    {
        /// <summary>(Not the white screens: those hide something in the middle of a climb. And not joining by a code, which waits on its own.)</summary>
        private static void Prefix(LoadingScreen.LoadingScreenType type) => loads = On && !LoadingScreenHandler.loading && (type == LoadingScreen.LoadingScreenType.Basic || type == LoadingScreen.LoadingScreenType.Plane);

        private static void Finalizer() => loads = false;
    }

    [HarmonyPatch(typeof(LoadingScreen), nameof(LoadingScreen.LoadingRoutine))]
    private static class BegunInTheDark
    {
        /// <summary>What the screen has to do gets its fading and waiting too: the screen itself goes straight on to it.</summary>
        private static void Prefix(LoadingScreen __instance, IEnumerator[] processList)
        {
            if (loads && processList != null && processList.Length > 0 && processList[0] != null && __instance.anim != null && __instance.group != null)
            {
                // (For a game alone it is still to disconnect first, and says it only then.)
                string scene = saidIn == Time.frameCount ? next : processList[0].GetType().Name.StartsWith($"<{nameof(MainMenu.StartOfflineModeRoutine)}>", StringComparison.Ordinal) ? "Airport" : null;
                processList[0] = InTheDark(__instance, processList[0], scene, __instance.FadeOutAudioCurve, __instance.loadStartYieldTime);
                __instance.FadeOutAudioCurve = new AnimationCurve();
                __instance.loadStartYieldTime = 0f;
            }
        }
    }

    /// <summary>Begins as soon as the screen is dark, while the sound still fades out (at the latest when the game would).</summary>
    private static IEnumerator InTheDark(LoadingScreen screen, IEnumerator process, string scene, AnimationCurve fade, float atTheLatest)
    {
        bool dark = false;
        if (scene == "Airport" || Level(scene))
        {
            screen.StartCoroutine(ReadAhead(scene, () => dark));
        }
        // With the time that goes by, not only with that of the frames: a long one no longer holds the animation up.
        screen.anim.updateMode = AnimatorUpdateMode.UnscaledTime;
        if (fade != null && fade.length > 0 && screen.Mixer != null)
        {
            screen.StartCoroutine(FadeOut(screen.Mixer, fade));
        }
        // (Its first picture is still to be worked out: until then it is as dark as it was drawn.)
        bool open = false;
        for (float until = Time.realtimeSinceStartup + atTheLatest; Time.realtimeSinceStartup < until && !(open && screen.group.alpha >= Dark);)
        {
            yield return null;
            open |= screen.group.alpha < Dark;
        }
        dark = true;
        bool ready = false;
        screen.StartCoroutine(HurryOn(screen.anim, () => ready));
        yield return process;
        ready = true;
    }

    /// <summary>The scene is asked for as the game would, but not to come yet. (Once the screen is dark the game asks itself.)</summary>
    private static IEnumerator ReadAhead(string scene, Func<bool> dark)
    {
        MapBundleService.MapBundleData file = null;
        if (Level(scene))
        {
            WarmUp.BeforeTheLevel(scene);
            file = int.TryParse(scene.Substring(MapBaker.GeneratedLevelPrefix.Length), out int number) ? GameHandler.GetService<MapBundleService>()?.LoadBundlesNearestIndex(number) : null;
            if (file == null)
            {
                yield break;
            }
        }
        while (file != null && file.Loading)
        {
            yield return null;
        }
        if (ahead == null && !dark())
        {
            AsyncOperation coming = SceneManager.LoadSceneAsync(scene);
            if (coming != null)
            {
                coming.allowSceneActivation = false;
                aheadOf = scene;
                ahead = coming;
            }
        }
    }

    [HarmonyPatch(typeof(SceneManager), nameof(SceneManager.LoadSceneAsync), typeof(string), typeof(LoadSceneParameters))]
    private static class AskedFor
    {
        /// <summary>It has been coming for a while, then. (If the game wants another one after all, this one comes first and goes at once: the engine does one after the other.)</summary>
        private static bool Prefix(string sceneName, LoadSceneParameters parameters, ref AsyncOperation __result)
        {
            if (ahead == null)
            {
                return true;
            }
            AsyncOperation coming = ahead;
            ahead = null;
            coming.allowSceneActivation = true;
            if (sceneName != aheadOf || parameters.loadSceneMode != LoadSceneMode.Single)
            {
                return true;
            }
            __result = coming;
            Ahead++;
            return false;
        }
    }

    /// <summary>The game's own fading, but as long as it is meant to be: the game counts every frame as a sixtieth of a second at most.</summary>
    private static IEnumerator FadeOut(AudioMixer mixer, AnimationCurve fade)
    {
        float began = Time.realtimeSinceStartup, length = fade[fade.length - 1].time;
        for (float at = 0f; at < length;)
        {
            yield return null;
            at = Mathf.Min(length, Time.realtimeSinceStartup - began);
            mixer.SetFloat("LoadingFade", Mathf.LerpUnclamped(-80f, 0f, fade.Evaluate(at)));
        }
    }

    /// <summary>What is left of the screen's own coming goes by faster; its going has its own pace again.</summary>
    private static IEnumerator HurryOn(Animator screen, Func<bool> ready)
    {
        int coming = screen.GetCurrentAnimatorStateInfo(0).fullPathHash;
        do
        {
            screen.speed = ready() ? Hurry : Brisk;
            yield return null;
        }
        while (screen.GetCurrentAnimatorStateInfo(0).fullPathHash == coming && !screen.IsInTransition(0));
        screen.speed = 1f;
    }

    [HarmonyPatch(typeof(LoadingScreenHandler), nameof(LoadingScreenHandler.LoadSceneProcess))]
    private static class WhatComes
    {
        /// <summary>And no wait at the airport: the screen stays black for a second more by itself. (First: <see cref="WarmUp"/> goes by how long the wait is.)</summary>
        [HarmonyPriority(Priority.First)]
        private static void Prefix(string sceneName, ref float extraYieldTimeOnEnd)
        {
            next = sceneName;
            saidIn = Time.frameCount;
            if (On && sceneName == "Airport")
            {
                extraYieldTimeOnEnd = 0f;
            }
        }
    }
}
