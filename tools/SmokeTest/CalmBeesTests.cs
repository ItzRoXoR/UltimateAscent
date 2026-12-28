using System;
using System.Collections;
using System.Collections.Generic;
using HarmonyLib;
using Photon.Pun;
using UltimateAscent.Core;
using UltimateAscent.Features;
using UnityEngine;

namespace UltimateAscent.SmokeTest;

/// <summary>
/// Calm bees notice a scout 6 m from them (calmbees, every ascent): the scout walks up to a hive until its bees have noticed them,
/// then runs away until they have given up; as in the game (5 and 6 m) and with the rule (6 and 7 m). Then up to the hive with a
/// burning Torch: they notice that scout too, and stay 5 m off.
/// </summary>
internal sealed partial class Runner
{
    private IEnumerator CalmBeesCheck()
    {
        Character local = Local;
        A17_BeeAmbush.HeldOff = true;
        Action calm = CalmForMeasuring();
        Harmony keys = new Harmony("UltimateAscent.SmokeTest.calmbees");
        keys.Patch(AccessTools.Method(typeof(CharacterInput), nameof(CharacterInput.Sample)), postfix: new HarmonyMethod(typeof(Runner), nameof(ForceInput)));
        List<GameObject> made = new List<GameObject>();
        List<BeeWatch> watches = new List<BeeWatch>();
        try
        {
            Protect(true);
            yield return UntilUp(local);
            bool lane = GhostLane(local.Center, 24f, out Vector3 spot, out Vector3 along, out _) || GhostLane(local.Center, 18f, out spot, out along, out _);
            if (!lane)
            {
                spot = local.Center + Vector3.up * 45f;
                along = Vector3.forward;
                made.Add(TestBlock("floor", spot + along * 8f + Vector3.down * 0.5f, new Vector3(40f, 1f, 70f), along));
            }
            Info("calm bees: where", $"{(lane ? "open ground" : "a floor in the air")} in the {Map.CurrentPlace}, ascent {Rules.Level}");
            Vector3 home = spot + along * 15f;

            void Go(Vector3 way, bool sprint)
            {
                local.data.lookValues = new Vector2(Quaternion.LookRotation(way).eulerAngles.y, 0f);
                forcedMove = new Vector2(0f, 1f);
                forcedSprint = sprint;
                forcingInput = true;
            }
            void Stop()
            {
                forcingInput = false;
                forcedMove = Vector2.zero;
                forcedSprint = false;
            }
            float[] noticed = { -1f, -1f }, gaveUp = { -1f, -1f };
            string ranges = "";
            foreach ((bool off, bool torch) in new[] { (true, false), (false, false), (true, true), (false, true) })
            {
                int k = off ? 0 : 1;
                CalmBees.Off = off;
                yield return WarpOnto(spot + Vector3.up);
                yield return UntilUp(local);
                GameObject hiveMade = PhotonNetwork.InstantiateItemRoom("Beehive", home + Vector3.up * 0.6f, Quaternion.identity);
                made.Add(hiveMade);
                Beehive hive = hiveMade.GetComponent<Beehive>();
                for (float until = Time.time + 5f; Time.time < until && hive.currentBees == null;)
                {
                    yield return null;
                }
                BeeSwarm swarm = hive.currentBees;
                if (swarm == null)
                {
                    Fail("a beehive with its bees");
                    yield break;
                }
                if (torch)
                {
                    yield return SpawnIntoHand(TorchItem.Template);
                    yield return LightHeld(held);
                    held.GetComponent<Lantern>().fuel = 40f;
                }
                yield return new WaitForSeconds(1.2f);
                BeeWatch watch = BeeWatch.On(swarm, local);
                watches.Add(watch);
                float Away() => Vector3.Distance(local.Center, swarm.transform.position);
                Vector3 To() => Vector3.ProjectOnPlane(hive.transform.position - local.Center, Vector3.up);

                // Up to the hive, by the key for forwards.
                float at = -1f;
                for (float until = Time.time + 9f; Time.time < until && at < 0f && To().magnitude > 2f;)
                {
                    Go(To(), false);
                    yield return null;
                    at = swarm.currentAggroCharacter == local ? Away() : -1f;
                }
                Stop();
                if (torch)
                {
                    float near = To().magnitude;
                    yield return new WaitForSeconds(0.3f);
                    watch.Clear();
                    yield return new WaitForSeconds(3f);
                    if (off)
                    {
                        Check("without the rule a scout with a burning Torch gets to the hive unnoticed", at < 0f && near < 2.5f, $"noticed {(at < 0f ? "never" : $"at {at:0.00} m")}, {near:0.0} m from the hive");
                    }
                    else
                    {
                        Check("calm bees notice a scout with a burning Torch where it holds them off, and stay 5 m away", at > 6f && at < CalmBees.NoticesTorch && watch.After && watch.Bee > 4.95f && !swarm.beesAngry,
                            $"noticed at {at:0.00} m, {near:0.0} m from the hive; then for 3 s: after the scout {watch.After}, angry {swarm.beesAngry}; {watch}");
                    }
                    yield return PutAway(TorchItem.Template);
                }
                else
                {
                    noticed[k] = at;
                    ranges += $"{(off ? "in the game" : "; now")} calm {swarm.defaultAggroDistance:0.#} m, gives up beyond {swarm.deAggroDistance:0.#} m, angry {swarm.hiveAggroDistance:0.#} m";

                    // And away from them, running.
                    for (float until = Time.time + 5f; Time.time < until && swarm.currentAggroCharacter == local;)
                    {
                        local.data.currentStamina = 1f;
                        Go(-To(), true);
                        yield return null;
                        gaveUp[k] = Away();
                    }
                    gaveUp[k] = swarm.currentAggroCharacter == null ? gaveUp[k] : -1f;
                    Stop();
                }
                yield return null;
                TakeBeesAway(swarm);
                PhotonNetwork.Destroy(hiveMade);
                made.Remove(hiveMade);
                yield return new WaitForSeconds(0.3f);
            }
            Check("calm bees notice a scout who comes within 6 m of them (the game: 5 m)", Mathf.Abs(noticed[0] - 4.95f) < 0.15f && Mathf.Abs(noticed[1] - 5.95f) < 0.15f,
                $"noticed at {noticed[0]:0.00} m in the game, {noticed[1]:0.00} m now; {ranges}");
            Check("they give up a metre farther out, as in the game", Mathf.Abs(gaveUp[0] - 6.05f) < 0.25f && Mathf.Abs(gaveUp[1] - 7.05f) < 0.25f, $"given up at {gaveUp[0]:0.00} m in the game, {gaveUp[1]:0.00} m now");
        }
        finally
        {
            CalmBees.Off = false;
            A17_BeeAmbush.HeldOff = false;
            forcingInput = false;
            forcedMove = Vector2.zero;
            forcedSprint = false;
            keys.UnpatchSelf();
            foreach (BeeWatch watch in watches)
            {
                TakeBeesAway(watch.Swarm);
                watch.Over();
            }
            foreach (GameObject thing in made)
            {
                if (thing != null)
                {
                    Destroy(thing);
                }
            }
            calm();
            Protect(true);
        }
    }
}
