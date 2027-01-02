using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using ExitGames.Client.Photon;
using HarmonyLib;
using Photon.Pun;
using UltimateAscent.Core;
using UltimateAscent.Features;
using UltimateAscent.Features.Fixes;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.Controls;
using Zorro.Core;
using Hashtable = ExitGames.Client.Photon.Hashtable;

namespace UltimateAscent.SmokeTest;

/// <summary>
/// A guest's items when the host drops out (hostloss). A second player stands in the room as its host: this game is a guest's
/// then, what it asks of the host goes out and nobody answers (their connection is dead). Then Photon's own event of their
/// leaving comes in and this game is the new host. First what the game does (the fix switched off), then the same with it.
/// </summary>
internal sealed partial class Runner
{
    /// <summary>The other player (and one more, who may take over from them), known to this game only by the events Photon would bring from them.</summary>
    private static class OtherHost
    {
        internal const int Actor = 77, Next = 78;

        /// <summary>Which of them is the host; 0: this game.</summary>
        private static int now;
        private static Harmony patches;

        private static bool ThisGameIsNot(ref bool __result)
        {
            __result = false;
            return now == 0;
        }

        internal static bool Here => PhotonNetwork.CurrentRoom.Players.ContainsKey(Actor) || PhotonNetwork.CurrentRoom.Players.ContainsKey(Next);

        private static void Join(int actor) => PhotonNetwork.CurrentRoom.StorePlayer((Photon.Realtime.Player)Activator.CreateInstance(typeof(Photon.Realtime.Player),
            BindingFlags.Instance | BindingFlags.NonPublic, null, new object[] { "Bing Bong", actor, false, new Hashtable { { "UserID", "the test's other player " + actor }, { BoardingPassUi.VersionKey, UltimateAscent.Plugin.Version } } }, null));

        /// <summary>They are in the room and are made its host (as when a host hands over: both are here).</summary>
        internal static void Enter(bool withNext = false)
        {
            if (patches == null)
            {
                // (Alone and offline this game always takes itself for the host.)
                patches = new Harmony("UltimateAscent.SmokeTest.OtherHost");
                patches.Patch(AccessTools.PropertyGetter(typeof(PhotonNetwork), nameof(PhotonNetwork.IsMasterClient)), new HarmonyMethod(typeof(OtherHost), nameof(ThisGameIsNot)));
            }
            Join(Actor);
            if (withNext)
            {
                Join(Next);
            }
            Lead(Actor);
            Lives();
        }

        /// <summary>They are in the room as one more guest, this game its host.</summary>
        internal static void Visit() => Join(Actor);

        /// <summary>One of them is the host.</summary>
        internal static bool Leads => now != 0;

        /// <summary>A message of the mod's from one of them: as it comes from Photon.</summary>
        internal static void Says(int actor, string kind, params object[] args) => Bring(Net.EventCode, (254, actor), (245, args.Prepend(kind).ToArray()));

        /// <summary>The host's game calls something on every game: as it comes from Photon.</summary>
        internal static void Calls(PhotonView view, string method, params object[] args) => Bring(200, (254, now), (245, Call(view.ViewID, method, args)));

        /// <summary>The other player's game asks something of this one: as it comes from Photon.</summary>
        internal static void Asks(PhotonView view, string method, params object[] args) => Asks(view.ViewID, method, args);

        /// <summary>The same by the number of the thing asked, which may be gone by now.</summary>
        internal static void Asks(int number, string method, params object[] args) => Bring(200, (254, Actor), (245, Call(number, method, args)));

        /// <summary>As Photon sends it: a name in the game's list goes by its place in there, and a call with nothing to say has no entry for that.</summary>
        private static Hashtable Call(int number, string method, object[] args)
        {
            Hashtable call = new Hashtable { { (byte)0, number }, { (byte)2, PhotonNetwork.ServerTimestamp } };
            int place = PhotonNetwork.PhotonServerSettings.RpcList.IndexOf(method);
            if (place >= 0 && place <= byte.MaxValue)
            {
                call.Add((byte)5, (byte)place);
            }
            else
            {
                call.Add((byte)3, method);
            }
            if (args.Length > 0)
            {
                call.Add((byte)4, args);
            }
            return call;
        }

        /// <summary>The other player's own things (their scout, their slots), made on this game as Photon does when they join.</summary>
        internal static GameObject Brings(string prefab, Vector3 at, int number)
        {
            int[] ids = Enumerable.Range(Actor * PhotonNetwork.MAX_VIEW_IDS + number, Resources.Load<GameObject>(prefab).GetComponentsInChildren<PhotonView>(true).Length).ToArray();
            Hashtable thing = new Hashtable { { (byte)0, prefab }, { (byte)1, at }, { (byte)2, Quaternion.identity }, { (byte)6, PhotonNetwork.ServerTimestamp }, { (byte)7, ids[0] } };
            if (ids.Length > 1)
            {
                thing.Add((byte)4, ids);
            }
            Bring(202, (254, Actor), (245, thing));
            PhotonView made = PhotonView.Find(ids[0]);
            return made != null ? made.gameObject : null;
        }

        /// <summary>Anything at all from them: a sign of life (no game knows this event).</summary>
        internal static void Lives() => Bring(199, (254, now));

        /// <summary>The room's host is this player now, both still here (Photon's event of the room's host changing).</summary>
        internal static void Lead(int actor)
        {
            now = actor == PhotonNetwork.LocalPlayer.ActorNumber ? 0 : actor;
            Bring(253, (253, 0), (251, new Hashtable { { (byte)248, actor } }));
        }

        /// <summary>The host leaves, and this one of them (0: this game) is the next.</summary>
        internal static void Leaves(int next = 0)
        {
            int gone = now != 0 ? now : Actor;
            now = next;
            Bring(254, (254, gone), (203, next != 0 ? next : PhotonNetwork.LocalPlayer.ActorNumber));
        }

        /// <summary>A living host's game makes a dropped item: as it comes from Photon.</summary>
        internal static void Makes(string prefab, Vector3 at, ItemInstanceData data)
        {
            int id = (int)AccessTools.Method(typeof(PhotonNetwork), "AllocateViewID", new[] { typeof(int) }).Invoke(null, new object[] { 0 });
            Bring(202, (254, now), (245, new Hashtable { { (byte)0, "0_Items/" + prefab }, { (byte)1, at }, { (byte)6, PhotonNetwork.ServerTimestamp }, { (byte)7, id } }));
            Bring(200, (254, now), (245, new Hashtable
            {
                { (byte)0, id }, { (byte)2, PhotonNetwork.ServerTimestamp }, { (byte)3, nameof(Item.SetItemInstanceDataRPC) }, { (byte)4, new object[] { data } },
            }));
        }

        /// <summary>A living host's game puts something of the room somewhere, held still there if it is an item: as it comes from Photon.</summary>
        internal static void Puts(string prefab, Vector3 at, Quaternion turn, object[] with)
        {
            int id = (int)AccessTools.Method(typeof(PhotonNetwork), "AllocateViewID", new[] { typeof(int) }).Invoke(null, new object[] { 0 });
            Hashtable thing = new Hashtable { { (byte)0, prefab }, { (byte)1, at }, { (byte)2, turn }, { (byte)6, PhotonNetwork.ServerTimestamp }, { (byte)7, id } };
            if (with != null)
            {
                thing.Add((byte)5, with);
            }
            Bring(202, (254, now), (245, thing));
            if (prefab.StartsWith("0_Items/"))
            {
                Bring(200, (254, now), (245, new Hashtable
                {
                    { (byte)0, id }, { (byte)2, PhotonNetwork.ServerTimestamp }, { (byte)3, nameof(Item.SetKinematicRPC) }, { (byte)4, new object[] { true, at, turn } },
                }));
            }
        }

        /// <summary>This game does something as the host's would (Photon lets only the room's host make things of the room).</summary>
        internal static void Acts(Action what)
        {
            FieldInfo host = AccessTools.Field(typeof(Photon.Realtime.RoomInfo), "masterClientId");
            object theirs = host.GetValue(PhotonNetwork.CurrentRoom);
            int was = now;
            now = 0;
            host.SetValue(PhotonNetwork.CurrentRoom, PhotonNetwork.LocalPlayer.ActorNumber);
            try
            {
                what();
            }
            finally
            {
                now = was;
                host.SetValue(PhotonNetwork.CurrentRoom, theirs);
            }
        }

        /// <summary>What this game made for a backpack to show becomes theirs, as a host's is.</summary>
        internal static int Shows(BackpackVisuals visuals)
        {
            MethodInfo creator = AccessTools.PropertySetter(typeof(PhotonView), nameof(PhotonView.CreatorActorNr));
            foreach ((GameObject made, ushort _) in visuals.visualItems.Values)
            {
                PhotonView view = made.GetComponent<PhotonView>();
                creator.Invoke(view, new object[] { Actor });
                view.OwnerActorNr = Actor;
                view.ControllerActorNr = Actor;
            }
            int shown = visuals.visualItems.Count;
            visuals.visualItems.Clear();
            return shown;
        }

        internal static void Remove()
        {
            if (now != 0)
            {
                Lead(PhotonNetwork.LocalPlayer.ActorNumber);
            }
            foreach (int actor in new[] { Next, Actor }.Where(PhotonNetwork.CurrentRoom.Players.ContainsKey))
            {
                Bring(254, (254, actor));
            }
            patches?.UnpatchSelf();
            patches = null;
        }

        private static void Bring(byte code, params (byte key, object value)[] parameters)
        {
            EventData data = new EventData { Code = code };
            foreach ((byte key, object value) in parameters)
            {
                data.Parameters.Add(key, value);
            }
            PhotonNetwork.NetworkingClient.OnEvent(data);
        }
    }

    private static List<Item> WithData(Guid id) => Resources.FindObjectsOfTypeAll<Item>().Where(i => i != null && i.gameObject.scene.IsValid() && i.data != null && i.data.guid == id).ToList();

    private static Item Lying(Guid id) => WithData(id).FirstOrDefault(i => i.gameObject.activeInHierarchy && i.itemState == ItemState.Ground);

    private static string Holds(BackpackData data) => data == null ? "no data" : string.Join(" + ", data.itemSlots.Where(s => !s.IsEmpty()).Select(s => s.prefab.gameObject.name).DefaultIfEmpty("nothing"));

    private static int Shown(BackpackVisuals visuals) => Enumerable.Range(0, 2).Count(i => visuals.TryGetSpawnedItem((byte)i, out Item shown) && shown.gameObject.activeInHierarchy);

    private const string GameWay = "the game's own", OldWay = "as in 1.6.8 below ascent 13", NewWay = "now", PutBackWay = "put back by the next host";

    /// <summary>Drops where the game puts them, in a wall or not (to compare).</summary>
    [HarmonyPatch(typeof(ItemFixes), nameof(ItemFixes.ClearDrop), typeof(Vector3), typeof(Vector3), typeof(Item))]
    private static class RawDrops
    {
        internal static bool On;

        private static bool Prefix(Vector3 spot, ref Vector3 __result)
        {
            __result = spot;
            return !On;
        }
    }

    private IEnumerator HostLossCheck(bool flightsOnly)
    {
        Character local = Local;
        CharacterItems hands = local.refs.items;
        Item packKind = ItemByName("Backpack"), drinkKind = ItemByName("Energy Drink"), barKind = ItemByName("Granola Bar"), pocketKind = ItemByName("Sunscreen"), nutKind = ItemByName("Item_Coconut");
        Item[] insideKinds = { ItemByName("Airplane Food"), ItemByName("Lantern") };
        string packed = string.Join(" + ", insideKinds.Select(i => i.gameObject.name));
        KeyControl dropKey = CharacterInput.action_drop.controls.OfType<KeyControl>().FirstOrDefault();
        if (dropKey == null)
        {
            Fail("the game's drop key");
            yield break;
        }
        Protect(true);
        yield return UntilUp(local);
        Vector3 home = GroundUnder(local.Center);
        GameObject floor = RouteFloor(local.Center, out Vector3 ground);
        if (floor == null)
        {
            Fail("room for the host's leaving (a floor of 24 × 22 m)");
            yield break;
        }
        InputSettings.BackgroundBehavior background = InputSystem.settings.backgroundBehavior;
        InputSystem.settings.backgroundBehavior = InputSettings.BackgroundBehavior.IgnoreFocus;
        StandIn other = new StandIn();
        Harmony rawDrops = new Harmony("UltimateAscent.SmokeTest.rawdrops");
        Guid pack = default, drink = default, bar = default;
        Vector3 drinkAt = default, packAt = default;
        HashSet<Item> were = new HashSet<Item>(Item.ALL_ITEMS);

        bool Pocket(Guid id) => local.player.itemSlots.Concat(new[] { local.player.GetItemSlot(250) }).Any(s => !s.IsEmpty() && s.data != null && s.data.guid == id);
        bool Worn(Guid id) => !local.player.backpackSlot.IsEmpty() && local.player.backpackSlot.data.guid == id;
        BackpackData WornData() => !local.player.backpackSlot.IsEmpty() && local.player.backpackSlot.data.TryGetDataEntry(DataEntryKey.BackpackData, out BackpackData data) ? data : null;
        string Where(Guid id) => Worn(id) ? "worn" : Pocket(id) ? "in a pocket" : WithData(id) is List<Item> all && all.Count > 0
            ? string.Join(", ", all.Select(i => $"{i.itemState}{(i.gameObject.activeInHierarchy ? "" : " hidden")} at {Vector3.Distance(i.transform.position, local.Center):0.0} m")) : "nowhere";
        void Clear()
        {
            hands.EquipSlot(Optionable<byte>.None);
            foreach (byte slot in new byte[] { 0, 1, 2, 3, 250 })
            {
                local.player.EmptySlot(Optionable<byte>.Some(slot));
            }
            foreach (Item item in Resources.FindObjectsOfTypeAll<Item>().Where(i => i != null && i.gameObject.scene.IsValid() && i.itemState == ItemState.Ground && !were.Contains(i)
                && i.photonView != null && Vector3.Distance(i.transform.position, ground) < 40f).ToList())
            {
                PhotonNetwork.Destroy(item.gameObject);
            }
        }
        IEnumerator Until(Func<bool> done, float seconds = 4f)
        {
            for (float until = Time.realtimeSinceStartup + seconds; Time.realtimeSinceStartup < until && !done();)
            {
                yield return null;
            }
        }
        Backpack full = null;
        IEnumerator FullPack(float distance)
        {
            full = SpawnInFront(packKind, distance).GetComponent<Backpack>();
            yield return new WaitForSeconds(0.6f);
            for (byte i = 0; i < insideKinds.Length; i++)
            {
                full.GetData<BackpackData>(DataEntryKey.BackpackData).AddItem(insideKinds[i], null, i);
            }
            full.GetComponent<BackpackVisuals>().RefreshVisuals();
            yield return new WaitForSeconds(0.4f);
        }
        // On the back a Backpack with two things in it, a drink in the hand, a bar lying there.
        IEnumerator Equip()
        {
            Clear();
            local.photonView.RPC("WarpPlayerRPC", RpcTarget.All, ground + Vector3.up * 1.2f, false);
            yield return new WaitForSeconds(1.2f);
            yield return UntilUp(local);
            yield return FullPack(1.3f);
            pack = full.data.guid;
            hands.lastEquippedSlotTime = 0f;
            full.Wear(local);
            yield return Until(() => Worn(pack));
            GameObject lying = SpawnInFront(barKind, 1.6f);
            yield return SpawnIntoHand(drinkKind);
            drink = held.data.guid;
            bar = lying.GetComponent<Item>().data.guid;
        }
        // All a scout has on them dropped at once, standing or lying there: how far from them the Backpack, the drink and the
        // item from the hand lie 2 s later, and how fast each went sideways.
        IEnumerator Flights(int rounds, bool limp, Dictionary<string, List<(float far, float fast)[]>> flights)
        {
            for (int round = 0; round < rounds; round++)
            {
                foreach (string way in flights.Keys.ToList())
                {
                    bool lost = way == PutBackWay;
                    yield return Equip();
                    yield return SpawnIntoHand(pocketKind);
                    Guid[] all = { pack, drink, held.data.guid };
                    if (limp)
                    {
                        local.Fall(6f);
                        yield return new WaitForSeconds(2f);
                    }
                    A13_ButterFingers.KeepClear = way != GameWay && way != OldWay;
                    RawDrops.On = way == GameWay;
                    Vector3 hip = local.GetBodypart(BodypartType.Hip).transform.position;
                    if (lost)
                    {
                        OtherHost.Enter();
                        yield return new WaitForSeconds(0.3f);
                    }
                    hands.DropAllItems(true);
                    if (lost)
                    {
                        yield return new WaitForSeconds(0.4f);
                        OtherHost.Leaves();
                    }
                    Item[] items = new Item[all.Length];
                    float[] fast = new float[all.Length];
                    for (float until = Time.time + 2f; Time.time < until;)
                    {
                        yield return null;
                        for (int i = 0; i < all.Length; i++)
                        {
                            items[i] = items[i] != null ? items[i] : Item.ALL_ITEMS.FirstOrDefault(o => o != null && o.itemState == ItemState.Ground && o.data != null && o.data.guid == all[i]);
                            if (items[i] != null)
                            {
                                Vector3 speed = items[i].rig.linearVelocity;
                                fast[i] = Mathf.Max(fast[i], new Vector2(speed.x, speed.z).magnitude);
                            }
                        }
                    }
                    flights[way].Add(items.Select((o, i) => (o != null ? Vector3.Distance(o.transform.position, hip) : -1f, fast[i])).ToArray());
                    A13_ButterFingers.KeepClear = true;
                    RawDrops.On = false;
                    local.data.fallSeconds = 0f;
                }
            }
        }
        string Flown(List<(float far, float fast)[]> flights) => string.Join(", ", flights.Select(f => string.Join("/", f.Select(i => $"{i.far:0.0}m@{i.fast:0.0}"))));
        // Out of the hand with the game's drop key.
        IEnumerator DropWhatIsHeld(Action<Vector3> from)
        {
            yield return new WaitForSeconds(0.3f);
            from(local.data.currentItem != null ? local.data.currentItem.transform.position : Vector3.zero);
            yield return Tap(dropKey.keyCode);
            yield return new WaitForSeconds(0.4f);
        }
        // The drink dropped, the Backpack taken off and dropped, the bar picked up; nobody there to make or give them.
        string gap = "";
        bool allGone = false;
        IEnumerator WhileTheHostIsGone()
        {
            yield return Equip();
            OtherHost.Enter();
            yield return new WaitForSeconds(0.5f);
            yield return DropWhatIsHeld(at => drinkAt = at);
            hands.lastEquippedSlotTime = 0f;
            hands.EquipSlot(Optionable<byte>.Some(3));
            yield return Until(() => local.data.currentItem is Backpack);
            yield return DropWhatIsHeld(at => packAt = at);
            Lying(bar)?.Interact(local);
            yield return new WaitForSeconds(0.6f);
            allGone = Lying(pack) == null && Lying(drink) == null && Lying(bar) == null && !Worn(pack) && !Pocket(drink) && !Pocket(bar);
            gap = $"meanwhile: Backpack {Where(pack)}, drink {Where(drink)}, bar {Where(bar)}";
        }
        try
        {
            if (flightsOnly)
            {
                rawDrops.CreateClassProcessor(typeof(RawDrops)).Patch();
                foreach (bool limp in new[] { false, true })
                {
                    Dictionary<string, List<(float far, float fast)[]>> flown = new[] { GameWay, OldWay, NewWay, PutBackWay }.ToDictionary(w => w, _ => new List<(float, float)[]>());
                    yield return Flights(5, limp, flown);
                    foreach (string way in flown.Keys)
                    {
                        string name = $"all dropped at once by a scout {(limp ? "lying" : "standing")} there (Backpack/drink/sunscreen), {way}";
                        if (way == NewWay || way == PutBackWay)
                        {
                            Check(name + ": beside them, none shot away", flown[way].All(f => f.All(i => i.far >= 0f && i.far < 2f && i.fast < 4f)), Flown(flown[way]));
                        }
                        else
                        {
                            Info(name, Flown(flown[way]));
                        }
                    }
                }
                yield break;
            }

            // The game's own way.
            HostLossFixes.Off = true;
            yield return WhileTheHostIsGone();
            OtherHost.Leaves();
            yield return new WaitForSeconds(1.5f);
            Check("shown: in the game a guest's items are lost with a host whose connection died (a Backpack taken off, with all in it, a dropped drink, an item picked up)",
                allGone && PhotonNetwork.IsMasterClient && !OtherHost.Here && Lying(pack) == null && !Worn(pack) && Lying(drink) == null && !Pocket(drink) && Lying(bar) == null && !Pocket(bar),
                $"{gap}; after: Backpack {Where(pack)}, drink {Where(drink)}, bar {Where(bar)}");

            // The same with the fix, and luggage opened meanwhile.
            HostLossFixes.Off = false;
            yield return Equip();
            Luggage luggage = Luggage.ALL_LUGGAGE.Where(l => l != null && !(l is RespawnChest) && !l.CompareTag("ClownLuggage") && l.state == Luggage.LuggageState.Closed && l.gameObject.activeInHierarchy)
                .OrderBy(l => Vector3.Distance(l.transform.position, local.Center)).FirstOrDefault();
            List<Item> In(HashSet<Item> before) => Item.ALL_ITEMS.Where(i => i != null && !before.Contains(i) && luggage != null && Vector3.Distance(i.transform.position, luggage.transform.position) < 5f).ToList();
            int putBack = HostLossFixes.PutBack, asked = HostLossFixes.AskedAgain, filled = HostLossFixes.Filled;
            HashSet<Item> beforeOpening = new HashSet<Item>(Item.ALL_ITEMS);
            yield return WhileTheHostIsGone();
            luggage?.Interact_CastFinished(local);
            yield return new WaitForSeconds(0.8f);
            int early = In(beforeOpening).Count;
            OtherHost.Leaves();
            yield return new WaitForSeconds(1.5f);
            Item packBack = Lying(pack), drinkBack = Lying(drink);
            BackpackData packHolds = packBack != null ? packBack.GetData<BackpackData>(DataEntryKey.BackpackData) : null;
            float packOff = packBack != null ? Vector3.Distance(packBack.transform.position, packAt) : -1f, drinkOff = drinkBack != null ? Vector3.Distance(drinkBack.transform.position, drinkAt) : -1f;
            Check("with the fix the new host puts back what was dropped: the Backpack with all in it and the drink, once each, where they were dropped",
                allGone && packBack != null && WithData(pack).Count == 1 && Holds(packHolds) == packed && Shown(packBack.GetComponent<BackpackVisuals>()) == 2 && packOff < 2.5f
                    && drinkBack != null && WithData(drink).Count == 1 && drinkOff < 2.5f && HostLossFixes.PutBack - putBack == 2,
                $"{gap}; after: Backpack {Where(pack)}, {packOff:0.0} m from where it was dropped, holds {Holds(packHolds)}, {(packBack != null ? Shown(packBack.GetComponent<BackpackVisuals>()) : 0)} shown; "
                + $"drink {Where(drink)}, {drinkOff:0.0} m; put back {HostLossFixes.PutBack - putBack}");
            Check("the item picked up meanwhile comes to the pocket", Pocket(bar) && WithData(bar).All(i => i.itemState != ItemState.Ground), $"bar {Where(bar)}, asked again {HostLossFixes.AskedAgain - asked}");
            if (luggage != null)
            {
                List<Item> inside = In(beforeOpening);
                Check("luggage opened meanwhile, empty until then, is filled", luggage.IsOpen && early == 0 && inside.Count > 0 && HostLossFixes.Filled - filled == 1 && !Luggage.ALL_LUGGAGE.Contains(luggage),
                    $"{luggage.name}: {early} items, then {inside.Count} ({string.Join(", ", inside.Select(i => i.gameObject.name.Replace("(Clone)", "")))}); filled {HostLossFixes.Filled - filled}");
            }
            else
            {
                Info("no closed luggage to open while the host is gone");
            }

            // Everything a dying scout drops, and an item they can take no more.
            yield return Equip();
            yield return SpawnIntoHand(pocketKind);
            Guid pocket = held.data.guid;
            OtherHost.Enter();
            yield return new WaitForSeconds(0.5f);
            Lying(bar)?.Interact(local);
            hands.DropAllItems(true);
            yield return new WaitForSeconds(0.6f);
            bool none = Lying(pack) == null && Lying(drink) == null && Lying(pocket) == null && Lying(bar) == null;
            putBack = HostLossFixes.PutBack;
            hands.droppedItems.Clear();
            OtherHost.Leaves();
            for (int i = 0; i < 6; i++)
            {
                local.data.passedOut = true;
                yield return null;
            }
            local.data.passedOut = false;
            yield return new WaitForSeconds(1.2f);
            Check("all a dying scout drops meanwhile is put back too (hand, pocket, Backpack), and a checkpoint flag knows it for theirs",
                none && new[] { pack, drink, pocket }.All(id => Lying(id) != null && WithData(id).Count == 1) && HostLossFixes.PutBack - putBack == 3 && hands.droppedItems.Count(v => v != null) == 3,
                $"Backpack {Where(pack)}, drink {Where(drink)}, sunscreen {Where(pocket)}; put back {HostLossFixes.PutBack - putBack}, {hands.droppedItems.Count(v => v != null)} for the flag");
            Check("an item picked up meanwhile by a scout who has passed out since is seen on the ground again", Lying(bar) != null && !Pocket(bar), $"bar {Where(bar)}");

            // The Backpack of a scout who takes up another.
            yield return Equip();
            yield return MakeStandIn(other, local.Center + Vector3.forward * 2f + Vector3.up * 0.3f);
            other.Scout.data.passedOut = other.Scout.data.fullyPassedOut = true;
            other.Scout.data.lastPassedOut = Time.time;
            OtherHost.Enter();
            yield return new WaitForSeconds(0.5f);
            local.refs.carriying.StartCarry(other.Scout);
            Vector3 torso = other.Scout.GetBodypart(BodypartType.Torso).transform.position;
            yield return new WaitForSeconds(0.5f);
            none = Lying(pack) == null && !Worn(pack);
            OtherHost.Leaves();
            yield return new WaitForSeconds(1f);
            packBack = Lying(pack);
            Check("the Backpack of a scout who took up another meanwhile is put back beside them", none && packBack != null && WithData(pack).Count == 1 && Vector3.Distance(packBack.transform.position, torso) < 2.5f,
                $"Backpack {Where(pack)}{(packBack != null ? $", {Vector3.Distance(packBack.transform.position, torso):0.0} m from the other scout's place" : "")}");
            if (local.data.carriedPlayer != null)
            {
                local.refs.carriying.Drop(local.data.carriedPlayer);
            }
            other.Remove();
            yield return UntilUp(local);

            // What a worn Backpack and one on the ground show was the host's; off, then on.
            foreach (bool on in new[] { false, true })
            {
                HostLossFixes.Off = !on;
                yield return Equip();
                yield return FullPack(1.4f);
                Backpack onGround = full;
                BackpackVisuals lyingShows = onGround.GetComponent<BackpackVisuals>(), wornShows = local.refs.backpackHandler.activeBackpackVisuals;
                yield return Until(() => Shown(wornShows) == 2 && Shown(lyingShows) == 2);
                OtherHost.Enter();
                int theirs = OtherHost.Shows(wornShows) + OtherHost.Shows(lyingShows);
                yield return new WaitForSeconds(0.4f);
                int seen = Shown(wornShows) + Shown(lyingShows);
                OtherHost.Leaves();
                yield return new WaitForSeconds(1.2f);
                int wornAfter = Shown(wornShows), lyingAfter = Shown(lyingShows);
                string state = $"{theirs} made by the host, {seen} seen; after: worn {wornAfter}, on the ground {lyingAfter}; the worn one holds {Holds(WornData())}";
                BackpackWheel wheel = GUIManager.instance.backpackWheel;
                void Choose(byte slot)
                {
                    onGround.Interact(local);
                    wheel.Hover(new BackpackWheelSlice.SliceData { backpackReference = BackpackReference.GetFromBackpackItem(onGround), slotID = slot });
                    wheel.Choose();
                    GUIManager.instance.CloseBackpackWheel();
                }
                if (local.data.currentItem == null || local.data.currentItem.itemID != drinkKind.itemID)
                {
                    hands.lastEquippedSlotTime = 0f;
                    hands.EquipSlot(Optionable<byte>.Some(SlotOf(drinkKind)));
                    yield return Until(() => local.data.currentItem != null && local.data.currentItem.itemID == drinkKind.itemID);
                }
                bool inHand = local.data.currentItem != null && local.data.currentItem.data.guid == drink;
                // With the fix: a slot whose picture has not come yet.
                Item picture = null;
                if (on && lyingShows.spawnedVisualItems.TryGetValue(0, out picture))
                {
                    lyingShows.spawnedVisualItems.Remove(0);
                }
                Choose(0);
                yield return new WaitForSeconds(0.6f);
                bool kept = Pocket(drink) || Lying(drink) != null;
                string holds = Holds(onGround.GetData<BackpackData>(DataEntryKey.BackpackData));
                if (!on)
                {
                    Check("shown: in the game nothing can be taken out of the backpacks once the host is gone, and trying to destroys what is in the hand",
                        theirs == 4 && seen == 4 && wornAfter == 0 && lyingAfter == 0 && inHand && !kept && holds == packed, $"{state}; the drink in the hand {inHand}, after choosing a full slot: {Where(drink)}, the backpack holds {holds}");
                    continue;
                }
                Check("with the fix all is seen in the backpacks again, worn and lying", theirs == 4 && seen == 4 && wornAfter == 2 && lyingAfter == 2, state);
                Check("nothing is stashed into a full slot: what is in the hand stays there", inHand && kept && holds == packed, $"the drink in the hand {inHand}, after choosing a full slot: {Where(drink)}, the backpack holds {holds}");
                if (picture != null)
                {
                    lyingShows.spawnedVisualItems[0] = picture;
                    Guid first = picture.data.guid;
                    Choose(0);
                    yield return new WaitForSeconds(0.8f);
                    holds = Holds(onGround.GetData<BackpackData>(DataEntryKey.BackpackData));
                    Check("and it can be taken out again", Pocket(first) && holds == insideKinds[1].gameObject.name, $"{insideKinds[0].gameObject.name} {Where(first)}, the backpack holds {holds}");
                }
            }

            // A host who is well: what they made is not made again when they leave, nor is anything when they hand over.
            yield return Equip();
            OtherHost.Enter();
            yield return new WaitForSeconds(0.5f);
            ItemInstanceData data = local.data.currentItem.data;
            yield return DropWhatIsHeld(at => drinkAt = at);
            int waiting = HostLossFixes.Waiting;
            OtherHost.Makes(drinkKind.gameObject.name, drinkAt, data);
            int after = HostLossFixes.Waiting;
            yield return new WaitForSeconds(0.3f);
            putBack = HostLossFixes.PutBack;
            asked = HostLossFixes.AskedAgain;
            OtherHost.Leaves();
            yield return new WaitForSeconds(1f);
            int copies = WithData(drink).Count;
            Check("a drop the host did make before they left is not made twice", waiting == 1 && after == 0 && copies == 1 && Lying(drink) != null && HostLossFixes.PutBack == putBack,
                $"waited for {waiting}, once made {after}; after they left {copies} ({Where(drink)}), put back {HostLossFixes.PutBack - putBack}, asked again {HostLossFixes.AskedAgain - asked}");
            yield return Equip();
            OtherHost.Enter();
            yield return new WaitForSeconds(0.5f);
            yield return DropWhatIsHeld(at => drinkAt = at);
            putBack = HostLossFixes.PutBack;
            OtherHost.Lead(PhotonNetwork.LocalPlayer.ActorNumber);
            yield return new WaitForSeconds(0.6f);
            Check("a host who hands over and stays: nothing is made for them", OtherHost.Here && PhotonNetwork.IsMasterClient && HostLossFixes.PutBack == putBack, $"put back {HostLossFixes.PutBack - putBack}");
            OtherHost.Leaves();
            // (A real host would have made that drop; the stand-in did not, and it would count for the next one to leave.)
            HostLossFixes.Reset();
            yield return new WaitForSeconds(0.5f);

            // Another guest takes over first and drops out as well: what they made is not made again, the rest comes from the next one.
            yield return Equip();
            OtherHost.Enter(withNext: true);
            yield return new WaitForSeconds(0.5f);
            data = local.data.currentItem.data;
            yield return DropWhatIsHeld(at => drinkAt = at);
            hands.lastEquippedSlotTime = 0f;
            hands.EquipSlot(Optionable<byte>.Some(3));
            yield return Until(() => local.data.currentItem is Backpack);
            yield return DropWhatIsHeld(at => packAt = at);
            Lying(bar)?.Interact(local);
            yield return new WaitForSeconds(0.6f);
            putBack = HostLossFixes.PutBack;
            asked = HostLossFixes.AskedAgain;
            OtherHost.Leaves(OtherHost.Next);
            yield return new WaitForSeconds(0.6f);
            bool notHere = !PhotonNetwork.IsMasterClient && Lying(pack) == null && Lying(drink) == null && HostLossFixes.PutBack == putBack;
            int askedNext = HostLossFixes.AskedAgain - asked;
            waiting = HostLossFixes.Waiting;
            // (Longer than a drop counts by its time alone.)
            yield return new WaitForSeconds(5.5f);
            OtherHost.Makes(drinkKind.gameObject.name, drinkAt, data);
            after = HostLossFixes.Waiting;
            yield return new WaitForSeconds(0.4f);
            OtherHost.Leaves();
            yield return new WaitForSeconds(1.5f);
            packBack = Lying(pack);
            Check("a guest who is not the next host makes nothing but asks the next one; when they drop out too, what they had not made comes from the one after, all of it once",
                notHere && askedNext >= 1 && waiting == 2 && after == 1 && packBack != null && WithData(pack).Count == 1 && Holds(packBack.GetData<BackpackData>(DataEntryKey.BackpackData)) == packed
                    && WithData(drink).Count == 1 && Lying(drink) != null && Pocket(bar) && HostLossFixes.PutBack - putBack == 1,
                $"with the next one: nothing made here {notHere}, asked them {askedNext} times, waiting for {waiting}, then {after}; with this one: Backpack {Where(pack)}, drink {Where(drink)}, bar {Where(bar)}, put back {HostLossFixes.PutBack - putBack}");

            // Whatever else a guest asks of the host: a plant's food picked, an item into the hands (what is left of one eaten), a clone.
            Clear();
            yield return new WaitForSeconds(0.4f);
            FakeItem fake = UnityEngine.Object.FindObjectsByType<FakeItem>(FindObjectsSortMode.None).Where(f => f != null && f.isActiveAndEnabled && !f.pickedUp && f.realItemPrefab != null
                    && !f.realItemPrefab.itemTags.HasFlag(Item.ItemTags.Mystical) && f.realItemPrefab.UIData.canPocket)
                .OrderBy(f => Vector3.Distance(f.transform.position, local.Center)).FirstOrDefault();
            Item toClone = SpawnInFront(drinkKind, 2f).GetComponent<Item>();
            yield return new WaitForSeconds(0.5f);
            HashSet<Item> beforeAsking = new HashSet<Item>(Item.ALL_ITEMS);
            int Carried(Item kind) => local.player.itemSlots.Concat(new[] { local.player.GetItemSlot(250) }).Count(s => !s.IsEmpty() && s.prefab.itemID == kind.itemID);
            int Clones() => Item.ALL_ITEMS.Count(i => i != null && !beforeAsking.Contains(i) && i.itemID == drinkKind.itemID && i.itemState == ItemState.Ground);
            OtherHost.Enter();
            yield return new WaitForSeconds(0.5f);
            fake?.Interact(local);
            GameUtils.instance.InstantiateAndGrab(pocketKind, local);
            toClone.photonView.RPC(nameof(Item.RPC_Clone), RpcTarget.MasterClient);
            yield return new WaitForSeconds(0.6f);
            string kind = fake != null ? fake.realItemPrefab.gameObject.name : "no plant";
            string Asked() => $"{kind} {(fake != null ? Carried(fake.realItemPrefab) : 0)}, sunscreen {Carried(pocketKind)}, clones {Clones()}";
            none = (fake == null || (Carried(fake.realItemPrefab) == 0 && !fake.gameObject.activeSelf)) && Carried(pocketKind) == 0 && Clones() == 0;
            string meanwhile = Asked();
            OtherHost.Leaves();
            yield return new WaitForSeconds(1.5f);
            Check("what else was asked of the host meanwhile the new one gives, once each: food picked off a plant, an item into the hands, a clone",
                none && (fake == null || (Carried(fake.realItemPrefab) == 1 && fake.pickedUp)) && Carried(pocketKind) == 1 && Clones() == 1, $"meanwhile: {meanwhile}; after: {Asked()}");

            // What cooks into another item: the raw one is taken away here, the cooked one is the host's to make.
            CookingBehavior_ReplaceItem Into(Item i) => i != null && i.TryGetComponent(out ItemCooking c) && c.additionalCookingBehaviors != null
                ? c.additionalCookingBehaviors.OfType<CookingBehavior_ReplaceItem>().FirstOrDefault(b => b.replaceWithItem != null) : null;
            List<Item> cookable = SingletonAsset<ItemDatabase>.Instance.Objects.Where(i => Into(i) != null).ToList();
            Info("what cooks into another item", string.Join(", ", cookable.Select(i => $"{i.name} -> {Into(i).replaceWithItem.name}")));
            Item rawKind = cookable.FirstOrDefault();
            if (rawKind != null)
            {
                int intoId = Into(rawKind).replaceWithItem.itemID;
                foreach (bool off in new[] { true, false })
                {
                    Clear();
                    HostLossFixes.Off = off;
                    yield return SpawnIntoHand(rawKind);
                    HashSet<Item> beforeCooking = new HashSet<Item>(Item.ALL_ITEMS);
                    int CookedOnes() => Item.ALL_ITEMS.Count(i => i != null && !beforeCooking.Contains(i) && i.itemID == intoId);
                    bool inHand = local.data.currentItem != null && local.data.currentItem.itemID == rawKind.itemID;
                    OtherHost.Enter();
                    yield return new WaitForSeconds(0.5f);
                    if (inHand)
                    {
                        local.data.currentItem.cooking.FinishCooking();
                    }
                    yield return new WaitForSeconds(0.6f);
                    int rawLeft = Carried(rawKind), cookedThen = CookedOnes();
                    OtherHost.Leaves();
                    yield return new WaitForSeconds(1.5f);
                    int cookedAfter = CookedOnes();
                    Check(off ? "shown: in the game what is cooked into another item meanwhile is gone" : "with the fix the new host makes what was cooked into another item meanwhile, once",
                        inHand && rawLeft == 0 && cookedThen == 0 && cookedAfter == (off ? 0 : 1),
                        $"{rawKind.name} in the hand {inHand}; cooked while the host was gone: {rawLeft} left, {cookedThen} {Into(rawKind).replaceWithItem.name}; after: {cookedAfter}");
                }
            }

            // A clone and a coconut's halves: whose they are.
            Clear();
            yield return new WaitForSeconds(0.3f);
            List<string> made = new List<string>();
            int rooms = 0, hosts = 0;
            Item fungusKind = SingletonAsset<ItemDatabase>.Instance.Objects.FirstOrDefault(i => i != null && i.TryGetComponent(out CloudFungus f) && f.instantiateOnBreak != null);
            Item lookalikeKind = SingletonAsset<ItemDatabase>.Instance.Objects.FirstOrDefault(i => i != null && i.isSecretlyOtherItemPrefab != null && !i.isSecretlyOtherItemPrefab.UIData.canPocket);
            Info("made as the host's own as well", $"cloud {(fungusKind != null ? fungusKind.name : "none")}, only looks like another item {(lookalikeKind != null ? $"{lookalikeKind.name} -> {lookalikeKind.isSecretlyOtherItemPrefab.name}" : "none")}");
            foreach (bool on in new[] { false, true })
            {
                HostLossFixes.Off = !on;
                HashSet<Item> before = new HashSet<Item>(Item.ALL_ITEMS);
                Item original = SpawnInFront(drinkKind, 2f).GetComponent<Item>();
                Item nut = PhotonNetwork.InstantiateItemRoom(nutKind.gameObject.name, local.Center + Vector3.forward * 4f + Vector3.up * 4f, Quaternion.identity).GetComponent<Item>();
                yield return new WaitForSeconds(0.2f);
                original.photonView.RPC(nameof(Item.RPC_Clone), RpcTarget.MasterClient);
                nut.SetKinematicNetworked(false);
                nut.rig.linearVelocity = Vector3.down * 25f;
                yield return new WaitForSeconds(1.5f);
                List<GameObject> parts = Item.ALL_ITEMS.Where(i => i != null && !before.Contains(i) && i != original && i != nut && i.photonView != null).Select(i => i.gameObject).ToList();
                // A thrown Cloud Fungus's cloud, and what a scout on a wall reaches for that only looks like another item.
                HashSet<PhotonView> views = new HashSet<PhotonView>(FindObjectsByType<PhotonView>(FindObjectsSortMode.None));
                if (fungusKind != null)
                {
                    GameObject fungus = SpawnInFront(fungusKind, 3f);
                    views.Add(fungus.GetComponent<PhotonView>());
                    fungus.GetComponent<CloudFungus>().Break();
                }
                if (lookalikeKind != null)
                {
                    Item lookalike = SpawnInFront(lookalikeKind, 2.5f).GetComponent<Item>();
                    views.Add(lookalike.photonView);
                    bool climbing = local.data.isClimbing;
                    local.data.isClimbing = true;
                    lookalike.RequestPickup(local.photonView);
                    local.data.isClimbing = climbing;
                }
                parts.AddRange(FindObjectsByType<PhotonView>(FindObjectsSortMode.None).Where(v => !views.Contains(v)).Select(v => v.gameObject));
                made.Add($"{(on ? "with the fix" : "the game's")}: " + string.Join(", ", parts.Select(i => $"{i.name.Replace("(Clone)", "")} {(i.GetComponent<PhotonView>().CreatorActorNr == 0 ? "the room's" : "the host's")}")));
                if (on)
                {
                    rooms = parts.Count(i => i.GetComponent<PhotonView>().CreatorActorNr == 0) == parts.Count ? parts.Count : -1;
                }
                else
                {
                    hosts = parts.Count(i => i.GetComponent<PhotonView>().CreatorActorNr != 0) == parts.Count ? parts.Count : -1;
                }
                foreach (GameObject part in parts.Where(p => p != null))
                {
                    PhotonNetwork.Destroy(part);
                }
            }
            int expected = 3 + (fungusKind != null ? 1 : 0) + (lookalikeKind != null ? 1 : 0);
            Check("a cloned item, a coconut's halves, a Cloud Fungus's cloud (and what only looked like another item) no longer go with the host: they are the room's, not the host's",
                rooms == expected && hosts == expected, string.Join("; ", made));
        }
        finally
        {
            HostLossFixes.Off = false;
            A13_ButterFingers.KeepClear = true;
            rawDrops.UnpatchSelf();
            OtherHost.Remove();
            InputSystem.settings.backgroundBehavior = background;
            local.data.passedOut = false;
            if (local.data.carriedPlayer != null)
            {
                local.refs.carriying.Drop(local.data.carriedPlayer);
            }
            other.Remove();
            Clear();
            Destroy(floor);
            local.photonView.RPC("WarpPlayerRPC", RpcTarget.All, home + Vector3.up * 1.2f, false);
        }
        yield return new WaitForSeconds(2f);
    }
}
