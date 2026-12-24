using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using UltimateAscent.Core;
using UltimateAscent.Features;
using UnityEngine;
using Zorro.Core;
using Tfa = UltimateAscent.Compat.Tfa;

namespace UltimateAscent.SmokeTest;

/// <summary>
/// What each part of a climb of True Final Ascent's gets from the mod: its FINAL ASCENT has two biomes in one of the game's
/// segments, and its Builder can have any biome in any of them.
/// </summary>
internal sealed partial class Runner
{
    /// <summary>"-Chain FINAL": TFA's FINAL ASCENT itself, no chain of its Builder.</summary>
    private const string FinalAscentItself = "FINAL";

    /// <summary>TFA's parts of this climb, in order, as TFA lists them (not as the mod's own reading of it does).</summary>
    private static IList TfaParts()
    {
        IList all = (IList)Activator.CreateInstance(typeof(List<>).MakeGenericType(TfaType("FinalAscentStage")));
        foreach (object part in (IEnumerable)AccessTools.Method(TfaType("FinalAscentSegments"), "AllStages").Invoke(null, null))
        {
            all.Add(part);
        }
        return all;
    }

    private static object PartField(object part, string field) => AccessTools.Field(part.GetType(), field).GetValue(part);

    private static string KindOf(object part) => PartField(part, "Kind").ToString();

    private static GameObject GroundOf(object part) => PartField(part, "Terrain") as GameObject;

    /// <summary>Every part has what lives and lies in its biome, once, and nothing else of the mod's.</summary>
    private void GroundsBelong()
    {
        (Type spawner, string what, string[] kinds)[] ours =
        {
            (typeof(CrabSpawner), "crabs", new[] { "Shore" }),
            (typeof(SnakeSpawner), "snakes", new[] { "Tropics" }),
            (typeof(GoatSpawner), "goats", new[] { "Alpine" }),
            (typeof(GroundItemSpawner), "stones and sticks", new[] { "Shore", "Tropics", "Roots" }),
        };
        List<string> wrong = new List<string>(), all = new List<string>(), ways = new List<string>(), wrongWays = new List<string>();
        object before = null;
        foreach (object part in TfaParts())
        {
            GameObject ground = GroundOf(part);
            List<string> here = new List<string>();
            foreach ((Type spawner, string what, string[] kinds) in ours)
            {
                int count = ground != null ? ground.GetComponentsInChildren(spawner, true).Length : 0;
                if (count > 0)
                {
                    here.Add(count == 1 ? what : $"{what} {count} times");
                }
                if (count != (kinds.Contains(KindOf(part)) ? 1 : 0))
                {
                    wrong.Add($"{KindOf(part)}: {what} {count} times");
                }
            }
            all.Add($"{KindOf(part)} ({PartField(part, "SegmentIndex")}.{PartField(part, "ChainIndex")}): {(here.Count > 0 ? string.Join(" and ", here) : "nothing")}");
            // The creatures of a part live along its own way: from the campfire of the part before it.
            GameObject from = before != null ? PartField(before, "Campfire") as GameObject : null;
            if (ground != null && here.Any(what => what != "stones and sticks"))
            {
                bool known = Map.WayThrough(ground.transform, (int)PartField(part, "SegmentIndex"), out Vector3 start, out Vector3 end);
                ways.Add(known ? $"{KindOf(part)}: {start.y:0} to {end.y:0} m up" : $"{KindOf(part)}: not known");
                if (!known || from != null && Vector3.Distance(start, from.transform.position) > 1f)
                {
                    wrongWays.Add($"{KindOf(part)}: from {(known ? $"{start:F0}" : "?")}, the campfire before it is at {(from != null ? $"{from.transform.position:F0}" : "?")}");
                }
            }
            before = part;
        }
        Check("every part of TFA's climb has what lives and lies in its biome, once, and nothing else", all.Count > 1 && wrong.Count == 0,
            string.Join("; ", all) + (wrong.Count > 0 ? ". WRONG: " + string.Join("; ", wrong) : ""));
        Check("the creatures of each part live along that part's own way, from the campfire before it to its own", wrongWays.Count == 0,
            string.Join("; ", ways) + (wrongWays.Count > 0 ? ". WRONG: " + string.Join("; ", wrongWays) : ""));
    }

    /// <summary>A Tropics or Roots has its own 20 Stones and 20 Sticks (in the Roots Spruce Branches).</summary>
    private void StonesHere(string name, Tfa.Stage stage)
    {
        GroundItems.Placed.TryGetValue(stage.Terrain.name, out List<Item> placed);
        List<Item> all = (placed ?? new List<Item>()).Where(item => item != null).ToList();
        int stones = all.Count(StoneItem.IsStone), sticks = all.Count(StickItem.IsStick), branches = all.Count(SpruceBranch.IsBranch);
        bool roots = stage.Kind == "Roots";
        Check($"{name}: its own 20 Stones and 20 {(roots ? "Spruce Branches" : "Sticks")}", stones == GroundItems.PerBiome && sticks == GroundItems.PerBiome && branches == (roots ? sticks : 0),
            $"{stones} Stones and {sticks} Sticks laid out in '{stage.Terrain.name}', {branches} of them Spruce Branches");
    }

    /// <summary>
    /// "-Only tfagrounds" (with -Chain, "FINAL" for FINAL ASCENT itself): every part has what belongs to its biome; only a
    /// Citadel counts as the Citadel, wherever TFA has pointed the game's segments to (it does that for scouts who jump or
    /// join late).
    /// </summary>
    private IEnumerator TfaGrounds()
    {
        if (string.IsNullOrEmpty(Chain) || !Tfa.FinalAscentActive)
        {
            Info("the check of what TFA's parts get is skipped", string.IsNullOrEmpty(Chain) ? "run with -Chain" : "no climb of TFA's");
            yield break;
        }
        GroundsBelong();
        IList parts = TfaParts();
        MapHandler map = Singleton<MapHandler>.Instance;
        Step("only a Citadel counts as the Citadel", () =>
        {
            FieldInfo parent = AccessTools.Field(typeof(MapHandler.MapSegment), "_segmentParent");
            object[] was = map.segments.Select(segment => segment != null ? parent.GetValue(segment) : null).ToArray();
            MethodInfo handOver = AccessTools.Method(TfaType("FinalAscentSegments"), "HandOverAllSegmentParents");
            List<string> mistaken = new List<string>(), risky = new List<string>();
            try
            {
                for (int last = 0; last < parts.Count; last++)
                {
                    handOver.Invoke(null, new object[] { parts, last });
                    string there = $"with the climb at the {KindOf(parts[last])} ({last + 1})";
                    MapHandler.MapSegment fifth = map.segments[(int)Segment.TheKiln];
                    foreach (object part in parts)
                    {
                        GameObject ground = GroundOf(part);
                        if (ground == null)
                        {
                            continue;
                        }
                        if (KindOf(part) != "Citadel" && fifth.biome == Biome.BiomeType.Swamp && fifth.segmentParent == ground)
                        {
                            risky.Add($"the {KindOf(part)} {there}");
                        }
                        if (Map.InCitadelSegment(ground.transform) != (KindOf(part) == "Citadel"))
                        {
                            mistaken.Add($"the {KindOf(part)} {there}");
                        }
                    }
                }
            }
            finally
            {
                for (int i = 0; i < was.Length; i++)
                {
                    if (map.segments[i] != null)
                    {
                        parent.SetValue(map.segments[i], was[i]);
                    }
                }
            }
            Check("only a Citadel counts as the Citadel, wherever the climb is (its suitcases can be mimics, 17)", mistaken.Count == 0,
                $"by the game's own segment it would be: {(risky.Count > 0 ? string.Join(", ", risky) : "nothing else")}" + (mistaken.Count > 0 ? ". MISTAKEN: " + string.Join(", ", mistaken) : ""));
        });
    }
}
