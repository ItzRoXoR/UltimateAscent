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
/// </summary>
internal static class MiniRunGems
{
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
        List<string> given = new List<string>();
        for (int part = 0; part < (int)start; part++)
        {
            FakeItem gem = GemOf(map.segments[part].segmentParent);
            if (gem == null)
            {
                Plugin.Log.LogWarning($"Mini Run: no gem on a statue in the {(Segment)part} of this map.");
                continue;
            }
            if (!local.player.AddItem(gem.realItemPrefab.itemID, null, out _))
            {
                Plugin.Log.LogWarning($"Mini Run: no room for the {(Segment)part}'s gem ({gem.realItemPrefab.name}).");
                continue;
            }
            FakeItemManager.Instance.photonView.RPC("RPC_FakeItemPickupSuccess", RpcTarget.All, gem.index);
            given.Add($"{gem.realItemPrefab.name} ({(Segment)part})");
        }
        if (given.Count > 0)
        {
            local.refs.items.RefreshAllCharacterCarryWeight();
        }
        Plugin.Log.LogInfo($"Mini Run from the {start}: the gems of the parts before it: {string.Join(", ", given)}.");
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
