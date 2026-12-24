using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using Peak;
using Photon.Pun;
using UltimateAscent.Compat;
using UltimateAscent.Core;
using UltimateAscent.Features;
using UltimateAscent.Features.Fixes;
using UnityEngine;
using Zorro.Core;

namespace UltimateAscent.SmokeTest;

/// <summary>
/// The climb's campfires, each lit as a player lights it while the host drops out (hostfire, hostfireb): what lies in the next
/// part of the map is there once, whoever was to put it there and whenever they left. The host is the stand-in of
/// <see cref="OtherHost"/>. And the campfire that ends a Mini Run (hostfiremini), and the blocks of True Final Ascent's
/// Builder, with their own way on (hostfiretfa).
/// </summary>
internal sealed partial class Runner
{
    /// <summary>When the host drops out of the way to the next part.</summary>
    private enum HostLost
    {
        /// <summary>Their connection died before the campfire was lit; first the game's way, then the fix.</summary>
        Shown,
        /// <summary>The same with the fix from the start.</summary>
        Dead,
        /// <summary>The same, but they are given up on before this game gets there: it fills the part as the new host's.</summary>
        DeadEarly,
        /// <summary>They were well and filled the part, and leave later.</summary>
        Later,
        /// <summary>They filled the part and are gone before this game gets there.</summary>
        FilledEarly,
    }

    /// <summary>What this game puts in the room as its host, and what every other game is told of it.</summary>
    [HarmonyPatch(typeof(PhotonNetwork), nameof(PhotonNetwork.InstantiateRoomObject))]
    private static class RoomThings
    {
        internal static readonly List<(string prefab, Vector3 at, Quaternion turn, object[] data, GameObject thing)> Made = new List<(string, Vector3, Quaternion, object[], GameObject)>();

        private static void Postfix(string prefabName, Vector3 position, Quaternion rotation, object[] data, GameObject __result)
        {
            if (__result != null)
            {
                Made.Add((prefabName, position, rotation, data, __result));
            }
        }
    }

    /// <summary>The way on from a campfire: to the next part of the game's map, or to True Final Ascent's next block.</summary>
    private sealed class WayOn
    {
        internal string name;
        internal Campfire fire;
        internal Func<bool> taken;

        /// <summary>Its ground, awake once this game is there.</summary>
        internal GameObject ground;
        internal Func<bool, List<ISpawner>> spawners;

        /// <summary>The next campfire's place, whose food comes with it (null: none).</summary>
        internal Func<GameObject> camp;

        /// <summary>The living host's game fills it.</summary>
        internal Action fill;

        /// <summary>The mobs that come with it on ascent 17 and up (null: none).</summary>
        internal string kind;
        internal Func<Component, bool> isKind;

        /// <summary>What the new host's fill has to have done besides (null: nothing).</summary>
        internal Action also;
    }

    private WayOn NextPart(MapHandler map)
    {
        int part = map.currentSegment + 1;
        Biome.BiomeType biome = map.segments[part].biome;
        bool snakes = biome == Biome.BiomeType.Tropics, goats = biome == Biome.BiomeType.Alpine;
        return new WayOn
        {
            name = $"{(Segment)part} ({biome})",
            fire = map.segments[part - 1].segmentCampfire != null ? map.segments[part - 1].segmentCampfire.GetComponentInChildren<Campfire>() : null,
            taken = () => map.currentSegment == part,
            ground = map.segments[part].segmentParent,
            spawners = all => PartSpawners(map, part, all),
            camp = () => map.segments[part].segmentCampfire,
            fill = () =>
            {
                foreach (ISpawner spawner in PartSpawners(map, part))
                {
                    spawner.TrySpawnItems();
                }
                if (map.segments[part].segmentCampfire != null)
                {
                    MapHandler.SpawnCampfireItems(map.segments[part].segmentCampfire);
                }
            },
            kind = snakes ? "snakes" : goats ? "mountain goats" : null,
            isKind = m => snakes ? m is Snake : m is Goat,
        };
    }

    private static List<ISpawner> PartSpawners(MapHandler map, int part, bool all = false)
    {
        List<ISpawner> spawners = map.segments[part].segmentParent.GetComponentsInChildren<ISpawner>(all).ToList();
        if (part == (int)Segment.TheKiln)
        {
            spawners.AddRange(Singleton<PeakHandler>.Instance.gameObject.GetComponentsInChildren<ISpawner>(all));
        }
        return spawners;
    }

    /// <summary>How many of these places are a spot of one of the spawners (that is how a filled part is told).</summary>
    private static int AtSpots(IEnumerable<Vector3> places, IEnumerable<ISpawner> spawners)
    {
        List<Vector3> spots = spawners.SelectMany(HostLossCampfires.SpotsOf).ToList();
        return places.Count(at => spots.Any(spot => (spot - at).sqrMagnitude < 0.09f));
    }

    private IEnumerator HostLossCampfireCheck(params HostLost[] order)
    {
        MapHandler map = Singleton<MapHandler>.Instance;
        Character local = Local;
        if (map.currentSegment != 0)
        {
            Info("the campfires with the host dropping out are skipped", $"not on the beach (part {map.currentSegment})");
            yield break;
        }
        Protect(true);
        ExtraTornadoes.untilNext = 100000f;
        Harmony watch = new Harmony("UltimateAscent.SmokeTest.roomthings");
        watch.CreateClassProcessor(typeof(RoomThings)).Patch();
        try
        {
            for (int i = 0; i < order.Length; i++)
            {
                yield return OnWithout(order[i], NextPart(map), local);
            }
        }
        finally
        {
            HostLossFixes.Off = false;
            OtherHost.Remove();
            watch.UnpatchSelf();
        }
    }

    private IEnumerator OnWithout(HostLost when, WayOn way, Character local)
    {
        string name = way.name;
        Campfire fire = way.fire;
        if (fire == null || fire.Lit)
        {
            Fail($"a campfire to light before the {name}", fire == null ? "none" : "it burns");
            yield break;
        }
        Vector3 away = local.Center - fire.transform.position;
        away.y = 0f;
        yield return WarpOnto(fire.transform.position + (away.sqrMagnitude > 0.01f ? away.normalized : Vector3.back) * 1.6f + Vector3.up * 1.2f);
        yield return UntilUp(local);

        HashSet<Item> before = new HashSet<Item>(Item.ALL_ITEMS);
        HashSet<Component> mobsBefore = new HashSet<Component>(Mobs());
        // (The gem of the summit's statue is the host's own: it goes with them, and the game makes the next host's.)
        List<Item> NewOnes() => Item.ALL_ITEMS.Where(i => i != null && !before.Contains(i) && i.itemState == ItemState.Ground && i.photonView.IsRoomView).ToList();
        int NewMobs() => Mobs().Count(m => !mobsBefore.Contains(m));
        // Made twice, two of a kind lie in the same spot (one pass never puts two into one).
        int Doubles() => NewOnes().Where(i => i.rig != null && i.rig.isKinematic).GroupBy(i => (i.itemID, Vector3Int.RoundToInt(i.transform.position * 20f))).Sum(g => g.Count() - 1);
        string Now()
        {
            List<Item> items = NewOnes();
            GameObject next = way.camp();
            int atCampfire = next != null ? items.Count(i => Vector3.Distance(i.transform.position, next.transform.position) < 25f) : 0;
            return $"{items.Count} items ({string.Join(", ", items.GroupBy(i => i.gameObject.name.Replace("(Clone)", "")).OrderByDescending(g => g.Count()).Take(4).Select(g => $"{g.Count()} {g.Key}"))}…), "
                + $"{atCampfire} of them near the next campfire, {NewMobs()} snakes and goats, {Doubles()} made twice";
        }
        IEnumerator Until(Func<bool> done, float seconds)
        {
            for (float until = Time.realtimeSinceStartup + seconds; Time.realtimeSinceStartup < until && !done();)
            {
                yield return null;
            }
        }
        bool Filled() => NewOnes().Count > 0 && Doubles() == 0;

        int filled = HostLossCampfires.Filled, found = HostLossCampfires.FoundFilled;
        HostLossFixes.Off = when == HostLost.Shown;
        RoomThings.Made.Clear();
        OtherHost.Enter();
        yield return new WaitForSeconds(0.5f);
        float lit = Time.realtimeSinceStartup;
        Step($"light the campfire to the {name}, the host's connection {(when == HostLost.Later || when == HostLost.FilledEarly ? "well" : "dead")}", () => fire.Interact_CastFinished(local));
        if (!fire.Lit || !way.taken())
        {
            Fail($"the campfire to the {name} is lit and the climb moves on", $"lit {fire.Lit}, in part {Singleton<MapHandler>.Instance.currentSegment}");
            OtherHost.Leaves();
            yield break;
        }

        if (when == HostLost.DeadEarly || when == HostLost.FilledEarly)
        {
            yield return new WaitForSeconds(1f);
            int put = 0;
            if (when == HostLost.FilledEarly)
            {
                // A faster game than this one: what it has put there comes before this one is there itself.
                Item bar = ItemByName("Granola Bar");
                foreach (Vector3 spot in way.spawners(true).SelectMany(HostLossCampfires.SpotsOf).OrderBy(_ => UnityEngine.Random.value).Take(30).ToList())
                {
                    OtherHost.Puts("0_Items/" + bar.gameObject.name, spot, Quaternion.identity, null);
                    put++;
                }
                yield return new WaitForSeconds(0.3f);
            }
            bool notThere = !HostLossCampfires.Owed && !way.ground.activeInHierarchy;
            int early = NewOnes().Count;
            OtherHost.Leaves();
            yield return new WaitForSeconds(0.2f);
            bool leads = PhotonNetwork.IsMasterClient;
            yield return Until(() => way.ground.activeInHierarchy && (RoomThings.Made.Count > 0 || HostLossCampfires.FoundFilled > found), 40f);
            yield return new WaitForSeconds(2.5f);
            string after = $"gone before this game got there {notThere} ({early} items then), the new host {leads}; after {Time.realtimeSinceStartup - lit:0} s: {Now()}; filled by the fix {HostLossCampfires.Filled - filled}, found filled {HostLossCampfires.FoundFilled - found}";
            if (when == HostLost.DeadEarly)
            {
                Check($"a new host whose game gets there after the old one is gone fills the {name}, once", notThere && leads && early == 0 && Filled() && HostLossCampfires.Filled == filled && HostLossCampfires.FoundFilled == found, after);
                AtTheirSpots(way);
                way.also?.Invoke();
            }
            else
            {
                Check($"a new host whose game gets there after the old one had filled the {name} and left does not fill it again",
                    notThere && leads && early == put && put > 0 && NewOnes().Count == put && NewMobs() == 0 && HostLossCampfires.Filled == filled && HostLossCampfires.FoundFilled == found + 1, after);
            }
            yield break;
        }

        // This game gets there as a guest's.
        yield return Until(() => HostLossCampfires.Owed, 40f);
        bool there = HostLossCampfires.Owed && way.ground.activeInHierarchy;
        float took = Time.realtimeSinceStartup - lit;
        yield return new WaitForSeconds(2f);
        if (when == HostLost.Later)
        {
            List<ISpawner> spawners = way.spawners(false);
            // The host's game gets there a little later: this one stands in for it, and what it would tell the others comes back as from them.
            Step($"the living host fills the {name}", () => OtherHost.Acts(() =>
            {
                RoomThings.Made.Clear();
                way.fill();
                foreach ((string _, Vector3 _, Quaternion _, object[] _, GameObject thing) in RoomThings.Made)
                {
                    PhotonNetwork.Destroy(thing);
                }
            }));
            foreach (Component spawner in spawners.OfType<Component>())
            {
                // (This game has not filled it, for all its spawners know.)
                if (spawner.TryGetComponent(out Peak.SpawnedItemTracker tracker))
                {
                    tracker.HasSpawnHistory = false;
                }
                spawner.GetType().GetField("done", AccessTools.all)?.SetValue(spawner, false);
            }
            yield return null;
            foreach ((string prefab, Vector3 at, Quaternion turn, object[] data, GameObject _) in RoomThings.Made.ToList())
            {
                OtherHost.Puts(prefab, at, turn, data);
            }
            int told = RoomThings.Made.Count, atSpots = AtSpots(RoomThings.Made.Select(t => t.at), spawners);
            RoomThings.Made.Clear();
            yield return new WaitForSeconds(1.5f);
            int items = NewOnes().Count, mobs = NewMobs();
            string then = Now();
            OtherHost.Leaves();
            yield return new WaitForSeconds(2.5f);
            if (told == 0)
            {
                Check($"in the {name} nothing is put by the host on this ascent, nor by the new one", NewOnes().Count == items && RoomThings.Made.Count == 0, $"{then}; after they left: {Now()}");
                yield break;
            }
            // (TFA keeps one piece of food at its campfires for each player: it takes the one away that the host who left had.)
            int fewer = items - NewOnes().Count;
            Check($"a host who had filled the {name} and leaves later: it is not filled again", there && PhotonNetwork.IsMasterClient && told > 0 && atSpots > 0 && items > 0 && fewer >= 0 && fewer <= (Tfa.FinalAscentActive ? 1 : 0) && NewMobs() == mobs
                    && RoomThings.Made.Count == 0 && HostLossCampfires.Filled == filled && HostLossCampfires.FoundFilled == found + 1,
                $"{told} things from the host, {atSpots} at their spawners' spots: {then}; after they left: {Now()}; made here {RoomThings.Made.Count}, filled by the fix {HostLossCampfires.Filled - filled}, found filled {HostLossCampfires.FoundFilled - found}");
            yield break;
        }

        bool empty = NewOnes().Count == 0 && NewMobs() == 0;
        string meanwhile = $"there after {took:0.0} s; meanwhile {Now()}";
        OtherHost.Leaves();
        yield return new WaitForSeconds(2.5f);
        if (when == HostLost.Shown)
        {
            Check($"shown: in the game the {name} stays empty for good when the campfire to it is lit as the host drops out", there && empty && PhotonNetwork.IsMasterClient && NewOnes().Count == 0 && NewMobs() == 0,
                $"{meanwhile}; after they left {Now()}");
            HostLossFixes.Off = false;
            yield return new WaitForSeconds(2.5f);
            meanwhile = "the same campfire";
        }
        if (!way.spawners(false).Any(s => !(s is Luggage) && (Ascents.shouldSpawnFlare || !(s is EndgameFlareSpawner))))
        {
            Check($"in the {name} nothing is to lie on this ascent, and the new host puts nothing there", there && empty && PhotonNetwork.IsMasterClient && NewOnes().Count == 0 && RoomThings.Made.Count == 0, $"{meanwhile}; after they left {Now()}");
            yield break;
        }
        Check($"with the fix the new host fills the {name} as soon as they are the host, once", there && empty && PhotonNetwork.IsMasterClient && Filled() && HostLossCampfires.Filled == filled + 1 && HostLossCampfires.FoundFilled == found,
            $"{meanwhile}; after they left {Now()}; filled by the fix {HostLossCampfires.Filled - filled}");
        AtTheirSpots(way);
        way.also?.Invoke();
        if (way.kind != null && Rules.Level >= 17)
        {
            Check($"the {name} has its {way.kind} too", Mobs().Any(m => !mobsBefore.Contains(m) && way.isKind(m)), Now());
        }
    }

    /// <summary>What a host puts into a part lies at the spots by which the other games know that it is filled.</summary>
    private void AtTheirSpots(WayOn way)
    {
        int atSpots = AtSpots(RoomThings.Made.Select(t => t.at), way.spawners(false));
        Check($"a filled {way.name} is known by where its things are", atSpots > 0, $"{RoomThings.Made.Count} things of the room, {atSpots} at their spawners' spots");
    }

    /// <summary>
    /// The Builder's climb, block by block, each campfire lit while the host drops out (hostfiretfa, with -Chain): from block to
    /// block of one part of the game's map TFA has a way on of its own, and to a part's first block it adds what lies outside
    /// that block's ground; at the last block, the summit's.
    /// </summary>
    private IEnumerator HostLossBuilderCheck()
    {
        if (string.IsNullOrEmpty(Chain) || !Tfa.BuilderActive)
        {
            Info("the Builder's campfires with the host dropping out are skipped", string.IsNullOrEmpty(Chain) ? "run with -Chain" : "no Builder climb");
            yield break;
        }
        HostLost[] order = { HostLost.Shown, HostLost.Shown, HostLost.Later, HostLost.DeadEarly, HostLost.Dead };
        MapHandler map = Singleton<MapHandler>.Instance;
        Character local = Local;
        Type segments = TfaType("FinalAscentSegments");
        MethodInfo current = AccessTools.PropertyGetter(segments, "CurrentStage");
        FieldInfo summit = AccessTools.Field(segments, "PeakSpawned");
        List<Tfa.Stage> stages = Tfa.Stages().ToList();
        Protect(true);
        ExtraTornadoes.untilNext = 100000f;
        Harmony watch = new Harmony("UltimateAscent.SmokeTest.roomthings");
        watch.CreateClassProcessor(typeof(RoomThings)).Patch();
        try
        {
            for (int i = 1; i < stages.Count && i <= order.Length; i++)
            {
                Tfa.Stage stage = stages[i];
                bool first = Array.Exists(map.segments, segment => segment != null && segment.segmentParent == stage.Terrain);
                bool lastOne = i == stages.Count - 1;
                bool groundOnly = !first && stage.Root == stages[i - 1].Root;
                List<ISpawner> Around() => stage.Root.GetComponentsInChildren<ISpawner>().Where(s => s is Component c && !c.transform.IsChildOf(stage.Terrain.transform)
                    && !stages.Any(b => (b.Campfire != null && c.transform.IsChildOf(b.Campfire.transform)) || (b.Exit != null && c.transform.IsChildOf(b.Exit.transform)))).ToList();
                string name = $"block {i + 1}, {stage.Kind}";
                Info($"{name}", $"{(first ? "the first of its part of the map" : $"on from block to block{(groundOnly ? ", its ground only" : "")}")}{(lastOne ? ", the last" : "")}; {order[i - 1]}");
                yield return OnWithout(order[i - 1], new WayOn
                {
                    name = name,
                    fire = stage.Before != null ? stage.Before.GetComponentInChildren<Campfire>(true) : null,
                    taken = () => true,
                    ground = stage.Terrain,
                    spawners = all => (first || groundOnly ? stage.Terrain : stage.Root).GetComponentsInChildren<ISpawner>(all).ToList(),
                    camp = () => stage.Campfire,
                    fill = () =>
                    {
                        object raw = current.Invoke(null, null);
                        AccessTools.Method(segments, "SpawnStageItems").Invoke(null, new[] { raw, groundOnly });
                        AccessTools.Method(segments, "StockCampfire").Invoke(null, new[] { raw });
                    },
                    kind = stage.Kind == "Tropics" ? "snakes" : stage.Kind == "Alpine" ? "mountain goats" : null,
                    isKind = m => stage.Kind == "Tropics" ? m is Snake : m is Goat,
                    also = () =>
                    {
                        if (first)
                        {
                            List<ISpawner> around = Around();
                            int spots = around.SelectMany(HostLossCampfires.SpotsOf).Count(), there = AtSpots(RoomThings.Made.Select(m => m.at), around);
                            string seen = $"{around.Count} spawners around its ground with {spots} spots, {there} things at them";
                            if (spots > 0 && (stage.Kind == "Roots" || stage.Kind == "Mesa" || stage.Kind == "Gloom"))
                            {
                                Check($"{name}: what TFA adds around its ground is there too", there > 0, seen);
                            }
                            else
                            {
                                Info($"{name}: around its ground", seen);
                            }
                        }
                        if (lastOne)
                        {
                            Check($"{name}: TFA has filled the summit too", (bool)summit.GetValue(null), "");
                        }
                    },
                }, local);
                Check($"{name}: reached", Tfa.CurrentStage != null && Tfa.CurrentStage.Terrain == stage.Terrain, $"TFA's block now {Tfa.CurrentStage?.Kind}");
            }
        }
        finally
        {
            HostLossFixes.Off = false;
            OtherHost.Remove();
            watch.UnpatchSelf();
        }
    }

    /// <summary>The campfire that ends a Mini Run, lit while the host drops out (hostfiremini, with minirun).</summary>
    private IEnumerator HostLossMiniRunCheck()
    {
        MapHandler map = Singleton<MapHandler>.Instance;
        Character local = Local;
        Campfire fire = map.segments[map.currentSegment].segmentCampfire != null ? map.segments[map.currentSegment].segmentCampfire.GetComponentInChildren<Campfire>() : null;
        if (!miniRunClimb || fire == null || !fire.IsMiniRunEndingCampfire())
        {
            Info("the Mini Run's last campfire is skipped", miniRunClimb ? $"no last campfire in the {(Segment)map.currentSegment}" : "run with -Only minirun as well");
            yield break;
        }
        Protect(true);
        ExtraTornadoes.untilNext = 100000f;
        Harmony noEnd = new Harmony("UltimateAscent.SmokeTest.noend");
        try
        {
            // (The run is not really ended: that would show the end screen and count for the player.)
            noEnd.CreateClassProcessor(typeof(AskedToEnd)).Patch();
            noEnd.CreateClassProcessor(typeof(NeverEnds)).Patch();
            AskedToEnd.Times = 0;
            Vector3 away = local.Center - fire.transform.position;
            away.y = 0f;
            yield return WarpOnto(fire.transform.position + (away.sqrMagnitude > 0.01f ? away.normalized : Vector3.back) * 1.6f + Vector3.up * 1.2f);
            yield return UntilUp(local);
            int part = map.currentSegment, ended = HostLossCampfires.RunsEnded;

            HostLossFixes.Off = true;
            OtherHost.Enter();
            yield return new WaitForSeconds(0.5f);
            Step("light the Mini Run's last campfire, the host's connection dead", () => fire.Interact_CastFinished(local));
            yield return new WaitForSeconds(2f);
            int meanwhile = AskedToEnd.Times;
            OtherHost.Leaves();
            yield return new WaitForSeconds(3f);
            Check("shown: in the game a Mini Run whose last campfire is lit as the host drops out never ends", fire.Lit && map.currentSegment == part && meanwhile == 0 && AskedToEnd.Times == 0 && PhotonNetwork.IsMasterClient,
                $"lit {fire.Lit}, still in part {map.currentSegment}; ended {meanwhile} times meanwhile, {AskedToEnd.Times} after they left");
            HostLossFixes.Off = false;
            yield return new WaitForSeconds(1f);
            Check("with the fix the new host ends it, once", AskedToEnd.Times == 1 && HostLossCampfires.RunsEnded == ended + 1, $"ended {AskedToEnd.Times} times");

            // A host who is well ends it themselves, and leaves then.
            fire.state = Campfire.FireState.Off;
            fire.UpdateLit();
            OtherHost.Enter();
            yield return new WaitForSeconds(0.5f);
            Step("light it again, the host well", () => fire.Interact_CastFinished(local));
            yield return new WaitForSeconds(0.5f);
            local.photonView.RPC(nameof(Character.RPCEndGame), RpcTarget.All);
            OtherHost.Leaves();
            yield return new WaitForSeconds(2f);
            Check("a run its host did end is not ended again when they leave", AskedToEnd.Times == 1 && HostLossCampfires.RunsEnded == ended + 1, $"ended {AskedToEnd.Times} times");
        }
        finally
        {
            HostLossFixes.Off = false;
            OtherHost.Remove();
            noEnd.UnpatchSelf();
        }
    }

    [HarmonyPatch(typeof(Character), nameof(Character.EndGame))]
    private static class AskedToEnd
    {
        internal static int Times;

        private static bool Prefix()
        {
            Times++;
            return false;
        }
    }

    [HarmonyPatch(typeof(Character), nameof(Character.RPCEndGame))]
    private static class NeverEnds
    {
        private static bool Prefix() => false;
    }
}
