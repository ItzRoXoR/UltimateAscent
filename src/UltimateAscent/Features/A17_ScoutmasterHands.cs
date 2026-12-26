using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using UnityEngine;

namespace UltimateAscent.Features;

/// <summary>
/// Ascent 17: how the Scoutmaster holds on to a rope, a vine or a chain (his ways up there: A17_ScoutmasterRoutes.cs). In the game he
/// never hangs on one, and has no movements for it: he ran on in the air beside it with his arms stretched out. Now he climbs it as he
/// climbs a wall: he faces it, and his hands go along it by turns. His body goes through it meanwhile: his long limbs flung a rope
/// about, and a chain kept his hands off. (A scout's own movements for it are not for his body: they tore him about and flung him
/// across the map.) Every player's game does this for itself, as it does for everybody's movements.
/// </summary>
internal static class A17_ScoutmasterHands
{
    /// <summary>His hands go to and fro so far (m) about a place so far (m) on from his shoulders: one goes on while the other pulls, once each on so much of the way (m).</summary>
    private const float Sways = 0.45f, OnFrom = 0.5f, Turn = 2.2f;

    /// <summary>How hard a hand is drawn to it, beside the game's own pull on it (1/s²).</summary>
    private const float Draws = 80f;

    /// <summary>An arm is stretched to so much of its length at most.</summary>
    private const float Stretched = 0.95f;

    /// <summary>So fast (m/s) he moves as climbing on.</summary>
    private const float Climbs = 0.4f;

    /// <summary>A vine or a chain that rises at least so much on a metre is one to face; a steep one he hangs beside, so far (m), not in it.</summary>
    private const float Rises = 0.35f, Beside = 0.45f;

    /// <summary>He goes through it for so long (s) after he let go.</summary>
    private const float ThroughFor = 1f;

    private static readonly int climbSurface = Animator.StringToHash("Climb Surface"), inputY = Animator.StringToHash("Input Y");

    private sealed class Climb
    {
        /// <summary>What he hangs on (or has just let go of), and since when he is off it.</summary>
        internal Component On;
        internal float OffSince = -1f;

        /// <summary>How far on his hands are in their turns.</summary>
        internal float Turns;
        internal Collider[] His, Its;
    }

    private static readonly Dictionary<Character, Climb> climbs = new Dictionary<Character, Climb>();

    internal static void Reset() => climbs.Clear();

    private static Component Held(Character him)
        => !him.data.isScoutmaster ? null : him.data.isRopeClimbing ? him.data.heldRope : him.data.isVineClimbing ? (Component)him.data.heldVine : null;

    /// <summary>His body against it or through it (for the game's physics).</summary>
    private static void Through(Climb climb, bool through)
    {
        if (climb.His == null || climb.Its == null)
        {
            return;
        }
        foreach (Collider his in climb.His)
        {
            foreach (Collider its in climb.Its)
            {
                if (his != null && its != null && his.enabled && its.enabled && his.gameObject.activeInHierarchy && its.gameObject.activeInHierarchy)
                {
                    Physics.IgnoreCollision(his, its, through);
                }
            }
        }
        climb.Its = through ? climb.Its : null;
    }

    private static Climb Of(Character him, Component held)
    {
        if (!climbs.TryGetValue(him, out Climb climb))
        {
            climbs[him] = climb = new Climb { His = him.refs.ragdoll.partList.SelectMany(p => p.GetComponents<Collider>().Concat(p.colliders.Select(c => (Collider)c.Col()))).Where(c => c != null && !c.isTrigger).Distinct().ToArray() };
        }
        climb.OffSince = -1f;
        if (climb.On != held)
        {
            Through(climb, false);
            climb.On = held;
            IEnumerable<Transform> links = held is Rope rope ? rope.GetRopeSegments() : new[] { ((JungleVine)held).colliderRoot };
            climb.Its = links.Where(l => l != null).SelectMany(l => l.GetComponentsInChildren<Collider>()).Where(c => !c.isTrigger).ToArray();
            Through(climb, true);
        }
        return climb;
    }

    [HarmonyPatch(typeof(CharacterAnimations), nameof(CharacterAnimations.Update))]
    private static class ClimbsAsOnAWall
    {
        private static void Prefix(CharacterAnimations __instance, out float __state)
            => __state = __instance.character.data.isScoutmaster ? __instance.character.refs.animator.GetFloat(inputY) : 0f;

        private static void Postfix(CharacterAnimations __instance, float __state)
        {
            Character him = __instance.character;
            if (!him.data.isScoutmaster)
            {
                return;
            }
            if (Held(him) != null)
            {
                float up = him.data.avarageVelocity.y;
                him.refs.animator.SetBool(climbSurface, true);
                him.refs.animator.SetFloat(inputY, Mathf.MoveTowards(__state, Mathf.Abs(up) < Climbs ? 0f : Mathf.Sign(up), Time.deltaTime * 6f));
            }
            else if (climbs.Count > 0 && climbs.TryGetValue(him, out Climb climb) && !ReferenceEquals(climb.On, null))
            {
                climb.OffSince = climb.OffSince < 0f ? Time.time : climb.OffSince;
                if (Time.time - climb.OffSince > ThroughFor)
                {
                    Through(climb, false);
                    climb.On = null;
                }
            }
        }
    }

    /// <summary>
    /// On a vine or a chain the game turns a climber to where they look: for him up the way, with a steep one running down behind his back.
    /// Which way it is from him, and how steep it is (how much it rises on a metre); none where it hangs about level.
    /// </summary>
    private static Vector3 ToIt(Character him, out float steep)
    {
        steep = 0f;
        if (!him.data.isScoutmaster || !him.data.isVineClimbing || him.data.heldVine == null)
        {
            return Vector3.zero;
        }
        Hold hold = new Hold(him.data.heldVine);
        if (hold.Length < 0.5f)
        {
            return Vector3.zero;
        }
        Vector3 along = hold.Along(him.data.vinePercent * hold.Length);
        steep = Mathf.Abs(along.y);
        Vector3 down = along * -Mathf.Sign(along.y);
        down.y = 0f;
        return steep < Rises || down.sqrMagnitude < 0.0001f ? Vector3.zero : down.normalized;
    }

    [HarmonyPatch(typeof(Character), nameof(Character.SetRotation))]
    private static class FacesIt
    {
        private static void Postfix(Character __instance)
        {
            Vector3 to = ToIt(__instance, out _);
            if (to != Vector3.zero)
            {
                __instance.refs.rigCreator.transform.rotation = Quaternion.LookRotation(to);
            }
        }
    }

    [HarmonyPatch(typeof(CharacterVineClimbing), nameof(CharacterVineClimbing.Climbing))]
    private static class BesideASteepOne
    {
        private static void Postfix(CharacterVineClimbing __instance)
        {
            Vector3 to = ToIt(__instance.character, out float steep);
            if (to != Vector3.zero && steep > 0.75f)
            {
                __instance.character.AddForce(-to * (Beside * Mathf.InverseLerp(0.75f, 0.95f, steep) * __instance.climbForce));
            }
        }
    }

    /// <summary>His hands are for holding on there: the game's pull of the right one to the scout (all it does in this step) waits. (A reach broken off leaves it on.)</summary>
    [HarmonyPatch(typeof(Scoutmaster), nameof(Scoutmaster.FixedUpdate))]
    private static class ReachesForNobody
    {
        private static bool Prefix(Scoutmaster __instance) => __instance.character == null || Held(__instance.character) == null;
    }

    /// <summary>
    /// His pose for this step of the physics has just been worked out, and is about to be saved as the one his body follows: his arms are
    /// laid so that the hands are where they hold on.
    /// </summary>
    [HarmonyPatch(typeof(CharacterAnimations), nameof(CharacterAnimations.ConfigureIK))]
    private static class HandsOnIt
    {
        private static void Postfix(CharacterAnimations __instance)
        {
            Character him = __instance.character;
            Component held = Held(him);
            if (held == null)
            {
                return;
            }
            Climb climb = Of(him, held);
            Hold hold = new Hold(held);
            if (hold.Length < 0.5f)
            {
                return;
            }
            // (The pose stands somewhere else than the body: what counts is where things are from the hip.)
            Bodypart hip = him.GetBodypart(BodypartType.Hip);
            Vector3 toPose = hip.transform.position - hip.Rig.position;
            Vector3 shoulders = (him.GetBodypart(BodypartType.Arm_L).Rig.position + him.GetBodypart(BodypartType.Arm_R).Rig.position) * 0.5f;
            float here = hold.Nearest(shoulders, him.data.isRopeClimbing ? him.data.ropePercent : him.data.vinePercent);
            Vector3 along = hold.Along(here);
            // Which way is on: up, or where it hangs level the way he looks.
            float on = along.y + 0.3f * Vector3.Dot(along, him.data.lookDirection_Flat) >= 0f ? 1f : -1f;
            climb.Turns = Mathf.Repeat(climb.Turns + Vector3.Dot(him.data.avarageVelocity, along) * on * Time.fixedDeltaTime / Turn, 1f);
            for (int side = 0; side < 2; side++)
            {
                bool isRight = side == 1;
                if (isRight && (him.data.isReaching || him.data.grabbedPlayer != null))
                {
                    // (That one is for the scout.)
                    continue;
                }
                Bodypart hand = him.GetBodypart(isRight ? BodypartType.Hand_R : BodypartType.Hand_L);
                float from = OnFrom + Sways * Mathf.Cos((climb.Turns + (isRight ? 0.5f : 0f)) * 2f * Mathf.PI);
                Vector3 there = hold.Place((here + from * on) / hold.Length);
                Lay(him.GetBodypart(isRight ? BodypartType.Arm_R : BodypartType.Arm_L).transform, him.GetBodypart(isRight ? BodypartType.Elbow_R : BodypartType.Elbow_L).transform, hand.transform, there + toPose);
                hand.Rig.AddForce(Vector3.ClampMagnitude(Vector3.ProjectOnPlane(there - hand.Rig.position, along), 0.5f) * Draws, ForceMode.Acceleration);
            }
        }
    }

    /// <summary>What he hangs on, from one end (0) to the other (1).</summary>
    private readonly struct Hold
    {
        private readonly Rope rope;
        private readonly JungleVine vine;
        internal readonly float Length;

        internal Hold(Component held)
        {
            rope = held as Rope;
            vine = held as JungleVine;
            Length = rope != null ? rope.SegmentCount > 3 && rope.climbingAPI != null ? rope.GetLengthInMeters() : 0f
                : vine.colliderRoot != null && vine.colliderRoot.childCount > 3 ? vine.totalLength : 0f;
        }

        internal Vector3 Place(float percent) => rope != null ? rope.climbingAPI.GetPosition(percent) : vine.GetPosition(percent);

        internal Vector3 Along(float at) => (Place((at + 0.4f) / Length) - Place((at - 0.4f) / Length)).normalized;

        /// <summary>How far along it (m) it is nearest to there, looked for about where he is on it.</summary>
        internal float Nearest(Vector3 to, float percent)
        {
            float nearest = percent * Length, least = float.MaxValue;
            for (int i = -10; i <= 10; i++)
            {
                float at = Mathf.Clamp(percent * Length + i * 0.2f, 0f, Length), off = (Place(at / Length) - to).sqrMagnitude;
                if (off < least)
                {
                    least = off;
                    nearest = at;
                }
            }
            return Mathf.Clamp(nearest + Mathf.Clamp(Vector3.Dot(to - Place(nearest / Length), Along(nearest)), -0.12f, 0.12f), 0f, Length);
        }
    }

    /// <summary>Lays an arm so that its hand is there: bent at the elbow as far as that takes, and turned at the shoulder.</summary>
    private static void Lay(Transform arm, Transform elbow, Transform hand, Vector3 there)
    {
        Vector3 shoulder = arm.position, upper = elbow.position - shoulder, lower = hand.position - elbow.position, to = there - shoulder;
        float a = upper.magnitude, b = lower.magnitude;
        if (a < 0.01f || b < 0.01f)
        {
            return;
        }
        float far = Mathf.Clamp(to.magnitude, Mathf.Abs(a - b) + 0.05f, (a + b) * Stretched);
        Vector3 around = Vector3.Cross(upper, lower);
        if (around.sqrMagnitude < 0.0001f)
        {
            around = Vector3.Cross(upper, Vector3.down);
        }
        float isOpen = Vector3.Angle(-upper, lower), opens = Mathf.Acos(Mathf.Clamp((a * a + b * b - far * far) / (2f * a * b), -1f, 1f)) * Mathf.Rad2Deg;
        elbow.rotation = Quaternion.AngleAxis(isOpen - opens, around.normalized) * elbow.rotation;
        arm.rotation = Quaternion.FromToRotation(hand.position - shoulder, to) * arm.rotation;
    }
}
