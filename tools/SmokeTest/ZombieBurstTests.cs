using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using BepInEx.Configuration;
using HarmonyLib;
using Photon.Pun;
using UltimateAscent.Core;
using UltimateAscent.Features;
using UnityEngine;
using Zorro.Core;
using Status = CharacterAfflictions.STATUSTYPE;

namespace UltimateAscent.SmokeTest;

/// <summary>
/// A zombie that jumps at the scout and misses bursts as it hits the ground, every time, like the Shroomberry that bursts (zombieburst, 17): when
/// and where, what it does to the scout (thrown back and knocked down as by the berry's, no spores) and to the zombies beside them (nothing), that
/// a bite brings none, nor a miss with ascent 17 switched off, and what the first one costs in a frame. And that the peak's zombies do not burst
/// (peakburst).
/// </summary>
internal sealed partial class Runner
{
    /// <summary>One jump of a zombie, as it was seen.</summary>
    private sealed class JumpSeen
    {
        /// <summary>After its beginning (s): when it was over, and when the burst came (-1: never).</summary>
        internal float Over = -1f, Burst = -1f;

        /// <summary>At the burst: how high (m) its middle and its highest part were above the ground, how fast its hips went up or down, how far the scout was from it.</summary>
        internal float Middle, Highest, Speed, Away;

        /// <summary>The scout: how long they were knocked down for (s), how far they flew in 2 s (m), what came onto their bar.</summary>
        internal float Down, Flew;
        internal string Bar = "";
        internal float Spores;

        /// <summary>The longest frame (ms) within 0.3 s of the burst, and in the second before it.</summary>
        internal float Longest, Before;

        internal bool Bitten;

        public override string ToString() => Over < 0f ? "it did not jump"
            : Burst < 0f ? $"over after {Over:0.00} s{(Bitten ? " with a bite" : "")}, no burst"
            : $"over after {Over:0.00} s, burst {Burst - Over:0.00} s later with its middle {Middle:0.00} m above the ground (its highest part {Highest:0.00} m, {Speed:0.0} m/s up or down), {Away:0.0} m from the scout: down for {Down:0.00} s, {Flew:0.0} m away 2 s later, on the bar: {(Bar == "" ? "nothing" : Bar)}; longest frame {Longest:0.0} ms ({Before:0.0} before)";
    }

    /// <summary>The way out of here with the most level, open ground (at most so far), and how far that is.</summary>
    private static float OpenWay(Vector3 from, float far, out Vector3 way)
    {
        way = Vector3.forward;
        float best = 0f, bestRough = float.MaxValue;
        for (int turn = 0; turn < 36; turn++)
        {
            Vector3 along = Quaternion.Euler(0f, turn * 10f, 0f) * Vector3.forward;
            float reached = 0f, height = from.y, rough = 0f;
            for (float step = 1f; step <= far; step += 1f)
            {
                Vector3 at = from + along * step;
                at.y = height;
                if (!Physics.Raycast(at + Vector3.up * 2.5f, Vector3.down, out RaycastHit ground, 4f, HelperFunctions.terrainMapMask, QueryTriggerInteraction.Ignore)
                    || Mathf.Abs(ground.point.y - height) > 0.45f || ground.normal.y < 0.85f
                    || Physics.CheckSphere(ground.point + Vector3.up * 1.2f, 0.6f, HelperFunctions.terrainMapMask, QueryTriggerInteraction.Ignore))
                {
                    break;
                }
                rough = Mathf.Max(rough, Mathf.Abs(ground.point.y - from.y));
                height = ground.point.y;
                reached = step;
            }
            if (reached > best + 0.5f || reached > best - 0.5f && rough < bestRough)
            {
                best = reached;
                bestRough = rough;
                way = along;
            }
        }
        return best;
    }

    private static float AboveTheGround(Vector3 at) => Physics.Raycast(at + Vector3.up * 0.1f, Vector3.down, out RaycastHit ground, 60f, HelperFunctions.terrainMapMask, QueryTriggerInteraction.Ignore) ? ground.distance - 0.1f : 99f;

    private static void PassThrough(MushroomZombie zombie, Character scout, bool through)
    {
        foreach (Collider a in zombie.GetComponentsInChildren<Collider>(true))
        {
            foreach (Collider b in scout.GetComponentsInChildren<Collider>(true))
            {
                Physics.IgnoreCollision(a, b, through);
            }
        }
    }

    /// <summary>The next jump of this zombie, from its beginning to 2 s after its burst (or 4 s after it was over).</summary>
    private IEnumerator NextJump(MushroomZombie zombie, MushroomZombieBiteCollider teeth, JumpSeen seen, string picture, float wait = 40f)
    {
        Character local = Local;
        for (float until = Time.time + wait; Time.time < until && zombie != null && zombie.currentState != MushroomZombie.State.Lunging;)
        {
            yield return null;
        }
        if (zombie == null || zombie.currentState != MushroomZombie.State.Lunging)
        {
            yield break;
        }
        float began = Time.time, bite = teeth.lastBitLocalCharacter;
        int bursts = ZombieBursts.Bursts;
        GameObject camera = null;
        List<float> frames = new List<float>();
        CharacterAfflictions body = local.refs.afflictions;
        Vector3 stood = default;
        float atBurst = 0f;
        int pictures = 0;
        try
        {
            while (zombie != null)
            {
                float now = Time.time - began;
                if (seen.Over < 0f && zombie.currentState != MushroomZombie.State.Lunging)
                {
                    seen.Over = now;
                    seen.Bitten = teeth.lastBitLocalCharacter > bite;
                    // What comes is let through onto the bar from here on.
                    Protect(false);
                    ClearStatuses(body);
                    if (picture != null)
                    {
                        Vector3 side = Vector3.Cross(Vector3.up, zombie.character.Center - local.Center);
                        side = side.sqrMagnitude > 0.1f ? side.normalized : Vector3.right;
                        Vector3 middle = (zombie.character.Center + local.Center) / 2f;
                        camera = WatchFrom(middle + side * 9f + Vector3.up * 3f, middle);
                    }
                }
                if (seen.Burst < 0f && ZombieBursts.Bursts > bursts)
                {
                    seen.Burst = now;
                    atBurst = Time.time;
                    Vector3 at = zombie.character.Center;
                    seen.Middle = AboveTheGround(at);
                    seen.Highest = zombie.character.refs.ragdoll.partList.Max(p => AboveTheGround(p.Rig.position));
                    seen.Speed = Mathf.Abs(zombie.character.refs.hip.Rig.linearVelocity.y);
                    seen.Away = Vector3.Distance(at, local.Center);
                    seen.Before = frames.Count > 0 ? frames.Skip(Mathf.Max(0, frames.Count - 60)).Max() : 0f;
                    frames.Clear();
                    stood = local.Center;
                }
                frames.Add(Time.unscaledDeltaTime * 1000f);
                if (seen.Burst >= 0f)
                {
                    float since = Time.time - atBurst;
                    if (since < 0.3f)
                    {
                        seen.Longest = Mathf.Max(seen.Longest, frames[frames.Count - 1]);
                    }
                    seen.Down = Mathf.Max(seen.Down, local.data.fallSeconds);
                    seen.Spores = Mathf.Max(seen.Spores, body.GetCurrentStatus(Status.Spores) + body.GetCurrentStatus(Status.Poison));
                    if (picture != null && pictures < 4 && since >= new[] { 0.06f, 0.25f, 0.6f, 1.2f }[pictures])
                    {
                        Screenshot($"{picture}-{++pictures}");
                    }
                    if (since >= 2f)
                    {
                        break;
                    }
                }
                else if (seen.Over >= 0f && now - seen.Over > 4f)
                {
                    break;
                }
                yield return null;
            }
            seen.Flew = seen.Burst >= 0f ? Vector3.Distance(stood, local.Center) : 0f;
            seen.Bar = string.Join(", ", CareStatuses.Where(s => body.GetCurrentStatus(s) > 0.001f).Select(s => $"{s} {body.GetCurrentStatus(s) * 100f:0.#}"));
        }
        finally
        {
            Protect(true);
            ClearStatuses(body);
            if (camera != null)
            {
                Destroy(camera);
            }
        }
    }

    private IEnumerator ZombieBurstCheck()
    {
        if (!Rules.Enabled(Lvl.Hazards))
        {
            Info("the zombies' burst is not checked", $"testing ascent {target}");
            yield break;
        }
        Character local = Local;
        Protect(true);
        HeldWeather.Hold(true);
        yield return UntilUp(local);
        Vector3 home = GroundUnder(local.Center);
        float open = OpenWay(home, 14f, out Vector3 way);
        Info("the open way for the zombie", $"{open:0} m");
        ConfigEntry<bool> hazards = UltimateAscent.Plugin.AscentSwitches[Lvl.Hazards];
        bool saved = hazards.Value;
        Vector2 look = local.data.lookValues;
        Harmony keys = new Harmony("UltimateAscent.SmokeTest.zombieburst");
        keys.Patch(AccessTools.Method(typeof(CharacterInput), "Sample"), postfix: new HarmonyMethod(typeof(Runner), nameof(StillMouse)));
        Caption caption = Caption.Show();
        caption.Title = "A zombie that misses its jump";
        List<MushroomZombie> made = new List<MushroomZombie>();
        IEnumerator Back(Vector3 at)
        {
            yield return UntilUp(local);
            local.photonView.RPC("WarpPlayerRPC", RpcTarget.All, at + Vector3.up, false);
            yield return new WaitForSeconds(1.2f);
            Protect(true);
        }
        try
        {
            local.data.lookValues = new Vector2(Quaternion.LookRotation(way).eulerAngles.y, -5f);
            MushroomZombie zombie = ZombieAt(home + way * Mathf.Clamp(open - 1f, 6f, 10f), home);
            MushroomZombieBiteCollider teeth = zombie != null ? zombie.GetComponentInChildren<MushroomZombieBiteCollider>(true) : null;
            if (teeth == null)
            {
                Fail("a mushroom zombie for its burst", "the game's MushroomZombie could not be made");
                yield break;
            }
            made.Add(zombie);
            // Two more, asleep, on either side of the scout.
            Vector3 aside = Vector3.Cross(Vector3.up, way).normalized;
            foreach (float side in new[] { -2.5f, 2.5f })
            {
                Vector3 at = home + aside * side;
                if (Physics.Raycast(at + Vector3.up * 2.5f, Vector3.down, out RaycastHit ground, 6f, HelperFunctions.terrainMapMask, QueryTriggerInteraction.Ignore) && ZombieAt(ground.point, home) is MushroomZombie sleeper && sleeper != null)
                {
                    made.Add(sleeper);
                    PassThrough(sleeper, local, true);
                }
            }
            PassThrough(zombie, local, true);
            yield return new WaitForSeconds(2.5f);
            A17_Hazards.ZombieRules(zombie);
            zombie.WakeUpFromSleep();
            List<MushroomZombie> sleepers = made.Skip(1).ToList();
            string Sleep() => string.Join(", ", sleepers.Select(s => s == null ? "gone" : $"{s.currentState}, down for {s.character.data.fallSeconds:0.0} s"));

            int jumps = ZombieBursts.Jumps, bursts = ZombieBursts.Bursts, shown = ZombieBursts.Shown;
            List<JumpSeen> missed = new List<JumpSeen>();
            // (A sleeping one is down for 10 s all the time; knocked down it wakes, and its time runs.)
            int disturbed = 0;
            bool watching = true;
            IEnumerator WatchSleepers()
            {
                while (watching)
                {
                    disturbed += sleepers.Count(s => s != null && (s.currentState != MushroomZombie.State.Sleeping || s.character.data.fallSeconds < 9.5f));
                    yield return null;
                }
            }
            StartCoroutine(WatchSleepers());
            for (int time = 0; time < 2; time++)
            {
                caption.Under = time == 0 ? "it goes through the scout" : "and again";
                JumpSeen seen = new JumpSeen();
                yield return NextJump(zombie, teeth, seen, time == 0 ? "zombieburst" : null);
                missed.Add(seen);
                Info($"missed jump {time + 1}", seen.ToString() + $"; the sleepers: {Sleep()}");
                if (time == 0)
                {
                    yield return Back(home);
                }
            }
            watching = false;
            Check("a zombie that misses its jump bursts as it hits the ground, every time (17)", missed.All(m => m.Burst >= 0f && m.Middle < 0.75f && m.Highest < 1.3f && m.Burst - m.Over < 1.5f)
                && ZombieBursts.Jumps - jumps == 2 && ZombieBursts.Bursts - bursts == 2 && ZombieBursts.Shown - shown == 2,
                string.Join(" | ", missed) + $"; {ZombieBursts.Jumps - jumps} jump(s), {ZombieBursts.Bursts - bursts} burst(s), {ZombieBursts.Shown - shown} shown");
            float Fades(float away) => Mathf.Max(0f, 1f - away / 12.5f) * 4f;
            Check("it knocks the scout down and throws them back as the Shroomberry's burst does, and does no spores (17)", missed.Any(m => m.Away < 9f && m.Down > 0.8f) && missed.All(m => m.Away > 10f || Mathf.Abs(m.Down - Fades(m.Away)) < 0.35f) && missed.All(m => m.Spores < 0.001f) && missed.Any(m => m.Flew > 1f),
                string.Join(" | ", missed.Select(m => $"{m.Away:0.0} m off: down for {m.Down:0.00} s (the berry's: {Fades(m.Away):0.00}), {m.Flew:0.0} m away 2 s later, spores {m.Spores * 100f:0.#}")));
            Check("the zombie lives on, and the ones beside it are left alone (17)", zombie != null && zombie.currentState != MushroomZombie.State.Dead && sleepers.Count > 0 && disturbed == 0, $"it is {(zombie != null ? zombie.currentState.ToString() : "gone")}; the sleepers: {Sleep()}, disturbed in {disturbed} frame(s)");

            // The berry's own burst at the place of the last one, for comparison: that one does knock zombies down.
            if (zombie != null)
            {
                yield return Back(home);
                Vector3 place = home + way * 4f + Vector3.up * 0.4f;
                GameUtils.instance.RPC_SpawnResourceAtPosition(A14_Shroomberries.SporeBurst, place);
                float off = Vector3.Distance(place, local.Center), down = 0f;
                for (float until = Time.time + 0.6f; Time.time < until;)
                {
                    yield return null;
                    down = Mathf.Max(down, local.data.fallSeconds);
                }
                Info("the berry's own burst", $"{off:0.0} m off: the scout down for {down:0.00} s ({Fades(off):0.00} expected); the sleepers: {Sleep()}");
                // (Awake now, they would jump at the scout too.)
                foreach (MushroomZombie s in sleepers.Where(s => s != null))
                {
                    PhotonNetwork.Destroy(s.gameObject);
                }
            }

            // A bite: no burst.
            caption.Under = "and now it may bite";
            yield return Back(home);
            if (zombie != null)
            {
                PassThrough(zombie, local, false);
                int bitten = ZombieBursts.Bitten;
                bursts = ZombieBursts.Bursts;
                List<string> tries = new List<string>();
                bool bit = false;
                for (int time = 0; time < 4 && !bit && zombie != null; time++)
                {
                    bursts = ZombieBursts.Bursts;
                    JumpSeen seen = new JumpSeen();
                    yield return NextJump(zombie, teeth, seen, null);
                    tries.Add(seen.ToString());
                    bit = seen.Bitten;
                    if (!bit)
                    {
                        yield return Back(home);
                    }
                }
                yield return new WaitForSeconds(2f);
                Check("a zombie that bites does not burst (17)", bit && ZombieBursts.Bitten == bitten + 1 && ZombieBursts.Bursts == bursts, string.Join(" | ", tries) + $"; {ZombieBursts.Bitten - bitten} bite(s) told, {ZombieBursts.Bursts - bursts} burst(s) with it");
                Afflictions.RemoveAffliction(Peak.Afflictions.Affliction.AfflictionType.ZombieBite);
                yield return Back(home);
                PassThrough(zombie, local, true);
            }

            // Its time is over: it dies of the next jump, and bursts all the same.
            if (zombie != null)
            {
                caption.Under = "its last jump";
                zombie.lifetime = 1f;
                JumpSeen last = new JumpSeen();
                yield return NextJump(zombie, teeth, last, null);
                Check("a zombie whose last jump misses bursts too (17)", last.Burst >= 0f && (zombie == null || zombie.currentState == MushroomZombie.State.Dead), $"{last}; it is {(zombie != null ? zombie.currentState.ToString() : "gone")}");
            }

            // With ascent 17's rules off: the game's own zombie.
            caption.Under = "with ascent 17 switched off";
            yield return Back(home);
            hazards.Value = false;
            HostOptions.Invalidate();
            MushroomZombie plain = ZombieAt(home + way * Mathf.Clamp(open - 1f, 6f, 10f), home);
            made.Add(plain);
            PassThrough(plain, local, true);
            yield return new WaitForSeconds(2.5f);
            plain.WakeUpFromSleep();
            bursts = ZombieBursts.Bursts;
            JumpSeen without = new JumpSeen();
            yield return NextJump(plain, plain.GetComponentInChildren<MushroomZombieBiteCollider>(true), without, null);
            Check("with ascent 17 switched off a zombie that misses does not burst", without.Over >= 0f && without.Burst < 0f && ZombieBursts.Bursts == bursts, without.ToString());
        }
        finally
        {
            keys.UnpatchSelf();
            caption.Over();
            hazards.Value = saved;
            HostOptions.Invalidate();
            foreach (MushroomZombie each in made.Where(z => z != null && z.photonView != null))
            {
                PhotonNetwork.Destroy(each.gameObject);
            }
            local.data.lookValues = look;
            Protect(true);
        }
        yield return Back(home);
    }

    /// <summary>One of the peak's zombies, as its jumps are followed.</summary>
    private sealed class PeakJumper
    {
        internal MushroomZombieBiteCollider Teeth;
        internal bool Jumping, Down = true;
        internal float Bite, OverAt = -1f;
    }

    /// <summary>
    /// "-Only peakburst" (17, any map): the scout on top of the peak with its zombies awake and after them, as in play, but every jump is a miss (they go
    /// through the scout): none of them bursts when it hits the ground, and the scout stays on their feet. A zombie that is none of the
    /// peak's, put among them, does burst, once, in the same place.
    /// </summary>
    private IEnumerator PeakBurstCheck()
    {
        if (!Rules.Enabled(Lvl.Hazards))
        {
            Info("the peak's zombies' jumps are not checked", $"testing ascent {target}");
            yield break;
        }
        Character local = Local;
        Transform summit = PeakHill.Summit();
        if (summit == null)
        {
            Fail("the summit (the game's flare boxes at the peak)");
            yield break;
        }
        Protect(true);
        HeldWeather.Hold(true);
        if (Singleton<MapHandler>.Instance.GetCurrentSegment() < Segment.TheKiln)
        {
            MapHandler.JumpToSegment(Segment.TheKiln);
            yield return new WaitForSeconds(8f);
        }
        Vector3 onTop = summit.position + Vector3.up * 3f;
        if (Physics.Raycast(summit.position + Vector3.up * 80f, Vector3.down, out RaycastHit top, 200f, HelperFunctions.terrainMapMask))
        {
            onTop = top.point + Vector3.up * 1.5f;
        }
        Dictionary<MushroomZombie, PeakJumper> pack = new Dictionary<MushroomZombie, PeakJumper>();
        int jumps = 0, missed = 0, bites = 0, pictures = 0;
        float knockedDown = 0f, lay = 0f;
        bool following = true, counting = true;
        GameObject camera = null;
        MushroomZombie other = null;
        // Every zombie of the peak's: awake, through the scout, and each of its jumps followed to the ground.
        IEnumerator Follow()
        {
            while (following)
            {
                foreach (MushroomZombie zombie in ZombieManager.Instance.zombies.ToList())
                {
                    if (zombie == null || !PeakZombies.IsPeakZombie(zombie, out _))
                    {
                        continue;
                    }
                    if (!pack.TryGetValue(zombie, out PeakJumper him))
                    {
                        pack[zombie] = him = new PeakJumper { Teeth = zombie.GetComponentInChildren<MushroomZombieBiteCollider>(true) };
                        PassThrough(zombie, local, true);
                    }
                    if (zombie.currentState == MushroomZombie.State.Sleeping && zombie.visible)
                    {
                        zombie.WakeUpFromSleep();
                    }
                    bool jumping = zombie.currentState == MushroomZombie.State.Lunging;
                    if (jumping && !him.Jumping)
                    {
                        jumps++;
                        him.Bite = him.Teeth.lastBitLocalCharacter;
                    }
                    if (!jumping && him.Jumping)
                    {
                        him.OverAt = Time.time;
                        him.Down = false;
                    }
                    him.Jumping = jumping;
                    if (!him.Down && Time.time - him.OverAt >= ZombieBursts.DropsFor && AboveTheGround(zombie.character.Center) < ZombieBursts.LiesWithin)
                    {
                        // On the ground: here the others burst.
                        him.Down = true;
                        bool bit = him.Teeth.lastBitLocalCharacter > him.Bite;
                        bites += bit ? 1 : 0;
                        missed += bit ? 0 : 1;
                        lay = Mathf.Max(lay, zombie.character.data.fallSeconds);
                        if (!bit && camera == null && pictures == 0)
                        {
                            Vector3 at = zombie.character.Center, side = Vector3.Cross(Vector3.up, at - local.Center);
                            side = side.sqrMagnitude > 0.1f ? side.normalized : Vector3.right;
                            camera = WatchFrom((at + local.Center) / 2f + side * 9f + Vector3.up * 3f, (at + local.Center) / 2f);
                            StartCoroutine(PicturesOnce(() => true, "peakburst-none", 3, 1f));
                            pictures++;
                        }
                    }
                }
                if (counting)
                {
                    knockedDown = Mathf.Max(knockedDown, local.data.fallSeconds);
                }
                yield return null;
            }
        }
        try
        {
            yield return WarpOnto(onTop);
            Vector3 home = GroundUnder(local.Center);
            int bursts = ZombieBursts.Bursts, shown = ZombieBursts.Shown, noted = ZombieBursts.Jumps;
            knockedDown = 0f;
            StartCoroutine(Follow());
            for (float until = Time.time + 75f; Time.time < until && missed < 12;)
            {
                yield return null;
            }
            // (Time for a burst after the last one too.)
            yield return new WaitForSeconds(2.5f);
            counting = false;
            Check("the peak's zombies miss their jumps and do not burst (17)", missed >= 6 && ZombieBursts.Bursts == bursts && ZombieBursts.Shown == shown && ZombieBursts.Jumps == noted,
                $"{pack.Count(p => p.Key != null)} zombies of the peak's after the scout, {jumps} jumps, {missed} of them missed and on the ground again, {bites} bites; {ZombieBursts.Bursts - bursts} burst(s), {ZombieBursts.Shown - shown} shown");
            Check("nothing throws the scout over there, and a zombie that missed lies there as in the game (17)", knockedDown < 0.05f && lay > 0.5f,
                $"the scout knocked down for {knockedDown:0.00} s at most; a zombie on the ground for up to {lay:0.0} s more");
            Destroy(camera);

            // One that is none of the peak's, among them.
            yield return WarpOnto(home + Vector3.up);
            float open = OpenWay(home, 14f, out Vector3 way);
            other = ZombieAt(home + way * Mathf.Clamp(open - 1f, 4f, 10f), home);
            PassThrough(other, local, true);
            yield return new WaitForSeconds(2.5f);
            A17_Hazards.ZombieRules(other);
            other.WakeUpFromSleep();
            bursts = ZombieBursts.Bursts;
            shown = ZombieBursts.Shown;
            int before = missed;
            JumpSeen seen = new JumpSeen();
            yield return NextJump(other, other.GetComponentInChildren<MushroomZombieBiteCollider>(true), seen, "peakburst-other");
            Check("another zombie up there still bursts, and only that one (17)", seen.Burst >= 0f && ZombieBursts.Bursts == bursts + 1 && ZombieBursts.Shown == shown + 1,
                $"{seen}; {ZombieBursts.Bursts - bursts} burst(s) while the peak's missed {missed - before} more jump(s)");
        }
        finally
        {
            following = false;
            if (camera != null)
            {
                Destroy(camera);
            }
            foreach (MushroomZombie zombie in pack.Keys.Append(other).Where(z => z != null && z.photonView != null).ToList())
            {
                PhotonNetwork.Destroy(zombie.gameObject);
            }
            Protect(true);
        }
    }
}
