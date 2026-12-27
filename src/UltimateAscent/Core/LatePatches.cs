using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using HarmonyLib.Public.Patching;
using MonoMod.RuntimeDetour;
using Peak.Network;
using UltimateAscent.Features;
using UnityEngine.SceneManagement;

namespace UltimateAscent.Core;

/// <summary>
/// The mod changes more than five hundred of the game's functions. The patching library builds each anew, 5 to 10 ms, and does so
/// again for every part of the mod that changes the same one: five seconds before the game's first picture, for functions of which
/// hardly one is used before a climb. With "Faster Loading" on they are only noted as the game starts, in the same order, and built
/// while the logos are on, each once and a few with every frame. All of them are ready before the title comes, however short the
/// logos are.
/// </summary>
internal static class LatePatches
{
    /// <summary>The game's own that are at work before the title: these are built at once. So is everything that is not the game's own (the engine draws from the first picture on).</summary>
    private static readonly Type[] AtOnce = { typeof(RunSettings), typeof(Pretitle), typeof(GameBooter), typeof(NetworkingUtilities) };

    /// <summary>One of the game's functions that is built later. The library goes through this for whoever changes it, and gets all that has been noted for it.</summary>
    private sealed class Later : ManagedMethodPatcher
    {
        /// <summary>What has built it for another mod, if one has changed it before this one began: with that it goes on.</summary>
        internal readonly MethodPatcher before;
        internal bool noted, built;

        internal Later(MethodBase original, MethodPatcher before = null) : base(original) => this.before = before;

        public override MethodBase DetourTo(MethodBase replacement)
        {
            if (noting)
            {
                noted = true;
                return null;
            }
            built = true;
            return before != null ? before.DetourTo(replacement) : base.DetourTo(replacement);
        }
    }

    private static readonly Queue<Later> waiting = new Queue<Later>();

    /// <summary>The library's own list of who builds which function.</summary>
    private static Dictionary<MethodBase, MethodPatcher> builders;
    private static readonly Stopwatch clock = new Stopwatch();
    private static Harmony harmony;
    private static bool noting;
    private static Action<MethodBase, RuntimeMethodHandle> keepWhole;

    /// <summary>For the tests: how many were built later, how long that took (ms), and in how many frames.</summary>
    internal static int Built { get; private set; }
    internal static double Milliseconds { get; private set; }
    internal static int Frames { get; private set; }
    internal static bool Busy => waiting.Count > 0;

    /// <summary>What is changed from here on is only noted, up to <see cref="Noted"/>.</summary>
    internal static void Note(Harmony by)
    {
        if (!Plugin.FasterLoading.Value || !BeforeTheTitle(SceneManager.GetActiveScene().name))
        {
            return;
        }
        MethodInfo disable = AccessTools.Method(DetourHelper.Runtime.GetType(), "DisableInlining", new[] { typeof(MethodBase), typeof(RuntimeMethodHandle) });
        if (disable == null)
        {
            // (Another version of the library: as before, then.)
            return;
        }
        keepWhole = (Action<MethodBase, RuntimeMethodHandle>)Delegate.CreateDelegate(typeof(Action<MethodBase, RuntimeMethodHandle>), DetourHelper.Runtime, disable);
        harmony = by;
        noting = true;
        PatchManager.ResolvePatcher += Resolve;
        // What another mod has changed stays as that left it until then. (True Final Ascent has changed two hundred of the same ones.)
        builders = AccessTools.Field(typeof(PatchManager), "MethodPatchers")?.GetValue(null) as Dictionary<MethodBase, MethodPatcher>;
        if (builders != null)
        {
            lock (builders)
            {
                foreach (KeyValuePair<MethodBase, MethodPatcher> other in builders.Where(each => CanWait(each.Key, each.Value)).ToList())
                {
                    builders[other.Key] = new Later(other.Key, other.Value);
                }
            }
        }
    }

    internal static void Noted()
    {
        PatchManager.ResolvePatcher -= Resolve;
        noting = false;
        if (builders != null)
        {
            lock (builders)
            {
                foreach (Later later in builders.Values.OfType<Later>().Where(each => each.before != null).ToList())
                {
                    if (later.noted)
                    {
                        waiting.Enqueue(later);
                    }
                    else
                    {
                        builders[later.Original] = later.before;
                    }
                }
            }
        }
    }

    /// <summary>The library asks once for each function who is to build it.</summary>
    private static void Resolve(object sender, PatchManager.PatcherResolverEventArgs asked)
    {
        MethodBase original = asked.Original;
        if (!CanWait(original, asked.MethodPatcher))
        {
            return;
        }
        // (A short one could be written into the functions that call it, if one of these is translated before it is changed. The library forbids that too, but only as it builds it.)
        keepWhole(original, original.MethodHandle);
        Later later = new Later(original);
        waiting.Enqueue(later);
        asked.MethodPatcher = later;
    }

    /// <summary>One of the game's own that is changed in the usual way and is not at work before the title.</summary>
    private static bool CanWait(MethodBase original, MethodPatcher builder)
        => builder?.GetType() == typeof(ManagedMethodPatcher) && original.DeclaringType != null && original.DeclaringType.Assembly == typeof(Character).Assembly
           && !original.DeclaringType.IsGenericType && !original.IsGenericMethod && !IsOf(original.DeclaringType, AtOnce);

    /// <summary>One of these, or inside one of them (what a function with waits in it is made of).</summary>
    private static bool IsOf(Type type, Type[] these)
    {
        for (; type != null; type = type.DeclaringType)
        {
            if (these.Contains(type))
            {
                return true;
            }
        }
        return false;
    }

    private static bool BeforeTheTitle(string scene) => string.IsNullOrEmpty(scene) || scene == MainMenu.BootSceneName;

    /// <summary>Some more of them.</summary>
    internal static void Tick()
    {
        if (waiting.Count == 0)
        {
            return;
        }
        if (!BeforeTheTitle(SceneManager.GetActiveScene().name))
        {
            Finish();
            return;
        }
        double share = Logos.Share;
        Frames++;
        clock.Restart();
        while (waiting.Count > 0 && clock.Elapsed.TotalMilliseconds < share)
        {
            Build(waiting.Dequeue());
        }
        Milliseconds += clock.Elapsed.TotalMilliseconds;
    }

    /// <summary>All the rest at once: the title is about to come.</summary>
    internal static void Finish()
    {
        if (waiting.Count == 0)
        {
            return;
        }
        Frames++;
        clock.Restart();
        while (waiting.Count > 0)
        {
            Build(waiting.Dequeue());
        }
        Milliseconds += clock.Elapsed.TotalMilliseconds;
    }

    private static void Build(Later one)
    {
        if (one.before != null)
        {
            lock (builders)
            {
                builders[one.Original] = one.before;
            }
        }
        if (one.built)
        {
            // (Another mod has changed it meanwhile: with that all was built.)
            return;
        }
        Built++;
        try
        {
            harmony.CreateProcessor(one.Original).Patch();
        }
        catch (Exception ex)
        {
            Plugin.Log.LogError($"{one.Original.DeclaringType?.Name}.{one.Original.Name} could not be changed; these rules are off: {Changing(one.Original)}. {ex.GetBaseException().Message}");
        }
    }

    /// <summary>The parts of this mod that change it.</summary>
    private static string Changing(MethodBase original)
    {
        Patches all = Harmony.GetPatchInfo(original);
        return all == null ? "" : string.Join(", ", all.Prefixes.Concat(all.Postfixes).Concat(all.Transpilers).Concat(all.Finalizers).Concat(all.ILManipulators)
            .Where(patch => patch.owner == Plugin.Guid).Select(patch => patch.PatchMethod.DeclaringType?.FullName).Distinct());
    }
}
