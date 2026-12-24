using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using Photon.Pun;
using UltimateAscent.Features.Fixes;
using UnityEngine;
using Zorro.Core;

namespace UltimateAscent.Compat;

/// <summary>
/// A campfire lit while the host drops out (see <see cref="HostLossCampfires"/>), in True Final Ascent's FINAL ASCENT. It packs
/// several of its blocks into one part of the game's map: from block to block the way on is TFA's own, and to a part's first
/// block TFA adds what the game does not know of (the Builder's treasure rooms, its summit). That too is for the host's game
/// alone, and was gone with the host. The new host has TFA do it now, with TFA's own steps; if TFA changes these, it stays TFA's way.
/// </summary>
internal static class TfaHostLoss
{
    private const string Ns = "TrueFinalAscent.";

    private static MethodInfo begin;
    private static MethodInfo spawnItems;
    private static MethodInfo stockCampfire;
    private static MethodInfo stockAhead;
    private static MethodInfo stockSummit;
    private static MethodInfo groupEntered;
    private static MethodInfo current;
    private static MethodInfo last;
    private static MethodInfo chainBuild;
    private static FieldInfo root;
    private static FieldInfo terrain;
    private static FieldInfo kind;

    private static bool? present;

    /// <summary>The first block of a part of the map which this game got to as a guest's, and the part (null: none, or TFA did it).</summary>
    private static (object block, Segment to)? group;

    private static bool Present => present ??= Tfa.Present && Bind();

    private static bool Bind()
    {
        Type segments = AccessTools.TypeByName(Ns + "FinalAscentSegments");
        Type stage = AccessTools.TypeByName(Ns + "FinalAscentStage");
        Type pass = segments != null ? AccessTools.Inner(segments, "StageSpawnPass") : null;
        Type builder = AccessTools.TypeByName(Ns + "FinalAscentBuilder");
        if (pass != null && stage != null && builder != null)
        {
            begin = AccessTools.Method(pass, "Begin", new[] { stage, typeof(bool) });
            spawnItems = AccessTools.Method(segments, "SpawnStageItems", new[] { stage, typeof(bool) });
            stockCampfire = AccessTools.Method(segments, "StockCampfire", new[] { stage });
            stockAhead = AccessTools.Method(segments, "StockAhead", new[] { stage });
            stockSummit = AccessTools.Method(segments, "SpawnPeakItems", Type.EmptyTypes);
            groupEntered = AccessTools.Method(segments, "AfterGroupEntered", new[] { stage, typeof(Segment) });
            current = AccessTools.PropertyGetter(segments, "CurrentStage");
            last = AccessTools.PropertyGetter(segments, "LastStage");
            chainBuild = AccessTools.PropertyGetter(builder, "ChainBuild");
            root = AccessTools.Field(stage, "Root");
            terrain = AccessTools.Field(stage, "Terrain");
            kind = AccessTools.Field(stage, "Kind");
        }
        if (new MemberInfo[] { begin, spawnItems, stockCampfire, stockAhead, stockSummit, groupEntered, current, last, chainBuild, root, terrain, kind }.All(part => part != null))
        {
            return true;
        }
        Plugin.Log.LogWarning("True Final Ascent fills its blocks in another way now: a campfire lit as the host drops out may leave the next one empty.");
        return false;
    }

    internal static void Reset()
    {
        group = null;
    }

    /// <summary>A part of the map is about to be filled by this game as the new host's: TFA adds its own to the part's first block.</summary>
    internal static void EnterGroup()
    {
        if (group is (object block, Segment to) && ReferenceEquals(current.Invoke(null, null), block))
        {
            HostLossCampfires.Try(() => groupEntered.Invoke(null, new[] { block, to }));
        }
        group = null;
    }

    /// <summary>This game got to a block as a guest's: what the host's does there (<paramref name="whole"/>: the campfire's, what lies ahead and the summit's too).</summary>
    private static void Owe(object block, bool terrainOnly, bool whole)
    {
        GameObject ground = terrain.GetValue(block) as GameObject;
        GameObject all = terrainOnly && ground != null ? ground : root.GetValue(block) as GameObject;
        HostLossCampfires.Owe(new HostLossCampfires.Part
        {
            name = $"{kind.GetValue(block)} block",
            scoutsThere = () => all != null && ReferenceEquals(current.Invoke(null, null), block),
            spawners = () => all.GetComponentsInChildren<ISpawner>().ToList(),
            fill = () =>
            {
                List<PhotonView> things = Singleton<MapHandler>.Instance.viewsToDestoryIfNotAlreadyWhenSwitchingSegments;
                int before = things.Count;
                HostLossCampfires.Try(() => spawnItems.Invoke(null, new[] { block, terrainOnly }));
                if (whole)
                {
                    HostLossCampfires.Try(() => stockCampfire.Invoke(null, new[] { block }));
                    HostLossCampfires.Try(() => stockAhead.Invoke(null, new[] { block }));
                    if ((bool)chainBuild.Invoke(null, null) && ReferenceEquals(last.Invoke(null, null), block))
                    {
                        HostLossCampfires.Try(() => stockSummit.Invoke(null, null));
                    }
                }
                return things.Count - before;
            },
        });
    }

    /// <summary>From block to block: first what lies on the ground...</summary>
    [HarmonyPatch]
    private static class FillsBlock
    {
        internal static bool TerrainOnly;

        private static bool Prepare() => Present;

        private static MethodBase TargetMethod() => begin;

        private static void Prefix(object __0, bool __1)
        {
            TerrainOnly = __1;
            if (!PhotonNetwork.IsMasterClient)
            {
                Owe(__0, __1, whole: false);
            }
        }
    }

    /// <summary>...then, some frames later, the campfire and the rest (by then this game may be the host's, and does that itself).</summary>
    [HarmonyPatch]
    private static class StocksCampfire
    {
        private static bool Prepare() => Present;

        private static MethodBase TargetMethod() => stockCampfire;

        private static void Prefix(object __0)
        {
            if (!PhotonNetwork.IsMasterClient)
            {
                Owe(__0, FillsBlock.TerrainOnly, whole: true);
            }
        }
    }

    /// <summary>The first block of the next part of the game's map.</summary>
    [HarmonyPatch]
    private static class EntersGroup
    {
        private static bool Prepare() => Present;

        private static MethodBase TargetMethod() => groupEntered;

        private static void Prefix(object __0, Segment __1)
        {
            group = PhotonNetwork.IsMasterClient || __0 == null ? ((object, Segment)?)null : (__0, __1);
        }
    }
}
