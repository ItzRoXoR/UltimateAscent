using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using UnityEngine;

namespace UltimateAscent.Features;

/// <summary>
/// "Smoother Game", the zombies' bodies. To the engine a zombie is a whole scout: eighteen parts, steered in every step of the
/// physics by an animation, joints and forces. That takes half a millisecond a step for each of them, and it is done for a
/// sleeping one too, whose body never comes to rest for it: the fifteen on the peak's hill took half of every frame.
/// <list type="bullet">
/// <item>A sleeping (or dead) zombie that has lain still for a second is left alone, until something touches it or it wakes.</item>
/// <item>An awake one's animation is worked out in every other step, for the time of both. What its body makes of it (the joints,
/// the forces, the ground under it) goes on in each, so it runs, jumps and falls as before.</item>
/// </list>
/// </summary>
internal static class ZombieBodies
{
    /// <summary>No part of it got further than this (m) from where it was, for so long (s): it lies still (breathing moves it a little).</summary>
    private const float Stirs = 0.05f, StillFor = 1f;

    /// <summary>One at rest that is awake to the engine (touched, or pulled to where the host has it) stays at rest up to this (m/s).</summary>
    private const float Moved = 0.4f;

    private sealed class Body
    {
        internal MushroomZombie zombie;
        internal bool atRest, leaveOut;

        /// <summary>Where its parts were noted down to be, and since when none has got away from there.</summary>
        internal Vector3[] lay;
        internal bool noted;
        internal float stillSince;
    }

    private static readonly Dictionary<Character, Body> bodies = new Dictionary<Character, Body>();

    /// <summary>The step being worked out stands for two.</summary>
    private static bool forTwo;

    /// <summary>For the tests: the steps that were left out for those at rest, and the animations for awake ones; and all as the game does it.</summary>
    internal static int Rested, LeftOut;
    internal static bool Off;

    internal static void Reset() => bodies.Clear();

    internal static bool AtRest(MushroomZombie zombie) => zombie != null && zombie.character != null && bodies.TryGetValue(zombie.character, out Body body) && body.atRest;

    [HarmonyPatch(typeof(CharacterRagdoll), nameof(CharacterRagdoll.FixedUpdate))]
    private static class Animated
    {
        private static bool Prefix(CharacterRagdoll __instance)
        {
            forTwo = false;
            Character character = __instance.character;
            if (character == null || !character.isZombie)
            {
                return true;
            }
            Body body = Of(character);
            if (!Plugin.SmootherGame.Value || Off || body.zombie == null)
            {
                body.atRest = false;
                return true;
            }
            if (LiesStill(body, __instance))
            {
                Rested++;
                return false;
            }
            body.leaveOut = !body.leaveOut;
            if (body.leaveOut)
            {
                LeftOut++;
                return false;
            }
            forTwo = true;
            return true;
        }

        private static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
        {
            MethodInfo step = AccessTools.PropertyGetter(typeof(Time), nameof(Time.fixedDeltaTime));
            return instructions.Select(i => i.Calls(step) ? new CodeInstruction(i) { operand = AccessTools.Method(typeof(ZombieBodies), nameof(Step)) } : i);
        }
    }

    private static float Step() => forTwo ? Time.fixedDeltaTime * 2f : Time.fixedDeltaTime;

    /// <summary>With its body at rest nothing steers it either.</summary>
    [HarmonyPatch(typeof(CharacterMovement), nameof(CharacterMovement.FixedUpdate))]
    private static class Steered
    {
        private static bool Prefix(CharacterMovement __instance)
        {
            Character character = __instance.character;
            if (character == null || !character.isZombie || !bodies.TryGetValue(character, out Body body) || !body.atRest)
            {
                return true;
            }
            // (What it touches meanwhile is noted down for this step, as ground to stand on.)
            __instance.groundSamples.Clear();
            __instance.groundSamples_All.Clear();
            return false;
        }
    }

    private static Body Of(Character character)
    {
        if (!bodies.TryGetValue(character, out Body body))
        {
            if (bodies.Count >= 40)
            {
                foreach (Character gone in bodies.Keys.Where(c => c == null).ToList())
                {
                    bodies.Remove(gone);
                }
            }
            // (Every other one in turn, so that they are not all worked out in the same step.)
            bodies[character] = body = new Body { zombie = character.GetComponent<MushroomZombie>(), stillSince = Time.fixedTime, leaveOut = (bodies.Count & 1) != 0 };
        }
        return body;
    }

    private static bool LiesStill(Body body, CharacterRagdoll ragdoll)
    {
        MushroomZombie.State state = body.zombie.currentState;
        List<Bodypart> parts = ragdoll.partList;
        if ((state != MushroomZombie.State.Sleeping && state != MushroomZombie.State.Dead) || parts.Count == 0 || Pushed(parts))
        {
            body.atRest = body.noted = false;
            return false;
        }
        if (body.atRest)
        {
            if (parts[0].Rig.IsSleeping() || Fastest(parts) <= Moved * Moved)
            {
                return true;
            }
            body.atRest = body.noted = false;
        }
        if (Stirred(body, parts))
        {
            body.stillSince = Time.fixedTime;
        }
        else if (Time.fixedTime - body.stillSince >= StillFor)
        {
            body.atRest = true;
            for (int i = 0; i < parts.Count; i++)
            {
                parts[i].Rig.Sleep();
            }
        }
        return body.atRest;
    }

    /// <summary>A part of it got away from where it was noted down: all are noted down anew.</summary>
    private static bool Stirred(Body body, List<Bodypart> parts)
    {
        bool stirred = !body.noted || body.lay.Length != parts.Count;
        for (int i = 0; i < parts.Count && !stirred; i++)
        {
            stirred = (parts[i].Rig.position - body.lay[i]).sqrMagnitude > Stirs * Stirs;
        }
        if (stirred)
        {
            if (body.lay == null || body.lay.Length != parts.Count)
            {
                body.lay = new Vector3[parts.Count];
            }
            for (int i = 0; i < parts.Count; i++)
            {
                body.lay[i] = parts[i].Rig.position;
            }
            body.noted = true;
        }
        return stirred;
    }

    /// <summary>A force waits for it (an explosion's, a kick's): it is handed to the body as it is steered.</summary>
    private static bool Pushed(List<Bodypart> parts)
    {
        for (int i = 0; i < parts.Count; i++)
        {
            if (parts[i].forcesToAdd != Vector3.zero)
            {
                return true;
            }
        }
        return false;
    }

    private static float Fastest(List<Bodypart> parts)
    {
        float fastest = 0f;
        for (int i = 0; i < parts.Count; i++)
        {
            fastest = Mathf.Max(fastest, parts[i].Rig.linearVelocity.sqrMagnitude);
        }
        return fastest;
    }
}
