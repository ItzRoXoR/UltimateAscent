using System.Collections;
using System.Collections.Generic;
using Photon.Pun;
using UltimateAscent.Features.Fixes;
using UnityEngine;

namespace UltimateAscent.SmokeTest;

/// <summary>A lit lantern or candle put in a backpack burns on there, a guest's too (see <see cref="ItemFixes"/>).</summary>
internal sealed partial class Runner
{
    /// <summary>
    /// For the Lantern, the Faerie Lantern, the Torch and the Candle, each into a backpack on the ground: the host's own lit one
    /// (it burns on in the backpack); a guest's lit one as the host's game had it before the fix (lit in the hand, its
    /// data still unlit: in the backpack it is out, the user's bug); and a guest's once the guest's game has sent its
    /// data ahead of the stash (received here as the host's game receives it: by the item's id, then the game's own
    /// message): it burns on.
    /// </summary>
    private IEnumerator LitStashCheck()
    {
        Character local = Local;
        Item packPrefab = ItemByName("Backpack");
        if (packPrefab == null)
        {
            Fail("lit lanterns in a backpack", "no Backpack in the item database");
            yield break;
        }
        int sentBefore = ItemFixes.LampsSentAhead;
        foreach (string prefabName in new[] { "Lantern", "Lantern_Faerie", "Torch", "Candle" })
        {
            Item prefab = ItemByName(prefabName);
            if (prefab == null || prefab.GetComponent<Lantern>() == null && prefab.GetComponent<Candle>() == null)
            {
                Fail($"a lit {prefabName} in a backpack", "no such item with a Lantern or Candle part");
                continue;
            }
            GameObject packObject = SpawnInFront(packPrefab, 1.2f);
            Backpack backpack = packObject != null ? packObject.GetComponent<Backpack>() : null;
            if (backpack == null)
            {
                Fail($"a lit {prefabName} in a backpack", "no backpack put down");
                continue;
            }
            yield return new WaitForSeconds(1f);
            BackpackReference reference = BackpackReference.GetFromBackpackItem(backpack);
            List<string> details = new List<string>();
            bool hostLit = false, staleOut = false, sentLit = false;
            // 0: the host's own; 1: a guest's as the host had it; 2: a guest's, its data sent ahead.
            for (byte slot = 0; slot < 3; slot++)
            {
                yield return SpawnIntoHand(prefab);
                Item item = held;
                if (item == null)
                {
                    details.Add($"slot {slot}: nothing in the hand");
                    continue;
                }
                if (item.TryGetComponent(out Lantern lantern))
                {
                    lantern.ToggleLantern();
                }
                else
                {
                    item.GetComponent<Candle>().ToggleCandle();
                }
                yield return new WaitForSeconds(0.6f);
                bool litInHand = LampLit(item) && item.GetData<BoolItemData>(DataEntryKey.FlareActive).Value;
                if (slot >= 1)
                {
                    // The guest's copy (lit, its fuel), as it would leave their game.
                    byte[] guests = CustomTypeRPCSerialization.SerializeItemData(item.data);
                    // The host's copy of a guest's lit lantern: lit in the hand (the lantern's own sync), its data unlit.
                    item.GetData<BoolItemData>(DataEntryKey.FlareActive).Value = false;
                    if (slot == 2)
                    {
                        // The guest's data arrives, as the network hands it over: into the host's copy, by the item's id.
                        ItemInstanceData arrived = (ItemInstanceData)CustomTypeRPCSerialization.DeserializeItemData(guests);
                        item.SetItemInstanceDataRPC(arrived);
                    }
                }
                byte stashSlot = slot;
                Step($"a lit {prefabName} into a backpack (slot {slot})", () => backpack.Stash(local, stashSlot));
                yield return new WaitForSeconds(1.2f);
                BackpackData data = reference.GetData();
                ItemSlot inside = data != null && data.itemSlots != null && data.itemSlots.Length > slot ? data.itemSlots[slot] : null;
                bool stashed = inside != null && !inside.IsEmpty() && inside.prefab != null && inside.prefab.itemID == prefab.itemID;
                bool dataLit = stashed && inside.data.TryGetDataEntry(DataEntryKey.FlareActive, out BoolItemData flare) && flare.Value;
                bool shownLit = reference.GetVisuals() != null && reference.GetVisuals().TryGetSpawnedItem(slot, out Item shown) && LampShines(shown);
                bool lit = stashed && dataLit && shownLit;
                string who = slot == 0 ? "the host's own" : slot == 1 ? "a guest's, as the host had it" : "a guest's, its data sent ahead";
                details.Add($"{who}: lit in the hand {litInHand}, in the backpack {stashed}, its data lit {dataLit}, shown burning {shownLit}");
                if (slot == 0) hostLit = litInHand && lit;
                else if (slot == 1) staleOut = litInHand && stashed && !dataLit && !shownLit;
                else sentLit = litInHand && lit;
            }
            if (prefabName == "Lantern")
            {
                global::Peak.GloomSafeZone zone = reference.GetVisuals() != null && reference.GetVisuals().TryGetSpawnedItem(0, out Item inThere) ? inThere.GetComponent<global::Peak.GloomSafeZone>() : null;
                bool counts = zone != null && zone.isLit && global::Peak.GloomSafeZone.ALL_GLOOM_SAFE_ZONES.Contains(zone);
                Info("a lit Lantern in a backpack is one of the Gloom's lights as in the hand", $"{counts} (it protects within {(zone != null ? zone.statusProtectionRadius : -1f):0.#} m)");
                LookAtPoint(local, backpack.transform.position + Vector3.up * 0.2f);
                yield return new WaitForSeconds(0.4f);
                Screenshot("lit-lanterns-in-backpack");
            }
            held = null;
            Check($"a lit {prefabName} put in a backpack burns on there: the host's own, and a guest's once their game sends its data ahead (the host's old copy of it goes out, the bug)",
                hostLit && staleOut && sentLit, string.Join("; ", details));
            PhotonNetwork.Destroy(backpack.gameObject);
            yield return new WaitForSeconds(0.5f);
        }
        Info("lanterns sent ahead by this game (the host's: none)", $"{ItemFixes.LampsSentAhead - sentBefore}");
    }
}
