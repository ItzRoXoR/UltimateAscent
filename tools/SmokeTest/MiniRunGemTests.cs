using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using UltimateAscent.Core;
using UltimateAscent.Features;
using UnityEngine;
using Zorro.Core;

namespace UltimateAscent.SmokeTest;

/// <summary>A Mini Run past the beach: the host gets the skipped parts' gems.</summary>
internal sealed partial class Runner
{
    /// <summary>"-Only minigems": the climb is a Mini Run that starts in the fourth part (the Caldera or the Gloom).</summary>
    private const string MiniGems = "minigems";

    /// <summary>The part the test's Mini Run starts in, as the game's setting numbers them.</summary>
    private int MiniRunPart => MiniFiveAsked ? MiniRunFifthPlace.Value : only.Any(w => w.Equals(MiniGems, StringComparison.OrdinalIgnoreCase) || w.Equals(SpiritSwitch, StringComparison.OrdinalIgnoreCase) || w.Equals(SpiritStart, StringComparison.OrdinalIgnoreCase)) ? 3 : MesaWakeAsked ? 2 : 1;

    private static bool IsGem(Item item) => item != null && (item.itemTags & Item.ItemTags.ScoutAmulet) != 0;

    /// <summary>The gem on the statue of each of the first four parts, read from the game's own statue spawners.</summary>
    private List<(string part, FakeItem gem)> GemStatues()
    {
        MapHandler map = Singleton<MapHandler>.Instance;
        List<(string part, FakeItem gem)> statues = new List<(string, FakeItem)>();
        for (int part = 0; part < 4; part++)
        {
            Transform parent = map.segments[part].segmentParent.transform;
            Peak.PropSpawner_AmuletStatues[] spawners = parent.GetComponentsInChildren<Peak.PropSpawner_AmuletStatues>(true);
            FakeItem[] all = parent.GetComponentsInChildren<FakeItem>(true).Where(f => IsGem(f.realItemPrefab)).ToArray();
            Peak.PropSpawner_AmuletStatues used = spawners.FirstOrDefault(s => s.transform.childCount > 0);
            FakeItem gem = used != null ? used.transform.GetChild(0).GetComponentInChildren<FakeItem>(true) : null;
            statues.Add((map.segments[part].biome.ToString(), gem));
            Info($"part {part + 1}, {map.segments[part].biome}", $"statue spawners {spawners.Length}, gems under it {all.Length} ({string.Join(", ", all.Select(f => $"{f.realItemPrefab.name} no. {f.index}, picked up {f.pickedUp}"))}), on the statue: {(gem != null ? gem.realItemPrefab.name : "none")}");
        }
        return statues;
    }

    /// <summary>
    /// The gems on the map, read from the game's own statue spawners part by part: the ones of the parts before the start are
    /// in the host's slots and gone from their statues, the start's own is still on its statue and is another one. At
    /// ascent 20 and higher Bing Bong comes into the hand all the same. A gem taken in the hand is the real item.
    /// </summary>
    private IEnumerator MiniRunGemsCheck()
    {
        if (!miniRunClimb)
        {
            Info("the Mini Run's gems check is skipped", "run with -Only minigems or minirun");
            yield break;
        }
        Character local = Local;
        MapHandler map = Singleton<MapHandler>.Instance;
        int start = MiniRunPart;
        List<(string part, FakeItem gem)> statues = GemStatues();
        string[] Slots() => local.player.itemSlots.Select(s => s.IsEmpty() ? "-" : s.prefab.name).ToArray();
        string[] expected = statues.Take(start).Select(s => s.gem != null ? s.gem.realItemPrefab.name : "?").ToArray();
        if (AskedFor("grapple"))
        {
            yield return MiniRunClawCheck(expected, statues.Take(start).Select(s => s.gem).ToArray());
            yield break;
        }
        string[] slots = Slots();
        Check($"a Mini Run from part {start + 1} gives the host the {start} gem(s) of the parts before it, the ones on this map's statues there",
            map.currentSegment == start && expected.All(e => e != "?") && expected.Distinct().Count() == start && slots.Take(start).SequenceEqual(expected) && slots.Skip(start).All(s => s == "-" || s == "BingBong"),
            $"in part {map.currentSegment + 1}; in the slots: {string.Join(", ", slots)}; on the statues before: {string.Join(", ", expected)}");
        FakeItem own = statues[start].gem;
        Check("those gems are gone from their statues; this part's own gem is another one, still on its statue",
            statues.Take(start).All(s => s.gem != null && s.gem.pickedUp && !s.gem.gameObject.activeSelf) && own != null && !own.pickedUp && own.gameObject.activeInHierarchy && !expected.Contains(own.realItemPrefab.name),
            $"this part's: {(own != null ? $"{own.realItemPrefab.name}, picked up {own.pickedUp}, to be seen {own.gameObject.activeInHierarchy}" : "none")}");
        if (Rules.Enabled(Lvl.BingBong))
        {
            for (float until = Time.time + 20f; Time.time < until && !IsBingBong(local.data.currentItem);)
            {
                yield return null;
            }
            Check("Bing Bong still comes into the host's hand, and the gems stay in their slots (20)", IsBingBong(local.data.currentItem) && Slots().Take(start).SequenceEqual(expected),
                $"in the hand '{(local.data.currentItem != null ? local.data.currentItem.GetItemName() : "nothing")}', in the slots: {string.Join(", ", Slots())}");
        }
        Screenshot("minirun-gems");
        yield return new WaitForSeconds(1f);
        for (byte slot = 0; slot < start; slot++)
        {
            local.refs.items.EquipSlot(Optionable<byte>.Some(slot));
            float until = Time.time + 3f;
            while (Time.time < until && !(IsGem(local.data.currentItem) && local.data.currentItem.itemState == ItemState.Held && local.data.currentItem.name.StartsWith(expected[slot], StringComparison.Ordinal)))
            {
                yield return null;
            }
            Item held = local.data.currentItem;
            Check($"the gem from slot {slot + 1} is in the hand, the real item", IsGem(held) && held.name.StartsWith(expected[slot], StringComparison.Ordinal) && held.GetComponent<Peak.AmuletBase>() != null,
                held != null ? $"{held.name} ('{held.GetItemName()}')" : "nothing");
        }
        Info("the slots after taking each in the hand", string.Join(", ", Slots()));
    }

    /// <summary>With "grapple" as well: Grapple Mode's claw and Bing Bong (20) beside the fourth part's three gems are five things, so the gems are in a Backpack.</summary>
    private IEnumerator MiniRunClawCheck(string[] expected, FakeItem[] gems)
    {
        Player player = Local.player;
        bool Has(Func<Item, bool> which) => player.itemSlots.Any(s => !s.IsEmpty() && which(s.prefab));
        bool Claw(Item item) => item.gameObject.name == RunSettings.GRAPPLE_MODE_ITEM;
        for (float until = Time.time + 25f; Time.time < until && !(Has(IsBingBong) && Has(Claw));)
        {
            yield return null;
        }
        yield return new WaitForSeconds(1f);
        string packed = NamesIn(player.backpackSlot.IsEmpty() ? null : player.backpackSlot.data);
        Check("three gems, Bing Bong and Grapple Mode's claw: the gems are in a Backpack, the other two in the slots, nothing only in the hand (20)",
            packed.StartsWith(string.Join(", ", expected) + ", -", StringComparison.Ordinal) && Has(IsBingBong) && Has(Claw) && player.itemSlots.Count(s => s.IsEmpty()) == 1 && player.tempFullSlot.IsEmpty()
            && gems.All(g => g != null && g.pickedUp),
            $"on the back {packed}; in the slots {string.Join(", ", player.itemSlots.Select(s => s.IsEmpty() ? "-" : s.prefab.gameObject.name))}; only in the hand {(player.tempFullSlot.IsEmpty() ? "nothing" : player.tempFullSlot.prefab.gameObject.name)}");
        Screenshot("minirun-claw");
        yield return new WaitForSeconds(1f);
    }
}
