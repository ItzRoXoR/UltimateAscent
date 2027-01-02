using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using Photon.Pun;
using UltimateAscent.Core;
using UltimateAscent.Features;
using UltimateAscent.Features.Fixes;
using UnityEngine;
using Zorro.Core;
using Status = CharacterAfflictions.STATUSTYPE;

namespace UltimateAscent.SmokeTest;

/// <summary>
/// "-Only stash" (every ascent): an item put into a backpack at the very moment the backpack changes hands (the user, 2027-01-01: "another player put a
/// lantern into a backpack lying on the ground. At the exact same moment, I picked up the backpack, and the lantern simply disappeared."; see
/// <see cref="StashFixes"/>). This game is the host's. The other player has a scout and slots of their own here, and what their game sends comes in as
/// Photon brings it: late, when the backpack is already something else. Every case first as the game does it (the fix off), then with the fix.
/// </summary>
internal sealed partial class Runner
{
    /// <summary>What was in a backpack each time this game told the others of it: with its wearer's slots, or as the thing on the ground.</summary>
    private static class PackNews
    {
        internal static readonly List<(Guid pack, Guid[] inside, byte[] copy)> Told = new List<(Guid, Guid[], byte[])>();
        private static Harmony patches;

        private static void Before(PhotonView __instance, string __0, RpcTarget __1, object[] __2)
        {
            if (__1 != RpcTarget.Others && __1 != RpcTarget.All)
            {
                return;
            }
            ItemInstanceData pack = __0 == nameof(Item.SetItemInstanceDataRPC) ? __2[0] as ItemInstanceData
                : __0 == nameof(global::Player.SyncInventoryRPC) && __instance.TryGetComponent(out global::Player whose) && !whose.backpackSlot.IsEmpty() ? whose.backpackSlot.data : null;
            // (What is told of a thing that is gone, nobody hears.)
            if (pack != null && PhotonNetwork.GetPhotonView(__instance.ViewID) == __instance && pack.TryGetDataEntry(DataEntryKey.BackpackData, out BackpackData contents))
            {
                Told.Add((pack.guid, contents.itemSlots.Where(s => !s.IsEmpty()).Select(s => s.data.guid).ToArray(), CustomTypeRPCSerialization.SerializeItemData(pack)));
            }
        }

        /// <summary>A guest's own copy of a backpack: as they last heard of it.</summary>
        internal static byte[] Copy(Guid pack) => Told.Last(t => t.pack == pack).copy;

        internal static void Listen()
        {
            patches = new Harmony("UltimateAscent.SmokeTest.PackNews");
            patches.Patch(AccessTools.Method(typeof(PhotonView), nameof(PhotonView.RPC), new[] { typeof(string), typeof(RpcTarget), typeof(object[]) }), new HarmonyMethod(typeof(PackNews), nameof(Before)));
        }

        internal static void Stop()
        {
            patches?.UnpatchSelf();
            patches = null;
        }
    }

    private IEnumerator StashCheck()
    {
        Character local = Local;
        CharacterItems hands = local.refs.items;
        Item packKind = ItemByName("Backpack"), pouchKind = ItemByName("Fannypack"), jetKind = ItemByName("Jetpack"), sixKind = SixSlotBackpack.template;
        Item lampKind = ItemByName("Lantern"), barKind = ItemByName("Granola Bar"), drinkKind = ItemByName("Energy Drink"), creamKind = ItemByName("Sunscreen");
        if (new[] { packKind, pouchKind, jetKind, sixKind, lampKind, barKind, drinkKind, creamKind }.Any(kind => kind == null))
        {
            Fail("the things for the stash test", "one of them is not in the game's item list");
            yield break;
        }
        HashSet<Item> were = new HashSet<Item>(Item.ALL_ITEMS);
        List<GameObject> made = new List<GameObject>();
        ItemInstanceData item = null;
        GameObject inHand = null;
        Backpack pack = null;
        Character second = null;
        global::Player slots = null;
        bool others = false;
        int number = 200;
        // The number the last one laid down had on the ground.
        int laid = 0;

        T Entry<T>(ItemInstanceData data, DataEntryKey key) where T : DataEntryValue => data != null && data.TryGetDataEntry(key, out T value) ? value : null;
        Item Seen(BackpackVisuals visuals, int slot) => visuals != null && visuals.TryGetSpawnedItem((byte)slot, out Item shown) && shown.gameObject.activeInHierarchy ? shown : null;
        BackpackVisuals OnBack(Character scout) => scout.refs.backpackHandler.activeBackpackVisuals;
        IEnumerator Until(float most, Func<bool> done)
        {
            for (float until = Time.time + most; Time.time < until && !done();)
            {
                yield return null;
            }
        }

        // Everywhere the item is, and whether it can be seen there (what cannot be seen in a backpack cannot be taken out).
        string Where()
        {
            List<string> found = new List<string>();
            void In(string what, ItemInstanceData data, params BackpackVisuals[] shown)
            {
                foreach (ItemSlot slot in Entry<BackpackData>(data, DataEntryKey.BackpackData)?.itemSlots.Where(s => !s.IsEmpty() && s.data.guid == item.guid) ?? Enumerable.Empty<ItemSlot>())
                {
                    bool seen = shown.Select(v => Seen(v, slot.itemSlotID)).Any(s => s != null && s.itemID == slot.prefab.itemID && s.data.guid == item.guid);
                    found.Add($"{what}, slot {slot.itemSlotID + 1}{(seen ? "" : ", unseen")}");
                }
            }
            foreach ((string whose, Character scout) in new[] { ("this scout's", local), ("the other's", second) })
            {
                if (!scout.player.backpackSlot.IsEmpty())
                {
                    In(whose + " backpack", scout.player.backpackSlot.data, OnBack(scout), scout.data.currentItem is Backpack held ? held.GetComponent<BackpackVisuals>() : null);
                }
                found.AddRange(scout.player.itemSlots.Concat(new[] { scout.player.GetItemSlot(250) }).Where(s => !s.IsEmpty() && s.data != null && s.data.guid == item.guid).Select(s => $"{whose} slot {s.itemSlotID + 1}"));
            }
            foreach (Item thing in Item.ALL_ITEMS.Where(i => i != null && !were.Contains(i) && i.gameObject.activeInHierarchy && i.itemState == ItemState.Ground && i.data != null).ToList())
            {
                if (thing is Backpack)
                {
                    In("the backpack on the ground", thing.data, thing.GetComponent<BackpackVisuals>());
                }
                else if (thing.data.guid == item.guid)
                {
                    found.Add("on the ground");
                }
            }
            return found.Count == 0 ? "nowhere" : string.Join(" and ", found);
        }

        void Clear()
        {
            second.data.passedOut = false;
            EmptySlots(local.player);
            local.player.EmptySlot(Optionable<byte>.Some((byte)3));
            if (second.data.currentItem != null || second.refs.items.currentSelectedSlot.IsSome)
            {
                OtherHost.Asks(second.photonView, nameof(CharacterItems.EquipSlotRpc), -1, -1);
            }
            EmptySlots(slots);
            slots.EmptySlot(Optionable<byte>.Some((byte)3));
            foreach (GameObject left in made.Where(m => m != null))
            {
                PhotonNetwork.Destroy(left);
            }
            made.Clear();
            foreach (Item left in Item.ALL_ITEMS.Where(i => i != null && !were.Contains(i) && i.itemState == ItemState.Ground && i.photonView != null && Vector3.Distance(i.transform.position, local.Center) < 15f).ToList())
            {
                PhotonNetwork.Destroy(left.gameObject);
            }
        }

        IEnumerator Lay(Item kind, params Item[] with)
        {
            GameObject put = SpawnInFront(kind, 1.3f);
            made.Add(put);
            pack = put.GetComponent<Backpack>();
            laid = pack.photonView.ViewID;
            yield return new WaitForSeconds(0.5f);
            BackpackData contents = pack.GetData<BackpackData>(DataEntryKey.BackpackData);
            for (int i = 0; i < with.Length; i++)
            {
                contents.AddItem(with[i], null, (byte)i);
            }
            pack.UpdateBackpackVisuals();
            yield return new WaitForSeconds(0.3f);
        }

        // The wheel's first slice.
        void PutOn()
        {
            hands.lastEquippedSlotTime = 0f;
            pack.Wear(local);
        }

        // They hold this, in a slot of theirs.
        byte TheyHold(Item kind, bool lit = false)
        {
            item = new ItemInstanceData(Guid.NewGuid());
            ItemInstanceDataHandler.AddInstanceData(item);
            if (lit)
            {
                item.RegisterNewEntry<BoolItemData>(DataEntryKey.FlareActive).Value = true;
                item.RegisterNewEntry<FloatItemData>(DataEntryKey.Fuel).Value = 42f;
            }
            slots.AddItem(kind.itemID, item, out ItemSlot slot);
            inHand = OtherHost.Brings("0_Items/" + kind.gameObject.name, second.Center + Vector3.up * 0.3f, number += 5);
            made.Add(inHand);
            PhotonView view = inHand.GetComponent<PhotonView>();
            OtherHost.Asks(view, nameof(Item.SetItemInstanceDataRPC), item);
            OtherHost.Asks(second.photonView, nameof(CharacterItems.EquipSlotRpc), (int)slot.itemSlotID, view.ViewID);
            return slot.itemSlotID;
        }

        // What their game sends as they put it into a backpack, in its order.
        void TheyPut(int into, string call, byte from, byte slot)
        {
            OtherHost.Asks(into, call, slots.photonView, from, slot);
            OtherHost.Asks(slots.photonView, nameof(global::Player.RPCRemoveItemFromSlot), from);
            OtherHost.Asks(second.photonView, nameof(CharacterItems.DestroyHeldItemRpc));
            PhotonNetwork.Destroy(inHand);
        }

        IEnumerator TheyWear(params Item[] with) => TheyPutOn(packKind, with);

        IEnumerator TheyPutOn(Item kind, params Item[] with)
        {
            yield return Lay(kind, with);
            OtherHost.Asks(pack.photonView, nameof(Item.RequestPickup), second.photonView);
            yield return Until(3f, () => !slots.backpackSlot.IsEmpty() && Enumerable.Range(0, with.Length).All(slot => Seen(OnBack(second), slot) != null));
            yield return new WaitForSeconds(0.3f);
        }

        // Their game takes the backpack into their hands, with the contents it knows.
        void TheyTakeItInHand(byte[] known)
        {
            inHand = OtherHost.Brings("0_Items/Backpack", second.Center + Vector3.up * 0.3f, number += 5);
            made.Add(inHand);
            PhotonView view = inHand.GetComponent<PhotonView>();
            OtherHost.Asks(view, nameof(Item.SetItemInstanceDataRPC), CustomTypeRPCSerialization.DeserializeItemData(known));
            OtherHost.Asks(second.photonView, nameof(CharacterItems.EquipSlotRpc), 3, view.ViewID);
        }

        // ... and drops it, with the contents it knows; their hands are empty then.
        void TheyDropIt(byte[] known)
        {
            OtherHost.Asks(second.photonView, nameof(CharacterItems.DropItemRpc), 0f, (byte)3, second.Center + local.data.lookDirection_Flat * 1.2f, Vector3.zero, Quaternion.identity, CustomTypeRPCSerialization.DeserializeItemData(known), false);
            OtherHost.Asks(slots.photonView, nameof(global::Player.RPCRemoveItemFromSlot), (byte)3);
            OtherHost.Asks(second.photonView, nameof(CharacterItems.EquipSlotRpc), -1, -1);
            PhotonNetwork.Destroy(inHand);
        }

        // This scout puts something into the backpack on the other's back, by the wheel's own call.
        IEnumerator IPut(Item kind, byte slot)
        {
            yield return SpawnIntoHand(kind);
            item = held.data;
            second.refs.backpackHandler.StashInBackpack(local, slot);
            held = null;
        }

        ItemInstanceData InSlot(ItemInstanceData backpack, int slot) => Entry<BackpackData>(backpack, DataEntryKey.BackpackData).itemSlots[slot].data;

        // This scout takes something out of a backpack, by the wheel's own call.
        void ITake(Item shown)
        {
            hands.lastEquippedSlotTime = 0f;
            shown.Interact(local);
        }

        string[] ended = new string[2];
        // What the fix has done so far: put in, given back, taken out again, told where a backpack is now.
        int[] Done() => new[] { StashFixes.PutIn, StashFixes.GivenBack, StashFixes.OutAgain, StashFixes.Moved };
        // (Nothing to tell: the others know it from the scout's own call.)
        IEnumerator Both(string what, Func<IEnumerator> race, string game, string now, Func<(bool ok, string say)> more = null, int[] does = null, bool tells = true)
        {
            bool told = false;
            (bool ok, string say) rest = (true, "");
            int[] before = Done();
            for (int way = 0; way < 2; way++)
            {
                StashFixes.Off = way == 0;
                Clear();
                yield return new WaitForSeconds(0.3f);
                PackNews.Told.Clear();
                SentOut.Clear();
                yield return race();
                yield return new WaitForSeconds(0.6f);
                ended[way] = Where();
                // The last the others heard of this backpack is what is in there.
                Guid[] holds = Entry<BackpackData>(pack.data, DataEntryKey.BackpackData).itemSlots.Where(s => !s.IsEmpty()).Select(s => s.data.guid).ToArray();
                Guid[][] news = PackNews.Told.Where(t => t.pack == pack.data.guid).Select(t => t.inside).ToArray();
                told = news.Length > 0 && news[news.Length - 1].SequenceEqual(holds) && holds.Contains(item.guid) == now.Contains("backpack");
                rest = way == 1 && more != null ? more() : rest;
            }
            does ??= now.Contains("backpack") ? new[] { 1, 0, 0, 0 } : new[] { 0, 1, 0, 0 };
            int[] did = Done().Zip(before, (a, b) => a - b).ToArray();
            Check(what, ended[0] == game && ended[1] == now && (told || !tells) && rest.ok && did.SequenceEqual(does),
                $"the game's way: {ended[0]}; now: {ended[1]}{(tells ? $", the others told what is in the backpack {told}" : "")}{rest.say}{(did.SequenceEqual(does) ? "" : $"; the fix did {string.Join("/", did)} instead of {string.Join("/", does)}")}");
        }

        Protect(true);
        SixSlotBackpack.AsMultiplayer = true;
        PackNews.Listen();
        SentOut.Listen();
        try
        {
            yield return UntilUp(local);
            OtherHost.Visit();
            others = true;
            Vector3 aside = local.Center + Vector3.up * 0.5f - local.data.lookDirection_Flat * 4f;
            second = OtherHost.Brings("Character", aside, 1)?.GetComponent<Character>();
            slots = OtherHost.Brings("Player", Vector3.zero, 101)?.GetComponent<global::Player>();
            yield return new WaitForSeconds(0.5f);
            if (second == null || slots == null || second.player != slots || second.IsLocal || Local != local)
            {
                Fail("a second player with a scout and slots of their own", $"scout {second != null}, slots {slots != null}");
                yield break;
            }
            new StandIn { Scout = second }.Put(aside);
            List<string> names = PhotonNetwork.PhotonServerSettings.RpcList;
            Info("how Photon names these calls", $"{names.Count} names; " + string.Join(", ", new[] { nameof(Backpack.RPCAddItemToBackpack), nameof(CharacterBackpackHandler.RPCAddItemToCharacterBackpack), nameof(JetpackItem.RPCAddFuel),
                nameof(Item.SetItemInstanceDataRPC), nameof(CharacterItems.DropItemRpc) }.Select(name => $"{name} {names.IndexOf(name)}")));
            string slotsOf = $"slots a scout can use: Backpack {packKind.GetComponent<Backpack>().slotCount}, Fannypack {pouchKind.GetComponent<Backpack>().slotCount}, Jetpack {jetKind.GetComponent<Backpack>().slotCount}, Six-Slot Backpack {sixKind.GetComponent<Backpack>().slotCount}";
            Info("the backpacks", slotsOf);

            IEnumerator PickedUpFirst(Item kind, Item theirs, bool lit, byte slot, float late, params Item[] with)
            {
                yield return Lay(kind, with);
                byte from = TheyHold(theirs, lit);
                yield return new WaitForSeconds(0.3f);
                int was = pack.photonView.ViewID;
                PutOn();
                if (late > 0f)
                {
                    yield return new WaitForSeconds(late);
                }
                TheyPut(was, nameof(Backpack.RPCAddItemToBackpack), from, slot);
            }

            yield return Both("a lit Lantern another player puts into the backpack on the ground as the host picks it up is in the backpack on the host's back (every ascent), and burns on",
                () => PickedUpFirst(packKind, lampKind, true, 2, 0.15f, barKind), "nowhere", "this scout's backpack, slot 3", () =>
                {
                    Item lamp = Seen(OnBack(local), 2);
                    float charge = Entry<FloatItemData>(item, DataEntryKey.Fuel)?.Value ?? -1f;
                    float weight = Afflictions.GetCurrentStatus(Status.Weight);
                    Afflictions.UpdateWeight();
                    bool weighed = Mathf.Abs(weight - Afflictions.GetCurrentStatus(Status.Weight)) < 0.001f;
                    return (LampShines(lamp) && charge > 38f && charge < 42.1f && weighed && slots.itemSlots.All(s => s.IsEmpty()),
                        $"; it shines {LampShines(lamp)}, {charge:0.0} of 42 s left; the host's weight bar counts it {weighed}; their slots are empty {slots.itemSlots.All(s => s.IsEmpty())}");
                });
            yield return Both("... also if their message comes in the same frame", () => PickedUpFirst(packKind, drinkKind, false, 0, 0f), "nowhere", "this scout's backpack, slot 1");
            yield return Both("... the same with a Fannypack", () => PickedUpFirst(pouchKind, drinkKind, false, 1, 0.1f, barKind), "nowhere", "this scout's backpack, slot 2");
            yield return Both("... and with the last slot of a Six-Slot Backpack", () => PickedUpFirst(sixKind, drinkKind, false, 5, 0.1f, barKind), "nowhere", "this scout's backpack, slot 6");

            // A third scout's messages (this scout's own slots stand in for theirs): the other one is the quicker.
            IEnumerator TheOtherPicksItUp()
            {
                yield return Lay(packKind, barKind);
                yield return SpawnIntoHand(creamKind);
                item = held.data;
                byte from = hands.currentSelectedSlot.Value;
                int was = pack.photonView.ViewID;
                OtherHost.Asks(pack.photonView, nameof(Item.RequestPickup), second.photonView);
                yield return new WaitForSeconds(0.1f);
                OtherHost.Asks(was, nameof(Backpack.RPCAddItemToBackpack), local.player.photonView, from, (byte)1);
                OtherHost.Asks(local.player.photonView, nameof(global::Player.RPCRemoveItemFromSlot), from);
                local.photonView.RPC(nameof(CharacterItems.DestroyHeldItemRpc), RpcTarget.All);
                held = null;
            }
            yield return Both("... and if another guest picks it up", TheOtherPicksItUp, "nowhere", "the other's backpack, slot 2");

            IEnumerator SameSlot(params Item[] with)
            {
                yield return Lay(packKind, with);
                byte from = TheyHold(drinkKind);
                ItemInstanceData theirs = item;
                yield return SpawnIntoHand(barKind);
                pack.Stash(local, (byte)with.Length);
                held = null;
                item = theirs;
                TheyPut(pack.photonView.ViewID, nameof(Backpack.RPCAddItemToBackpack), from, (byte)with.Length);
            }
            yield return Both("two scouts put something into the same slot: the second item goes into a free one", () => SameSlot(), "nowhere", "the backpack on the ground, slot 2");
            yield return Both("... and back into the scout's hand if the backpack is full", () => SameSlot(barKind, barKind, barKind), "nowhere", "the other's slot 1",
                () => (SentOut.ToThem.Count(name => name == nameof(CharacterItems.OnPickupAccepted)) == 1, $"; their game told to take it {SentOut.ToThem.Count(name => name == nameof(CharacterItems.OnPickupAccepted))}×"));
            IEnumerator PassedOut()
            {
                yield return Lay(packKind, barKind, barKind, barKind);
                byte from = TheyHold(drinkKind);
                ItemInstanceData theirs = item;
                yield return SpawnIntoHand(barKind);
                pack.Stash(local, 3);
                held = null;
                item = theirs;
                second.data.passedOut = true;
                TheyPut(pack.photonView.ViewID, nameof(Backpack.RPCAddItemToBackpack), from, 3);
            }
            yield return Both("... or at their feet if they cannot take it (passed out)", PassedOut, "nowhere", "on the ground", () =>
            {
                Item lying = Item.ALL_ITEMS.FirstOrDefault(i => i != null && i.data != null && i.data.guid == item.guid && i.itemState == ItemState.Ground);
                float off = lying != null ? Vector3.Distance(lying.transform.position, second.Center) : 99f;
                return (off < 4f, $", {off:0.0} m from them");
            });

            IEnumerator TakenOffFirst()
            {
                yield return Lay(packKind, barKind);
                PutOn();
                yield return Until(3f, () => Seen(OnBack(local), 0) != null);
                byte from = TheyHold(drinkKind);
                hands.lastEquippedSlotTime = 0f;
                hands.EquipSlot(Optionable<byte>.Some((byte)3));
                yield return Until(3f, () => local.data.currentItem is Backpack);
                yield return new WaitForSeconds(0.3f);
                Transform mine = local.data.currentItem.transform;
                local.photonView.RPC(nameof(CharacterItems.DropItemRpc), RpcTarget.All, 0f, (byte)3, mine.position, Vector3.zero, mine.rotation, local.player.backpackSlot.data, false);
                yield return new WaitForSeconds(0.15f);
                TheyPut(local.photonView.ViewID, nameof(CharacterBackpackHandler.RPCAddItemToCharacterBackpack), from, 1);
            }
            yield return Both("an item put into the backpack on the host's back as the host drops it is in the backpack on the ground", TakenOffFirst, "the backpack on the ground, slot 2, unseen",
                "the backpack on the ground, slot 2");

            IEnumerator OldCopyInHand(Item kind)
            {
                yield return TheyWear(barKind);
                byte[] known = CustomTypeRPCSerialization.SerializeItemData(slots.backpackSlot.data);
                yield return IPut(kind, 1);
                yield return new WaitForSeconds(0.1f);
                TheyTakeItInHand(known);
            }
            yield return Both("an item put into a guest's backpack as they take it into their hands stays in there", () => OldCopyInHand(drinkKind), "nowhere", "the other's backpack, slot 2");
            yield return Both("... but not the game's cut parachute: theirs has opened, and the host hears of it only this way", () => OldCopyInHand(ItemByName("Parachute")), "nowhere", "nowhere", does: new[] { 0, 0, 0, 0 }, tells: false);

            IEnumerator OldCopyDropped()
            {
                yield return TheyWear(barKind);
                byte[] known = CustomTypeRPCSerialization.SerializeItemData(slots.backpackSlot.data);
                TheyTakeItInHand(known);
                yield return new WaitForSeconds(0.3f);
                yield return IPut(drinkKind, 1);
                yield return new WaitForSeconds(0.1f);
                TheyDropIt(known);
            }
            yield return Both("... or as they drop it", OldCopyDropped, "nowhere", "the backpack on the ground, slot 2");

            // The other way round: taken out of their backpack as they take it off, and their game has not heard of it yet.
            IEnumerator TakenOut(bool dropped, bool usedUp)
            {
                yield return TheyWear(barKind, drinkKind);
                item = InSlot(slots.backpackSlot.data, 1);
                byte[] known = CustomTypeRPCSerialization.SerializeItemData(slots.backpackSlot.data);
                ITake(Seen(OnBack(second), 1));
                yield return new WaitForSeconds(0.1f);
                if (usedUp)
                {
                    EmptySlots(local.player);
                }
                TheyTakeItInHand(known);
                if (dropped)
                {
                    yield return new WaitForSeconds(0.05f);
                    TheyDropIt(known);
                }
            }
            yield return Both("an item taken out of a guest's backpack as they take it into their hands is there once", () => TakenOut(false, false), "this scout's slot 1 and the other's backpack, slot 2",
                "this scout's slot 1", does: new[] { 0, 0, 1, 0 });
            yield return Both("... or as they drop it", () => TakenOut(true, false), "this scout's slot 1 and the backpack on the ground, slot 2", "this scout's slot 1", does: new[] { 0, 0, 2, 0 });
            yield return Both("... and it is gone if it has been used up by then", () => TakenOut(false, true), "the other's backpack, slot 2", "nowhere", does: new[] { 0, 0, 1, 0 });

            // Their copy comes with a call to something that is gone by then (in the game it is seen in there only once the backpack has been off).
            IEnumerator WithALostCall()
            {
                yield return TheyWear(barKind, drinkKind);
                item = InSlot(slots.backpackSlot.data, 1);
                byte[] known = CustomTypeRPCSerialization.SerializeItemData(slots.backpackSlot.data);
                ITake(Seen(OnBack(second), 1));
                yield return new WaitForSeconds(0.1f);
                OtherHost.Asks(laid, nameof(Item.SetItemInstanceDataRPC), CustomTypeRPCSerialization.DeserializeItemData(known));
            }
            yield return Both("... and if their copy comes with a call to what is gone", WithALostCall, "this scout's slot 1 and the other's backpack, slot 2, unseen", "this scout's slot 1", does: new[] { 0, 0, 1, 0 });

            // Put in again right away: it has to stay, whichever copy of theirs comes then.
            IEnumerator OutAndIn(bool oldCopy)
            {
                yield return TheyWear(barKind, drinkKind);
                item = InSlot(slots.backpackSlot.data, 1);
                ITake(Seen(OnBack(second), 1));
                yield return new WaitForSeconds(0.4f);
                byte[] between = CustomTypeRPCSerialization.SerializeItemData(slots.backpackSlot.data);
                second.refs.backpackHandler.StashInBackpack(local, 1);
                yield return new WaitForSeconds(0.1f);
                TheyTakeItInHand(oldCopy ? between : CustomTypeRPCSerialization.SerializeItemData(slots.backpackSlot.data));
            }
            yield return Both("an item taken out and put back in stays in there", () => OutAndIn(false), "the other's backpack, slot 2", "the other's backpack, slot 2", does: new[] { 0, 0, 0, 0 }, tells: false);
            yield return Both("... also if their copy is from in between", () => OutAndIn(true), "nowhere", "the other's backpack, slot 2");

            // Something else is in its place by then.
            ItemInstanceData taken = null;
            IEnumerator OtherInItsPlace()
            {
                yield return TheyWear(barKind, drinkKind);
                taken = InSlot(slots.backpackSlot.data, 1);
                byte[] known = CustomTypeRPCSerialization.SerializeItemData(slots.backpackSlot.data);
                ITake(Seen(OnBack(second), 1));
                yield return new WaitForSeconds(0.4f);
                yield return IPut(creamKind, 1);
                yield return new WaitForSeconds(0.1f);
                TheyTakeItInHand(known);
            }
            yield return Both("an item put where another one was taken out is in there, and the other one is not", OtherInItsPlace, "nowhere", "the other's backpack, slot 2", () =>
            {
                ItemInstanceData put = item;
                item = taken;
                string where = Where();
                item = put;
                return (where == "this scout's slot 1", $"; the one taken out: {where}");
            }, new[] { 1, 0, 1, 0 });

            // Both messages at once (in one frame; after a hitch of the host's that is everything that came meanwhile): the other picks the backpack up, this scout takes something out of it.
            IEnumerator TakenAsPickedUp()
            {
                yield return Lay(packKind, barKind, drinkKind);
                item = InSlot(pack.data, 1);
                Item shown = Seen(pack.GetComponent<BackpackVisuals>(), 1);
                OtherHost.Asks(pack.photonView, nameof(Item.RequestPickup), second.photonView);
                ITake(shown);
                yield return new WaitForSeconds(0.5f);
                TheyTakeItInHand(PackNews.Copy(pack.data.guid));
            }
            yield return Both("an item taken out of a backpack on the ground as a guest picks it up is there once", TakenAsPickedUp, "this scout's slot 1 and the other's backpack, slot 2", "this scout's slot 1", does: new[] { 0, 0, 0, 1 });

            // It comes off their back (they die, or pick someone up) just before the item is taken out; then the other takes the same out of the one on the ground, if it is seen there.
            IEnumerator TakenAsItFalls(Item kind, float late)
            {
                yield return TheyPutOn(kind, barKind, drinkKind);
                item = InSlot(slots.backpackSlot.data, 1);
                Item shown = Seen(OnBack(second), 1);
                OtherHost.Asks(second.photonView, nameof(CharacterItems.DropItemFromSlotRPC), (byte)3, second.Center + local.data.lookDirection_Flat * 1.2f);
                if (late > 0f)
                {
                    yield return new WaitForSeconds(late);
                }
                if (shown != null)
                {
                    ITake(shown);
                }
                yield return new WaitForSeconds(0.5f);
                Backpack lying = Item.ALL_ITEMS.OfType<Backpack>().FirstOrDefault(b => b != null && b.itemState == ItemState.Ground && b.data != null && b.data.guid == pack.data.guid);
                Item again = lying != null ? Seen(lying.GetComponent<BackpackVisuals>(), 1) : null;
                if (again != null)
                {
                    OtherHost.Asks(again.photonView, nameof(Item.RequestPickup), second.photonView);
                }
            }
            yield return Both("an item taken out of a guest's backpack as it falls off their back cannot be taken a second time", () => TakenAsItFalls(packKind, 0f), "this scout's slot 1 and the other's slot 1", "this scout's slot 1",
                does: new[] { 0, 0, 0, 1 });
            yield return Both("... nor out of a Fannypack, a little later", () => TakenAsItFalls(pouchKind, 0.15f), "this scout's slot 1 and the other's slot 1", "the other's slot 1", does: new[] { 0, 0, 0, 0 });

            // Put into a backpack in their hands, without any haste; it is dropped, and the next one they wear has the same kind of thing in its first slot: what comes out of that has to be its own.
            string[] mixed = new string[2];
            for (int way = 0; way < 2; way++)
            {
                StashFixes.Off = way == 0;
                Clear();
                yield return new WaitForSeconds(0.3f);
                yield return TheyWear(barKind);
                TheyTakeItInHand(CustomTypeRPCSerialization.SerializeItemData(slots.backpackSlot.data));
                yield return new WaitForSeconds(0.5f);
                yield return IPut(drinkKind, 1);
                yield return new WaitForSeconds(0.2f);
                bool shown = second.data.currentItem is Backpack lifted && Seen(lifted.GetComponent<BackpackVisuals>(), 1) != null;
                TheyDropIt(CustomTypeRPCSerialization.SerializeItemData(slots.backpackSlot.data));
                yield return new WaitForSeconds(0.5f);
                string dropped = Where();
                yield return TheyWear(barKind);
                Guid own = Entry<BackpackData>(slots.backpackSlot.data, DataEntryKey.BackpackData).itemSlots[0].data.guid;
                hands.lastEquippedSlotTime = 0f;
                Seen(OnBack(second), 0).Interact(local);
                yield return new WaitForSeconds(0.5f);
                ItemSlot got = local.player.itemSlots.FirstOrDefault(s => !s.IsEmpty() && s.prefab.itemID == barKind.itemID);
                mixed[way] = $"seen in the one in their hands {shown}, then {dropped}; out of the next one comes {(got == null ? "nothing" : got.data.guid == own ? "its own" : "another one's")}";
            }
            Check("what comes out of a backpack is its own, also after something was put into another one in that scout's hands",
                mixed[0].EndsWith("another one's") && mixed[1] == "seen in the one in their hands True, then the backpack on the ground, slot 2; out of the next one comes its own", $"the game's way: {mixed[0]}; now: {mixed[1]}");

            // The same with a Fannypack that falls off their back.
            string[] pouch = new string[2];
            for (int way = 0; way < 2; way++)
            {
                StashFixes.Off = way == 0;
                Clear();
                yield return new WaitForSeconds(0.3f);
                yield return TheyPutOn(pouchKind, barKind);
                OtherHost.Asks(second.photonView, nameof(CharacterItems.DropItemFromSlotRPC), (byte)3, second.Center + local.data.lookDirection_Flat * 1.2f);
                yield return new WaitForSeconds(0.5f);
                yield return TheyPutOn(pouchKind, barKind);
                Guid own = InSlot(slots.backpackSlot.data, 0).guid;
                ITake(Seen(OnBack(second), 0));
                yield return new WaitForSeconds(0.5f);
                ItemSlot got = local.player.itemSlots.FirstOrDefault(s => !s.IsEmpty() && s.prefab.itemID == barKind.itemID);
                pouch[way] = got == null ? "nothing" : got.data.guid == own ? "its own" : "another one's";
            }
            Check("... and after a Fannypack fell off their back", pouch[0] == "another one's" && pouch[1] == "its own", $"out of the next one comes, the game's way: {pouch[0]}; now: {pouch[1]}");

            // And after they dropped one and put on another with the same in it, all of it in one frame of the host's (whose game stood still meanwhile).
            string[] swapped = new string[2];
            for (int way = 0; way < 2; way++)
            {
                StashFixes.Off = way == 0;
                Clear();
                yield return new WaitForSeconds(0.3f);
                yield return TheyWear(barKind, drinkKind);
                item = InSlot(slots.backpackSlot.data, 1);
                byte[] known = CustomTypeRPCSerialization.SerializeItemData(slots.backpackSlot.data);
                yield return Lay(packKind, barKind, drinkKind);
                Guid own = InSlot(pack.data, 1).guid;
                TheyTakeItInHand(known);
                TheyDropIt(known);
                OtherHost.Asks(pack.photonView, nameof(Item.RequestPickup), second.photonView);
                yield return new WaitForSeconds(0.6f);
                ITake(Seen(OnBack(second), 1));
                yield return new WaitForSeconds(0.5f);
                ItemSlot got = local.player.itemSlots.FirstOrDefault(s => !s.IsEmpty() && s.prefab.itemID == drinkKind.itemID);
                swapped[way] = $"{(got == null ? "nothing" : got.data.guid == own ? "its own" : "the first one's")}, and that of the first one is {Where()}";
            }
            Check("... and after they changed backpacks while the host's game stood still", swapped[0] == "the first one's, and that of the first one is this scout's slot 1 and the backpack on the ground, slot 2"
                && swapped[1] == "its own, and that of the first one is the backpack on the ground, slot 2", $"out of the next one comes, the game's way: {swapped[0]}; now: {swapped[1]}");

            // What must not change.
            StashFixes.Off = false;
            int acted = Done().Sum();
            Clear();
            yield return new WaitForSeconds(0.3f);
            yield return TheyWear(barKind);
            yield return IPut(drinkKind, 1);
            yield return Until(2f, () => Seen(OnBack(second), 1) != null);
            hands.lastEquippedSlotTime = 0f;
            Seen(OnBack(second), 1).Interact(local);
            yield return new WaitForSeconds(0.1f);
            TheyTakeItInHand(CustomTypeRPCSerialization.SerializeItemData(slots.backpackSlot.data));
            yield return new WaitForSeconds(0.6f);
            string out1 = Where();
            Check("what a scout has taken out of a guest's backpack again does not come back into it", out1.StartsWith("this scout's slot") && !out1.Contains(" and ") && Done().Sum() == acted,
                $"{out1}; the fix stepped in {Done().Sum() - acted}×");

            Clear();
            yield return new WaitForSeconds(0.3f);
            yield return Lay(packKind, barKind);
            byte slotOf = TheyHold(drinkKind);
            yield return new WaitForSeconds(0.3f);
            TheyPut(pack.photonView.ViewID, nameof(Backpack.RPCAddItemToBackpack), slotOf, 2);
            yield return new WaitForSeconds(0.4f);
            string lies = Where();
            PutOn();
            yield return new WaitForSeconds(0.6f);
            string worn = Where();
            Check("an item put in just before is picked up with the backpack, as in the game", lies == "the backpack on the ground, slot 3" && worn == "this scout's backpack, slot 3" && Done().Sum() == acted,
                $"{lies}, then {worn}; the fix stepped in {Done().Sum() - acted}×");

            // A Jetpack is fed instead: the item is used up, its fuel has to arrive.
            float[] tank = new float[2];
            int refuelled = StashFixes.Refuelled;
            for (int way = 0; way < 2; way++)
            {
                StashFixes.Off = way == 0;
                Clear();
                yield return new WaitForSeconds(0.3f);
                yield return Lay(jetKind);
                Entry<FloatItemData>(pack.data, DataEntryKey.Fuel).Value = 40f;
                int was = pack.photonView.ViewID;
                PutOn();
                yield return new WaitForSeconds(0.1f);
                OtherHost.Asks(was, nameof(JetpackItem.RPCAddFuel), 25f);
                yield return new WaitForSeconds(0.3f);
                tank[way] = Entry<FloatItemData>(local.player.backpackSlot.data, DataEntryKey.Fuel)?.Value ?? -1f;
            }
            Check("what another player feeds a Jetpack on the ground as the host picks it up is in its tank", Mathf.Abs(tank[0] - 40f) < 0.01f && Mathf.Abs(tank[1] - 65f) < 0.01f && StashFixes.Refuelled == refuelled + 1,
                $"40 + 25: the game's way {tank[0]:0.#}, now {tank[1]:0.#}");
        }
        finally
        {
            StashFixes.Off = false;
            SixSlotBackpack.AsMultiplayer = false;
            PackNews.Stop();
            SentOut.Stop();
            if (second != null && slots != null)
            {
                Clear();
            }
            if (others)
            {
                OtherHost.Remove();
            }
            Protect(false);
        }
    }
}
