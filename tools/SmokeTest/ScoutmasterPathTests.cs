using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using Photon.Pun;
using UltimateAscent.Core;
using UltimateAscent.Features;
using UnityEngine;

namespace UltimateAscent.SmokeTest;

/// <summary>The Scoutmaster walking round what stands between him and a scout who stands still (smround, 17).</summary>
internal sealed partial class Runner
{
    /// <summary>Only the two walls of the test stage, with what he does on the way every half second (smwalls, only when asked).</summary>
    private static bool wallsOnly;

    private IEnumerator ScoutmasterWallCheck()
    {
        wallsOnly = true;
        yield return ScoutmasterPathCheck();
        wallsOnly = false;
    }

    private IEnumerator ScoutmasterPathCheck()
    {
        Character local = Local;
        if (!Scoutmaster.GetPrimaryScoutmaster(out Scoutmaster scoutmaster))
        {
            Info("the Scoutmaster's walk round things is skipped", "no Scoutmaster here");
            yield break;
        }
        Protect(true);
        yield return UntilUp(local);
        Vector3 home = GroundUnder(local.Center);
        Harmony keep = KeepHisTarget();
        List<GameObject> stage = new List<GameObject>();
        try
        {
            // A dead end: he stands in it, the scout behind its back wall; its walls lean out at the top, no climbing over.
            GameObject floor = RouteFloor(local.Center, out Vector3 ground);
            if (floor == null)
            {
                Fail("room for the Scoutmaster's walls (24 × 22 m)");
            }
            else
            {
                stage.Add(floor);
                foreach (string shape in new[] { "a wall 9 m wide", "a dead end 9 m wide and 6 m deep" })
                {
                    List<GameObject> walls = new List<GameObject>
                    {
                        RouteBlock("Back", ground + new Vector3(1f, 2.25f, 3f), new Vector3(9f, 4.5f, 0.5f)),
                        RouteBlock("BackLip", ground + new Vector3(1f, 4.75f, 3f), new Vector3(12f, 0.5f, 4f)),
                    };
                    if (shape.Contains("dead end"))
                    {
                        foreach (float side in new[] { -3.5f, 5.5f })
                        {
                            walls.Add(RouteBlock("Side", ground + new Vector3(side, 2.25f, 0f), new Vector3(0.5f, 4.5f, 6f)));
                            walls.Add(RouteBlock("SideLip", ground + new Vector3(side, 4.75f, -1f), new Vector3(4f, 0.5f, 8f)));
                        }
                    }
                    Vector3 his = ground + new Vector3(1f, 0f, 0.5f);
                    Vector3 theirs = ground + new Vector3(1f, 0f, 8f);
                    float[] before = new float[1], after = new float[1];
                    string[] how = new string[2];
                    yield return AfterAStillScout(scoutmaster, his, theirs, false, 15f, before, how, null);
                    yield return AfterAStillScout(scoutmaster, his, theirs, true, 25f, after, how, $"wall-{walls.Count}");
                    Check($"the Scoutmaster gets round {shape} to a scout standing still behind it (17)", before[0] < 0f && after[0] >= 0f,
                        $"without his paths {(before[0] >= 0f ? $"got them in {before[0]:0} s" : $"not in 15 s ({how[0]})")}; with them {(after[0] >= 0f ? $"got them in {after[0]:0} s" : "not in 25 s")} ({how[1]})");
                    foreach (GameObject wall in walls)
                    {
                        UnityEngine.Object.Destroy(wall);
                    }
                    yield return null;
                }
                UnityEngine.Object.Destroy(floor);
                yield return null;
            }

            if (wallsOnly)
            {
                yield break;
            }
            // The map's own things: spots 7 to 14 m apart with something between them.
            int stuck = 0, freed = 0, fine = 0, tried = 0, cut = 0;
            List<string> left = new List<string>();
            A17_ScoutmasterRoutes.MostLookedAt = 0;
            A17_ScoutmasterRoutes.MostMilliseconds = 0;
            Collider wreck = UnityEngine.Object.FindObjectsByType<Collider>(FindObjectsSortMode.None).FirstOrDefault(c => PathOf(c.transform, 3).Contains("crashed plane"));
            List<(Vector3 his, Vector3 theirs, string between)> spots = wreck != null ? Behind(wreck.bounds.center, 8, 25f, "crashed plane") : new List<(Vector3, Vector3, string)>();
            spots.AddRange(Behind(home, 8));
            for (int part = 0; part < 2; part++)
            {
            if (part == 1)
            {
                MapHandler.JumpToSegment(Segment.Tropics);
                yield return Until("the next part", 25f, () => !local.warping && Map.CurrentSegment == Segment.Tropics);
                yield return new WaitForSeconds(4f);
                home = GroundUnder(local.Center);
                spots = Behind(home, 8);
            }
            foreach ((Vector3 his, Vector3 theirs, string between) in spots)
            {
                tried++;
                float[] before = new float[1], after = new float[1];
                string[] how = new string[2];
                yield return AfterAStillScout(scoutmaster, his, theirs, false, 12f, before, how, null);
                if (before[0] >= 0f)
                {
                    fine++;
                    continue;
                }
                stuck++;
                yield return AfterAStillScout(scoutmaster, his, theirs, true, 25f, after, how, $"round-{stuck}");
                string way = after[0] >= 0f ? "" : $"; from him to them over the ground: {A17_ScoutmasterRoutes.AnyWay(scoutmaster.character, his, theirs)}, from them to him: {A17_ScoutmasterRoutes.AnyWay(scoutmaster.character, theirs, his)}";
                cut += way.Contains("them over the ground: none") ? 1 : 0;
                Info($"{(after[0] >= 0f ? "got round" : "NOT round")} {between}", $"{Vector3.Distance(his, theirs):0.0} m apart, the scout {theirs.y - his.y:0.0} m higher; the old way not in 12 s ({how[0]}); now {(after[0] >= 0f ? $"got them in {after[0]:0} s" : "not in 25 s")} ({how[1]}){way}");
                if (after[0] >= 0f)
                {
                    freed++;
                }
                else
                {
                    left.Add($"{Map.CurrentPlace}: {between}");
                }
            }
            }
            Check("the Scoutmaster gets round the map's own rocks and things to a scout standing still behind them (17)", tried >= 6 && freed >= (stuck - cut) * 0.8f,
                $"{tried} places: {fine} he got to the old way too; of the {stuck} where he pushed on for 12 s he now gets to {freed} ({cut} cut off: no way there over the ground at all); not: {(left.Count > 0 ? string.Join(" | ", left) : "none")}; most places a search looked at {A17_ScoutmasterRoutes.MostLookedAt}, at most {A17_ScoutmasterRoutes.MostMilliseconds:0.00} ms in a frame");
        }
        finally
        {
            A17_ScoutmasterRoutes.FindsPaths = true;
            keep.UnpatchSelf();
            foreach (GameObject block in stage.Where(b => b != null))
            {
                UnityEngine.Object.Destroy(block);
            }
            scoutmaster.targetForcedUntil = 0f;
            scoutmaster.SetCurrentTarget(null);
            local.photonView.RPC("WarpPlayerRPC", RpcTarget.All, home + Vector3.up * 1.2f, false);
            ClearStatuses(Afflictions);
            Protect(false);
        }
        yield return new WaitForSeconds(2f);
    }

    /// <summary>Two spots on open ground with something of the map's between them at chest height.</summary>
    private static List<(Vector3 his, Vector3 theirs, string between)> Behind(Vector3 around, int most, float reach = 90f, string only = null)
    {
        WaterZone[] water = UnityEngine.Object.FindObjectsByType<WaterZone>(FindObjectsSortMode.None);
        UnityEngine.Random.State was = UnityEngine.Random.state;
        UnityEngine.Random.InitState(17);
        List<(Vector3 his, Vector3 theirs, string between)> found = new List<(Vector3, Vector3, string)>();
        bool Spot(Vector3 at, out Vector3 ground)
        {
            ground = default;
            if (!Physics.Raycast(at + Vector3.up * 12f, Vector3.down, out RaycastHit hit, 24f, HelperFunctions.terrainMapMask) || hit.normal.y < 0.85f
                || Physics.CheckCapsule(hit.point + Vector3.up * 1.1f, hit.point + Vector3.up * 2.4f, 0.7f, HelperFunctions.terrainMapMask) || GroundItems.InWater(hit.point + Vector3.up * 0.5f, water))
            {
                return false;
            }
            ground = hit.point;
            return true;
        }
        for (int i = 0; i < 24000 && found.Count < most; i++)
        {
            Vector2 at = UnityEngine.Random.insideUnitCircle * reach;
            if (!Spot(around + new Vector3(at.x, 0f, at.y), out Vector3 theirs) || found.Any(f => Vector3.Distance(f.theirs, theirs) < 7f))
            {
                continue;
            }
            Vector3 off = Quaternion.Euler(0f, UnityEngine.Random.value * 360f, 0f) * Vector3.forward * UnityEngine.Random.Range(7f, 14f);
            if (!Spot(theirs + off, out Vector3 his) || Mathf.Abs(his.y - theirs.y) > 3f
                || !Physics.Linecast(his + Vector3.up * 1.2f, theirs + Vector3.up * 1.2f, out RaycastHit wall, HelperFunctions.terrainMapMask))
            {
                continue;
            }
            if (only != null && !PathOf(wall.collider.transform, 3).Contains(only))
            {
                continue;
            }
            // Hard ones first (two thirds of the tries): tall as well, or leaning out over him.
            bool hard = Physics.Linecast(his + Vector3.up * 3.5f, theirs + Vector3.up * 3.5f, HelperFunctions.terrainMapMask)
                && (wall.normal.y < -0.1f || Physics.Linecast(his + Vector3.up * 6f, theirs + Vector3.up * 6f, HelperFunctions.terrainMapMask));
            if (!hard && i < 16000)
            {
                continue;
            }
            found.Add((his, theirs, (hard ? "(tall or leaning out) " : "") + PathOf(wall.collider.transform, 3)));
        }
        UnityEngine.Random.state = was;
        return found;
    }

    /// <summary>The Scoutmaster sent from one spot after the scout standing still at another: how long until he has them (-1: not in that time).</summary>
    private IEnumerator AfterAStillScout(Scoutmaster scoutmaster, Vector3 his, Vector3 theirs, bool paths, float seconds, float[] took, string[] how, string picture)
    {
        Character local = Local;
        Character him = scoutmaster.character;
        took[0] = -1f;
        A17_ScoutmasterRoutes.FindsPaths = paths;
        scoutmaster.targetForcedUntil = 0f;
        scoutmaster.SetCurrentTarget(null);
        yield return UntilUp(local);
        local.photonView.RPC("WarpPlayerRPC", RpcTarget.All, theirs + Vector3.up * 1.1f, false);
        him.photonView.RPC("WarpPlayerRPC", RpcTarget.All, his + Vector3.up * 1.2f, false);
        for (float until = Time.time + 2.5f; Time.time < until;)
        {
            scoutmaster.chillForSeconds = 0.5f;
            scoutmaster.tpCounter = 0f;
            yield return null;
        }
        scoutmaster.chillForSeconds = 0f;
        int walks = A17_ScoutmasterRoutes.Paths;
        float began = Time.time, nearest = float.MaxValue, went = 0f;
        Vector3 last = him.Center;
        bool shot = false;
        float nextSample = 0f;
        List<string> samples = new List<string>();
        scoutmaster.SetCurrentTarget(local, 120f);
        while (Time.time - began < seconds)
        {
            scoutmaster.targetHasSeenMeCounter = Mathf.Max(scoutmaster.targetHasSeenMeCounter, 2f);
            scoutmaster.tpCounter = 0f;
            scoutmaster.sinceSeenTarget = 0f;
            yield return null;
            if (wallsOnly && paths && Time.time >= nextSample)
            {
                nextSample = Time.time + 0.5f;
                Vector3 at = him.Center - his, v = him.data.avarageVelocity, look = him.data.lookDirection_Flat;
                samples.Add($"{Time.time - began:0.0}s at ({at.x:0.0},{at.y:0.0},{at.z:0.0}) v ({v.x:0.0},{v.y:0.0},{v.z:0.0}) looks ({look.x:0.0},{look.z:0.0}) in {him.input.movementInput.y:0}{(him.input.sprintIsPressed ? " sprint" : "")}{(him.data.isGrounded ? " grounded" : "")}{(him.data.isJumping ? " jumping" : "")}{(him.data.isClimbing ? " climbing" : "")}{(scoutmaster.animVars.reaching ? " ARM OUT" : "")} stamina {him.data.currentStamina:0.00} control {him.data.currentRagdollControll:0.0}{(him.data.fallSeconds > 0f ? $" fallen {him.data.fallSeconds:0.0}" : "")} to {A17_ScoutmasterRoutes.Heading(scoutmaster) - his:F1}");
            }
            nearest = Mathf.Min(nearest, Vector3.Distance(him.Center, local.Center));
            if (Vector3.Distance(him.Center, last) > 0.5f)
            {
                went += Vector3.Distance(him.Center, last);
                last = him.Center;
            }
            if (local.data.grabbingPlayer == him)
            {
                took[0] = Time.time - began;
                break;
            }
            if (picture != null && !shot && Time.time - began > 18f)
            {
                shot = true;
                yield return ClownPicture(him.Center, $"sm-{picture}");
            }
        }
        string trail = paths ? "; " + string.Join(" | ", A17_ScoutmasterRoutes.Trail.Where(e => e.time >= began).Select(e => $"{e.time - began:0}s {e.what}")) : "";
        if (samples.Count > 0)
        {
            Info("on the way", string.Join("\n      ", samples));
        }
        how[paths ? 1 : 0] = $"nearest {nearest:0.0} m, walked {went:0} m{(paths ? $", {A17_ScoutmasterRoutes.Paths - walks} path(s)" : "")}{trail}";
        scoutmaster.targetForcedUntil = 0f;
        scoutmaster.SetCurrentTarget(null);
        for (float until = Time.time + 5f; Time.time < until && local.data.grabbingPlayer != null;)
        {
            yield return null;
        }
        yield return UntilUp(local);
        ClearStatuses(Afflictions);
    }
}
