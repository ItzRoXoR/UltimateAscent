using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using Photon.Pun;
using UltimateAscent.Core;
using UltimateAscent.Features.Fixes;
using UnityEngine;
using Zorro.Core;
using Zorro.Core.Serizalization;

namespace UltimateAscent.SmokeTest;

/// <summary>
/// "-Only packlamp" (every ascent): a lit lamp in a guest's backpack burns its charge down (a player's report, 2026-12-29: "when they light a lamp and
/// put it in their backpack, it sometimes stays lit without consuming any charge"; see <see cref="ItemFixes"/>), and a guest's lit Candle burns on in there.
/// Seen from both sides: first this game is the guest's, then the host's, and the harness' other player wears the backpack.
/// </summary>
internal sealed partial class Runner
{
    /// <summary>What this game tells the others of an item, by the game's own message with all the item's data: heard as it is sent.</summary>
    private static class Handed
    {
        internal static Action<RpcTarget, ItemInstanceData> Heard;
        private static Harmony patches;

        private static void Before(string __0, RpcTarget __1, object[] __2)
        {
            if (__0 == nameof(Item.SetItemInstanceDataRPC) && __2.Length == 1 && __2[0] is ItemInstanceData data)
            {
                Heard?.Invoke(__1, data);
            }
        }

        internal static void Listen()
        {
            patches = new Harmony("UltimateAscent.SmokeTest.Handed");
            patches.Patch(AccessTools.Method(typeof(PhotonView), nameof(PhotonView.RPC), new[] { typeof(string), typeof(RpcTarget), typeof(object[]) }), new HarmonyMethod(typeof(Handed), nameof(Before)));
        }

        internal static void Stop()
        {
            patches?.UnpatchSelf();
            patches = null;
            Heard = null;
        }
    }

    private static bool LampLit(Item lamp) => lamp != null && (lamp.TryGetComponent(out Lantern lantern) ? lantern.lit : lamp.TryGetComponent(out Candle candle) && candle.lit);

    /// <summary>One sees it burn.</summary>
    private static bool LampShines(Item lamp) => LampLit(lamp) && (lamp.TryGetComponent(out Lantern lantern) ? lantern.lanternLight.gameObject.activeSelf : lamp.GetComponent<Candle>().awakeField.activeSelf);

    private IEnumerator PackLampCheck()
    {
        Character local = Local;
        CharacterItems hands = local.refs.items;
        Item packKind = ItemByName("Backpack");
        string[] names = { "Lantern", "Lantern_Faerie", "Torch", "Candle" };
        Item[] kinds = names.Select(ItemByName).ToArray();
        int climbed = Ascents._currentAscent;
        Backpack pack = null;
        bool others = false;
        List<GameObject> made = new List<GameObject>();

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
        ItemInstanceData Lamp(ItemInstanceData data, int slot) => Entry<BackpackData>(data, DataEntryKey.BackpackData) is BackpackData inside && !inside.itemSlots[slot].IsEmpty() ? inside.itemSlots[slot].data : null;
        float Charge(ItemInstanceData lamp) => Entry<FloatItemData>(lamp, DataEntryKey.Fuel)?.Value ?? -1f;
        bool Burns(ItemInstanceData lamp) => Entry<BoolItemData>(lamp, DataEntryKey.FlareActive)?.Value ?? false;
        Item Seen(BackpackVisuals visuals, int slot) => visuals != null && visuals.TryGetSpawnedItem((byte)slot, out Item shown) ? shown : null;
        string Say(IEnumerable<float> charges) => string.Join("/", charges.Select(c => c.ToString("0.0")));
        // A backpack on the ground with these lamps in it, each lit in the hand with the use button and put in as the wheel does.
        IEnumerator LitPack(params int[] which)
        {
            GameObject put = SpawnInFront(packKind, 1.2f);
            made.Add(put);
            pack = put.GetComponent<Backpack>();
            yield return new WaitForSeconds(0.8f);
            for (int slot = 0; slot < which.Length; slot++)
            {
                yield return SpawnIntoHand(kinds[which[slot]]);
                yield return LightHeld(held);
                pack.Stash(local, (byte)slot);
                held = null;
                yield return new WaitForSeconds(0.6f);
            }
        }
        byte[] Inventory(global::Player whose) => IBinarySerializable.ToManagedArray(new InventorySyncData(whose.itemSlots, whose.backpackSlot, whose.tempFullSlot));
        // The host's game says it goes out: as the lamp's own sync brings it.
        void OutAtTheHosts(Item shown) => ((IPunObservable)(shown.TryGetComponent(out Lantern lantern) ? (Component)lantern : shown.GetComponent<Candle>()))
            .OnPhotonSerializeView(new PhotonStream(false, new object[] { false }), default);

        Protect(true);
        Ascents._currentAscent = 17;
        HostOptions.Invalidate();
        Handed.Listen();
        try
        {
            yield return UntilUp(local);

            // This game is the guest's: the backpack is on this scout's back, what it shows is the host's.
            yield return LitPack(0, 1, 2, 3);
            hands.lastEquippedSlotTime = 0f;
            pack.Wear(local);
            BackpackVisuals Back() => local.refs.backpackHandler.activeBackpackVisuals;
            yield return Until(4f, () => !local.player.backpackSlot.IsEmpty() && Enumerable.Range(0, 4).All(slot => Seen(Back(), slot) != null));
            yield return new WaitForSeconds(0.5f);
            ItemInstanceData Mine() => local.player.backpackSlot.data;
            Item[] shown = Enumerable.Range(0, 4).Select(slot => Seen(Back(), slot)).ToArray();
            OtherHost.Enter();
            others = true;
            int theirs = OtherHost.Shows(Back());
            // All this game knows of them comes from the host's messages, as on a guest's that never had them itself (other ids, so nothing is found from before).
            ItemInstanceData[] had = new[] { Mine() }.Concat(Enumerable.Range(0, 4).Select(slot => Lamp(Mine(), slot))).ToArray();
            Guid[] ids = had.Select(d => d.guid).ToArray();
            foreach (ItemInstanceData data in had)
            {
                data.guid = Guid.NewGuid();
            }
            byte[] all = Inventory(local.player);
            byte[][] each = had.Skip(1).Select(CustomTypeRPCSerialization.SerializeItemData).ToArray();
            for (int i = 0; i < had.Length; i++)
            {
                had[i].guid = ids[i];
            }
            OtherHost.Calls(local.player.photonView, nameof(global::Player.SyncInventoryRPC), all, false);
            for (int slot = 0; slot < 4; slot++)
            {
                OtherHost.Calls(shown[slot].photonView, nameof(Item.SetItemInstanceDataRPC), CustomTypeRPCSerialization.DeserializeItemData(each[slot]));
            }
            yield return new WaitForSeconds(0.3f);
            bool anew = Enumerable.Range(0, 4).All(slot => Lamp(Mine(), slot) != had[slot + 1] && ReferenceEquals(Lamp(Mine(), slot), shown[slot].data));
            float[] Charges() => Enumerable.Range(0, 4).Select(slot => Charge(Lamp(Mine(), slot))).ToArray();
            bool[] Lit() => Enumerable.Range(0, 4).Select(slot => Burns(Lamp(Mine(), slot)) && LampShines(shown[slot])).ToArray();

            // The game's way first, so that this check is known to see it.
            ItemFixes.BurnsInOneGame = true;
            float[] before = Charges();
            yield return AsGuest(2f);
            float[] free = Charges();
            ItemFixes.BurnsInOneGame = false;
            yield return null;
            float since = Time.time;
            before = Charges();
            yield return AsGuest(8f);
            float worn = Time.time - since;
            float[] after = Charges();
            float[] bars = Enumerable.Range(0, 4).Select(slot => Entry<FloatItemData>(Lamp(Mine(), slot), DataEntryKey.UseRemainingPercentage)?.Value ?? -1f).ToArray();
            float[] full = shown.Select(s => s.TryGetComponent(out Lantern lantern) ? lantern.startingFuel : s.GetComponent<Candle>().startingFuel).ToArray();
            Check("a guest's lit lamps on their back burn their charge down in their own game (every ascent)",
                theirs == 4 && anew && Lit().All(l => l) && Enumerable.Range(0, 4).All(i => Mathf.Abs(before[i] - after[i] - worn) < 0.1f && Mathf.Abs(bars[i] - after[i] / full[i]) < 0.01f),
                $"{string.Join("/", names)}: the host's {theirs}, known only by the host's messages {anew}; the game's way, 2 s: to {Say(free)} s; then {Say(before)} s, {worn:0.00} s later {Say(after)} s, on the wheel {string.Join("/", bars.Select(b => $"{100f * b:0}"))} %; all lit {Lit().All(l => l)}");

            // The host sends the whole inventory in between (they picked something up, say): other charge, and its copy may say that the lantern is out.
            FloatItemData fuel = Entry<FloatItemData>(Lamp(Mine(), 0), DataEntryKey.Fuel);
            BoolItemData burns = Entry<BoolItemData>(Lamp(Mine(), 0), DataEntryKey.FlareActive);
            float own = fuel.Value;
            fuel.Value = own - 5f;
            burns.Value = false;
            all = Inventory(local.player);
            fuel.Value = own;
            burns.Value = true;
            OtherHost.Calls(local.player.photonView, nameof(global::Player.SyncInventoryRPC), all, false);
            since = Time.time;
            yield return AsGuest(1f);
            float told = Charge(Lamp(Mine(), 0));
            bool litAgain = Burns(Lamp(Mine(), 0));
            Check("... a charge the host sends in between is taken on, and the lamp stays lit", Mathf.Abs(told - (own - 5f - (Time.time - since))) < 0.1f && litAgain,
                $"{own:0.0} s, the host says {own - 5f:0.0} s and out; {Time.time - since:0.0} s later {told:0.0} s, lit {litAgain}");

            // The Torch and the Candle go out at the host's (put out), the Faerie Lantern burns out: a moment earlier in this game than there.
            OutAtTheHosts(shown[2]);
            OutAtTheHosts(shown[3]);
            Entry<FloatItemData>(Lamp(Mine(), 1), DataEntryKey.Fuel).Value = 0.4f;
            float[] kept = Charges();
            yield return AsGuest(0.8f);
            bool empty = Charge(Lamp(Mine(), 1)) == 0f && Burns(Lamp(Mine(), 1));
            OutAtTheHosts(shown[1]);
            yield return AsGuest(0.5f);
            float[] rest = Charges();
            bool[] burning = Enumerable.Range(0, 4).Select(slot => Burns(Lamp(Mine(), slot))).ToArray();
            bool guards = shown[3].GetComponent<Candle>().gloomSafeZone.isLit;
            Check("... and one that goes out at the host's is out in their game too, with what is left; the candle then guards nobody any more",
                empty && burning.SequenceEqual(new[] { true, false, false, false }) && rest[1] == 0f && Mathf.Abs(rest[2] - kept[2]) < 0.1f && Mathf.Abs(rest[3] - kept[3]) < 0.1f && !guards,
                $"lit {string.Join("/", burning)}, {Say(rest)} s (put out at {Say(kept)} s); the Faerie Lantern at 0 while the host's still burned {empty}; the candle guards {guards}");

            // They take it off.
            float[] sent = null;
            bool[] sentLit = null;
            Handed.Heard = (to, data) =>
            {
                if (to == RpcTarget.All && Lamp(data, 0) != null)
                {
                    sent = Enumerable.Range(0, 4).Select(slot => Charge(Lamp(data, slot))).ToArray();
                    sentLit = Enumerable.Range(0, 4).Select(slot => Burns(Lamp(data, slot))).ToArray();
                }
            };
            rest = Charges();
            hands.lastEquippedSlotTime = 0f;
            hands.EquipSlot(Optionable<byte>.Some(3));
            yield return Until(3f, () => sent != null);
            Handed.Heard = null;
            Check("... so what their game gives everyone as they take the backpack off is right", sent != null && Enumerable.Range(0, 4).All(i => Mathf.Abs(sent[i] - rest[i]) < 0.3f) && sentLit.SequenceEqual(burning),
                sent == null ? "nothing sent" : $"{Say(sent)} s, lit {string.Join("/", sentLit)}");
            yield return new WaitForSeconds(0.3f);
            OtherHost.Remove();
            others = false;
            yield return new WaitForSeconds(0.3f);
            hands.lastEquippedSlotTime = 0f;
            EmptySlots(local.player);
            local.player.EmptySlot(Optionable<byte>.Some((byte)3));
            yield return new WaitForSeconds(1f);

            // As they put one in, the others hear of it first: that it burns, by the lamp itself (the host has just sent the inventory: their copy says it is out).
            GameObject ground = SpawnInFront(packKind, 1.2f);
            made.Add(ground);
            pack = ground.GetComponent<Backpack>();
            yield return new WaitForSeconds(0.8f);
            List<string> ahead = new List<string>();
            bool aheadRight = true;
            foreach (int which in new[] { 0, 3 })
            {
                yield return SpawnIntoHand(kinds[which]);
                yield return LightHeld(held);
                Item lamp = held;
                OtherHost.Enter();
                others = true;
                Entry<BoolItemData>(lamp.data, DataEntryKey.FlareActive).Value = false;
                all = Inventory(local.player);
                Entry<BoolItemData>(lamp.data, DataEntryKey.FlareActive).Value = true;
                OtherHost.Calls(local.player.photonView, nameof(global::Player.SyncInventoryRPC), all, false);
                yield return null;
                bool forgotten = !Burns(lamp.data) && LampShines(lamp);
                (float charge, bool lit)? message = null;
                Handed.Heard = (to, data) => message = to == RpcTarget.Others && data == lamp.data ? (Charge(data), Burns(data)) : message;
                float burned = lamp.TryGetComponent(out Lantern lantern) ? lantern.fuel : lamp.GetComponent<Candle>().fuel;
                pack.Stash(local, (byte)(which == 0 ? 0 : 1));
                held = null;
                Handed.Heard = null;
                aheadRight &= forgotten && message is (float, bool) m && m.lit && Mathf.Abs(m.charge - burned) < 0.05f;
                ahead.Add($"{names[which]}: their copy says out while it burns {forgotten}, sent {(message is (float, bool) n ? $"{n.charge:0.0} s, lit {n.lit}" : "nothing")} ({burned:0.0} s left)");
                yield return new WaitForSeconds(0.3f);
                OtherHost.Remove();
                others = false;
                yield return new WaitForSeconds(0.5f);
            }
            Check("a guest's lit lamp or candle is told to the others as lit just before it goes into a backpack, also after the host has sent them their inventory", aheadRight, string.Join("; ", ahead));

            // This game is the host's: the other player's scout wears the backpack.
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
            yield return LitPack(0, 3, 2);
            OtherHost.Asks(pack.photonView, nameof(Item.RequestPickup), second.photonView);
            BackpackVisuals Theirs() => second.refs.backpackHandler.activeBackpackVisuals;
            yield return Until(4f, () => !slots.backpackSlot.IsEmpty() && Enumerable.Range(0, 3).All(slot => Seen(Theirs(), slot) != null));
            ItemInstanceData Worn() => slots.backpackSlot.data;
            float[] Hosts() => Enumerable.Range(0, 3).Select(slot => Charge(Lamp(Worn(), slot))).ToArray();
            // What the guest's game has from now on: the host has just sent it, with the backpack. The Torch is almost burned out.
            byte[] copy = CustomTypeRPCSerialization.SerializeItemData(Worn());
            since = Time.time;
            float[] put = Hosts();
            Seen(Theirs(), 2).GetComponent<Lantern>().fuel = 1.5f;
            yield return new WaitForSeconds(6f);
            float[] now = Hosts();
            bool[] shining = Enumerable.Range(0, 3).Select(slot => LampShines(Seen(Theirs(), slot))).ToArray();
            // They take it off: their game makes the backpack in their hands and sends what it knows of it. (It has burned the fuel down along, as seen above.)
            byte[] hosts = CustomTypeRPCSerialization.SerializeItemData(Worn());
            worn = Time.time - since;
            CustomTypeRPCSerialization.DeserializeItemData(copy);
            Entry<FloatItemData>(Lamp(Worn(), 0), DataEntryKey.Fuel).Value -= worn;
            Entry<FloatItemData>(Lamp(Worn(), 1), DataEntryKey.Fuel).Value -= worn;
            Entry<FloatItemData>(Lamp(Worn(), 2), DataEntryKey.Fuel).Value = 0f;
            Entry<BoolItemData>(Lamp(Worn(), 2), DataEntryKey.FlareActive).Value = false;
            byte[] burnt = CustomTypeRPCSerialization.SerializeItemData(Worn());
            CustomTypeRPCSerialization.DeserializeItemData(hosts);
            GameObject taken = OtherHost.Brings("0_Items/Backpack", second.Center + Vector3.up * 0.2f, 200);
            made.Add(taken);
            PhotonView view = taken.GetComponent<PhotonView>();
            OtherHost.Asks(view, nameof(Item.SetItemInstanceDataRPC), CustomTypeRPCSerialization.DeserializeItemData(burnt));
            OtherHost.Asks(second.photonView, nameof(CharacterItems.EquipSlotRpc), 3, view.ViewID);
            yield return new WaitForSeconds(0.6f);
            ItemInstanceData inHands = taken.GetComponent<Item>().data;
            float[] then = Enumerable.Range(0, 3).Select(slot => Charge(Lamp(inHands, slot))).ToArray();
            bool[] still = Enumerable.Range(0, 3).Select(slot => LampShines(Seen(taken.GetComponent<BackpackVisuals>(), slot))).ToArray();
            Check("a guest's lamps keep the charge they have left as the guest takes the backpack off, and one that burned out in there stays out (every ascent)",
                Mathf.Abs(put[0] - now[0] - 6f) < 0.5f && Mathf.Abs(put[1] - now[1] - 6f) < 0.5f && now[2] == 0f && shining.SequenceEqual(new[] { true, true, false })
                    && Mathf.Abs(now[0] - then[0]) < 1f && Mathf.Abs(now[1] - then[1]) < 1f && then[2] == 0f && still.SequenceEqual(shining),
                $"Lantern/Candle/Torch: {Say(put)} s as they put it on, {worn:0.0} s later {Say(now)} s, shining {string.Join("/", shining)}; 0.6 s after they took it off {Say(then)} s, shining {string.Join("/", still)}");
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
                PhotonNetwork.Destroy(left);
            }
        }
        yield return UntilUp(local);
    }
}
