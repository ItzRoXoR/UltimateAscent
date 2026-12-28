using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using Photon.Pun;
using UltimateAscent.Core;
using UltimateAscent.Features;
using UltimateAscent.Features.Fixes;
using UnityEngine;
using Status = CharacterAfflictions.STATUSTYPE;

namespace UltimateAscent.SmokeTest;

/// <summary>
/// A fly trap and a scout who gets up off the ground in its hold (traphold, the Gloom, every ascent): standing, struggling with the
/// jump key, up an Anti-Rope beside it, thrown up by the Initiative gem; as in the game and now.
/// </summary>
internal sealed partial class Runner
{
    private IEnumerator TrapHoldCheck()
    {
        Character local = Local;
        Protect(true);
        yield return ToTheGloom();
        Action calm = CalmForMeasuring();
        Harmony tests = new Harmony("UltimateAscent.SmokeTest.traphold");
        tests.Patch(AccessTools.Method(typeof(CharacterInput), nameof(CharacterInput.Sample)), postfix: new HarmonyMethod(typeof(Runner), nameof(ClimbInput)));
        RopeAnchorWithRope spike = null;
        bool looking = true;
        IEnumerator NoGhosts()
        {
            while (looking)
            {
                if (Peak.GhostBallSpawner.Instance != null)
                {
                    Peak.GhostBallSpawner.Instance.tick = 0f;
                }
                SpiritsGone();
                yield return null;
            }
        }
        StartCoroutine(NoGhosts());
        try
        {
            VenusFlyTrap trap = null;
            Vector3 beside = default;
            // (The plants' own solid parts aside.)
            bool Free(Vector3 from, Vector3 to, float wide) => Physics.OverlapCapsule(from, to, wide, SolidGround, QueryTriggerInteraction.Ignore).All(c => c.GetComponentInParent<VenusFlyTrap>() != null);
            List<string> why = new List<string>();
            foreach (VenusFlyTrap one in FindObjectsByType<VenusFlyTrap>(FindObjectsSortMode.None).OrderBy(t => Vector3.Distance(t.transform.position, local.Center)))
            {
                Vector3 mouth = one.dragToPoint.position;
                string not = "no ground beside it";
                for (int k = 0; k < 24 && trap == null; k++)
                {
                    Vector3 at = mouth + Quaternion.Euler(0f, k * 45f, 0f) * Vector3.forward * (0.9f + 0.3f * (k / 8));
                    RaycastHit ground = Physics.RaycastAll(at + Vector3.up * 1.5f, Vector3.down, 7f, SolidGround, QueryTriggerInteraction.Ignore)
                        .Where(h => h.collider.GetComponentInParent<VenusFlyTrap>() == null).OrderBy(h => h.distance).FirstOrDefault();
                    if (ground.collider == null)
                    {
                        continue;
                    }
                    if (ground.normal.y < 0.7f)
                    {
                        not = $"too steep ({ground.normal.y:0.00})";
                    }
                    else if (!Free(ground.point + Vector3.up * 0.9f, ground.point + Vector3.up * 11f, 0.4f) || !Free(mouth + Vector3.up * 1f, mouth + Vector3.up * 9f, 0.5f))
                    {
                        not = $"something over it (its mouth {mouth.y - ground.point.y:0.0} m over the ground)";
                    }
                    else
                    {
                        (trap, beside) = (one, ground.point);
                    }
                }
                if (trap != null)
                {
                    break;
                }
                why.Add(not);
            }
            Info("fly traps looked at", why.Count == 0 ? "the first one will do" : string.Join("; ", why.GroupBy(w => w).Select(g => $"{g.Count()}x {g.Key}")));
            if (trap == null)
            {
                Fail("a fly trap with room over it", $"{why.Count} fly traps");
                yield break;
            }
            // (The game wakes them only with a scout near.)
            yield return WarpOnto(beside + Vector3.up * 1.1f);
            for (float until = Time.time + 8f; Time.time < until && !trap.enabled;)
            {
                yield return null;
            }
            yield return new WaitForSeconds(1f);
            if (!trap.enabled)
            {
                Fail("the fly trap wakes with a scout beside it", $"{Vector3.Distance(local.Center, trap.transform.position):0.0} m off");
                yield break;
            }
            float ground0 = beside.y;
            float Up() => local.Center.y - trap.dragToPoint.position.y;
            float Aside() => Vector3.ProjectOnPlane(local.Center - trap.dragToPoint.position, Vector3.up).magnitude;
            bool Held() => trap._targetPlayer == local;
            string Now() => $"{Up():0.0} m up{(Aside() > 0.5f ? $" ({Aside():0.0} aside)" : "")}{(Held() ? "" : " free")}";
            Info("a fly trap", $"{trap.name} at {trap.transform.position:0.0}, its mouth {trap.dragToPoint.position.y - ground0:0.00} m over the ground; drag {trap.extraDrag:0.00}, pull {trap.dragForce:0}, poison {trap.poisonDamage * 100f:0.0} every {trap.poisonFrequency:0.0} s");
            // (Struggling loosens its hold: here it goes on for as long as nothing else ends it.)
            bool keeping = false;
            float highest = float.NegativeInfinity;
            string loose = null;
            IEnumerator Keep()
            {
                bool was = false;
                while (looking)
                {
                    bool now = Held();
                    if (was && !now)
                    {
                        loose = loose ?? $"let go {Up():0.0} m up, {Aside():0.0} aside{(local.data.isRopeClimbing ? ", on the rope" : "")}, FlyTrap {Afflictions.GetCurrentStatus(Status.FlyTrap) * 100f:0}, {(local.data.passedOut ? "passed out" : "awake")}";
                    }
                    if (now)
                    {
                        highest = Mathf.Max(highest, Up());
                        if (keeping)
                        {
                            Afflictions.SetStatus(Status.FlyTrap, 0.45f);
                        }
                    }
                    was = now;
                    yield return null;
                }
            }
            StartCoroutine(Keep());
            IEnumerator Bitten()
            {
                keeping = false;
                Shield(true);
                if (Held())
                {
                    trap.LetGo();
                }
                Afflictions.SetStatus(Status.FlyTrap, 0f);
                yield return UntilUp(local);
                local.photonView.RPC("WarpPlayerRPC", RpcTarget.All, beside + Vector3.up * 1.1f, false);
                yield return new WaitForSeconds(0.6f);
                trap._cooldown = 0f;
                if (!Held())
                {
                    trap.view.RPC("RPC_BitePlayer", RpcTarget.All, local.photonView);
                }
                keeping = true;
                yield return new WaitForSeconds(0.3f);
                yield return UntilUp(local);
                highest = float.NegativeInfinity;
                loose = null;
            }

            yield return Bitten();
            List<string> stands = new List<string>();
            for (int i = 0; i < 4; i++)
            {
                yield return new WaitForSeconds(0.3f);
                stands.Add(Now());
            }
            highest = float.NegativeInfinity;
            climbKeys = true;
            for (float until = Time.time + 4f; Time.time < until;)
            {
                pressJump = Time.frameCount % 12 == 0;
                local.data.currentStamina = 1f;
                yield return null;
            }
            climbKeys = false;
            Check("on the ground a fly trap holds a scout as ever, struggling or not", Held() && highest < OffTheGround.TrapReach - 1f, $"the chest over its mouth: {string.Join(", ", stands)}; struggling with the jump key at most {highest:0.00} m up, held {Held()}");

            // Up an Anti-Rope beside it, bitten.
            Dictionary<bool, float> held2 = new Dictionary<bool, float>(), poisoned = new Dictionary<bool, float>();
            foreach (bool off in new[] { true, false })
            {
                OffTheGround.Off = off;
                if (spike == null)
                {
                    spike = AntiRope(beside);
                    yield return new WaitForSeconds(6f);
                }
                if (spike == null || spike.rope == null)
                {
                    Fail("an Anti-Rope beside the fly trap");
                    yield break;
                }
                yield return Bitten();
                bool began = Held();
                Meter poison = new Meter(Status.Poison);
                List<string> way = new List<string>();
                climbKeys = true;
                poisoned[off] = 0f;
                foreach (float high in new[] { 1.2f, 1.8f, 2.4f, 3f, 4f, 6f, 8f })
                {
                    yield return RopeTo(spike.rope, trap.dragToPoint.position.y + high);
                    float before = poison.Total;
                    for (float until = Time.time + 2.1f; Time.time < until;)
                    {
                        local.data.currentStamina = 1f;
                        yield return null;
                    }
                    poisoned[off] += Up() > OffTheGround.TrapReach ? poison.Total - before : 0f;
                    way.Add($"{Now()}: {(poison.Total - before) * 100f / 2.1f:0.0} poison a second{(local.data.isRopeClimbing ? "" : " (off the rope)")}");
                }
                poison.Stop();
                climbKeys = false;
                held2[off] = highest;
                Info($"bitten, then up a rope beside it, {(off ? "as in the game" : "now")}", $"held at the start {began}; {string.Join("; ", way)}; held up to {highest:0.0} m{(loose != null ? $"; {loose}" : "")}");
                local.refs.ropeHandling.Stop();
                yield return new WaitForSeconds(0.3f);
            }
            Check("up a rope a fly trap lets go of a scout (the game: it holds on and poisons)", held2[true] > 6f && held2[false] < OffTheGround.TrapReach + 0.8f && poisoned[false] <= 0f, // (taking hold of the rope jerks them up: a few decimetres a step)
                $"held up to {held2[true]:0.0} m over its mouth in the game, {held2[false]:0.0} now; higher than {OffTheGround.TrapReach:0.0} m {poisoned[true] * 100f:0} and {poisoned[false] * 100f:0} poison");
            // The clown chest's own plant (21), sprung up under the scout beside that rope.
            keeping = false;
            yield return UntilUp(local);
            Shield(true);
            trap._cooldown = 90f;
            local.photonView.RPC("WarpPlayerRPC", RpcTarget.All, beside + Vector3.up * 1.1f, false);
            yield return new WaitForSeconds(1.2f);
            ClownFlyTrap.Play(local, 0.45f);
            yield return new WaitForSeconds(0.8f);
            ClownFlyTrapPlant plant = ClownFlyTrap.Plants.LastOrDefault(p => p != null && p.Scout == local);
            bool caught = plant != null && plant.Holding && plant.Biting;
            float over = 0f;
            IEnumerator KeepToo()
            {
                while (looking && plant != null && plant.Holding)
                {
                    Afflictions.SetStatus(Status.FlyTrap, 0.45f);
                    over = Mathf.Max(over, local.Center.y - plant.HoldPoint.y);
                    yield return null;
                }
            }
            List<string> along = new List<string>();
            if (caught)
            {
                StartCoroutine(KeepToo());
                climbKeys = true;
                foreach (float high in new[] { 1f, 1.8f, 3.2f, 4.5f })
                {
                    float mouth = plant != null ? plant.HoldPoint.y : beside.y + 1f;
                    yield return RopeTo(spike.rope, mouth + high);
                    along.Add($"{local.Center.y - mouth:0.0} m up {(plant != null && plant.Holding ? "held" : "free")}");
                }
                climbKeys = false;
                local.refs.ropeHandling.Stop();
            }
            Check("the clown chest's fly trap lets go of them up there, too", caught && over > 1.5f && over < OffTheGround.TrapReach + 0.8f && (plant == null || !plant.Holding) && Afflictions.GetCurrentStatus(Status.FlyTrap) <= 0f,
                $"caught {caught}; {string.Join(", ", along)}; held up to {over:0.0} m, its grip on the bar then {Afflictions.GetCurrentStatus(Status.FlyTrap) * 100f:0}");
            yield return new WaitForSeconds(0.5f);
            TakeRopeDown(spike);
            spike = null;

            // The gem in its hold.
            Item gem = ItemByName("Amulet_SuperJump");
            yield return Bitten();
            yield return SpawnIntoHand(gem);
            held.GetComponent<Peak.Action_SuperJumpAmulet>().RunAction();
            yield return new WaitForSeconds(4f);
            Info("thrown up by the gem in its hold", $"at most {highest:0.0} m over its mouth{(loose != null ? $"; {loose}" : ", held all the while")}");
            yield return PutAway(gem);
        }
        finally
        {
            OffTheGround.Off = false;
            looking = false;
            climbKeys = holdUp = holdDown = pressJump = false;
            tests.UnpatchSelf();
            local.refs.climbing.StopAnyClimbing();
            TakeRopeDown(spike);
            Protect(false);
            Afflictions.SetStatus(Status.FlyTrap, 0f);
            calm();
            Protect(true);
        }
    }
}
