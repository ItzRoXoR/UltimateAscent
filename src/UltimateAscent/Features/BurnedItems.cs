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
/// "Burned" items: anything cooked to the game's burnt look (3 cooks or more), e.g. food charred
/// on an ascent-16 campfire, things left in lava, or items roasted by the ascent-23 sun. A burned
/// Bing Bong no longer counts for ascent 20.
/// <para>Ascent 17: a freshly burned item is hot. Holding it, or wearing a burned backpack, burns you
/// exactly like standing in a campfire's flames (each source counts on its own), for the first 10
/// seconds after it got burned; after that it has cooled down and is harmless.</para>
/// <para>A backpack that burns burns everything in it: in the sun wherever that roasts (<see cref="A23_HotSun"/>), and
/// from ascent 17 at a campfire, in lava and in an explosion too, unless Hot Campfires is off (<see cref="BurnContents"/>).</para>
/// </summary>
internal static class BurnedItems
{
    /// <summary>The game tints items burnt from the third cook on (<see cref="ItemCooking.GetCookColor"/>).</summary>
    internal const int BurntCookLevel = 3;

    /// <summary>What any cooking ruins (ropes, pitons, hooks...) goes straight to this level in the game, and from ascent 17 whatever is charred.</summary>
    internal const int RuinedCookLevel = 5;

    /// <summary>
    /// "What is inside burns too", sent on a burning backpack as the game's cooking-state message, with the slots of what
    /// blows up in the bits above it. The game knows states 0-3; the hot campfires and the sun use 85-88.
    /// </summary>
    private const int ContentsBurn = 89;

    private const int BlastSlotsShift = 8;

    /// <summary>How long a freshly burned item stays hot enough to burn.</summary>
    internal const float HotSeconds = 10f;

    /// <summary>The campfire flames' heat per second (its "HotRadius" emitter) until one has been found in the scene.</summary>
    private const float FallbackHeatPerSecond = 0.1f;

    /// <summary>Status emitters, the campfire flames included, apply their status every half second.</summary>
    private const float TickSeconds = 0.5f;

    /// <summary>When each item (by its instance id, which it keeps in hands, pockets and on the back) got burned.</summary>
    private static readonly Dictionary<Guid, float> burnedAt = new Dictionary<Guid, float>();

    private static float heatPerSecond = -1f;
    private static float nextLookup;
    private static float sinceTick;

    internal static void Reset()
    {
        heatPerSecond = -1f;
        nextLookup = 0f;
        sinceTick = 0f;
        burnedAt.Clear();
    }

    internal static bool IsBurned(Item item)
    {
        return item != null && IsBurned(item.data);
    }

    internal static bool IsBurned(ItemInstanceData data)
    {
        return CookedLevel(data) >= BurntCookLevel;
    }

    /// <summary>Burned less than <see cref="HotSeconds"/> ago: still hot enough to burn.</summary>
    internal static bool IsHot(ItemInstanceData data)
    {
        return IsBurned(data) && burnedAt.TryGetValue(data.guid, out float at) && Time.time - at < HotSeconds;
    }

    internal static int CookedLevel(Item item)
    {
        return item != null ? CookedLevel(item.data) : 0;
    }

    internal static int CookedLevel(ItemInstanceData data)
    {
        return data != null && data.TryGetDataEntry(DataEntryKey.CookedAmount, out IntItemData cooked) ? cooked.Value : 0;
    }

    /// <summary>Notes the moment an item gets burned, whatever cooked it (fire, sun, lava, explosions).</summary>
    [HarmonyPatch(typeof(ItemCooking), nameof(ItemCooking.FinishCookingImpl))]
    private static class NoteBurning
    {
        private static void Prefix(ItemCooking __instance, out int __state)
        {
            __state = __instance.item != null ? CookedLevel(__instance.item.data) : 0;
        }

        private static void Postfix(ItemCooking __instance, int __state)
        {
            ItemInstanceData data = __instance.item != null ? __instance.item.data : null;
            if (data != null && __state < BurntCookLevel && IsBurned(data))
            {
                burnedAt[data.guid] = Time.time;
            }
        }
    }

    /// <summary>The sun is burning an item right now, on this client (its holder's).</summary>
    internal static bool InTheSun;

    /// <summary>
    /// The client that burned the backpack (its holder's; on the ground its owner's) tells everybody that its contents burn
    /// too, right after the burning itself: only that client knows what did it (a guest's own Hot Mode below ascent 17).
    /// </summary>
    [HarmonyPatch(typeof(ItemCooking), nameof(ItemCooking.FinishCooking))]
    private static class SpreadToContents
    {
        private static void Postfix(ItemCooking __instance)
        {
            if ((InTheSun || A17_HotCampfires.On) && __instance.item is Backpack backpack && IsBurned(backpack)
                && __instance.photonView != null && __instance.photonView.AmController)
            {
                Spread(backpack);
            }
        }
    }

    /// <summary>
    /// Tells everybody that what is in a burned backpack burns, and which of it blows up (one client says so for all: they
    /// may know different amounts of fuel left in a Lantern); then the same for a backpack in it.
    /// </summary>
    private static void Spread(Backpack backpack)
    {
        List<(ItemSlot slot, int level)> contents = LessBurned(backpack).ToList();
        if (contents.Count > 0)
        {
            int blasts = contents.Where(c => ExplodesWhenCooked(c.slot.prefab, c.slot.data, c.level)).Sum(c => 1 << c.slot.itemSlotID);
            backpack.photonView.RPC("SyncCookingStateRPC", RpcTarget.All, (ItemCooking.NetworkedCooking)(ContentsBurn | blasts << BlastSlotsShift));
        }
        foreach (Backpack inner in Slots(backpack).Select(slot => Shown(backpack, slot)).OfType<Backpack>().ToList())
        {
            Spread(inner);
        }
    }

    [HarmonyPatch(typeof(ItemCooking), nameof(ItemCooking.SyncCookingStateRPC))]
    private static class ContentsBurning
    {
        private static bool Prefix(ItemCooking __instance, ItemCooking.NetworkedCooking newState)
        {
            if (((int)newState & ((1 << BlastSlotsShift) - 1)) != ContentsBurn)
            {
                return true;
            }
            if (__instance.item is Backpack backpack)
            {
                BurnContents(backpack, (int)newState >> BlastSlotsShift);
            }
            return false;
        }
    }

    private static IEnumerable<ItemSlot> Slots(Backpack backpack)
    {
        return backpack.data != null && backpack.data.TryGetDataEntry(DataEntryKey.BackpackData, out BackpackData contents) && contents.itemSlots != null
            ? contents.itemSlots.Where(slot => slot != null && !slot.IsEmpty() && slot.data != null) : Enumerable.Empty<ItemSlot>();
    }

    /// <summary>
    /// What lies in a backpack less burned than it will be: as far as the backpack itself, or ruined, if any cooking ruins
    /// it. Whatever is in there counts, also what the game lets nobody pack: players get anything in.
    /// </summary>
    private static IEnumerable<(ItemSlot slot, int level)> LessBurned(Backpack backpack)
    {
        int burned = CookedLevel(backpack);
        foreach (ItemSlot slot in Slots(backpack))
        {
            int level = Becomes(slot.prefab).TryGetComponent(out ItemCooking cooking) && cooking.wreckWhenCooked ? RuinedCookLevel : burned;
            if (CookedLevel(slot.data) < level)
            {
                yield return (slot, level);
            }
        }
    }

    /// <summary>What an item is once burned: itself, or what the game turns it into when cooked (a frog into frog legs).</summary>
    private static Item Becomes(Item prefab)
    {
        CookingBehavior_ReplaceItem replace = prefab.TryGetComponent(out ItemCooking cooking)
            ? cooking.additionalCookingBehaviors.OfType<CookingBehavior_ReplaceItem>().FirstOrDefault() : null;
        return replace != null && replace.replaceWithItem != null ? replace.replaceWithItem : prefab;
    }

    /// <summary>The item's own explosion goes off at this cooking step (the game's rule, its fuel condition included).</summary>
    internal static bool ExplodesWhenCooked(Item item, ItemInstanceData data, int cooked)
    {
        return item.TryGetComponent(out ItemCooking cooking) && cooking.additionalCookingBehaviors.OfType<CookingBehavior_Explode>().Any(explode =>
            cooked >= explode.cookedAmountToTrigger
            && (!explode.dontRunIfOutOfFuel || (data.TryGetDataEntry(DataEntryKey.Fuel, out FloatItemData fuel) && fuel.Value > 0f)));
    }

    /// <summary>The thing seen in a slot, if it is the slot's own (a guest still sees the frog for a moment after its legs took its place).</summary>
    private static Item Shown(Backpack backpack, ItemSlot slot)
    {
        return backpack.GetComponent<BackpackVisuals>().TryGetSpawnedItem(slot.itemSlotID, out Item shown)
            && shown.data == slot.data && shown.itemID == slot.prefab.itemID ? shown : null;
    }

    /// <summary>
    /// On every client: everything in the backpack burns at once, each thing the way the game burns it (food is burnt, a
    /// rope ruined, a Lantern with fuel blows up and is gone).
    /// <para>What blows up leaves its slot on every client before the first blast. The game takes it out blast by blast, and
    /// each time every client sends the others the contents as it knows them: with two such things in a backpack, a copy
    /// from between the blasts would bring the second one back, to blow up again.</para>
    /// </summary>
    /// <param name="backpack">The burned backpack, held or on the ground.</param>
    /// <param name="blasts">The slots of what blows up, as bits.</param>
    private static void BurnContents(Backpack backpack, int blasts)
    {
        BackpackVisuals visuals = backpack.GetComponent<BackpackVisuals>();
        List<string> burned = new List<string>();
        List<Item> blown = new List<Item>();
        foreach ((ItemSlot slot, int level) in LessBurned(backpack).ToList())
        {
            Item prefab = slot.prefab;
            Item shown = Shown(backpack, slot);
            bool blowsUp = (blasts & 1 << slot.itemSlotID) != 0;
            burned.Add(prefab.gameObject.name + (blowsUp ? " (blows up)" : ""));
            if (!slot.data.TryGetDataEntry(DataEntryKey.CookedAmount, out IntItemData cooked))
            {
                cooked = slot.data.RegisterNewEntry<IntItemData>(DataEntryKey.CookedAmount);
            }
            if (cooked.Value < BurntCookLevel)
            {
                burnedAt[slot.data.guid] = Time.time;
            }
            cooked.Value = level;
            if (blowsUp)
            {
                slot.EmptyOut();
                if (shown != null)
                {
                    blown.Add(shown);
                    visuals.visualItems.Remove(slot.itemSlotID);
                }
            }
            else if (Becomes(prefab) != prefab)
            {
                Replace(slot, Becomes(prefab), visuals);
            }
            else if (shown != null)
            {
                shown.cooking.UpdateCookedBehavior();
            }
        }
        if (burned.Count > 0)
        {
            Plugin.Log.LogInfo($"A burning backpack burns what is in it: {string.Join(", ", burned)}.");
        }
        foreach (Item item in blown)
        {
            BlowUp(item, backpack.holderCharacter);
        }
        visuals.RefreshVisuals();
        if (Character.localCharacter != null)
        {
            Character.localCharacter.refs.afflictions.UpdateWeight();
        }
    }

    /// <summary>A frog burns to frog legs where it is (the game would drop them on the ground, barely cooked).</summary>
    private static void Replace(ItemSlot slot, Item other, BackpackVisuals visuals)
    {
        ItemInstanceData data = slot.data;
        // Emptied in between: the game (on the host) shows a slot's new item only if it was empty before.
        slot.EmptyOut();
        visuals.RefreshVisuals();
        slot.SetItem(other, data);
        visuals.RefreshVisuals();
    }

    /// <summary>
    /// A thing out of a burning backpack blows up as the game's cooked ones do, on each client for its own scout; the host's
    /// takes it off the map. One that acts on its holder when it burns, the Cursed Skull (it heals the others and kills its
    /// holder), acts on whoever holds the backpack, as if burned in their hands: in a backpack it has no holder, and would
    /// heal everybody and kill nobody. Their own client does that.
    /// </summary>
    private static void BlowUp(Item shown, Character holder)
    {
        if (holder != null && holder.IsLocal)
        {
            shown.overrideHolderCharacter = holder;
        }
        foreach (CookingBehavior_RunActions actions in shown.cooking.additionalCookingBehaviors.OfType<CookingBehavior_RunActions>())
        {
            actions.Cook(shown.cooking, RuinedCookLevel);
        }
        // Its slot is empty already, everywhere: nobody has to send the others the contents.
        shown.backpackReference = Optionable<(byte, BackpackReference)>.None;
        shown.cooking.CookingExplodeImpl();
    }

    /// <summary>Called every frame for the local scout.</summary>
    internal static void Tick()
    {
        Character local = Character.localCharacter;
        if (!Rules.Enabled(Lvl.Hazards) || local == null || local.data == null || local.data.dead || local.inAirport)
        {
            sinceTick = 0f;
            return;
        }
        int sources = 0;
        Item held = local.data.currentItem;
        if (held != null && IsHot(held.data))
        {
            sources++;
        }
        BackpackSlot backpack = local.player != null ? local.player.backpackSlot : null;
        if (backpack != null && !backpack.IsEmpty() && IsHot(backpack.data))
        {
            sources++;
        }
        if (sources == 0)
        {
            sinceTick = 0f;
            return;
        }
        sinceTick += Time.deltaTime;
        if (sinceTick < TickSeconds)
        {
            return;
        }
        sinceTick = 0f;
        FindCampfireFlames();
        float rate = heatPerSecond > 0f ? heatPerSecond : FallbackHeatPerSecond;
        local.refs.afflictions.AddStatus(CharacterAfflictions.STATUSTYPE.Hot, rate * TickSeconds * sources);
    }

    /// <summary>Reads the heat of a campfire's flames from the scene, so "as hot as a campfire" stays true.</summary>
    private static void FindCampfireFlames()
    {
        if (heatPerSecond > 0f || Time.unscaledTime < nextLookup)
        {
            return;
        }
        nextLookup = Time.unscaledTime + 5f;
        foreach (Campfire campfire in Campfire.ALL_CAMPFIRES)
        {
            if (campfire == null)
            {
                continue;
            }
            foreach (StatusEmitter emitter in campfire.GetComponentsInChildren<StatusEmitter>(includeInactive: true))
            {
                if (emitter.statusType == CharacterAfflictions.STATUSTYPE.Hot && emitter.amount > 0f)
                {
                    // Read outside the emitter's own update, so ascent 17's stronger emitters do not count twice.
                    heatPerSecond = Overrides.Original(emitter, "amount", emitter.amount);
                    Plugin.Log.LogInfo($"Burned items burn like campfire flames: {heatPerSecond:0.###} heat per second.");
                    return;
                }
            }
        }
    }
}
