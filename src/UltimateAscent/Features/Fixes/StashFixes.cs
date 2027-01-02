using System;
using System.Collections.Generic;
using System.Linq;
using ExitGames.Client.Photon;
using HarmonyLib;
using Photon.Pun;
using UltimateAscent.Core;
using UnityEngine;
using Zorro.Core;
using Zorro.Core.Serizalization;

namespace UltimateAscent.Features.Fixes;

/// <summary>
/// An item put into a backpack at the very moment the backpack changes hands was gone for good, fixed on every ascent (the user's, 2027-01-01: a scout
/// put a Lantern into a backpack on the ground as the host picked it up). The scout's game tells the backpack of the item and empties their hand at
/// once. What counts is the host's game, though, and there the backpack may just have become something else. The host's game now sees the item through:
/// <list type="bullet">
/// <item>Picked up first: what lay on the ground is gone, and what it was told went nowhere. The item goes into the backpack on its wearer's back (and
/// what a Jetpack was fed into its tank).</item>
/// <item>Taken off first: the game put the item into the empty place on the scout's back, where nobody saw it. It goes into the backpack.</item>
/// <item>Two scouts chose the same slot: the second item had no place. It goes into a free one.</item>
/// <item>A guest takes the backpack off, or into their hands, before their game has heard of the item: it sends everyone the contents as it knows them,
/// and with that the item was out again on every game. It is put back.</item>
/// <item>In its wearer's hands just then: it is in there, but the game didn't show it (<see cref="ShowInHands"/>).</item>
/// </list>
/// With no room or no backpack left, the scout has the item again: in the hand, as if they had just picked it up, or at their feet.
/// <para>And the other way round, an item taken out of a backpack at such a moment was there twice (the user's, 2027-01-02). The host's game gives it to the
/// scout who took it, and it stays out:</para>
/// <list type="bullet">
/// <item>A guest takes the backpack off, or into their hands, before their game has heard of it: in the contents it sends everyone the item is still in there.
/// It is taken out again, and so is whatever else had just left (a stick of dynamite that has gone off).</item>
/// <item>The backpack has just left the place the item was taken from (the back it was on, the ground): the game told everyone of that place, and where the
/// backpack is now it went on showing the item, ready to be taken once more. Now everyone is told of the right place.</item>
/// </list>
/// </summary>
internal static class StashFixes
{
    /// <summary>Photon's event of a call, and where it has the number of the thing called, the call's name (or its place in a list of names) and what goes with it.</summary>
    private const byte CallEvent = 200, Number = 0, Name = 3, With = 4, NamePlace = 5;

    /// <summary>A backpack picked up is known by the number it had on the ground for this long.</summary>
    private const float KnownSeconds = 15f;

    /// <summary>The slot an item leaves is emptied by the scout's next message: one still full after this never lost it.</summary>
    private const float LeavingSeconds = 3f;

    /// <summary>
    /// So old can a guest's own copy of their backpack be when it gets here, with their game frozen meanwhile (after 10 s without a word Photon takes it for
    /// gone): for this long it is known what was put into a backpack and what was taken out.
    /// </summary>
    private const float CopySeconds = 15f;

    /// <summary>For the tests: off, everything goes the game's way (to compare).</summary>
    internal static bool Off;

    /// <summary>For the tests: items that got into a backpack after all, those a scout got back, and Jetpacks that got their fuel after all.</summary>
    internal static int PutIn;
    internal static int GivenBack;
    internal static int Refuelled;

    /// <summary>For the tests: items a guest's old copy had in a backpack again, and backpacks that had just left the place an item was taken from.</summary>
    internal static int OutAgain;
    internal static int Moved;

    /// <summary>An item on its way out of a scout's slot into a backpack (null: nobody knows which).</summary>
    private sealed class Stash
    {
        internal global::Player scout;
        internal byte from;
        internal Item prefab;
        internal ItemInstanceData item;
        internal ItemInstanceData backpack;
        internal byte into;
        internal float time;
    }

    private static readonly List<(int number, ItemInstanceData backpack, float time)> pickedUp = new List<(int, ItemInstanceData, float)>();

    /// <summary>What was put in a moment ago, and what did not get in or is out again.</summary>
    private static readonly List<Stash> inside = new List<Stash>();
    private static readonly List<Stash> outside = new List<Stash>();

    /// <summary>What was taken out a moment ago.</summary>
    private static readonly List<(ItemInstanceData backpack, ItemInstanceData item, float time)> takenOut = new List<(ItemInstanceData, ItemInstanceData, float)>();

    /// <summary>Backpacks every game has to be told the contents of.</summary>
    private static readonly List<ItemInstanceData> untold = new List<ItemInstanceData>();

    internal static void Reset()
    {
        pickedUp.Clear();
        inside.Clear();
        outside.Clear();
        takenOut.Clear();
        untold.Clear();
    }

    private static bool Same(ItemInstanceData one, ItemInstanceData other) => one != null && other != null && one.guid == other.guid;

    private static bool Holds(ItemInstanceData backpack, ItemInstanceData item)
    {
        return backpack != null && backpack.TryGetDataEntry(DataEntryKey.BackpackData, out BackpackData contents) && contents.itemSlots != null
            && contents.itemSlots.Any(slot => slot != null && !slot.IsEmpty() && Same(slot.data, item));
    }

    /// <summary>Every Photon event (from <see cref="Runtime"/>), once the game has dealt with it.</summary>
    internal static void Heard(EventData message)
    {
        if (message.Code != CallEvent || Off || !PhotonNetwork.IsMasterClient || message.CustomData is not Hashtable call || call[Number] is not int number)
        {
            return;
        }
        object[] with = call[With] as object[];
        if (PhotonNetwork.GetPhotonView(number) == null)
        {
            // (The game drops a call to what is no longer there.)
            Missed(number, call[NamePlace] is byte place ? PhotonNetwork.PhotonServerSettings.RpcList[place] : call[Name] as string, with);
        }
        // (A copy that came with a call counts either way: it is this game's own by the time the call is made, or dropped.)
        if (takenOut.Count > 0 && with != null)
        {
            TakeOutAgain(with);
        }
        if (inside.Count > 0)
        {
            Look(with);
        }
    }

    private static void Missed(int number, string name, object[] with)
    {
        ItemInstanceData backpack = pickedUp.FindLast(p => p.number == number).backpack;
        if (name is nameof(Backpack.RPCAddItemToBackpack) or nameof(CharacterBackpackHandler.RPCAddItemToCharacterBackpack)
            && with is { Length: 3 } && with[0] is PhotonView scout && with[1] is byte from && with[2] is byte into)
        {
            LookAfter(backpack, scout, from, into);
        }
        else if (name == nameof(JetpackItem.RPCAddFuel) && backpack != null && with is { Length: 1 } && with[0] is float fuel)
        {
            Refuel(backpack, fuel);
        }
    }

    /// <summary>A scout's game has just told everyone what goes into which backpack (their slot, as this game knows it, is still full).</summary>
    private static void LookAfter(ItemInstanceData backpack, PhotonView view, byte from, byte into)
    {
        global::Player scout = Off || !PhotonNetwork.IsMasterClient || view == null ? null : view.GetComponent<global::Player>();
        ItemSlot slot = scout != null ? scout.GetItemSlot(from) : null;
        if (slot == null || slot.IsEmpty() || slot.data == null)
        {
            return;
        }
        // (Put back in where it was taken out of: it may be in there again.)
        takenOut.RemoveAll(taken => Same(taken.backpack, backpack) && Same(taken.item, slot.data));
        (Holds(backpack, slot.data) ? inside : outside).Add(new Stash
        {
            scout = scout,
            from = from,
            prefab = slot.prefab,
            item = slot.data,
            backpack = backpack,
            into = into,
            time = Time.realtimeSinceStartup,
        });
    }

    /// <summary>
    /// What was put in and is not in there any more: a copy of the backpack from another game (among what came with its call) took it out, and it has to go
    /// back in. Whatever else took it out was meant to: a scout who wanted it, a fire. And a parachute (the game's cut one) has opened: a guest's game takes
    /// it out of their backpack without telling the host, and only their next copy shows it.
    /// </summary>
    private static void Look(object[] with = null)
    {
        for (int i = inside.Count - 1; i >= 0; i--)
        {
            Stash stash = inside[i];
            bool there = Holds(stash.backpack, stash.item);
            if (there && Time.realtimeSinceStartup < stash.time + CopySeconds)
            {
                continue;
            }
            inside.RemoveAt(i);
            if (!there && with != null && with.OfType<ItemInstanceData>().Any(copy => Same(copy, stash.backpack)) && !stash.prefab.CompareTag(AutoParachute.ParachuteTag))
            {
                outside.Add(stash);
            }
        }
    }

    /// <summary>A copy of a backpack from another game (among what came with its call) still has what was taken out of it a moment ago: that belongs to someone else by now, or is used up.</summary>
    private static void TakeOutAgain(object[] with)
    {
        foreach (ItemInstanceData copy in with.OfType<ItemInstanceData>())
        {
            if (!takenOut.Exists(taken => Same(taken.backpack, copy)) || !copy.TryGetDataEntry(DataEntryKey.BackpackData, out BackpackData contents))
            {
                continue;
            }
            foreach (ItemSlot slot in contents.itemSlots)
            {
                if (slot == null || slot.IsEmpty() || !takenOut.Exists(taken => Same(taken.backpack, copy) && Same(taken.item, slot.data)))
                {
                    continue;
                }
                OutAgain++;
                Plugin.Log.LogInfo($"{slot.prefab.gameObject.name} was taken out of a backpack as it changed hands: it stays out.");
                slot.EmptyOut();
                TellLater(copy);
            }
        }
    }

    /// <summary>Once everything that came at the same time is dealt with: a backpack being dropped is then on the ground.</summary>
    private static void TellLater(ItemInstanceData backpack)
    {
        if (!untold.Contains(backpack))
        {
            untold.Add(backpack);
        }
    }

    internal static void Tick()
    {
        if (inside.Count + outside.Count + takenOut.Count + untold.Count == 0)
        {
            return;
        }
        if (!PhotonNetwork.IsMasterClient)
        {
            Reset();
            return;
        }
        takenOut.RemoveAll(taken => Time.realtimeSinceStartup > taken.time + CopySeconds);
        foreach (ItemInstanceData backpack in untold)
        {
            Backpack where = Find(backpack, out global::Player wearer, out List<Backpack> seen);
            if (where != null)
            {
                Tell(where, wearer, seen);
            }
        }
        untold.Clear();
        Look();
        foreach (Stash stash in outside.ToArray())
        {
            ItemSlot slot = stash.scout != null ? stash.scout.GetItemSlot(stash.from) : null;
            bool left = slot != null && (slot.IsEmpty() || !Same(slot.data, stash.item));
            if (!left && slot != null && Time.realtimeSinceStartup < stash.time + LeavingSeconds)
            {
                continue;
            }
            outside.Remove(stash);
            if (left)
            {
                Settle(stash);
            }
        }
    }

    private static void Settle(Stash stash)
    {
        string what = $"{stash.prefab.gameObject.name} was put into a backpack as it changed hands: ";
        if (Put(stash))
        {
            PutIn++;
            stash.time = Time.realtimeSinceStartup;
            inside.Add(stash);
            Plugin.Log.LogInfo(what + "it is in there now.");
            return;
        }
        GivenBack++;
        Plugin.Log.LogInfo(what + (HandBack(stash) ? "the scout has it again." : "it lies by the scout."));
    }

    /// <summary>Where a backpack is now: on someone's back (or in their hands), or on the ground. And all there is to see of it.</summary>
    private static Backpack Find(ItemInstanceData backpack, out global::Player wearer, out List<Backpack> seen)
    {
        // (Something destroyed stays in the game's list until the end of the frame.)
        seen = Item.ALL_ITEMS.OfType<Backpack>().Where(b => b != null && Same(b.data, backpack) && PhotonNetwork.GetPhotonView(b.photonView.ViewID) == b.photonView).ToList();
        wearer = PlayerHandler.GetAllPlayerCharacters().Where(scout => scout != null).Select(scout => scout.player)
            .FirstOrDefault(player => player != null && !player.backpackSlot.IsEmpty() && Same(player.backpackSlot.data, backpack));
        return wearer != null ? wearer.backpackSlot.prefab as Backpack : seen.Find(b => b.itemState == ItemState.Ground);
    }

    /// <summary>
    /// The item goes into the backpack wherever that is now, into the slot chosen or else a free one (if there is one). Every game gets to know what is in
    /// there either way: on the scout's own, the item has been in the slot they chose since.
    /// </summary>
    private static bool Put(Stash stash)
    {
        Backpack backpack = Find(stash.backpack, out global::Player wearer, out List<Backpack> seen);
        if (backpack == null)
        {
            return false;
        }
        ItemInstanceData data = wearer != null ? wearer.backpackSlot.data : backpack.data;
        if (!data.TryGetDataEntry(DataEntryKey.BackpackData, out BackpackData contents))
        {
            contents = data.RegisterNewEntry<BackpackData>(DataEntryKey.BackpackData);
        }
        bool six = SixSlotBackpack.HoldsSix(backpack);
        if (six)
        {
            SixSlotBackpack.Ensure(contents);
        }
        // (A Fannypack's contents have four slots as well; only two of them can be reached.)
        int slots = Mathf.Min(six ? SixSlotBackpack.Slots : backpack.slotCount, contents.itemSlots.Length);
        int free = stash.into < slots && contents.itemSlots[stash.into].IsEmpty() ? stash.into : Array.FindIndex(contents.itemSlots, 0, slots, slot => slot.IsEmpty());
        if (free >= 0)
        {
            contents.AddItem(stash.prefab, stash.item, (byte)free);
            stash.backpack = data;
        }
        Tell(backpack, wearer, seen);
        return free >= 0;
    }

    /// <summary>Every game gets to know what is in a backpack, on someone's back (or in their hands) or on the ground, and here it is seen in there.</summary>
    private static void Tell(Backpack backpack, global::Player wearer, List<Backpack> seen)
    {
        if (wearer != null)
        {
            byte[] all = IBinarySerializable.ToManagedArray(new InventorySyncData(wearer.itemSlots, wearer.backpackSlot, wearer.tempFullSlot));
            wearer.photonView.RPC(nameof(global::Player.SyncInventoryRPC), RpcTarget.Others, all, false);
            CharacterBackpackHandler back = wearer.character.refs.backpackHandler;
            if (back.lastShow)
            {
                back.activeBackpackVisuals.RefreshVisuals();
            }
            back.activeBackpackVisuals.RefreshPocketBehaviors(wearer);
            wearer.character.refs.items.RefreshAllCharacterCarryWeight();
        }
        else
        {
            backpack.photonView.RPC(nameof(Item.SetItemInstanceDataRPC), RpcTarget.Others, backpack.data);
        }
        foreach (Backpack each in seen)
        {
            each.UpdateBackpackVisuals();
        }
    }

    /// <summary>As an item picked up goes into a scout's hand; without a slot left for it, it is dropped in front of them.</summary>
    private static bool HandBack(Stash stash)
    {
        Character scout = stash.scout.character;
        if (HostLossFixes.Able(scout) && stash.scout.AddItem(stash.prefab.itemID, stash.item, out ItemSlot slot))
        {
            scout.photonView.RPC(nameof(CharacterItems.OnPickupAccepted), stash.scout.photonView.Owner, slot.itemSlotID);
            return true;
        }
        Vector3 at = ItemFixes.ClearDrop(scout.Center, scout.Center + scout.data.lookDirection_Flat.normalized * 0.6f, null);
        PhotonView made = PhotonNetwork.InstantiateItemRoom(stash.prefab.gameObject.name, at, Quaternion.identity).GetComponent<PhotonView>();
        made.RPC(nameof(Item.SetKinematicRPC), RpcTarget.AllBuffered, false, at, Quaternion.identity);
        made.RPC(nameof(Item.SetItemInstanceDataRPC), RpcTarget.All, stash.item);
        A13_ButterFingers.PassThrough(scout, made);
        return false;
    }

    /// <summary>Put into a backpack that is in its wearer's hands just now: it is seen in there. (The game showed it on their back: <see cref="NothingStays"/>.)</summary>
    private static void ShowInHands(CharacterBackpackHandler back)
    {
        if (back.character.data.currentItem is Backpack held && Same(held.data, back.character.player.backpackSlot.data))
        {
            held.UpdateBackpackVisuals();
        }
    }

    /// <summary>The backpack is where something in it was taken from, and the game has told everyone of it there.</summary>
    private static bool StillThere(BackpackReference place)
    {
        if (place.type == BackpackReference.BackpackType.Item)
        {
            return PhotonNetwork.GetPhotonView(place.view.ViewID) == place.view;
        }
        Character scout = place.view.GetComponent<Character>();
        Optionable<byte> chosen = scout.refs.items.currentSelectedSlot;
        return !scout.player.backpackSlot.IsEmpty() && !(chosen.IsSome && chosen.Value == 3);
    }

    /// <summary>What a Jetpack was fed as it was picked up: every game adds it where it is now, by the game's own calls.</summary>
    private static void Refuel(ItemInstanceData backpack, float fuel)
    {
        Backpack jetpack = Find(backpack, out global::Player wearer, out _);
        if (jetpack == null)
        {
            return;
        }
        Refuelled++;
        if (wearer != null)
        {
            wearer.character.photonView.RPC(nameof(CharacterBackpackHandler.RPCAddFuelToJetpack), RpcTarget.All, fuel);
        }
        else
        {
            jetpack.photonView.RPC(nameof(JetpackItem.RPCAddFuel), RpcTarget.All, fuel);
        }
    }

    /// <summary>The host gives a backpack to whoever asked first: what lay on the ground is gone with this.</summary>
    [HarmonyPatch(typeof(Item), nameof(Item.RequestPickup))]
    private static class PickedUp
    {
        private static void Prefix(Item __instance, out int __state) => __state = __instance is Backpack ? __instance.photonView.ViewID : 0;

        private static void Postfix(PhotonView characterView, int __state)
        {
            if (__state != 0 && PhotonNetwork.GetPhotonView(__state) == null)
            {
                Character scout = characterView.GetComponent<Character>();
                float now = Time.realtimeSinceStartup;
                pickedUp.RemoveAll(p => p.time < now - KnownSeconds);
                pickedUp.Add((__state, scout.player.backpackSlot.data, now));
                CharacterBackpackHandler back = scout.refs.backpackHandler;
                if (back.lastShow && !Off)
                {
                    // (The one they wore came off in this same frame: the game would not notice, and go on showing what was in that.)
                    back.lastShow = false;
                    NothingStays.Clear(back);
                }
            }
        }
    }

    [HarmonyPatch(typeof(Backpack), nameof(Backpack.RPCAddItemToBackpack))]
    private static class PutIntoLying
    {
        private static void Postfix(Backpack __instance, PhotonView playerView, byte slotID, byte backpackSlotID) => LookAfter(__instance.data, playerView, slotID, backpackSlotID);
    }

    [HarmonyPatch(typeof(CharacterBackpackHandler), nameof(CharacterBackpackHandler.RPCAddItemToCharacterBackpack))]
    private static class PutIntoWorn
    {
        /// <summary>Nothing on that scout's back any more: nothing goes into what the slot remembers of it.</summary>
        private static bool Prefix(CharacterBackpackHandler __instance) => Off || !PhotonNetwork.IsMasterClient || !__instance.character.player.backpackSlot.IsEmpty();

        private static void Postfix(CharacterBackpackHandler __instance, PhotonView playerView, byte inventorySlotID, byte backpackSlotID)
        {
            LookAfter(__instance.character.player.backpackSlot.data, playerView, inventorySlotID, backpackSlotID);
            if (!Off && PhotonNetwork.IsMasterClient && !__instance.lastShow && !__instance.character.player.backpackSlot.IsEmpty())
            {
                ShowInHands(__instance);
            }
        }
    }

    /// <summary>The game takes something out of a backpack: a scout gets it, or it blows up in there.</summary>
    [HarmonyPatch(typeof(Item), nameof(Item.ClearDataFromBackpack))]
    private static class TakenOut
    {
        private static void Postfix(Item __instance)
        {
            Look();
            if (Off || !PhotonNetwork.IsMasterClient || __instance.backpackReference.IsNone || __instance.data == null)
            {
                return;
            }
            BackpackReference place = __instance.backpackReference.Value.Item2;
            ItemInstanceData backpack = place.GetItemInstanceData();
            takenOut.Add((backpack, __instance.data, Time.realtimeSinceStartup));
            if (!StillThere(place))
            {
                Moved++;
                TellLater(backpack);
            }
        }
    }

    /// <summary>
    /// With no backpack on a scout's back, nothing of one stays there. The game leaves the contents of a Fannypack (of anything but a Backpack) that comes off
    /// without having been in the hands (its wearer dies, or picks someone up), and it makes those of a backpack in the hands there when something is put in.
    /// Out of sight, they could still be taken, and with the same kind in the same slot they were taken for the contents of the next backpack: whoever took one
    /// out got the old one.
    /// </summary>
    [HarmonyPatch(typeof(CharacterBackpackHandler), nameof(CharacterBackpackHandler.LateUpdate))]
    private static class NothingStays
    {
        private static void Postfix(CharacterBackpackHandler __instance)
        {
            if (!__instance.lastShow && !Off && PhotonNetwork.IsMasterClient)
            {
                Clear(__instance);
            }
        }

        internal static void Clear(CharacterBackpackHandler back)
        {
            Clear(back.backpackVisuals);
            Clear(back.fannypackVisuals);
            Clear(back.jetpackVisuals);
            Clear(back.rocketpackVisuals);
        }

        private static void Clear(BackpackOnBackVisuals shown)
        {
            if (shown.visualItems.Count > 0)
            {
                shown.RemoveVisuals();
            }
        }
    }
}
