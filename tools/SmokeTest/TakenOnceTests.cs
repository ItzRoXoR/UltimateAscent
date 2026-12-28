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
using UnityEngine.InputSystem;
using Zorro.Core;
using Status = CharacterAfflictions.STATUSTYPE;

namespace UltimateAscent.SmokeTest;

/// <summary>
/// Two scouts taking the same thing off the map at the same moment (takenonce). The second player has a scout and slots of
/// their own, made the way Photon makes them on this game when they join. First this game is the host: E at the gem on a
/// statue, and in the same frame the other one's request for it. Then the other one is the host and this game the one who
/// comes too late. Both as the game does it (the fix switched off) and with the fix; at last the Mesa's cactus balls,
/// touched by two. And what the four gems weigh.
/// </summary>
internal sealed partial class Runner
{
    /// <summary>What this game sends to the other player alone, and what it asks of the room's host (the calls' names, in order).</summary>
    private static class SentOut
    {
        internal static readonly List<string> ToThem = new List<string>();
        internal static readonly List<string> ToHost = new List<string>();
        private static Harmony patches;

        private static void ToOne(string __0, Photon.Realtime.Player __1)
        {
            if (__1 != null && !__1.IsLocal)
            {
                ToThem.Add(__0);
            }
        }

        private static void ToMany(string __0, RpcTarget __1)
        {
            if (__1 == RpcTarget.MasterClient)
            {
                ToHost.Add(__0);
            }
        }

        internal static void Listen()
        {
            patches = new Harmony("UltimateAscent.SmokeTest.SentOut");
            patches.Patch(AccessTools.Method(typeof(PhotonView), nameof(PhotonView.RPC), new[] { typeof(string), typeof(Photon.Realtime.Player), typeof(object[]) }), new HarmonyMethod(typeof(SentOut), nameof(ToOne)));
            patches.Patch(AccessTools.Method(typeof(PhotonView), nameof(PhotonView.RPC), new[] { typeof(string), typeof(RpcTarget), typeof(object[]) }), new HarmonyMethod(typeof(SentOut), nameof(ToMany)));
        }

        internal static void Clear()
        {
            ToThem.Clear();
            ToHost.Clear();
        }

        internal static void Stop()
        {
            patches?.UnpatchSelf();
            patches = null;
        }
    }

    private static readonly string[] LightGemNames = { "Amulet_Clone", "Amulet_Healing" }, HeavyGemNames = { "Amulet_InfiniteStamina", "Amulet_SuperJump" };

    /// <summary>What a gem weighs, by the game's own count: on the bar with it in a slot, over the ascents, in custom runs, and as Item Stats shows it.</summary>
    private IEnumerator GemWeightCheck()
    {
        Character local = Local;
        Item[] light = LightGemNames.Select(ItemByName).ToArray(), heavy = HeavyGemNames.Select(ItemByName).ToArray();
        Item[] all = light.Concat(heavy).ToArray();
        if (all.Any(g => g == null))
        {
            Fail("the gems' weights", "a gem is missing from the item database");
            yield break;
        }
        string Steps(IEnumerable<Item> gems) => string.Join(" ", gems.Select(g => (g.CarryWeight * 2.5f).ToString("0.#")));
        int climbed = Ascents._currentAscent;
        bool wasCustom = RunSettings.IsCustomRun;
        int savedWeight = RunSettings.GetValue(RunSettings.SETTINGTYPE.ItemWeight, forceGetCustomValue: true);
        int savedPick = RunSettings.GetValue(CustomRunAscent.Setting, forceGetCustomValue: true);
        List<string> told = new List<string>();
        bool right = true;
        try
        {
            foreach (int ascent in new[] { 0, 2, 3, 8, 9, 14, 15, 18, 25 })
            {
                Ascents._currentAscent = ascent;
                HostOptions.Invalidate();
                int others = ascent >= 3 ? 2 : 1;
                right &= light.All(g => g.CarryWeight == 1) && heavy.All(g => g.CarryWeight == others);
                told.Add($"{ascent}: {Steps(all)}");
            }
            Check("Scout's Generosity and Scout's Tenacity weigh 2.5 on every ascent; the other two gems weigh the game's 2.5, 5 from ascent 3 on", right, "(green, blue, yellow, red) " + string.Join(" | ", told));
            Ascents._currentAscent = climbed;
            HostOptions.Invalidate();
            RunSettings.IsCustomRun = true;
            // (With an ascent picked the run follows that ascent, its item weights too.)
            RunSettings.SetValue(CustomRunAscent.Setting, 0);
            HostOptions.Invalidate();
            told.Clear();
            right = true;
            for (int setting = 0; setting <= 2; setting++)
            {
                RunSettings.SetValue(RunSettings.SETTINGTYPE.ItemWeight, setting);
                right &= light.All(g => g.CarryWeight == Mathf.Min(setting, 1)) && heavy.All(g => g.CarryWeight == setting);
                told.Add($"item weight {setting}: {Steps(all)}");
            }
            RunSettings.SetValue(RunSettings.SETTINGTYPE.ItemWeight, 0);
            RunSettings.SetValue(CustomRunAscent.Setting, CustomRunAscent.ValueOf(climbed));
            HostOptions.Invalidate();
            right &= light.All(g => g.CarryWeight == 1) && heavy.All(g => g.CarryWeight == (climbed >= 3 ? 2 : 1));
            told.Add($"ascent {climbed} picked: {Steps(all)}");
            Check("in a custom run they weigh nothing where items weigh nothing, 2.5 otherwise", right, string.Join(" | ", told));
        }
        finally
        {
            RunSettings.SetValue(RunSettings.SETTINGTYPE.ItemWeight, savedWeight);
            RunSettings.SetValue(CustomRunAscent.Setting, savedPick);
            RunSettings.IsCustomRun = wasCustom;
            Ascents._currentAscent = climbed;
            HostOptions.Invalidate();
        }

        // On the bar, each gem in a slot by itself, and what Item Stats would write (its raw field plus the run's setting).
        Shield(true);
        told.Clear();
        right = true;
        foreach (Item gem in all)
        {
            EmptySlots(local.player);
            Afflictions.UpdateWeight();
            float before = Afflictions.GetCurrentStatus(Status.Weight);
            local.player.AddItem(gem.itemID, null, out _);
            Afflictions.UpdateWeight();
            float adds = (Afflictions.GetCurrentStatus(Status.Weight) - before) * 100f;
            int shown, own = gem.carryWeight;
            Compat.ItemFigures.Begin(gem, weight: true);
            try
            {
                shown = gem.carryWeight + Ascents.itemWeightModifier;
            }
            finally
            {
                Compat.ItemFigures.End();
            }
            float due = light.Contains(gem) ? 2.5f : Ascents.itemWeightModifier > 0 ? 5f : 2.5f;
            right &= Mathf.Abs(adds - due) < 0.01f && Mathf.Abs(shown * 2.5f - due) < 0.01f && gem.carryWeight == own;
            told.Add($"{gem.name} {adds:0.##} on the bar, Item Stats {shown * 2.5f:0.#}");
            yield return null;
        }
        EmptySlots(local.player);
        Afflictions.UpdateWeight();
        Protect(true);
        Check($"with a gem in a slot the weight bar grows by that (ascent {Rules.Level}), and Item Stats shows the same", right, string.Join("; ", told));
    }

    private static void EmptySlots(global::Player who)
    {
        if (who == Local.player)
        {
            Local.refs.items.lastEquippedSlotTime = 0f;
            Local.refs.items.EquipSlot(Optionable<byte>.None);
        }
        foreach (byte slot in new byte[] { 0, 1, 2, 250 })
        {
            who.EmptySlot(Optionable<byte>.Some(slot));
        }
    }

    private static string InSlots(global::Player who) => string.Join(", ", who.itemSlots.Concat(new[] { who.GetItemSlot(250) }).Select(s => s.IsEmpty() ? "-" : s.prefab.gameObject.name));

    /// <summary>Somewhere on the ground round a thing from where the game offers it to the scout (what E would take): the scout stands there.</summary>
    private IEnumerator StandBy(FakeItem thing, Action<Vector3> offered)
    {
        Character local = Local;
        foreach (float far in new[] { 1.3f, 1.6f, 1f, 1.9f })
        {
            for (int k = 0; k < 16; k++)
            {
                Vector3 at = thing.Center() + Quaternion.Euler(0f, k * 22.5f, 0f) * Vector3.forward * far;
                if (!Physics.Raycast(new Vector3(at.x, thing.Center().y + 1f, at.z), Vector3.down, out RaycastHit floor, 4f, HelperFunctions.terrainMapMask) || floor.normal.y < 0.75f
                    || Physics.CheckSphere(floor.point + Vector3.up * 1.1f, 0.4f, HelperFunctions.terrainMapMask))
                {
                    continue;
                }
                Vector3 spot = floor.point + Vector3.up * 1.1f;
                local.photonView.RPC("WarpPlayerRPC", RpcTarget.All, spot, false);
                for (float until = Time.time + 1.2f; Time.time < until;)
                {
                    LookAtPoint(local, thing.Center());
                    yield return null;
                    if (Time.time > until - 0.6f && ReferenceEquals(Interaction.instance.bestInteractable, thing))
                    {
                        offered(spot);
                        yield break;
                    }
                }
            }
        }
    }

    private IEnumerator TakenOnceCheck()
    {
        Character local = Local;
        FakeItemManager manager = FakeItemManager.Instance;
        MapHandler map = Singleton<MapHandler>.Instance;
        Protect(true);
        yield return UntilUp(local);
        yield return GemWeightCheck();

        FakeItem gem = GemStatues()[0].gem;
        if (gem == null)
        {
            Fail("two scouts take the same gem", "no gem in the first part");
            yield break;
        }
        InputSettings.BackgroundBehavior background = InputSystem.settings.backgroundBehavior;
        InputSystem.settings.backgroundBehavior = InputSettings.BackgroundBehavior.IgnoreFocus;
        Vector3 home = local.Center;
        Item gemKind = gem.realItemPrefab;
        Character second = null;
        global::Player theirs = null;
        const string Accepted = nameof(CharacterItems.OnPickupAccepted), Denied = nameof(FakeItemManager.RPC_DenyFakeItemPickup), Request = nameof(FakeItemManager.RPC_RequestFakeItemPickup);
        int Gems(global::Player who) => who.itemSlots.Concat(new[] { who.GetItemSlot(250) }).Count(s => !s.IsEmpty() && s.prefab.itemID == gemKind.itemID);
        int Told(string what) => SentOut.ToThem.Count(n => n == what);
        void Ask() => OtherHost.Asks(manager.photonView, Request, second.photonView, gem.index);
        void Look() => LookAtPoint(local, gem.Center());
        Vector3? spot = null;
        // Before every E: the gem is on its statue, the game offers it, and the scout stands where it does (put back there if they slid off).
        IEnumerator Ready()
        {
            if (gem.pickedUp || !gem.gameObject.activeSelf)
            {
                gem.UnPickUpVisibly();
            }
            for (int tries = 0; tries < 4; tries++)
            {
                for (float until = Time.time + 0.8f; Time.time < until;)
                {
                    Look();
                    yield return null;
                    if (Time.time > until - 0.3f && ReferenceEquals(Interaction.instance.bestInteractable, gem))
                    {
                        SentOut.Clear();
                        yield break;
                    }
                }
                if (OtherHost.Leads)
                {
                    OtherHost.Calls(local.photonView, "WarpPlayerRPC", spot.Value, false);
                }
                else
                {
                    local.photonView.RPC("WarpPlayerRPC", RpcTarget.All, spot.Value, false);
                }
                yield return new WaitForSeconds(0.5f);
            }
            Fail("the game offers the gem on the statue", $"offered: {Interaction.instance.bestInteractableName}; the scout {Vector3.Distance(local.Center, spot.Value):0.0} m from where it did, {Vector3.Distance(local.Center, gem.Center()):0.0} m from the gem");
        }
        // The gem on its statue again, and nobody has one.
        IEnumerator Anew()
        {
            EmptySlots(local.player);
            EmptySlots(theirs);
            yield return new WaitForSeconds(0.4f);
            yield return Ready();
        }
        try
        {
            yield return StandBy(gem, at => spot = at);
            if (spot == null)
            {
                Fail("two scouts take the same gem", $"no place found from which the game offers {gemKind.name} on its statue");
                yield break;
            }
            OtherHost.Visit();
            Vector3 aside = local.Center + Vector3.up * 0.5f - local.data.lookDirection_Flat * 4f;
            second = OtherHost.Brings("Character", aside, 1)?.GetComponent<Character>();
            theirs = OtherHost.Brings("Player", Vector3.zero, 101)?.GetComponent<global::Player>();
            yield return new WaitForSeconds(0.5f);
            if (second == null || theirs == null || second.player != theirs || second.IsLocal || Local != local)
            {
                Fail("a second player with a scout and slots of their own", $"scout {second != null}, slots {theirs != null}, theirs {(second != null ? second.player == theirs : false)}");
                yield break;
            }
            // (Held where they are: nothing comes from their game that would move them, and their body would get in the way.)
            new StandIn { Scout = second }.Put(aside);
            Info("the second player", $"{second.name}, slots: {InSlots(theirs)}; the gem: {gemKind.name} no. {gem.index}, the game says '{Plain(gem.GetInteractionText())} {Plain(gem.GetName())}'");
            SentOut.Listen();

            // This game is the host, as the user's was.
            foreach (bool off in new[] { true, false })
            {
                TakenOnce.Off = off;
                yield return Anew();
                int late = TakenOnce.TooLate, afterFirst = -1;
                void Each()
                {
                    Look();
                    if (afterFirst < 0 && gem.pickedUp)
                    {
                        Ask();
                        afterFirst = Gems(theirs);
                    }
                }
                yield return Tap(Key.E, 0.3f, Each);
                for (int again = 0; again < 5; again++)
                {
                    Ask();
                    yield return new WaitForSeconds(0.1f);
                }
                yield return new WaitForSeconds(0.5f);
                Item inHand = local.data.currentItem;
                bool mine = inHand != null && inHand.itemID == gemKind.itemID && Gems(local.player) == 1;
                bool gone = gem.pickedUp && !gem.gameObject.activeSelf;
                string state = $"the host has {(inHand != null ? inHand.name : "nothing")} in the hand ({InSlots(local.player)}); the other one after the same moment: {afterFirst}, after asking 5 times more: {Gems(theirs)} ({InSlots(theirs)}); "
                    + $"sent to them: accepted {Told(Accepted)}, no {Told(Denied)}; taken off the statue {gone}; came too late {TakenOnce.TooLate - late}";
                Check(off ? "shown: in the game the scout who takes the gem at the same moment as the host gets one in their slots every time they ask, and is told no each time"
                        : "with the fix they get none, however often they ask; the host has the gem in the hand and it is off its statue",
                    off ? mine && afterFirst == 1 && Gems(theirs) == 4 && Told(Accepted) == 0 && Told(Denied) == 6
                        : mine && gone && afterFirst == 0 && Gems(theirs) == 0 && SentOut.ToThem.Count == 0 && TakenOnce.TooLate - late == 6, state);
            }

            // Nobody else takes it: as ever. No room for it, it stays on the statue; with room they get it.
            yield return Anew();
            Item filler = ItemByName("Energy Drink");
            for (int i = 0; i < 4; i++)
            {
                theirs.AddItem(filler.itemID, null, out _);
            }
            string full = InSlots(theirs);
            Ask();
            yield return new WaitForSeconds(0.2f);
            bool stays = !gem.pickedUp && gem.gameObject.activeSelf && Gems(theirs) == 0 && Told(Denied) == 1 && Told(Accepted) == 0;
            theirs.EmptySlot(Optionable<byte>.Some((byte)1));
            Ask();
            yield return new WaitForSeconds(0.2f);
            Check("a scout who asks alone gets it as before: with every slot full the gem stays on the statue, with one free it goes there",
                stays && gem.pickedUp && !gem.gameObject.activeSelf && Gems(theirs) == 1 && Told(Accepted) == 1 && Told(Denied) == 1,
                $"slots full ({full}): stays {stays}; then: {InSlots(theirs)}, sent to them: accepted {Told(Accepted)}, no {Told(Denied)}, off the statue {gem.pickedUp}");

            // The other one is the host now, without the fix; this game comes too late.
            yield return Anew();
            OtherHost.Enter();
            yield return new WaitForSeconds(0.5f);
            foreach (bool off in new[] { true, false })
            {
                TakenOnce.Off = off;
                yield return Ready();
                int kept = TakenOnce.KeptAway;
                int Asked() => SentOut.ToHost.Count(n => n == Request);
                yield return Tap(Key.E, 0.2f, Look);
                bool hidden = !gem.gameObject.activeSelf && !gem.pickedUp;
                int first = Asked();
                OtherHost.Calls(manager.photonView, nameof(FakeItemManager.RPC_FakeItemPickupSuccess), gem.index);
                OtherHost.Calls(manager.photonView, Denied, gem.index);
                yield return new WaitForSeconds(0.4f);
                bool back = gem.gameObject.activeSelf;
                yield return Tap(Key.E, 0.2f, Look);
                int then = Asked() - first;
                Check(off ? "shown: with the game's own host the gem is back on the statue for the one who came too late, to be taken again"
                        : "with the fix it stays gone for them, also when the host plays without it",
                    hidden && first == 1 && (off ? back && then == 1 : !back && then == 0 && TakenOnce.KeptAway - kept == 1),
                    $"E: hidden {hidden}, asked {first}; another got it and the host said no: on the statue {back}, E again asked {then} times; noes held back {TakenOnce.KeptAway - kept}");
            }
            yield return Ready();
            yield return Tap(Key.E, 0.2f, Look);
            bool reached = !gem.gameObject.activeSelf && SentOut.ToHost.Count(n => n == Request) == 1;
            OtherHost.Calls(manager.photonView, Denied, gem.index);
            yield return new WaitForSeconds(0.4f);
            Check("a host's no for a gem nobody has taken puts it back on the statue, as in the game", reached && gem.gameObject.activeSelf && !gem.pickedUp, $"reached for {reached}, back {gem.gameObject.activeSelf}");
            OtherHost.Lead(PhotonNetwork.LocalPlayer.ActorNumber);
            yield return new WaitForSeconds(0.5f);

            // The Mesa's cactus balls: they stick to whoever touches them.
            int mesa = Array.FindIndex(map.segments, s => s.biome == Biome.BiomeType.Mesa);
            if (mesa < 0)
            {
                Info("two scouts touching the same cactus ball: skipped", "no Mesa on this map");
                yield break;
            }
            EmptySlots(local.player);
            EmptySlots(theirs);
            MapHandler.JumpToSegment((Segment)mesa);
            yield return new WaitForSeconds(8f);
            FakeItemSticky[] balls = UnityEngine.Object.FindObjectsByType<FakeItemSticky>(FindObjectsSortMode.None).Where(b => b.isActiveAndEnabled && !b.pickedUp && b.realItemPrefab != null)
                .OrderBy(b => Vector3.Distance(b.transform.position, local.Center)).Take(2).ToArray();
            if (balls.Length < 2)
            {
                Fail("two scouts touching the same cactus ball", $"cactus balls to be seen: {balls.Length}");
                yield break;
            }
            for (int i = 0; i < 2; i++)
            {
                FakeItemSticky ball = balls[i];
                bool off = i == 0;
                TakenOnce.Off = off;
                HashSet<Item> were = new HashSet<Item>(Item.ALL_ITEMS);
                List<Item> Made() => Item.ALL_ITEMS.Where(m => m != null && !were.Contains(m) && m.itemID == ball.realItemPrefab.itemID).ToList();
                const string Stick = nameof(FakeItemManager.RPC_RequestStickFakeItemToPlayer);
                OtherHost.Asks(manager.photonView, Stick, second.photonView.ViewID, ball.index, (int)BodypartType.Torso, Vector3.zero);
                bool taken = ball.pickedUp && !ball.gameObject.activeSelf;
                int made = Made().Count;
                manager.photonView.RPC(Stick, RpcTarget.MasterClient, local.photonView.ViewID, ball.index, (int)BodypartType.Torso, Vector3.zero);
                bool again = ball.gameObject.activeSelf;
                yield return new WaitForSeconds(0.3f);
                Check(off ? "shown: in the game a cactus ball touched by two at once is back in its place for everyone, while it sticks to the first"
                        : "with the fix it is gone from its place, and there is one of it",
                    taken && made == 1 && Made().Count == 1 && again == off, $"{ball.realItemPrefab.name} no. {ball.index}: taken by the first {taken}, made {made}; after the second's touch back in its place {again}, made {Made().Count}");
                foreach (Item each in Made())
                {
                    PhotonNetwork.Destroy(each.gameObject);
                }
            }
        }
        finally
        {
            TakenOnce.Off = false;
            SentOut.Stop();
            OtherHost.Remove();
            EmptySlots(local.player);
            InputSystem.settings.backgroundBehavior = background;
        }
        yield return new WaitForSeconds(0.5f);
        Check("the second player's scout leaves with them", second == null && Character.AllCharacters.Count(c => c != null) == 1 && PhotonNetwork.IsMasterClient, $"scouts here {Character.AllCharacters.Count(c => c != null)}");
    }
}
