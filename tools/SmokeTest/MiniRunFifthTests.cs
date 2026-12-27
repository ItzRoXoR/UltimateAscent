using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using Peak;
using Photon.Pun;
using UltimateAscent.Core;
using UltimateAscent.Features;
using UnityEngine;
using UnityEngine.InputSystem;
using Zorro.Core;
using Zorro.Core.Serizalization;

namespace UltimateAscent.SmokeTest;

/// <summary>
/// A Mini Run from the fifth place, the last campfire (minifive): picked on the Custom Run screen by clicks, started by the
/// game, the host wearing a Backpack with the four gems, Bing Bong in the hand from ascent 20, and the gems carried from
/// the Backpack into the statue on the peak, without which no climb from ascent 8 on is won. With "lobbypack" as well the
/// Backpack is the game's with four places, as in a lobby; with "toend" the run is played to its statistics.
/// </summary>
internal sealed partial class Runner
{
    private const string MiniFive = "minifive";

    private bool MiniFiveAsked => AskedFor(MiniFive);

    /// <summary>The settings a click would save are only noted: the player's saved custom run stays as it is.</summary>
    [HarmonyPatch(typeof(RunSettings), nameof(RunSettings.SaveToDisk))]
    private static class SettingsNotSaved
    {
        internal static int Biome = -1;

        private static bool Prefix()
        {
            Biome = RunSettings.GetValue(RunSettings.SETTINGTYPE.MiniRunBiome, forceGetCustomValue: true);
            return false;
        }
    }

    /// <summary>The Mini Run's button on the Custom Run screen, clicked through all its places and round again, left on the fifth.</summary>
    private IEnumerator MiniRunFifthScreen(BoardingPass pass)
    {
        const RunSettings.SETTINGTYPE setting = RunSettings.SETTINGTYPE.MiniRunBiome;
        CustomOptionsWindow window = pass.customOptionsWindow;
        Harmony notSaved = new Harmony("UltimateAscent.SmokeTest.notsaved");
        notSaved.CreateClassProcessor(typeof(SettingsNotSaved)).Patch();
        try
        {
            Step("open the Custom Run screen", () => pass.customOptionsButton.onClick.Invoke());
            yield return new WaitForSecondsRealtime(1.5f);
            CustomOptionMulti row = window.GetComponentsInChildren<CustomOptionMulti>(true).FirstOrDefault(m => m.settingType == setting);
            if (row == null || !row.gameObject.activeInHierarchy)
            {
                Fail("the Custom Run screen shows where the Mini Run starts", row == null ? "no such button" : "hidden");
                yield break;
            }
            RectTransform button = (RectTransform)row.button.transform;
            int Value() => RunSettings.GetValue(setting, forceGetCustomValue: true);
            string Shown() => Plain(row.buttonText.tmp.text);
            for (int i = 0; i < 6 && Value() != 0; i++)
            {
                ClickOn(button);
                yield return null;
            }
            List<(int value, string text, float wide)> steps = new List<(int, string, float)>();
            for (int i = 0; i < 6; i++)
            {
                steps.Add((Value(), Shown(), row.buttonText.tmp.preferredWidth));
                ClickOn(button);
                yield return null;
            }
            string fourth = steps[3].text, fifth = steps[4].text;
            float room = row.buttonText.tmp.rectTransform.rect.width;
            Check("the Mini Run's button on the Custom Run screen has a fifth place after the fourth, called as the game calls the others, then the first again",
                steps.Select(s => s.value).SequenceEqual(new[] { 0, 1, 2, 3, 4, 0 }) && fourth.Contains("4") && fifth == fourth.Replace('4', '5') && steps[5].text == steps[0].text && steps[4].wide <= Mathf.Max(room, steps[3].wide) + 1f,
                string.Join(", ", steps.Select(s => $"{s.value} '{s.text}'")) + $"; {steps[4].wide:0} wide ('{fourth}' {steps[3].wide:0}), room for {room:0}; a tooltip {(row.tooltip != null ? $"of {row.tooltip.index.Length}" : "none")}");
            List<string> fours = LocalizedText.mainTable[MiniRunFifthPlace.LabelBefore], fives = LocalizedText.mainTable[MiniRunFifthPlace.LabelKey];
            int languages = Enum.GetValues(typeof(LocalizedText.Language)).Length;
            Check("in every language of the game", fives.Count == fours.Count && Enumerable.Range(0, languages).All(i => fours[i].Contains("4") && fives[i] == fours[i].Replace('4', '5')),
                string.Join(", ", fives.Take(languages)));
            for (int i = 0; i < 6 && Value() != MiniRunFifthPlace.Value; i++)
            {
                ClickOn(button);
                yield return null;
            }
            // What the next start of the game, or a lobby's other players, make of it: they take nothing past their own most.
            int saved = SettingsNotSaved.Biome;
            RunSettingSyncData sent = RunSettings.SyncData;
            RunSettings.SetValue(setting, 0);
            RunSettings.SetValue(nameof(RunSettings.SETTINGTYPE.MiniRunBiome), saved);
            int loaded = Value();
            RunSettings.SetValue(setting, 0);
            RunSettings.SetDataFromSyncData(sent);
            Check("the fifth place is saved, loaded and taken over from a lobby's host as it is", saved == MiniRunFifthPlace.Value && loaded == saved && Value() == saved && RunSettings.IsCustomRun,
                $"saved {saved}, loaded {loaded}, from the host {Value()}");
            yield return new WaitForSecondsRealtime(0.5f);
            Screenshot("minifive-screen");
            yield return new WaitForSecondsRealtime(1f);
            Step("close the Custom Run screen", () => window.closeButtonCustom.onClick.Invoke());
            yield return new WaitForSecondsRealtime(1.5f);
        }
        finally
        {
            notSaved.UnpatchSelf();
        }
        if (AskedFor("lobbypack"))
        {
            SixSlotBackpack.AsMultiplayer = true;
            Info("for the climb", "backpacks as in a lobby: the game's, with four places");
        }
    }

    /// <summary>What another player's game makes of a scout's things as they are sent there, none of them known there yet.</summary>
    private static string SeenByAnother(Player player)
    {
        byte[] sent = IBinarySerializable.ToManagedArray(new InventorySyncData(player.itemSlots, player.backpackSlot, player.tempFullSlot));
        ItemInstanceDataHandler known = RetrievableSingleton<ItemInstanceDataHandler>.Instance;
        Dictionary<Guid, ItemInstanceData> ours = known.m_instanceData;
        known.m_instanceData = new Dictionary<Guid, ItemInstanceData>();
        try
        {
            InventorySyncData got = IBinarySerializable.GetFromManagedArray<InventorySyncData>(sent);
            return $"{(BackpackSlot.BackpackType)got.backpackType}: {NamesIn(got.backpackInstanceData)}";
        }
        finally
        {
            known.m_instanceData = ours;
        }
    }

    private static string NamesIn(ItemInstanceData pack) => pack != null && pack.TryGetDataEntry(DataEntryKey.BackpackData, out BackpackData data)
        ? string.Join(", ", data.itemSlots.Select(s => s.IsEmpty() ? "-" : s.prefab.gameObject.name)) : "nothing";

    /// <summary>The climb itself: where it starts, what the host has, and the gems in the statue on the peak.</summary>
    private IEnumerator MiniRunFifthCheck()
    {
        if (!miniRunClimb || !MiniFiveAsked)
        {
            Info("the Mini Run from the fifth place is skipped", "run with -Only minifive");
            yield break;
        }
        Character local = Local;
        CharacterItems hands = local.refs.items;
        MapHandler map = Singleton<MapHandler>.Instance;
        string Names() => NamesIn(local.player.backpackSlot.IsEmpty() ? null : local.player.backpackSlot.data);
        string Slots() => string.Join(", ", local.player.itemSlots.Select(s => s.IsEmpty() ? "-" : s.prefab.gameObject.name)) + (local.player.tempFullSlot.IsEmpty() ? "" : $" + {local.player.tempFullSlot.prefab.gameObject.name}");
        IEnumerator Wait(float most, Func<bool> done)
        {
            for (float until = Time.time + most; Time.time < until && !done();)
            {
                yield return null;
            }
        }
        yield return Wait(20f, () => !local.player.backpackSlot.IsEmpty());

        Campfire fire = MapHandler.PreviousCampfire;
        RespawnChest statueBelow = MapHandler.PreviousScoutStatue;
        float far = fire != null ? Vector3.Distance(local.Center, fire.transform.position) : -1f;
        Check("the Mini Run from the fifth place starts at the last campfire, which burns; its scout statue is used up, as at the other places",
            RunSettings.isMiniRun && RunSettings.GetValue(RunSettings.SETTINGTYPE.MiniRunBiome) == MiniRunFifthPlace.Value && map.GetCurrentSegment() == Segment.TheKiln && map.segments[4].segmentParent.activeInHierarchy
            && fire != null && fire.Lit && far < 12f && !fire.IsMiniRunEndingCampfire() && statueBelow != null && statueBelow.IsSpent,
            $"in the {Map.CurrentPlace} ({map.GetCurrentSegment()}), {far:0.0} m from the fire, lit {(fire != null && fire.Lit)}, statue used up {(statueBelow != null && statueBelow.IsSpent)}");

        List<(string part, FakeItem gem)> statues = GemStatues();
        string[] expected = statues.Select(s => s.gem != null ? s.gem.realItemPrefab.name : "?").ToArray();
        int places = SixSlotBackpack.On ? SixSlotBackpack.Slots : 4;
        string packed = string.Join(", ", expected.Concat(Enumerable.Repeat("-", places - 4)));
        string slots = Slots();
        Check($"the host wears a Backpack with the four gems of this map's statues in it ({places} places), the slots are free",
            local.player.backpackSlot.backpackType == BackpackSlot.BackpackType.Backpack && expected.All(e => e != "?") && expected.Distinct().Count() == 4 && Names() == packed && !slots.Contains("Amulet"),
            $"on the back {local.player.backpackSlot.backpackType}: {Names()}; on the statues {string.Join(", ", expected)}; in the slots {slots}");
        Check("those gems are gone from their statues", statues.All(s => s.gem != null && s.gem.pickedUp && !s.gem.gameObject.activeSelf), string.Join(", ", statues.Select(s => $"{s.part} {(s.gem != null ? s.gem.pickedUp.ToString() : "none")}")));
        Check("another player gets the Backpack with all four in it", SeenByAnother(local.player) == $"Backpack: {packed}", SeenByAnother(local.player));

        if (Rules.Enabled(Lvl.BingBong))
        {
            yield return Wait(20f, () => IsBingBong(local.data.currentItem));
            yield return new WaitForSeconds(0.5f);
            int slot = Array.FindIndex(local.player.itemSlots, s => !s.IsEmpty() && IsBingBong(s.prefab));
            Check("Bing Bong is in the host's hand, in a slot of his own, two more free (20)",
                IsBingBong(local.data.currentItem) && slot >= 0 && local.player.itemSlots.Count(s => s.IsEmpty()) == 2 && local.player.tempFullSlot.IsEmpty() && Names() == packed && A20_BingBong.neglectedFor == 0f,
                $"in the hand '{(local.data.currentItem != null ? local.data.currentItem.GetItemName() : "nothing")}', in the slots {Slots()}, on the back {Names()}, left alone for {A20_BingBong.neglectedFor:0.0} s");
        }
        else
        {
            yield return new WaitForSeconds(8f);
            Check("no Bing Bong below ascent 20", !A20_BingBong.HandedOver && !IsBingBong(local.data.currentItem) && local.player.itemSlots.All(s => s.IsEmpty()), $"handed over {A20_BingBong.HandedOver}; in the slots {Slots()}");
        }
        local.refs.afflictions.UpdateWeight();
        Info("what the host carries", $"{local.refs.afflictions.GetCurrentStatus(CharacterAfflictions.STATUSTYPE.Weight) * 100f:0.#} of the bar in weight: Backpack {ItemByName("Backpack").CarryWeight}, "
            + string.Join(", ", expected.Select(e => $"{e} {ItemByName(e).CarryWeight}")) + $", Bing Bong {ItemByName("BingBong").CarryWeight} (2.5 each)");
        Screenshot("minifive-start");
        yield return new WaitForSeconds(1f);
        BackpackVisuals onBack = local.refs.backpackHandler.activeBackpackVisuals;
        yield return Wait(5f, () => Enumerable.Range(0, 4).All(i => onBack.TryGetSpawnedItem((byte)i, out _)));
        Check("the gems hang in the Backpack on the host's back, for all to see", Enumerable.Range(0, 4).All(i => onBack.TryGetSpawnedItem((byte)i, out Item shown) && shown.name.StartsWith(expected[i], StringComparison.Ordinal)),
            string.Join(", ", Enumerable.Range(0, 4).Select(i => onBack.TryGetSpawnedItem((byte)i, out Item shown) ? shown.name : "-")));
        yield return BackPicture(local, "minifive-back");

        // Off the back and down, and a gem out of it and in again, by its wheel, as a player does.
        Backpack down = null;
        IEnumerator PutDown()
        {
            hands.lastEquippedSlotTime = 0f;
            hands.EquipSlot(Optionable<byte>.Some(3));
            yield return Wait(3f, () => local.data.currentItem is Backpack);
            yield return new WaitForSeconds(0.4f);
            HashSet<Item> before = new HashSet<Item>(Item.ALL_ITEMS);
            Item held = local.data.currentItem;
            if (held is Backpack)
            {
                hands.photonView.RPC("DropItemRpc", RpcTarget.All, 0f, (byte)3, held.transform.position, Vector3.zero, held.transform.rotation, local.player.GetItemSlot(3).data, false);
                hands.EquipSlot(Optionable<byte>.None);
                yield return Wait(3f, () => Item.ALL_ITEMS.Any(i => i is Backpack && !before.Contains(i)));
            }
            down = Item.ALL_ITEMS.OfType<Backpack>().FirstOrDefault(i => !before.Contains(i));
            yield return Wait(3f, () => down != null && Enumerable.Range(0, 4).All(i => down.GetComponent<BackpackVisuals>().TryGetSpawnedItem((byte)i, out _)));
        }
        void Choose(byte slot)
        {
            hands.lastEquippedSlotTime = 0f;
            BackpackWheel wheel = GUIManager.instance.backpackWheel;
            down.Interact(local);
            wheel.Hover(new BackpackWheelSlice.SliceData { backpackReference = BackpackReference.GetFromBackpackItem(down), slotID = slot });
            wheel.Choose();
            GUIManager.instance.CloseBackpackWheel();
        }
        yield return PutDown();
        if (down == null)
        {
            Fail("the Backpack can be put down");
            yield break;
        }
        string lying = NamesIn(down.data);
        Choose(0);
        yield return Wait(3f, () => IsGem(local.data.currentItem));
        yield return new WaitForSeconds(0.5f);
        Item gem = local.data.currentItem;
        string without = NamesIn(down.data);
        Check("put down, it still holds the four; one taken out through its wheel is in the hand, the real item",
            lying == packed && IsGem(gem) && gem.name.StartsWith(expected[0], StringComparison.Ordinal) && gem.GetComponent<AmuletBase>() != null && without == "-" + packed.Substring(expected[0].Length),
            $"lying {lying}; in the hand {(gem != null ? $"{gem.name} ('{gem.GetItemName()}')" : "nothing")}; left in it {without}");
        Screenshot("minifive-gem");
        yield return new WaitForSeconds(1f);
        Choose(0);
        yield return new WaitForSeconds(1f);
        string again = NamesIn(down.data);
        down.Wear(local);
        yield return Wait(3f, () => !local.player.backpackSlot.IsEmpty());
        yield return new WaitForSeconds(1f);
        Check("put back and worn again it holds the four", again == packed && Names() == packed, $"put back {again}; worn {Names()}; in the slots {Slots()}");

        // To the peak: from ascent 8 on a climb is won only past this statue, which takes the four gems.
        Transform summit = PeakHill.Summit();
        ScoutStatue statue = summit == null ? null : FindObjectsByType<ScoutStatue>(FindObjectsSortMode.None).OrderBy(s => Vector3.Distance(s.transform.position, summit.position)).FirstOrDefault();
        if (statue == null)
        {
            Fail("the statue the gems go in, on the peak", summit == null ? "no summit" : "none");
            yield break;
        }
        Action calm = CalmForMeasuring();
        try
        {
            yield return WarpOnto(InFrontOf(statue));
            ClearZombies();
            yield return UntilUp(local);
            yield return PutDown();
            List<string> taken = new List<string>();
            for (byte slot = 0; down != null && slot < 4; slot++)
            {
                Choose(slot);
                yield return Wait(3f, () => IsGem(local.data.currentItem));
                yield return new WaitForSeconds(0.5f);
                string held = local.data.currentItem != null ? local.data.currentItem.name.Replace("(Clone)", "") : "nothing";
                string prompt = "";
                yield return HoldTo(statue, (said, offered) => prompt = said);
                yield return Wait(4f, () => statue.hasAmulets.Count(a => a != -1) > slot && local.data.currentItem == null);
                taken.Add($"{held} ('{prompt}') -> {statue.hasAmulets.Count(a => a != -1)} in it");
            }
            yield return Wait(12f, () => statue.spawnedGem_master != null && statue.spawnedGem_master.CompareTag("ScoutsHonor"));
            LookAtPoint(local, statue.gemSpot.position);
            yield return new WaitForSeconds(0.5f);
            Screenshot("minifive-scouts-honor");
            yield return null;
            Check("on the peak the statue takes all four and makes Scout's Honor, the way to the Nadir",
                statue.hasAmulets.All(a => a != -1) && statue.spawnedGem_master != null && statue.spawnedGem_master.CompareTag("ScoutsHonor"),
                string.Join("; ", taken) + $"; on it {(statue.spawnedGem_master != null ? statue.spawnedGem_master.name : "nothing")}");
            if (AskedFor("toend"))
            {
                yield return MiniRunToTheEnd(statue);
            }
        }
        finally
        {
            calm();
        }
    }

    /// <summary>From ascent 8 on: Scout's Honor taken off the statue and used, down to the Nadir and through its portal; the run is won, its statistics open.</summary>
    private IEnumerator MiniRunToTheEnd(ScoutStatue statue)
    {
        Character local = Local;
        if (!Ascents.shouldRequireNadir || statue.spawnedGem_master == null)
        {
            Info("the run's end is skipped", $"won only in the Nadir {Ascents.shouldRequireNadir}, on the statue {(statue.spawnedGem_master != null ? statue.spawnedGem_master.name : "nothing")}");
            yield break;
        }
        yield return new WaitForSeconds(2f);
        local.refs.items.lastEquippedSlotTime = 0f;
        statue.spawnedGem_master.GetComponent<Item>().Interact(local);
        for (float until = Time.time + 4f; Time.time < until && !(local.data.currentItem != null && local.data.currentItem.CompareTag("ScoutsHonor"));)
        {
            yield return null;
        }
        yield return new WaitForSeconds(0.5f);
        Item honor = local.data.currentItem;
        string held = honor != null ? honor.name : "nothing";
        ClearZombies();
        if (honor != null)
        {
            honor.StartUsePrimary();
            for (float until = Time.time + 15f; Time.time < until && honor != null && !honor.finishedCast;)
            {
                honor.ContinueUsePrimary();
                yield return null;
            }
        }
        for (float until = Time.realtimeSinceStartup + 45f; Time.realtimeSinceStartup < until && !(Map.InNadir && !LoadingScreenHandler.loading);)
        {
            yield return null;
        }
        yield return new WaitForSeconds(4f);
        PeakGatePortal portal = FindAnyObjectByType<PeakGatePortal>();
        Check("Scout's Honor, made of the gems the run began with, takes the climb to the Nadir", Map.InNadir && portal != null, $"used {held}; in the {Map.CurrentPlace}, a portal {portal != null}");
        if (portal == null)
        {
            yield break;
        }
        local.photonView.RPC("WarpPlayerRPC", RpcTarget.All, portal.transform.position + Vector3.up * 1.5f, false);
        yield return new WaitForSeconds(1.5f);
        portal.Interact(local);
        yield return new WaitForSeconds(portal.GetInteractTime(local));
        portal.Interact_CastFinished(local);
        EndScreen screen = null;
        for (float until = Time.realtimeSinceStartup + 90f; Time.realtimeSinceStartup < until && (screen == null || !screen.isOpen);)
        {
            screen = GUIManager.instance != null ? GUIManager.instance.endScreen : null;
            yield return null;
        }
        bool open = screen != null && screen.isOpen;
        yield return new WaitForSecondsRealtime(3f);
        Screenshot("minifive-end");
        yield return new WaitForSecondsRealtime(1f);
        Check("through its portal the Mini Run is won: the statistics open with the Mini Run's banner", open && local.refs.stats.won && screen.miniWinBanner.activeSelf && !screen.peakBanner.activeSelf && !screen.peakNadirBanner.activeSelf,
            $"open {open}, won {local.refs.stats.won}, the Mini Run's banner {(open && screen.miniWinBanner.activeSelf)}, the climb's {(open && (screen.peakBanner.activeSelf || screen.peakNadirBanner.activeSelf))}");
    }
}
