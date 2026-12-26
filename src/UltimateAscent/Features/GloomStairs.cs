using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using UltimateAscent.Core;
using UnityEngine;
using GhostBallSpawner = global::Peak.GhostBallSpawner;

namespace UltimateAscent.Features;

/// <summary>
/// The stairs that lead from the Gloom up to the Citadel. A scout who has reached them has the Gloom behind them (the user's,
/// 2026-12-23): its small spirits (17, <see cref="GloomSpirits"/>) no longer come for them, and there is no upper fog (18,
/// <see cref="GloomUpperFog"/>; ascent 25's comes in its place) for them any more, until they come into the sleepy fog again. The first steps one sees come out
/// of the ground right at that fog's surface; there, "again" means off the stairs, or back down into it from above. (The big
/// ghost needs no such rule: the game never sends it for a scout who is that far along, from 54 m before the stairs on.)
/// Every player's game works this out for all the scouts from where they are, so whoever watches another sees what they see.
/// </summary>
internal static class GloomStairs
{
    private const string Path = "Gloom Temple/Stairs";

    /// <summary>From this close to them a scout has reached them, but not from deeper in the fog than this (there is a ditch at their foot); so much of their length lies buried under the swamp's ground.</summary>
    private const float Beside = 1f;
    private const float Deep = 1.2f;
    internal const float Buried = 10f;

    /// <summary>What counts as beyond them: the temple they lead into, down to the end of its corridor and this wide to either side.</summary>
    private const float TempleDeep = 130f;
    private const float TempleWide = 60f;

    /// <summary>
    /// So far over the sleepy fog, a scout is out of it, and on the stairs only this far under its surface in it again (there it
    /// comes up to a scout's chest and back as they walk, or just stand); off them, as soon as they are under it.
    /// </summary>
    private const float Over = 1f;
    internal const float Under = 0.3f;

    private const float LookAgain = 5f;

    /// <summary>A flight of stairs: its temple, itself, and its box in the temple's own directions.</summary>
    internal sealed class Flight
    {
        internal Transform temple;
        internal Transform steps;
        internal Bounds box;
    }

    private sealed class Climb
    {
        internal bool reached;
        internal bool there;
        internal bool over;
        internal float surface;
    }

    /// <summary>The Gloom's stairs on this map (more than one in True Final Ascent's Builder).</summary>
    internal static readonly List<Flight> Flights = new List<Flight>();

    private static readonly Dictionary<Character, Climb> climbs = new Dictionary<Character, Climb>();
    private static float next;

    /// <summary>The spawners of the big ghosts, one in each Gloom, told as they wake (looking through the whole map for them took 30 ms, in True Final Ascent's giant blocks 100).</summary>
    private static readonly List<GhostBallSpawner> ghosts = new List<GhostBallSpawner>();

    [HarmonyPatch(typeof(GhostBallSpawner), nameof(GhostBallSpawner.Awake))]
    private static class EveryGloom
    {
        private static void Postfix(GhostBallSpawner __instance)
        {
            ghosts.Add(__instance);
            next = 0f;
        }
    }

    internal static void Reset()
    {
        // (The spawners are kept: a map's things may wake before its climb starts.)
        Flights.Clear();
        climbs.Clear();
        next = 0f;
    }

    /// <summary>The Gloom a scout is in, as something to know it by: the next one of a Builder's chain is another (null: in none).</summary>
    internal static object Gloom(Character scout) => scout != null && climbs.TryGetValue(scout, out Climb climb) ? climb : null;

    /// <summary>Whether a scout has reached the stairs and not come into the sleepy fog since.</summary>
    internal static bool Reached(Character scout) => scout != null && climbs.TryGetValue(scout, out Climb climb) && climb.reached;

    internal static void Tick()
    {
        if (!Rules.Enabled(Lvl.Hazards) && !Rules.Enabled(Lvl.ExtremeWeather) || !Map.InGloom)
        {
            climbs.Clear();
            return;
        }
        // As a Gloom wakes, and now and then for one whose stairs are not there yet.
        if (Time.time >= next)
        {
            next = Time.time + LookAgain;
            Look();
        }
        float surface = GloomUpperFog.SleepyFogSurface;
        foreach (Character scout in Character.AllCharacters)
        {
            if (scout == null || scout.isBot)
            {
                continue;
            }
            // (The next Gloom of a Builder's chain starts anew: its fog lies at another height.)
            if (!climbs.TryGetValue(scout, out Climb climb) || Mathf.Abs(climb.surface - surface) > 5f)
            {
                climbs[scout] = climb = new Climb { surface = surface };
            }
            Follow(climb, scout.Center, surface);
        }
    }

    private static void Follow(Climb climb, Vector3 at, float surface)
    {
        bool there = There(at, surface), inFog = at.y < surface;
        if (!climb.reached)
        {
            // From beside them, or out of the fog on them.
            climb.reached = there && (!climb.there || !inFog);
            climb.over = false;
        }
        else
        {
            climb.over |= at.y > surface + Over;
            climb.reached = at.y > surface - (there ? Under : 0f) || there && !climb.over;
        }
        climb.there = there;
    }

    /// <summary>On the stairs that rise out of this fog, or in the temple beyond them.</summary>
    private static bool There(Vector3 at, float surface)
    {
        if (at.y < surface - Deep)
        {
            return false;
        }
        foreach (Flight flight in Flights)
        {
            if (flight.steps == null || !flight.steps.gameObject.activeInHierarchy)
            {
                continue;
            }
            Vector3 low = flight.box.min, high = flight.box.max, spot = flight.temple.InverseTransformPoint(at);
            float fog = flight.temple.InverseTransformPoint(new Vector3(at.x, surface, at.z)).y;
            if (fog < low.y || fog > high.y || spot.z < low.z + Buried - Beside)
            {
                continue;
            }
            if (spot.z <= high.z ? spot.x > low.x - Beside && spot.x < high.x + Beside : spot.z < high.z + TempleDeep && Mathf.Abs(spot.x - flight.box.center.x) < TempleWide)
            {
                return true;
            }
        }
        return false;
    }

    /// <summary>Every Gloom has one spawner for its big ghost; the stairs stand under the same root.</summary>
    private static void Look()
    {
        Flights.RemoveAll(f => f.steps == null);
        ghosts.RemoveAll(g => g == null);
        if (Flights.Count >= ghosts.Count)
        {
            return;
        }
        foreach (GhostBallSpawner spawner in ghosts)
        {
            Transform steps = null;
            for (Transform root = spawner.transform.parent; root != null && steps == null; root = root.parent)
            {
                steps = root.Find(Path);
            }
            if (steps != null && !Flights.Any(f => f.steps == steps) && steps.TryGetComponent(out MeshCollider solid) && solid.sharedMesh != null)
            {
                Bounds shape = solid.sharedMesh.bounds;
                Bounds box = new Bounds(steps.parent.InverseTransformPoint(steps.TransformPoint(shape.center)), Vector3.zero);
                for (int corner = 0; corner < 8; corner++)
                {
                    Vector3 side = new Vector3((corner & 1) * 2 - 1, (corner & 2) - 1, (corner & 4) / 2 - 1);
                    box.Encapsulate(steps.parent.InverseTransformPoint(steps.TransformPoint(shape.center + Vector3.Scale(shape.extents, side))));
                }
                Flights.Add(new Flight { temple = steps.parent, steps = steps, box = box });
            }
        }
    }
}
