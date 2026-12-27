using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using BepInEx.Configuration;
using HarmonyLib;

namespace UltimateAscent.Core;

/// <summary>
/// The mod's settings can be changed in the main menu and at the airport only. During a climb they stay as they were when
/// it began, whatever tries to change them (ModConfig's menu, a preset, the file read again): every way goes through the
/// setting's own setter, which leaves them alone then. Nothing is written to the player's file either.
/// How bright the picture is stays open (it changes nothing about the climb, and only there does one see it), and so do the
/// mod's keys, like the game's own.
/// </summary>
internal static class ConfigLock
{
    /// <summary>What a locked setting's row says in a settings menu (<see cref="Compat.ModConfig"/>).</summary>
    internal const string Notice = "Main menu or airport only";

    /// <summary>Off in the test harness, which switches rules during its climbs.</summary>
    internal static bool Enforced = true;

    private static bool byTheMod;

    /// <summary>A climb is on (the game's start-up scene is none).</summary>
    internal static bool Locked => Enforced && Plugin.Ready && Rules.InRun && Rules.ActiveScene != "Pretitle";

    /// <summary>One of this mod's own settings.</summary>
    internal static bool Ours(ConfigEntryBase entry) => entry != null && Plugin.Instance != null && entry.ConfigFile == Plugin.Instance.Config;

    /// <summary>One of them that can be changed at any time (<see cref="Features.Brightness"/>, <see cref="Features.OwnKeys"/>).</summary>
    internal static bool Open(ConfigEntryBase entry) => entry == Plugin.BrightnessBoost || Features.OwnKeys.Keeps(entry);

    /// <summary>The mod's own record in its config (the highest unlocked ascent) is kept during a climb too.</summary>
    internal static void Write<T>(ConfigEntry<T> entry, T value)
    {
        byTheMod = true;
        try
        {
            entry.Value = value;
        }
        finally
        {
            byTheMod = false;
        }
    }

    [HarmonyPatch]
    private static class NoChangesDuringAClimb
    {
        /// <summary>The setter for each kind of value the mod's settings have (yes/no and whole numbers; only the keys are texts).</summary>
        private static IEnumerable<MethodBase> TargetMethods()
        {
            return ((IEnumerable<KeyValuePair<ConfigDefinition, ConfigEntryBase>>)Plugin.Instance.Config)
                .Select(setting => setting.Value.SettingType).Where(type => type.IsValueType).Distinct()
                .Select(type => (MethodBase)AccessTools.PropertySetter(typeof(ConfigEntry<>).MakeGenericType(type), "Value"));
        }

        private static bool Prefix(ConfigEntryBase __instance)
        {
            if (byTheMod || !Locked || !Ours(__instance) || Open(__instance))
            {
                return true;
            }
            Plugin.Debug($"'{__instance.Definition.Key}' stays as it is: settings can be changed in the main menu or at the airport only.");
            return false;
        }
    }
}
