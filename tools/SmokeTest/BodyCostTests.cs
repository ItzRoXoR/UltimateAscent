using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using UltimateAscent.Core;
using UltimateAscent.Features;
using Unity.Jobs.LowLevel.Unsafe;
using UnityEngine;

namespace UltimateAscent.SmokeTest;

/// <summary>What a whole scout's body costs (every zombie at the peak is one), part by part.</summary>
internal sealed partial class Runner
{
    /// <summary>
    /// "-Only bodycost": the scout hangs in the air by the statue the gems go in. First 14 m from it, with the zombies near by
    /// asleep, then over it, with all of the peak's zombies awake below: the game as it runs, with "Smoother Game", with the
    /// zombies' bodies as in the game, and with none of them, in turns. With "bodyparts" also each part of a body's step by itself, with
    /// "peakparts" what the physics go on there without any zombie awake; with "bodysounds" only what their sounds cost.
    /// </summary>
    private IEnumerator BodyCost()
    {
        Transform summit = PeakHill.Summit();
        if (summit == null)
        {
            Fail("body cost: the summit", "not found");
            yield break;
        }
        // (With "flytimers": every method of theirs timed, not only those the engine calls.)
        foreach (string each in new[] { "CharacterMovement", "CharacterRagdoll", "Bodypart", "MushroomZombie", "CharacterAnimations" }.Where(c => !MethodClock.Closer.Contains(c)))
        {
            MethodClock.Closer.Add(each);
        }
        yield return BeginBook();
        HeldWeather.Hold(true);
        // (Whoever is at the computer may move the mouse meanwhile: that turned the view from the sky to the zombies once.)
        Harmony mouse = new Harmony("ultimateascent.smoketest.stillmouse.bodies");
        mouse.Patch(AccessTools.Method(typeof(CharacterInput), "Sample"), postfix: new HarmonyMethod(typeof(Runner), nameof(StillMouse)));
        try
        {
            if (Zorro.Core.Singleton<MapHandler>.Instance.currentSegment != (int)Segment.TheKiln)
            {
                MapHandler.JumpToSegment(Segment.TheKiln);
                yield return new WaitForSeconds(10f);
            }
            if (!ByTheStatue(summit.position, out Vector3 at, out Vector3 away, out Vector3 near))
            {
                Fail("body cost: the statue the gems go in", "no place by it");
                yield break;
            }
            IEnumerator LookUpFor(float seconds, Func<bool> until)
            {
                for (float end = Time.time + seconds; Time.time < end && !until();)
                {
                    Local.data.lookValues = new Vector2(Local.data.lookValues.x, 85f);
                    yield return null;
                }
            }

            Local.data.lookValues = new Vector2(Local.data.lookValues.x, 85f);
            yield return WarpOnto(away + Vector3.down * 3.5f);
            wings = Local.gameObject.AddComponent<Wings>();
            wings.Scout = Local;
            wings.Take(new List<Vector3> { away }, 5f);
            yield return LookUpFor(14f, () => false);
            List<MushroomZombie> zombies = PeakOnes();
            Info("body cost: those asleep", $"{zombies.Count} of {PeakZombies.Places.Count} there: {States(zombies)}; at rest {zombies.Count(ZombieBodies.AtRest)}");
            if (AskedFor("bodyparts"))
            {
                yield return StepsInTurns(zombies, "asleep");
            }
            if (AskedFor("peakparts"))
            {
                // What the physics and the sounds go on there anyway.
                yield return InTurns("the peak, nobody awake", StepWays("the peak, nobody awake"), 8, 0.3f, 0.6f);
                yield return SolidsThatMove("the peak, nobody awake");
                yield return InTurns("the peak, nobody awake, the big parts", BigPartsOfAStep(), 6, 0.5f, 0.6f);
            }
            wings.Take(new List<Vector3> { near }, 5f);
            yield return LookUpFor(40f, () => PeakOnes().Count >= PeakZombies.Count && PeakOnes().All(z => Hunts(z)));
            yield return LookUpFor(12f, () => false);
            zombies = PeakOnes();
            Info("body cost: awake", $"{zombies.Count} of {PeakZombies.Places.Count} there: {States(zombies)}; {string.Join(", ", zombies.Select(z => $"{Vector3.Distance(z.character.Center, Local.Center):0}"))} m from the scout");
            if (zombies.Count == 0)
            {
                Fail("body cost: zombies at the peak", "none");
                yield break;
            }
            if (AskedFor("bodyparts"))
            {
                yield return PartsOfAStep(zombies);
                yield return SameSteps(zombies);
            }
            (int all, int seen, int carried) Carried()
            {
                List<MushroomZombie> there = zombies.Where(z => z != null).ToList();
                return (there.Count, there.Count(z => Shows(z)), there.Count(z => z.character.refs.ragdoll.partList.All(p => p.Rig.interpolation == RigidbodyInterpolation.Interpolate)));
            }

            var unseen = Carried();
            // (One that leaps may come into view, and is carried on then.)
            Check("zombies nobody sees go from step to step", unseen.seen <= 3 && unseen.carried <= unseen.seen + 1 && ZombieBodies.NotCarried == unseen.all - unseen.carried, $"{unseen.all} awake, {unseen.seen} seen, {unseen.carried} carried on between the steps");
            if (AskedFor("silentloops"))
            {
                yield return EveryLoopHeard($"{zombies.Count} zombies after the scout", For(12f));
            }
            if (AskedFor("bodysounds"))
            {
                SoundsThatPlay($"{zombies.Count} zombies awake, unseen");
                yield return InTurns($"{zombies.Count} zombies awake, unseen, their sounds", SoundWays(OfAZombie), 10, 0.5f, 0.8f);
                yield return InTurns($"{zombies.Count} zombies awake, unseen, all sounds", SoundWays(_ => true), 8, 0.5f, 0.8f);
            }
            if (AskedFor("bodystorm"))
            {
                yield return BodiesInTheWeather(zombies, "unseen");
            }
            if (!AskedFor("bodysounds") && !AskedFor("bodystorm") || AskedFor("bodyways"))
            {
                yield return InTurns($"{zombies.Count} zombies awake, unseen", BodyWays(zombies, false), 8, 0.4f, 0.8f);
                yield return new WaitForSeconds(1f);
                yield return Climbs(zombies);
            }
            if (AskedFor("holdstill"))
            {
                yield return HoldStill("Zombies unseen");
            }
            Local.data.lookValues = new Vector2(Local.data.lookValues.x, 85f);
            yield return new WaitForSeconds(1.5f);
            var after = Carried();
            Check("with them as in the game and back, those nobody sees go from step to step again", after.carried <= after.seen + 1, $"{after}");

            // The same with all of them in view: seen from over them.
            costEye = gameObject.AddComponent<FixedEye>();
            void LookAtThem()
            {
                Vector3 middle = zombies.Where(z => z != null).Select(z => z.character.Center).OrderBy(c => Vector3.Distance(c, Local.Center)).Take(10).Aggregate(Vector3.zero, (sum, c) => sum + c) / Mathf.Max(1, Mathf.Min(10, zombies.Count(z => z != null)));
                costEye.At = middle + new Vector3(7f, 9f, 7f);
                costEye.To = middle;
            }

            LookAtThem();
            int late = 0, looked = 0, most = 0;
            for (float until = Time.time + 4f; Time.time < until;)
            {
                yield return new WaitForFixedUpdate();
                yield return null;
                var now = Carried();
                looked++;
                most = Mathf.Max(most, now.seen);
                late += now.carried < now.seen ? 1 : 0;
            }
            Check("zombies in view are carried on between the steps", most > 0 && late <= 2, $"up to {most} of {zombies.Count} in view, {looked} looks, one in view not carried on in {late} of them (it comes into view between two steps)");
            Screenshot("zombies-in-view");
            yield return null;
            LookAtThem();
            Info("body cost: in view", $"{Carried()}; {string.Join(", ", zombies.Where(z => z != null).Select(z => $"{Vector3.Distance(z.character.Center, costEye.At):0}"))} m from the eye");
            if (AskedFor("bodystorm"))
            {
                yield return BodiesInTheWeather(zombies, "in view");
            }
            if (!AskedFor("bodysounds") && !AskedFor("bodystorm") || AskedFor("bodyways"))
            {
                yield return InTurns($"{zombies.Count} zombies awake, {Carried().seen} in view", BodyWays(zombies, true), 8, 0.4f, 0.8f);
            }
            yield return new WaitForSeconds(1f);
            Info("body cost: in view, at the end", $"{Carried()}");
            if (AskedFor("holdstill"))
            {
                LookAtThem();
                yield return HoldStill("Zombies seen");
            }
            Screenshot("zombies-in-view-end");
            yield return null;
        }
        finally
        {
            if (costEye != null)
            {
                Destroy(costEye);
            }
            mouse.UnpatchSelf();
            LandFlight();
            HeldWeather.Hold(false);
            EndBook("body.");
        }
    }

    /// <summary>How often the awake ones take hold of a wall, feeling for one twenty times a second on the ground and in every frame: ten seconds each, twice.</summary>
    private IEnumerator Climbs(List<MushroomZombie> zombies)
    {
        int[] began = new int[2];
        float[] climbing = new float[2];
        try
        {
            for (int turn = 0; turn < 4; turn++)
            {
                int way = turn & 1;
                ZombieFrames.WallsOff = way == 1;
                HashSet<MushroomZombie> up = new HashSet<MushroomZombie>(zombies.Where(z => z != null && z.character.data.isClimbing));
                for (float until = Time.time + 10f; Time.time < until;)
                {
                    yield return null;
                    foreach (MushroomZombie zombie in zombies.Where(z => z != null))
                    {
                        if (!zombie.character.data.isClimbing)
                        {
                            up.Remove(zombie);
                            continue;
                        }
                        climbing[way] += Time.deltaTime;
                        began[way] += up.Add(zombie) ? 1 : 0;
                    }
                }
            }
        }
        finally
        {
            ZombieFrames.WallsOff = false;
        }
        Info("body cost: climbs in 20 s", $"feeling for a wall twenty times a second {began[0]} (for {climbing[0]:0} s in all), in every frame {began[1]} (for {climbing[1]:0} s)");
    }

    /// <summary>Everything a thing knows by itself, to be put back.</summary>
    private static Action Keep(object of)
    {
        (FieldInfo field, object value)[] values = of.GetType().GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic).Where(f => !f.IsInitOnly && !f.IsLiteral).Select(f => (f, f.GetValue(of))).ToArray();
        return () =>
        {
            foreach ((FieldInfo field, object value) in values)
            {
                field.SetValue(of, value);
            }
        };
    }

    /// <summary>
    /// The same step of an awake zombie's body worked out twice from the same state, by the mod in one go and by the game: the speeds each
    /// of its parts would leave it with, and what each way takes. For zombies on the ground, in the air and limp.
    /// </summary>
    private IEnumerator SameSteps(List<MushroomZombie> zombies)
    {
        Dictionary<string, (int steps, float speed, float speedOff, float spin, float spinOff, float handedOn, float aim, int gravity)> found = new Dictionary<string, (int, float, float, float, float, float, float, int)>();
        List<double> mine = new List<double>(), theirs = new List<double>();
        Stopwatch watch = new Stopwatch();
        double toUs = 1000000.0 / Stopwatch.Frequency;
        int done = ZombieStep.Steps, compared = 0;
        ZombieBodies.LooksForTests = 1;
        string worst = "";
        float most = 0f;
        List<double>[] mineIn = { new List<double>(), new List<double>() }, theirsIn = { new List<double>(), new List<double>() };
        try
        {
            for (int turn = 0; turn < 420; turn++)
            {
                yield return new WaitForFixedUpdate();
                List<Character> bodies = zombies.Where(z => z != null && !ZombieBodies.AtRest(z)).Select(z => z.character).ToList();
                if (bodies.Count == 0)
                {
                    break;
                }
                Character body = bodies[turn % bodies.Count];
                CharacterMovement movement = body.refs.movement;
                List<Bodypart> parts = body.refs.ragdoll.partList;
                float step = Time.fixedDeltaTime;
                Action data = Keep(body.data), moves = Keep(movement);
                CharacterMovement.PlayerGroundSample[] ground = movement.groundSamples.ToArray(), all = movement.groundSamples_All.ToArray();
                (Vector3 speed, Vector3 spin, Vector3 forces)[] before = parts.Select(p => (p.Rig.linearVelocity, p.Rig.angularVelocity, p.forcesToAdd)).ToArray();
                void Back()
                {
                    data();
                    moves();
                    movement.groundSamples.Clear();
                    movement.groundSamples.AddRange(ground);
                    movement.groundSamples_All.Clear();
                    movement.groundSamples_All.AddRange(all);
                    for (int i = 0; i < parts.Count; i++)
                    {
                        parts[i].Rig.linearVelocity = before[i].speed;
                        parts[i].Rig.angularVelocity = before[i].spin;
                        parts[i].forcesToAdd = before[i].forces;
                    }
                }

                // (Whoever comes second finds everything at hand already: they take turns at that.)
                bool gameFirst = (turn / bodies.Count & 1) == 1;
                double TheGame()
                {
                    ZombieStep.Off = true;
                    watch.Restart();
                    movement.FixedUpdate();
                    double its = watch.ElapsedTicks * toUs;
                    ZombieStep.Off = false;
                    return its;
                }

                void NoForces()
                {
                    foreach (Bodypart part in parts)
                    {
                        part.Rig.AddForce(-part.Rig.GetAccumulatedForce(step));
                        part.Rig.AddTorque(-part.Rig.GetAccumulatedTorque(step));
                    }
                }

                if (gameFirst)
                {
                    theirsIn[0].Add(TheGame());
                    NoForces();
                    Back();
                }
                // (The game's step has it look at the animation anew: what it is pulled towards is where that is now.)
                ZombieBodies.PosedForTests(body);
                int stepped = ZombieStep.Steps;
                watch.Restart();
                movement.FixedUpdate();
                double took = watch.ElapsedTicks * toUs;
                if (ZombieStep.Steps == stepped)
                {
                    Back();
                    continue;
                }
                mine.Add(took);
                mineIn[gameFirst ? 1 : 0].Add(took);
                float control = body.data.currentRagdollControll;
                string state = control < 0.9f ? "limp" : body.data.isGrounded ? "on the ground" : "in the air";
                (Vector3 speed, Vector3 spin, Vector3 forces, Quaternion aim, bool falls)[] after = parts.Select(p => (p.Rig.linearVelocity, p.Rig.angularVelocity, p.forcesToAdd, p.joint != null ? p.joint.targetRotation : Quaternion.identity, p.Rig.useGravity)).ToArray();
                float headHigh = body.data.currentHeadHeight, headAim = body.data.targetHeadHeight;
                bool stood = body.data.isGrounded;
                Back();
                double itTook = TheGame();
                theirs.Add(itTook);
                if (!gameFirst)
                {
                    theirsIn[1].Add(itTook);
                }
                found.TryGetValue(state, out var known);
                known.steps++;
                for (int i = 0; i < parts.Count; i++)
                {
                    Rigidbody rig = parts[i].Rig;
                    // (What the game leaves to the engine to add as the step is worked out.)
                    Vector3 force = rig.GetAccumulatedForce(step), torque = rig.GetAccumulatedTorque(step);
                    Quaternion lies = rig.rotation * rig.inertiaTensorRotation;
                    Vector3 along = Quaternion.Inverse(lies) * torque, heavy = rig.inertiaTensor;
                    Vector3 speed = rig.linearVelocity + force * (step / rig.mass), spin = rig.angularVelocity + lies * new Vector3(along.x / heavy.x, along.y / heavy.y, along.z / heavy.z) * step;
                    known.speed = Mathf.Max(known.speed, (speed - before[i].speed).magnitude);
                    known.speedOff = Mathf.Max(known.speedOff, (speed - after[i].speed).magnitude);
                    if ((speed - after[i].speed).magnitude > most)
                    {
                        most = (speed - after[i].speed).magnitude;
                        worst = $"{parts[i].partType} of {rig.mass:0.00} kg, {state}: from {before[i].speed:F4} to {after[i].speed:F4}, in the game {speed:F4}; forces waiting for it {before[i].forces:F3}; on the ground {stood} and {body.data.isGrounded}; its head at {headHigh:0.00000} and {body.data.currentHeadHeight:0.00000}, to be at {headAim:0.00000} and {body.data.targetHeadHeight:0.00000}; control {control:0.0000} and {body.data.currentRagdollControll:0.0000}; at {rig.position:F2}";
                    }
                    known.spin = Mathf.Max(known.spin, (spin - before[i].spin).magnitude);
                    known.spinOff = Mathf.Max(known.spinOff, (spin - after[i].spin).magnitude);
                    known.handedOn = Mathf.Max(known.handedOn, (parts[i].forcesToAdd - after[i].forces).magnitude * step / rig.mass);
                    known.aim = Mathf.Max(known.aim, parts[i].joint != null ? Quaternion.Angle(parts[i].joint.targetRotation, after[i].aim) : 0f);
                    known.gravity += rig.useGravity != after[i].falls ? 1 : 0;
                    rig.AddForce(-force);
                    rig.AddTorque(-torque);
                }
                found[state] = known;
                Back();
                compared++;
            }
        }
        finally
        {
            ZombieStep.Off = false;
            ZombieBodies.LooksForTests = 0;
        }
        foreach (var each in found)
        {
            Check($"a zombie {each.Key}: the mod's step of its body is the game's", each.Value.speedOff <= 0.002f + each.Value.speed * 0.002f && each.Value.spinOff <= 0.02f + each.Value.spin * 0.005f && each.Value.handedOn <= 0.002f && each.Value.aim < 0.2f && each.Value.gravity == 0,
                $"{each.Value.steps} steps; a part's speed changes by up to {each.Value.speed:0.00} m/s in one, off by at most {each.Value.speedOff:0.00000}; its spin by up to {each.Value.spin:0.00} rad/s, off by at most {each.Value.spinOff:0.0000}; what is handed on to the next step off by {each.Value.handedOn:0.00000} m/s, its joint's aim by {each.Value.aim:0.000} degrees; left to fall otherwise {each.Value.gravity}");
        }
        if (compared == 0)
        {
            Fail("a zombie's body worked out by the mod", $"never ({ZombieStep.Steps - done} steps)");
            yield break;
        }
        mine.Sort();
        theirs.Sort();
        string Middle(List<double> of)
        {
            of.Sort();
            return of.Count == 0 ? "-" : $"{of[of.Count / 2]:0.0}";
        }

        Info("body cost: a step but for the animation", $"first: by the mod {Middle(mineIn[0])} us, by the game {Middle(theirsIn[0])}; second, with everything at hand: by the mod {Middle(mineIn[1])}, by the game {Middle(theirsIn[1])} (the middle ones of {mine.Count})");
        Info("body cost: the biggest difference", worst);
    }

    /// <summary>Something of it, or its shadow, is in view.</summary>
    private static bool Shows(MushroomZombie zombie)
    {
        CustomizationRefs looks = zombie.character.refs.customization.refs;
        return new Renderer[] { looks.mainRenderer, looks.mainRendererShadow, looks.skeletonRenderer }.Any(r => r != null && r.isVisible);
    }

    /// <summary>The awake zombies with each of the savings left out, with others tried, and without their bodies.</summary>
    private List<(string name, Action begin, Action end)> BodyWays(List<MushroomZombie> zombies, bool seen)
    {
        List<Rigidbody> rigs = zombies.Where(z => z != null).SelectMany(z => z.character.refs.ragdoll.partList).Select(p => p.Rig).ToList();
        void Rigs(Action<Rigidbody> act)
        {
            foreach (Rigidbody rig in rigs.Where(r => r != null))
            {
                act(rig);
            }
        }

        void Steps(bool on)
        {
            foreach (MushroomZombie zombie in zombies.Where(z => z != null))
            {
                zombie.character.refs.ragdoll.enabled = zombie.character.refs.movement.enabled = on;
            }
        }

        // (Never the whole zombie at once: switched on again, the engine finds its rig unbuilt and gives up the game.)
        List<Behaviour> scripts = zombies.Where(z => z != null).SelectMany(z => z.GetComponentsInChildren<Behaviour>()).Where(b => b.enabled && (b is AudioSource || b is MonoBehaviour && b.GetType().Namespace == null && AccessTools.Method(b.GetType(), "Update") != null
            && AccessTools.Method(b.GetType(), "OnEnable") == null && AccessTools.Method(b.GetType(), "OnDisable") == null)).ToList();
        void Scripts(bool on) => scripts.Where(b => b != null).ToList().ForEach(b => b.enabled = on);
        void Skins(bool on) => zombies.Where(z => z != null).SelectMany(z => z.GetComponentsInChildren<Renderer>()).ToList().ForEach(r => r.forceRenderingOff = !on);

        List<Animator> animators = zombies.Where(z => z != null).Select(z => z.character.refs.animator).ToList();
        List<(string name, Action begin, Action end)> ways = new List<(string, Action, Action)>
        {
            ("as it is", null, null),
            ("all of it as in the game", () => { ZombieBodies.Off = true; ZombieFrames.MouthOff = ZombieFrames.SightOff = ZombieFrames.WallsOff = SmallSavings.EffectsOff = SmallSavings.ContactsOff = SilentLoops.Off = true; }, () => { ZombieBodies.Off = false; ZombieFrames.MouthOff = ZombieFrames.SightOff = ZombieFrames.WallsOff = SmallSavings.EffectsOff = SmallSavings.ContactsOff = SilentLoops.Off = false; }),
            ($"the sounds nobody hears going on, as in the game ({SilentLoops.All.Count(l => l.stopped)} of {SilentLoops.All.Count()})", () => SilentLoops.Off = true, () => SilentLoops.Off = false),
            ("without any of 1.7.1's savings", () => Savings(false), () => Savings(true)),
            ("a wall felt for in every frame, and what they touch as in the game", () => ZombieFrames.WallsOff = SmallSavings.ContactsOff = true, () => ZombieFrames.WallsOff = SmallSavings.ContactsOff = false),
            ("no bodies", () => { Steps(false); Rigs(rig => { rig.isKinematic = true; rig.detectCollisions = false; }); }, () => { Rigs(rig => { rig.detectCollisions = true; rig.isKinematic = false; }); Steps(true); }),
            ("no bodies, scripts, sounds or skins", () => { Steps(false); Rigs(rig => { rig.isKinematic = true; rig.detectCollisions = false; }); Scripts(false); Skins(false); }, () => { Skins(true); Scripts(true); Rigs(rig => { rig.detectCollisions = true; rig.isKinematic = false; }); Steps(true); }),
        };
        Info("body cost: how their parts are looked at", string.Join(", ", rigs.Where(r => r != null).GroupBy(r => r.collisionDetectionMode).Select(g => $"{g.Count()}x {g.Key}")) + $"; the same thing for all contacts: {Physics.reuseCollisionCallbacks}");
        if (!seen)
        {
            return ways;
        }
        List<Renderer> skins = animators.SelectMany(a => a.GetComponentsInChildren<Renderer>()).Where(r => r.enabled && r.gameObject.activeInHierarchy).ToList();
        Dictionary<Renderer, UnityEngine.Rendering.ShadowCastingMode> casts = skins.ToDictionary(r => r, r => r.shadowCastingMode);
        Info("body cost: what is drawn of them", string.Join("; ", skins.GroupBy(r => $"{r.GetType().Name} '{r.name}' ({r.shadowCastingMode}, {r.sharedMaterials.Length} looks)").OrderByDescending(g => g.Count()).Select(g => $"{g.Count()}x {g.Key}")));
        ways.Add(("no smoothing between the steps", () => Rigs(rig => rig.interpolation = RigidbodyInterpolation.None), () => Rigs(rig => rig.interpolation = RigidbodyInterpolation.Interpolate)));
        ways.Add(("their skins not drawn", () => skins.Where(r => r != null).ToList().ForEach(r => r.forceRenderingOff = true), () => skins.Where(r => r != null).ToList().ForEach(r => r.forceRenderingOff = false)));
        ways.Add(("without their shadows", () => skins.Where(r => r != null).ToList().ForEach(r => r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off), () => skins.Where(r => r != null).ToList().ForEach(r => r.shadowCastingMode = casts[r])));
        return ways;
    }

    /// <summary>What the game's item manager takes for one look at all: the items, and the other things whose scripts it switches (the middle one of 25).</summary>
    private static string ItemManagerCost()
    {
        global::Peak.ItemOptimizationManager manager = FindFirstObjectByType<global::Peak.ItemOptimizationManager>();
        if (manager == null)
        {
            return "no such thing there";
        }
        var all = global::Peak.ItemOptimizationManager.ITEM_DATA_LIST;
        List<global::Peak.GenericOptimizer> things = global::Peak.ItemOptimizationManager.GENERIC_LIST;
        List<double> items = new List<double>(), others = new List<double>(), whole = new List<double>();
        for (int i = 0; i < 25; i++)
        {
            Stopwatch watch = Stopwatch.StartNew();
            foreach (var each in all)
            {
                manager.UpdateItemActivity(each.Value);
                manager.UpdateItemScriptEnabled(each.Value);
            }
            items.Add(watch.Elapsed.TotalMilliseconds);
            watch.Restart();
            foreach (global::Peak.GenericOptimizer each in things)
            {
                each.UpdateOptimization();
            }
            others.Add(watch.Elapsed.TotalMilliseconds);
            watch.Restart();
            manager.Update();
            whole.Add(watch.Elapsed.TotalMilliseconds);
        }
        items.Sort();
        others.Sort();
        whole.Sort();
        return $"{all.Count} items {items[12]:0.000} ms ({all.Values.Count(d => d.scriptsActive)} of them with their scripts on); {things.Count} other things {others[12]:0.000} ms ({things.Count(g => g.scriptsEnabled)} on): "
            + string.Join(", ", things.GroupBy(g => g.name.Split('(')[0].Trim()).OrderByDescending(g => g.Count()).Take(8).Select(g => $"{g.Count()} {g.Key}"))
            + $"; as the mod has it {whole[12]:0.000} ms";
    }

    /// <summary>Each part of a body's physics step by itself: 40 times for each zombie, microseconds a time (the middle one).</summary>
    private IEnumerator PartsOfAStep(List<MushroomZombie> zombies)
    {
        List<Character> bodies = zombies.Where(z => z != null).Select(z => z.character).ToList();
        Rigidbody one = bodies[0].refs.hip.Rig;
        Info("body cost: a body", $"{bodies[0].refs.ragdoll.partList.Count} parts, {bodies[0].GetComponentsInChildren<Collider>().Length} colliders, {bodies[0].GetComponentsInChildren<Transform>(true).Length} things; solver {one.solverIterations}/{one.solverVelocityIterations}, {one.collisionDetectionMode}, "
            + $"{one.interpolation}, sleeps under {one.sleepThreshold}; physics' own: {Physics.defaultSolverIterations}/{Physics.defaultSolverVelocityIterations}; animator: {bodies[0].refs.animator.layerCount} layers, {bodies[0].refs.animator.parameterCount} parameters, {bodies[0].refs.animator.updateMode}, {bodies[0].refs.animator.cullingMode}");
        Info("body cost: the physics", $"changed places looked up before every ray: {Physics.autoSyncTransforms}, contacts told of anew: {!Physics.reuseCollisionCallbacks}, {Physics.simulationMode}, a step {Time.fixedDeltaTime * 1000f:0.0} ms");
        double toUs = 1000000.0 / Stopwatch.Frequency;
        Stopwatch watch = new Stopwatch();
        Dictionary<string, List<double>> took = new Dictionary<string, List<double>>();
        void Time1(string what, Action act)
        {
            watch.Restart();
            act();
            watch.Stop();
            if (!took.TryGetValue(what, out List<double> all))
            {
                took[what] = all = new List<double>();
            }
            all.Add(watch.ElapsedTicks * toUs);
        }

        int usual = JobsUtility.JobWorkerCount;
        int[] counts = { usual, 0, 1, 2, 4, JobsUtility.JobWorkerMaximumCount };
        System.Random order = new System.Random(815);
        yield return new WaitForFixedUpdate();
        for (int round = 0; round < 40; round++)
        {
            foreach (int count in counts.OrderBy(_ => order.Next()).ToArray())
            {
                Time1($"setting the helpers to {count}", () => JobsUtility.JobWorkerCount = count);
                foreach (Character body in bodies)
                {
                    if (body != null)
                    {
                        Time1($"the animation, {count} helpers", () => body.refs.animator.playableGraph.Evaluate(0f));
                    }
                }
            }
            JobsUtility.JobWorkerCount = usual;
            foreach (Character body in bodies.Where(b => b != null))
            {
                CharacterRagdoll ragdoll = body.refs.ragdoll;
                List<Bodypart> parts = ragdoll.partList;
                Time1("turning the body", ragdoll.RotateCharacter);
                Time1("the hands' reach (sync)", body.refs.ikRigBuilder.SyncLayers);
                Time1("the hands' reach (own graph)", () => body.refs.ikRigBuilder.Evaluate(0f));
                Time1("the hands' aims", body.refs.animations.ConfigureIK);
                Time1("each part's aim", () => parts.ForEach(part => part.SaveAnimationData()));
                Time1("head, hip and look", ragdoll.SaveAdditionalTransformPositions);
                Time1("turning it back", ragdoll.ResetRotation);
                Time1("each part back in its place", () => parts.ForEach(part => part.ResetTransform()));
                Time1("ground: the ray", body.refs.movement.RaycastGroundCheck);
                Time1("the joints' aims", () => parts.ForEach(part => part.FollowRotation_Joint()));
            }
            if (round % 4 == 3)
            {
                yield return new WaitForFixedUpdate();
            }
        }
        foreach (KeyValuePair<string, List<double>> each in took)
        {
            each.Value.Sort();
            Info($"body cost: {each.Key}", $"{each.Value[each.Value.Count / 2]:0.0} us (a tenth under {each.Value[each.Value.Count / 10]:0.0}, over {each.Value[each.Value.Count * 9 / 10]:0.0})");
        }
    }

    /// <summary>The game as it runs, a second and a half at a time, with one thing about the zombies changed.</summary>
    private IEnumerator StepsInTurns(List<MushroomZombie> zombies, string how)
    {
        void EachPart(Action<Rigidbody> act)
        {
            foreach (MushroomZombie zombie in zombies.Where(z => z != null))
            {
                zombie.character.refs.ragdoll.partList.ForEach(part => act(part.Rig));
            }
        }

        void Steps(bool on)
        {
            foreach (MushroomZombie zombie in zombies.Where(z => z != null))
            {
                zombie.character.refs.ragdoll.enabled = zombie.character.refs.movement.enabled = on;
            }
        }

        (string what, Action begin, Action end)[] ways =
        {
            ("Smoother Game", () => { }, () => { }),
            ("their bodies as in the game", () => ZombieBodies.Off = true, () => ZombieBodies.Off = false),
            ("no bodies", () => { Steps(false); EachPart(rig => { rig.isKinematic = true; rig.detectCollisions = false; }); }, () => { EachPart(rig => { rig.detectCollisions = true; rig.isKinematic = false; }); Steps(true); }),
        };
        System.Random order = new System.Random(2208);
        Dictionary<string, List<int>> legs = ways.ToDictionary(way => way.what, _ => new List<int>());
        for (int round = 1; round <= 8; round++)
        {
            foreach ((string what, Action begin, Action end) in ways.OrderBy(_ => order.Next()).ToArray())
            {
                begin();
                // (One asleep comes to rest again within some two seconds.)
                yield return new WaitForSeconds(how == "asleep" ? 2.5f : 0.4f);
                legs[what].Add(FrameBook.Legs.Count);
                FrameBook.Enter($"{how}, {what}, round {round}");
                yield return new WaitForSeconds(1.5f);
                FrameBook.Leave();
                end();
                yield return new WaitForSeconds(0.1f);
            }
        }
        foreach (KeyValuePair<string, List<int>> each in legs)
        {
            List<int> frames = Enumerable.Range(0, FrameBook.Frames.Count).Where(i => each.Value.Contains(FrameBook.Frames[i].leg)).ToList();
            double steps = Math.Max(1, frames.Sum(i => FrameBook.Frames[i].steps));
            Info($"body cost, {zombies.Count(z => z != null)} zombies {how}, {each.Key}", $"{1000.0 / frames.Average(i => FrameBook.Frames[i].ms):0.0} FPS, {frames.Average(i => FrameBook.Frames[i].ms):0.00} ms a frame, {steps / frames.Count:0.00} steps a frame; a step's physics {frames.Sum(i => FrameBook.StageOf(i, "FixedUpdate.PhysicsFixedUpdate")) / steps:0.00} ms, "
                + $"scripts {frames.Sum(i => FrameBook.StageOf(i, "FixedUpdate.ScriptRunBehaviourFixedUpdate")) / steps:0.00}; a frame's scripts {frames.Average(i => FrameBook.StageOf(i, "Update.ScriptRunBehaviourUpdate")):0.00}, sound {frames.Average(i => FrameBook.StageOf(i, "PostLateUpdate.UpdateAudio")):0.00}");
        }
    }
}
