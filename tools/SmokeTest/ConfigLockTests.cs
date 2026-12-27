using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using BepInEx.Configuration;
using HarmonyLib;
using TMPro;
using UltimateAscent.Compat;
using UltimateAscent.Core;
using UltimateAscent.Features;
using UnityEngine;
using UnityEngine.UI;

namespace UltimateAscent.SmokeTest;

/// <summary>
/// The mod's settings can be changed in the main menu and at the airport, not during a climb (configlock): by every way
/// there is to write them, and in ModConfig's own menu when it is there (-WithMods).
/// </summary>
internal sealed partial class Runner
{
    /// <summary>The lock as the mod ships it (the harness takes it off for its other checks).</summary>
    internal static bool LockAsShipped;

    /// <summary>Another mod's setting (the harness's own), never locked.</summary>
    internal static ConfigEntry<bool> AnotherMods;

    private static Dictionary<string, object> AllSettings()
    {
        return ((IEnumerable<KeyValuePair<ConfigDefinition, ConfigEntryBase>>)UltimateAscent.Plugin.Instance.Config)
            .ToDictionary(pair => pair.Key.ToString(), pair => pair.Value.BoxedValue);
    }

    private static string Changed(Dictionary<string, object> before)
    {
        Dictionary<string, object> now = AllSettings();
        return string.Join(", ", before.Where(pair => !Equals(pair.Value, now[pair.Key])).Select(pair => $"{pair.Key}: {pair.Value} -> {now[pair.Key]}"));
    }

    /// <summary>Where they may be changed: one setting written the ways a menu and the file write it, and back.</summary>
    private void SettingsOpen(string where)
    {
        ConfigLock.Enforced = true;
        ConfigFile file = UltimateAscent.Plugin.Instance.Config;
        bool saves = file.SaveOnConfigSet;
        ConfigEntry<bool> icons = UltimateAscent.Plugin.EffectIcons;
        bool was = icons.Value;
        try
        {
            file.SaveOnConfigSet = false;
            bool locked = ConfigLock.Locked;
            icons.BoxedValue = !was;
            bool menu = icons.Value != was;
            icons.SetSerializedValue(was ? "true" : "false");
            bool text = icons.Value == was;
            Check($"the settings can be changed {where}", LockAsShipped && !locked && menu && text, $"the lock on as shipped {LockAsShipped}, locked here {locked} (scene {Rules.ActiveScene}); changed as a menu does {menu}, as the file does {text}");
        }
        finally
        {
            icons.Value = was;
            file.SaveOnConfigSet = saves;
            ConfigLock.Enforced = false;
        }
    }

    private IEnumerator ConfigLockAirport()
    {
        SettingsOpen("at the airport");
        yield return ModConfigRows(false);
    }

    private IEnumerator ConfigLockCheck()
    {
        ConfigFile file = UltimateAscent.Plugin.Instance.Config;
        bool saves = file.SaveOnConfigSet;
        string path = file.ConfigFilePath;
        string asFound = File.Exists(path) ? File.ReadAllText(path) : null;
        // (The harness has settings of its own in memory only: with them in the file, whatever is saved later writes the same again.)
        file.Save();
        string onDisk = File.ReadAllText(path);
        Dictionary<string, object> before = AllSettings();
        int events = 0;
        void Count(object sender, SettingChangedEventArgs args) => events++;
        file.SettingChanged += Count;
        ConfigLock.Enforced = true;
        try
        {
            // Every setting, as a menu writes it (saved at once, as for a player).
            file.SaveOnConfigSet = true;
            foreach (KeyValuePair<ConfigDefinition, ConfigEntryBase> pair in ((IEnumerable<KeyValuePair<ConfigDefinition, ConfigEntryBase>>)file).ToList())
            {
                pair.Value.BoxedValue = pair.Value.BoxedValue switch { bool on => !on, int number => number == 3 ? 4 : 3, _ => "<Keyboard>/k" };
            }
            UltimateAscent.Plugin.EffectIcons.Value = !UltimateAscent.Plugin.EffectIcons.Value;
            UltimateAscent.Plugin.DefaultAscent.SetSerializedValue("5");
            // (The brightness and the mod's keys are what stays open.)
            bool open = UltimateAscent.Plugin.BrightnessBoost.Value == 3 && OwnKeys.All.All(key => key.kept.Value == "<Keyboard>/k" && key.Path == "<Keyboard>/k");
            foreach (ConfigEntryBase free in OwnKeys.All.Select(key => (ConfigEntryBase)key.kept).Append(UltimateAscent.Plugin.BrightnessBoost))
            {
                free.BoxedValue = before[free.Definition.ToString()];
                events -= 2;
            }
            string byMenu = Changed(before);
            string written = File.ReadAllText(path);
            bool untouched = written == onDisk;
            string differs = string.Join(" | ", written.Split('\n').Except(onDisk.Split('\n')).Select(l => l.Trim()).Take(6));
            // The file edited and read again.
            File.WriteAllText(path, onDisk.Replace("= true", "= TRUE_").Replace("= false", "= true").Replace("= TRUE_", "= false"));
            file.Reload();
            string byFile = Changed(before);
            File.WriteAllText(path, onDisk);
            Check("during a climb none of the mod's settings can be changed but the brightness and the keys", ConfigLock.Locked && before.Count > 25 && byMenu == "" && byFile == "" && events == 0 && untouched && open,
                $"{before.Count} settings, the brightness and the keys changed {open}; changed as a menu does: {(byMenu == "" ? "none" : byMenu)}; by the file edited and read again: {(byFile == "" ? "none" : byFile)}; {events} change(s) told; the player's file untouched {untouched}{(differs == "" ? "" : ": " + differs)}");

            // The mod's own record of the highest unlocked ascent, and other mods' settings.
            file.SaveOnConfigSet = false;
            ConfigEntry<int> record = UltimateAscent.Plugin.ExtendedProgress;
            int reached = record.Value;
            ConfigLock.Write(record, reached == 12 ? 13 : 12);
            bool kept = record.Value != reached;
            ConfigLock.Write(record, reached);
            bool others = true;
            if (AnotherMods != null)
            {
                AnotherMods.BoxedValue = false;
                others = !AnotherMods.Value;
                AnotherMods.Value = true;
                others &= AnotherMods.Value;
            }
            Check("a beaten ascent is still recorded during a climb, and other mods' settings stay open", kept && record.Value == reached && others && AnotherMods != null,
                $"recorded {kept}; another mod's setting changed {others}");
            yield return ModConfigRows(true);
            Check("the settings are as they were after all that", Changed(before) == "", Changed(before));
        }
        finally
        {
            ConfigLock.Enforced = false;
            file.SettingChanged -= Count;
            file.SaveOnConfigSet = false;
            foreach (KeyValuePair<ConfigDefinition, ConfigEntryBase> pair in ((IEnumerable<KeyValuePair<ConfigDefinition, ConfigEntryBase>>)file).ToList())
            {
                pair.Value.BoxedValue = before[pair.Key.ToString()];
            }
            file.SaveOnConfigSet = saves;
            if (asFound != null && File.ReadAllText(path) != asFound)
            {
                File.WriteAllText(path, asFound);
            }
            HostOptions.Invalidate();
        }
    }

    /// <summary>ModConfig's menu opened from the pause menu as a player does: this mod's rows, section by section, and another mod's.</summary>
    private IEnumerator ModConfigRows(bool climbing)
    {
        string where = climbing ? "during a climb" : "at the airport";
        if (!ModConfig.Present)
        {
            Info($"ModConfig's menu {where} is not checked", "it is not in this profile (-WithMods)");
            yield break;
        }
        ConfigLock.Enforced = true;
        GameObject pause = GUIManager.instance.pauseMenu;
        pause.SetActive(true);
        try
        {
            yield return new WaitForSecondsRealtime(0.5f);
            GUIManager.instance.pauseMenuMainPage.m_settingsButton.onClick.Invoke();
            yield return new WaitForSecondsRealtime(0.5f);
            Button open = pause.GetComponentsInChildren<Button>(false).FirstOrDefault(b => b.GetComponentsInChildren<TMP_Text>(true).Any(t => string.Equals(t.text, "MOD SETTINGS", StringComparison.OrdinalIgnoreCase)));
            if (open == null)
            {
                Fail($"ModConfig's button in the settings {where}", string.Join(", ", pause.GetComponentsInChildren<Button>(false).Select(b => b.name)));
                yield break;
            }
            open.onClick.Invoke();
            yield return new WaitForSecondsRealtime(0.8f);
            Type type = AccessTools.TypeByName("PEAKLib.ModConfig.Components.ModSettingsMenu");
            object menu = AccessTools.Property(type, "Instance").GetValue(null);
            object Of(string name) => AccessTools.Property(type, name).GetValue(menu);
            List<GameObject> Tabs(object controller)
            {
                object tabs = AccessTools.Property(controller.GetType(), "Tabs")?.GetValue(controller) ?? AccessTools.Field(controller.GetType(), "Tabs")?.GetValue(controller);
                return ((IEnumerable)tabs).Cast<GameObject>().ToList();
            }
            void Choose(object tabs, GameObject tab)
            {
                Component button = tab.GetComponent(AccessTools.TypeByName("PEAKLib.ModConfig.Components.ModdedTABSButton"));
                AccessTools.Method(tabs.GetType(), "Select").Invoke(tabs, new object[] { button });
            }
            HashSet<string> seen = new HashSet<string>();
            List<string> wrong = new List<string>();
            string label = "none";
            float lowest = float.MaxValue;
            string place = "";
            GameObject mine = Tabs(Of("ModTabController")).FirstOrDefault(t => t.name == "Ultimate Ascent");
            GameObject other = Tabs(Of("ModTabController")).FirstOrDefault(t => t.name.Contains("Smoke"));
            if (mine == null || other == null)
            {
                Fail($"this mod's tab in ModConfig's menu {where}", string.Join(", ", Tabs(Of("ModTabController")).Select(t => t.name)));
                yield break;
            }
            Choose(Of("ModTabs"), mine);
            yield return null;
            bool changes = false, pictured = false;
            foreach (string section in Tabs(Of("SectionTabController")).Select(t => t.name).ToList())
            {
                GameObject tab = Tabs(Of("SectionTabController")).FirstOrDefault(t => t.name == section);
                if (tab == null)
                {
                    continue;
                }
                Choose(Of("SectionTabs"), tab);
                yield return new WaitForSecondsRealtime(0.2f);
                foreach (SettingsUICell row in ModConfig.Rows(menu).Where(r => r != null))
                {
                    ConfigEntryBase entry = ModConfig.EntryOf(row);
                    if (!ConfigLock.Ours(entry))
                    {
                        continue;
                    }
                    seen.Add(entry.Definition.ToString());
                    Selectable[] controls = row.m_settingsContentParent.GetComponentsInChildren<Selectable>(true);
                    bool usable = controls.Any(c => c.interactable);
                    // (A key's row says there which others have the same.)
                    bool said = row.onlyOnMainMenu != null && row.onlyOnMainMenu.activeInHierarchy && !(OwnKeys.Keeps(entry) && row.onlyOnMainMenu.GetComponentInChildren<TMP_Text>(true).text != ConfigLock.Notice);
                    if (said)
                    {
                        TMP_Text note = row.onlyOnMainMenu.GetComponentInChildren<TMP_Text>(true);
                        label = note.text;
                        // How far the letters end above the row's bottom edge.
                        RectTransform area = (RectTransform)row.transform;
                        float above = area.InverseTransformPoint(note.transform.TransformPoint(note.textBounds.min)).y - area.rect.yMin;
                        if (above < lowest)
                        {
                            lowest = above;
                            place = $"{above:0.0} of {area.rect.height:0} (under {row.onlyOnMainMenu.transform.parent.name}, the row {row.name})";
                        }
                    }
                    bool locked = climbing && !ConfigLock.Open(entry);
                    if (controls.Length == 0 || usable == locked || said != locked)
                    {
                        wrong.Add($"{entry.Definition.Key} (controls {controls.Length}, usable {usable}, label {said})");
                    }
                    // Chosen anyway (as a gamepad helper might): only at the airport does it do anything.
                    TMP_Dropdown choice = row.m_settingsContentParent.GetComponentInChildren<TMP_Dropdown>(true);
                    if (entry == UltimateAscent.Plugin.EffectIcons && choice != null)
                    {
                        bool was = UltimateAscent.Plugin.EffectIcons.Value;
                        choice.value = 1 - choice.value;
                        changes = UltimateAscent.Plugin.EffectIcons.Value != was;
                        if (changes)
                        {
                            choice.value = 1 - choice.value;
                        }
                    }
                }
                if (section == "Ascents" || (!pictured && section == "Items"))
                {
                    pictured = true;
                    yield return new WaitForSecondsRealtime(1.5f);
                    Screenshot(climbing ? "modconfig-climb" : "modconfig-airport");
                    yield return new WaitForSecondsRealtime(0.3f);
                }
            }
            int all = AllSettings().Count;
            Check($"in ModConfig's menu {where} this mod's rows {(climbing ? "are locked and say so" : "can be used")}", seen.Count == all && wrong.Count == 0 && changes != climbing && (!climbing || lowest > 2f),
                $"{seen.Count} of {all} settings seen; not so: {(wrong.Count == 0 ? "none" : string.Join(", ", wrong))}; label '{label}'{(climbing ? ", lowest above the row's edge " + place : "")}; chosen anyway it changed {changes}");
            Choose(Of("ModTabs"), other);
            yield return new WaitForSecondsRealtime(0.3f);
            SettingsUICell theirs = ModConfig.Rows(menu).FirstOrDefault(r => r != null && ModConfig.EntryOf(r) == AnotherMods);
            Check($"another mod's row in ModConfig's menu {where} can be used", theirs != null && theirs.m_settingsContentParent.GetComponentsInChildren<Selectable>(true).All(c => c.interactable)
                && (theirs.onlyOnMainMenu == null || !theirs.onlyOnMainMenu.activeSelf), theirs == null ? "no such row" : "open");
        }
        finally
        {
            pause.SetActive(false);
            ConfigLock.Enforced = climbing;
        }
        yield return null;
    }
}
