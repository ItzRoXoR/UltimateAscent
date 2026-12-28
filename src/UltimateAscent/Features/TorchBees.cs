using System.Collections.Generic;
using System.Runtime.CompilerServices;
using HarmonyLib;
using UltimateAscent.Core;
using UnityEngine;

namespace UltimateAscent.Features;

/// <summary>
/// A burning Torch keeps bees off (the user, 2026-12-28), in every climb, custom runs included: as long as a scout holds a lit
/// one in their hands, no bee comes nearer to them than 5 m, whatever swarm it belongs to (a hive's, an ambush's, see
/// <see cref="A17_BeeAmbush"/>, one of the peak's, see <see cref="ScatteredBees"/>) and whoever that is after. The swarm goes
/// for them as ever, follows and buzzes, only at that distance, and is upon them once the Torch is out or put away.
/// <list type="bullet">
/// <item>The game that runs a swarm (the host's) holds its middle back, 2 m around which it stings, so far that its bees have
/// room before the 5 m. Bees already nearer as the Torch is lit are driven out within half a second. A swarm backed up
/// against rock does not come nearer either: it passes round the scout, through the rock if need be, to the nearest open
/// place that far from them; where there is none (in a small cave), it stays in the rock.</item>
/// <item>Every player's game holds back the single bees it draws: they fly freely round their swarm's middle, and some would
/// trail past a scout running at them. On the games that are only told where a swarm is, its middle too: what they are told
/// is some tenths of a second old.</item>
/// <item>Bees give up on a scout more than 7 m away, about where the Torch holds them: for a scout with a lit one, and for
/// some seconds after, that much is added, so they stay after them as they would without it. An ambush swarm keeps its own
/// limits, which are wider. And calm ones notice a scout with a Torch from where it holds them (<see cref="CalmBees"/>).</item>
/// </list>
/// </summary>
internal static class TorchBees
{
    /// <summary>No bee comes nearer than this to a scout with a burning Torch in their hands.</summary>
    internal const float Away = 5f;

    /// <summary>The bees' room round their swarm's middle: half of them fly within 0.9 m of it, 95 of 100 within this.</summary>
    internal const float Cloud = 1.25f;

    /// <summary>So the middle of the swarm stays this far from the scout.</summary>
    internal const float Middle = Away + Cloud;

    /// <summary>Bees already nearer as the Torch is lit are driven out this fast (metres a second).</summary>
    private const float DrivenOut = 12f;

    /// <summary>Coming up to it they slow down over the last metres: to so many metres a second for each metre left.</summary>
    private const float SlowFrom = 2f;
    private const float Slowing = 3f;

    /// <summary>From rock to an open place they pass round the scout this fast (metres a second), looking for one this often.</summary>
    private const float RoundSpeed = 10f;
    private const float LookEvery = 0.25f;

    /// <summary>An open place has this much more room behind it.</summary>
    private const float Room = 0.5f;

    /// <summary>For so long after a Torch held them off, bees give up no sooner than they did meanwhile.</summary>
    private const float StayAfter = 5f;

    /// <summary>For the tests: bees as without this rule.</summary>
    internal static bool Off;

    /// <summary>What holds a swarm back, on this game.</summary>
    private sealed class Held
    {
        /// <summary>How near it may come to each Torch now: as near as it was when that was lit, and from there quickly out to <see cref="Middle"/>.</summary>
        internal readonly Dictionary<TorchItem.Bearer, float> least = new Dictionary<TorchItem.Bearer, float>();
        internal float until = float.NegativeInfinity;

        /// <summary>It is in rock, on its way to an open place in this direction from the scout.</summary>
        internal bool through;
        internal Vector3 open;
        internal float nextLook;
        internal SingleBees bees;
    }

    private static readonly ConditionalWeakTable<BeeSwarm, Held> held = new ConditionalWeakTable<BeeSwarm, Held>();
    private static readonly List<TorchItem.Bearer> nobody = new List<TorchItem.Bearer>();
    private static readonly List<TorchItem.Bearer> gone = new List<TorchItem.Bearer>();

    private static List<TorchItem.Bearer> Bearers => Off ? nobody : TorchItem.Bearers();

    /// <summary>Somebody has a burning Torch in their hands.</summary>
    internal static bool AnyHeld => Bearers.Count > 0;

    /// <summary>On the game that runs the swarm, in every step of the physics, after the game's own pull towards its scout.</summary>
    [HarmonyPatch(typeof(BeeSwarm), nameof(BeeSwarm.UpdateBeehavior))]
    private static class HeldBack
    {
        private static void Postfix(BeeSwarm __instance)
        {
            if (!__instance.photonView.IsMine)
            {
                return;
            }
            List<TorchItem.Bearer> bearers = Bearers;
            if (bearers.Count > 0)
            {
                HoldBack(__instance, held.GetOrCreateValue(__instance), bearers);
            }
            else if (held.TryGetValue(__instance, out Held now) && now.through)
            {
                OutOfTheRock(__instance, now);
            }
        }
    }

    /// <summary>A swarm that only appears now is not driven out: it appears at that distance (an ambush would 5 m away).</summary>
    [HarmonyPatch(typeof(BeeSwarm), nameof(BeeSwarm.Start))]
    private static class AppearsOutside
    {
        private static void Postfix(BeeSwarm __instance)
        {
            List<TorchItem.Bearer> bearers = Bearers;
            if (bearers.Count == 0)
            {
                return;
            }
            Held now = held.GetOrCreateValue(__instance);
            foreach (TorchItem.Bearer bearer in bearers)
            {
                now.least[bearer] = Middle;
            }
            if (__instance.photonView.IsMine)
            {
                HoldBack(__instance, now, bearers);
                __instance.transform.position = __instance.rb.position;
            }
            else
            {
                __instance.transform.position = Outside(__instance, now, __instance.transform.position, 0f, bearers, out _);
            }
        }
    }

    private static void HoldBack(BeeSwarm swarm, Held now, List<TorchItem.Bearer> bearers)
    {
        Rigidbody body = swarm.rb;
        Vector3 at = body.position;
        Vector3 to = Outside(swarm, now, at, Time.fixedDeltaTime, bearers, out TorchItem.Bearer by);
        if (by != null && !now.through)
        {
            // Being driven out it takes an open way from the start; held off already, only once it is pushed into something.
            Vector3 centre = by.scout.Center;
            PassThrough(swarm, now, now.least[by] < Middle ? Blocked(centre, (to - centre).normalized) : InTheWay(at, to));
        }
        if (now.through)
        {
            to = RoundTheRock(swarm, now, to, by ?? Nearest(now, to, bearers));
        }
        if (to != at)
        {
            body.position = to;
        }
        if (body.isKinematic)
        {
            return;
        }
        Vector3 speed = body.linearVelocity;
        foreach (TorchItem.Bearer bearer in bearers)
        {
            Vector3 off = to - bearer.scout.Center;
            float far = off.magnitude, left = Mathf.Max(0f, far - now.least[bearer]);
            float nearing = far > 0.01f ? -Vector3.Dot(speed, off) / far : 0f;
            if (left < SlowFrom && nearing > left * Slowing)
            {
                speed += off / far * (nearing - left * Slowing);
            }
        }
        body.linearVelocity = speed;
    }

    /// <summary>In rock: on round the scout towards the nearest open place that far from them, until it is in the open.</summary>
    private static Vector3 RoundTheRock(BeeSwarm swarm, Held now, Vector3 to, TorchItem.Bearer by)
    {
        Vector3 centre = by.scout.Center, way = to - centre;
        float far = way.magnitude;
        way /= Mathf.Max(far, 0.01f);
        if (far > Middle + SlowFrom)
        {
            OutOfTheRock(swarm, now);
            return to;
        }
        if (!Blocked(centre, way))
        {
            PassThrough(swarm, now, false);
            return to;
        }
        if (Time.time >= now.nextLook)
        {
            now.nextLook = Time.time + LookEvery;
            now.open = OpenWay(centre, way);
        }
        return centre + Vector3.RotateTowards(way, now.open, RoundSpeed * Time.fixedDeltaTime / Mathf.Max(far, 0.5f), 0f) * far;
    }

    /// <summary>No Torch near it any more: on through the rock until nothing stands between it and where it is going.</summary>
    private static void OutOfTheRock(BeeSwarm swarm, Held now)
    {
        Vector3 goal = swarm.currentAggroCharacter != null ? swarm.currentAggroCharacter.Center : swarm.lastSawBeehivePosition;
        if (!InTheWay(goal, swarm.rb.position))
        {
            PassThrough(swarm, now, false);
        }
    }

    /// <summary>On its way through rock nothing stops the swarm; afterwards the land does again.</summary>
    private static void PassThrough(BeeSwarm swarm, Held now, bool through)
    {
        if (now.through != through)
        {
            now.through = through;
            now.nextLook = 0f;
            swarm.rb.excludeLayers = through ? ~0 : 0;
        }
    }

    /// <summary>The Torch nearest to pushing it.</summary>
    private static TorchItem.Bearer Nearest(Held now, Vector3 at, List<TorchItem.Bearer> bearers)
    {
        TorchItem.Bearer nearest = bearers[0];
        float least = float.PositiveInfinity;
        foreach (TorchItem.Bearer bearer in bearers)
        {
            float left = Vector3.Distance(at, bearer.scout.Center) - now.least[bearer];
            if (left < least)
            {
                least = left;
                nearest = bearer;
            }
        }
        return nearest;
    }

    /// <summary>The land is in the way of this step (or right behind it).</summary>
    private static bool InTheWay(Vector3 at, Vector3 to) =>
        HelperFunctions.LineCheck(at, to + (to - at).normalized * 0.25f, HelperFunctions.LayerType.TerrainMap).transform != null;

    /// <summary>The land stands between the scout and a place held off from them that way.</summary>
    private static bool Blocked(Vector3 centre, Vector3 way) =>
        HelperFunctions.LineCheck(centre, centre + way * (Middle + Room), HelperFunctions.LayerType.TerrainMap).transform != null;

    /// <summary>The open way nearest to this one, looked for in rings round it (upwards first, downwards last); this one where there is none.</summary>
    internal static Vector3 OpenWay(Vector3 centre, Vector3 way)
    {
        Vector3 side = Vector3.Cross(way, Vector3.up);
        side = side.sqrMagnitude > 0.001f ? side.normalized : Vector3.right;
        for (float ring = 15f; ring < 181f; ring += 15f)
        {
            Vector3 higher = Quaternion.AngleAxis(ring, side) * way;
            for (int i = 0; i < 8; i++)
            {
                Vector3 there = Quaternion.AngleAxis(45f * ((i + 1) / 2) * (i % 2 == 0 ? 1f : -1f), way) * higher;
                if (!Blocked(centre, there))
                {
                    return there;
                }
            }
        }
        return way;
    }

    /// <summary>On the other players' games: right after a swarm was put where they are told it is.</summary>
    [HarmonyPatch(typeof(PositionSyncer), nameof(PositionSyncer.Update))]
    private static class SeenOutside
    {
        private static void Postfix(PositionSyncer __instance)
        {
            List<TorchItem.Bearer> bearers = Bearers;
            if (bearers.Count == 0 || __instance.photonView.IsMine || !__instance.TryGetComponent(out BeeSwarm swarm))
            {
                return;
            }
            Vector3 to = Outside(swarm, held.GetOrCreateValue(swarm), swarm.transform.position, Time.deltaTime, bearers, out TorchItem.Bearer by);
            if (by != null)
            {
                swarm.transform.position = to;
            }
        }
    }

    /// <summary>
    /// Where a swarm that is here may be after so many seconds: there, or as far out as the burning Torches near it hold it by
    /// then (<paramref name="by"/>: the last that did, or null).
    /// </summary>
    private static Vector3 Outside(BeeSwarm swarm, Held now, Vector3 at, float seconds, List<TorchItem.Bearer> bearers, out TorchItem.Bearer by)
    {
        by = null;
        bool near = false;
        foreach (TorchItem.Bearer bearer in bearers)
        {
            float off = Vector3.Distance(at, bearer.scout.Center);
            now.least[bearer] = Mathf.Min(Middle, now.least.TryGetValue(bearer, out float before) ? Mathf.Max(off, before + DrivenOut * seconds) : off);
            near |= off < Middle + SlowFrom;
        }
        if (now.least.Count > bearers.Count)
        {
            gone.Clear();
            gone.AddRange(now.least.Keys);
            foreach (TorchItem.Bearer old in gone)
            {
                if (!bearers.Contains(old))
                {
                    now.least.Remove(old);
                }
            }
        }
        if (!near)
        {
            return at;
        }
        now.until = Time.time + StayAfter;
        if (now.bees == null && swarm.beeParticles != null)
        {
            now.bees = swarm.gameObject.AddComponent<SingleBees>();
            now.bees.swarm = swarm;
            now.bees.now = now;
        }
        // Out of reach of every Torch, in a few rounds (between two of them there may be no way but up).
        for (int round = 0; round < 8; round++)
        {
            bool outside = true;
            foreach (TorchItem.Bearer bearer in bearers)
            {
                Vector3 off = at - bearer.scout.Center;
                float least = now.least[bearer];
                if (off.magnitude >= least - 0.002f)
                {
                    continue;
                }
                outside = false;
                by = bearer;
                if (round > 0)
                {
                    off += Vector3.up * (least * 0.25f);
                }
                if (off.sqrMagnitude < 0.01f)
                {
                    // Right on the scout: away from the flame.
                    off = at - bearer.torch.transform.position;
                    off.y = Mathf.Abs(off.y);
                }
                at = bearer.scout.Center + (off.sqrMagnitude > 1e-6f ? off.normalized : Vector3.up) * least;
            }
            if (outside)
            {
                break;
            }
        }
        return at;
    }

    /// <summary>Holds back the single bees of a swarm that came near a burning Torch, as they are about to be drawn.</summary>
    private sealed class SingleBees : MonoBehaviour
    {
        private static ParticleSystem.Particle[] drawn = new ParticleSystem.Particle[0];

        internal BeeSwarm swarm;
        internal Held now;

        private void LateUpdate()
        {
            List<TorchItem.Bearer> bearers = Bearers;
            // (Paused, they are frozen: True Final Ascent's Shock Frost.)
            if (bearers.Count == 0 || swarm.beeParticles == null || swarm.beeParticles.isPaused)
            {
                return;
            }
            int count = -1;
            bool moved = false;
            foreach (TorchItem.Bearer bearer in bearers)
            {
                Vector3 centre = bearer.scout.Center;
                if (!now.least.TryGetValue(bearer, out float least) || least <= Cloud || (swarm.transform.position - centre).sqrMagnitude > (Middle + 8f) * (Middle + 8f))
                {
                    continue;
                }
                if (count < 0)
                {
                    count = swarm.beeParticles.particleCount;
                    if (drawn.Length < count)
                    {
                        drawn = new ParticleSystem.Particle[count + 50];
                    }
                    count = swarm.beeParticles.GetParticles(drawn);
                }
                float edge = least - Cloud;
                for (int i = 0; i < count; i++)
                {
                    Vector3 off = drawn[i].position - centre;
                    float far = off.sqrMagnitude;
                    if (far >= edge * edge || far < 1e-6f)
                    {
                        continue;
                    }
                    off /= Mathf.Sqrt(far);
                    drawn[i].position = centre + off * edge;
                    float nearing = Vector3.Dot(drawn[i].velocity, off);
                    if (nearing < 0f)
                    {
                        drawn[i].velocity -= off * nearing;
                    }
                    moved = true;
                }
            }
            if (moved)
            {
                swarm.beeParticles.SetParticles(drawn, count);
            }
        }
    }

    /// <summary>How much farther than otherwise a scout may be before this swarm gives up on them: a burning Torch holds it off, or did just now.</summary>
    internal static float Further(BeeSwarm swarm, Character scout)
    {
        if (Off || scout == null)
        {
            return 0f;
        }
        if (held.TryGetValue(swarm, out Held now) && Time.time < now.until)
        {
            return Middle;
        }
        return HeldBy(scout) ? Middle : 0f;
    }

    /// <summary>This scout has a burning Torch in their hands.</summary>
    internal static bool HeldBy(Character scout)
    {
        foreach (TorchItem.Bearer bearer in Bearers)
        {
            if (bearer.scout == scout)
            {
                return true;
            }
        }
        return false;
    }

    /// <summary>The game's bees do not give up on a scout because a Torch holds them off.</summary>
    [HarmonyPatch(typeof(BeeSwarm), nameof(BeeSwarm.TryDeAggro))]
    private static class StaysAfterThem
    {
        private static void Prefix(BeeSwarm __instance, out (float angry, float calm)? __state)
        {
            __state = null;
            float further = Further(__instance, __instance.currentAggroCharacter);
            if (further > 0f)
            {
                __state = (__instance.hiveAggroDistance, __instance.deAggroDistance);
                __instance.hiveAggroDistance += further;
                __instance.deAggroDistance += further;
            }
        }

        private static void Finalizer(BeeSwarm __instance, (float angry, float calm)? __state)
        {
            if (__state != null)
            {
                (__instance.hiveAggroDistance, __instance.deAggroDistance) = __state.Value;
            }
        }
    }
}
