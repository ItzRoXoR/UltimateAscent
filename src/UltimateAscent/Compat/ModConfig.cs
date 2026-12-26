using System;
using System.Collections.Generic;
using System.Reflection;
using BepInEx.Bootstrap;
using BepInEx.Configuration;
using HarmonyLib;
using TMPro;
using UltimateAscent.Core;
using UnityEngine;
using UnityEngine.UI;
using Zorro.Settings;

namespace UltimateAscent.Compat;

/// <summary>
/// ModConfig (PEAKModding) shows every mod's settings in the game's settings menu, during a climb too. There the mod's own
/// are locked (<see cref="ConfigLock"/>): their rows cannot be used and say where they can be, with the label the game
/// has for its own settings that only the main menu can change. The one that stays open, and other mods' rows, are left alone.
/// </summary>
internal static class ModConfig
{
    internal const string Guid = "com.github.PEAKModding.PEAKLib.ModConfig";

    /// <summary>The note's middle above the bottom of its row, where the game has it in a row of its own height.</summary>
    private const float NoteHeight = 16f;

    private static bool? present;
    private static bool failed;

    internal static bool Present => present ??= Chainloader.PluginInfos.ContainsKey(Guid);

    private static Type Menu() => AccessTools.TypeByName("PEAKLib.ModConfig.Components.ModSettingsMenu");

    private static MethodBase ShowSettings() => Menu() != null ? AccessTools.Method(Menu(), "ShowSettings", Type.EmptyTypes) : null;

    /// <summary>The rows its menu shows.</summary>
    internal static List<SettingsUICell> Rows(object menu) => AccessTools.Field(menu.GetType(), "m_spawnedCells")?.GetValue(menu) as List<SettingsUICell>;

    /// <summary>The setting a row is for, or null.</summary>
    internal static ConfigEntryBase EntryOf(SettingsUICell row)
    {
        SettingInputUICell input = row != null && row.m_settingsContentParent != null ? row.m_settingsContentParent.GetComponentInChildren<SettingInputUICell>(true) : null;
        object setting = input != null ? AccessTools.Field(typeof(SettingInputUICell), "_listeningSetting")?.GetValue(input) : null;
        Type property = AccessTools.TypeByName("PEAKLib.ModConfig.IBepInExProperty");
        return setting != null && property != null && property.IsInstanceOfType(setting)
            ? AccessTools.Property(property, "ConfigBase")?.GetValue(setting) as ConfigEntryBase
            : null;
    }

    private static void Lock(SettingsUICell row)
    {
        foreach (Selectable control in row.m_settingsContentParent.GetComponentsInChildren<Selectable>(true))
        {
            control.interactable = false;
        }
        if (row.onlyOnMainMenu == null)
        {
            return;
        }
        foreach (TMP_Text label in row.onlyOnMainMenu.GetComponentsInChildren<TMP_Text>(true))
        {
            // The game's words for it leave the airport out.
            LocalizedText localized = label.GetComponent<LocalizedText>();
            if (localized != null)
            {
                UnityEngine.Object.DestroyImmediate(localized);
            }
            label.text = ConfigLock.Notice;
        }
        // Held by the row's bottom: ModConfigEnhance's rows are shorter than the game's.
        if (row.onlyOnMainMenu.transform is RectTransform note && note.parent == row.transform)
        {
            note.anchorMin = new Vector2(note.anchorMin.x, 0f);
            note.anchorMax = new Vector2(note.anchorMax.x, 0f);
            note.anchoredPosition = new Vector2(note.anchoredPosition.x, NoteHeight + (note.pivot.y - 0.5f) * note.rect.height);
        }
        row.onlyOnMainMenu.SetActive(true);
    }

    [HarmonyPatch]
    private static class LockedRows
    {
        private static bool Prepare() => Present && ShowSettings() != null;

        private static MethodBase TargetMethod() => ShowSettings();

        [HarmonyPriority(Priority.Last)]
        private static void Postfix(object __instance)
        {
            if (failed || !ConfigLock.Locked)
            {
                return;
            }
            try
            {
                foreach (SettingsUICell row in Rows(__instance) ?? new List<SettingsUICell>())
                {
                    ConfigEntryBase entry = EntryOf(row);
                    if (ConfigLock.Ours(entry) && !ConfigLock.Open(entry))
                    {
                        Lock(row);
                    }
                }
            }
            catch (Exception ex)
            {
                failed = true;
                Plugin.Log.LogWarning("ModConfig's rows for this mod could not be shown as locked (they are): " + ex.Message);
            }
        }
    }
}
