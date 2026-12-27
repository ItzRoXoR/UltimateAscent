using System;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using Photon.Pun;
using UltimateAscent.Core;
using UnityEngine;
using Zorro.Core;

namespace UltimateAscent.Features;

/// <summary>
/// A custom run's Mini Run that starts past the beach, on any ascent: the gems of the parts it skips. Each of the
/// mountain's first four parts has one gem on a scout statue. The game can place them in another order on another map, so
/// the gems are the very ones on the skipped parts' statues: the host, who starts the run, wakes up with them in the
/// inventory, and they are gone from their statues as if picked up there. The gem of the part the run starts in is still
/// to be found.
/// <para>Up to three go into the slots. From the fifth place there are four, and with ascent 20's Bing Bong five things to
/// carry, where the slots and the hand hold four (and what the hand holds beyond the slots is dropped at the first climb):
/// the host then wears a Backpack with the gems in it, and the slots and the hand are free.</para>
/// </summary>
internal static class MiniRunGems
{
    /// <summary>The game's Backpack (the item, by its prefab's name).</summary>
    private const string Pack = "Backpack";

    /// <summary>A Mini Run past the beach has just started: the host is owed the gems of the parts before it.</summary>
    private static bool owed;

    internal static void Reset()
    {
        owed = false;
    }

    /// <summary>The host starts a fresh Mini Run (one resumed from a campfire save is not started again: its gems are where they were saved).</summary>
    [HarmonyPatch(typeof(RunManager), nameof(RunManager.JumpToMiniRunBiomeWhenReady))]
    private static class Starts
    {
        private static void Prefix()
        {
            owed = A20_BingBong.MiniRunStart() > Segment.Beach;
        }
    }

    /// <summary>Host: once in the part the run starts in, the gems into the inventory (before ascent 20's Bing Bong, who goes into the hand).</summary>
    internal static void Tick()
    {
        if (!owed)
        {
            return;
        }
        if (!RunSettings.isMiniRun || !PhotonNetwork.IsMasterClient)
        {
            owed = false;
            return;
        }
        Character local = Character.localCharacter;
        Segment start = A20_BingBong.MiniRunStart();
        if (local == null || local.data == null || local.player == null || local.data.dead || local.warping || local.data.passedOutOnTheBeach > 0f
            || !Map.Ready || Map.CurrentSegment != start)
        {
            return;
        }
        owed = false;
        MapHandler map = Singleton<MapHandler>.Instance;
        List<(Segment part, FakeItem gem)> gems = new List<(Segment, FakeItem)>();
        for (int part = 0; part < (int)start; part++)
        {
            FakeItem gem = GemOf(map.segments[part].segmentParent);
            if (gem == null)
            {
                Plugin.Log.LogWarning($"Mini Run: no gem on a statue in the {(Segment)part} of this map.");
                continue;
            }
            gems.Add(((Segment)part, gem));
        }
        bool packed = TooMany(local.player, gems.Count) && WearPack(local.player, gems.Select(g => g.gem.realItemPrefab).ToList());
        List<string> given = new List<string>();
        foreach ((Segment part, FakeItem gem) in gems)
        {
            if (!packed && !local.player.AddItem(gem.realItemPrefab.itemID, null, out _))
            {
                Plugin.Log.LogWarning($"Mini Run: no room for the {part}'s gem ({gem.realItemPrefab.name}).");
                continue;
            }
            FakeItemManager.Instance.photonView.RPC("RPC_FakeItemPickupSuccess", RpcTarget.All, gem.index);
            given.Add($"{gem.realItemPrefab.name} ({part})");
        }
        if (given.Count > 0)
        {
            local.refs.items.RefreshAllCharacterCarryWeight();
        }
        Plugin.Log.LogInfo($"Mini Run from the {start}: the gems of the parts before it{(packed ? ", in a Backpack" : "")}: {string.Join(", ", given)}.");
    }

    /// <summary>
    /// More gems than slots, or more to carry than the slots and the hand hold with what the host is handed besides: ascent
    /// 20's Bing Bong and Grapple Mode's claw.
    /// </summary>
    private static bool TooMany(Player host, int gems)
    {
        int others = (Rules.Enabled(Lvl.BingBong) ? 1 : 0) + (RunSettings.GetValue(RunSettings.SETTINGTYPE.GrappleMode) == 1 ? 1 : 0);
        return gems > host.itemSlots.Length || gems + others > host.itemSlots.Length + 1;
    }

    /// <summary>
    /// The game's Backpack on the host's back with these in it, packed before it is put on, so the other players get it
    /// whole. Not if they have something on their back already: false, and the slots take what they can.
    /// </summary>
    private static bool WearPack(Player host, List<Item> things)
    {
        if (!host.backpackSlot.IsEmpty() || !ItemDatabase.TryGetItem(Pack, out Item pack) || !(pack is Backpack))
        {
            return false;
        }
        ItemInstanceData data = new ItemInstanceData(Guid.NewGuid());
        ItemInstanceDataHandler.AddInstanceData(data);
        BackpackData inside = data.RegisterNewEntry<BackpackData>(DataEntryKey.BackpackData);
        if (things.Count > inside.itemSlots.Length)
        {
            return false;
        }
        for (byte slot = 0; slot < things.Count; slot++)
        {
            inside.AddItem(things[slot], null, slot);
        }
        return host.AddItem(pack.itemID, data, out _);
    }

    /// <summary>The gem on a part's statue (the part is switched off while the scouts are elsewhere).</summary>
    private static FakeItem GemOf(GameObject part)
    {
        return part == null ? null : part.GetComponentsInChildren<FakeItem>(true)
            .Where(f => f.realItemPrefab != null && (f.realItemPrefab.itemTags & Item.ItemTags.ScoutAmulet) != 0 && !f.pickedUp)
            .OrderByDescending(f => OnIn(f.transform, part.transform))
            .FirstOrDefault();
    }

    /// <summary>It is switched on within its part (not in a variant of the part this map does not use).</summary>
    private static bool OnIn(Transform thing, Transform part)
    {
        for (; thing != null && thing != part; thing = thing.parent)
        {
            if (!thing.gameObject.activeSelf)
            {
                return false;
            }
        }
        return true;
    }
}
