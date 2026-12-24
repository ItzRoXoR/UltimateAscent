using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using ExitGames.Client.Photon;
using HarmonyLib;
using Photon.Pun;
using UltimateAscent.Compat;
using UltimateAscent.Core;
using UnityEngine;
using Zorro.Core;

namespace UltimateAscent.Features.Fixes;

/// <summary>
/// A campfire lit while the host drops out (see <see cref="HostLossFixes"/>), fixed on every ascent (the user's, 2026-12-22).
/// Every game moves on to the next part of the map by itself, but only the host's puts there what lies in it, in one go as
/// its own game gets there: the food on the ground and on the plants, what waits at the next campfire and at the Peak, the
/// mod's snakes and goats. With a host whose connection was dead by then the whole part stayed empty for good.
/// <list type="bullet">
/// <item>The new host now fills it, unless a host had: each game keeps in mind whether it got there as a guest's, and where
/// the hosts have put things (Photon tells every game).</item>
/// <item>A new host whose own game got there only after the old one had filled it and left filled it a second time: not any more.</item>
/// <item>The campfire that ends a Mini Run ends it on the host's game only, and is lit once: that run could not be finished.
/// The new host ends it.</item>
/// </list>
/// </summary>
internal static class HostLossCampfires
{
    /// <summary>What a host fills a part of the map with is made this near one of its spots (at them, but for rounding).</summary>
    private const float AtSpot = 0.3f;

    /// <summary>Photon's event of a new object; in it, where that is and its number (those of the room's own come before the players').</summary>
    private const byte NewObject = 202;
    private const byte Where = 1;
    private const byte Number = 7;

    /// <summary>A part of the map the scouts went on to.</summary>
    internal sealed class Part
    {
        internal string name;
        internal Func<bool> scoutsThere;
        internal Func<List<ISpawner>> spawners;

        /// <summary>Fills it, as the game or the mod in charge does; how many things that made.</summary>
        internal Func<int> fill;
    }

    /// <summary>The part this game got to as a guest's, so that another's was to fill it (null: none, or it is known to be filled).</summary>
    private static Part owed;

    /// <summary>Where other players' games, being the host's, have put things of the room since the scene began.</summary>
    private static readonly List<Vector3> made = new List<Vector3>();

    /// <summary>The part the campfire just lit leads to.</summary>
    private static Segment ahead;

    /// <summary>The campfire that ends this Mini Run burns, and the run goes on.</summary>
    private static bool runOver;

    /// <summary>For the tests: parts filled by a new host, those it found filled, how many things the last one got; runs it ended.</summary>
    internal static int Filled;
    internal static int FoundFilled;
    internal static int LastFill;
    internal static int RunsEnded;

    /// <summary>For the tests: this game got to a part as a guest's.</summary>
    internal static bool Owed => owed != null;

    /// <summary>A new scene: nothing of the last one is left to make up for.</summary>
    internal static void Reset()
    {
        owed = null;
        runOver = false;
        made.Clear();
        TfaHostLoss.Reset();
    }

    /// <summary>Every Photon event (from <see cref="Runtime"/>): what the host puts somewhere, as every other game gets it.</summary>
    internal static void Heard(EventData data)
    {
        if (data.Code == NewObject && PhotonNetwork.CurrentRoom != null && data.Sender == PhotonNetwork.CurrentRoom.MasterClientId && data.Sender != PhotonNetwork.LocalPlayer.ActorNumber
            && data.CustomData is Hashtable thing && thing[Where] is Vector3 at && thing[Number] is int number && number < PhotonNetwork.MAX_VIEW_IDS)
        {
            made.Add(at);
        }
    }

    internal static void Tick()
    {
        if ((owed == null && !runOver) || HostLossFixes.Off || HostLossFixes.MakingUp || !PhotonNetwork.InRoom || !PhotonNetwork.IsMasterClient)
        {
            return;
        }
        if (runOver)
        {
            runOver = false;
            if (Character.localCharacter != null)
            {
                RunsEnded++;
                Plugin.Log.LogInfo("The host left before ending the Mini Run at its last campfire: ended now.");
                Character.localCharacter.EndGame();
            }
        }
        Part part = owed;
        owed = null;
        if (part == null || !part.scoutsThere())
        {
            return;
        }
        if (IsFilled(part.spawners()))
        {
            FoundFilled++;
            return;
        }
        Filled++;
        LastFill = part.fill();
        if (LastFill > 0)
        {
            Plugin.Log.LogInfo($"The host left without filling the {part.name}: {LastFill} things put there now.");
        }
    }

    /// <summary>This game got to a part as a guest's: another's is to fill it.</summary>
    internal static void Owe(Part part)
    {
        owed = part;
    }

    /// <summary>A host has filled a part: something of the room was made at one of its spots.</summary>
    internal static bool IsFilled(List<ISpawner> spawners) => made.Count > 0 && spawners.SelectMany(SpotsOf).Any(spot => made.Any(at => (at - spot).sqrMagnitude < AtSpot * AtSpot));

    /// <summary>Where a spawner makes its items (none where that cannot be told, nor for luggage, which is filled as it opens).</summary>
    internal static IEnumerable<Vector3> SpotsOf(ISpawner spawner)
    {
        switch (spawner)
        {
            case SingleItemSpawner single:
                return new[] { single.transform.position + Vector3.up * 0.1f };
            case BerryVine vine:
                return vine.GetSpawnSpots().Select(spot => spot.position + vine.spawnOffsetWorldSpace);
            case Spawner several when !(several is Luggage) && !(several is GroundPlaceSpawner):
                return (several.spawnSpots ?? new List<Transform>())
                    .Concat((several.weightedSpawnSpots ?? new List<Spawner.WeightedSpawnPointEntry>()).SelectMany(entry => entry.spawnSpots ?? new List<Transform>()))
                    .Where(spot => spot != null).Select(spot => spot.position);
            default:
                return Enumerable.Empty<Vector3>();
        }
    }

    /// <summary>Has every one of these make its items, and the campfire's as well; how many things that made.</summary>
    internal static int Fill(MapHandler map, IEnumerable<ISpawner> spawners, GameObject campfire)
    {
        int count = 0;
        foreach (ISpawner spawner in spawners)
        {
            Try(() =>
            {
                List<PhotonView> items = spawner.TrySpawnItems();
                if (items != null)
                {
                    // (The game clears these away as the scouts go on to the next part.)
                    map.viewsToDestoryIfNotAlreadyWhenSwitchingSegments.AddRange(items);
                    count += items.Count;
                }
            });
        }
        if (campfire != null)
        {
            Try(() => MapHandler.SpawnCampfireItems(campfire));
        }
        return count;
    }

    internal static void Try(Action action)
    {
        try
        {
            action();
        }
        catch (Exception ex)
        {
            Plugin.Log.LogError($"After the host left, filling the next part of the map: {ex}");
        }
    }

    /// <summary>What the game goes through to fill the part the scouts are in.</summary>
    private static List<ISpawner> SpawnersOf(MapHandler map, Segment to)
    {
        List<ISpawner> spawners = map.segments[map.currentSegment].segmentParent.GetComponentsInChildren<ISpawner>().ToList();
        if (to == Segment.TheKiln)
        {
            spawners.AddRange(Singleton<PeakHandler>.Instance.gameObject.GetComponentsInChildren<ISpawner>());
        }
        return spawners;
    }

    /// <summary>The game's own question, as it gets to the next part, whether this is the host's game and is to fill it.</summary>
    private static bool ToFill()
    {
        MapHandler map = Singleton<MapHandler>.Instance;
        Segment to = ahead;
        int segment = map.currentSegment;
        if (!PhotonNetwork.IsMasterClient)
        {
            Owe(new Part
            {
                name = Map.CurrentPlace.ToString(),
                scoutsThere = () => map != null && map.currentSegment == segment,
                spawners = () => SpawnersOf(map, to),
                fill = () =>
                {
                    TfaHostLoss.EnterGroup();
                    return Fill(map, SpawnersOf(map, to), map.segments[segment].segmentCampfire);
                },
            });
            return false;
        }
        owed = null;
        bool filled = false;
        // (Whatever goes wrong here, the way on must not stop.)
        Try(() =>
        {
            filled = !HostLossFixes.Off && made.Count > 0 && IsFilled(SpawnersOf(map, to));
            if (!filled && !HostLossFixes.Off)
            {
                TfaHostLoss.EnterGroup();
            }
        });
        if (filled)
        {
            FoundFilled++;
            Plugin.Log.LogInfo($"The host who left had filled the {Map.CurrentPlace}: not filled again.");
        }
        return !filled;
    }

    [HarmonyPatch(typeof(MapHandler), nameof(MapHandler.GoToSegment))]
    private static class MovesOn
    {
        private static void Prefix(MapHandler __instance, Segment s)
        {
            if ((int)s > __instance.currentSegment)
            {
                ahead = s;
            }
        }
    }

    /// <summary>The game's way on to the next part of the map, step by step.</summary>
    internal static MethodBase WayOn() => Inside(typeof(MapHandler));

    private static MethodBase Inside(Type type) => type.GetNestedTypes(AccessTools.all)
        .Select(inner => inner.Name.Contains("ShowNextSegmentCoroutine") ? AccessTools.Method(inner, "MoveNext") : Inside(inner)).FirstOrDefault(found => found != null);

    /// <summary>The way on to the next part: at its end the game asks whether it is the host's, and fills the part if so.</summary>
    [HarmonyPatch]
    private static class GetsThere
    {
        private static MethodBase TargetMethod() => WayOn();

        private static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
        {
            List<CodeInstruction> code = instructions.ToList();
            MethodInfo host = AccessTools.PropertyGetter(typeof(PhotonNetwork), nameof(PhotonNetwork.IsMasterClient));
            int filling = code.FindIndex(i => i.operand is MethodInfo called && called.Name == nameof(Component.GetComponentsInChildren) && called.IsGenericMethod
                && called.GetGenericArguments()[0] == typeof(ISpawner));
            int asked = filling > 0 ? code.FindLastIndex(filling, i => i.Calls(host)) : -1;
            if (asked < 0)
            {
                Plugin.Log.LogWarning("The game fills the next part of the map in another way now: a campfire lit as the host drops out may leave it empty.");
                return code;
            }
            code[asked].operand = AccessTools.Method(typeof(HostLossCampfires), nameof(ToFill));
            SmoothArrival.Into(code);
            return code;
        }
    }

    [HarmonyPatch(typeof(Campfire), nameof(Campfire.Light_Rpc))]
    private static class LastCampfire
    {
        private static void Postfix(Campfire __instance)
        {
            if (!PhotonNetwork.IsMasterClient && __instance.IsMiniRunEndingCampfire())
            {
                runOver = true;
            }
        }
    }

    [HarmonyPatch(typeof(Character), nameof(Character.RPCEndGame))]
    private static class RunEnded
    {
        private static void Prefix()
        {
            runOver = false;
        }
    }
}
