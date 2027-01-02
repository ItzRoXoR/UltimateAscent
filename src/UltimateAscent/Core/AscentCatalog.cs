using System;
using System.Collections.Generic;
using UnityEngine;
using Zorro.Core;

namespace UltimateAscent.Core;

/// <summary>
/// Adds ascents 9–25 to the game's own <see cref="AscentData"/> list, so the boarding pass,
/// the in-run ascent label, the end screen and campfire saves all handle them natively.
/// The vanilla list is indexed as <c>ascents[ascent + 2]</c> (0 = custom, 1 = tenderfoot, 2 = peak).
/// </summary>
internal static class AscentCatalog
{
    private readonly struct Entry
    {
        internal readonly string Description;
        internal readonly string Russian;
        internal readonly Color Color;

        internal Entry(string description, string russian, Color color)
        {
            Description = description;
            Russian = russian;
            Color = color;
        }
    }

    // Shown on the boarding pass. The game appends "and all other ascents" by itself. The Russian keeps to the game's own
    // Russian words (Бин-Бон, Правило 0, багаж путешественника) and, like the game, writes no "ё"; every other language shows
    // the English.
    private static readonly Entry[] Entries =
    {
        // 9
        new Entry("The fog, the Kiln's lava and the Citadel's gloom start rising sooner and go faster.",
            "Туман, лава в Печи и мгла в Цитадели поднимаются раньше и быстрее.",
            new Color32(255, 166, 77, 255)),
        // 10
        new Entry("Big and Explorer's luggage have a chance to contain only one item.",
            "В большом багаже и багаже путешественника может оказаться всего один предмет.",
            new Color32(255, 140, 64, 255)),
        // 11
        new Entry("Rule zero is stricter.",
            "Правило 0 становится строже.",
            new Color32(255, 115, 51, 255)),
        // 12
        new Entry("Falling and helping people up make you drowsy.",
            "Падения и помощь друзьям вызывают сонливость.",
            new Color32(242, 92, 64, 255)),
        // 13
        new Entry("Fall damage makes you drop everything.",
            "Получив урон от падения, вы роняете все предметы.",
            new Color32(230, 72, 72, 255)),
        // 14
        new Entry("Cold, drowsiness, poison, spores and heat apply more.",
            "Холод, сонливость, яд, споры и жар действуют сильнее.",
            new Color32(217, 56, 80, 255)),
        // 15
        new Entry("Items are worse.",
            "Предметы становятся хуже.",
            new Color32(204, 46, 92, 255)),
        // 16
        new Entry("Heat in the Caldera and drowsiness in the Gloom heal slower.",
            "Жар в Кальдере и сонливость во Мгле проходят медленнее.",
            new Color32(191, 38, 106, 255)),
        // 17
        new Entry("Hazards are more dangerous. Campfires are extremely hot.",
            "Опасности становятся серьезнее. Костры пышут жаром.",
            new Color32(173, 33, 122, 255)),
        // 18
        new Entry("The weather is more extreme.",
            "Погода становится суровее.",
            new Color32(153, 31, 140, 255)),
        // 19
        new Entry("No more revive statues, and the death timer ticks twice as fast.",
            "Статуй возрождения больше нет, а таймер смерти тикает вдвое быстрее.",
            new Color32(133, 31, 153, 255)),
        // 20
        new Entry("Bing Bong calls upon an evil force if not given attention.",
            "Бин-Бон призывает злую силу, если не уделять ему внимания.",
            new Color32(112, 33, 163, 255)),
        // 21
        new Entry("Suitcases are painful. Rarer luggage hurts more.",
            "Чемоданы больно открывать. Чем они реже, тем больнее.",
            new Color32(92, 36, 168, 255)),
        // 22
        new Entry("All status ailments have unique effects.",
            "У каждого недуга свой особый эффект.",
            new Color32(74, 38, 163, 255)),
        // 23
        new Entry("The sun is very hot.",
            "Солнце нещадно палит.",
            new Color32(56, 38, 148, 255)),
        // 24
        new Entry("Going unconscious is instant death.",
            "Потеря сознания — это мгновенная смерть.",
            new Color32(41, 33, 125, 255)),
        // 25
        new Entry("All weather is present everywhere, at slightly less effect.",
            "Любая непогода бывает везде, но действует чуть слабее.",
            new Color32(20, 20, 20, 255)),
    };

    internal static bool Registered { get; private set; }

    /// <summary>The ascent entries this mod added to the game's list.</summary>
    private static readonly HashSet<AscentData.AscentInstanceData> added = new HashSet<AscentData.AscentInstanceData>();

    /// <summary>
    /// The ascent's title, which the game also uses as its text key, readable like the game's own
    /// "Ascent 1" to "Ascent 8": other mods (True Final Ascent's run records, daily board and Continue
    /// panel) show this field as it is.
    /// </summary>
    internal static string TitleKey(int level) => "Ascent " + level;

    internal static string DisplayTitle(int level) => "Ascent " + level;

    internal static string Description(int level) => Entries[level - Lvl.First].Description;

    /// <summary>Registers the extra ascents and their texts. Safe to call repeatedly.</summary>
    internal static bool Ensure(AscentData data)
    {
        if (data == null || data.ascents == null)
        {
            return false;
        }
        List<AscentData.AscentInstanceData> list = data.ascents;
        int ascent8Index = Lvl.VanillaLast + 2;
        if (list.Count <= ascent8Index)
        {
            Plugin.Log.LogError($"The game's ascent list is shorter than expected ({list.Count} entries); extra ascents were not added.");
            return false;
        }
        AscentData.AscentInstanceData ascent8 = list[ascent8Index];
        for (int level = Lvl.First; level <= Lvl.Last; level++)
        {
            int index = level + 2;
            if (index < list.Count)
            {
                // Told apart by the entry itself: other ascent mods title theirs the same way.
                if (list[index] != null && added.Contains(list[index]))
                {
                    continue;
                }
                Plugin.Log.LogError($"Ascent slot {level} is already used by \"{list[index]?.title}\" (another ascent mod?). Ultimate Ascent levels were not added.");
                return false;
            }
            Entry entry = Entries[level - Lvl.First];
            AscentData.AscentInstanceData ascent = new AscentData.AscentInstanceData
            {
                title = TitleKey(level),
                // Ascents 9-25 have no reward.
                titleReward = string.Empty,
                description = entry.Description,
                color = entry.Color,
                sashSprite = ascent8.sashSprite
            };
            list.Add(ascent);
            added.Add(ascent);
        }
        AddTexts();
        Registered = true;
        return true;
    }

    internal static bool EnsureDefault()
    {
        try
        {
            return Ensure(SingletonAsset<AscentData>.Instance);
        }
        catch (Exception ex)
        {
            Plugin.Log.LogError("Could not register the extra ascents: " + ex);
            return false;
        }
    }

    private static bool textsAdded;

    /// <summary>If the game ever reloads its text table, add the ascent texts again.</summary>
    [HarmonyLib.HarmonyPatch(typeof(LocalizedText), nameof(LocalizedText.LoadMainTable))]
    private static class KeepTexts
    {
        private static void Postfix()
        {
            if (Registered)
            {
                AddTexts();
            }
        }
    }

    /// <summary>Names of items this mod adds or renames (key: the game's "NAME_" key).</summary>
    internal static readonly Dictionary<string, string> ItemNames = new Dictionary<string, string>
    {
        [Features.A14_Items.LightweightParasolKey] = "Lightweight Parasol",
        [Features.ClimbingChalkItem.NameKey] = "Climbing Chalk",
        [Features.WildFoods.WonderberryNameKey] = "Wonderberry",
        [Features.ToxicDrink.NameKey] = "Toxic Drink",
        [Features.CherryLollipop.NameKey] = "Cherry Lollipop",
        [Features.SpruceBranch.NameKey] = Features.SpruceBranch.ItemName,
        [Features.VanillaWafers.NameKey] = "Vanilla Wafers",
        [Features.SixSlotBackpack.NameKey] = Features.SixSlotBackpack.ItemName,
        [Features.Crabs.NameKey] = "Crab",
        [Features.Crabs.LegNameKey] = "Crab Leg",
    };

    /// <summary>The Russian for the names above and the prompts below (the game's style: berries named like its own "-ика" berries; prompts in the infinitive); every other language shows the English.</summary>
    internal static readonly Dictionary<string, string> Russian = new Dictionary<string, string>
    {
        [Features.A14_Items.LightweightParasolKey] = "Легкий зонтик",
        [Features.ClimbingChalkItem.NameKey] = "Магнезия",
        [Features.WildFoods.WonderberryNameKey] = "Чудника",
        [Features.ToxicDrink.NameKey] = "Токсичный напиток",
        [Features.CherryLollipop.NameKey] = "Вишневый леденец",
        [Features.SpruceBranch.NameKey] = "Еловая ветка",
        [Features.VanillaWafers.NameKey] = "Ванильные вафли",
        [Features.SixSlotBackpack.NameKey] = "Рюкзак на шесть мест",
        [Features.Crabs.NameKey] = "Краб",
        [Features.Crabs.LegNameKey] = "Крабовая ножка",
        [Features.StickItem.SwingPrompt] = "ударить",
        [Features.DeployKey.FoldPrompt] = "сложить",
    };

    /// <summary>What a button does with the held item, where the game has no word for it (shown as written).</summary>
    internal static readonly Dictionary<string, string> Prompts = new Dictionary<string, string>
    {
        [Features.StickItem.SwingPrompt] = "swing",
        [Features.DeployKey.FoldPrompt] = "fold",
    };

    private static void AddTexts()
    {
        Dictionary<string, List<string>> table = LocalizedText.mainTable;
        if (textsAdded && table.ContainsKey(TitleKey(Lvl.First).ToUpperInvariant()))
        {
            return;
        }
        table.TryGetValue(TitleKey(Lvl.VanillaLast).ToUpperInvariant(), out List<string> eighth);
        for (int level = Lvl.First; level <= Lvl.Last; level++)
        {
            Entry entry = Entries[level - Lvl.First];
            Put(table, TitleKey(level), DisplayTitle(level).ToUpperInvariant());
            Renumber(eighth, table[TitleKey(level).ToUpperInvariant()], level.ToString());
            Put(table, LocalizedText.GetDescriptionIndex(TitleKey(level)), entry.Description.ToUpperInvariant(), entry.Russian.ToUpperInvariant());
        }
        foreach (KeyValuePair<string, string> name in ItemNames)
        {
            Put(table, name.Key, name.Value.ToUpperInvariant(), Russian.TryGetValue(name.Key, out string russian) ? russian.ToUpperInvariant() : null);
        }
        foreach (KeyValuePair<string, string> prompt in Prompts)
        {
            if (!table.ContainsKey(prompt.Key.ToUpperInvariant()))
            {
                Put(table, prompt.Key, prompt.Value, Russian.TryGetValue(prompt.Key, out string russian) ? russian : null);
            }
        }
        // The mod's threats on the Custom Run screen, in capitals if the game writes its own "Scorpions" so.
        bool capitals = false;
        foreach (List<string> texts in table.Values)
        {
            if (texts.Count > 0 && texts[0] == "SCORPIONS")
            {
                capitals = true;
                break;
            }
        }
        foreach ((_, string key, string english, string russian, _) in Features.CustomRunThreats.Threats)
        {
            Put(table, key, capitals ? english.ToUpperInvariant() : english, capitals ? russian.ToUpperInvariant() : russian);
        }
        // The Custom Run screen's Ascent setting, its name written like the threats'; beside the ascents' names it is the game's
        // own word in every language.
        Put(table, Features.CustomRunAscent.LabelKey, capitals ? "ASCENT" : "Ascent", capitals ? "ВОСХОЖДЕНИЕ" : "Восхождение");
        if (capitals)
        {
            Renumber(eighth, table[Features.CustomRunAscent.LabelKey.ToUpperInvariant()], "");
        }
        // The Mini Run's fifth place there, called as the game calls the fourth, in each of its languages.
        if (!table.ContainsKey(Features.MiniRunFifthPlace.LabelKey) && table.TryGetValue(Features.MiniRunFifthPlace.LabelBefore, out List<string> fourth))
        {
            table[Features.MiniRunFifthPlace.LabelKey] = fourth.ConvertAll(text => text?.Replace('4', '5'));
        }
        // The mod's keys on the game's Controls page; all of its rows are in capitals.
        foreach (Features.OwnKeys.OwnKey key in Features.OwnKeys.All)
        {
            Put(table, key.Name, key.English.ToUpperInvariant(), key.Russian.ToUpperInvariant());
        }
        Put(table, Features.OwnKeys.OffKey, "OFF", "ВЫКЛ.");
        // The slider among the game's Graphics settings; all of their names are in capitals.
        Put(table, Features.Brightness.NameKey, Features.Brightness.NameKey, "УСИЛЕНИЕ ЯРКОСТИ");
        textsAdded = true;
    }

    /// <summary>
    /// An ascent's title in each language, as the game writes that of its ascent 8 there («ВОСХОЖДЕНИЕ 8»), with its own
    /// number (or none: the word alone).
    /// </summary>
    private static void Renumber(List<string> eighth, List<string> titles, string number)
    {
        string eight = Lvl.VanillaLast.ToString();
        for (int i = 0; eighth != null && i < Mathf.Min(eighth.Count, titles.Count); i++)
        {
            if (eighth[i] != null && eighth[i].Contains(eight))
            {
                titles[i] = eighth[i].Replace(eight, number).Trim();
            }
        }
    }

    private static void Put(Dictionary<string, List<string>> table, string key, string text, string russian = null)
    {
        int languages = Enum.GetValues(typeof(LocalizedText.Language)).Length;
        List<string> values = new List<string>(languages);
        for (int i = 0; i < languages; i++)
        {
            values.Add(i == (int)LocalizedText.Language.Russian && russian != null ? russian : text);
        }
        table[key.ToUpperInvariant()] = values;
    }
}
