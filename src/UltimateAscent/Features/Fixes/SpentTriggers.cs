using System;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using Photon.Pun;
using UltimateAscent.Core;
using UnityEngine;

namespace UltimateAscent.Features.Fixes;

/// <summary>
/// On every ascent: what went off for good before a player joined has done so on that player's map too (the user's,
/// 2026-12-22): a mine or bomb is gone, a flash plant's orb is out, the rock in the exit of the Mesa's temple stands aside.
/// (On the game's maps nothing else goes off only once.) Each game does this by itself, as it hears of it, and nobody told
/// a joiner's game of the earlier ones: there the mines and flash plants still looked whole, nothing happened when stepped
/// on (only the host's game sets them off, and there they had gone off), and the temple's exit stayed shut for good. Now
/// every game keeps in mind what has gone off, and a joiner's, once it has put up the part of the map the others are in,
/// asks the host what of that part has, and leaves it as it is afterwards, without the burst, the flash or the rock's way.
/// (Of what comes later it hears from the game itself.) Both the host and the joiner need this version.
/// </summary>
internal static class SpentTriggers
{
    private const string AskMessage = "spenttriggersask";
    private const string SpentMessage = "spenttriggers";

    /// <summary>What the rock in the temple's exit does as it opens (its Animator's state).</summary>
    private const string ExitOpens = "TempleDoorOpen";

    /// <summary>What has gone off for good since the scene began, on this game or as the host told it.</summary>
    private static readonly HashSet<TriggerEvent> wentOff = new HashSet<TriggerEvent>();

    /// <summary>This game has asked the host, who has not answered yet.</summary>
    private static bool asking;

    /// <summary>For the tests: the game's way again (to compare), and how many this game was told of.</summary>
    internal static bool Off;
    internal static int CaughtUp;

    internal static bool Asking => asking;

    /// <summary>A new scene: nothing has gone off yet.</summary>
    internal static void Reset()
    {
        wentOff.Clear();
        asking = false;
    }

    internal static void Listen()
    {
        Net.Handle(AskMessage, _ =>
        {
            Photon.Realtime.Player joiner = PhotonNetwork.CurrentRoom?.GetPlayer(Net.Sender);
            if (joiner != null && PhotonNetwork.IsMasterClient)
            {
                Net.SendTo(joiner, SpentMessage, Spent());
            }
        });
        Net.Handle(SpentMessage, args =>
        {
            if (args.Length > 0 && args[0] is int[] spent)
            {
                asking = false;
                CatchUp(spent);
            }
        });
    }

    /// <summary>The host left without an answer: the next one is asked.</summary>
    internal static void HostChanged()
    {
        if (asking)
        {
            Ask();
        }
    }

    private static void Ask()
    {
        asking = !PhotonNetwork.IsMasterClient;
        if (asking)
        {
            Net.SendTo(PhotonNetwork.MasterClient, AskMessage);
        }
    }

    /// <summary>
    /// What has gone off in the part of the map this game is in, two numbers for each: the network view of the relay it
    /// hangs below, and its place among everything below that relay that can go off (the same on every game). Of its own,
    /// which hang below no relay, True Final Ascent tells joiners itself.
    /// </summary>
    internal static int[] Spent()
    {
        List<int> spent = new List<int>();
        foreach (IGrouping<TriggerRelay, TriggerEvent> hanging in wentOff.Where(t => t != null && t.hasTriggered).GroupBy(t => t.GetComponentInParent<TriggerRelay>(true)))
        {
            TriggerRelay relay = hanging.Key;
            if (relay == null || relay.view == null || !relay.gameObject.activeInHierarchy)
            {
                continue;
            }
            TriggerEvent[] below = relay.GetComponentsInChildren<TriggerEvent>(true);
            foreach (TriggerEvent one in hanging)
            {
                spent.Add(relay.view.ViewID);
                spent.Add(Array.IndexOf(below, one));
            }
        }
        return spent.ToArray();
    }

    /// <summary>On a joiner's game: these have gone off, as if it had been there.</summary>
    private static void CatchUp(int[] spent)
    {
        int caughtUp = 0;
        TriggerEvent[] below = Array.Empty<TriggerEvent>();
        for (int i = 0; i + 1 < spent.Length; i += 2)
        {
            if (i == 0 || spent[i] != spent[i - 2])
            {
                PhotonView view = PhotonView.Find(spent[i]);
                below = view != null && view.TryGetComponent(out TriggerRelay relay) ? relay.GetComponentsInChildren<TriggerEvent>(true) : Array.Empty<TriggerEvent>();
            }
            int number = spent[i + 1];
            if (number < 0 || number >= below.Length || below[number].hasTriggered)
            {
                continue;
            }
            LeaveSpent(below[number]);
            wentOff.Add(below[number]);
            caughtUp++;
        }
        CaughtUp += caughtUp;
        if (caughtUp > 0)
        {
            Plugin.Log.LogInfo($"Joined mid-climb: {caughtUp} mines, bombs, flash plants or temple exits had already gone off, and have here too.");
        }
    }

    /// <summary>It is as going off leaves it: what its event switches off or moves, and nothing of what it sets loose.</summary>
    private static void LeaveSpent(TriggerEvent one)
    {
        one.hasActivated = true;
        one.hasTriggered = true;
        for (int i = 0; i < one.triggerEvent.GetPersistentEventCount(); i++)
        {
            switch (one.triggerEvent.GetPersistentTarget(i))
            {
                // The mushroom itself, the flash plant's orb. (What is off before it goes off is the flash.)
                case GameObject thing when thing != null && thing.activeSelf:
                    thing.SetActive(false);
                    break;
                // The rock, at the end of its way (at once, though nobody sees it).
                case Animator rock when rock != null:
                    rock.Play(ExitOpens, 0, 1f);
                    rock.Update(0f);
                    break;
            }
        }
    }

    /// <summary>On every game: something goes off (at the end of this frame).</summary>
    [HarmonyPatch(typeof(TriggerEvent), nameof(TriggerEvent.Trigger))]
    private static class GoesOff
    {
        private static void Postfix(TriggerEvent __instance)
        {
            if (__instance.onlyOnce && !__instance.hasTriggered)
            {
                wentOff.Add(__instance);
            }
        }
    }

    /// <summary>
    /// A joiner's game puts up the part of the map the others are in (someone coming back after a lost connection, too, and
    /// every guest's as a climb begins: nothing has gone off then). It asks in the first part as well: a mountain of True
    /// Final Ascent's can have any part there.
    /// </summary>
    [HarmonyPatch(typeof(MapHandler), nameof(MapHandler.SetSegmentOnSpawn))]
    private static class Joined
    {
        private static void Postfix()
        {
            if (!Off && Plugin.Ready)
            {
                Ask();
            }
        }
    }
}
