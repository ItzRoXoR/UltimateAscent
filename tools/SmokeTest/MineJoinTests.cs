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

namespace UltimateAscent.SmokeTest;

/// <summary>Mines and bombs that went off before a player joined are gone on that player's map too (see <see cref="SpentTriggers"/>; minejoin, only when asked).</summary>
internal sealed partial class Runner
{
    private const string SpentAsk = "spenttriggersask", SpentTold = "spenttriggers";

    /// <summary>What this game asks for and tells of what has gone off, and to which player.</summary>
    [HarmonyPatch(typeof(Net), nameof(Net.SendTo))]
    private static class SpentMessages
    {
        internal static readonly List<(int to, string kind, object[] args)> Sent = new List<(int, string, object[])>();

        private static void Prefix(Photon.Realtime.Player player, string kind, object[] args)
        {
            if (kind.StartsWith(SpentTold))
            {
                Sent.Add((player?.ActorNumber ?? -1, kind, args));
            }
        }

        internal static string Told => string.Join(", ", Sent.Select(s => $"'{s.kind}' to player {s.to}").DefaultIfEmpty("nothing"));
    }

    /// <summary>The room's host as Photon tells it in a real room (offline it always names this game's player).</summary>
    [HarmonyPatch(typeof(PhotonNetwork), nameof(PhotonNetwork.MasterClient), MethodType.Getter)]
    private static class HostNamed
    {
        private static void Postfix(ref Photon.Realtime.Player __result)
        {
            if (OtherHost.Leads)
            {
                __result = PhotonNetwork.CurrentRoom.GetPlayer(PhotonNetwork.CurrentRoom.MasterClientId);
            }
        }
    }

    private static TriggerEvent[] AllMines() => FindObjectsByType<TriggerEvent>(FindObjectsInactive.Include, FindObjectsSortMode.None).Where(m => MineKind(m) != null && m.gameObject.scene.IsValid() && m.GetComponentInParent<TriggerRelay>(true) != null).ToArray();

    /// <summary>The mushroom as on a map just loaded: whole, never touched.</summary>
    private static void MakeWhole(TriggerEvent mine)
    {
        mine.hasActivated = mine.hasTriggered = false;
        if (mine.TryGetComponent(out EventOnItemCollision hit))
        {
            hit.triggered = false;
        }
        mine.gameObject.SetActive(true);
    }

    /// <summary>
    /// The Roots or the Tropics (any ascent), one game in both parts. As the host the scout sets some off, in caves and in
    /// the open; a player who joined asks for them, and what they are told is kept. Then this game's map is made as a
    /// joiner's (they stand whole again), another player is the host, and the game's own way in puts the scouts' part of
    /// the map up: first without the fix (the scout stands on them and nothing happens), then with it. The host leaves
    /// before answering, the next one answers. What bursts later still does so, on a guest's game and on the host's.
    /// </summary>
    private IEnumerator MineJoinCheck()
    {
        Character local = Local;
        Harmony watch = new Harmony("UltimateAscent.SmokeTest.minejoin");
        foreach (Type patch in MineWatch.Patches.Concat(StepQuiet.Patches).Concat(new[] { typeof(SpentMessages), typeof(HostNamed) }))
        {
            watch.CreateClassProcessor(patch).Patch();
        }
        float speedWas = Time.timeScale;
        Vector3 home = local.Center;
        Protect(true);
        try
        {
            MineWatch.Clear();
            SpentMessages.Sent.Clear();
            MineWatch.Listening = StepQuiet.On = true;

            // While their part of the map is still hidden (a joiner's game still loading, or a guest's slower than the host's): does a burst get through?
            TriggerEvent[] all = AllMines();
            if (Map.CurrentPlace == Place.Shore && all.Length > 0)
            {
                (TriggerEvent mine, TriggerRelay relay)[] early = all.Select(m => (m, relay: m.GetComponentInParent<TriggerRelay>(true))).GroupBy(m => m.m.transform.parent == m.relay.transform).Select(g => g.First()).ToArray();
                bool hidden = early.All(e => !e.mine.gameObject.activeInHierarchy);
                OtherHost.Enter();
                foreach ((TriggerEvent mine, TriggerRelay relay) in early)
                {
                    // (By the number the host's game would send for it.)
                    OtherHost.Calls(relay.GetComponent<PhotonView>(), nameof(TriggerRelay.RPCA_Trigger),
                        mine.transform.parent == relay.transform ? mine.transform.GetSiblingIndex() : -1 - Array.IndexOf(relay.GetComponentsInChildren<TriggerEvent>(true), mine));
                }
                yield return null;
                yield return null;
                Check("what bursts while its part of the map is still hidden on a guest's game is gone there too, in the open and in a cave", hidden && early.All(e => e.mine.hasTriggered && !e.mine.gameObject.activeSelf),
                    $"hidden {hidden}, burst {early.Count(e => e.mine.hasTriggered)} of {early.Length}, gone {early.Count(e => !e.mine.gameObject.activeSelf)}");
                OtherHost.Remove();
            }

            if (Map.CurrentPlace != Place.Roots && Map.CurrentPlace != Place.Tropics)
            {
                MapHandler.JumpToSegment(Segment.Tropics);
                yield return new WaitForSeconds(8f);
            }
            Place place = Map.CurrentPlace;
            Segment part = MapHandler.CurrentSegmentNumber;
            all = AllMines().Where(m => m.GetComponentInParent<TriggerRelay>(true).gameObject.activeInHierarchy && (m.hasTriggered || m.gameObject.activeInHierarchy)).ToArray();
            if ((place != Place.Roots && place != Place.Tropics) || all.Length < 20)
            {
                Fail("the Roots or the Tropics with their mushrooms", $"{place}, {all.Length} mushrooms");
                yield break;
            }
            home = local.Center;
            HeldWeather.Hold(true);
            foreach (MushroomZombie zombie in FindObjectsByType<MushroomZombie>(FindObjectsSortMode.None).Where(z => z.photonView != null && z.photonView.IsMine))
            {
                PhotonNetwork.Destroy(zombie.gameObject);
            }
            Time.timeScale = 2f;

            // As the host: some of each kind go off under the scout, in caves and in the open.
            MineFacts[] stepped = all.Where(m => !m.hasTriggered).GroupBy(m => (MineKind(m), cave: CaveMushrooms.NumberOf(m.transform) < 0))
                .SelectMany(g => g.OrderBy(m => (m.transform.position - home).sqrMagnitude).Take(3)).Select(m => LookOver(m, 0.12f)).Where(f => f.look.size.y > 0f).ToArray();
            foreach (MineFacts f in InTurn(stepped, home))
            {
                if (!f.mine.hasTriggered)
                {
                    yield return StepOnto(local, f, 3);
                }
            }
            TriggerEvent[] gone = all.Where(m => m.hasTriggered).ToArray();
            string Kinds(IEnumerable<TriggerEvent> some) => string.Join(", ", some.GroupBy(m => MineKind(m) + (CaveMushrooms.NumberOf(m.transform) < 0 ? " in a cave" : "")).OrderBy(g => g.Key).Select(g => $"{g.Count()} x {g.Key}").DefaultIfEmpty("none"));
            Check("as the host: the ones stepped on went off and are gone", stepped.All(f => f.mine.hasTriggered) && gone.All(m => !m.gameObject.activeSelf), $"{gone.Length} of {all.Length} gone ({Kinds(gone)}), {stepped.Count(f => f.mine.hasTriggered)} of the {stepped.Length} stepped on");

            // The host's game, asked by a player who joined.
            OtherHost.Visit();
            float Timed(Action what)
            {
                System.Diagnostics.Stopwatch clock = System.Diagnostics.Stopwatch.StartNew();
                what();
                return (float)clock.Elapsed.TotalMilliseconds;
            }
            // (Offline no event comes in by itself, so Photon first catches up on all that has changed since the last one.)
            float catchUp = Timed(() => OtherHost.Says(OtherHost.Actor, "nothing the mod knows")), again = Timed(() => OtherHost.Says(OtherHost.Actor, "nothing the mod knows"));
            float listed = Timed(() => SpentTriggers.Spent());
            float took = Timed(() => OtherHost.Says(OtherHost.Actor, SpentAsk));
            Info("how long the host's game takes to answer", $"{took:0.0} ms in all, {listed:0.0} ms of it (the first time) to list what is gone; any event at all: {catchUp:0.0} ms for Photon's first since long, {again:0.0} ms for the next");
            int[] told = SpentMessages.Sent.Where(s => s.kind == SpentTold && s.to == OtherHost.Actor).Select(s => s.args.Length == 1 ? s.args[0] as int[] : null).LastOrDefault();
            HashSet<TriggerEvent> meant = MeantBy(told);
            Check("the host tells a player who joined exactly which have gone off", told != null && told.Length == 2 * gone.Length && meant.SetEquals(gone), $"{SpentMessages.Told}; {(told != null ? told.Length / 2 : 0)} told, {meant.Count(gone.Contains)} of the {gone.Length} among them, in {took:0.0} ms");
            if (told == null)
            {
                yield break;
            }
            SpentMessages.Sent.Clear();
            object[] arrived = ThroughPhoton(new object[] { SpentTold, told }) as object[];
            Check("the message gets through Photon's own packing unchanged", arrived != null && arrived.Length == 2 && Equals(arrived[0], SpentTold) && arrived[1] is int[] back && back.SequenceEqual(told), arrived == null ? "it did not" : string.Join(", ", arrived.Select(a => a?.GetType().Name)));

            // This game's map as a joiner's, without the fix: they stand there, and nothing happens.
            foreach (TriggerEvent m in gone)
            {
                MakeWhole(m);
            }
            SpentTriggers.Reset();
            OtherHost.Enter(withNext: true);
            SpentTriggers.Off = true;
            int lastRevived = Singleton<MapHandler>.Instance.LastRevivedSegment;
            MapHandler.SetSegmentOnSpawn(part, lastRevived);
            yield return null;
            MineWatch.Clear();
            MineFacts[] tried = stepped.Where(f => gone.Contains(f.mine)).GroupBy(f => (f.kind, f.misnumbered)).Select(g => g.First()).ToArray();
            foreach (MineFacts f in InTurn(tried, local.Center))
            {
                f.touched = f.burst = false;
                yield return StepOnto(local, f, 2);
            }
            Check("a joiner without the fix: they stand there whole, the scout steps on them and nothing happens (the bug)", SpentMessages.Sent.Count == 0 && gone.All(m => m.gameObject.activeInHierarchy && !m.hasTriggered) && tried.All(f => f.touched && !f.burst),
                $"{gone.Count(m => m.gameObject.activeInHierarchy)} of {gone.Length} stand; stepped on {tried.Length}, touched {tried.Count(f => f.touched)}, burst {tried.Count(f => f.burst)}; asked {SpentMessages.Told}");

            // With it: the host is asked, leaves without a word, the next host is asked and answers.
            SpentTriggers.Off = false;
            MapHandler.SetSegmentOnSpawn(part, lastRevived);
            bool first = SpentMessages.Sent.Count == 1 && SpentMessages.Sent[0].to == OtherHost.Actor && SpentMessages.Sent[0].kind == SpentAsk && SpentTriggers.Asking;
            OtherHost.Leaves(OtherHost.Next);
            bool second = SpentMessages.Sent.Count == 2 && SpentMessages.Sent[1].to == OtherHost.Next && SpentMessages.Sent[1].kind == SpentAsk && SpentTriggers.Asking;
            Check("a joiner's game asks the host as it puts up their part of the map, and the next host if that one leaves without an answer", first && second, SpentMessages.Told);
            yield return new WaitForSeconds(0.3f);
            MineWatch.Clear();
            int before = SpentTriggers.CaughtUp;
            took = Timed(() => OtherHost.Says(OtherHost.Next, SpentTold, arrived != null ? arrived[1] : told));
            yield return null;
            yield return null;
            TriggerEvent[] rest = all.Except(gone).ToArray();
            Check("a joiner's game then has none of them, and all the others", gone.All(m => !m.gameObject.activeSelf && m.hasTriggered) && rest.All(m => m.gameObject.activeInHierarchy && !m.hasTriggered && !m.hasActivated) && !SpentTriggers.Asking,
                $"{gone.Count(m => !m.gameObject.activeSelf)} of {gone.Length} gone ({SpentTriggers.CaughtUp - before} taken away in {took:0.0} ms), {rest.Count(m => m.gameObject.activeInHierarchy)} of {rest.Length} others stand");
            Check("they go without a burst", MineWatch.Bursts.Count == 0, $"{MineWatch.Bursts.Count} bursts");
            MineWatch.Clear();
            foreach (MineFacts f in tried.Take(2))
            {
                OtherHost.Acts(() => local.photonView.RPC("WarpPlayerRPC", RpcTarget.All, f.look.center + Vector3.up * (f.look.extents.y + 1.25f), false));
                yield return new WaitForSeconds(2f);
            }
            Check("the scout put down where they were meets none of them", !MineWatch.Touches.Any(t => gone.Contains(t.mine)), $"{MineWatch.Touches.Count(t => gone.Contains(t.mine))} touched");

            // What the host's game sets off from now on bursts here too, in caves and in the open.
            TriggerEvent[] later = rest.GroupBy(m => CaveMushrooms.NumberOf(m.transform) < 0).Select(g => g.OrderBy(m => (m.transform.position - local.Center).sqrMagnitude).First()).ToArray();
            foreach (TriggerEvent m in later)
            {
                OtherHost.Calls(m.GetComponentInParent<PhotonView>(), nameof(TriggerRelay.RPCA_Trigger), CaveMushrooms.NumberOf(m.transform));
            }
            yield return null;
            yield return null;
            Check("what bursts later bursts on the joiner's game as well", later.All(m => m.hasTriggered && !m.gameObject.activeSelf), $"{later.Count(m => m.hasTriggered)} of {later.Length} ({Kinds(later)})");

            // Once this game is the host's: it knows of all that is gone (what it was told, too), and what still stands goes off under the scout.
            OtherHost.Remove();
            yield return new WaitForSeconds(0.3f);
            int[] knows = SpentTriggers.Spent();
            TriggerEvent[] lost = all.Where(m => !m.gameObject.activeSelf).ToArray();
            Check("a joiner who becomes the host later can tell the next one of all of them", knows.Length == 2 * lost.Length && lost.Length == gone.Length + later.Length, $"{knows.Length / 2} known, {lost.Length} gone");
            MineFacts[] standing = rest.Where(m => !m.hasTriggered).GroupBy(m => CaveMushrooms.NumberOf(m.transform) < 0).Select(g => LookOver(g.OrderBy(m => (m.transform.position - local.Center).sqrMagnitude).First(), 0.12f)).ToArray();
            foreach (MineFacts f in standing)
            {
                yield return StepOnto(local, f, 3);
            }
            Check("as the host after that, what still stands goes off under the scout", standing.All(f => f.burst), string.Join("; ", standing.Select(f => $"{f.kind}{(f.misnumbered ? " in a cave" : "")}: {f.stepped}")));
        }
        finally
        {
            Time.timeScale = speedWas;
            SpentTriggers.Off = false;
            MineWatch.Listening = StepQuiet.On = false;
            HeldWeather.Hold(false);
            if (OtherHost.Here)
            {
                OtherHost.Remove();
            }
            watch.UnpatchSelf();
            local.photonView.RPC("WarpPlayerRPC", RpcTarget.All, home + Vector3.up * 0.3f, false);
        }
        yield return new WaitForSeconds(1.5f);
    }

    /// <summary>What the numbers of a host's answer mean on this game.</summary>
    private static HashSet<TriggerEvent> MeantBy(int[] told)
    {
        HashSet<TriggerEvent> meant = new HashSet<TriggerEvent>();
        for (int i = 0; told != null && i + 1 < told.Length; i += 2)
        {
            meant.Add(PhotonView.Find(told[i]).GetComponent<TriggerRelay>().GetComponentsInChildren<TriggerEvent>(true)[told[i + 1]]);
        }
        return meant;
    }

    /// <summary>What a message's content is after Photon has packed and unpacked it (null: it cannot).</summary>
    private static object ThroughPhoton(object content)
    {
        ExitGames.Client.Photon.IProtocol protocol = PhotonNetwork.NetworkingClient.LoadBalancingPeer.SerializationProtocolType == ExitGames.Client.Photon.SerializationProtocol.GpBinaryV16
            ? new ExitGames.Client.Photon.Protocol16() : (ExitGames.Client.Photon.IProtocol)new ExitGames.Client.Photon.Protocol18();
        return protocol.Deserialize(protocol.Serialize(content));
    }
}
