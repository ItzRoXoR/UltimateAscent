using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using Peak;
using Photon.Pun;
using UltimateAscent.Core;
using UltimateAscent.Features;
using UnityEngine;
using Zorro.Core;
using Status = CharacterAfflictions.STATUSTYPE;

namespace UltimateAscent.SmokeTest;

/// <summary>
/// From ascent 17 what was charred stays ruined (charred): cooked at a campfire the game's way, then put away and taken out,
/// dropped and picked up, packed and unpacked; lights go out, worn things stop working, a few things are spared; food is
/// still eaten, for its poison alone. And every item of the game once as a charred copy, on the ground and in the hands,
/// watching for errors (charredall).
/// </summary>
internal sealed partial class Runner
{
    private static int PartsOf(Item item) => item.GetComponents<ItemAction>().Length + item.GetComponents<ItemComponent>().Count(c => !(c is ItemCooking));

    private static string LookOf(Item item) => item == null ? "nothing"
        : $"{item.GetItemName()}: cooked {BurnedItems.CookedLevel(item)}, usable {item.CanUsePrimary()}{(item.canUseOnFriend ? ", on a friend" : "")}, {PartsOf(item)} parts";

    private static bool RuinedLook(Item item) => item != null && BurnedItems.CookedLevel(item) == 5 && !item.CanUsePrimary() && !item.canUseOnFriend && PartsOf(item) == 0;

    private static float HungerIn(Item item) => item.GetComponents<Action_RestoreHunger>().Where(a => a.enabled).Sum(a => a.restorationAmount);

    private static float PoisonIn(Item item) => item.GetComponents<Action_ModifyStatus>().Where(a => a.enabled && a.statusType == Status.Poison).Sum(a => a.changeAmount);

    private static string FoodLookOf(Item item) => item == null ? "nothing"
        : $"{LookOf(item)}, {HungerIn(item) * 100f:0.#} hunger, {item.GetComponents<Action_GiveExtraStamina>().Sum(a => a.amount) * 100f:0.#} extra stamina, {PoisonIn(item) * 100f:0.#} poison";

    /// <summary>Charred food: the game's burnt food, still eaten and fed to others, for no hunger or extra stamina and the game's poison.</summary>
    private static bool BurntFoodLook(Item item) => item != null && BurnedItems.CookedLevel(item) == 5 && item.CanUsePrimary() && item.canUseOnFriend && HungerIn(item) == 0f
        && item.GetComponents<Action_GiveExtraStamina>().All(a => a.amount == 0f) && PoisonIn(item) > 0.19f;

    /// <summary>The thorns stuck in this player's scout: when, where and by what (locked statuses do not keep them out).</summary>
    private static readonly List<string> thornsFrom = new List<string>();

    [HarmonyPatch(typeof(CharacterAfflictions), nameof(CharacterAfflictions.AddThorn), typeof(int), typeof(ushort), typeof(bool))]
    private static class ThornsFrom
    {
        private static void Prefix(CharacterAfflictions __instance)
        {
            if (__instance.character == null || !__instance.character.IsLocal || thornsFrom.Count >= 40)
            {
                return;
            }
            IEnumerable<string> by = new System.Diagnostics.StackTrace(2, false).GetFrames().Select(f => f.GetMethod()).Where(m => m != null).Take(6)
                .Select(m => $"{(m.DeclaringType != null ? m.DeclaringType.Name + "." : "")}{m.Name}");
            thornsFrom.Add($"at {Time.time:0.0} s, ascent {Ascents._currentAscent}, the scout at {__instance.character.Center:0.0}: {string.Join(" < ", by)}");
        }
    }

    /// <summary>
    /// Thorns the scout has caught are told, then taken out: a burnt Energy Drink bursts, as in the game, and at the Mesa's
    /// campfire it throws them into the cacti. Enough thorns knock them out and leave no room on the bar for what is measured next.
    /// </summary>
    private void NoThorns(string when)
    {
        CharacterAfflictions body = Local.refs.afflictions;
        int stuck = body.physicalThorns.Count(t => t != null && t.stuckIn);
        if (stuck > 0)
        {
            Info($"thorns stuck in the scout {when}", $"{stuck}: {string.Join(" | ", thornsFrom)}");
            body.RemoveAllThorns();
        }
        thornsFrom.Clear();
    }

    private static Campfire LitFire(Vector3 near) =>
        Campfire.ALL_CAMPFIRES.Where(c => c != null && c.Lit).OrderBy(c => Vector3.Distance(c.transform.position, near)).FirstOrDefault();

    private IEnumerator StandAtFire()
    {
        Character local = Local;
        Campfire fire = LitFire(local.Center);
        if (fire == null)
        {
            yield break;
        }
        Vector3 toCamp = MapHandler.CurrentBaseCampSpawnPoint != null ? MapHandler.CurrentBaseCampSpawnPoint.position - fire.transform.position : local.Center - fire.transform.position;
        toCamp.y = 0f;
        local.photonView.RPC("WarpPlayerRPC", RpcTarget.All, fire.transform.position + (toCamp.sqrMagnitude > 0.01f ? toCamp.normalized : Vector3.forward) * 1.6f + Vector3.up, false);
        for (float until = Time.time + 3f; Time.time < until && Vector3.Distance(local.Center, fire.transform.position) > 3f;)
        {
            yield return null;
        }
        yield return new WaitForSeconds(0.6f);
    }

    /// <summary>One cooking cycle of what is in the hands: what the campfire does when the cast is done (its cast itself would also count a Steam stat).</summary>
    private static void CookAtFire()
    {
        Character local = Local;
        Campfire fire = LitFire(local.Center);
        Item cooked = local.data.currentItem;
        fire.Interact(local);
        cooked.cooking.FinishCooking();
        fire.CancelCast(local);
    }

    private IEnumerator CharredCheck()
    {
        Character local = Local;
        CharacterItems hands = local.refs.items;
        int climbed = Ascents._currentAscent;
        bool charring = UltimateAscent.Plugin.HotCampfires.Value;
        Backpack bag = null;
        Item lying = null;

        IEnumerator Until(float most, Func<bool> done)
        {
            for (float until = Time.time + most; Time.time < until && !done();)
            {
                yield return null;
            }
        }
        void On(int ascent, bool hotFires = true)
        {
            Ascents._currentAscent = ascent;
            UltimateAscent.Plugin.HotCampfires.Value = hotFires;
            HostOptions.Invalidate();
        }
        void EmptyHands()
        {
            hands.lastEquippedSlotTime = 0f;
            hands.EquipSlot(Optionable<byte>.None);
            for (byte slot = 0; slot < local.player.itemSlots.Length; slot++)
            {
                local.player.EmptySlot(Optionable<byte>.Some(slot));
            }
            local.player.EmptySlot(Optionable<byte>.Some((byte)250));
            local.player.EmptySlot(Optionable<byte>.Some((byte)3));
        }
        IEnumerator Equip(Optionable<byte> slot)
        {
            hands.lastEquippedSlotTime = 0f;
            hands.EquipSlot(slot);
            yield return Until(3f, () => (local.data.currentItem != null) == slot.IsSome);
            yield return new WaitForSeconds(0.5f);
        }
        IEnumerator PutAwayAndTakeOut()
        {
            byte slot = hands.currentSelectedSlot.Value;
            yield return Equip(Optionable<byte>.None);
            yield return Equip(Optionable<byte>.Some(slot));
        }
        IEnumerator Drop()
        {
            byte slot = hands.currentSelectedSlot.Value;
            Item inHand = local.data.currentItem;
            ItemInstanceData data = local.player.GetItemSlot(slot).data;
            hands.photonView.RPC("DropItemRpc", RpcTarget.All, 0f, slot, inHand.transform.position, Vector3.zero, inHand.transform.rotation, data, false);
            yield return new WaitForSeconds(0.8f);
            lying = Item.ALL_ITEMS.FirstOrDefault(i => i != null && i.data == data && i.itemState == ItemState.Ground);
        }
        IEnumerator PickUp(Item item)
        {
            hands.lastEquippedSlotTime = 0f;
            item.Interact(local);
            yield return Until(3f, () => local.data.currentItem != null);
            yield return new WaitForSeconds(0.5f);
        }
        IEnumerator PutDownBackpack()
        {
            bag = SpawnInFront(ItemByName("Backpack"), 1.2f).GetComponent<Backpack>();
            yield return new WaitForSeconds(0.5f);
            if (bag.data == null)
            {
                NewData(bag);
            }
        }

        Action calm = CalmForMeasuring();
        Protect(true);
        EmptyHands();
        try
        {
            if (LitFire(local.Center) == null)
            {
                MapHandler.JumpToSegment(Segment.Tropics);
                yield return new WaitForSeconds(6f);
            }
            yield return StandAtFire();
            if (LitFire(local.Center) == null)
            {
                Fail("a lit campfire");
                yield break;
            }

            // ==== charred in the hands (17), then everything a scout does with a thing
            On(17);
            foreach (string kind in new[] { "Bugle", "Airplane Food", "Scorpion", "Energy Drink", "MedicinalRoot", "Mandrake", "Sports Drink", "FortifiedMilk", "Torch", "Candle" })
            {
                NoThorns($"before {kind}");
                yield return SpawnIntoHand(ItemByName(kind));
                yield return StandAtFire();
                Item inHand = local.data.currentItem;
                if (inHand == null)
                {
                    Fail($"{kind} in the hands");
                    continue;
                }
                // Food stays food, burnt; everything else is ruined. (The milk comes last of the food: it makes invincible.)
                bool food = A17_Ruined.IsFood(inHand);
                bool Right(Item item) => food ? BurntFoodLook(item) : RuinedLook(item);
                string Look(Item item) => food ? FoodLookOf(item) : LookOf(item);
                string before = Look(inHand);
                // (A live scorpion is only eaten once cooked.)
                bool worked = inHand.CanUsePrimary() || inHand is MobItem;
                // (A scorpion stays in the hands: put away, it is dropped.)
                bool pocket = inHand.UIData.canPocket;
                Lantern torch = inHand.GetComponent<Lantern>();
                Candle candle = inHand.GetComponent<Candle>();
                Light light = torch != null ? torch.lanternLight : null;
                GloomSafeZone safe = inHand.GetComponent<GloomSafeZone>();
                ParticleSystem flame = torch != null ? torch.fireParticle : candle != null ? candle.fireParticle : null;
                GameObject field = candle != null ? candle.awakeField : null;
                torch?.LightLantern(true);
                candle?.LightCandle(true);
                yield return new WaitForSeconds(0.6f);
                bool burning = flame != null && flame.isEmitting && (light == null || light.gameObject.activeSelf) && (field == null || field.activeSelf);
                Step($"cook {kind}", CookAtFire);
                yield return new WaitForSeconds(0.5f);
                List<string> then = new List<string> { $"charred: {Look(local.data.currentItem)}" };
                bool ruined = Right(local.data.currentItem);
                if (flame != null)
                {
                    bool out1 = !flame.isEmitting && (light == null || !light.gameObject.activeSelf) && (field == null || !field.activeSelf) && (safe == null || !safe.isLit)
                        && !local.data.currentItem.GetData<BoolItemData>(DataEntryKey.FlareActive).Value;
                    Check($"a lit {kind} charred to ruin goes out (17)", burning && out1,
                        $"burning before {burning}; after: flame {flame.isEmitting}, light {(light != null ? light.gameObject.activeSelf.ToString() : "-")}, its field {(field != null ? field.activeSelf.ToString() : "-")}, keeps ghosts away {(safe != null ? safe.isLit.ToString() : "-")}");
                }
                if (pocket)
                {
                    yield return PutAwayAndTakeOut();
                    then.Add($"taken out again: {Look(local.data.currentItem)}");
                    ruined &= Right(local.data.currentItem);
                }
                if (local.data.currentItem == null)
                {
                    Fail($"{kind} charred at a campfire stays ruined (17)", $"no longer in the hands: before: {before}; {string.Join("; ", then)}");
                    continue;
                }
                yield return Drop();
                then.Add($"dropped: {Look(lying)}");
                ruined &= Right(lying);
                if (lying != null)
                {
                    yield return PickUp(lying);
                    then.Add($"picked up: {Look(local.data.currentItem)}");
                    ruined &= Right(local.data.currentItem);
                }
                if (pocket && local.data.currentItem != null)
                {
                    yield return PutDownBackpack();
                    Step($"put {kind} in the backpack", () => bag.Stash(local, 0));
                    yield return Until(2f, () => local.data.currentItem == null);
                    yield return new WaitForSeconds(0.4f);
                    if (bag.GetComponent<BackpackVisuals>().TryGetSpawnedItem(0, out Item inside))
                    {
                        yield return PickUp(inside);
                    }
                    then.Add($"out of a backpack: {Look(local.data.currentItem)}");
                    ruined &= Right(local.data.currentItem);
                    PhotonNetwork.Destroy(bag.gameObject);
                }
                Check($"{kind} charred at a campfire {(food ? "is burnt food, still edible, for poison alone" : "stays ruined")}: {(pocket ? "put away, " : "")}dropped, picked up{(pocket ? ", out of a backpack" : "")} (17)", worked && ruined && then.Count == (pocket ? 5 : 3), $"before: {before}; {string.Join("; ", then)}");
                if (food && local.data.currentItem != null)
                {
                    CharacterAfflictions body = local.refs.afflictions;
                    float wanted = PoisonIn(local.data.currentItem) * A15_StrongerAilments.Factor(Status.Poison);
                    NoThorns($"before eating {kind}");
                    Protect(false);
                    ClearStatuses(body);
                    body.SetStatus(Status.Hunger, 0.4f);
                    body.SetStatus(Status.Curse, 0.4f);
                    local.data.extraStamina = 0f;
                    held = local.data.currentItem;
                    yield return EatHeld();
                    float hunger = 0.4f - body.GetCurrentStatus(Status.Hunger), poison = body.GetCurrentStatus(Status.Poison), stamina = local.data.extraStamina, curse = body.GetCurrentStatus(Status.Curse);
                    bool gone = local.data.currentItem == null;
                    Protect(true);
                    ClearStatuses(body);
                    body.SetStatus(Status.Curse, 0f);
                    Check($"eaten, the charred {kind} fills no hunger and only poisons (17)", gone && Mathf.Abs(hunger) < 0.02f && stamina < 0.006f && wanted > 0.19f && poison > wanted - 0.02f,
                        $"gone {gone}, {hunger * 100f:0.0} hunger, {stamina * 100f:0.0} extra stamina, {poison * 100f:0.0} poison (the game's, as it lands now: {wanted * 100f:0.0}); 40 curse is {curse * 100f:0.0} now");
                }
                EmptyHands();
                yield return new WaitForSeconds(0.3f);
            }

            // ==== as in the game where nothing is charred: cooked as black, it still works
            foreach ((int ascent, bool hotFires, string kind) in new[] { (17, false, "Bugle"), (5, true, "Granola Bar") })
            {
                On(ascent, hotFires);
                yield return SpawnIntoHand(ItemByName(kind));
                yield return StandAtFire();
                for (int i = 0; i < 5; i++)
                {
                    Step($"cook {kind}", CookAtFire);
                    yield return null;
                }
                string cooked = LookOf(local.data.currentItem);
                yield return PutAwayAndTakeOut();
                Item again = local.data.currentItem;
                Check($"{(hotFires ? "below ascent 17" : "with Hot Campfires off")} a thing cooked five times still works, as in the game ({kind}, {ascent})", again != null && BurnedItems.CookedLevel(again) == 5 && again.CanUsePrimary() && PartsOf(again) > 0,
                    $"cooked: {cooked}; taken out again: {LookOf(again)}");
                EmptyHands();
                yield return new WaitForSeconds(0.3f);
            }
            On(17);

            // ==== only burnt (as by the sun): still eaten
            yield return SpawnIntoHand(ItemByName("Granola Bar"));
            local.data.currentItem.photonView.RPC("SetCookedAmountRPC", RpcTarget.All, 3);
            yield return new WaitForSeconds(0.2f);
            yield return PutAwayAndTakeOut();
            Check("a thing only burnt can still be used (17)", local.data.currentItem != null && local.data.currentItem.CanUsePrimary() && PartsOf(local.data.currentItem) > 0, LookOf(local.data.currentItem));
            EmptyHands();
            yield return new WaitForSeconds(0.3f);

            // ==== spared: they turn black in a burning backpack and keep working
            string honor = SingletonAsset<ItemDatabase>.Instance.itemLookup.Values.FirstOrDefault(i => i != null && i.CompareTag("ScoutsHonor"))?.gameObject.name;
            string[] kept = { honor, "Strange Gem", "Amulet_Healing", "AncientIdol", "Flag_Plantable_Checkpoint", "Bugle" };
            Dictionary<string, (bool usable, int parts)> fresh = new Dictionary<string, (bool usable, int parts)>();
            foreach (string kind in kept)
            {
                Item prefab = kind != null ? ItemByName(kind) : null;
                if (prefab == null)
                {
                    Fail("the things spared from ruin are in the item database", $"{kind ?? "Scout's Honor"} is not");
                    yield break;
                }
                yield return SpawnIntoHand(prefab);
                fresh[kind] = (local.data.currentItem != null && local.data.currentItem.CanUsePrimary(), local.data.currentItem != null ? PartsOf(local.data.currentItem) : -1);
                EmptyHands();
                yield return new WaitForSeconds(0.2f);
            }
            yield return StandAtFire();
            yield return PutDownBackpack();
            Pack(bag.data, kept);
            hands.lastEquippedSlotTime = 0f;
            bag.Wear(local);
            yield return Until(4f, () => !local.player.backpackSlot.IsEmpty());
            yield return new WaitForSeconds(0.4f);
            yield return Equip(Optionable<byte>.Some(3));
            yield return StandAtFire();
            ItemInstanceData packed = local.data.currentItem != null ? local.data.currentItem.data : null;
            Step("cook the backpack", CookAtFire);
            yield return new WaitForSeconds(0.5f);
            string inIt = InsideOf(packed);
            yield return Drop();
            Backpack burned = lying as Backpack;
            List<string> spared = new List<string>();
            bool keep = burned != null, bugleRuined = false;
            for (byte slot = 0; slot < kept.Length && burned != null; slot++)
            {
                if (burned.GetComponent<BackpackVisuals>().TryGetSpawnedItem(slot, out Item inside))
                {
                    yield return PickUp(inside);
                }
                Item taken = local.data.currentItem;
                spared.Add($"{LookOf(taken)} (new: usable {fresh[kept[slot]].usable}, {fresh[kept[slot]].parts} parts)");
                if (kept[slot] == "Bugle")
                {
                    bugleRuined = RuinedLook(taken);
                }
                else
                {
                    keep &= taken != null && BurnedItems.CookedLevel(taken) == 5 && taken.CanUsePrimary() == fresh[kept[slot]].usable && PartsOf(taken) == fresh[kept[slot]].parts;
                }
                EmptyHands();
                yield return new WaitForSeconds(0.3f);
            }
            Check("out of a charred backpack the gems, Scout's Honor, the Ancient Idol and the Checkpoint Flag are black but work as new; a Bugle is ruined (17)", keep && bugleRuined, $"in it: {inIt}; taken out: {string.Join("; ", spared)}");
            if (burned != null)
            {
                // The backpack itself still holds things.
                yield return SpawnIntoHand(ItemByName("Granola Bar"));
                Step("put a Granola Bar in the charred backpack", () => burned.Stash(local, 0));
                yield return new WaitForSeconds(0.5f);
                bool holds = InsideOf(burned.data).StartsWith("Granola Bar 0");
                hands.lastEquippedSlotTime = 0f;
                burned.Wear(local);
                yield return Until(4f, () => !local.player.backpackSlot.IsEmpty());
                Check("the charred backpack still holds things and can be worn (17)", holds && !local.player.backpackSlot.IsEmpty() && InsideOf(local.player.backpackSlot.data).StartsWith("Granola Bar 0"),
                    $"holds {holds}; on the back: {(local.player.backpackSlot.IsEmpty() ? "nothing" : InsideOf(local.player.backpackSlot.data))}");
            }
            EmptyHands();
            yield return new WaitForSeconds(0.3f);

            // ==== a coconut charred whole: its halves are burnt food
            foreach (bool charred in new[] { false, true })
            {
                yield return SpawnIntoHand(ItemByName("Item_Coconut"));
                yield return StandAtFire();
                if (charred)
                {
                    Step("cook the coconut", CookAtFire);
                    yield return new WaitForSeconds(0.4f);
                }
                yield return Drop();
                HashSet<Item> there = new HashSet<Item>(Item.ALL_ITEMS.Where(i => i != null));
                Item whole = lying;
                if (whole != null)
                {
                    whole.rig.position += Vector3.up * 1.5f;
                    yield return new WaitForFixedUpdate();
                    whole.rig.linearVelocity = Vector3.down * 25f;
                }
                yield return new WaitForSeconds(1f);
                List<Item> halves = Item.ALL_ITEMS.Where(i => i != null && !there.Contains(i) && i.gameObject.name.IndexOf("Coconut", StringComparison.OrdinalIgnoreCase) >= 0).ToList();
                Check(charred ? "the halves of a coconut charred whole are burnt food (17)" : "(the halves of a fresh coconut are food)",
                    halves.Count > 0 && halves.All(h => charred ? BurntFoodLook(h) : h.CanUsePrimary() && HungerIn(h) > 0f), $"{halves.Count}: {string.Join("; ", halves.Select(FoodLookOf))}{(whole != null ? " (the coconut did not break)" : "")}");
                foreach (Item half in halves)
                {
                    PhotonNetwork.Destroy(half.gameObject);
                }
                EmptyHands();
                yield return new WaitForSeconds(0.3f);
            }

            // ==== worn things, charred in the hands and put on again
            MethodInfo fly = AccessTools.Method(typeof(CharacterMovement), "TryJetpack");
            foreach (string kind in new[] { "Jetpack", "AutoParachute", "Rocketpack" })
            {
                EmptyHands();
                yield return new WaitForSeconds(0.3f);
                Backpack pack = SpawnInFront(ItemByName(kind), 1.2f).GetComponent<Backpack>();
                yield return new WaitForSeconds(0.5f);
                hands.lastEquippedSlotTime = 0f;
                pack.Wear(local);
                yield return Until(4f, () => !local.player.backpackSlot.IsEmpty());
                yield return new WaitForSeconds(0.8f);
                BackpackSlot worn = local.player.backpackSlot;
                if (worn.IsEmpty())
                {
                    Fail($"wear the {kind}");
                    continue;
                }
                if (kind == "Jetpack")
                {
                    if (!worn.data.TryGetDataEntry(DataEntryKey.Fuel, out FloatItemData fuel))
                    {
                        fuel = worn.data.RegisterNewEntry<FloatItemData>(DataEntryKey.Fuel);
                    }
                    fuel.Value = 60f;
                }
                float Fuel() => worn.data.TryGetDataEntry(DataEntryKey.Fuel, out FloatItemData left) ? left.Value : -1f;
                (bool works, string how) Works()
                {
                    switch (kind)
                    {
                        case "Jetpack":
                        {
                            float had = Fuel();
                            bool flies = (bool)fly.Invoke(local.refs.movement, null);
                            local.refs.backpackHandler.jetpack?.ForceStopJetpack();
                            GUIManager.instance.OpenBackpackWheel(BackpackReference.GetFromEquippedBackpack(local), 4, BackpackSlot.BackpackType.Jetpack);
                            BackpackWheel wheel = GUIManager.instance.backpackWheel;
                            bool offers = wheel.jetpackSlice.gameObject.activeSelf, gauge = wheel.fuelGauge.activeSelf;
                            GUIManager.instance.CloseBackpackWheel();
                            return (flies && offers && gauge && Fuel() < had, $"flies {flies}, takes fuel {offers}, shows its fuel {gauge}, fuel {had:0.00} -> {Fuel():0.00}");
                        }
                        case "AutoParachute":
                        {
                            bool ready = AutoParachute.Ready(local);
                            local.data.hasParachute = false;
                            local.data.UpdateHasParachute();
                            return (ready && local.data.hasParachute, $"opens {ready}, the game sees a parachute {local.data.hasParachute}, charges {AutoParachute.ChargesLeft(worn.data)}");
                        }
                        default:
                        {
                            RocketFuse fuse = local.GetComponentsInChildren<RocketFuse>(true).FirstOrDefault(f => f.rocketPackOnBack != null);
                            return (fuse != null && fuse.IsInteractible(local) && fuse.IsConstantlyInteractable(local),
                                fuse != null ? $"its fuse can be lit {fuse.IsInteractible(local)} {fuse.IsConstantlyInteractable(local)}" : "no fuse on the back");
                        }
                    }
                }
                (bool works, string how) clean = Works();
                yield return Equip(Optionable<byte>.Some(3));
                yield return StandAtFire();
                Step($"cook the {kind}", CookAtFire);
                yield return new WaitForSeconds(0.4f);
                int level = BurnedItems.CookedLevel(worn.data);
                yield return Equip(Optionable<byte>.None);
                yield return new WaitForSeconds(0.4f);
                (bool works, string how) ruinedWorn = Works();
                bool nothing = kind == "Jetpack" ? ruinedWorn.how.StartsWith("flies False, takes fuel False, shows its fuel False") : kind == "AutoParachute" ? ruinedWorn.how.StartsWith("opens False, the game sees a parachute False") : ruinedWorn.how.EndsWith("False False");
                Check($"a charred {kind} no longer works on the back (17)", clean.works && level == 5 && !worn.IsEmpty() && !ruinedWorn.works && nothing, $"new: {clean.how}; cooked {level}: {ruinedWorn.how}");
                if (kind == "Rocketpack")
                {
                    hands.photonView.RPC("DropItemFromSlotRPC", RpcTarget.All, (byte)Player.BACKPACKSLOTINDEX, local.Center + local.data.lookDirection_Flat.normalized * 1.2f + Vector3.up * 0.2f);
                    yield return new WaitForSeconds(1f);
                    Backpack down = Item.ALL_ITEMS.OfType<Backpack>().FirstOrDefault(b => b != null && b.itemState == ItemState.Ground && b.gameObject.name.StartsWith("Rocketpack"));
                    RocketFuse fuse = down != null ? down.GetComponentInChildren<RocketFuse>(true) : null;
                    Check("nor lying on the ground (Rocketpack)", down != null && (fuse == null || !fuse.IsInteractible(local)), down != null ? $"{LookOf(down)}, its fuse can be lit {(fuse != null ? fuse.IsInteractible(local).ToString() : "-")}" : "not found");
                    if (down != null)
                    {
                        PhotonNetwork.Destroy(down.gameObject);
                    }
                }
            }
        }
        finally
        {
            On(climbed, charring);
            calm();
            Protect(true);
            EmptyHands();
        }
    }

    /// <summary>
    /// Every item of the game as a copy with a charred thing's data, made the way the game makes one (ascent 17): on the ground
    /// and in the hands. Lists what still can be used, and every error a charred copy brings that a new one does not.
    /// </summary>
    private IEnumerator CharredEverything()
    {
        Character local = Local;
        CharacterItems hands = local.refs.items;
        int climbed = Ascents._currentAscent;
        bool charring = UltimateAscent.Plugin.HotCampfires.Value;
        List<string> errors = new List<string>();
        void Note(string message, string stack, LogType type)
        {
            if (type == LogType.Error || type == LogType.Exception)
            {
                errors.Add($"{message.Split('\n')[0]} @ {stack.Split('\n').FirstOrDefault(l => l.Trim().Length > 0)}");
            }
        }
        Action calm = CalmForMeasuring();
        Protect(true);
        Application.logMessageReceived += Note;
        try
        {
            Ascents._currentAscent = 17;
            UltimateAscent.Plugin.HotCampfires.Value = true;
            HostOptions.Invalidate();
            hands.lastEquippedSlotTime = 0f;
            hands.EquipSlot(Optionable<byte>.None);
            for (byte slot = 0; slot < local.player.itemSlots.Length; slot++)
            {
                local.player.EmptySlot(Optionable<byte>.Some(slot));
            }
            yield return new WaitForSeconds(0.5f);
            // (What blows up when it is charred is not there afterwards; a Lantern only with fuel, it is tried without.)
            bool BlowsUp(Item prefab) => prefab.TryGetComponent(out ItemCooking cooking) && cooking.additionalCookingBehaviors != null
                && cooking.additionalCookingBehaviors.Any(b => (b is CookingBehavior_Explode bang && !bang.dontRunIfOutOfFuel) || b is CookingBehavior_ReplaceItem);
            List<Item> all = SingletonAsset<ItemDatabase>.Instance.itemLookup.Values.Where(i => i != null).OrderBy(i => i.gameObject.name).ToList();
            List<Item> kinds = all.Where(i => !BlowsUp(i)).ToList();
            Info("not tried as charred copies, as charring blows them up or turns them into something else", string.Join(", ", all.Where(BlowsUp).Select(i => i.gameObject.name)));
            List<string> usable = new List<string>(), parts = new List<string>(), complained = new List<string>(), alsoNew = new List<string>(), notHeld = new List<string>();
            HashSet<string> works = new HashSet<string>();
            List<string> oddFood = new List<string>();
            int ground = 0, inHands = 0, ruinedCount = 0, foodLying = 0, foods = 0;

            // On the ground, eight at a time around the scout; the data comes twice, as when two clients send it.
            for (int from = 0; from < kinds.Count; from += 8)
            {
                List<(Item prefab, GameObject made, bool worked)> batch = new List<(Item, GameObject, bool)>();
                errors.Clear();
                for (int k = 0; k < 8 && from + k < kinds.Count; k++)
                {
                    Item prefab = kinds[from + k];
                    GameObject made = null;
                    bool worked = false;
                    try
                    {
                        made = PhotonNetwork.InstantiateItemRoom(prefab.gameObject.name, local.Center + Quaternion.Euler(0f, k * 45f, 0f) * Vector3.forward * 5f + Vector3.up * 1.5f, Quaternion.identity);
                        Item item = made.GetComponent<Item>();
                        worked = item.CanUsePrimary();
                        item.GetData<IntItemData>(DataEntryKey.CookedAmount).Value = 5;
                        if (item.GetComponent<Lantern>() != null)
                        {
                            item.GetData<FloatItemData>(DataEntryKey.Fuel).Value = 0f;
                        }
                        item.photonView.RPC("SetItemInstanceDataRPC", RpcTarget.All, item.data);
                    }
                    catch (Exception e)
                    {
                        complained.Add($"{prefab.gameObject.name} (made): {e.GetType().Name} {e.Message}");
                    }
                    batch.Add((prefab, made, worked));
                }
                yield return new WaitForSeconds(0.35f);
                foreach ((Item prefab, GameObject made, bool worked) in batch)
                {
                    Item item = made != null ? made.GetComponent<Item>() : null;
                    if (item == null)
                    {
                        continue;
                    }
                    ground++;
                    if (A17_Ruined.IsFood(prefab))
                    {
                        foodLying++;
                    }
                    else if (PartsOf(item) > 0)
                    {
                        parts.Add($"{prefab.gameObject.name} {PartsOf(item)}");
                    }
                    else
                    {
                        ruinedCount++;
                    }
                    try
                    {
                        item.photonView.RPC("SetItemInstanceDataRPC", RpcTarget.All, item.data);
                    }
                    catch (Exception e)
                    {
                        complained.Add($"{prefab.gameObject.name} (its data again): {e.GetType().Name} {e.Message}");
                    }
                }
                yield return new WaitForSeconds(0.25f);
                foreach ((Item _, GameObject made, bool _) in batch.Where(b => b.made != null))
                {
                    PhotonNetwork.Destroy(made);
                }
                yield return null;
                if (errors.Count > 0)
                {
                    // (The same ones new: what they complain about too is not the charring's.)
                    List<string> charredOnes = errors.Distinct().ToList();
                    errors.Clear();
                    List<GameObject> news = batch.Select(b => PhotonNetwork.InstantiateItemRoom(b.prefab.gameObject.name, local.Center + Vector3.up * 1.5f + Vector3.forward * 5f, Quaternion.identity)).ToList();
                    foreach (GameObject made in news)
                    {
                        Item item = made.GetComponent<Item>();
                        item.GetData<IntItemData>(DataEntryKey.CookedAmount);
                        item.photonView.RPC("SetItemInstanceDataRPC", RpcTarget.All, item.data);
                    }
                    yield return new WaitForSeconds(0.4f);
                    news.ForEach(PhotonNetwork.Destroy);
                    yield return null;
                    List<string> own = charredOnes.Where(e => !errors.Contains(e)).ToList();
                    if (own.Count > 0)
                    {
                        complained.Add($"on the ground, among {string.Join(", ", batch.Select(b => b.prefab.gameObject.name))}: {string.Join(" | ", own.Take(4))}");
                    }
                }
            }
            Info("charred copies of every item on the ground", $"{ground} of {kinds.Count}, {foodLying} are food, {ruinedCount} lost all their parts; still with parts: {string.Join(", ", parts)}");

            // In the hands: out of a pocket, as a scout takes one out.
            foreach (Item prefab in kinds.Where(i => !(i is Backpack)))
            {
                IEnumerator Take(int level)
                {
                    errors.Clear();
                    ItemInstanceData data = new ItemInstanceData(Guid.NewGuid());
                    ItemInstanceDataHandler.AddInstanceData(data);
                    data.RegisterNewEntry<IntItemData>(DataEntryKey.CookedAmount).Value = level;
                    if (prefab.GetComponent<Lantern>() != null)
                    {
                        data.RegisterNewEntry<FloatItemData>(DataEntryKey.Fuel).Value = 0f;
                    }
                    local.player.itemSlots[0].SetItem(prefab, data);
                    hands.lastEquippedSlotTime = 0f;
                    hands.EquipSlot(Optionable<byte>.Some(0));
                    for (float until = Time.time + 1.5f; Time.time < until && !(local.data.currentItem != null && local.data.currentItem.itemID == prefab.itemID);)
                    {
                        yield return null;
                    }
                    yield return new WaitForSeconds(0.2f);
                }
                yield return Take(5);
                Item inHand = local.data.currentItem;
                if (inHand == null || inHand.itemID != prefab.itemID)
                {
                    notHeld.Add(prefab.gameObject.name);
                }
                else
                {
                    inHands++;
                    if (A17_Ruined.IsFood(prefab))
                    {
                        foods++;
                        if (!BurntFoodLook(inHand))
                        {
                            oddFood.Add($"{prefab.gameObject.name}: {FoodLookOf(inHand)}");
                        }
                    }
                    else if (inHand.CanUsePrimary())
                    {
                        usable.Add($"{prefab.gameObject.name} ({PartsOf(inHand)} parts)");
                    }
                }
                if (errors.Count > 0)
                {
                    List<string> seen = errors.Distinct().Take(3).ToList();
                    hands.lastEquippedSlotTime = 0f;
                    hands.EquipSlot(Optionable<byte>.None);
                    yield return new WaitForSeconds(0.3f);
                    yield return Take(0);
                    (errors.Count > 0 ? alsoNew : complained).Add($"{prefab.gameObject.name} in the hands: {string.Join(" | ", seen)}");
                }
                hands.lastEquippedSlotTime = 0f;
                hands.EquipSlot(Optionable<byte>.None);
                local.player.EmptySlot(Optionable<byte>.Some((byte)0));
                yield return new WaitForSeconds(0.2f);
            }
            Info("charred food in the hands that is not the game's burnt food (edible, no hunger, no extra stamina, 20 poison)", $"{oddFood.Count} of {foods}: {string.Join("; ", oddFood)}");
            Info("other charred things in the hands that still can be used", $"{usable.Count} of {inHands}: {string.Join(", ", usable)}");
            Info("not taken in the hands", notHeld.Count > 0 ? string.Join(", ", notHeld) : "none");
            Info("things that complain in the hands new as well", alsoNew.Count > 0 ? string.Join("; ", alsoNew) : "none");
            Check("no charred copy of any item brings an error a new one does not (17)", complained.Count == 0, string.Join("; ", complained));
        }
        finally
        {
            Application.logMessageReceived -= Note;
            Ascents._currentAscent = climbed;
            UltimateAscent.Plugin.HotCampfires.Value = charring;
            HostOptions.Invalidate();
            calm();
            Protect(true);
        }
    }
}
