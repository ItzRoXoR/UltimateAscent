using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using Photon.Pun;
using UltimateAscent.Features;
using UltimateAscent.Features.Fixes;
using UnityEngine;

namespace UltimateAscent.SmokeTest;

/// <summary>The Scoutmaster's darkness goes from a scout's screen with his hunt (huntdark, only when asked, every ascent).</summary>
internal sealed partial class Runner
{
    /// <summary>What this game says about whom the Scoutmaster is after: when, to whom, after whom (-1: nobody) and for how long.</summary>
    private static class SaidOfHim
    {
        internal static readonly List<(float at, RpcTarget to, int after, float time)> All = new List<(float, RpcTarget, int, float)>();
        private static Harmony patches;

        private static void Note(string __0, RpcTarget __1, object[] __2)
        {
            if (__0 == "RPCA_SetCurrentTarget")
            {
                All.Add((Time.time, __1, (int)__2[0], (float)__2[1]));
            }
        }

        internal static void Listen()
        {
            All.Clear();
            patches = new Harmony("UltimateAscent.SmokeTest.SaidOfHim");
            patches.Patch(AccessTools.Method(typeof(PhotonView), nameof(PhotonView.RPC), new[] { typeof(string), typeof(RpcTarget), typeof(object[]) }), new HarmonyMethod(typeof(SaidOfHim), nameof(Note)));
        }

        internal static void Stop()
        {
            patches?.UnpatchSelf();
            patches = null;
        }
    }

    /// <summary>
    /// A hunt somebody called for, 10 m from the scout: they die of something else, their player watches another scout, they are revived. First as
    /// in the game, then with the fix. Then what the host's game tells the others when a hunt's time is over and when he drops one by himself;
    /// and the same seen from a guest's game, told of the end a moment before its own clock has it over: as the game tells it (dark for good,
    /// past a death and a revival), then as the host's game with the fix does. And how dark it is there by how far off he is.
    /// </summary>
    private IEnumerator HuntDarkCheck()
    {
        const float Dim = 0.05f;
        Character local = Local;
        if (!Scoutmaster.GetPrimaryScoutmaster(out Scoutmaster him) || him.preventSpawning)
        {
            Fail("the Scoutmaster is there", "none, or he is switched off");
            yield break;
        }
        Vector3 home = local.Center;
        GameObject floor = FloorInTheSky(home, 40f, 14f, out Vector3 middle, out Vector3 along);
        if (floor == null)
        {
            Fail("room for the hunt (a floor in the open air)", "none found");
            yield break;
        }
        float Dark() => him.mat.GetFloat(him.STRENGTHID);
        bool Hunted() => him.currentTarget == local;
        bool standsBy = true, led = false;
        float lives = 0f;
        DeathWatch watch = null;
        StandIn his = null;
        void Forget()
        {
            him.targetForcedUntil = 0f;
            him.SetCurrentTarget(null);
            A11_RuleZero.Reset();
        }
        void Beside() => him.character.photonView.RPC("WarpPlayerRPC", RpcTarget.All, middle + along * 11f + Vector3.up * 1.2f, false);
        string Words(IEnumerable<(float at, RpcTarget to, int after, float time)> said) =>
            string.Join(", ", said.Select(s => $"to {s.to}: {(s.after < 0 ? "nobody" : "the scout")}{(s.time > 0f ? s.time < 0.01f ? ", no time left" : $", {s.time:0} s" : "")}"));
        Action calm = CalmForMeasuring();
        try
        {
            Protect(true);
            expectingDeath = true;
            SaidOfHim.Listen();
            yield return UntilUp(local);
            yield return WarpOnto(middle + Vector3.up * 1.2f);
            watch = new DeathWatch(local);
            yield return MakeStandIn(watch.Other, watch.Place);
            watch.EachFrame = () =>
            {
                if (standsBy)
                {
                    // He stands where he is and grabs nobody: whom he is after and how near he is is all that counts here.
                    him.chillForSeconds = 1f;
                    him.tpCounter = 0f;
                }
                his?.Stay();
                if (led && Time.time >= lives)
                {
                    lives = Time.time + 0.5f;
                    OtherHost.Lives();
                }
            };
            him.chillForSeconds = 1f;
            Forget();
            Beside();
            yield return watch.Wait(2f);

            // The host's own screen, a hunt with its time still to run.
            foreach (bool old in new[] { true, false })
            {
                ScoutmasterFixes.HuntsAsInTheGame = old;
                him.SetCurrentTarget(local, 70f);
                yield return watch.Wait(10f, () => Dark() > 0.6f);
                float alive = Dark(), off = him.distanceToTarget;
                watch.Die();
                yield return watch.Wait(1f);
                bool after = Hunted();
                yield return watch.WatchOther();
                bool watched = watch.Watching;
                yield return watch.Revive();
                yield return watch.Wait(4f);
                float revived = Dark(), left = him.targetForcedUntil - Time.time;
                bool on = Hunted();
                Screenshot("huntdark-" + (old ? "before" : "now"));
                yield return watch.Wait(0.5f);
                string what = $"{alive:0.00} dark with him {off:0} m off; dead, he is still after them {after}, their player watches another scout {watched}; 4 s after the revival still after them {on} "
                    + $"({Mathf.Max(0f, left):0} s of it left), {revived:0.00} dark";
                if (old)
                {
                    Check("as in the game, a hunt somebody called for goes on past its scout's death: revived, their screen is dark again (the bug)", alive > 0.6f && watched && after && on && revived > 0.5f, what);
                }
                else
                {
                    Check("his hunt is over with its scout's death, and their screen is clear after the revival", alive > 0.6f && watched && !after && !on && revived < Dim, what);
                }
                Forget();
                yield return watch.Wait(1f);
            }

            // What the others are told.
            Dictionary<bool, List<(float at, RpcTarget to, int after, float time)>> ends = new Dictionary<bool, List<(float, RpcTarget, int, float)>>();
            foreach (bool old in new[] { true, false })
            {
                ScoutmasterFixes.HuntsAsInTheGame = old;
                Forget();
                Beside();
                yield return watch.Wait(1.5f);
                him.SetCurrentTarget(local, 2.5f);
                yield return watch.Wait(1.5f);
                SaidOfHim.All.Clear();
                standsBy = false;
                him.chillForSeconds = 0f;
                int from = Time.frameCount;
                yield return watch.Wait(4f, () => !Hunted());
                int frames = Time.frameCount - from;
                bool ended = !Hunted();
                standsBy = true;
                yield return watch.Wait(0.3f);
                List<(float at, RpcTarget to, int after, float time)> said = SaidOfHim.All.ToList();
                ends[old] = old ? said.Skip(said.Count - 1).ToList() : said;
                // (As his chase does with a scout long out of sight, one time in ten.)
                him.SetCurrentTarget(local);
                yield return watch.Wait(0.3f);
                bool again = Hunted();
                SaidOfHim.All.Clear();
                him.currentTarget = null;
                yield return watch.Wait(0.3f);
                List<(float at, RpcTarget to, int after, float time)> dropped = SaidOfHim.All.ToList();
                string what = $"in the last {frames} frames of a hunt {said.Count} messages: {Words(said.Take(1))}{(said.Count > 1 ? " ... " + Words(said.Skip(Math.Max(1, said.Count - 2))) : "")}; "
                    + $"dropped by himself: {(dropped.Count == 0 ? "nothing said" : Words(dropped))}";
                if (old)
                {
                    Check("as in the game, the others are told \"nobody\" in every frame, never in a way that counts before their own clock has the hunt over, and nothing when he drops it by himself (the bug)",
                        ended && again && said.Count >= frames - 2 && frames > 20 && said.All(s => s.after < 0 && s.time == 0f) && dropped.Count == 0, what);
                }
                else
                {
                    Check("the others are told once he is after nobody any more, so that it counts, and nothing before", ended && again && said.Count == 3 && Ends(said.Skip(1)) && Ends(dropped), what);
                }
            }

            // Seen from a guest's game.
            ScoutmasterFixes.HuntsAsInTheGame = false;
            Forget();
            Beside();
            yield return watch.Wait(1.5f);
            led = true;
            OtherHost.Enter();
            yield return watch.Wait(0.5f);
            bool guest = !him.view.IsMine && !PhotonNetwork.IsMasterClient;
            foreach (bool old in new[] { true, false })
            {
                ScoutmasterFixes.HuntsAsInTheGame = old;
                // (How far off he is, only the host's game works out in the game: 0 on all the others, as if he stood beside them.)
                him.distanceToTarget = 0f;
                OtherHost.Calls(him.view, "RPCA_SetCurrentTarget", local.photonView.ViewID, 5f);
                float over = Time.time + 5f;
                yield return watch.Wait(8f, () => Time.time >= over - 0.1f);
                bool hunted = Hunted();
                float dark = Dark(), early = over - Time.time;
                foreach ((float _, RpcTarget _, int after, float time) in ends[old])
                {
                    OtherHost.Calls(him.view, "RPCA_SetCurrentTarget", after, time);
                }
                yield return watch.Wait(9f);
                bool stays = Hunted();
                float later = Dark();
                string what = $"a guest's game {guest}; hunted {hunted}, {dark:0.00} dark; told of the end {early:0.00} s before its own clock has it over ({Words(ends[old])}); 9 s later after them {stays}, {later:0.00} dark";
                if (old)
                {
                    watch.Die();
                    yield return watch.WatchOther();
                    bool watched = watch.Watching;
                    float dead = Dark();
                    yield return watch.Revive();
                    yield return watch.Wait(4f);
                    Screenshot("huntdark-guest-before");
                    yield return watch.Wait(0.5f);
                    Check("as in the game, a player who is not the host is left with the darkness for good, past a death and a revival (the bug)",
                        guest && hunted && dark > 0.8f && stays && later > 0.9f && watched && dead > 0.9f && Dark() > 0.9f && !local.data.dead, what + $"; dead {dead:0.00}, revived {Dark():0.00}");
                }
                else
                {
                    Screenshot("huntdark-guest-now");
                    yield return watch.Wait(0.5f);
                    Check("told as the host's game does now, they are rid of it", guest && hunted && dark > 0.65f && !stays && later < Dim, what + $"; he was {Vector3.Distance(him.character.Center, local.Center):0} units off");
                }
            }

            // And how dark it is there, by how far off he is: none from 50 units on, all dark at 5.
            his = new StandIn { Scout = him.character };
            List<string> shades = new List<string>();
            bool right = true;
            float far = 0f;
            foreach ((bool old, float off, float wanted) in new[] { (false, 200f, 0f), (false, 27.5f, 0.5f), (false, 5f, 1f), (true, 200f, 1f) })
            {
                ScoutmasterFixes.HuntsAsInTheGame = old;
                if (old)
                {
                    him.distanceToTarget = 0f;
                }
                his.Put(local.Center + along * off);
                OtherHost.Calls(him.view, "RPCA_SetCurrentTarget", local.photonView.ViewID, 30f);
                yield return watch.Wait(9f);
                float is_ = Vector3.Distance(him.character.Center, local.Center), dark = Dark();
                bool good = Hunted() && Mathf.Abs(is_ - off) < 1f && Mathf.Abs(dark - wanted) < 0.06f;
                right &= old || good;
                far = old && good ? dark : far;
                shades.Add($"{(old ? "as in the game " : "")}{is_:0.0} units off {dark:0.00}");
                if (off > 100f)
                {
                    Screenshot("huntdark-guest-far-" + (old ? "before" : "now"));
                    yield return watch.Wait(0.5f);
                }
            }
            Check("as in the game, a player who is not the host has it at its darkest with him 200 units off (the bug)", guest && far > 0.9f, string.Join("; ", shades));
            Check("now it gets darker for them, too, the nearer he is", guest && right, string.Join("; ", shades));
        }
        finally
        {
            ScoutmasterFixes.HuntsAsInTheGame = false;
            SaidOfHim.Stop();
            if (led)
            {
                OtherHost.Remove();
            }
            if (his != null)
            {
                his = null;
                foreach (Bodypart part in him.character.refs.ragdoll.partList)
                {
                    part.Rig.isKinematic = false;
                }
                him.character.photonView.RPC("WarpPlayerRPC", RpcTarget.All, Character.ScoutmasterHideySpot, false);
            }
            Forget();
            watch?.End();
            calm();
            Protect(true);
            expectingDeath = false;
        }
        yield return BackTo(home);
        Destroy(floor);

        static bool Ends(IEnumerable<(float at, RpcTarget to, int after, float time)> said)
        {
            (float at, RpcTarget to, int after, float time)[] two = said.ToArray();
            return two.Length == 2 && two.All(s => s.to == RpcTarget.All && s.after == -1) && two[0].time > 0f && two[0].time < 0.001f && two[1].time == 0f;
        }
    }
}
