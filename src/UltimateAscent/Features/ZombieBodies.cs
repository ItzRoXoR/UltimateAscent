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
/// <item>An awake one's animation is worked out in every fourth step (every eighth for one far off or out of sight that no scout is in
/// reach of), for the time of all of them, and its body goes evenly from one pose to the next. What the body makes of it (the joints, the forces, the ground under it) goes on in
/// each step, so it runs, jumps and falls as before, but in one go (<see cref="ZombieStep"/>).</item>
/// <item>Between two steps of the physics the engine carries each of its parts on evenly, in every frame, for the eye. One that nobody
/// sees (nor its shadow) goes from step to step instead.</item>
/// <item>The Scoutmaster has such a body too, and waits with it five kilometres from the mountain until he has somebody to hunt:
/// as long as he has nobody, and nobody is anywhere near him, it is left alone.</item>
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
        internal bool atRest;

        /// <summary>The steps until its animation is worked out again, and its steps in between (none: they are the game's).</summary>
        internal int wait;
        internal ZombieStep step;

        /// <summary>Its parts are carried on between the steps (as in the game), and until when at least, seen last.</summary>
        internal bool carried = true;
        internal float carriedUntil;

        /// <summary>Where its parts were noted down to be, and since when none has got away from there.</summary>
        internal Vector3[] lay;
        internal bool noted;
        internal float stillSince;
    }

    private static readonly Dictionary<Character, Body> bodies = new Dictionary<Character, Body>();

    /// <summary>
    /// Its animation is worked out in every so many steps: in sight and near by, farther from the view than this (m) or out of sight,
    /// and where its steps are the game's. With a scout in reach of its lunge (m) it is as near by.
    /// </summary>
    private const int Looks = 4, LooksFarOff = 8, LooksInTheGame = 2;
    private const float SeenFrom = 30f, InReach = 10f;

    /// <summary>The step being worked out stands for so many.</summary>
    private static int stands = 1;

    /// <summary>The animation is being worked out for this one (none: it isn't, or not a zombie's).</summary>
    private static Body posing;

    /// <summary>For the tests: the steps that were left out for those at rest, and the animations for awake ones; and all as the game does it.</summary>
    internal static int Rested, LeftOut;
    internal static bool Off;

    /// <summary>For the tests: another number of steps to a look at the animation (0: as it is).</summary>
    internal static int LooksForTests;

    /// <summary>For the tests: those out of sight are carried on between the steps too, as in the game; and how many are not, now.</summary>
    internal static bool CarriedOff;
    internal static int NotCarried => bodies.Values.Count(b => !b.carried);

    /// <summary>For the tests: the animation of those out of sight near the view is worked out as often as of those in sight.</summary>
    internal static bool UnseenOff;

    internal static void Reset()
    {
        bodies.Clear();
        masters.Clear();
        waiting.Clear();
        ZombieStep.Reset();
    }

    internal static bool AtRest(MushroomZombie zombie) => zombie != null && zombie.character != null && bodies.TryGetValue(zombie.character, out Body body) && body.atRest;

    [HarmonyPatch(typeof(CharacterRagdoll), nameof(CharacterRagdoll.FixedUpdate))]
    private static class Animated
    {
        private static bool Prefix(CharacterRagdoll __instance)
        {
            stands = 1;
            posing = null;
            Character character = __instance.character;
            if (character != null && character.isScoutmaster)
            {
                return !WaitsFar(character, __instance);
            }
            if (character == null || !character.isZombie)
            {
                return true;
            }
            Body body = Of(character);
            if (!Plugin.SmootherGame.Value || Off || body.zombie == null)
            {
                body.atRest = false;
                body.step = null;
                Carry(body, __instance, true);
                return true;
            }
            Carry(body, __instance, CarriedOff || Seen(character));
            if (LiesStill(body, __instance))
            {
                Rested++;
                return false;
            }
            if (--body.wait > 0)
            {
                LeftOut++;
                return false;
            }
            stands = body.wait = Often(character);
            posing = __instance.firstFrame ? null : body;
            return true;
        }

        /// <summary>(Not if another mod has kept the game from it.)</summary>
        private static void Postfix(CharacterRagdoll __instance, bool __runOriginal)
        {
            Body body = posing;
            posing = null;
            if (body == null || !__runOriginal || !ZombieStep.Works)
            {
                return;
            }
            body.step = body.step ?? new ZombieStep(__instance.character);
            body.step.Posed(body.wait);
        }

        private static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
        {
            MethodInfo step = AccessTools.PropertyGetter(typeof(Time), nameof(Time.fixedDeltaTime));
            return instructions.Select(i => i.Calls(step) ? new CodeInstruction(i) { operand = AccessTools.Method(typeof(ZombieBodies), nameof(Step)) } : i);
        }
    }

    /// <summary>One that comes into sight is carried on from the next step on, one that goes out of it a little longer.</summary>
    private const float CarriedOn = 0.5f;

    private static void Carry(Body body, CharacterRagdoll ragdoll, bool seen)
    {
        if (seen)
        {
            body.carriedUntil = Time.time + CarriedOn;
        }
        if (body.carried != (seen || Time.time < body.carriedUntil))
        {
            body.carried = !body.carried;
            ragdoll.SetInterpolation(body.carried);
        }
    }

    /// <summary>A camera has it, or its shadow, in view.</summary>
    private static bool Seen(Character character)
    {
        CustomizationRefs looks = character.refs.customization != null ? character.refs.customization.refs : null;
        return looks == null || Seen(looks.mainRenderer) || Seen(looks.mainRendererShadow) || Seen(looks.skeletonRenderer);
    }

    private static bool Seen(Renderer renderer) => renderer != null && renderer.isVisible;

    private static float Step() => Time.fixedDeltaTime * stands;

    /// <summary>For the tests: this one is pulled to where its animation has it now, as if just looked at.</summary>
    internal static void PosedForTests(Character character)
    {
        if (bodies.TryGetValue(character, out Body body) && body.step != null)
        {
            body.step.Posed(1);
        }
    }

    private static int Often(Character character)
    {
        if (LooksForTests > 0)
        {
            return LooksForTests;
        }
        if (!ZombieStep.Works)
        {
            return LooksInTheGame;
        }
        Vector3 at = character.refs.hip.Rig.position;
        MainCamera view = MainCamera.instance;
        if ((view == null || (view.transform.position - at).sqrMagnitude <= SeenFrom * SeenFrom) && (UnseenOff || Seen(character)))
        {
            return Looks;
        }
        for (int i = 0; i < Character.AllCharacters.Count; i++)
        {
            Character scout = Character.AllCharacters[i];
            if (scout != null && !scout.isBot && (scout.Center - at).sqrMagnitude <= InReach * InReach)
            {
                return Looks;
            }
        }
        return LooksFarOff;
    }

    /// <summary>Its steps are worked out in one go; with its body at rest nothing steers it at all.</summary>
    [HarmonyPatch(typeof(CharacterMovement), nameof(CharacterMovement.FixedUpdate))]
    private static class Steered
    {
        private static bool Prefix(CharacterMovement __instance)
        {
            Character character = __instance.character;
            if (character == null || !(character.isZombie || character.isScoutmaster))
            {
                return true;
            }
            Body body = null;
            if (!(character.isZombie ? bodies.TryGetValue(character, out body) && body.atRest : waiting.Contains(character)))
            {
                return body?.step == null || !body.step.Step(__instance);
            }
            // (What it touches meanwhile is noted down for this step, as ground to stand on.)
            __instance.groundSamples.Clear();
            __instance.groundSamples_All.Clear();
            return false;
        }
    }

    /// <summary>A Scoutmaster with no scout this near (m) is out of everybody's sight, and hearing.</summary>
    private const float FarOff = 500f;

    private static readonly Dictionary<Character, Scoutmaster> masters = new Dictionary<Character, Scoutmaster>();

    /// <summary>Those whose bodies are left alone now.</summary>
    private static readonly HashSet<Character> waiting = new HashSet<Character>();

    /// <summary>For the tests: the Scoutmaster's body is worked out as in the game.</summary>
    internal static bool MasterOff;

    /// <summary>For the tests: the steps left out for a waiting Scoutmaster.</summary>
    internal static int Waited;

    /// <summary>He has nobody to hunt, and nobody is near him: his body hangs where it is, until either changes.</summary>
    private static bool WaitsFar(Character character, CharacterRagdoll ragdoll)
    {
        if (!masters.TryGetValue(character, out Scoutmaster master))
        {
            masters[character] = master = character.GetComponent<Scoutmaster>();
        }
        bool waits = Plugin.SmootherGame.Value && !Off && !MasterOff && master != null && master.currentTarget == null && !character.warping && !character.data.dead;
        Vector3 at = character.Center;
        for (int i = 0; i < Character.AllCharacters.Count && waits; i++)
        {
            Character scout = Character.AllCharacters[i];
            waits = scout == null || scout == character || (scout.Center - at).sqrMagnitude > FarOff * FarOff;
        }
        if (!waits)
        {
            waiting.Remove(character);
            return false;
        }
        bool begins = waiting.Add(character);
        List<Bodypart> parts = ragdoll.partList;
        bool stirs = begins || parts.Count > 0 && !parts[0].Rig.IsSleeping();
        for (int i = 0; i < parts.Count; i++)
        {
            // (On the other players' games his body is pulled to where the host has him: not saved up for later.)
            parts[i].forcesToAdd = Vector3.zero;
            if (stirs && !parts[i].Rig.isKinematic)
            {
                parts[i].Rig.linearVelocity = Vector3.zero;
                parts[i].Rig.angularVelocity = Vector3.zero;
                parts[i].Rig.Sleep();
            }
        }
        Waited++;
        return true;
    }

    /// <summary>The Scoutmaster where he waits. (A storm's push would wake his body, only for it to be laid to rest again.)</summary>
    internal static bool WaitsFarOff(Character character) => waiting.Count > 0 && waiting.Contains(character);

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
            // (Each in its turn, so that they are not all worked out in the same step.)
            bodies[character] = body = new Body { zombie = character.GetComponent<MushroomZombie>(), stillSince = Time.fixedTime, wait = 1 + bodies.Count % Looks };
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
