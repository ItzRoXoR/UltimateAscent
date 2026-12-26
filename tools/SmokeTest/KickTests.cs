using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using Photon.Pun;
using UltimateAscent.Core;
using UltimateAscent.Features;
using UnityEngine;
using Zorro.Core;

namespace UltimateAscent.SmokeTest;

/// <summary>Crabs put back at their spots, and kicks (the game's, with Helping Hand set to Kick) on crabs and snakes.</summary>
internal sealed partial class Runner
{
    private static float pressReachUntil;

    /// <summary>While a kick check runs: the reach button (the right mouse button) held as the check says.</summary>
    private static void ReachInput(CharacterInput __instance)
    {
        Character local = Character.localCharacter;
        if (local != null && local.input == __instance && Time.time < pressReachUntil)
        {
            __instance.useSecondaryIsPressed = true;
        }
    }

    /// <summary>Helping Hand set to Kick for this run, in memory only, and the reach button the check's; undone by what it returns.</summary>
    private static Action KickMode()
    {
        RunSettings.RunSetting hand = RunSettings.defaultRunSettings[nameof(RunSettings.SETTINGTYPE.HelpingHand)];
        int was = hand.currentValue;
        hand.currentValue = 1;
        Harmony keys = new Harmony("UltimateAscent.SmokeTest.Reach");
        keys.Patch(AccessTools.Method(typeof(CharacterInput), "Sample"), postfix: new HarmonyMethod(typeof(Runner), nameof(ReachInput)));
        return () =>
        {
            hand.currentValue = was;
            pressReachUntil = 0f;
            keys.UnpatchSelf();
        };
    }

    /// <summary>Puts a crab at a spot as the game spawns it there (just above it, falling), the spot its own.</summary>
    private static void StayAt(BeachCrab crab, Vector3 spot)
    {
        crab.sleeping = false;
        crab.UpdateSleeping();
        crab.startPos = spot + Vector3.up * 0.1f;
        crab.startUp = Vector3.up;
        crab.lastPos = crab.startPos;
        crab.rig.linearVelocity = crab.rig.angularVelocity = Vector3.zero;
        crab.rig.position = crab.transform.position = crab.startPos;
        crab.transform.rotation = Quaternion.Euler(0f, UnityEngine.Random.Range(0f, 360f), 0f);
        crab.mobState = Mob.MobState.RigidbodyControlled;
        crab.homeLooked = false;
        crab.GetNewPatrolPos();
    }

    /// <summary>Open ground near a spot to stand on, with this much of it ahead, about level.</summary>
    private static bool KickStage(Vector3 near, float ahead, Func<Vector3, bool> fits, out Vector3 at, out Vector3 way)
    {
        at = way = Vector3.zero;
        for (int tries = 0; tries < 60; tries++)
        {
            Vector3 probe = near + Quaternion.Euler(0f, UnityEngine.Random.Range(0f, 360f), 0f) * Vector3.forward * UnityEngine.Random.Range(0f, 9f) + Vector3.up * 5f;
            if (!Physics.Raycast(probe, Vector3.down, out RaycastHit floor, 12f, HelperFunctions.terrainMapMask) || floor.normal.y < 0.9f || !Foothold(floor.point) || !fits(floor.point) || Hazard(floor.point + Vector3.up, 2f))
            {
                continue;
            }
            for (int turn = 0; turn < 360; turn += 30)
            {
                Vector3 along = Quaternion.Euler(0f, turn, 0f) * Vector3.forward;
                bool level = !Physics.SphereCast(floor.point + Vector3.up * 1f, 0.4f, along, out _, ahead, HelperFunctions.terrainMapMask);
                Vector3 before = floor.point;
                for (float d = -1.5f; level && d <= ahead; d += 0.5f)
                {
                    // Low down too, where a kicked crab flies: nothing in the way.
                    level = Physics.Raycast(floor.point + along * d + Vector3.up * 1.5f, Vector3.down, out RaycastHit under, 3f, HelperFunctions.terrainMapMask)
                        && under.normal.y > 0.8f && Mathf.Abs(under.point.y - floor.point.y) < 0.25f + Mathf.Abs(d) * 0.1f && fits(under.point)
                        && (d <= 0f || !Physics.Linecast(before + Vector3.up * 0.3f, under.point + Vector3.up * 0.3f, HelperFunctions.terrainMapMask));
                    before = d <= 0f ? floor.point : under.point;
                }
                if (level)
                {
                    at = floor.point;
                    way = along;
                    return true;
                }
            }
        }
        return false;
    }

    /// <summary>The scout put on a stage, looking along it, on their feet with all their stamina.</summary>
    private IEnumerator ReadyToKick(Character local, Vector3 at, Vector3 way, float pitch)
    {
        local.photonView.RPC("WarpPlayerRPC", RpcTarget.All, at + Vector3.up * 1.1f, false);
        yield return new WaitForSeconds(0.8f);
        for (float until = Time.time + 5f; Time.time < until && (!local.data.isGrounded || local.data.isKicking || local.data.fallSeconds > 0f);)
        {
            yield return null;
        }
        local.data.lookValues = new Vector2(Quaternion.LookRotation(way).eulerAngles.y, pitch);
        local.data.currentStamina = 1f;
        yield return new WaitForSeconds(0.3f);
    }

    /// <summary>
    /// The beach switched off under the crabs (as the game does once the scouts go on from its campfire; here by jumping to
    /// the Tropics, which does the same): left to fall as before, a crab is put back at its spot over and over; now each
    /// one is held there asleep.
    /// </summary>
    private IEnumerator CrabGroundGoneCheck()
    {
        for (float until = Time.time + 10f; Time.time < until && BeachCrabs().Count == 0;)
        {
            yield return null;
        }
        List<BeachCrab> crabs = BeachCrabs();
        if (Singleton<MapHandler>.Instance.currentSegment != (int)Segment.Beach || crabs.Count == 0)
        {
            Info("the check of crabs whose beach is switched off is skipped", $"{crabs.Count} crabs, at {Map.CurrentPlace}");
            yield break;
        }
        string Why(BeachCrab c) => $"{c.transform.position:F1} ({(c.homeGround == null ? "no ground found under its spot" : $"its ground {c.homeGround.name} {(c.homeGround.gameObject.activeInHierarchy ? "still there" : "gone")}")}, "
            + $"{Goats.Flat(c.transform.position, c.startPos):0.0} m from its spot on the level, {c.GetComponent<Item>().itemState}, {(c.sleeping ? "asleep" : "awake")})";
        try
        {
            MapHandler.JumpToSegment(Segment.Tropics);
            yield return new WaitForSeconds(1f);
            int backs = crabs.Where(c => c != null).Sum(c => c.PutBacks);
            yield return new WaitForSeconds(10f);
            // (Those a check before this one has put into the air before the scout have no ground of their own.)
            crabs = crabs.Where(c => c != null && c.homeGround != null).ToList();
            List<BeachCrab> held = crabs.Where(c => c.HeldAtSpot && c.sleeping && Vector3.Distance(c.transform.position, c.startPos) < 0.1f && !c.visuals.gameObject.activeInHierarchy).ToList();
            // (Some live on ground that is not the beach's, the top of its climb: that stays, and so do they, awake.)
            List<BeachCrab> stayOn = crabs.Where(c => c.homeGround != null && c.homeGround.gameObject.activeInHierarchy && c.transform.position.y > c.startPos.y - 2f).ToList();
            Check("with its beach switched off, a crab is held asleep at its spot, out of sight, and not put back; on ground that stays, it stays about (17)",
                held.Count + stayOn.Count == crabs.Count && held.Count > 0 && crabs.Sum(c => c.PutBacks) == backs,
                $"of {crabs.Count}, {held.Count} held at their spots asleep, {stayOn.Count} on ground that stays; put back {crabs.Sum(c => c.PutBacks) - backs} times in 10 s{(held.Count + stayOn.Count < crabs.Count ? $"; the others: {string.Join("; ", crabs.Except(held).Except(stayOn).Take(6).Select(Why))}" : "")}");
            BeachCrab.MindsGround = false;
            backs = crabs.Sum(c => c.PutBacks);
            yield return new WaitForSeconds(12f);
            crabs = crabs.Where(c => c != null).ToList();
            int fell = crabs.Count(c => c.transform.position.y < c.startPos.y - 2f);
            List<string> looping = crabs.Where(c => c.PutBacks > 1).Take(3).Select(c => $"{c.transform.position:F1}, its spot {c.startPos:F1}").ToList();
            Info("crabs whose beach is switched off, left to fall as before", $"of {crabs.Count}, in 12 s {fell} are more than 2 m below their spots now, put back {crabs.Sum(c => c.PutBacks) - backs} times in all{(looping.Count > 0 ? $"; over and over: {string.Join("; ", looping)}" : "")}");
        }
        finally
        {
            BeachCrab.MindsGround = true;
        }
    }

    /// <summary>Kicks on crabs: one in front (however near, looking level or down at it) goes flying, one behind the scout stays.</summary>
    private IEnumerator CrabKickCheck()
    {
        Character local = Local;
        for (float until = Time.time + 10f; Time.time < until && BeachCrabs().Count == 0;)
        {
            yield return null;
        }
        List<BeachCrab> crabs = BeachCrabs();
        if (Map.CurrentPlace != Place.Shore || crabs.Count < 2)
        {
            Info("the check of kicked crabs is skipped", $"{crabs.Count} crabs, at {Map.CurrentPlace}");
            yield break;
        }
        Vector3 at = Vector3.zero, way = Vector3.zero;
        bool stage = false;
        foreach (BeachCrab near in crabs.OrderBy(c => Vector3.Distance(c.transform.position, local.Center)))
        {
            if (stage = KickStage(near.transform.position, 9f, p => Crabs.OnBeach(p) && !GroundItems.InWater(p, FindObjectsByType<WaterZone>(FindObjectsSortMode.None)), out at, out way))
            {
                break;
            }
        }
        if (!stage)
        {
            Info("the check of kicked crabs is skipped", "no open, level ground 9 m long by any crab");
            yield break;
        }
        BeachCrab front = crabs[0], behind = crabs[1];
        Protect(true);
        Action calm = CalmForMeasuring();
        Action normalHand = KickMode();
        List<string> told = new List<string>();
        int flew = 0, stayed = 0, up = 0, cases = 0;
        try
        {
            foreach (BeachCrab crab in crabs)
            {
                crab.Unaware = true;
            }
            foreach ((float away, float pitch, string how) in new[] { (1.3f, 0f, "looking level"), (0.6f, 0f, "right at the feet, looking level"), (2f, -35f, "looking down at it"), (1.3f, 25f, "looking up a little") })
            {
                yield return ReadyToKick(local, at, way, pitch);
                Vector3 feet = GroundUnder(local.Center);
                foreach ((BeachCrab crab, float off) in new[] { (front, away), (behind, -1.2f) })
                {
                    StayAt(crab, GroundUnder(feet + way * off + Vector3.up * 0.5f));
                    crab.rig.position = crab.transform.position = crab.lastPos = crab.startPos - Vector3.up * 0.09f;
                    crab.mobState = Mob.MobState.Walking;
                    crab.Still = true;
                }
                yield return new WaitForSeconds(0.4f);
                int kicks = front.Kicked, behindKicks = behind.Kicked;
                Vector3 from = front.transform.position;
                float distance = Vector3.Distance(from, local.Center);
                cases++;
                pressReachUntil = Time.time + 0.1f;
                float start = Time.time, kickedAt = -1f, highest = 0f, farthest = 0f, upAfter = -1f, fastest = 0f;
                Vector3 last = from;
                while (Time.time - start < 9f && upAfter < 0f)
                {
                    yield return null;
                    if (front == null)
                    {
                        break;
                    }
                    if (kickedAt < 0f && front.Kicked > kicks)
                    {
                        kickedAt = Time.time - start;
                        Screenshot($"crab-kick-{cases}");
                    }
                    Vector3 now = front.transform.position;
                    fastest = Mathf.Max(fastest, Vector3.Distance(now, last) / Mathf.Max(Time.deltaTime, 0.001f));
                    last = now;
                    highest = Mathf.Max(highest, now.y - from.y);
                    farthest = Mathf.Max(farthest, Goats.Flat(now, from));
                    if (kickedAt >= 0f && front.mobState == Mob.MobState.Walking)
                    {
                        upAfter = Time.time - start - kickedAt;
                    }
                    if (kickedAt < 0f && Time.time - start > 2.5f)
                    {
                        break;
                    }
                }
                flew += kickedAt >= 0f && farthest > 1.5f && highest > 0.2f ? 1 : 0;
                stayed += behind.Kicked == behindKicks ? 1 : 0;
                up += upAfter >= 0.5f && !NewMobs.UnderTheMap(front.transform.position, Vector3.up, terrainOnly: true) ? 1 : 0;
                told.Add($"{away:0.0} m ahead ({distance:0.0} m from the scout's middle), {how}: {(kickedAt < 0f ? "not kicked" : $"kicked {kickedAt:0.0} s after the press, flew {farthest:0.0} m, {highest:0.0} m up, at most {fastest:0} m/s, walking again {upAfter:0.0} s later")}");
            }
            Check("a kick sends a crab in front flying, however near it is and wherever the scout looks; one behind them it misses (17)", flew == cases && stayed == cases, $"{string.Join("; ", told)}; the one behind not kicked {stayed} of {cases} times");
            Check("a kicked crab gets back on its legs by itself, on the ground (17)", up == cases, $"{up} of {cases} times");

            // Going for the scout, it is kicked away before it pinches: no pinch, and it has to come back.
            yield return ReadyToKick(local, at, way, 0f);
            Vector3 stand = GroundUnder(local.Center);
            StayAt(front, GroundUnder(stand + way * 1f + Vector3.up * 0.5f));
            front.rig.position = front.transform.position = front.lastPos = front.startPos - Vector3.up * 0.09f;
            front.mobState = Mob.MobState.Walking;
            front.Still = false;
            front.Unaware = false;
            int pinches = Crabs.PinchesTaken, kicked = front.Kicked;
            for (float until = Time.time + 8f; Time.time < until && !front.Striking;)
            {
                yield return null;
            }
            bool striking = front.Striking;
            local.data.currentStamina = 1f;
            local.data.lookValues = new Vector2(Quaternion.LookRotation(Vector3.ProjectOnPlane(front.transform.position - local.Center, Vector3.up)).eulerAngles.y, 0f);
            pressReachUntil = Time.time + 0.1f;
            yield return new WaitForSeconds(3f);
            Check("kicked as it goes to pinch, a crab flies off and does not pinch (17)", striking && front.Kicked > kicked && Crabs.PinchesTaken == pinches,
                $"it was about to pinch {striking}; kicked {front.Kicked - kicked} times; pinches {Crabs.PinchesTaken - pinches}; {Goats.Flat(front.transform.position, local.Center):0.0} m off 3 s later");
        }
        finally
        {
            foreach (BeachCrab crab in crabs.Where(c => c != null))
            {
                crab.Unaware = crab.Still = false;
            }
            normalHand();
            calm();
            Protect(false);
        }
    }

    /// <summary>Kicks on a ground snake, then on a tree snake on the ground: in front of the scout, near and far, looking level or down at it, it is stunned; behind them it is not.</summary>
    private IEnumerator SnakeKickCheck()
    {
        foreach (bool tree in new[] { false, true })
        {
            yield return SnakeKicks(tree);
        }
    }

    private IEnumerator SnakeKicks(bool tree)
    {
        string kind = tree ? "a tree snake on the ground" : "a ground snake";
        Character local = Local;
        if (Singleton<MapHandler>.Instance.currentSegment < (int)Segment.Tropics)
        {
            MapHandler.JumpToSegment(Segment.Tropics);
            yield return new WaitForSeconds(8f);
        }
        for (float until = Time.time + 10f; Time.time < until && (Piecemeal.Busy || Snakes.All.Count == 0);)
        {
            yield return null;
        }
        Snake snake = Snakes.All.FirstOrDefault(s => s != null && s.IsTree == tree);
        Vector3 at = Vector3.zero, way = Vector3.zero;
        bool stage = false;
        foreach (Snake near in Snakes.All.Where(s => s != null && !s.IsTree))
        {
            if (stage = KickStage(near.Home, 5f, p => true, out at, out way))
            {
                break;
            }
        }
        if (snake == null || !stage)
        {
            Info($"the check of kicks on {kind} is skipped", snake == null ? $"none here, at {Map.CurrentPlace}" : "no open, level ground by any ground snake");
            yield break;
        }
        Vector3 own = snake.Home;
        Protect(true);
        Action calm = CalmForMeasuring();
        Action normalHand = KickMode();
        List<string> told = new List<string>();
        int right = 0, cases = 0, old = 0, inFront = 0;
        try
        {
            snake.Unaware = snake.Puppet = true;
            foreach ((float away, float pitch, string how) in new[] { (1.3f, 0f, "looking level"), (0.6f, 0f, "right at the feet, looking level"), (2f, -35f, "looking down at it"), (1.3f, 25f, "looking up a little"), (-1.5f, 0f, "behind the scout") })
            {
                yield return ReadyToKick(local, at, way, pitch);
                Vector3 feet = GroundUnder(local.Center);
                Vector3 side = Vector3.Cross(Vector3.up, way);
                snake.Puppet = true;
                snake.state = tree ? Snake.State.Returning : Snake.State.Wandering;
                // In front, facing away (its body towards the scout); behind, facing the scout (its body further back).
                snake.PlaceAt(GroundUnder(feet + way * away + Vector3.up * 0.5f) + Vector3.up * snake.radius, away > 0f ? feet + way * away * 3f : feet);
                yield return new WaitForSeconds(0.3f);
                CharacterGrabbing kick = local.refs.grabbing;
                bool before = Snakes.InReach(local.Center, local.data.lookDirection, kick.kickDistance, kick.kickAngle).Contains(snake);
                cases++;
                inFront += away > 0f ? 1 : 0;
                old += away > 0f && before ? 1 : 0;
                int sounds = Snakes.HitSounds;
                float start = Time.time, hitAfter = -1f;
                pressReachUntil = Time.time + 0.1f;
                while (Time.time - start < 2f && hitAfter < 0f)
                {
                    yield return null;
                    if (snake.Doing == "Stunned")
                    {
                        hitAfter = Time.time - start;
                        Screenshot($"snake-kick-{cases}");
                    }
                }
                snake.Puppet = false;
                float shove = snake.LastShove, stunFor = 0f;
                for (float since = Time.time; hitAfter >= 0f && Time.time - since < 4f && snake.Doing == "Stunned";)
                {
                    yield return null;
                    stunFor = Time.time - since;
                }
                bool hit = hitAfter >= 0f;
                right += hit == away > 0f && (!hit || (Snakes.HitSounds > sounds && stunFor > 0.7f && stunFor < 1.4f)) ? 1 : 0;
                told.Add($"{away:0.0} m, {how}: {(hit ? $"stunned {hitAfter:0.0} s after the press for {stunFor:0.0} s, shoved {shove:0.0} m" : "not hit")} (by the aim before: {(before ? "in reach" : "not")})");
                yield return new WaitForSeconds(1f);
            }
            Info($"kicks at {kind} in front by the aim they had before", $"{old} of {inFront} would have landed");
            Check($"a kick stuns {kind} in front for a second, however near it is and wherever the scout looks; one behind them it misses (17)", right == cases, string.Join("; ", told));
        }
        finally
        {
            snake.Puppet = snake.Unaware = false;
            snake.PlaceAt(own, own + Vector3.forward);
            snake.GoHomeNow();
            snake.state = tree ? Snake.State.Sleeping : Snake.State.Wandering;
            Snakes.Venom.EndAll();
            normalHand();
            calm();
            Protect(false);
        }
    }
}
