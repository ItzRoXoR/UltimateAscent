using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using UnityEngine;
using Zorro.Core.CLI;
using Debug = UnityEngine.Debug;

namespace UltimateAscent.Features;

/// <summary>
/// The game's start. For its developers' console it asks each method of everything that is loaded whether it is one of the
/// console's commands: the engine's, the system's and all mods', several hundred thousand of them, before the first picture. That
/// took 4 seconds, and 6 with some mods installed. Only what is built against the console can have one: asking those few finds
/// the same ones, in the same order, in no time.
/// </summary>
internal static class QuickStart
{
    [HarmonyPatch(typeof(ConsoleHandler), nameof(ConsoleHandler.ScanForConsoleCommands))]
    private static class CommandSearch
    {
        private static bool Prefix(ref List<ConsoleCommand> __result) => !Plugin.FasterLoading.Value || (__result = Quietly(Commands)) == null;
    }

    [HarmonyPatch(typeof(ConsoleHandler), nameof(ConsoleHandler.ScanForTypeParsers))]
    private static class ParserSearch
    {
        private static bool Prefix(ref Dictionary<Type, CLITypeParser> __result) => !Plugin.FasterLoading.Value || (__result = Quietly(Parsers)) == null;
    }

    /// <summary>
    /// As the mod starts: what the game needs first, and what it or this mod needs next, is read by the engine's own thread, while
    /// the main one is still at work on the start. (The list of the items is needed before the logos, the rest from then on.)
    /// </summary>
    internal static void FetchAhead()
    {
        if (Plugin.FasterLoading.Value)
        {
            Resources.LoadAsync<ItemDatabase>(nameof(ItemDatabase));
            foreach (string name in WarmUp.Prefabs.Append(A22_Episodes.BurstLook))
            {
                fetched[name] = Resources.LoadAsync<GameObject>(name);
            }
        }
    }

    /// <summary>(Held on to, or the engine would let go of them as the title comes.)</summary>
    private static readonly Dictionary<string, ResourceRequest> fetched = new Dictionary<string, ResourceRequest>();

    /// <summary>One of the prefabs that were fetched ahead, once it is there.</summary>
    internal static bool Fetched(string name, out GameObject prefab)
    {
        prefab = fetched.TryGetValue(name, out ResourceRequest coming) && coming.isDone ? coming.asset as GameObject : null;
        return prefab != null;
    }

    /// <summary>Null if it did not work out: the game searches its own way, then.</summary>
    private static T Quietly<T>(Func<T> search) where T : class
    {
        try
        {
            return search();
        }
        catch (Exception ex)
        {
            Plugin.Log.LogWarning($"The quick search for the console's commands failed, the game searches itself: {ex.Message}");
            return null;
        }
    }

    /// <summary>The library with the console, and all that is built against it.</summary>
    private static IEnumerable<Assembly> WithTheConsole()
    {
        Assembly library = typeof(ConsoleCommandAttribute).Assembly;
        string name = library.GetName().Name;
        return AppDomain.CurrentDomain.GetAssemblies().Where(assembly => assembly == library || !assembly.IsDynamic && assembly.GetReferencedAssemblies().Any(used => used.Name == name));
    }

    private static List<ConsoleCommand> Commands()
    {
        List<ConsoleCommand> commands = new List<ConsoleCommand>();
        foreach (Assembly assembly in WithTheConsole())
        {
            try
            {
                foreach (Type type in assembly.GetTypes())
                {
                    foreach (MethodInfo method in type.GetMethods(BindingFlags.Public | BindingFlags.Static | BindingFlags.Instance | BindingFlags.DeclaredOnly))
                    {
                        if (!method.IsDefined(typeof(ConsoleCommandAttribute), inherit: false))
                        {
                            continue;
                        }
                        if (!method.IsStatic)
                        {
                            // (The game would find one that is handed down in every class that has it, too. It has none.)
                            return null;
                        }
                        commands.Add(new ConsoleCommand(method));
                    }
                }
            }
            catch (Exception ex)
            {
                // (As the game does: one that needs something that is not there is passed over.)
                Debug.LogError(ex);
            }
        }
        return commands;
    }

    private static Dictionary<Type, CLITypeParser> Parsers()
    {
        Dictionary<Type, CLITypeParser> parsers = new Dictionary<Type, CLITypeParser>();
        foreach (Assembly assembly in WithTheConsole())
        {
            List<Type> found = new List<Type>();
            try
            {
                found.AddRange(assembly.GetTypes().Where(type => type.IsDefined(typeof(TypeParserAttribute), inherit: true)));
            }
            catch (Exception ex)
            {
                Debug.LogError(ex);
            }
            foreach (Type type in found)
            {
                Type reads = type.GetCustomAttribute<TypeParserAttribute>().ParseType;
                parsers.Add(reads, (CLITypeParser)Activator.CreateInstance(type));
                Debug.Log("Initialized Type Parser for " + reads);
            }
        }
        return parsers;
    }
}
