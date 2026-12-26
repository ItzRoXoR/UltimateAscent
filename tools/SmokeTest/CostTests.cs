using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using BepInEx;
using HarmonyLib;
using Photon.Pun;
using UltimateAscent.Core;
using UltimateAscent.Features;
using UltimateAscent.Features.Weather;
using Unity.Profiling;
using UnityEngine;
using Zorro.Core;
using Object = UnityEngine.Object;

namespace UltimateAscent.SmokeTest;

/// <summary>The mod's own look at things in every frame left out, for a moment.</summary>
[HarmonyPatch(typeof(Runtime), "Update")]
internal static class RulesRest
{
    internal static bool On;

    private static bool Prefix() => !On;
}

/// <summary>What single things cost, wherever the computer is busy with something else as well: each way for a moment, by turns, many times over.</summary>
internal sealed partial class Runner
{
    /// <summary>With the turns also what the engine counts: things drawn, changes of the look, triangles, what casts shadows.</summary>
    private static bool turnCounters;
    private static readonly (string name, ProfilerCategory category, string counter, double unit)[] TurnCounters =
    {
        ("draws", ProfilerCategory.Render, "Draw Calls Count", 1), ("batches", ProfilerCategory.Render, "Batches Count", 1), ("looks", ProfilerCategory.Render, "SetPass Calls Count", 1), ("million triangles", ProfilerCategory.Render, "Triangles Count", 1e6),
        ("shadow casters", ProfilerCategory.Render, "Shadow Casters Count", 1),
    };

    private static float MiddleOf(List<double> values, double share)
    {
        if (values.Count == 0)
        {
            return float.NaN;
        }
        values.Sort();
        return (float)values[Mathf.Clamp((int)(share * values.Count), 0, values.Count - 1)];
    }

    /// <summary>
    /// The ways by turns, in an order that changes: each begins, settles, is measured and ends. Told for each: a frame's time, what it
    /// makes against the first way in the same round (the middle one of the rounds, and the middle half of them), the stages of the
    /// frame that differ most, a step's physics and scripts, and the longest frame as it began.
    /// </summary>
    private IEnumerator InTurns(string what, List<(string name, Action begin, Action end)> ways, int rounds, float settle, float seconds)
    {
        List<ProfilerRecorder> recorders = turnCounters ? TurnCounters.Select(c => ProfilerRecorder.StartNew(c.category, c.counter)).ToList() : new List<ProfilerRecorder>();
        double[,] counted = new double[ways.Count, TurnCounters.Length];
        int[] counts = new int[ways.Count];
        System.Random order = new System.Random(4711 + what.Length);
        List<(int way, int round, int begun, int from, int to)> turns = new List<(int, int, int, int, int)>();
        FrameBook.Enter(what);
        // (A sound nobody hears is stopped at once, not after three seconds.)
        SilentLoops.SilentSeconds = 0f;
        yield return null;
        for (int round = 0; round < rounds; round++)
        {
            foreach (int way in Enumerable.Range(0, ways.Count).OrderBy(_ => order.Next()).ToArray())
            {
                int begun = FrameBook.Frames.Count;
                ways[way].begin?.Invoke();
                for (float until = Time.unscaledTime + settle; Time.unscaledTime < until;)
                {
                    yield return null;
                }
                int from = FrameBook.Frames.Count + 1;
                for (float until = Time.unscaledTime + seconds; Time.unscaledTime < until;)
                {
                    yield return null;
                    for (int c = 0; c < recorders.Count; c++)
                    {
                        counted[way, c] += recorders[c].Valid ? recorders[c].LastValue : 0;
                    }
                    counts[way]++;
                }
                turns.Add((way, round, begun, from, FrameBook.Frames.Count));
                ways[way].end?.Invoke();
            }
        }
        FrameBook.Leave();
        SilentLoops.SilentSeconds = 3f;
        recorders.ForEach(r => r.Dispose());
        string Counted(int way) => recorders.Count == 0 || counts[way] == 0 ? "" : "; " + string.Join(", ", Enumerable.Range(0, TurnCounters.Length).Select(c => $"{TurnCounters[c].name} {counted[way, c] / counts[way] / TurnCounters[c].unit:0.##}"));
        int stages = LoopClock.Names.Count;
        List<List<int>> frames = ways.Select(_ => new List<int>()).ToList();
        double[,] means = new double[ways.Count, rounds];
        double[] longest = new double[ways.Count];
        foreach ((int way, int round, int begun, int from, int to) in turns)
        {
            // (Without the slowest twentieth and the frames with a cleanup of the memory in them.)
            List<int> here = Enumerable.Range(from, Mathf.Max(0, to - from)).Where(i => i < FrameBook.Frames.Count && !FrameBook.Frames[i].cleaned).OrderBy(i => FrameBook.Frames[i].ms).ToList();
            here = here.Take(Mathf.Max(1, here.Count - here.Count / 20)).ToList();
            frames[way].AddRange(here);
            means[way, round] = here.Count > 0 ? here.Average(i => FrameBook.Frames[i].ms) : double.NaN;
            longest[way] = Math.Max(longest[way], Enumerable.Range(begun, Mathf.Max(0, from - begun)).Where(i => i < FrameBook.Frames.Count && !FrameBook.Frames[i].cleaned).Select(i => (double)FrameBook.Frames[i].ms).DefaultIfEmpty(0.0).Max());
        }
        double[] Stages(List<int> of)
        {
            double[] sum = new double[stages];
            for (int k = 0; k < stages; k++)
            {
                sum[k] = of.Count == 0 ? 0.0 : of.Average(i => FrameBook.StageAt(i, k));
            }
            return sum;
        }

        double[] plain = Stages(frames[0]);
        for (int way = 0; way < ways.Count; way++)
        {
            if (frames[way].Count == 0)
            {
                Info($"cost: {what}: {ways[way].name}", "no frames");
                continue;
            }
            double ms = frames[way].Average(i => FrameBook.Frames[i].ms), steps = Math.Max(1, frames[way].Sum(i => FrameBook.Frames[i].steps));
            double[] mine = way == 0 ? plain : Stages(frames[way]);
            int self = way;
            List<double> against = Enumerable.Range(0, rounds).Select(r => means[self, r] - means[0, r]).Where(d => !double.IsNaN(d)).ToList();
            string step = $"a step's physics {frames[way].Sum(i => FrameBook.StageOf(i, "FixedUpdate.PhysicsFixedUpdate")) / steps:0.00}, scripts {frames[way].Sum(i => FrameBook.StageOf(i, "FixedUpdate.ScriptRunBehaviourFixedUpdate")) / steps:0.00}{Counted(way)}";
            Info($"cost: {what}: {ways[way].name}", way == 0
                ? $"{ms:0.00} ms a frame, {1000.0 / ms:0.0} FPS ({frames[way].Count} frames); {step}; {string.Join(", ", Enumerable.Range(0, stages).OrderByDescending(k => mine[k]).Take(14).Select(k => $"{LoopClock.Names[k]} {mine[k]:0.00}"))}"
                : $"{MiddleOf(against, 0.5):+0.00;-0.00} ms a frame (half of the rounds {MiddleOf(against, 0.25):+0.00;-0.00} to {MiddleOf(against, 0.75):+0.00;-0.00}); {ms:0.00} ms, {1000.0 / ms:0.0} FPS; {step}; as it began at most {longest[way]:0} ms; "
                    + string.Join(", ", Enumerable.Range(0, stages).OrderByDescending(k => Math.Abs(mine[k] - plain[k])).Where((k, i) => Math.Abs(mine[k] - plain[k]) >= (i < 6 ? 0.015 : 0.04)).Select(k => $"{LoopClock.Names[k]} {mine[k] - plain[k]:+0.00;-0.00}")));
        }
    }

    private static string Kinds<T>(IEnumerable<T> things, Func<T, string> kind, Func<List<T>, string> more, int most) where T : class =>
        string.Join("; ", things.GroupBy(kind).OrderByDescending(g => g.Count()).Take(most).Select(g => $"{g.Count()}x {g.Key}{more(g.ToList())}"));

    /// <summary>What there is round here that the engine works on in every frame.</summary>
    private void WhatIsThere(string where)
    {
        Vector3 eye = MainCamera.instance != null ? MainCamera.instance.transform.position : Local.Center;
        float Near(IEnumerable<Component> of) => of.Select(c => Vector3.Distance(c.transform.position, eye)).DefaultIfEmpty(-1f).Min();
        Animator[] animators = FindObjectsByType<Animator>(FindObjectsSortMode.None).Where(a => a.isActiveAndEnabled && a.runtimeAnimatorController != null).ToArray();
        bool Shown(Animator a) => a.GetComponentsInChildren<Renderer>().Any(r => r.isVisible);
        Info($"cost in {where}: animators at work", $"{animators.Length}, {animators.Count(Shown)} with something of theirs to be seen: "
            + Kinds(animators, a => $"{MoveWatch.Owner(a.transform)} ({a.cullingMode}, {a.updateMode})", g => $", {g.Count(Shown)} seen, the nearest {Near(g):0} m", 16));
        Rigidbody[] bodies = FindObjectsByType<Rigidbody>(FindObjectsSortMode.None);
        Info($"cost in {where}: bodies", $"{bodies.Length}, {bodies.Count(b => b.isKinematic)} of them moved by scripts only; awake: "
            + Kinds(bodies.Where(b => !b.isKinematic && !b.IsSleeping()), b => MoveWatch.Owner(b.transform), g => $" ({Near(g):0} m)", 12));
        ParticleSystem[] clouds = FindObjectsByType<ParticleSystem>(FindObjectsSortMode.None).Where(p => p.isPlaying).ToArray();
        Info($"cost in {where}: particle systems", $"{clouds.Length} at work with {clouds.Sum(p => p.particleCount)} particles: "
            + Kinds(clouds.OrderByDescending(p => p.particleCount), p => $"'{p.name}' of {MoveWatch.Owner(p.transform)}", g => $" ({g.Sum(p => p.particleCount)} particles{(g[0].collision.enabled ? $", meeting the ground ({g[0].collision.type}, {g[0].collision.quality})" : "")}, {Near(g):0} m)", 14));
        SkinnedMeshRenderer[] skins = FindObjectsByType<SkinnedMeshRenderer>(FindObjectsSortMode.None).Where(s => s.enabled).ToArray();
        Info($"cost in {where}: bending skins", $"{skins.Length}, {skins.Count(s => s.isVisible)} seen: " + Kinds(skins, s => MoveWatch.Owner(s.transform), g => $", {g.Count(s => s.isVisible)} seen{(g.Any(s => s.updateWhenOffscreen) ? ", also worked out unseen" : "")}", 12));
        AudioSource[] sounds = FindObjectsByType<AudioSource>(FindObjectsSortMode.None).Where(s => s.isPlaying).ToArray();
        Info($"cost in {where}: sounds playing", $"{sounds.Length}: " + Kinds(sounds, s => $"{(s.clip != null ? s.clip.name : "none")}", g => $" ({Near(g):0} m)", 14));
        Renderer[] all = FindObjectsByType<Renderer>(FindObjectsSortMode.None);
        Info($"cost in {where}: renderers", $"{all.Length} on, {all.Count(r => r.isVisible)} seen; lights {FindObjectsByType<Light>(FindObjectsSortMode.None).Count(l => l.enabled)}; {Mobs().Count()} creatures of the mod's");
    }

    /// <summary>
    /// Every sound that holds the game up as it is first heard (it is unpacked in that frame): how long it is, whether it is ready by
    /// now, and what plays it. The whole list goes into a file; the longest that are not ready are told.
    /// </summary>
    private void SoundTable(string when)
    {
        Dictionary<AudioClip, HashSet<string>> players = new Dictionary<AudioClip, HashSet<string>>();
        void Plays(AudioClip clip, string who)
        {
            if (clip == null)
            {
                return;
            }
            if (!players.TryGetValue(clip, out HashSet<string> known))
            {
                players[clip] = known = new HashSet<string>();
            }
            known.Add(who);
        }

        foreach (SFX_Instance effect in Resources.FindObjectsOfTypeAll<SFX_Instance>())
        {
            foreach (AudioClip clip in effect.clips ?? new AudioClip[0])
            {
                Plays(clip, effect.name + (effect.settings != null ? $" (heard from {effect.settings.range:0} m)" : ""));
            }
        }
        foreach (AudioSource source in Resources.FindObjectsOfTypeAll<AudioSource>())
        {
            Plays(source.clip, "source on " + MoveWatch.Owner(source.transform));
        }
        List<AudioClip> clips = Resources.FindObjectsOfTypeAll<AudioClip>().Where(c => c.loadType == AudioClipLoadType.DecompressOnLoad && !c.loadInBackground && c.length >= 0.4f).OrderByDescending(c => c.length).ToList();
        float Size(AudioClip c) => c.samples * (float)c.channels * 2f / 1048576f;
        string Who(AudioClip c) => players.TryGetValue(c, out HashSet<string> who) ? string.Join(", ", who.Take(6)) : "nothing there now";
        File.WriteAllLines(Path.Combine(Paths.BepInExRootPath, "UltimateAscent.SmokeTest.sounds.tsv"), new[] { "sound\tseconds\tMB\tstate\tplayed by" }
            .Concat(clips.Select(c => $"{c.name}\t{c.length:0.0}\t{Size(c):0.0}\t{c.loadState}\t{Who(c)}")));
        List<AudioClip> not = clips.Where(c => c.loadState != AudioDataLoadState.Loaded).ToList();
        Info($"cost: sounds that hold the game up as they are first heard, {when}", $"{clips.Count} known, {clips.Sum(c => c.length):0} s, {clips.Sum(Size):0} MB; not ready {not.Count}, {not.Sum(c => c.length):0} s, {not.Sum(Size):0} MB; the longest of these: "
            + string.Join("; ", not.Take(40).Select(c => $"{c.name} {c.length:0.0} s ({Who(c)})")));
    }

    /// <summary>The dearest spots of the recorded flights over maps 142 and 143, and which way the flight went there.</summary>
    private static readonly Dictionary<Place, (Vector3 at, Vector3 along)[]> DearSpots = new Dictionary<Place, (Vector3, Vector3)[]>
    {
        [Place.Roots] = new[] { (new Vector3(-11f, 263f, 196f), new Vector3(2f, 0f, 5f)), (new Vector3(0f, 334f, 296f), new Vector3(2f, 2f, 2f)) },
        [Place.Mesa] = new[] { (new Vector3(-82f, 488f, 926f), new Vector3(-3f, -1f, 4f)), (new Vector3(-22f, 525f, 609f), new Vector3(-2f, -1f, 3f)) },
        [Place.Gloom] = new[] { (new Vector3(-126f, 782f, 1555f), new Vector3(0f, 0f, 6f)) },
        [Place.Tropics] = new[] { (new Vector3(0f, 228f, 213f), new Vector3(3f, 1f, 4f)), (new Vector3(106f, 337f, 361f), new Vector3(-4f, 1f, 2f)) },
        [Place.Alpine] = new[] { (new Vector3(15f, 517f, 835f), new Vector3(1f, 1f, 6f)), (new Vector3(3f, 767f, 1109f), new Vector3(-4f, 1f, 2f)) },
        [Place.Caldera] = new[] { (new Vector3(18f, 861f, 1238f), new Vector3(2f, -1f, 4f)) },
    };

    private static IEnumerator Nothing()
    {
        yield break;
    }

    /// <summary>The first three parts of the mountain, or those asked for ("part0", the beach, to "part5", the summit, and "part6", the Nadir).</summary>
    private int[] PartsAsked()
    {
        int[] asked = Enumerable.Range(0, 7).Where(p => AskedFor("part" + p)).ToArray();
        return asked.Length > 0 ? asked : new[] { 1, 2, 3 };
    }

    private FixedEye costEye;

    /// <summary>What the storms stick into the scout is taken out again, or it would go down of it after a few of them.</summary>
    private IEnumerator NoNeedlesLeft()
    {
        while (true)
        {
            yield return new WaitForSeconds(0.5f);
            if (Local != null && Local.refs.afflictions.physicalThorns.Any(t => t != null && t.stuckIn))
            {
                Local.refs.afflictions.RemoveAllThorns();
            }
        }
    }

    /// <summary>The scout hangs in the air at a spot, the camera with it, looking one way.</summary>
    private IEnumerator HangAt(Vector3 at, Vector3 along)
    {
        LandFlight();
        Local.photonView.RPC("WarpPlayerRPC", RpcTarget.All, at, false);
        yield return new WaitForSeconds(1.5f);
        wings = Local.gameObject.AddComponent<Wings>();
        wings.Scout = Local;
        wings.Take(new List<Vector3> { at }, 5f);
        costEye.At = at + Vector3.up * 0.6f;
        costEye.To = costEye.At + along.normalized * 10f;
        costEye.enabled = true;
        yield return new WaitForSeconds(2.5f);
    }

    /// <summary>One of ascent 25's storms blowing for so long, or calm, from now on.</summary>
    private static void Blow(string which, bool blows, float seconds)
    {
        object channel = AccessTools.Field(typeof(WeatherPhases), which).GetValue(null);
        FieldInfo state = AccessTools.Field(channel.GetType(), "state");
        object phase = Activator.CreateInstance(state.FieldType, true);
        foreach ((string name, object value) in new (string, object)[] { ("run", Net.RunKey), ("clock", Net.Clock), ("duration", seconds), ("active", blows), ("direction", 1) })
        {
            AccessTools.Field(state.FieldType, name).SetValue(phase, value);
        }
        state.SetValue(channel, phase);
    }

    private static void AllCalm()
    {
        foreach (string storm in new[] { "wind", "snow", "rain" })
        {
            Blow(storm, false, 100000f);
        }
    }

    /// <summary>The Alps' snowfall as it was: each flake asks what it meets for as long as it falls.</summary>
    private static ParticleSystem OldSnowfall()
    {
        ParticleSystem snow = KilnAsh.Particles(A23_HotSun.SmokeTemplate(), "SmokeTest old Alpine Snow", new Vector3(30f, 6f, 30f), 3200, 12f, 16f, 0.04f, 0.08f, 0f, 0f, new Color(0.9f, 0.93f, 0.97f, 0.9f), Color.white, 0f);
        ParticleSystemRenderer look = snow.GetComponent<ParticleSystemRenderer>();
        Material white = new Material(look.sharedMaterial);
        white.SetColor("_Color", new Color(0.84f, 0.88f, 0.93f, 1f));
        white.SetColor("_Color2", new Color(0.94f, 0.96f, 0.98f, 0f));
        white.SetColor("_Color3", new Color(1f, 1f, 1f, 0f));
        white.SetFloat("_ShadowStr", 0.2f);
        look.sharedMaterial = white;
        ParticleSystem.VelocityOverLifetimeModule fall = snow.velocityOverLifetime;
        fall.enabled = true;
        fall.space = ParticleSystemSimulationSpace.World;
        fall.x = new ParticleSystem.MinMaxCurve(-0.15f, 0.15f);
        fall.y = new ParticleSystem.MinMaxCurve(-1f, -0.7f);
        fall.z = new ParticleSystem.MinMaxCurve(-0.15f, 0.15f);
        ParticleSystem.NoiseModule sway = snow.noise;
        sway.enabled = true;
        sway.strength = 0.35f;
        sway.frequency = 0.4f;
        sway.scrollSpeed = 0.3f;
        sway.damping = true;
        ParticleSystem.SizeOverLifetimeModule size = snow.sizeOverLifetime;
        size.enabled = false;
        ParticleSystem.LimitVelocityOverLifetimeModule limit = snow.limitVelocityOverLifetime;
        limit.enabled = false;
        ParticleSystem.ForceOverLifetimeModule force = snow.forceOverLifetime;
        force.enabled = false;
        ParticleSystem.InheritVelocityModule inherit = snow.inheritVelocity;
        inherit.enabled = false;
        ParticleSystem.CollisionModule ground = snow.collision;
        ground.enabled = true;
        ground.type = ParticleSystemCollisionType.World;
        ground.mode = ParticleSystemCollisionMode.Collision3D;
        ground.collidesWith = HelperFunctions.terrainMapMask;
        ground.quality = ParticleSystemCollisionQuality.Medium;
        ground.lifetimeLoss = 1f;
        ground.sendCollisionMessages = false;
        ParticleSystem.EmissionModule emission = snow.emission;
        emission.rateOverTimeMultiplier = AlpineSnowfall.Rate;
        return snow;
    }

    /// <summary>The ways to look at the things that may cost much, wherever the scout is.</summary>
    private List<(string name, Action begin, Action end)> UsualWays()
    {
        List<Behaviour> mobs = Mobs().Where(m => m != null).SelectMany(m => m.GetComponentsInChildren<Behaviour>()).Where(b => b.enabled && !(b is PhotonView)).ToList();
        List<Renderer> skins = Mobs().Where(m => m != null).SelectMany(m => m.GetComponentsInChildren<Renderer>()).Where(r => r.enabled).ToList();
        List<ParticleSystem> clouds = FindObjectsByType<ParticleSystem>(FindObjectsSortMode.None).Where(p => p.isPlaying).ToList();
        List<Renderer> drawn = clouds.Select(p => p.GetComponent<Renderer>()).Where(r => r != null && r.enabled).ToList();
        void Each<T>(List<T> of, Action<T> act) where T : Object
        {
            foreach (T one in of.Where(o => o != null))
            {
                act(one);
            }
        }

        List<(string, Action, Action)> ways = new List<(string, Action, Action)>
        {
            ("as it is", null, null),
            ("the waiting Scoutmaster's body as in the game", () => ZombieBodies.MasterOff = true, () => ZombieBodies.MasterOff = false),
            ($"far-off animations as in the game ({FarAnimations.Known}, of them {FarAnimations.Over} over and {FarAnimations.InTurns} in turns)", () => FarAnimations.Off = A17_Looker.EveryFrame = true, () => FarAnimations.Off = A17_Looker.EveryFrame = false),
            ($"no particles ({clouds.Count} systems)", () => { Each(clouds, p => p.Pause(false)); Each(drawn, r => r.enabled = false); }, () => { Each(clouds, p => p.Play(false)); Each(drawn, r => r.enabled = true); }),
            ("without the mod's rules for every frame", () => RulesRest.On = true, () => RulesRest.On = false),
            ("without any of 1.7.1's savings", () => Savings(false), () => Savings(true)),
        };
        if (mobs.Count > 0)
        {
            ways.Add(("snakes and goats worked out in every frame", () => Snake.EveryFrame = Goat.EveryFrame = true, () => Snake.EveryFrame = Goat.EveryFrame = false));
            ways.Add(($"without the mod's {Mobs().Count()} creatures", () => { Each(mobs, b => b.enabled = false); Each(skins, r => r.enabled = false); }, () => { Each(mobs, b => b.enabled = true); Each(skins, r => r.enabled = true); }));
        }
        return ways;
    }

    /// <summary>All that 1.7.1 saves, on or as it was in 1.7.0. (Not AlpineSnowfall.Off: that is no snow at all, not the old one. Nor the tree's empty places, which are gone for good.)</summary>
    private static void Savings(bool on)
    {
        SnowPoints(!on);
        ZombieBodies.Off = ZombieBodies.MasterOff = FarAnimations.Off = A17_Looker.EveryFrame = Snake.EveryFrame = Goat.EveryFrame = SmallSavings.EffectsOff = SmallSavings.ContactsOff = SmallSavings.PlantsOff
            = SmallSavings.ThreadsOff = SmallSavings.TurnsOff = SmallSavings.NamesOff = SmallSavings.FaceOff = ZombieFrames.WallsOff = AtRest.Off = SmallSavings.MouseOff = LeanPicture.Off = ManyAtOnce.Off = ManyAtOnce.ListOff = OwnTrees.Off = SameAsBefore.LightOff = FewLists.Off = GameFixes.LookAtWalls
            = StormSavings.Off = SnowstormShelter.EveryStep = DenseFog.InTheList = WindDebris.EveryFrame = BarSavings.Off = ManyAtOnce.SearchOff = SilentLoops.Off = LeanPoints.Off = FarGeysers.Off = !on;
    }

    /// <summary>What the Alps' snowfall is drawn by, if it is there.</summary>
    private static ParticleSystemRenderer SnowLook()
    {
        GameObject snow = GameObject.Find("UltimateAscent Alpine Snow");
        return snow != null ? snow.GetComponent<ParticleSystemRenderer>() : null;
    }

    /// <summary>The snowfall with everything told of each corner of a flake that the smoke has, as in 1.7.0, or as it is.</summary>
    private static void SnowPoints(bool everything)
    {
        ParticleSystemRenderer snow = SnowLook();
        if (snow == null)
        {
            return;
        }
        List<ParticleSystemVertexStream> told = new List<ParticleSystemVertexStream>
        {
            ParticleSystemVertexStream.Position, ParticleSystemVertexStream.Normal, ParticleSystemVertexStream.Color, ParticleSystemVertexStream.UV,
        };
        if (everything)
        {
            told.Add(ParticleSystemVertexStream.Center);
            told.Add(ParticleSystemVertexStream.Rotation);
        }
        snow.SetActiveVertexStreams(told);
    }

    /// <summary>"wholegain": the newest savings each as in the game, all of 1.7.1's as in 1.7.0, and the option off altogether.</summary>
    private static List<(string, Action, Action)> WholeWays() => new List<(string, Action, Action)>
    {
        ("as it is", null, null),
        ("every step of the picture in a pass of its own, as in the game", () => FewLists.Off = true, () => FewLists.Off = false),
        ($"what moves in the mountain's tree, as in the game ({OwnTrees.Pegs.Count} things)", () => OwnTrees.Off = true, () => OwnTrees.Off = false),
        ("the scout's own face kept up to date, as in the game", () => SmallSavings.FaceOff = true, () => SmallSavings.FaceOff = false),
        ("snakes and goats worked out and posed in every frame", () => Snake.EveryFrame = Goat.EveryFrame = true, () => Snake.EveryFrame = Goat.EveryFrame = false),
        ("everything looked at in every frame, the settings' names put together, as in the game", () => SmallSavings.TurnsOff = SmallSavings.NamesOff = true, () => SmallSavings.TurnsOff = SmallSavings.NamesOff = false),
        ("far-off animations as in the game", () => FarAnimations.Off = true, () => FarAnimations.Off = false),
        ($"the sounds nobody hears going on, as in the game ({SilentLoops.All.Count(l => l.stopped)} of {SilentLoops.All.Count()})", () => SilentLoops.Off = true, () => SilentLoops.Off = false),
        ("the storms' work in calm weather as in the game", () => StormsAsBefore(true), () => StormsAsBefore(false)),
        ($"the Alps' snowfall with everything told of each point, as in 1.7.0 ({(SnowLook() != null ? "it snows" : "none here")})", () => SnowPoints(true), () => SnowPoints(false)),
        ("without any of 1.7.1's savings", () => Savings(false), () => Savings(true)),
        ("with Smoother Game off", () => UltimateAscent.Plugin.SmootherGame.Value = false, () => UltimateAscent.Plugin.SmootherGame.Value = true),
    };

    /// <summary>(What is to fall asleep takes a second to.)</summary>
    private static List<(string, Action, Action)> RestWays() => new List<(string, Action, Action)>
    {
        ("as it is", null, null),
        ($"what lies about running, as in the game ({AtRest.Lying} items, {AtRest.Unlit} sticks, {AtRest.Asleep} worms and frogs)", () => AtRest.Off = true, () => AtRest.Off = false),
    };

    /// <summary>
    /// "-Only placecost" (maps 142 and 143): at the dearest spots of the Roots, the Mesa and the Gloom, or of the Tropics, the Alps and
    /// the Caldera: what there is, and what the likeliest of it costs, by turns. With "weathercost" also each weather in its own place.
    /// </summary>
    private IEnumerator PlaceCost()
    {
        MapHandler map = Singleton<MapHandler>.Instance;
        SoundTable("at the start of the climb");
        FirstHeard.Begin();
        yield return BeginBook();
        HeldWeather.Hold(true);
        costEye = gameObject.AddComponent<FixedEye>();
        costEye.enabled = false;
        Coroutine care = StartCoroutine(NoNeedlesLeft());
        try
        {
            foreach (int part in PartsAsked())
            {
                if (map.currentSegment != part)
                {
                    MapHandler.JumpToSegment((Segment)part);
                }
                yield return new WaitForSeconds(9f);
                for (float until = Time.time + 40f; Time.time < until && Piecemeal.Busy;)
                {
                    yield return new WaitForSeconds(0.25f);
                }
                Place place = Map.CurrentPlace;
                if (!DearSpots.TryGetValue(place, out (Vector3 at, Vector3 along)[] spots))
                {
                    Info($"cost: no spots known in {place}");
                    continue;
                }
                for (int spot = 0; spot < spots.Length; spot++)
                {
                    string where = $"{place} {spot + 1}";
                    yield return HangAt(spots[spot].at, spots[spot].along);
                    Screenshot($"cost-{place}-{spot + 1}");
                    if (AskedFor("placecost"))
                    {
                        WhatIsThere(where);
                        yield return null;
                        if (AskedFor("placemoves"))
                        {
                            yield return MoveWatch.Watch(where, 3f, Info);
                        }
                        yield return InTurns(where, UsualWays(), 10, 0.25f, 0.6f);
                        if (place == Place.Alpine && spot == 0)
                        {
                            yield return SnowfallCost(where);
                        }
                    }
                    if (AskedFor("weathercost") && spot == 0)
                    {
                        yield return WithAndWithout(where, spots[spot].at, spots[spot].along);
                        if (AskedFor("wholegain"))
                        {
                            RealCalm(true);
                            yield return new WaitForSeconds(2f);
                            CloudBytes(where);
                            yield return InTurns($"{where}, the savings", WholeWays(), 8, 0.6f, 0.6f);
                            RealCalm(false);
                        }
                        yield return WeatherCost(place, where, spots[spot].at, spots[spot].along);
                        if (AskedFor("ribbons"))
                        {
                            yield return RibbonsLook(where);
                        }
                    }
                }
            }
            if (AskedFor("weathercost") && Map.CurrentPlace == Place.Caldera)
            {
                yield return AshCost();
            }
        }
        finally
        {
            StopCoroutine(care);
            costEye.enabled = false;
            Destroy(costEye);
            HeldWeather.Hold(false);
            HeldWeather.NoTornadoes = false;
            GloomUpperFog.ForTests = null;
            LandFlight();
            EndBook("cost.");
            Info("cost: sounds first unpacked as they were heard", FirstHeard.Told(60));
            FirstHeard.End();
        }
    }

    /// <summary>The Alps' snowfall as it is, as it was, and none; and both in pictures.</summary>
    private IEnumerator SnowfallCost(string where)
    {
        ParticleSystem old = OldSnowfall();
        Transform view = MainCamera.instance.transform;
        void Old(bool on)
        {
            AlpineSnowfall.Off = on;
            old.transform.position = view.position + Vector3.up * 6f;
            if (on)
            {
                old.Play();
            }
            else
            {
                old.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
            }
        }

        // (Each needs a quarter of a minute until as many flakes are in the air as will be.)
        yield return InTurns($"{where}, the snowfall", new List<(string, Action, Action)>
        {
            ("none", () => AlpineSnowfall.Off = true, () => AlpineSnowfall.Off = false),
            ("as it is", null, () => Info($"cost: {where}: flakes in the air, as it is", $"{AlpineSnowfall.Flakes}")),
            ("as it was", () => Old(true), () => { Info($"cost: {where}: flakes in the air, as it was", $"{old.particleCount}"); Old(false); }),
        }, 3, 14f, 5f);
        yield return new WaitForSeconds(14f);
        Screenshot($"snow-{where.Replace(' ', '-')}-is");
        yield return new WaitForSeconds(1f);
        Old(true);
        yield return new WaitForSeconds(16f);
        Screenshot($"snow-{where.Replace(' ', '-')}-was");
        yield return new WaitForSeconds(1f);
        Old(false);
        Destroy(old.gameObject);
    }

    /// <summary>The weathers that belong here, one after another: on and off by turns.</summary>
    private IEnumerator WeatherCost(Place place, string where, Vector3 at, Vector3 along)
    {
        AllCalm();
        HeldWeather.Hold(false);
        HeldWeather.NoTornadoes = StrayEruptions.Held = true;
        GloomUpperFog.ElsewhereForTests = false;
        ExtraTornadoes.untilNext = 100000f;
        yield return new WaitForSeconds(6f);
        (string, Action, Action) none = ("calm", null, null);
        // (A gust as long as the game's own, with all its debris; what it leaves lying is gone in the calm after it.)
        (string, Action, Action) Storm(string what, string which) => (what, () => Blow(which, true, NextGust()), () => { Screenshot($"weather-{which}-{place}"); CloudBytes($"{where}, {what}"); Blow(which, false, 100000f); });
        switch (place)
        {
            case Place.Tropics:
                yield return InTurns($"{where}, rain", new List<(string, Action, Action)> { none, Storm("rain", "rain") }, 4, 4f, 5f);
                yield return RibbonsInAGust(where, Storm("wind and its debris", "wind"));
                break;
            case Place.Roots when AskedFor("windparts"):
                yield return WindParts(where);
                break;
            case Place.Roots:
                yield return InTurns($"{where}, wind", new List<(string, Action, Action)> { none, Storm("wind and its debris", "wind") }, 4, 4f, 5.5f);
                void Noon() => DayNightManager.instance.timeOfDay = 12f;
                yield return InTurns($"{where}, ascent 25's sandstorm", new List<(string, Action, Action)>
                {
                    ("calm", Noon, null),
                    ("the sandstorm", () => { Noon(); Blow("snow", true, NextGust()); }, () => { Screenshot("weather-sand"); Blow("snow", false, 100000f); }),
                    ("the snowstorm it was by day", () => { Noon(); SnowByDay(true); Blow("snow", true, NextGust()); }, () => { Screenshot("weather-sand-as-snow"); Blow("snow", false, 100000f); SnowByDay(false); }),
                }, 4, 4f, 5f);
                yield return InTurns($"{where}, ascent 25's fog", new List<(string, Action, Action)>
                {
                    ("no fog", null, null),
                    ("ascent 25's fog", () => GloomUpperFog.ElsewhereForTests = true, () => { Screenshot("weather-stray-fog"); GloomUpperFog.ElsewhereForTests = false; }),
                }, 4, 5f, 5f);
                // (Six at once, as many as there can be, all in view and at their height.)
                yield return InTurns($"{where}, ascent 25's eruptions", new List<(string, Action, Action)>
                {
                    none,
                    ("six eruptions at their height", () =>
                    {
                        for (int i = 0; i < StrayEruptions.Most; i++)
                        {
                            Vector3 spot = at + Quaternion.Euler(0f, (i - 2.5f) * 10f, 0f) * Vector3.ProjectOnPlane(along, Vector3.up).normalized * (35f + 15f * i);
                            Net.SendAll("stray eruption", Physics.Raycast(spot + Vector3.up * 60f, Vector3.down, out RaycastHit ground, 200f, HelperFunctions.terrainMapMask, QueryTriggerInteraction.Ignore) ? ground.point : spot);
                        }
                    }, () =>
                    {
                        Screenshot("weather-stray-eruptions");
                        foreach (GameObject burning in EruptionsNow())
                        {
                            Destroy(burning);
                        }
                    }),
                }, 3, 21f, 5f);
                break;
            case Place.Alpine:
                ParticleSystemRenderer flakes = SnowLook();
                void Flakes(bool shown)
                {
                    if (flakes != null)
                    {
                        flakes.forceRenderingOff = !shown;
                    }
                }
                (string name, Action begin, Action end) storm = Storm("snowstorm", "snow");
                yield return InTurns($"{where}, snowstorm", new List<(string, Action, Action)>
                {
                    ("calm", () => Flakes(true), null),
                    (storm.name, () => { Flakes(true); storm.begin(); }, storm.end),
                    ("snowstorm, and the mod's light snowfall not drawn meanwhile", () => { Flakes(false); storm.begin(); }, () => { Screenshot("weather-snow-alone"); Blow("snow", false, 100000f); }),
                }, 4, 4f, 5f);
                Flakes(true);
                void AllBlow()
                {
                    Blow("rain", true, 11f);
                    Blow("wind", true, NextGust());
                    Blow("snow", true, 11f);
                }
                yield return InTurns($"{where}, all three storms", new List<(string, Action, Action)>
                {
                    none,
                    ("rain, wind and snow at once", AllBlow, () => { Screenshot("weather-all"); CloudBytes($"{where}, all three storms"); AllCalm(); }),
                    ("rain, wind and snow at once, the geysers as in the game", () => { FarGeysers.Off = true; AllBlow(); }, () => { AllCalm(); FarGeysers.Off = false; }),
                    ("rain, wind and snow at once as in 1.7.0", () => { SnowPoints(true); LeanPoints.Off = FarGeysers.Off = true; StormsAsBefore(true); BarAsBefore(true); WindDebris.EveryFrame = OwnTrees.Off = true; AllBlow(); }, () => { AllCalm(); SnowPoints(false); LeanPoints.Off = FarGeysers.Off = false; StormsAsBefore(false); BarAsBefore(false); WindDebris.EveryFrame = OwnTrees.Off = false; }),
                }, 4, 6f, 4.6f);
                break;
            case Place.Mesa:
                List<GameObject> spun = new List<GameObject>();
                void Spin(int count)
                {
                    for (int i = 0; i < count; i++)
                    {
                        Vector3 spot = at + Quaternion.Euler(0f, (i - (count - 1) * 0.5f) * 25f, 0f) * Vector3.ProjectOnPlane(along, Vector3.up).normalized * 45f;
                        spot = Physics.Raycast(spot + Vector3.up * 60f, Vector3.down, out RaycastHit ground, 200f, HelperFunctions.terrainMapMask, QueryTriggerInteraction.Ignore) ? ground.point : spot;
                        GameObject tornado = PhotonNetwork.Instantiate("Tornado", spot, Quaternion.identity, 0, new object[] { ExtraTornadoes.Marker });
                        PhotonView one = tornado.GetComponent<PhotonView>();
                        one.RPC("RPCA_InitTornado", RpcTarget.All, one.ViewID);
                        spun.Add(tornado);
                    }
                }
                void Gone()
                {
                    Screenshot($"weather-tornado-{spun.Count}");
                    foreach (GameObject tornado in spun.Where(t => t != null))
                    {
                        PhotonNetwork.Destroy(tornado);
                    }
                    spun.Clear();
                }
                yield return InTurns($"{where}, tornadoes", new List<(string, Action, Action)> { none, ("one tornado", () => Spin(1), Gone), ("two tornadoes", () => Spin(2), Gone) }, 4, 4f, 4f);
                break;
            case Place.Gloom when AskedFor("fogparts"):
                yield return FogParts(where);
                break;
            case Place.Gloom:
                yield return InTurns($"{where}, the upper fog", new List<(string, Action, Action)>
                {
                    ("no upper fog", () => GloomUpperFog.ForTests = false, null),
                    ("the upper fog", () => GloomUpperFog.ForTests = true, () => { Screenshot("weather-upper-fog"); GloomUpperFog.ForTests = false; }),
                }, 4, 5f, 5f);
                GloomUpperFog.ForTests = null;
                break;
            case Place.Caldera:
                yield return EruptionCost(where, at, along);
                break;
        }
        AllCalm();
        HeldWeather.Hold(true);
        if (AskedFor("newcosts") && (place == Place.Roots || place == Place.Tropics))
        {
            yield return NewCosts(where, at, along);
        }
    }

    /// <summary>"newcosts": what the Brightness Boost costs, and five zombies' bursts at once before the scout's eyes (the look alone: they push nobody).</summary>
    private IEnumerator NewCosts(string where, Vector3 at, Vector3 along)
    {
        int was = UltimateAscent.Plugin.BrightnessBoost.Value;
        yield return InTurns($"{where}, the Brightness Boost", new List<(string, Action, Action)>
        {
            ("at 0", () => UltimateAscent.Plugin.BrightnessBoost.Value = 0, null),
            ("at 50", () => UltimateAscent.Plugin.BrightnessBoost.Value = 50, () => UltimateAscent.Plugin.BrightnessBoost.Value = 0),
        }, 12, 0.3f, 1f);
        UltimateAscent.Plugin.BrightnessBoost.Value = was;
        yield return InTurns($"{where}, zombies' bursts", new List<(string, Action, Action)>
        {
            ("none", null, null),
            ("five zombies burst at once", () =>
            {
                for (int i = 0; i < 5; i++)
                {
                    Vector3 spot = at + Quaternion.Euler(0f, (i - 2f) * 14f, 0f) * Vector3.ProjectOnPlane(along, Vector3.up).normalized * (6f + 1.5f * i);
                    GameUtils.instance.RPC_SpawnResourceAtPosition("VFX_SporeExploExploEdibleSpawn_NoKnockback", spot);
                }
            }, null),
        }, 6, 0.05f, 2.5f);
    }

    private int gusts;

    /// <summary>How long the next gust blows (s): each a little longer than the last, as the debris tells a new gust by its length.</summary>
    private float NextGust() => 11f + 0.01f * ++gusts;

    /// <summary>What of a gust in the Roots takes how long: by turns, each a whole gust, and looked at from outside as it blows.</summary>
    private IEnumerator WindParts(string where)
    {
        (string, Action, Action) Gust(string what, Action begin, Action end) => (what, () => { begin?.Invoke(); Blow("wind", true, NextGust()); }, () =>
        {
            Info($"cost: {where}, {what}: in the air", $"{WindDebris.Needles} needles, {WindDebris.Others} others, {WindDebris.FarCount} far ones; so far dropped {WindDebris.Dropped}, no way out of something solid {WindDebris.StartsInside + WindDebris.StartsInSolid}");
            Blow("wind", false, 100000f);
            end?.Invoke();
        });
        void Before(bool on)
        {
            StormsAsBefore(on);
            BarAsBefore(on);
            StatueLights(on);
            WindDebris.EveryFrame = OwnTrees.Off = on;
        }
        HashSet<string> told = new HashSet<string>();
        void Awake(string when)
        {
            if (told.Add(when))
            {
                AwakeBodies($"{where}, {when}");
            }
        }
        yield return BarKeepsUp(where);
        yield return StatueLightLooksTheSame(where);
        yield return InTurns($"{where}, wind", new List<(string, Action, Action)>
        {
            ("calm", null, () => Awake("calm")),
            ("calm, the light over the statue as in the game", () => StatueLights(true), () => StatueLights(false)),
            Gust("a gust as it is", null, () => { Awake("a gust"); if (told.Add("cloud")) { Screenshot("weather-wind-now"); CloudBytes($"{where}, a gust as it is"); } }),
            Gust("a gust as in 1.7.0", () => Before(true), () => { if (told.Add("before")) { Screenshot("weather-wind-before"); } Before(false); }),
            Gust("a gust, the light over the statue as in the game", () => StatueLights(true), () => StatueLights(false)),
            Gust("a gust without any debris", () => WindDebris.OnlySent = WindDebris.NoFar = true, () => { Awake("a gust without debris"); WindDebris.OnlySent = WindDebris.NoFar = false; }),
        }, 6, 6f, 4.6f);
        Info($"cost: {where}: the bar", $"{BarSavings.Shown} steps shown, {BarSavings.Kept} not; {ManyAtOnce.SearchSpared} searches for its shapes spared");
        yield return Blown($"{where} wind", null);
        WindDebris.OnlySent = WindDebris.NoFar = true;
        yield return Blown($"{where} storm", null);
        WindDebris.OnlySent = WindDebris.NoFar = false;
        yield return HoldStill($"{where} calm");
    }

    /// <summary>Held still for a look from outside, one gust after another blowing.</summary>
    private IEnumerator Blown(string where, Action each)
    {
        IEnumerator Blowing()
        {
            while (true)
            {
                each?.Invoke();
                Blow("wind", true, NextGust());
                yield return new WaitForSeconds(10.9f);
            }
        }
        Coroutine blowing = StartCoroutine(Blowing());
        yield return new WaitForSeconds(6f);
        yield return HoldStill(where);
        StopCoroutine(blowing);
        Blow("wind", false, 100000f);
        yield return new WaitForSeconds(6f);
    }

    /// <summary>What of the Gloom's upper fog takes how long.</summary>
    private IEnumerator FogParts(string where)
    {
        Renderer[] all = null;
        void Hidden(string which, bool hidden)
        {
            all ??= FindObjectsByType<MeshRenderer>(FindObjectsInactive.Include, FindObjectsSortMode.None).Where(r => r.name.StartsWith("UltimateAscent Upper Fog")).ToArray();
            foreach (Renderer r in all.Where(r => r != null && r.name.Contains(which)))
            {
                r.forceRenderingOff = hidden;
            }
        }
        (string, Action, Action) Fog(string what, Action begin, Action end) => (what, () => { GloomUpperFog.ForTests = true; begin?.Invoke(); }, () => { end?.Invoke(); GloomUpperFog.ForTests = false; });
        GloomUpperFog.ForTests = true;
        yield return new WaitForSeconds(5f);
        yield return InTurns($"{where}, the upper fog", new List<(string, Action, Action)>
        {
            ("no upper fog", () => GloomUpperFog.ForTests = false, null),
            Fog("the upper fog", null, null),
            Fog("the upper fog as in 1.7.0", () => DenseFog.InTheList = true, () => DenseFog.InTheList = false),
            Fog("the upper fog without its soft layers", () => Hidden("Layer", true), () => Hidden("Layer", false)),
        }, 8, 4f, 2.5f);
        GloomUpperFog.ForTests = true;
        yield return new WaitForSeconds(5f);
        Vector3 eye = costEye.At, to = costEye.To;
        List<(string, Vector3, Vector3)> places = Enumerable.Range(0, 6).Select(i => ($"way {i}", eye, eye + Quaternion.Euler(-20f + 12f * i, 60f * i, 0f) * Vector3.forward * 10f)).ToList();
        // (Its swirls are blended a little differently, by single steps of brightness.)
        yield return SameFrom(where, places, game => DenseFog.InTheList = game, "the picture of the upper fog", 5, true, 8);
        costEye.At = eye;
        costEye.To = to;
        GloomUpperFog.ForTests = true;
        yield return new WaitForSeconds(5f);
        yield return HoldStill($"{where} upperfog");
        GloomUpperFog.ForTests = null;
    }

    /// <summary>Eruptions before the scout's eyes, one every 24 s: how each goes, and what the first does that the others do not.</summary>
    private IEnumerator EruptionCost(string where, Vector3 at, Vector3 along)
    {
        Vector3 ahead = Vector3.ProjectOnPlane(along, Vector3.up).normalized;
        List<Vector3> spots = new List<Vector3>();
        for (float far = 25f; far <= 70f && spots.Count < 3; far += 5f)
        {
            if (Physics.Raycast(at + ahead * far + Vector3.up * 40f, Vector3.down, out RaycastHit ground, 160f, HelperFunctions.terrainMapMask, QueryTriggerInteraction.Ignore) && (spots.Count == 0 || Vector3.Distance(spots[spots.Count - 1], ground.point) > 12f))
            {
                spots.Add(ground.point);
            }
        }
        FrameBook.Enter($"{where}, no eruption");
        yield return new WaitForSeconds(8f);
        for (int i = 0; i < 3 && spots.Count > 0; i++)
        {
            Vector3 spot = spots[i % spots.Count];
            FrameBook.Enter($"{where}, eruption {i + 1}");
            A17_Hazards.Erupt(spot);
            yield return new WaitForSeconds(21.5f);
            Screenshot($"weather-eruption-{i + 1}");
            yield return new WaitForSeconds(6.5f);
        }
        FrameBook.Leave();
    }

    /// <summary>The Kiln's ash: its clear part of the minute and its burning one, by turns.</summary>
    private IEnumerator AshCost()
    {
        MapHandler.JumpToSegment(Segment.TheKiln);
        yield return new WaitForSeconds(10f);
        LavaRising lava = LavaRising.ALL_LAVA.FirstOrDefault(l => l != null && l.risingFieldType == LavaRising.RisingFieldType.Lava && l.requiredSegment == Map.CurrentSegment);
        if (lava == null)
        {
            Info("cost: the Kiln's ash", "no lava found");
            yield break;
        }
        Vector3 at = Local.Center + Vector3.up * 6f;
        yield return HangAt(at, Vector3.forward);
        lava.started = true;
        yield return InTurns("Kiln, ash", new List<(string, Action, Action)>
        {
            ("no ash", () => lava.timeTraveled = 8f, null),
            ("the ash", () => lava.timeTraveled = KilnAsh.Period - KilnAsh.Seconds + 0.5f, () => Screenshot("weather-ash")),
        }, 4, 4f, 5f);
    }
}
