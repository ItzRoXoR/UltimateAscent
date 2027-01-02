using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using BepInEx.Configuration;
using HarmonyLib;
using Peak.Afflictions;
using Photon.Pun;
using UltimateAscent.Core;
using UltimateAscent.Features;
using UnityEngine;
using Zorro.Core;
using Kind = Peak.Afflictions.Affliction.AfflictionType;

namespace UltimateAscent.SmokeTest;

/// <summary>
/// Scorpions from ascent 17 on (the user, 2027-01-02: "set scorpion movement speed to 2.5 m/s, detection radius to 10 m, and have them stop chasing when the
/// player moves more than 15 m away, but not during the first 10 seconds of pursuit"): how fast they are, whom they notice, when they give up, what stays as
/// it was (the nearest scout in sight draws them away, whom they have stung they leave alone), the same below 17 as in the game, and how as fast as that they get on in the Mesa.
/// </summary>
internal sealed partial class Runner
{
    /// <summary>What scorpions do and what is heard of them while a test watches.</summary>
    private static class ScorpionLog
    {
        internal static readonly List<(float at, Mob by)> Stings = new List<(float at, Mob by)>();
        internal static readonly Dictionary<string, int> Sounds = new Dictionary<string, int>();
        internal static Mob Heard;

        /// <summary>As slow as in the game (and as they were from ascent 17 on until now), the rest by the rule.</summary>
        internal static bool Slow;

        internal static void Stung(Scorpion __instance) => Stings.Add((Time.time, __instance));

        internal static void Sound(SFX_Instance SFX, Vector3 position)
        {
            if (Heard != null && SFX != null && Vector3.Distance(position, Heard.transform.position) < 1.5f)
            {
                Sounds[SFX.name] = Sounds.TryGetValue(SFX.name, out int so) ? so + 1 : 1;
            }
        }

        /// <summary>Without the mod's stopping at a goal: round and round it, as the game has it.</summary>
        internal static bool NoStops;

        internal static void RoundAndRound(Mob __instance)
        {
            if (NoStops && __instance is Scorpion)
            {
                __instance.closeToTargetFactor = __instance.TargetWithinAngle() ? Mathf.InverseLerp(1.2f, 1.5f, __instance.distanceToTarget) : 1f;
            }
        }

        internal static void Pace(Mob __instance)
        {
            if (Slow && __instance is Scorpion)
            {
                __instance.movementSpeed = 0.8f;
            }
        }
    }

    /// <summary>How one pursuit went, from the moment the scorpion went for the scout.</summary>
    private sealed class Chased
    {
        internal float Speed, FirstSting = -1f, LetGo = -1f, At, Went, Stands = -1f;
        internal int Stings;
        internal string Legs = "", Sounds = "";

        public override string ToString() => $"{Speed:0.00} m/s, first sting {(FirstSting < 0f ? "none" : $"{FirstSting:0.0} s")} in, {Stings} stings, let go {(LetGo < 0f ? "never" : $"{LetGo:0.00} s in, {At:0.0} m from them")}";
    }

    /// <summary>A scorpion's walk, seen and heard: how its feet keep up with it.</summary>
    private sealed class Gait
    {
        internal float Speed, Pace, Dragged, Seconds;
        internal string Steps = "";

        public override string ToString() => $"{Speed:0.00} m/s, its walk at {Pace:0.00} of its pace, its feet dragged along at {100f * Dragged:0} % of its speed while they should stand; heard {Steps}";
    }

    /// <summary>A level floor in the open air over the scout, so long and so wide: its top's middle and the direction of its length.</summary>
    private static GameObject FloorInTheSky(Vector3 near, float length, float width, out Vector3 middle, out Vector3 along)
    {
        for (float up = 40f; up <= 400f; up += 20f)
        {
            for (int turn = 0; turn < 12; turn++)
            {
                along = Quaternion.Euler(0f, turn * 30f, 0f) * Vector3.forward;
                middle = near + Vector3.up * up;
                Vector3 at = middle, way = along;
                // (The mountains are hollow: seen from high above, too.)
                if (!Physics.CheckBox(middle + Vector3.up * 14f, new Vector3(width / 2f + 1f, 16f, length / 2f + 1f), Quaternion.LookRotation(along), HelperFunctions.terrainMapMask)
                    && new[] { -0.45f, 0f, 0.45f }.All(x => !Physics.Raycast(at + way * (length * x) + Vector3.up * 1500f, Vector3.down, 1490f, HelperFunctions.terrainMapMask)))
                {
                    return TestBlock("Scorpion floor", middle + Vector3.down * 0.5f, new Vector3(width, 1f, length), along);
                }
            }
        }
        middle = near;
        along = Vector3.forward;
        return null;
    }

    private IEnumerator ScorpionCheck()
    {
        Character local = Local;
        Item kind = ItemByName("Scorpion");
        GameObject floor = FloorInTheSky(local.Center, 64f, 14f, out Vector3 middle, out Vector3 along);
        if (floor == null || kind == null)
        {
            Fail("room for the scorpions (a floor of 64 × 14 m in the open air)", $"floor {floor != null}, scorpion {kind != null}");
            yield break;
        }
        List<GameObject> made = new List<GameObject>();
        List<GameObject> blocks = new List<GameObject> { floor };
        ConfigEntry<bool> rule = UltimateAscent.Plugin.AscentSwitches[Lvl.Hazards];
        bool ruled = rule.Value, others = false;
        StandIn stand = new StandIn();
        Harmony watch = new Harmony("UltimateAscent.SmokeTest.scorpions");
        watch.Patch(AccessTools.Method(typeof(Scorpion), nameof(Scorpion.InflictAttack)), postfix: new HarmonyMethod(typeof(ScorpionLog), nameof(ScorpionLog.Stung)));
        watch.Patch(AccessTools.Method(typeof(SFX_Player), nameof(SFX_Player.PlaySFX)), prefix: new HarmonyMethod(typeof(ScorpionLog), nameof(ScorpionLog.Sound)));
        watch.Patch(AccessTools.Method(typeof(Mob), nameof(Mob.Movement)), prefix: new HarmonyMethod(typeof(ScorpionLog), nameof(ScorpionLog.Pace)));
        Action calm = CalmForMeasuring();
        Protect(true);
        Mob mob = null;
        float tall = 1f;

        Vector3 On(float x, float across = 0f) => middle + along * x + Vector3.Cross(Vector3.up, along) * across;
        float Off(Character scout) => Vector3.Distance(mob.transform.position, scout.Center);
        // The place on the floor so far from a scout's middle, on the near end's side of them.
        Vector3 SpotAt(Character scout, float distance)
        {
            float up = scout.Center.y - middle.y;
            return new Vector3(scout.Center.x, middle.y, scout.Center.z) - along * Mathf.Sqrt(Mathf.Max(0f, distance * distance - up * up));
        }
        void GoTo(Vector3 at)
        {
            mob.patrolPos = at;
            mob.untilNextPatrolPos = 1000f;
        }
        float Across(Vector3 at) => Vector3.Dot(at - middle, Vector3.Cross(Vector3.up, along));
        bool stays = true;
        IEnumerator Stays()
        {
            while (stays)
            {
                stand.Stay();
                yield return null;
            }
        }
        bool Poisoned(Character scout) => scout.refs.afflictions.HasAfflictionType(Kind.PoisonOverTime, out Affliction _);
        float PoisonLeft() => Afflictions.HasAfflictionType(Kind.PoisonOverTime, out Affliction poison) ? poison.totalTime - poison.timeElapsed : 0f;
        void Cured()
        {
            Afflictions.ClearPoisonAfflictions();
            ClearStatuses(Afflictions);
        }
        // A scorpion of its own for each round, on its legs, sent to a spot.
        IEnumerator Fresh(Vector3 at)
        {
            if (mob != null)
            {
                PhotonNetwork.Destroy(mob.gameObject);
            }
            Cured();
            mob = PhotonNetwork.InstantiateItemRoom("Scorpion", at + Vector3.up * 0.25f, Quaternion.identity).GetComponent<Mob>();
            made.Add(mob.gameObject);
            yield return null;
            for (float until = Time.time + 8f; Time.time < until && mob.mobState != Mob.MobState.Walking;)
            {
                GoTo(at);
                yield return null;
            }
            GoTo(at);
        }
        IEnumerator Hop(Vector3 feet)
        {
            local.photonView.RPC("WarpPlayerRPC", RpcTarget.All, feet + Vector3.up * tall, false);
            for (float until = Time.time + 3f; Time.time < until && Vector3.Distance(local.Center, feet + Vector3.up * tall) > 1f;)
            {
                yield return null;
            }
        }
        IEnumerator GoesFor(Character scout, float most)
        {
            for (float until = Time.time + most; Time.time < until && mob.targetChar != scout;)
            {
                yield return null;
            }
        }
        // From now until it lets go.
        IEnumerator Pursuit(Chased log, float most, Action<float> each = null)
        {
            Character scout = mob.targetChar;
            float began = Time.time, path = 0f, ran = 0f;
            int before = ScorpionLog.Stings.Count;
            Vector3 last = mob.transform.position, start = last;
            List<float> stood = new List<float>();
            ScorpionLog.Heard = mob;
            ScorpionLog.Sounds.Clear();
            WaitForFixedUpdate step = new WaitForFixedUpdate();
            while (scout != null && Time.time - began < most)
            {
                yield return step;
                float since = Time.time - began;
                Vector3 now = mob.transform.position;
                if (mob.targetChar != scout)
                {
                    log.LetGo = since;
                    log.At = Off(scout);
                    break;
                }
                if (since > 0.5f && Off(scout) > 2.2f && mob.mobState == Mob.MobState.Walking && mob.closeToTargetFactor > 0.99f)
                {
                    path += Vector3.Distance(now, last);
                    ran += Time.fixedDeltaTime;
                    if (log.Legs.Length == 0 && ran > 0.8f)
                    {
                        AnimatorStateInfo state = mob.anim.GetCurrentAnimatorStateInfo(0);
                        log.Legs = $"'{string.Join("' + '", mob.anim.GetCurrentAnimatorClipInfo(0).Select(c => $"{c.clip.name}' ({c.weight:0.00}, {c.clip.length:0.00} s)"))} at {state.speed * state.speedMultiplier:0.00} of its speed, WalkSpeed {mob.anim.GetFloat("WalkSpeed"):0.00}";
                    }
                }
                last = now;
                LookAtPoint(local, now);
                if (mob.closeToTargetFactor < 0.1f && mob.mobState == Mob.MobState.Walking && !mob.attacking)
                {
                    stood.Add(mob.anim.GetFloat("WalkSpeed"));
                }
                if (log.FirstSting < 0f && ScorpionLog.Stings.Count > before)
                {
                    log.FirstSting = since;
                }
                each?.Invoke(since);
            }
            log.Speed = ran > 0f ? path / ran : 0f;
            log.Stands = stood.Count > 0 ? stood.Average() : -1f;
            log.Stings = ScorpionLog.Stings.Count - before;
            log.Went = Vector3.Distance(start, mob.transform.position);
            log.Sounds = $"in {Time.time - began:0.0} s: " + string.Join(", ", ScorpionLog.Sounds.OrderByDescending(s => s.Value).Select(s => $"{s.Key} {s.Value}"));
            ScorpionLog.Heard = null;
        }

        // Up and down across the floor 12 m and more in front of the scout, who looks at it all the time.
        IEnumerator Walks(Gait log, int ways)
        {
            yield return Fresh(On(0.5f, -5.5f));
            Transform[] feet = mob.visuals.GetComponentsInChildren<Transform>(true).Where(t => t.name.Contains("_Leg") && t.name.EndsWith("_end")).ToArray();
            List<float>[] back = feet.Select(_ => new List<float>()).ToArray();
            // (How far ahead of its middle a foot is, by its walk alone: the scorpion itself goes on in steps, fifty a second.)
            Transform model = mob.anim.transform;
            float Ahead(Transform foot) => Vector3.Dot(model.InverseTransformPoint(foot.position), model.InverseTransformDirection(mob.transform.forward)) * model.lossyScale.z;
            float[] were = feet.Select(Ahead).ToArray();
            List<float> paces = new List<float>(), speeds = new List<float>();
            Vector3 last = mob.transform.position;
            ScorpionLog.Heard = mob;
            ScorpionLog.Sounds.Clear();
            float heard = 0f;
            for (int way = 0; way < ways; way++)
            {
                Vector3 to = On(0.5f, way % 2 == 0 ? 5.5f : -5.5f);
                GoTo(to);
                for (float until = Time.time + 20f; Time.time < until && Vector3.Distance(mob.transform.position, to) > 0.7f;)
                {
                    LookAtPoint(local, mob.transform.position);
                    yield return new WaitForEndOfFrame();
                    Vector3 now = mob.transform.position, ahead = mob.transform.forward;
                    float dt = Time.deltaTime, speed = Vector3.Distance(now, last) / dt;
                    heard += dt;
                    // (At its full speed, straight on.)
                    bool going = Vector3.Distance(now, to) < 10f && Vector3.Angle(ahead, to - now) < 5f;
                    for (int i = 0; i < feet.Length; i++)
                    {
                        float at = Ahead(feet[i]);
                        if (going)
                        {
                            back[i].Add((were[i] - at) / dt);
                        }
                        were[i] = at;
                    }
                    if (going)
                    {
                        paces.Add(mob.anim.speed);
                        speeds.Add(speed);
                    }
                    last = now;
                }
            }
            ScorpionLog.Heard = null;
            log.Seconds = heard;
            log.Speed = speeds.Count > 0 ? speeds.Average() : 0f;
            log.Pace = paces.Count > 0 ? paces.Average() : 0f;
            // (Half the time and more a foot goes back under it and should stand on the ground then: as fast back as the scorpion goes on.)
            log.Dragged = log.Speed > 0f && back.Length > 0 && back[0].Count > 20 ? 1f - back.Average(b => b.OrderBy(v => v).ElementAt(b.Count * 3 / 4)) / log.Speed : 1f;
            log.Steps = $"in {heard:0.0} s: " + string.Join(", ", ScorpionLog.Sounds.OrderByDescending(s => s.Value).Select(s => $"{s.Key} {s.Value} ({s.Value / heard:0.0} a second)"));
        }

        try
        {
            yield return WarpOnto(On(-12f) + Vector3.up * 1.05f);
            yield return UntilUp(local);
            tall = local.Center.y - middle.y;

            // ---- Noticed within 10 m, in sight.
            yield return Fresh(SpotAt(local, 12.5f));
            Info("a scorpion's own numbers by the rule", $"{mob.movementSpeed} m/s, notices within {mob.aggroDistance} m, turns {mob.turnRate}° a second, looks every {mob.targetCheckCooldown} s, {mob.targetSwitchCooldown} s after it has found one; the scout's middle {tall:0.00} m up");
            GoTo(SpotAt(local, 10.3f));
            yield return new WaitForSeconds(2.5f);
            float near = float.MaxValue;
            bool early = false;
            for (float until = Time.time + 5.2f; Time.time < until;)
            {
                near = Mathf.Min(near, Off(local));
                early |= mob.targetChar != null;
                yield return null;
            }
            GoTo(SpotAt(local, 9.4f));
            float crossed = -1f, noticed = -1f, from = 0f;
            for (float until = Time.time + 5f; Time.time < until && noticed < 0f;)
            {
                crossed = crossed < 0f && Off(local) < 10f ? Time.time : crossed;
                if (mob.targetChar == local)
                {
                    noticed = Time.time;
                    from = Off(local);
                }
                yield return null;
            }
            Check("a scorpion goes for a scout within 10 m, not before (17)", !early && near > 10f && near < 10.7f && noticed > 0f && crossed > 0f && noticed - crossed < 2.15f && from <= 10f,
                $"{near:0.00} m off for 5 s: {(early ? "went for them" : "nothing")}; then within 10 m it went for them {noticed - crossed:0.00} s later, {from:0.00} m off (it looks every 2 s)");

            // ---- As fast as a scout walks; what it stings; whom it has stung it leaves alone.
            Chased now = new Chased();
            yield return Pursuit(now, 16f);
            float poison = PoisonLeft();
            bool left = now.LetGo > 0f && Poisoned(local);
            Check("it runs at 2.5 m/s, as fast as a scout walks (17)", Mathf.Abs(now.Speed - 2.5f) < 0.1f, $"{now}; its legs: {now.Legs}; heard {now.Sounds}");
            Check("a scout it has stung it leaves alone while the poison is at work, as in the game", left && now.LetGo >= 5f && now.LetGo < 10f, $"{now}; {poison:0.0} s of poison left in them");
            GoTo(SpotAt(local, 7.5f));
            float again = Time.time;
            for (float until = Time.time + 60f; Time.time < until && Poisoned(local) && mob.targetChar == null;)
            {
                yield return null;
            }
            bool waited = !Poisoned(local) && mob.targetChar == null;
            float gone = Time.time - again;
            yield return GoesFor(local, 2.5f);
            Check("and goes for them again once it is over", waited && mob.targetChar == local, $"{gone:0.0} s of poison, then {(mob.targetChar == local ? "after them again" : "nothing")}");

            // ---- Out of sight: not noticed.
            GameObject wall = TestBlock("Scorpion wall", On(-16f) + Vector3.up * 2f, new Vector3(13.9f, 4f, 0.5f), along);
            blocks.Add(wall);
            yield return Fresh(SpotAt(local, 8f));
            bool blind = true;
            for (float until = Time.time + 5.2f; Time.time < until;)
            {
                blind &= mob.targetChar == null;
                yield return null;
            }
            near = Off(local);
            DestroyImmediate(wall);
            Physics.SyncTransforms();
            float open = Time.time;
            yield return GoesFor(local, 3f);
            Check("a scout behind a wall is not noticed, one in sight is (17)", blind && mob.targetChar == local, $"{near:0.0} m off behind a wall for 5 s: {(blind ? "nothing" : "went for them")}; without the wall after them {Time.time - open:0.00} s later");

            // ---- Away at once: kept after for 10 s, then given up.
            yield return Hop(On(-18f));
            yield return Fresh(SpotAt(local, 9.3f));
            yield return GoesFor(local, 4f);
            Chased far = new Chased();
            bool hopped = false;
            float least = float.MaxValue;
            yield return Pursuit(far, 16f, since =>
            {
                if (since > 2f && !hopped)
                {
                    hopped = true;
                    local.photonView.RPC("WarpPlayerRPC", RpcTarget.All, On(27f) + Vector3.up * tall, false);
                }
                least = since > 3.5f ? Mathf.Min(least, Off(local)) : least;
            });
            Check("a scout who gets more than 15 m away is still pursued for the first 10 s, then given up (17)", far.LetGo >= 9.95f && far.LetGo <= 10.2f && least > 15f && far.Went > 15f && Mathf.Abs(far.Speed - 2.5f) < 0.1f,
                $"2 s in the scout got away, {least:0.0} m or more off from then on: {far}; it had come {far.Went:0.0} m after them");

            // ---- Within 15 m, out of sight over it: after them on and on; more than 15 m: given up at once.
            yield return Hop(On(6f));
            GameObject lift = TestBlock("Scorpion lift", On(6f) + Vector3.up * (13.5f - tall - 0.25f), new Vector3(2.4f, 0.5f, 2.4f), along);
            blocks.Add(lift);
            yield return Fresh(SpotAt(local, 9.3f));
            yield return GoesFor(local, 4f);
            float t0 = Time.time;
            yield return new WaitForSeconds(1f);
            yield return Hop(On(6f) + Vector3.up * (13.5f - tall));
            int looks = 0, hidden = 0;
            bool kept = true;
            float farthest = 0f;
            TurnOf turn = new TurnOf();
            for (; Time.time - t0 < 15f;)
            {
                yield return null;
                kept &= mob.targetChar == local;
                if (Time.time - t0 > 7f)
                {
                    looks++;
                    hidden += HelperFunctions.LineCheck(mob.Center(), local.Center, HelperFunctions.LayerType.TerrainMap).transform != null ? 1 : 0;
                    farthest = Mathf.Max(farthest, Off(local));
                    turn.Step(mob);
                }
            }
            float beneath = Flat(mob.transform.position - On(6f)).magnitude, legs = mob.anim.GetFloat("WalkSpeed");
            float held = Time.time - t0, gaveUp = 0f;
            WaitForFixedUpdate tick = new WaitForFixedUpdate();
            for (float until = Time.time + 12f; Time.time < until && mob.targetChar == local;)
            {
                lift.transform.position += Vector3.up * (0.4f * Time.fixedDeltaTime);
                Physics.SyncTransforms();
                gaveUp = Off(local);
                yield return tick;
            }
            gaveUp = mob.targetChar == null ? Off(local) : -1f;
            Check("within 15 m it stays after its scout, seen or not (17)", kept && looks > 0 && hidden > looks * 0.9f && farthest < 15f, $"for {held:0} s, up to {farthest:0.0} m off, hidden from it in {100f * hidden / Mathf.Max(1, looks):0} % of the time");
            Check("once they are more than 15 m away it gives up at once (17)", gaveUp > 14.95f && gaveUp < 15.1f, gaveUp < 0f ? "never" : $"as they were {gaveUp:0.00} m off");
            Check("right beneath them it stops, and does not run round and round (17)", turn.Most < 200f && beneath < 0.25f && legs < 0.1f, $"{beneath:0.00} m from the spot, turned {turn.Most:0}° at most within 2 s (WalkSpeed {legs:0.00})");

            // ---- As it was from 17 on until now: a scout who stands still, stung as often.
            blocks.Remove(lift);
            DestroyImmediate(lift);
            yield return WarpOnto(On(-12f) + Vector3.up * tall);
            ScorpionLog.Slow = true;
            yield return Fresh(SpotAt(local, 6.8f));
            yield return GoesFor(local, 4f);
            Chased was = new Chased();
            yield return Pursuit(was, 16f);
            float waspoison = PoisonLeft();
            ScorpionLog.Slow = false;
            Info("a scout who stands still, until now and now", $"at 0.8 m/s from 6.8 m: {was}, {waspoison:0.0} s of poison; at 2.5 m/s from {from:0.0} m: {now}, {poison:0.0} s of poison. Its legs while it stands before them (WalkSpeed): {was.Stands:0.00}, now {now.Stands:0.00}");

            // ---- At an edge, looking around: it stops there and looks somewhere else.
            yield return Fresh(On(10f, 3f));
            float farOut = 0f;
            bool off = false;
            for (float until = Time.time + 6f; Time.time < until;)
            {
                GoTo(On(10f, 12f));
                yield return null;
                farOut = Mathf.Max(farOut, Across(mob.transform.position));
                off |= mob.mobState != Mob.MobState.Walking;
            }
            Vector3 stoodAt = mob.transform.position;
            legs = mob.anim.GetFloat("WalkSpeed");
            mob.untilNextPatrolPos = 1000f;
            float went2 = -1f, left2 = Time.time;
            for (; Time.time - left2 < 8f && went2 < 0f;)
            {
                yield return null;
                off |= mob.mobState != Mob.MobState.Walking;
                went2 = Vector3.Distance(mob.transform.position, stoodAt) > 0.6f ? Time.time - left2 : -1f;
            }
            Check("looking around, it stops at an edge and goes somewhere else (17)", !off && farOut > 6f && farOut < 7f && went2 > 0f, $"its spot 5 m beyond the edge: it stood {7f - farOut:0.00} m before the edge for 6 s{(off ? ", and fell" : "")} (WalkSpeed {legs:0.00}); left to itself it was off to another spot {went2:0.0} s later");

            // ---- After a scout beyond it, it goes over, and falls where the game's would.
            GameObject ledge = TestBlock("Scorpion ledge", On(10f, 12.5f) + Vector3.down * 0.5f, new Vector3(3f, 1f, 3f), along);
            blocks.Add(ledge);
            yield return Hop(On(10f, 12.5f));
            float[] beyond = { -1f, -1f };
            for (int i = 0; i < 2; i++)
            {
                rule.Value = i == 0 && ruled;
                HostOptions.Invalidate();
                yield return Fresh(On(10f, i == 0 ? 4.2f : 6.1f));
                yield return GoesFor(local, 6f);
                for (float until = Time.time + 8f; Time.time < until && mob.mobState == Mob.MobState.Walking;)
                {
                    yield return new WaitForFixedUpdate();
                }
                beyond[i] = mob.mobState == Mob.MobState.Walking ? -1f : Across(mob.transform.position) - 7f;
            }
            rule.Value = ruled;
            HostOptions.Invalidate();
            Check("after a scout it goes over the edge, and falls as near to it as in the game (17)", beyond[0] > 0.2f && beyond[0] < 0.6f && beyond[1] > 0.2f && beyond[1] < 0.6f, $"{beyond[0]:0.00} m beyond it; the game's {beyond[1]:0.00} m");
            blocks.Remove(ledge);
            DestroyImmediate(ledge);

            // ---- Its legs and its steps, in view.
            yield return WarpOnto(On(-12f) + Vector3.up * tall);
            Gait fast = new Gait(), slow = new Gait();
            yield return Walks(fast, 4);
            rule.Value = false;
            HostOptions.Invalidate();
            yield return Walks(slow, 1);
            rule.Value = ruled;
            HostOptions.Invalidate();
            Check("its legs keep pace with it (17)", fast.Dragged < slow.Dragged + 0.15f && Mathf.Abs(fast.Pace - 2.5f / 0.8f) < 0.15f && Mathf.Approximately(slow.Pace, 1f), $"now {fast}; the game's {slow}");

            // ---- Below 17 the game's.
            rule.Value = false;
            HostOptions.Invalidate();
            yield return Fresh(SpotAt(local, 8.4f));
            bool gamesOwn = Mathf.Approximately(mob.movementSpeed, 0.8f) && Mathf.Approximately(mob.aggroDistance, 7f);
            string values = $"{mob.movementSpeed} m/s, {mob.aggroDistance} m";
            early = false;
            near = float.MaxValue;
            for (float until = Time.time + 5.2f; Time.time < until;)
            {
                near = Mathf.Min(near, Off(local));
                early |= mob.targetChar != null;
                yield return null;
            }
            GoTo(SpotAt(local, 6.6f));
            yield return GoesFor(local, 7f);
            from = Off(local);
            bool went = mob.targetChar == local;
            Chased game = new Chased();
            hopped = false;
            yield return Pursuit(game, 12f, since =>
            {
                if (since > 2f && !hopped)
                {
                    hopped = true;
                    local.photonView.RPC("WarpPlayerRPC", RpcTarget.All, On(-4f) + Vector3.up * tall, false);
                }
            });
            Check("below 17 scorpions are the game's: 0.8 m/s, 7 m, given up at its next look after 5 s", gamesOwn && !early && near > 7f && went && from <= 7f && Mathf.Abs(game.Speed - 0.8f) < 0.05f && game.LetGo >= 4.95f && game.LetGo < 7.2f,
                $"{values}; {near:0.0} m off for 5 s: {(early ? "went for them" : "nothing")}, then after them from {from:0.0} m; 2 s in the scout was put about 14 m off: {game}");
            rule.Value = ruled;
            HostOptions.Invalidate();

            // ---- In the hands it stings who holds it, as before.
            PhotonNetwork.Destroy(mob.gameObject);
            mob = null;
            Cured();
            yield return WarpOnto(On(-12f) + Vector3.up * tall);
            int stings = ScorpionLog.Stings.Count;
            yield return SpawnIntoHand(kind);
            bool inHand = local.data.currentItem != null && local.data.currentItem.GetComponent<Scorpion>() != null;
            float took = Time.time;
            for (float until = Time.time + 8f; Time.time < until && ScorpionLog.Stings.Count == stings;)
            {
                yield return null;
            }
            Check("held in the hands it still stings its holder", inHand && ScorpionLog.Stings.Count > stings && Poisoned(local), $"in the hands {inHand}, stung after {Time.time - took:0.0} s");
            if (local.data.currentItem != null)
            {
                yield return PutAway(kind);
            }
            foreach (Scorpion loose in FindObjectsByType<Scorpion>(FindObjectsSortMode.None).Where(s => Vector3.Distance(s.transform.position, middle) < 60f))
            {
                PhotonNetwork.Destroy(loose.gameObject);
            }
            Cured();

            // ---- A teammate, a guest here: the same for them; and the nearest scout in sight draws it away.
            GameObject perch = TestBlock("Scorpion perch", On(20f) + Vector3.up * 24.75f, new Vector3(2.4f, 0.5f, 2.4f), along);
            blocks.Add(perch);
            yield return WarpOnto(On(20f) + Vector3.up * (25f + tall));
            OtherHost.Visit();
            others = true;
            Character second = OtherHost.Brings("Character", On(0f) + Vector3.up * tall, 1)?.GetComponent<Character>();
            global::Player slots = OtherHost.Brings("Player", Vector3.zero, 101)?.GetComponent<global::Player>();
            yield return new WaitForSeconds(0.5f);
            if (second == null || slots == null || second.IsLocal)
            {
                Fail("a teammate for the scorpions", $"scout {second != null}, slots {slots != null}");
                yield break;
            }
            stand.Scout = second;
            stand.Put(On(0f) + Vector3.up * tall);
            StartCoroutine(Stays());
            yield return Fresh(SpotAt(second, 12f));
            near = float.MaxValue;
            early = false;
            GoTo(SpotAt(second, 10.3f));
            for (float until = Time.time + 6f; Time.time < until;)
            {
                stand.Stay();
                near = Mathf.Min(near, Off(second));
                early |= mob.targetChar != null;
                yield return null;
            }
            GoTo(SpotAt(second, 9.4f));
            yield return GoesFor(second, 4f);
            went = mob.targetChar == second;
            from = Off(second);
            t0 = Time.time;
            kept = true;
            farthest = 0f;
            stand.Put(On(0f) + Vector3.up * 13.6f);
            for (; Time.time - t0 < 13f;)
            {
                stand.Stay();
                kept &= mob.targetChar == second;
                farthest = Time.time - t0 > 6f ? Mathf.Max(farthest, Off(second)) : farthest;
                yield return null;
            }
            stand.Put(On(0f) + Vector3.up * 15.6f);
            float put = Time.time;
            for (float until = Time.time + 3f; Time.time < until && mob.targetChar != null;)
            {
                stand.Stay();
                yield return null;
            }
            Check("a teammate is noticed and given up the same way (17)", !early && near > 10f && went && from <= 10f && kept && mob.targetChar == null && Time.time - put < 0.2f,
                $"{near:0.0} m off: {(early ? "went for them" : "nothing")}, then after them from {from:0.0} m; up to {farthest:0.0} m off for 13 s: {(kept ? "after them all along" : "let go")}; put {Off(second):0.0} m off: {(mob.targetChar == null ? $"let go {Time.time - put:0.00} s later" : "never let go")}");

            stand.Put(On(0f) + Vector3.up * tall);
            yield return Fresh(SpotAt(second, 9.3f));
            yield return GoesFor(second, 4f);
            went = mob.targetChar == second;
            t0 = Time.time;
            stand.Put(On(0f) + Vector3.up * 12f);
            yield return Hop(On(4f));
            for (float until = t0 + 9f; Time.time < until && mob.targetChar != local;)
            {
                stand.Stay();
                yield return null;
            }
            Check("a nearer scout in sight draws it away, as in the game", went && mob.targetChar == local && Time.time - t0 >= 4.95f && Time.time - t0 < 7.2f,
                $"after the teammate {went} (12 m off over it); this player's scout {Off(local):0.0} m off: {(mob.targetChar == local ? $"after them {Time.time - t0:0.0} s into that pursuit" : "not after them")} (it looks again after 5 s, then every 2 s)");
        }
        finally
        {
            stays = false;
            ScorpionLog.Slow = false;
            ScorpionLog.Heard = null;
            rule.Value = ruled;
            HostOptions.Invalidate();
            watch.UnpatchSelf();
            if (others)
            {
                OtherHost.Remove();
            }
            Cured();
            calm();
            Protect(true);
            foreach (GameObject thing in made.Where(m => m != null))
            {
                PhotonNetwork.Destroy(thing);
            }
            foreach (GameObject block in blocks.Where(b => b != null))
            {
                Destroy(block);
            }
        }
    }

    /// <summary>How far a mob turns while it runs: the most within two seconds (running round a spot is about 800° then).</summary>
    private sealed class TurnOf
    {
        private readonly Queue<(float time, float turn)> turns = new Queue<(float time, float turn)>();
        private Vector3 heading, place;
        private bool begun;
        internal float Sum { get; private set; }
        internal float Most { get; private set; }

        internal void Step(Mob mob)
        {
            Vector3 way = Vector3.ProjectOnPlane(mob.transform.forward, Vector3.up), at = mob.transform.position;
            if (begun && mob.mobState == Mob.MobState.Walking && way.sqrMagnitude > 1e-4f && heading.sqrMagnitude > 1e-4f && Time.deltaTime > 0f && Goats.Flat(at, place) / Time.deltaTime > 0.1f)
            {
                float turn = Vector3.Angle(heading, way);
                turns.Enqueue((Time.time, turn));
                Sum += turn;
            }
            while (turns.Count > 0 && Time.time - turns.Peek().time > 2f)
            {
                Sum -= turns.Dequeue().turn;
            }
            Most = Mathf.Max(Most, Sum);
            heading = way;
            place = at;
            begun = true;
        }
    }

    /// <summary>One scorpion left to itself in the Mesa.</summary>
    private sealed class Crawler
    {
        internal Mob Mob;
        internal readonly TurnOf Turn = new TurnOf();
        internal Vector3 Home, Last;
        internal float Went, Circling, Standing, Awake, Before, Deepest, Treading;
        internal int Falls, Deep;
        internal bool Down;

        internal void Step()
        {
            Vector3 at = Mob.transform.position;
            float dt = Time.deltaTime, went = Goats.Flat(at, Last);
            bool walks = Mob.mobState == Mob.MobState.Walking;
            Turn.Step(Mob);
            Awake += dt;
            Went += walks ? went : 0f;
            Circling += Turn.Sum > 500f ? dt : 0f;
            if (walks && went < 0.1f * dt)
            {
                Standing += dt;
                Treading += dt * Mob.lerpedWalkSpeed;
            }
            if (!Down && Mob.mobState == Mob.MobState.RigidbodyControlled)
            {
                Down = true;
                Falls++;
                Before = Last.y;
            }
            else if (Down && walks)
            {
                Down = false;
                Fell(Before - at.y);
            }
            Last = at;
        }

        internal void Fell(float by)
        {
            Deepest = Mathf.Max(Deepest, by);
            Deep += by > 2f ? 1 : 0;
        }
    }

    /// <summary>The scorpions of a real Mesa: left to themselves, as they were and as they are now; and after a scout over its ground.</summary>
    private IEnumerator ScorpionMapCheck()
    {
        MapHandler map = Singleton<MapHandler>.Instance;
        int mesa = Array.FindIndex(map.segments, s => s.biome == Biome.BiomeType.Mesa);
        if (mesa < 0)
        {
            Info("the scorpions in the Mesa are skipped", "no Mesa on this map");
            yield break;
        }
        Character local = Local;
        Protect(true);
        if (!Map.InMesa)
        {
            MapHandler.JumpToSegment((Segment)mesa);
            yield return new WaitForSeconds(8f);
        }
        List<Mob> natural = FindObjectsByType<Scorpion>(FindObjectsSortMode.None).Cast<Mob>().ToList();
        List<Vector3> places = new List<Vector3>();
        foreach (Vector3 at in natural.Select(m => m.transform.position).Concat(FindObjectsByType<Spawner>(FindObjectsSortMode.None).Where(s => s.name.Contains("Scorpion")).SelectMany(s => s.GetSpawnSpots()).Where(t => t != null).Select(t => t.position)))
        {
            if (places.All(p => Vector3.Distance(p, at) > 1.5f))
            {
                places.Add(at);
            }
        }
        Info("scorpions in this Mesa", $"{natural.Count} live there ({natural.Count(m => m.sleeping)} asleep), {places.Count} places; by the rule {natural.Count(m => Mathf.Approximately(m.movementSpeed, A17_Hazards.ScorpionSpeed))} have had their new speed so far");
        if (places.Count == 0)
        {
            Fail("scorpions in the Mesa", "none");
            yield break;
        }
        ConfigEntry<bool> rule = UltimateAscent.Plugin.AscentSwitches[Lvl.Hazards];
        bool ruled = rule.Value;
        List<GameObject> made = new List<GameObject>();
        GameObject perch = null;
        Harmony watch = new Harmony("UltimateAscent.SmokeTest.scorpionmap");
        Action calm = CalmForMeasuring();
        try
        {
            foreach (Mob one in natural)
            {
                one.sleepDistance = 0f;
            }
            Vector3 over = places.OrderByDescending(p => p.y).First() + Vector3.up * 90f;
            perch = TestBlock("Scorpion lookout", over, new Vector3(4f, 0.5f, 4f), Vector3.forward);
            yield return WarpOnto(over + Vector3.up * 1.3f);
            string[] names = { "the game's (0.8 m/s)", "now (2.5 m/s)" };
            List<Crawler>[] rounds = new List<Crawler>[2];
            float[] farOff = new float[2];
            for (int i = 0; i < 2; i++)
            {
                rule.Value = i > 0;
                HostOptions.Invalidate();
                List<Crawler> crawlers = new List<Crawler>();
                foreach (Vector3 at in places)
                {
                    for (int n = 0; n < Mathf.CeilToInt(45f / places.Count); n++)
                    {
                        Mob mob = PhotonNetwork.InstantiateItemRoom("Scorpion", at + Quaternion.Euler(0f, n * 120f, 0f) * Vector3.forward * 0.4f + Vector3.up * 0.4f, Quaternion.identity).GetComponent<Mob>();
                        mob.sleepDistance = 5000f;
                        made.Add(mob.gameObject);
                        crawlers.Add(new Crawler { Mob = mob });
                    }
                }
                yield return new WaitForSeconds(4f);
                foreach (Crawler one in crawlers)
                {
                    one.Home = one.Last = one.Mob.transform.position;
                }
                for (float until = Time.time + 50f; Time.time < until;)
                {
                    yield return null;
                    foreach (Crawler one in crawlers)
                    {
                        one.Step();
                    }
                }
                foreach (Crawler one in crawlers.Where(c => c.Down))
                {
                    one.Fell(one.Before - one.Mob.transform.position.y);
                }
                rounds[i] = crawlers;
                farOff[i] = crawlers.Average(c => Vector3.Distance(c.Mob.transform.position, c.Home));
                float minutes = crawlers.Sum(c => c.Awake) / 60f;
                int under = crawlers.Count(c => NewMobs.UnderTheMap(c.Mob.transform.position, Vector3.up, terrainOnly: true));
                Info($"scorpions left to themselves, {names[i]}", $"{crawlers.Count} for 50 s: {crawlers.Sum(c => c.Went) / crawlers.Sum(c => c.Awake):0.00} m/s on average, running in circles {100f * crawlers.Sum(c => c.Circling) / crawlers.Sum(c => c.Awake):0} % of the time, standing {100f * crawlers.Sum(c => c.Standing) / crawlers.Sum(c => c.Awake):0} % (WalkSpeed {crawlers.Sum(c => c.Treading) / Mathf.Max(0.01f, crawlers.Sum(c => c.Standing)):0.00} then); "
                    + $"{crawlers.Sum(c => c.Falls) / minutes:0.00} falls a minute each, {crawlers.Sum(c => c.Deep) / minutes:0.000} deeper than 2 m (the deepest {crawlers.Max(c => c.Deepest):0.0} m; {crawlers.Count(c => c.Deep > 0)} of them); "
                    + $"{crawlers.Average(c => Vector3.Distance(c.Mob.transform.position, c.Home)):0.0} m from where they began at the end (the farthest {crawlers.Max(c => Vector3.Distance(c.Mob.transform.position, c.Home)):0.0}); under the map {under}");
                foreach (Crawler one in crawlers)
                {
                    PhotonNetwork.Destroy(one.Mob.gameObject);
                }
                yield return new WaitForSeconds(0.5f);
            }
            rule.Value = ruled;
            HostOptions.Invalidate();
            float Circles(int i) => rounds[i].Sum(c => c.Circling) / rounds[i].Sum(c => c.Awake);
            float Deep(int i) => rounds[i].Sum(c => c.Deep) / (rounds[i].Sum(c => c.Awake) / 60f);
            Check("looking around in the Mesa, scorpions do not run in circles more than the game's (17)", Circles(1) < Circles(0) + 0.03f, $"in circles {100f * Circles(1):0} % of the time, the game's turning on the spot {100f * Circles(0):0} %");
            Check("looking around in the Mesa, they stay on their ledges as the game's do, or better (17)", Deep(1) <= Deep(0) && farOff[1] < Mathf.Max(farOff[0] * 1.5f, 8f), $"{Deep(1):0.000} falls deeper than 2 m a minute each, the game's {Deep(0):0.000}; {farOff[1]:0.0} m from where they began after 50 s, the game's {farOff[0]:0.0}");

            // After a scout over the Mesa's ground: several at once, from all around (the poison is taken from the scout again and again, so that none lets go of them); each that has stung is gone.
            watch.Patch(AccessTools.Method(typeof(Scorpion), nameof(Scorpion.InflictAttack)), postfix: new HarmonyMethod(typeof(ScorpionLog), nameof(ScorpionLog.Stung)));
            watch.Patch(AccessTools.Method(typeof(Mob), nameof(Mob.CalcVars)), postfix: new HarmonyMethod(AccessTools.Method(typeof(ScorpionLog), nameof(ScorpionLog.RoundAndRound)), Priority.Last));
            int[] after = new int[2], came = new int[2];
            List<float>[] took = { new List<float>(), new List<float>() };
            List<string>[] late = { new List<string>(), new List<string>() };
            int stands = 0, pictures = 0;
            foreach (Vector3 at in places.OrderBy(p => p.y))
            {
                if (stands >= 6)
                {
                    break;
                }
                Vector3? stand = StandNear(at, 2f, 7f, seeIt: true);
                if (!stand.HasValue)
                {
                    continue;
                }
                Vector3 here = stand.Value + Vector3.up * 1.1f;
                yield return WarpOnto(here);
                if (Vector3.Distance(local.Center, here) > 2f)
                {
                    continue;
                }
                List<Vector3> starts = new List<Vector3>();
                for (int angle = 0; angle < 360 && starts.Count < 9; angle += 15)
                {
                    foreach (float reach in new[] { 8.5f, 7f, 5.5f })
                    {
                        if (Physics.Raycast(local.Center + Quaternion.Euler(0f, angle, 0f) * Vector3.forward * reach + Vector3.up * 3f, Vector3.down, out RaycastHit ground, 7f, HelperFunctions.terrainMapMask) && ground.normal.y > 0.6f
                            && !InsideSomething(ground.point + Vector3.up * 0.5f) && !Physics.Linecast(ground.point + ground.normal * 0.25f, local.Center, HelperFunctions.terrainMapMask))
                        {
                            starts.Add(ground.point);
                            break;
                        }
                    }
                }
                if (starts.Count < 3)
                {
                    continue;
                }
                stands++;
                for (int i = 0; i < 2; i++)
                {
                    ScorpionLog.NoStops = i == 0;
                    yield return WarpOnto(here);
                    List<Mob> pack = starts.Select(s => PhotonNetwork.InstantiateItemRoom("Scorpion", s + Vector3.up * 0.3f, Quaternion.identity).GetComponent<Mob>()).ToList();
                    made.AddRange(pack.Select(m => m.gameObject));
                    Dictionary<Mob, float> since = new Dictionary<Mob, float>();
                    int seen = ScorpionLog.Stings.Count;
                    float began = Time.time, warped = began;
                    bool shot = i == 0 || pictures >= 3;
                    while (Time.time - began < 17f && pack.Count > 0)
                    {
                        yield return null;
                        Afflictions.ClearPoisonAfflictions();
                        if (Vector3.Distance(local.Center, here) > 2f && Time.time > warped + 2.5f)
                        {
                            warped = Time.time;
                            local.photonView.RPC("WarpPlayerRPC", RpcTarget.All, here, false);
                        }
                        foreach (Mob one in pack.ToArray())
                        {
                            if (one.targetChar == local && !since.ContainsKey(one))
                            {
                                since[one] = Time.time;
                            }
                            if (ScorpionLog.Stings.Skip(seen).Any(s => s.by == one))
                            {
                                came[i]++;
                                took[i].Add(Time.time - since[one]);
                                pack.Remove(one);
                                PhotonNetwork.Destroy(one.gameObject);
                            }
                        }
                        Mob next = pack.OrderBy(m => Vector3.Distance(m.transform.position, local.Center)).FirstOrDefault();
                        if (next != null)
                        {
                            LookAtPoint(local, next.transform.position);
                            if (!shot && Time.time - began > 1.5f && Vector3.Distance(next.transform.position, local.Center) < 4.5f)
                            {
                                shot = true;
                                Screenshot($"scorpion-{++pictures}");
                            }
                        }
                    }
                    after[i] += since.Count;
                    foreach (Mob one in pack.Where(since.ContainsKey))
                    {
                        Vector3 to = local.Center - one.transform.position;
                        late[i].Add($"{to.magnitude:0.0} m off ({Vector3.ProjectOnPlane(to, one.normal).magnitude:0.0} m in its plane, the scout {to.y:+0.0;-0.0} m up), {one.mobState} on a slope of {Vector3.Angle(one.normal, Vector3.up):0}°, goes at {one.closeToTargetFactor:0.00}, {(one.targetChar == local ? "after them" : "let go")}, {(Physics.Linecast(one.Center(), local.Center, HelperFunctions.terrainMapMask) ? "out of sight" : "in sight")}");
                    }
                    foreach (Mob one in pack)
                    {
                        PhotonNetwork.Destroy(one.gameObject);
                    }
                    yield return new WaitForSeconds(0.3f);
                }
            }
            string Reached(int i) => $"{came[i]} of {after[i]} ({(took[i].Count > 0 ? took[i].Average() : 0f):0.0} s on average, the last after {(took[i].Count > 0 ? took[i].Max() : 0f):0.0})";
            Info("the ones who did not get there in 17 s", $"now: {string.Join("; ", late[1])}. Without the stopping: {string.Join("; ", late[0])}");
            Check("scorpions reach a scout over the Mesa's ground (17)", stands >= 3 && came[1] >= after[1] * 0.9f, $"at {stands} spots {Reached(1)}; without the stopping {Reached(0)}");
        }
        finally
        {
            ScorpionLog.NoStops = false;
            watch.UnpatchSelf();
            rule.Value = ruled;
            HostOptions.Invalidate();
            Afflictions.ClearPoisonAfflictions();
            calm();
            Protect(true);
            foreach (Mob one in natural.Where(m => m != null))
            {
                one.sleepDistance = 50f;
            }
            foreach (GameObject thing in made.Where(m => m != null))
            {
                PhotonNetwork.Destroy(thing);
            }
            if (perch != null)
            {
                Destroy(perch);
            }
        }
    }
}
