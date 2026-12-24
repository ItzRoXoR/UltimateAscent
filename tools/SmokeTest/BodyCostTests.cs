using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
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
    /// zombies' bodies as in the game, and with none of them, in turns. With "bodyparts" also each part of a body's step by itself.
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
        try
        {
            MapHandler.JumpToSegment(Segment.TheKiln);
            yield return new WaitForSeconds(10f);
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
            yield return StepsInTurns(zombies, "asleep");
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
            }
            yield return StepsInTurns(zombies, "awake");
        }
        finally
        {
            LandFlight();
            HeldWeather.Hold(false);
            EndBook("body.");
        }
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
