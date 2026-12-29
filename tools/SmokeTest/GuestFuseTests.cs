using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using Photon.Pun;
using UltimateAscent.Core;
using UltimateAscent.Features.Fixes;
using UnityEngine;
using Zorro.Core;
using GloomSafeZone = global::Peak.GloomSafeZone;

namespace UltimateAscent.SmokeTest;

/// <summary>
/// "-Only guestfuse" (every ascent): what burns in another player's game burns down in this one's copy too (the user, 2026-12-29; see <see cref="ItemFixes"/>).
/// A stick of dynamite a guest holds lit and puts in a backpack goes off when its fuse is over, not later; the same as they take the backpack off; and a
/// Candle that has burned out at the host's guards no guest from the gloom any more.
/// </summary>
internal sealed partial class Runner
{
    private IEnumerator GuestFuseCheck()
    {
        Character local = Local;
        CharacterItems hands = local.refs.items;
        Item packKind = ItemByName("Backpack"), stickKind = ItemByName("Dynamite"), candleKind = ItemByName("Candle");
        int climbed = Ascents._currentAscent;
        bool others = false;
        List<GameObject> made = new List<GameObject>();
        string blast = stickKind.GetComponent<Dynamite>().explosionPrefab.name;

        IEnumerator Until(float most, Func<bool> done)
        {
            for (float until = Time.time + most; Time.time < until && !done();)
            {
                yield return null;
            }
        }
        IEnumerator AsGuest(float seconds)
        {
            for (float until = Time.time + seconds; Time.time < until;)
            {
                OtherHost.Lives();
                yield return new WaitForSeconds(Mathf.Min(0.5f, Mathf.Max(0f, until - Time.time)));
            }
        }
        T Entry<T>(ItemInstanceData data, DataEntryKey key) where T : DataEntryValue => data != null && data.TryGetDataEntry(key, out T value) ? value : null;
        ItemInstanceData First(ItemInstanceData pack) => Entry<BackpackData>(pack, DataEntryKey.BackpackData) is BackpackData inside && !inside.itemSlots[0].IsEmpty() ? inside.itemSlots[0].data : null;
        float Fuse(ItemInstanceData stick) => Entry<FloatItemData>(stick, DataEntryKey.Fuel)?.Value ?? -1f;
        bool Burns(ItemInstanceData stick) => Entry<BoolItemData>(stick, DataEntryKey.FlareActive)?.Value ?? false;

        Protect(true);
        Ascents._currentAscent = 16;
        HostOptions.Invalidate();
        Handed.Listen();
        try
        {
            yield return UntilUp(local);
            Info("a stick of dynamite in the game", $"its fuse {stickKind.GetComponent<Dynamite>().startingFuseTime:0.#} s, lit within {stickKind.GetComponent<Dynamite>().lightFuseRadius:0.#} m of a scout; it can go into a pocket: {stickKind.UIData.canPocket}");

            // This game is the host's: the other player picks a lit stick up, holds it for 3 s and puts it in a backpack on the ground.
            OtherHost.Visit();
            others = true;
            Vector3 aside = local.Center + Vector3.up * 0.5f - local.data.lookDirection_Flat * 4f;
            Character second = OtherHost.Brings("Character", aside, 1)?.GetComponent<Character>();
            global::Player slots = OtherHost.Brings("Player", Vector3.zero, 101)?.GetComponent<global::Player>();
            yield return new WaitForSeconds(0.5f);
            if (second == null || slots == null || second.player != slots || second.IsLocal || Local != local)
            {
                Fail("a second player with a scout and slots of their own", $"scout {second != null}, slots {slots != null}");
                yield break;
            }
            new StandIn { Scout = second }.Put(aside);
            const float whole = 6f, hold = 3f;
            int number = 200;
            foreach (bool asInGame in new[] { true, false })
            {
                ItemFixes.BurnsInOneGame = asInGame;
                GameObject ground = PhotonNetwork.InstantiateItemRoom("Backpack", aside + local.data.lookDirection_Right * 9f + Vector3.up, Quaternion.identity);
                made.Add(ground);
                Backpack pack = ground.GetComponent<Backpack>();
                GameObject lying = PhotonNetwork.InstantiateItemRoom("Dynamite", local.Center + local.data.lookDirection_Flat * 1.5f + Vector3.up * 0.5f, Quaternion.identity);
                made.Add(lying);
                Item stick = lying.GetComponent<Item>();
                yield return Until(2f, () => stick.data != null && Burns(stick.data) && Fuse(stick.data) > 0f);
                bool lit = Burns(stick.data);
                Entry<FloatItemData>(stick.data, DataEntryKey.Fuel).Value = whole;
                float began = Time.time;
                OtherHost.Asks(stick.photonView, nameof(Item.RequestPickup), second.photonView);
                byte slot = (byte)Array.FindIndex(slots.itemSlots, s => !s.IsEmpty());
                if (slot > 2)
                {
                    Fail("the other player picks up a lit stick", $"lit {lit}, slots {string.Join(", ", slots.itemSlots.Select(s => s.GetPrefabName()))}");
                    yield break;
                }
                // Their game makes it in their hand and tells everyone of it, and burns its fuse down there. (Both know the same data in this one process: this is the host's copy.)
                ItemInstanceData data = slots.itemSlots[slot].data;
                GameObject inHand = OtherHost.Brings("0_Items/Dynamite", second.Center + Vector3.up * 0.3f, number += 10);
                made.Add(inHand);
                PhotonView view = inHand.GetComponent<PhotonView>();
                OtherHost.Asks(view, nameof(Item.SetItemInstanceDataRPC), data);
                OtherHost.Asks(second.photonView, nameof(CharacterItems.EquipSlotRpc), (int)slot, view.ViewID);
                yield return new WaitForSeconds(hold - (Time.time - began));
                float held = Time.time - began, hosts = Fuse(data);
                bool theirs = !view.IsMine && second.data.currentItem == inHand.GetComponent<Item>();
                // They put it in the backpack: as the wheel does.
                int blasts = Blasts(blast);
                OtherHost.Asks(pack.photonView, nameof(Backpack.RPCAddItemToBackpack), slots.photonView, slot, (byte)0);
                OtherHost.Asks(slots.photonView, nameof(global::Player.RPCRemoveItemFromSlot), slot);
                OtherHost.Asks(second.photonView, nameof(CharacterItems.DestroyHeldItemRpc));
                if (inHand != null)
                {
                    UnityEngine.Object.Destroy(inHand);
                }
                yield return null;
                yield return null;
                bool inside = First(pack.data) == data && pack.GetComponent<BackpackVisuals>().TryGetSpawnedItem(0, out Item shown) && shown.photonView.IsMine;
                float put = Fuse(data);
                yield return Until(whole + 2f, () => Blasts(blast) > blasts);
                float bang = Time.time - began;
                bool went = Blasts(blast) > blasts;
                string seen = $"a lit stick with {whole:0} s left, in the other player's hand for {held:0.0} s ({(theirs ? "theirs" : "not theirs")}): the host's copy says {hosts:0.0} s; in the backpack ({inside}) it starts with {put:0.0} s and goes off {(went ? $"{bang:0.0} s after they took it" : "never")}";
                if (asInGame)
                {
                    Check("in the game the fuse of a guest's stick starts over in a backpack (so that this check is known to see it)", lit && theirs && inside && went && bang > whole + hold - 0.7f, seen);
                }
                else
                {
                    Check("a lit stick of dynamite a guest puts in a backpack goes off when its fuse is over (every ascent)", lit && theirs && inside && went && Mathf.Abs(bang - whole) < 0.5f, seen);
                }
                yield return new WaitForSeconds(1.5f);
                if (ground != null)
                {
                    PhotonNetwork.Destroy(ground);
                }
            }
            OtherHost.Remove();
            others = false;
            yield return new WaitForSeconds(0.5f);
            ClearStatuses(Afflictions);
            EmptySlots(local.player);
            yield return UntilUp(local);

            // This game is the guest's: a lit stick in the backpack on this scout's back, which the host's game shows and burns down.
            GameObject bag = SpawnInFront(packKind, 1.2f);
            made.Add(bag);
            Backpack worn = bag.GetComponent<Backpack>();
            yield return new WaitForSeconds(0.8f);
            yield return SpawnIntoHand(stickKind);
            yield return Until(2f, () => held != null && Burns(held.data) && Fuse(held.data) > 0f);
            ItemInstanceData mine = held.data;
            Entry<FloatItemData>(mine, DataEntryKey.Fuel).Value = 60f;
            worn.Stash(local, 0);
            held = null;
            yield return new WaitForSeconds(0.6f);
            hands.lastEquippedSlotTime = 0f;
            worn.Wear(local);
            BackpackVisuals Back() => local.refs.backpackHandler.activeBackpackVisuals;
            Item back = null;
            yield return Until(4f, () => !local.player.backpackSlot.IsEmpty() && Back().TryGetSpawnedItem(0, out back) && back != null);
            yield return new WaitForSeconds(0.5f);
            OtherHost.Enter();
            others = true;
            OtherHost.Shows(Back());
            ItemInstanceData copy = First(local.player.backpackSlot.data);
            bool known = back != null && !back.photonView.IsMine && ReferenceEquals(back.data, copy) && Burns(copy);
            ItemFixes.BurnsInOneGame = true;
            float before = Fuse(copy);
            yield return AsGuest(2f);
            float free = Fuse(copy);
            ItemFixes.BurnsInOneGame = false;
            float since = Time.time;
            before = Fuse(copy);
            yield return AsGuest(4f);
            float passed = Time.time - since, after = Fuse(copy);
            Check("the fuse of a lit stick in a guest's backpack burns down in their own game too (every ascent)", known && Mathf.Abs(free - before) < 0.05f && Mathf.Abs(before - after - passed) < 0.1f,
                $"shown by the host's {known}; in the game it stands still for 2 s: {free:0.0} s; now {before:0.0} s, {passed:0.0} s later {after:0.0} s");
            // Over in this game a moment before it is at the host's: this one blows nothing up.
            int bangs = Blasts(blast);
            Entry<FloatItemData>(copy, DataEntryKey.Fuel).Value = 0.5f;
            yield return AsGuest(1.2f);
            Check("... which blows nothing up: that is for the host's to do", Fuse(copy) == 0f && Blasts(blast) == bangs && back != null && First(local.player.backpackSlot.data) != null, $"{Fuse(copy):0.0} s, blasts {Blasts(blast) - bangs}, still in there {back != null}");
            Entry<FloatItemData>(copy, DataEntryKey.Fuel).Value = after;
            float? sent = null;
            Handed.Heard = (to, data) => sent = to == RpcTarget.All && First(data) != null ? Fuse(First(data)) : sent;
            hands.lastEquippedSlotTime = 0f;
            float rest = Fuse(copy);
            hands.EquipSlot(Optionable<byte>.Some(3));
            yield return Until(3f, () => sent != null);
            Handed.Heard = null;
            Check("... and what they give everyone as they take the backpack off is what is left of it", sent != null && Mathf.Abs(sent.Value - rest) < 0.4f, $"left {rest:0.0} s, sent {(sent != null ? $"{sent:0.0} s" : "nothing")}");
            OtherHost.Remove();
            others = false;
            yield return new WaitForSeconds(0.3f);
            hands.lastEquippedSlotTime = 0f;
            EmptySlots(local.player);
            local.player.EmptySlot(Optionable<byte>.Some((byte)3));
            yield return new WaitForSeconds(1f);

            // A lit candle on the ground, the host's: it burns out there.
            foreach (bool asInGame in new[] { true, false })
            {
                ItemFixes.BurnsInOneGame = asInGame;
                GameObject put = SpawnInFront(candleKind, 1.3f);
                made.Add(put);
                Item lying = put.GetComponent<Item>();
                Candle candle = put.GetComponent<Candle>();
                yield return new WaitForSeconds(0.7f);
                candle.LightCandle(true);
                yield return new WaitForSeconds(0.3f);
                bool own = lying.photonView.IsMine;
                OtherHost.Enter();
                others = true;
                yield return AsGuest(1f);
                bool Guarded() => GloomSafeZone.CharacterProtectedFromStatus(local, out GloomSafeZone by, out _) && by == candle.gloomSafeZone;
                bool lit = LampShines(lying) && Guarded(), notMine = own && !lying.photonView.IsMine && lying.itemState == ItemState.Ground;
                ((IPunObservable)candle).OnPhotonSerializeView(new PhotonStream(false, new object[] { false }), default);
                yield return AsGuest(1f);
                bool dark = !LampShines(lying), still = Guarded();
                string seen = $"the host's candle on the ground, {Vector3.Distance(lying.transform.position, local.Center):0.0} m off: lit, it guards the guest {lit} (theirs {!notMine}); out {dark}, it guards them {still}";
                if (asInGame)
                {
                    Check("in the game a candle that burned out on the ground still guards a guest (so that this check is known to see it)", lit && notMine && dark && still, seen);
                }
                else
                {
                    Check("a candle that burned out on the ground guards a guest no more (every ascent)", lit && notMine && dark && !still, seen);
                }
                OtherHost.Remove();
                others = false;
                yield return new WaitForSeconds(0.3f);
                if (put != null)
                {
                    PhotonNetwork.Destroy(put);
                }
            }
        }
        finally
        {
            Handed.Stop();
            ItemFixes.BurnsInOneGame = false;
            if (others)
            {
                OtherHost.Remove();
            }
            Ascents._currentAscent = climbed;
            HostOptions.Invalidate();
            foreach (GameObject left in made.Where(m => m != null))
            {
                PhotonView of = left.GetComponent<PhotonView>();
                if (of != null && of.IsMine)
                {
                    PhotonNetwork.Destroy(left);
                }
                else
                {
                    UnityEngine.Object.Destroy(left);
                }
            }
            ClearStatuses(Afflictions);
        }
    }
}
