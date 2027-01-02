using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using BepInEx;
using BepInEx.Configuration;
using BepInEx.Logging;
using HarmonyLib;
using UltimateAscent.Core;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace UltimateAscent;

[BepInPlugin(Guid, Name, Version)]
[BepInDependency(Compat.Tfa.Guid, BepInDependency.DependencyFlags.SoftDependency)]
[BepInDependency(Compat.ItemStats.Guid, BepInDependency.DependencyFlags.SoftDependency)]
[BepInDependency(Compat.EffectPreview.Guid, BepInDependency.DependencyFlags.SoftDependency)]
[BepInDependency(Compat.PlayersInfo.Guid, BepInDependency.DependencyFlags.SoftDependency)]
[BepInDependency(Compat.ModConfig.Guid, BepInDependency.DependencyFlags.SoftDependency)]
[BepInDependency(Compat.PeakOptimizer.Guid, BepInDependency.DependencyFlags.SoftDependency)]
[BepInIncompatibility("MoreAscents")]
[BepInIncompatibility("13dastardlyascents")]
public sealed class Plugin : BaseUnityPlugin
{
    public const string Guid = "UltimateAscent";
    public const string Name = "Ultimate Ascent";
    public const string Version = "1.7.5";

    internal static ManualLogSource Log;
    internal static Plugin Instance;
    internal static bool Ready;

    internal static ConfigEntry<bool> UnlockAll;
    internal static ConfigEntry<int> ExtendedProgress;
    internal static ConfigEntry<int> DefaultAscent;
    internal static ConfigEntry<bool> WrapAround;
    internal static ConfigEntry<bool> BoardingPassExtras;
    internal static ConfigEntry<bool> VerboseLogging;

    /// <summary>On: the map picker shows every map's biomes but today's by their first letters (off by default).</summary>
    internal static ConfigEntry<bool> MapBiomes;

    /// <summary>One switch per ascent 9-25 (indexed by the ascent): off leaves that ascent's own rule out.</summary>
    internal static ConfigEntry<bool>[] AscentSwitches;

    /// <summary>Off: campfires are not extremely hot (ascent 17's charring of what is cooked on them, over lava or by an explosion).</summary>
    internal static ConfigEntry<bool> HotCampfires;

    /// <summary>Off: the night itself no longer makes anyone cold (the game's rule from ascent 5).</summary>
    internal static ConfigEntry<bool> ColdNights;

    /// <summary>Time can be fast-forwarded at a burning campfire (on by default; the host's switch).</summary>
    internal static ConfigEntry<bool> FastForwardAtFires;

    /// <summary>Off: the mod's new items (Climbing Chalk, Lightweight Parasol, Auto-Parachute, Vanilla Wafers, wild foods) do not spawn in regular runs.</summary>
    internal static ConfigEntry<bool> NewItems;

    /// <summary>Off: single-player keeps the game's four-slot Backpack, as multiplayer does.</summary>
    internal static ConfigEntry<bool> SixSlotBackpack;

    /// <summary>On: in multiplayer the Backpack at the start of the beach is the six-slot one (the host's switch).</summary>
    internal static ConfigEntry<bool> SixSlotBackpackMultiplayer;

    /// <summary>Ascent 8, the game's own: from it a climb is won only in the Nadir (on by default).</summary>
    internal static ConfigEntry<bool> Ascent8;

    /// <summary>The Glider opens with a key and not by itself (on by default; each player's own).</summary>
    internal static ConfigEntry<bool> GliderByKey;

    /// <summary>The Auto-Parachute opens with the same key and not by itself (off by default; each player's own).</summary>
    internal static ConfigEntry<bool> ParachuteByKey;

    /// <summary>An unconscious scout is taken up and put down with a key of its own, not with E (on by default; each player's own).</summary>
    internal static ConfigEntry<bool> CarryByKey;

    /// <summary>Half as much wild food again in multiplayer (off by default).</summary>
    internal static ConfigEntry<bool> MoreWildFood;

    /// <summary>Off: the mod's new creatures (crabs, snakes, mountain goats) do not appear.</summary>
    internal static ConfigEntry<bool> NewMobs;

    /// <summary>Off: no icons above the stamina bar for the Climbing Chalk's effect and a tree snake's paralysis.</summary>
    internal static ConfigEntry<bool> EffectIcons;

    /// <summary>The picture's dark tones so much brighter, 0 to 100 (0 by default; each player's own; open during a climb too, like the keys).</summary>
    internal static ConfigEntry<int> BrightnessBoost;

    /// <summary>What makes the game stand still for a moment is spread out or done unseen (on by default; each player's own).</summary>
    internal static ConfigEntry<bool> SmootherGame;
    internal static ConfigEntry<bool> FasterLoading;
    internal static ConfigEntry<bool> SkipIntro;

    private Harmony harmony;

    private void Awake()
    {
        Log = Logger;
        Instance = this;
        BindConfig();

        if (!AscentCatalog.EnsureDefault())
        {
            Log.LogError("Ultimate Ascent is disabled because its ascents could not be added to the game.");
            return;
        }

        Features.QuickStart.FetchAhead();
        Features.LongSounds.LookAhead();
        harmony = new Harmony(Guid);
        LatePatches.Note(harmony);
        int applied = 0;
        int failed = 0;
        foreach (Type type in AccessTools.GetTypesFromAssembly(Assembly.GetExecutingAssembly()))
        {
            if (!type.GetCustomAttributes(typeof(HarmonyPatch), inherit: false).Any())
            {
                continue;
            }
            try
            {
                harmony.CreateClassProcessor(type).Patch();
                applied++;
            }
            catch (Exception ex)
            {
                failed++;
                Log.LogError($"Patch {type.FullName} could not be applied; that rule is off. {ex.GetBaseException().Message}");
            }
        }

        Compat.PeakOptimizer.FinishStart();
        LatePatches.Noted();

        GameObject runtime = new GameObject("UltimateAscentRuntime");
        DontDestroyOnLoad(runtime);
        runtime.hideFlags = HideFlags.HideAndDontSave;
        runtime.AddComponent<Runtime>();

        Features.ZombieDagger.Listen();
        Features.ZombieBursts.Listen();
        Features.GloomCrows.Listen();
        Features.GloomSpirits.Listen();
        Features.A22_Episodes.Listen();
        Features.SnakeParalysis.Listen();
        Features.A17_Hazards.Listen();
        Features.StrayEruptions.Listen();
        Features.ClownFlyTrap.Listen();
        Features.WindDebris.Listen();
        Features.SpruceNeedles.Listen();
        Features.FastForward.Listen();
        Features.Fixes.HostWarps.Listen();
        Features.Fixes.SpentTriggers.Listen();
        Features.ManyAtOnce.Listen();
        Features.SmallSavings.Listen();
        Features.LeanPoints.Listen();
        Features.QuickLoading.LookAhead();
        Features.LongSounds.AskFor();

        SceneManager.activeSceneChanged += OnActiveSceneChanged;
        Rules.OnActiveSceneChanged(SceneManager.GetActiveScene());

        Ready = true;
        Log.LogInfo($"{Name} {Version} loaded: ascents {Lvl.First}-{Lvl.Last} added, {applied} patch classes applied" + (failed > 0 ? $", {failed} failed." : ".") +
                    (Compat.Tfa.Present ? " True Final Ascent detected." : ""));
    }

    /// <summary>An open boarding pass shows a change of its settings at once.</summary>
    private static void RefreshOpenPass(string setting)
    {
        try
        {
            BoardingPass pass = GUIManager.instance != null ? GUIManager.instance.boardingPass : null;
            if (pass != null && pass.isOpen)
            {
                pass.UpdateAscent();
            }
        }
        catch (System.Exception ex)
        {
            Log.LogWarning(setting + ": the open boarding pass could not be refreshed: " + ex.Message);
        }
    }

    private void BindConfig()
    {
        DefaultAscent = Config.Bind("Boarding Pass", "Default Ascent", 0,
            new ConfigDescription("The ascent the boarding pass shows when you first open it after arriving at the airport. -1 = Tenderfoot, 0 = Peak (the game's normal choice, also leaves True Final Ascent's own start option alone), 1-25 = that ascent. Values above your highest unlocked ascent pick the highest unlocked one.",
                new AcceptableValueRange<int>(-1, Lvl.Last)));
        WrapAround = Config.Bind("Boarding Pass", "Wrap Around", true,
            "The ascent arrows wrap around: left from Tenderfoot jumps to the end of the list (True Final Ascent's FINAL ASCENT if installed, otherwise your highest unlocked ascent), right from the end of the list goes back to Tenderfoot.");
        BoardingPassExtras = Config.Bind("Boarding Pass", "Boarding Pass Extras", true,
            "The mod's additions to the boarding pass: the Blind Mode and Hot Mode boxes in its header and the map picker on its ascent card. Off: none of them shows, Blind Mode and Hot Mode stay off (your ticks are kept for when this is on again) and every climb is on today's map. Each player's own; in multiplayer the host's Blind Mode and Hot Mode count for everyone.");
        BoardingPassExtras.SettingChanged += (_, _) => RefreshOpenPass("Boarding Pass Extras");
        MapBiomes = Config.Bind("Boarding Pass", "Map Biomes", false,
            "The map picker shows each map's biomes after its number, by the first letters of their names: MAP 90 (STMC) is Shore, Tropics, Mesa and Caldera (R: Roots, A: Alpine, G: the Gloom). With the game in another language their names are written out above the picker instead. Today's map shows its number only. Each player's own.");
        MapBiomes.SettingChanged += (_, _) => RefreshOpenPass("Map Biomes");
        UnlockAll = Config.Bind("Unlocks", "Unlock All Ascents", false,
            "Makes ascents 9-25 selectable on the boarding pass without beating them in order. Turning it off again brings back your normal progress.");
        ExtendedProgress = Config.Bind("Unlocks", "Highest Unlocked Ascent", 0,
            new ConfigDescription("Progress through ascents 9-25, saved by the mod (the game's own Steam stat stops at ascent 8). Beating ascent N unlocks N+1. 0 means only the vanilla progress counts.",
                new AcceptableValueRange<int>(0, Lvl.Last + 1)));
        // Shown first in the [Ascents] list: the hot campfires and the night switches, then the game's own ascent 8, then ascents 9-25.
        HotCampfires = Config.Bind("Ascents", "Hot Campfires", true,
            "From ascent 17 campfires are extremely hot: anything cooked on a campfire, over lava or by an explosion is charred to ruin on the very first cooking cycle. Off: cooking goes as in the game on every ascent; the rest of ascent 17 stays (lighting a campfire still takes off only 10 petrification). Only the host's settings count.");
        HotCampfires.SettingChanged += (_, _) => HostOptions.Invalidate();
        ColdNights = Config.Bind("Ascents", "Cold Nights", true,
            "Nights make you cold: the game's rule from ascent 5, until the third part of the climb (harsher from ascent 18, and longer in the Alpine). Off: the night itself no longer makes you cold, on every ascent; cold from anything else (storms, snow, water, the Alpine) stays. Custom runs keep their own Cold Night setting. Only the host's settings count.");
        ColdNights.SettingChanged += (_, _) => HostOptions.Invalidate();
        FastForwardAtFires = Config.Bind("Ascents", "Fast-Forward at Campfires", true,
            "With everyone near a burning campfire, any player can fast-forward time there, on every ascent: T (or the key you give it, see [Keys]) opens a small panel to choose how far into the day or the night. Nobody can move until then. Off: time only runs at its own pace. Only the host's setting counts.");
        FastForwardAtFires.SettingChanged += (_, _) => HostOptions.Invalidate();
        Ascent8 = Config.Bind("Ascents", "Ascent 8", true,
            "The game's own ascent 8: from it the flares at the peak no longer call the rescue helicopter, and a climb is won only in the Nadir. Luggage holds no Flares then. Off: on every ascent from 8 the flares at the peak call the helicopter again, as below ascent 8 (the Nadir can still be visited), and luggage holds Flares. The other ascents keep their rules. Only the host's settings count.");
        Ascent8.SettingChanged += (_, _) => HostOptions.Invalidate();
        AscentSwitches = new ConfigEntry<bool>[Lvl.Last + 1];
        for (int level = Lvl.First; level <= Lvl.Last; level++)
        {
            AscentSwitches[level] = Config.Bind("Ascents", "Ascent " + level, true,
                AscentCatalog.Description(level) + " Off: this ascent's own rule is left out; the other ascents keep theirs (ascent 25 with Ascent 20 off plays without Bing Bong's rule). Only the host's settings count.");
            AscentSwitches[level].SettingChanged += (_, _) => HostOptions.Invalidate();
        }
        NewItems = Config.Bind("Items", "New Items", true,
            "The mod's new items spawn in regular runs from ascent 9: the Climbing Chalk, the Lightweight Parasol (the Roots parasol), the Auto-Parachute, the Warp Compass, the Toxic Drink, the Vanilla Wafers (half of the Scout Cookies), the Cherry Lollipop (half of the Big Lollipops), the Torch in suitcases (half as often as the Lantern), the wild Wonderberry, Green Clusterberry and Weird Shroom, and the Stones and Sticks on the ground. Off: none of them spawns in regular runs; the regular Parasol spawns wherever the Lightweight Parasol would, the Scout Cookies and the Big Lollipop keep all their spawns, and Torches hang only in the Mesa's Tomb. Custom runs keep their own switches for the items on the Custom Run screen (the Cherry Lollipop and the Vanilla Wafers have their own there); the wild foods, Stones and Sticks (not on that screen) follow this switch there too. Only the host's settings count.");
        NewItems.SettingChanged += (_, _) => HostOptions.Invalidate();
        SixSlotBackpack = Config.Bind("Items", "Six-Slot Backpack", true,
            "Single-player only, on every ascent: the Backpack holds six items instead of four, with four pouches on its sides and its own icon. Off: the game's four-slot Backpack, as in multiplayer (where it always is).");
        SixSlotBackpackMultiplayer = Config.Bind("Items", "Six-Slot Backpack in Multiplayer", false,
            "Multiplayer only, on every ascent: the Backpack lying by the crashed plane at the start of the beach is a Six-Slot Backpack (six items, four pouches on its sides, its own icon); every other backpack stays the game's four-slot one. Scout's Generosity clones it only for 100 petrification, which is death. Only the host's settings count.");
        MoreWildFood = Config.Bind("Items", "More Wild Food in Multiplayer", false,
            "Only in a run that starts with more than one player in the lobby, on every ascent: every berry bush, palm, vine and mushroom patch grows half as much food again as the game gives it (the extra food lies beside the game's own). It is decided as the run starts: players joining later do not bring it, players leaving do not end it; alone in your lobby, or solo, the game's amounts. Off: the game's amounts. Only the host's settings count.");
        GliderByKey = Config.Bind("Items", "Open Glider by Key", true,
            "The Glider opens only when you press its key (C unless you change it, see [Keys]), in the air or before you step off: held but not opened it does nothing, and you fall as with anything else in your hands. The key again folds it, and so does landing. Off: it glides by itself whenever you are in the air, as in the game (it always does on a gamepad, which has no such key). Each player's own.");
        ParachuteByKey = Config.Bind("Items", "Open Auto-Parachute by Key", false,
            "The Auto-Parachute on your back opens only when you press its key in the air (C unless you change it, see [Keys]). While that is the Glider's key too, it opens the Glider instead when you have one in your hands. Off: it opens by itself to save you from a fall (it always does on a gamepad, which has no such key). Each player's own.");
        NewMobs = Config.Bind("Mobs", "New Mobs", true,
            "The mod's new creatures live in regular runs on every ascent: crabs on the beach, snakes in the Tropics and mountain goats in the Alps. Below ascent 17 all they do to you is half as strong (half the injury, poison and knockback; knocked down or paralysed half as long) and snakes chase a third slower. Off: none of them appears. Custom runs have a switch for each among the Custom Run screen's threats instead (on by default), and there they are half as strong. Only the host's settings count.");
        NewMobs.SettingChanged += (_, _) => HostOptions.Invalidate();
        EffectIcons = Config.Bind("Interface", "Effect Icons", true,
            "The icons above the stamina bar for the mod's new effects: the Climbing Chalk's chalked hand and a tree snake's paralysis drop (with its time left). Off: neither shows; the effects still work. Each player's own.");
        CarryByKey = Config.Bind("Interface", "Carry Players with X", true,
            "An unconscious player is picked up onto your back, and put down again, with X (or the key you give it, see [Keys]) instead of E. E then gets at what is stuck in them (needles, ticks) without picking them up. Off: E does both, as in the game (it always does on a gamepad, which has no such key). Each player's own.");
        Features.OwnKeys.Bind(Config);
        BrightnessBoost = Config.Bind("Interface", "Brightness Boost", 0,
            new ConfigDescription("Makes the dark parts of the picture brighter, for monitors that show the game too dark: 0 is the game's own picture, 100 the brightest. Black stays black and white stays white; the menus and the bars do not change. It is also a slider in the game's own Graphics settings, and can be changed during a climb too. Each player's own.",
                new AcceptableValueRange<int>(0, 100)));
        SmootherGame = Config.Bind("Performance", "Smoother Game", true,
            "More frames per second and fewer freezes: rocks and plants are drawn in groups, sounds and creatures are got ready behind the loading screen, the next part of the mountain appears bit by bit instead of all at once, the game's memory is cleaned up while nothing moves, and the processor is not kept busy with work that is done over and over for nothing. Nothing sounds or plays differently; a rock or plant turns into its finer model at once as you come closer, instead of blending into it. Off: all of it is done the game's way. Each player's own.");
        FasterLoading = Config.Bind("Performance", "Faster Loading", true,
            "The game starts faster and its loading screens are shorter: what comes next is read while the screen still closes, long sounds are unpacked in the background, the game connects while its logos are on, and the pauses in which nothing was loading are gone. It looks and sounds the same, only the plane flies in a little faster. Off: the game loads its own way. Each player's own; a change counts from the next start of the game.");
        SkipIntro = Config.Bind("Performance", "Skip Intro", false,
            "The game starts without its opening logos: the title comes about six seconds sooner. (Without this, Space or Esc skips them each time.) Each player's own.");
        VerboseLogging = Config.Bind("Debug", "Verbose Logging", false, "Writes extra diagnostic lines to the BepInEx log.");
        // The player's file is never rewritten on loading: an update only adds its new entries (with their
        // defaults), and entries a newer version no longer uses stay as the player left them (BepInEx keeps
        // them and they do nothing).
    }

    private static void OnActiveSceneChanged(Scene previous, Scene next)
    {
        Rules.OnActiveSceneChanged(next);
        RunLifecycle.OnSceneChanged(next);
    }

    private void OnDestroy()
    {
        SceneManager.activeSceneChanged -= OnActiveSceneChanged;
    }

    internal static void Debug(string message)
    {
        if (VerboseLogging != null && VerboseLogging.Value)
        {
            Log.LogInfo(message);
        }
    }
}
