using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using ExitGames.Client.Photon;
using HarmonyLib;
using Peak;
using Photon.Pun;
using Photon.Realtime;
using UltimateAscent.Core;
using UnityEngine;

namespace UltimateAscent.Features.Fixes;

/// <summary>
/// Items lost when the host drops out of the game, fixed on every ascent (the user's, 2026-12-22: a scout lost their
/// backpack with everything in it). Only the host's game makes a dropped item, hands out one picked up and shows what is
/// in a backpack. A host whose game crashes or loses its connection stays the host for the seconds Photon takes to give
/// up on it (a frozen game is kept connected by Photon's own thread for up to a minute), while the others play on; then
/// everything it had made goes with it.
/// <list type="bullet">
/// <item>What the others dropped in those seconds (a backpack taken off, all a scout who passed out or died had on them,
/// the backpack of one who took up another) left its slot on every game and was never made. Every game now keeps a drop in
/// mind until the item appears, and the new host makes those that never did, where they were dropped.</item>
/// <item>What they picked up (a backpack put on) stayed hidden on their own game for good: it hides the item and waits for
/// the host's answer. Each game now asks the new host what the old one never answered: items picked up, an item to be put
/// in the hand, an amulet given to a statue, a clone, slots emptied.</item>
/// <item>What is shown in every backpack, worn or lying there, went with the old host. Until the backpack was put on, taken
/// off or stashed into, nothing could be taken out of it, and trying to with something in the hand destroyed what was in
/// the hand (it was stashed into a slot already full). The new host now shows it all again at once, and nothing is stashed
/// into a full slot.</item>
/// <item>Luggage opened in those seconds stayed empty: the new host fills it. What was cooked into another item then (a frog
/// into Frog Legs) was gone: the raw one is taken away by its holder's game, the cooked one made by the host's. The new host
/// makes it.</item>
/// <item>What a thrown thing breaks into (a coconut's halves, a Cloud Fungus's cloud) and a cloned item were the host's own
/// and vanished with it. They are the room's now, as every other item lying around.</item>
/// <item>Which items a checkpoint flag gives a scout back only the old host knew: every game keeps them in mind.</item>
/// </list>
/// </summary>
internal static class HostLossFixes
{
    /// <summary>A drop the host never made counts as lost with it from this long before it was last heard (one that lagged badly before it went).</summary>
    private const float LagSeconds = 5f;

    /// <summary>What luggage holds comes this long after it opens (the game's own wait on the host).</summary>
    private const float FilledAfter = 0.1f;

    /// <summary>A scout this near may be standing or lying where a dropped item is made now: it passes through them until it is clear of them.</summary>
    private const float NearScout = 3f;

    /// <summary>How long a drop or a request is kept in mind.</summary>
    private const float KeepSeconds = 120f;

    /// <summary>Photon's event of a player leaving, sent in their name.</summary>
    private const byte LeaveEvent = 254;

    /// <summary>What a game asks of the host that gives a scout an item, takes one or empties a slot.</summary>
    private static readonly HashSet<string> Asked = new HashSet<string>
    {
        nameof(Item.RequestPickup),
        nameof(FakeItemManager.RPC_RequestFakeItemPickup),
        nameof(global::Player.RPCRemoveItemFromSlot),
        nameof(GameUtils.InstantiateAndGrabRPC),
        nameof(CharacterItems.RPC_SpawnItemInHandMaster),
        nameof(Character.RegainItems),
        nameof(ScoutStatue.RPC_InsertAmulet),
        nameof(Item.RPC_Clone),
    };

    /// <summary>For the tests: off, everything stays the game's way (to compare).</summary>
    internal static bool Off;

    /// <summary>For the tests: dropped and cooked items made by the new host, requests put to it again, luggage it filled.</summary>
    internal static int PutBack;
    internal static int AskedAgain;
    internal static int Filled;

    /// <summary>An item that left a slot, which the host's game is to make in the world.</summary>
    private sealed class Drop
    {
        internal CharacterItems items;
        internal string prefab;
        internal ItemInstanceData data;

        /// <summary>The scout's middle then, and where the item left them.</summary>
        internal Vector3 from;
        internal Vector3 at;
        internal Quaternion turn = Quaternion.identity;
        internal float time;

        /// <summary>Out of the hand: how it moved, and how hard it was thrown where.</summary>
        internal bool fromHand;
        internal Vector3 velocity;
        internal Vector3 look;
        internal float charge;
        internal float force;

        /// <summary>Dropped with everything else: one of those a checkpoint flag gives back.</summary>
        internal bool withAll;

        /// <summary>A host left without making it (and the next one may leave as well).</summary>
        internal bool lost;
    }

    private sealed class Request
    {
        internal PhotonView view;
        internal string method;
        internal object[] args;
        internal float time;
    }

    private static readonly List<Drop> drops = new List<Drop>();
    private static readonly List<Request> requests = new List<Request>();
    private static readonly List<(Luggage luggage, float time)> opened = new List<(Luggage, float)>();

    /// <summary>What was cooked into another item: that one, whether it comes cooked as well, and where.</summary>
    private static readonly List<(int raw, string prefab, bool cook, Vector3 at, float time)> cooked = new List<(int, string, bool, Vector3, float)>();

    /// <summary>When each player's game was last heard from.</summary>
    private static readonly Dictionary<int, float> heard = new Dictionary<int, float>();

    private static int host;
    private static int makeUpAt;
    private static float lastHeard;
    private static float leftAt;

    /// <summary>The old host has just left: what is made up for comes in a moment.</summary>
    internal static bool MakingUp => makeUpAt > 0;

    /// <summary>For the tests: drops whose item has not appeared yet.</summary>
    internal static int Waiting => drops.Count;

    /// <summary>A new scene: nothing of the last one is left to make up for.</summary>
    internal static void Reset()
    {
        drops.Clear();
        requests.Clear();
        opened.Clear();
        cooked.Clear();
    }

    /// <summary>Every Photon event (from <see cref="Runtime"/>): a sign of life of the player who sent it.</summary>
    internal static void Heard(EventData data)
    {
        if (data.Code != LeaveEvent && data.Sender > 0)
        {
            heard[data.Sender] = Time.realtimeSinceStartup;
        }
    }

    /// <summary>Another player is the host now (from <see cref="Runtime"/>); the old one has left unless they are still in the room.</summary>
    internal static void HostChanged()
    {
        Room room = PhotonNetwork.CurrentRoom;
        int old = host;
        host = room != null ? room.MasterClientId : 0;
        if (Off || room == null || old <= 0 || old == host || room.Players.ContainsKey(old))
        {
            return;
        }
        float last = heard.TryGetValue(old, out float at) ? at : float.NegativeInfinity;
        lastHeard = makeUpAt > 0 ? Mathf.Min(lastHeard, last) : last;
        leftAt = Time.realtimeSinceStartup;
        // Photon takes the old host's things off this game right after this: what is made up for comes once they are gone.
        makeUpAt = Time.frameCount + 2;
    }

    internal static void Tick()
    {
        if (makeUpAt > 0)
        {
            if (Time.frameCount >= makeUpAt)
            {
                makeUpAt = 0;
                MakeUp();
            }
            return;
        }
        host = PhotonNetwork.InRoom && PhotonNetwork.CurrentRoom != null ? PhotonNetwork.CurrentRoom.MasterClientId : 0;
        if (host == 0 && heard.Count > 0)
        {
            heard.Clear();
        }
    }

    private static void MakeUp()
    {
        List<string> back = new List<string>();
        int filled = 0;
        // The time to Photon and back, the least an answer takes.
        float trip = PhotonNetwork.GetPing() / 1000f;
        foreach (Drop drop in drops)
        {
            drop.lost |= drop.time >= lastHeard - LagSeconds;
        }
        if (PhotonNetwork.IsMasterClient)
        {
            foreach (Drop drop in drops.Where(d => d.lost).ToList())
            {
                if (Try($"putting back a dropped {drop.prefab}", () => Make(drop)))
                {
                    back.Add(drop.prefab);
                }
            }
            drops.Clear();
            foreach ((int _, string prefab, bool cook, Vector3 at, float _) in cooked.Where(c => c.time > lastHeard - trip).ToList())
            {
                if (Try($"making a cooked {prefab}", () => MakeCooked(prefab, cook, at)))
                {
                    back.Add(prefab);
                }
            }
            Try("showing what is in the backpacks", ShowContents);
            foreach ((Luggage luggage, float time) in opened.Where(o => o.luggage != null && o.time > lastHeard - FilledAfter).ToList())
            {
                filled += Try("filling luggage", () => Fill(luggage)) ? 1 : 0;
            }
        }
        opened.Clear();
        cooked.Clear();
        int asked = AskAgain(trip);
        PutBack += back.Count;
        Filled += filled;
        AskedAgain += asked;
        Plugin.Log.LogInfo($"The host left (last heard {leftAt - lastHeard:0.0} s before): {back.Count} items put back{(back.Count > 0 ? $" ({string.Join(", ", back)})" : "")}, "
            + $"{filled} pieces of luggage filled, the new host asked again {asked} times.");
    }

    private static bool Try(string what, Action action)
    {
        try
        {
            action();
            return true;
        }
        catch (Exception ex)
        {
            Plugin.Log.LogError($"After the host left, {what} failed: {ex}");
            return false;
        }
    }

    /// <summary>The new host makes a dropped item as the old one would have (the game's own steps).</summary>
    private static void Make(Drop drop)
    {
        // Not in or behind a wall, as every drop; short of what was just dropped as well.
        Vector3 at = ItemFixes.ClearDrop(drop.from, drop.at, null);
        GameObject made = PhotonNetwork.InstantiateItemRoom(drop.prefab, at, drop.turn);
        PhotonView view = made.GetComponent<PhotonView>();
        Item item = made.GetComponent<Item>();
        Character dropper = drop.items != null ? drop.items.character : null;
        view.RPC(nameof(Item.SetKinematicRPC), RpcTarget.AllBuffered, false, at, drop.turn);
        if (drop.fromHand)
        {
            if (dropper != null)
            {
                view.RPC(nameof(Item.RPC_SetThrownData), RpcTarget.All, dropper.photonView.ViewID, drop.charge);
            }
            item.rig.linearVelocity = drop.velocity + drop.look * drop.force * 0.5f * item.throwForceMultiplier;
            if (!item.itemTags.HasFlag(Item.ItemTags.ThrowWithoutTorque))
            {
                item.rig.angularVelocity = Vector3.Cross(drop.look, Vector3.up) * drop.force * 0.5f;
            }
        }
        view.RPC(nameof(Item.SetItemInstanceDataRPC), RpcTarget.All, drop.data);
        foreach (Character scout in Character.AllCharacters)
        {
            if (scout != null && Vector3.Distance(scout.Center, at) < NearScout)
            {
                // (Made inside a scout, it would be shot out of them.)
                A13_ButterFingers.PassThrough(scout, view);
            }
        }
        if (drop.withAll && dropper != null)
        {
            drop.items.droppedItems.Add(view);
        }
    }

    private static void MakeCooked(string prefab, bool cook, Vector3 at)
    {
        GameObject made = PhotonNetwork.InstantiateItemRoom(prefab, at, Quaternion.identity);
        if (cook)
        {
            made.GetComponent<Item>().cooking.FinishCooking();
        }
    }

    /// <summary>The new host makes what is seen in every backpack (the old host's went with it), by the game's own ways.</summary>
    private static void ShowContents()
    {
        foreach (Character scout in PlayerHandler.GetAllPlayerCharacters())
        {
            CharacterBackpackHandler handler = scout != null ? scout.refs.backpackHandler : null;
            if (handler != null && scout.player != null)
            {
                ForgetGone(handler.activeBackpackVisuals);
                // As if it were just put on: the game then shows its contents (not while it is in the hands).
                handler.lastShow = false;
            }
        }
        foreach (Backpack backpack in Item.ALL_ITEMS.OfType<Backpack>().ToList())
        {
            if (backpack != null && backpack.TryGetComponent(out BackpackVisuals visuals))
            {
                ForgetGone(visuals);
                visuals.RefreshVisuals();
            }
        }
    }

    private static void ForgetGone(BackpackVisuals visuals)
    {
        foreach (byte slot in visuals.visualItems.Where(shown => shown.Value.Item1 == null).Select(shown => shown.Key).ToList())
        {
            visuals.visualItems.Remove(slot);
        }
    }

    private static void Fill(Luggage luggage)
    {
        Luggage.ALL_LUGGAGE.Remove(luggage);
        bool tracked = luggage.HasSpawnTracking(out SpawnedItemTracker tracker);
        if (tracked && tracker.HasSpawnHistory)
        {
            foreach (PhotonView item in tracker.SpawnAndTrackFromItemHistory())
            {
                luggage.InitializePhysics(item.GetComponent<Item>());
            }
            return;
        }
        List<PhotonView> made = luggage.SpawnItems(luggage.GetSpawnSpots());
        if (tracked)
        {
            tracker.TrackSpawnedItems(made);
        }
    }

    /// <summary>What this game asked of the old host and got no answer to goes to the new one, in the same order.</summary>
    private static int AskAgain(float trip)
    {
        Request[] mine = requests.ToArray();
        requests.Clear();
        // An item just asked of the new host may be on its way into a slot: no slot is emptied then.
        bool taking = mine.Any(r => r.method != nameof(global::Player.RPCRemoveItemFromSlot) && r.time >= leftAt - trip);
        int asked = 0;
        foreach (Request request in mine)
        {
            if (request.view != null)
            {
                Try($"asking the new host for {request.method}", () =>
                {
                    if (Unanswered(request, trip, taking))
                    {
                        request.view.RPC(request.method, RpcTarget.MasterClient, request.args);
                        asked++;
                    }
                });
            }
        }
        return asked;
    }

    /// <summary>Whether the old host never answered this; an item a scout can no longer take is shown again where it lies.</summary>
    private static bool Unanswered(Request request, float trip, bool taking)
    {
        // What was asked later than this may have gone to the new host already.
        bool ofOld = request.time < leftAt - trip;
        // Asked so late that no answer can have come before the old host was last heard.
        bool never = ofOld && request.time > lastHeard - trip;
        switch (request.method)
        {
            case nameof(Item.RequestPickup):
                // Hidden here until the host answers (taken, it is gone; refused, it shows again).
                if (!request.view.TryGetComponent(out Item item) || item.gameObject.activeSelf)
                {
                    return false;
                }
                if (!Able(Character.localCharacter))
                {
                    item.DenyPickupRPC();
                    return false;
                }
                return true;
            case nameof(FakeItemManager.RPC_RequestFakeItemPickup):
                // (Asked of the same host twice it would be given twice.)
                if (!ofOld || !FakeItemManager.Instance.TryGetFakeItem((int)request.args[1], out FakeItem fake) || fake.gameObject.activeSelf || fake.pickedUp)
                {
                    return false;
                }
                if (!Able(Character.localCharacter))
                {
                    fake.UnPickUpVisibly();
                    return false;
                }
                return true;
            case nameof(global::Player.RPCRemoveItemFromSlot):
                ItemSlot slot = request.view.TryGetComponent(out global::Player player) ? player.GetItemSlot((byte)request.args[0]) : null;
                return never && !taking && slot != null && slot.IsEmpty();
            case nameof(GameUtils.InstantiateAndGrabRPC):
                return never && request.args[1] is PhotonView taker && taker != null && Able(taker.GetComponent<Character>());
            default:
                return never;
        }
    }

    internal static bool Able(Character scout) => scout != null && !scout.data.dead && !scout.data.passedOut && !scout.data.fullyPassedOut;

    private static void Keep<T>(List<T> list, T entry, Func<T, float> time)
    {
        float oldest = Time.realtimeSinceStartup - KeepSeconds;
        list.RemoveAll(other => time(other) < oldest);
        list.Add(entry);
    }

    /// <summary>What is about to leave this slot (only on a game that is not the host's: the host makes it at once).</summary>
    private static Drop Leaving(CharacterItems items, ItemSlot slot, Vector3 at)
    {
        if (PhotonNetwork.IsMasterClient || items == null || slot == null || slot.IsEmpty() || slot.data == null)
        {
            return null;
        }
        string prefab = slot.GetPrefabName();
        return string.IsNullOrEmpty(prefab) ? null : new Drop
        {
            items = items,
            prefab = prefab,
            data = slot.data,
            from = items.character.Center,
            at = at,
            time = Time.realtimeSinceStartup,
        };
    }

    /// <summary>It is a drop only if the slot is empty now (another mod may have kept the item in it).</summary>
    private static void Left(Drop drop, ItemSlot slot)
    {
        if (drop != null && slot != null && slot.IsEmpty())
        {
            Keep(drops, drop, d => d.time);
        }
    }

    [HarmonyPatch(typeof(CharacterItems), nameof(CharacterItems.DropItemRpc))]
    private static class DroppedFromHand
    {
        private static void Prefix(CharacterItems __instance, float throwCharge, byte slotID, Vector3 spawnPos, Vector3 velocity, Quaternion rotation, ItemInstanceData itemInstanceData,
            bool cacheToDroppedItems, out Drop __state)
        {
            __state = null;
            Character scout = __instance.character;
            if (PhotonNetwork.IsMasterClient || scout == null || !scout.data.currentItem)
            {
                return;
            }
            __state = Leaving(__instance, scout.player.GetItemSlot(slotID), spawnPos);
            if (__state == null)
            {
                return;
            }
            __state.data = itemInstanceData ?? __state.data;
            __state.turn = rotation;
            __state.fromHand = true;
            __state.velocity = velocity;
            __state.look = HelperFunctions.LookToDirection(scout.data.lookValues, Vector3.forward).normalized;
            __state.charge = throwCharge;
            __state.force = throwCharge > 0f ? __instance.minThrowForce + (__instance.maxThrowForce - __instance.minThrowForce) * throwCharge : 0f;
            __state.withAll = cacheToDroppedItems;
        }

        private static void Postfix(CharacterItems __instance, byte slotID, Drop __state)
        {
            Left(__state, __state != null ? __instance.character.player.GetItemSlot(slotID) : null);
        }
    }

    [HarmonyPatch(typeof(CharacterItems), nameof(CharacterItems.DropItemFromSlotRPC))]
    private static class DroppedFromSlot
    {
        private static void Prefix(CharacterItems __instance, byte slotID, Vector3 spawnPosition, out Drop __state)
        {
            __state = PhotonNetwork.IsMasterClient ? null : Leaving(__instance, __instance.character.player.GetItemSlot(slotID), spawnPosition);
            if (__state != null)
            {
                __state.withAll = true;
            }
        }

        private static void Postfix(CharacterItems __instance, byte slotID, Drop __state)
        {
            Left(__state, __state != null ? __instance.character.player.GetItemSlot(slotID) : null);
        }
    }

    /// <summary>A scout who takes up another drops their backpack.</summary>
    [HarmonyPatch(typeof(CharacterCarrying), nameof(CharacterCarrying.RPCA_StartCarry))]
    private static class DroppedToCarry
    {
        private static void Prefix(Character ___character, PhotonView targetView, out Drop __state)
        {
            Character carried = PhotonNetwork.IsMasterClient || targetView == null ? null : targetView.GetComponent<Character>();
            __state = carried == null ? null : Leaving(___character.refs.items, ___character.player.backpackSlot, carried.GetBodypart(BodypartType.Torso).transform.position);
        }

        private static void Postfix(Character ___character, Drop __state)
        {
            Left(__state, ___character.player.backpackSlot);
        }
    }

    /// <summary>The host made a dropped item: it comes with the data that was in the slot.</summary>
    [HarmonyPatch(typeof(Item), nameof(Item.SetItemInstanceDataRPC))]
    private static class Appeared
    {
        private static void Postfix(Item __instance, ItemInstanceData instanceData)
        {
            if (drops.Count == 0 || instanceData == null || __instance.itemState != ItemState.Ground)
            {
                return;
            }
            int index = drops.FindIndex(d => d.data.guid == instanceData.guid);
            if (index < 0)
            {
                return;
            }
            Drop drop = drops[index];
            drops.RemoveAt(index);
            if (drop.withAll && drop.items != null && !Off && !PhotonNetwork.IsMasterClient)
            {
                drop.items.droppedItems.Add(__instance.photonView);
            }
        }
    }

    /// <summary>What a checkpoint flag gives back starts anew when a scout passes out (the game does this on the host only).</summary>
    [HarmonyPatch(typeof(Character), nameof(Character.RPCA_PassOut))]
    private static class PassedOut
    {
        private static void Postfix(Character __instance)
        {
            if (!PhotonNetwork.IsMasterClient)
            {
                __instance.refs.items.droppedItems.Clear();
            }
        }
    }

    [HarmonyPatch(typeof(PhotonNetwork), "RPC", typeof(PhotonView), typeof(string), typeof(RpcTarget), typeof(bool), typeof(object[]))]
    private static class AskedOfTheHost
    {
        private static void Prefix(PhotonView view, string methodName, RpcTarget target, object[] parameters)
        {
            if (target == RpcTarget.MasterClient && methodName != null && Asked.Contains(methodName) && !PhotonNetwork.IsMasterClient)
            {
                Keep(requests, new Request { view = view, method = methodName, args = parameters, time = Time.realtimeSinceStartup }, r => r.time);
            }
        }
    }

    [HarmonyPatch(typeof(Luggage), nameof(Luggage.OpenLuggageRPC))]
    private static class Opened
    {
        private static void Prefix(Luggage __instance, bool spawnItems, out bool __state)
        {
            __state = spawnItems && !__instance.IsOpen && !PhotonNetwork.IsMasterClient;
        }

        private static void Postfix(Luggage __instance, bool __state)
        {
            if (__state && __instance.IsOpen)
            {
                Keep<(Luggage luggage, float time)>(opened, (__instance, Time.realtimeSinceStartup), o => o.time);
            }
        }
    }

    /// <summary>What cooks into another item: every game knows of it, the raw one's holder takes it away, the host makes the other.</summary>
    [HarmonyPatch(typeof(CookingBehavior_ReplaceItem), nameof(CookingBehavior_ReplaceItem.TriggerBehaviour))]
    private static class CookedIntoAnother
    {
        private static void Prefix(CookingBehavior_ReplaceItem __instance)
        {
            int raw = __instance.itemCooking.photonView.ViewID;
            if (!PhotonNetwork.IsMasterClient && __instance.replaceWithItem != null && cooked.All(c => c.raw != raw))
            {
                Keep<(int raw, string prefab, bool cook, Vector3 at, float time)>(cooked,
                    (raw, __instance.replaceWithItem.gameObject.name, __instance.cookNewItem, __instance.itemCooking.transform.position, Time.realtimeSinceStartup), c => c.time);
            }
        }
    }

    /// <summary>What a thrown thing breaks into, and a cloned item: made as the room's (what the host makes as its own goes with it).</summary>
    [HarmonyPatch]
    private static class LyingAround
    {
        private static IEnumerable<MethodBase> TargetMethods() => new MethodBase[]
        {
            AccessTools.Method(typeof(Breakable), nameof(Breakable.Break)),
            AccessTools.Method(typeof(CloudFungus), nameof(CloudFungus.Break)),
            AccessTools.Method(typeof(Item), nameof(Item.RPC_Clone)),
            // (What only looked like another item, reached for on a wall: the host puts the real one there.)
            AccessTools.Method(typeof(Item), nameof(Item.RequestPickup)),
        };

        private static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions) => instructions.MethodReplacer(
            AccessTools.Method(typeof(PhotonNetwork), nameof(PhotonNetwork.Instantiate), new[] { typeof(string), typeof(Vector3), typeof(Quaternion), typeof(byte), typeof(object[]) }),
            AccessTools.Method(typeof(HostLossFixes), nameof(MakeLying)));
    }

    private static GameObject MakeLying(string prefab, Vector3 at, Quaternion turn, byte group, object[] data)
    {
        return PhotonNetwork.IsMasterClient && !Off ? PhotonNetwork.InstantiateRoomObject(prefab, at, turn, group, data) : PhotonNetwork.Instantiate(prefab, at, turn, group, data);
    }

    /// <summary>
    /// The wheel stashes what is in the hand when the slot chosen shows no item, though there may be one in it (its picture not
    /// made yet, or gone with the host): the full slot stays as it is and what is in the hand would be gone.
    /// </summary>
    [HarmonyPatch(typeof(BackpackWheel), nameof(BackpackWheel.TryStash))]
    private static class NeverIntoAFullSlot
    {
        private static bool Prefix(BackpackWheel __instance, byte backpackSlotID)
        {
            ItemSlot[] slots = __instance.backpack.exists ? __instance.backpack.GetData()?.itemSlots : null;
            return Off || slots == null || (backpackSlotID < slots.Length && slots[backpackSlotID].IsEmpty());
        }
    }
}
