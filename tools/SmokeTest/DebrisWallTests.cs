using System.Collections;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using Photon.Pun;
using UltimateAscent.Core;
using UltimateAscent.Features;
using UnityEngine;
using Kind = UltimateAscent.Features.WindDebris.Kind;

namespace UltimateAscent.SmokeTest;

/// <summary>
/// The wind's debris against the map's own walls round a scout, near and far: no piece goes through anything solid on
/// its way (a step of its flight crossing a surface, from either side), a wall far upwind or one past the scout
/// included; and outside the Roots a quarter of the needles come at the scout.
/// </summary>
internal sealed partial class Runner
{
    /// <summary>A step of a piece's flight that crossed something solid.</summary>
    private sealed class Crossing
    {
        internal Kind kind;
        internal string what;
        internal bool fromBehind;
        internal float fromScout;
        internal float fromStart;
        internal float startFromScout;
        internal bool beforeScout;
    }

    private static class DebrisWatch
    {
        internal static bool On;
        internal static readonly Dictionary<WindDebris.Piece, Vector3> before = new Dictionary<WindDebris.Piece, Vector3>();
        internal static readonly Dictionary<WindDebris.Piece, Vector3> starts = new Dictionary<WindDebris.Piece, Vector3>();
        internal static readonly HashSet<WindDebris.Piece> crossed = new HashSet<WindDebris.Piece>();
        internal static readonly List<Crossing> crossings = new List<Crossing>();
        internal static int seen;
    }

    [HarmonyPatch(typeof(WindDebris), "Move")]
    private static class DebrisWatchMove
    {
        private static void Prefix()
        {
            if (!DebrisWatch.On)
            {
                return;
            }
            DebrisWatch.before.Clear();
            foreach (WindDebris.Piece piece in WindDebris.pieces)
            {
                if (piece.seen || piece.landedAt >= 0f)
                {
                    continue;
                }
                if (!DebrisWatch.starts.ContainsKey(piece))
                {
                    DebrisWatch.starts[piece] = piece.at;
                    DebrisWatch.seen++;
                }
                DebrisWatch.before[piece] = piece.at;
            }
        }

        private static void Postfix()
        {
            if (!DebrisWatch.On)
            {
                return;
            }
            Character scout = Character.localCharacter;
            bool backs = Physics.queriesHitBackfaces;
            try
            {
                Physics.queriesHitBackfaces = true;
                foreach (WindDebris.Piece piece in WindDebris.pieces)
                {
                    if (piece.seen || piece.landedAt >= 0f || DebrisWatch.crossed.Contains(piece) || !DebrisWatch.before.TryGetValue(piece, out Vector3 from))
                    {
                        continue;
                    }
                    Vector3 to = piece.at;
                    Vector3 step = to - from;
                    if (step.sqrMagnitude < 1e-6f)
                    {
                        continue;
                    }
                    RaycastHit[] hits = Physics.RaycastAll(from, step.normalized, step.magnitude, HelperFunctions.AllPhysicalExceptCharacter, QueryTriggerInteraction.Ignore);
                    foreach (RaycastHit hit in hits.OrderBy(h => h.distance))
                    {
                        if (hit.collider == null || Map.IsFogWall(hit.collider) || hit.collider.GetComponentInParent<Item>() != null)
                        {
                            continue;
                        }
                        Vector3 start = DebrisWatch.starts.TryGetValue(piece, out Vector3 s) ? s : from;
                        Transform t = hit.collider.transform;
                        string what = t.name + (t.parent != null ? " < " + t.parent.name + (t.parent.parent != null ? " < " + t.parent.parent.name : "") : "")
                            + $" ({hit.collider.GetType().Name}, layer {LayerMask.LayerToName(hit.collider.gameObject.layer)})";
                        DebrisWatch.crossed.Add(piece);
                        DebrisWatch.crossings.Add(new Crossing
                        {
                            kind = piece.kind,
                            what = what,
                            fromBehind = Vector3.Dot(hit.normal, step) > 0f,
                            fromScout = scout != null ? Vector3.Distance(hit.point, scout.Center) : -1f,
                            fromStart = Vector3.Distance(hit.point, start),
                            startFromScout = scout != null ? Vector3.Distance(start, scout.Center) : -1f,
                            beforeScout = scout != null && Vector3.Dot(hit.point - scout.Center, step) < 0f,
                        });
                        break;
                    }
                }
            }
            finally
            {
                Physics.queriesHitBackfaces = backs;
            }
        }
    }

    /// <summary>The nearest surface (either side) a wind blowing along <paramref name="wind"/> meets upwind of this eye, at two heights; infinity if none within 34 m.</summary>
    private static float WallUpwind(Vector3 eye, Vector3 wind)
    {
        bool backs = Physics.queriesHitBackfaces;
        try
        {
            Physics.queriesHitBackfaces = true;
            float nearest = float.PositiveInfinity;
            foreach (float lift in new[] { -0.8f, 0.6f })
            {
                if (Physics.Raycast(eye + Vector3.up * lift, -wind, out RaycastHit hit, 34f, HelperFunctions.AllPhysicalExceptCharacter, QueryTriggerInteraction.Ignore) && !Map.IsFogWall(hit.collider))
                {
                    nearest = Mathf.Min(nearest, hit.distance);
                }
            }
            return nearest;
        }
        finally
        {
            Physics.queriesHitBackfaces = backs;
        }
    }

    private IEnumerator DebrisWallChecks()
    {
        if (!Rules.Enabled(Lvl.ExtremeWeather))
        {
            Info("the wind's debris against walls is skipped", $"testing ascent {target}; the debris comes from ascent 18");
            yield break;
        }
        Character local = Local;
        WindChillZone zone = RootsWind.instance != null ? RootsWind.instance.windZone : null;
        if (Map.CurrentPlace != Place.Roots && zone != null)
        {
            // Outside the Roots (where only ascent 25's wind blows): needles sent at the scout where they stand, the
            // storm's direction set for it (ascent 25's phases turn the storm on and off, not a toggle; the share goes by
            // where the scout is).
            Place place = Map.CurrentPlace;
            Vector3 wind = Vector3.Lerp(Vector3.right, Vector3.forward, 0.2f).normalized;
            Vector3 blewFrom = zone.currentWindDirection;
            zone.currentWindDirection = wind;
            WindDebris.OnlySent = true;
            Protect(true);
            int sentBefore = WindDebris.Sent[0], passedBefore = WindDebris.PassedBy[0];
            int shoreInsideBefore = WindDebris.StartsInside, solidBefore = WindDebris.StartsInSolid, backsBefore = WindDebris.BacksPastScout;
            int tried = 0;
            string state = $"needles in the air {WindDebris.Needles}, others {WindDebris.Others}; the zone's wind {zone.currentWindDirection:F2} on {zone.windActive}, active {zone.isActiveAndEnabled}";
            try
            {
                int sticksBefore = WindDebris.Sent[1];
                bool stick = WindDebris.Send(local, zone, Kind.Stick, null);
                bool aimed = WindDebris.Send(local, zone, Kind.Needle, local.Center);
                state += $"; a stick sent {stick}, a needle aimed at the scout sent {aimed} (needles sent {WindDebris.Sent[0] - sentBefore})";
                sentBefore = WindDebris.Sent[0];
                passedBefore = WindDebris.PassedBy[0];
                for (int i = 0; i < 400 && WindDebris.Sent[0] - sentBefore < 240; i++)
                {
                    tried++;
                    WindDebris.Send(local, zone, Kind.Needle, null);
                    if (i % 4 == 3)
                    {
                        yield return null;
                    }
                }
            }
            finally
            {
                zone.currentWindDirection = blewFrom;
                WindDebris.OnlySent = false;
            }
            yield return new WaitForSeconds(3f);
            ClearStatuses(Afflictions);
            TidyThorns();
            Protect(true);
            int sent = WindDebris.Sent[0] - sentBefore, passed = WindDebris.PassedBy[0] - passedBefore;
            float at = 1f - passed / (float)Mathf.Max(sent, 1);
            Check("outside the Roots 25% of the wind's needles fly at the scout, 75% past them (in the Roots 35%) (25)",
                place != Place.Roots && sent >= 150 && Mathf.Abs(at - (1f - WindDebris.PassingShareOutside)) <= 0.08f
                    && Mathf.Approximately(WindDebris.NeedlesPassing(true), 0.65f) && Mathf.Approximately(WindDebris.NeedlesPassing(false), 0.75f),
                $"in the {place} at {local.Center:F0} (the wind {wind:F1}): {sent} needles sent ({tried} tried), {sent - passed} at the scout ({at:P0}), {passed} past them; "
                + $"places turned down as in something solid {WindDebris.StartsInSolid - solidBefore}, as their way to the scout comes out of something {WindDebris.StartsInside - shoreInsideBefore}; "
                + $"sent to stop at the back of something past the scout {WindDebris.BacksPastScout - backsBefore}; {state}; the shares flying past: the Roots {WindDebris.NeedlesPassing(true):P0}, outside them {WindDebris.NeedlesPassing(false):P0}");
        }
        // (Another step may have left the scout out over the sea.)
        if (Map.CurrentPlace != Place.Roots || !Physics.Raycast(local.Center + Vector3.up * 2f, Vector3.down, 60f, HelperFunctions.terrainMapMask, QueryTriggerInteraction.Ignore))
        {
            MapHandler.JumpToSegment(Segment.Tropics);
            yield return new WaitForSeconds(8f);
        }
        zone = RootsWind.instance != null ? RootsWind.instance.windZone : null;
        if (Map.CurrentPlace != Place.Roots || zone == null)
        {
            Info("the Roots wind's debris against walls is skipped", $"no Roots storm here ({Map.CurrentPlace}); run with -Biome R");
            yield break;
        }
        Bounds storm = zone.windZoneBounds;
        // Spots on the ground inside the storm, each with the wind from 8 sides: the nearest land upwind, near and far.
        List<(Vector3 spot, Vector3 wind, float wall)> found = new List<(Vector3, Vector3, float)>();
        System.Random dice = new System.Random(18);
        int noGround = 0, steep = 0, outside = 0, cramped = 0;
        for (int tries = 0; tries < 600 && found.Count < 400; tries++)
        {
            // From high over the storm down: the first land under it, then on down through anything that is not ground.
            // Round the scout (the storm's bounds cover the whole map): within 120 m, from 150 m over them down.
            Vector2 off = new Vector2((float)dice.NextDouble() * 2f - 1f, (float)dice.NextDouble() * 2f - 1f) * 120f;
            Vector3 probe = local.Center + new Vector3(off.x, 150f, off.y);
            RaycastHit[] downs = Physics.RaycastAll(probe, Vector3.down, 400f, HelperFunctions.terrainMapMask, QueryTriggerInteraction.Ignore).OrderBy(h => h.distance).ToArray();
            if (downs.Length == 0)
            {
                noGround++;
                continue;
            }
            RaycastHit ground = downs.FirstOrDefault(h => h.normal.y >= 0.8f && storm.Contains(h.point + Vector3.up * 1.5f));
            if (ground.collider == null)
            {
                if (downs.Any(h => h.normal.y >= 0.8f))
                {
                    outside++;
                }
                else
                {
                    steep++;
                }
                continue;
            }
            Vector3 eye = ground.point + Vector3.up * 1.5f;
            if (Physics.CheckCapsule(ground.point + Vector3.up * 0.5f, ground.point + Vector3.up * 1.8f, 0.35f, HelperFunctions.AllPhysicalExceptCharacter))
            {
                cramped++;
                continue;
            }
            for (int side = 0; side < 8; side++)
            {
                Vector3 wind = Quaternion.Euler(0f, side * 45f + 10f, 0f) * Vector3.forward;
                found.Add((ground.point, wind, WallUpwind(eye, wind)));
            }
        }
        List<(Vector3 spot, Vector3 wind, float wall)> picked = new List<(Vector3, Vector3, float)>();
        foreach ((float least, float most, int count) band in new[] { (0f, 0f, 2), (4f, 10f, 3), (10f, 18f, 3), (18f, 26f, 4), (26f, 34f, 3) })
        {
            IEnumerable<(Vector3 spot, Vector3 wind, float wall)> inBand = band.most == 0f
                ? found.Where(f => float.IsInfinity(f.wall))
                : found.Where(f => f.wall >= band.least && f.wall < band.most);
            foreach ((Vector3 spot, Vector3 wind, float wall) one in inBand)
            {
                if (picked.Count(p => p.wall >= band.least && (band.most == 0f ? float.IsInfinity(p.wall) : p.wall < band.most)) >= band.count)
                {
                    break;
                }
                if (picked.All(p => Vector3.Distance(p.spot, one.spot) > 8f))
                {
                    picked.Add(one);
                }
            }
        }
        Info("the spots in the Roots storm", $"the storm {storm.center:F0} size {storm.size:F0}; tries without land {noGround}, only steep {steep}, level only outside the storm {outside}, cramped {cramped}; "
            + $"{found.Count} spot-and-wind pairs looked at; picked {picked.Count}: "
            + string.Join("; ", picked.Select(p => $"{p.spot:F0} wind {p.wind:F1}, land upwind {(float.IsInfinity(p.wall) ? "none within 34 m" : p.wall.ToString("0.0") + " m")}")));

        // Kept safe: what is looked at is where the debris flies, not what it does to the scout.
        Protect(true);
        WindDebris.OnlySent = true;
        Harmony watching = new Harmony("UltimateAscent.SmokeTest.debriswall");
        watching.CreateClassProcessor(typeof(DebrisWatchMove)).Patch();
        DebrisWatch.crossings.Clear();
        DebrisWatch.crossed.Clear();
        DebrisWatch.starts.Clear();
        DebrisWatch.seen = 0;
        int insideBefore = WindDebris.StartsInside;
        int needlesBefore = WindDebris.Sent[0], needlesPassedBefore = WindDebris.PassedBy[0];
        int solidAllBefore = WindDebris.StartsInSolid, backsAllBefore = WindDebris.BacksPastScout;
        int farSpotsSent = 0, stood = 0;
        int[] sentByKind = new int[4], triedByKind = new int[4];
        try
        {
            foreach ((Vector3 spot, Vector3 wind, float wall) one in picked)
            {
                zone.RPCA_ToggleWind(true, one.wind, 100000f);
                local.photonView.RPC("WarpPlayerRPC", RpcTarget.All, one.spot + Vector3.up * 1.2f, false);
                yield return new WaitForSeconds(2f);
                ClearStatuses(Afflictions);
                // A scout who slid a few metres down a slope still has the same land upwind.
                if (local.data.dead || Vector3.Distance(local.Center, one.spot) > 6f)
                {
                    Info("a spot the scout did not stay on is left out", $"{one.spot:F0}; the scout at {local.Center:F0}, dead {local.data.dead}");
                    continue;
                }
                stood++;
                int crossedBefore = DebrisWatch.crossings.Count;
                int seenBefore = DebrisWatch.seen;
                int startsInside = WindDebris.StartsInside;
                int sent = 0, refused = 0;
                DebrisWatch.On = true;
                for (int i = 0; i < 60; i++)
                {
                    Kind kind = i % 10 == 3 ? Kind.Stick : i % 10 == 7 ? Kind.Rock : i % 10 == 9 ? Kind.Branch : Kind.Needle;
                    triedByKind[(int)kind]++;
                    if (WindDebris.Send(local, zone, kind, null))
                    {
                        sent++;
                        sentByKind[(int)kind]++;
                    }
                    else
                    {
                        refused++;
                    }
                    yield return new WaitForSeconds(0.06f);
                }
                yield return new WaitForSeconds(4f);
                DebrisWatch.On = false;
                farSpotsSent += !float.IsInfinity(one.wall) && one.wall >= 18f ? sent : 0;
                List<Crossing> here = DebrisWatch.crossings.Skip(crossedBefore).ToList();
                Info($"debris with the land {(float.IsInfinity(one.wall) ? "nowhere within 34 m" : one.wall.ToString("0.0") + " m")} upwind (exposed {zone.windPlayerFactor:0.00})",
                    $"at {local.Center:F0}; sent {sent} (refused {refused}, places turned down as inside the land {WindDebris.StartsInside - startsInside}); "
                    + $"crossed something solid: {here.Count}"
                    + (here.Count > 0 ? ": " + string.Join("; ", here.GroupBy(c => c.what).Select(g => $"{g.Count()}x {g.Key}, from behind {g.Count(c => c.fromBehind)}, before reaching the scout {g.Count(c => c.beforeScout)}, "
                        + $"{g.Min(c => c.fromScout):0.0}-{g.Max(c => c.fromScout):0.0} m from the scout, {g.Min(c => c.fromStart):0.0}-{g.Max(c => c.fromStart):0.0} m from where they set off "
                        + $"({g.Min(c => c.startFromScout):0}-{g.Max(c => c.startFromScout):0} m out), kinds {string.Join("/", g.Select(c => c.kind).Distinct())}")) : ""));
                if (here.Count > 0)
                {
                    LookAtPoint(local, local.Center - one.wind * 10f);
                    yield return new WaitForSeconds(0.3f);
                    Screenshot($"debris-wall-{picked.IndexOf(one)}");
                }
            }
            int total = DebrisWatch.crossings.Count;
            int needles = WindDebris.Sent[0] - needlesBefore, needlesPassed = WindDebris.PassedBy[0] - needlesPassedBefore;
            Check("the Roots wind's debris goes through nothing solid on its way: no wall near the scout, none far upwind and none past them (18)",
                total == 0 && DebrisWatch.seen >= 300 && farSpotsSent >= 60 && stood >= 8,
                $"{total} of {DebrisWatch.seen} pieces watched at {stood} spots the scout stood on (of {picked.Count}) went through something (from behind {DebrisWatch.crossings.Count(c => c.fromBehind)}, before reaching the scout {DebrisWatch.crossings.Count(c => c.beforeScout)}); "
                + $"sent at spots with the land 18-34 m upwind {farSpotsSent}; places turned down as their way to the scout would come out of something {WindDebris.StartsInside - insideBefore}, as in something solid {WindDebris.StartsInSolid - solidAllBefore}; "
                + $"sent to stop at the back of something past the scout {WindDebris.BacksPastScout - backsAllBefore}; sent of tried: needles {sentByKind[0]}/{triedByKind[0]}, sticks {sentByKind[1]}/{triedByKind[1]}, branches {sentByKind[2]}/{triedByKind[2]}, rocks {sentByKind[3]}/{triedByKind[3]}; "
                + $"in the Roots {needles - needlesPassed} of {needles} needles at the scout ({(needles - needlesPassed) / (float)Mathf.Max(needles, 1):P0})");
        }
        finally
        {
            DebrisWatch.On = false;
            watching.UnpatchSelf();
            WindDebris.OnlySent = false;
            zone.RPCA_ToggleWind(false, Vector3.forward, 100000f);
            ClearStatuses(Afflictions);
            TidyThorns();
            Protect(true);
        }
    }
}
