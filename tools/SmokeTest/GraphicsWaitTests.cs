using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading;
using HarmonyLib;
using UltimateAscent.Features;
using Unity.Collections;
using Unity.Jobs.LowLevel.Unsafe;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.RenderGraphModule;
using UnityEngine.Rendering.RenderGraphModule.NativeRenderPassCompiler;

namespace UltimateAscent.SmokeTest;

/// <summary>For the tests: the steps of the picture that are drawn in "render passes" of the graphics card's own (what <see cref="FewLists"/> leaves of them).</summary>
[HarmonyPatch]
internal static class PlainSteps
{
    /// <summary>Empty: the steps of the next picture that draw go in here, and what became of them.</summary>
    internal static List<string> Steps, Passes;

    private static MethodBase TargetMethod() => AccessTools.Method(typeof(RenderGraph), "EndRecordingAndExecute");

    [HarmonyPriority(Priority.Last)]
    private static void Prefix(RenderGraph __instance)
    {
        if (Steps == null || Steps.Count > 0)
        {
            return;
        }
        foreach (RenderGraphPass step in __instance.m_RenderPasses.Where(s => s.HasRenderAttachments() || s.type == RenderGraphPassType.Unsafe))
        {
            Steps.Add($"{step.name} ({step.type})");
        }
    }

    private static void Postfix(RenderGraph __instance)
    {
        if (Passes == null || Passes.Count > 0)
        {
            return;
        }
        CompilerContextData made = __instance.nativeCompiler?.contextData;
        if (made == null)
        {
            Passes.Add("none");
            return;
        }
        for (int i = 0; i < made.nativePassData.Length; i++)
        {
            NativePassData one = made.nativePassData[i];
            Passes.Add($"{string.Join("+", Enumerable.Range(one.firstGraphPass, one.lastGraphPass - one.firstGraphPass + 1).Select(p => made.passNames[p].name))} ({one.numNativeSubPasses}, {one.fragments.size} targets, {one.breakAudit.reason})");
        }
    }
}

/// <summary>
/// How the engine hands its work to the graphics card, from its own numbers (it only looks; UnityPlayer.dll of Unity 6000.3.15f1 with Direct3D 12): how many
/// lists of commands a picture is made in, and how long the graphics thread stands still because more than 50 of them are under way: then it has
/// the card finish them all before it goes on.
/// </summary>
internal static class ListClock
{
    private const int Device = 0x2224F58, Lists = 20152, Ring = 20276;

    internal sealed class Count
    {
        internal int Lists, Most, Turns;
        internal double Stood;
        internal volatile bool Done;
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr GetModuleHandleW(string name);

    internal static bool There(out string why)
    {
        if (SystemInfo.graphicsDeviceType != GraphicsDeviceType.Direct3D12 || Application.unityVersion != "6000.3.15f1")
        {
            why = $"{SystemInfo.graphicsDeviceType}, Unity {Application.unityVersion}";
            return false;
        }
        IntPtr device = Marshal.ReadIntPtr(GetModuleHandleW("UnityPlayer.dll"), Device);
        int lists = device == IntPtr.Zero ? -1 : Marshal.ReadInt32(device, Lists), ring = device == IntPtr.Zero ? -1 : Marshal.ReadInt32(device, Ring);
        why = $"{lists} lists, turn {ring}";
        return lists >= 0 && lists < 10000 && ring >= 0 && ring < 30;
    }

    internal static Count Begin(int ms)
    {
        Count count = new Count();
        IntPtr device = Marshal.ReadIntPtr(GetModuleHandleW("UnityPlayer.dll"), Device);
        new Thread(() =>
        {
            int last = Marshal.ReadInt32(device, Lists), ring = Marshal.ReadInt32(device, Ring);
            Stopwatch clock = Stopwatch.StartNew();
            long since = -1, stood = 0;
            while (clock.ElapsedMilliseconds < ms)
            {
                int now = Marshal.ReadInt32(device, Lists), turn = Marshal.ReadInt32(device, Ring);
                if (turn != ring)
                {
                    count.Turns += (turn - ring + 30) % 30;
                    ring = turn;
                    since = clock.ElapsedTicks;
                }
                if (now != last)
                {
                    if (now > last)
                    {
                        count.Lists += now - last;
                    }
                    else if (since >= 0)
                    {
                        stood += clock.ElapsedTicks - since;
                    }
                    since = -1;
                    count.Most = Math.Max(count.Most, now);
                    last = now;
                }
            }
            count.Stood = stood * 1000.0 / Stopwatch.Frequency;
            count.Done = true;
        }) { IsBackground = true }.Start();
        return count;
    }
}

internal sealed partial class Runner
{
    private static List<(string name, Action begin, Action end)> PlainWays() => new List<(string, Action, Action)>
    {
        ("as it is", null, null),
        ("every step in a pass of its own, as in the game", () => FewLists.Off = true, () => FewLists.Off = false),
    };

    private IEnumerator Lists(Action<string> into, int ms)
    {
        int from = Time.frameCount;
        ListClock.Count count = ListClock.Begin(ms);
        while (!count.Done)
        {
            yield return null;
        }
        float frames = Mathf.Max(1, Time.frameCount - from);
        into($"{count.Lists / frames:0.0} lists a frame, at most {count.Most} under way, {count.Turns / frames - 1f:0.00} stops a frame, {count.Stood / frames:0.00} ms a frame");
    }

    /// <summary>
    /// "graphicswait": how many lists of commands a picture is made in, by its steps, how long the graphics thread stands still for them, and what it is like
    /// with the steps drawn the plain way.
    /// </summary>
    private IEnumerator GraphicsWait(string where)
    {
        Info($"lists: {where}", $"{SystemInfo.graphicsDeviceType}, {SystemInfo.renderingThreadingMode}, {JobsUtility.JobWorkerCount} helpers, {QualitySettings.maxQueuedFrames} pictures ahead, vsync {QualitySettings.vSyncCount}, "
            + $"{Pipeline.msaaSampleCount} samples a dot, scale {Pipeline.renderScale}; {(ListClock.There(out string why) ? "can be looked at" : "can't be looked at")}: {why}");
        PlainSteps.Steps = new List<string>();
        PlainSteps.Passes = new List<string>();
        yield return FramesPass(3);
        Info($"lists: {where}: the steps that draw", $"{PlainSteps.Steps.Count}: {string.Join(" | ", PlainSteps.Steps)}; in {PlainSteps.Passes.Count} passes: {string.Join(" | ", PlainSteps.Passes)}");
        PlainSteps.Steps = PlainSteps.Passes = null;
        if (ListClock.There(out _))
        {
            foreach ((string name, Action begin, Action end) in PlainWays())
            {
                string told = null;
                begin?.Invoke();
                yield return FramesPass(20);
                yield return Lists(t => told = t, 600);
                end?.Invoke();
                Info($"lists: {where}: {name}", told);
            }
        }
        yield return InTurns($"{where}, the plain way", PlainWays(), 10, 0.4f, 0.6f);
        yield return AtFullSize(() => InTurns($"{where}, the plain way at full size", PlainWays(), 10, 0.4f, 0.6f));
    }

    private static Mesh flakeSquare;

    /// <summary>A square a metre wide that looks back along its way ahead, as the engine makes for a particle that faces the eye.</summary>
    private static Mesh FlakeSquare()
    {
        if (flakeSquare == null)
        {
            flakeSquare = new Mesh { name = "SmokeTest flake" };
            flakeSquare.SetVertices(new[] { new Vector3(-0.5f, -0.5f), new Vector3(0.5f, -0.5f), new Vector3(0.5f, 0.5f), new Vector3(-0.5f, 0.5f) });
            flakeSquare.SetNormals(new[] { Vector3.back, Vector3.back, Vector3.back, Vector3.back });
            flakeSquare.SetUVs(0, new[] { new Vector2(0f, 0f), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(0f, 1f) });
            flakeSquare.SetTriangles(new[] { 0, 3, 2, 0, 2, 1 }, 0);
            flakeSquare.RecalculateBounds();
        }
        return flakeSquare;
    }

    /// <summary>
    /// "cloudkinds": what the clouds of particles take by their kinds, and how much of the card's memory their points need; and ways of telling the engine of the mod's
    /// snowfall, in calm weather and in a snowstorm, with what each looks like (with "snowkinds" only that).
    /// </summary>
    private IEnumerator CloudsByKinds(string where)
    {
        CloudBytes(where);
        ParticleSystemRenderer[] all = FindObjectsByType<ParticleSystemRenderer>(FindObjectsSortMode.None).Where(r => r.enabled && !r.forceRenderingOff).ToArray();
        ParticleSystemRenderer[] ours = all.Where(r => r.name.StartsWith("UltimateAscent")).ToArray();
        ParticleSystemRenderer[] steam = all.Where(r => r.name == "Idle" && r.GetComponentsInParent<Transform>(true).Any(t => t.name.StartsWith("Geyser"))).ToArray();
        (string, Action, Action) Without(string what, ParticleSystemRenderer[] these)
        {
            void Hide(bool off)
            {
                foreach (ParticleSystemRenderer one in these)
                {
                    if (one != null)
                    {
                        one.forceRenderingOff = off;
                    }
                }
            }

            return ($"without {what} ({these.Length})", () => Hide(true), () => Hide(false));
        }

        ParticleSystemRenderer[] smoke = all.Where(r => r.name.StartsWith("VFX_Smoke")).ToArray();
        ParticleSystemRenderer[] lights = SmallSavings.Lights.Select(l => l.GetComponent<ParticleSystemRenderer>()).Where(r => r != null && all.Contains(r)).ToArray();
        ParticleSystemRenderer snow = ours.FirstOrDefault(r => r.name == "UltimateAscent Alpine Snow");
        List<(string, Action, Action)> ways = new List<(string, Action, Action)>
        {
            ("as it is", null, null),
            Without("the mod's own", ours),
            Without("the geysers' steam", steam),
            Without("smoke", smoke),
            Without("the light over the statues", lights),
            Without("all the others", all.Except(ours).Except(steam).ToArray()),
            Without("any", all),
        };
        List<ParticleSystemVertexStream> full = new List<ParticleSystemVertexStream>();
        List<ParticleSystemVertexStream> lean = new List<ParticleSystemVertexStream>
        {
            ParticleSystemVertexStream.Position, ParticleSystemVertexStream.Normal, ParticleSystemVertexStream.Color, ParticleSystemVertexStream.UV,
        };
        void Lean(bool on) => snow.SetActiveVertexStreams(on ? lean : full);
        // (Each flake a model of its own: a square that looks at the eye, as it is drawn otherwise.)
        void Models(bool on)
        {
            snow.mesh = on ? FlakeSquare() : null;
            snow.alignment = ParticleSystemRenderSpace.View;
            snow.enableGPUInstancing = false;
            snow.renderMode = on ? ParticleSystemRenderMode.Mesh : ParticleSystemRenderMode.Billboard;
        }
        List<(string, Action, Action)> flakes = new List<(string, Action, Action)> { ("as it is", null, null) };
        if (snow != null)
        {
            snow.GetActiveVertexStreams(full);
            flakes.Add(($"the mod's snowfall with {lean.Count} things told of each point instead of {full.Count}", () => Lean(true), () => Lean(false)));
            flakes.Add(("the mod's snowfall as models", () => Models(true), () => Models(false)));
            flakes.Add(("the mod's snowfall as models, with less told of each point", () => { Models(true); Lean(true); }, () => { Models(false); Lean(false); }));
            flakes.Add(Without("the mod's snowfall", new[] { snow }));
        }
        if (!AskedFor("snowkinds"))
        {
            yield return InTurns($"{where}, clouds", ways, 12, 0.4f, 0.7f);
        }
        if (snow != null && costEye != null)
        {
            yield return InTurns($"{where}, snowfall", flakes, 12, 0.4f, 0.7f);
            RealCalm(true);
            yield return new WaitForSeconds(3f);
            yield return InTurns($"{where}, calm weather", new List<(string, Action, Action)>
            {
                ("storms about, all calm", null, null),
                ("no storms about", () => HeldWeather.Hold(true), () => { HeldWeather.Hold(false); StrayEruptions.Held = true; GloomUpperFog.ElsewhereForTests = false; }),
            }, 12, 0.5f, 0.8f);
            Blow("snow", true, 100000f);
            yield return new WaitForSeconds(8f);
            CloudBytes($"{where}, in a snowstorm");
            yield return InTurns($"{where}, snowfall in a snowstorm", flakes, 12, 0.4f, 0.7f);
            RealCalm(false);
            yield return new WaitForSeconds(6f);
            Vector3 eye = costEye.At, to = costEye.To;
            List<(string, Vector3, Vector3)> places = Enumerable.Range(0, 8).Select(i => ($"way {i}", eye, eye + Quaternion.Euler(-30f + 10f * i, 45f * i, 0f) * Vector3.forward * 10f)).ToList();
            yield return SameFrom(where, places, game => Models(!game), "the picture of the snowfall as models", 5, true);
            Models(false);
            yield return SameFrom(where, places, game => Lean(!game), "the picture of the leaner snowfall", 5, true);
            Lean(false);
            costEye.At = eye;
            costEye.To = to;
        }
        if (AskedFor("leansmoke") && costEye != null)
        {
            yield return LeanSmoke(where, all);
        }
    }

    /// <summary>
    /// "leansmoke": smoke and steam with less told of each point, in several ways: which of them look as in the game (the way up, geysers from close by, a campfire's
    /// smoke), and what all of it takes then.
    /// </summary>
    private IEnumerator LeanSmoke(string where, ParticleSystemRenderer[] all)
    {
        List<ParticleSystemVertexStream> brings = new List<ParticleSystemVertexStream>();
        List<(ParticleSystemRenderer cloud, List<ParticleSystemVertexStream> had)> smoke = new List<(ParticleSystemRenderer, List<ParticleSystemVertexStream>)>();
        foreach (ParticleSystemRenderer cloud in all.Where(r => r.sharedMaterial != null && r.sharedMaterial.shader.name.StartsWith("SmokeParticle")))
        {
            cloud.GetActiveVertexStreams(brings);
            smoke.Add((cloud, brings.ToList()));
        }
        Info($"clouds: {where}: smoke and steam", string.Join("; ", smoke.GroupBy(s => $"{s.cloud.sharedMaterial.shader.name}, {string.Join("+", s.had)}, facing {s.cloud.renderMode}/{s.cloud.alignment}, lit {s.cloud.normalDirection:0.##}, sorted {s.cloud.sortMode}")
            .Select(g => $"{g.Count()}x {g.Key}")));
        ParticleSystemVertexStream[] first = { ParticleSystemVertexStream.Position, ParticleSystemVertexStream.Normal, ParticleSystemVertexStream.Color, ParticleSystemVertexStream.UV };
        (string name, ParticleSystemVertexStream[] streams)[] variants =
        {
            ("nothing more", first),
            ("its turn", first.Append(ParticleSystemVertexStream.Rotation).ToArray()),
            ("its age", first.Append(ParticleSystemVertexStream.AgePercent).ToArray()),
            ("its middle", first.Append(ParticleSystemVertexStream.Center).ToArray()),
        };
        void Tell(ParticleSystemVertexStream[] streams)
        {
            foreach ((ParticleSystemRenderer cloud, List<ParticleSystemVertexStream> had) in smoke)
            {
                if (cloud != null && had.Count > first.Length && had.Take(first.Length).SequenceEqual(first))
                {
                    cloud.SetActiveVertexStreams(streams != null ? streams.ToList() : had);
                }
            }
        }

        Vector3 eye = costEye.At, to = costEye.To;
        System.Random dice = new System.Random(77);
        List<(string, Vector3, Vector3)> places = new List<(string, Vector3, Vector3)> { ("the way up", eye, to) };
        foreach (IGrouping<string, ParticleSystemRenderer> kind in smoke.Select(s => s.cloud).Where(c => c.isVisible || Vector3.Distance(c.transform.position, eye) < 250f).GroupBy(c => c.name))
        {
            int had = 0;
            foreach (ParticleSystemRenderer cloud in kind.OrderBy(c => Vector3.Distance(c.transform.position, eye)))
            {
                if (had < 3 && PlaceToLookFrom(cloud.transform.position, dice, out Vector3 from))
                {
                    places.Add(($"'{cloud.name}'", from, cloud.transform.position + Vector3.up * 1.5f));
                    had++;
                }
            }
        }
        foreach ((string name, ParticleSystemVertexStream[] streams) in variants)
        {
            yield return SameFrom($"{where}, {name}", places, game => Tell(game ? null : streams), "the picture of smoke and steam with less told of each point", 5);
        }
        costEye.At = eye;
        costEye.To = to;
        yield return new WaitForSeconds(2f);
        List<(string, Action, Action)> ways = new List<(string, Action, Action)> { ("as it is", null, null) };
        ways.AddRange(variants.Select(v => ($"smoke and steam: of each point {v.name}", (Action)(() => Tell(v.streams)), (Action)(() => Tell(null)))));
        yield return InTurns($"{where}, lean smoke", ways, 12, 0.4f, 0.7f);
    }
}
