using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using HarmonyLib;
using UltimateAscent.Core;
using UnityEngine;
using UnityEngine.Rendering;
using Zorro.Core;
using Object = UnityEngine.Object;

namespace UltimateAscent.SmokeTest;

internal sealed partial class Runner
{
    /// <summary>Counts the physics steps.</summary>
    private sealed class StepCounter : MonoBehaviour
    {
        internal static int Steps;

        private void FixedUpdate() => Steps++;
    }

    private static readonly Dictionary<string, int> soundsHeard = new Dictionary<string, int>();

    private static void HeardSound(SFX_Instance SFX)
    {
        string name = SFX != null ? SFX.name : "-";
        soundsHeard[name] = soundsHeard.TryGetValue(name, out int times) ? times + 1 : 1;
    }

    /// <summary>
    /// "-Only restprobe" (any ascent, map and part): how fast the world can run while the scouts rest by a lit campfire, with the game's own physics steps, and what that
    /// does to it: whatever moved, fell out of the map or lost its place.
    /// </summary>
    private IEnumerator RestProbe()
    {
        int part = Mathf.Max(1, PartsAsked().First());
        MapHandler.JumpToSegment((Segment)part);
        yield return new WaitForSeconds(9f);
        Character local = Local;
        Campfire fire = Campfire.ALL_CAMPFIRES.Where(c => c != null && c.Lit).OrderBy(c => Vector3.Distance(c.transform.position, local.Center)).FirstOrDefault();
        if (fire == null)
        {
            Fail("there is a lit campfire", $"{Campfire.ALL_CAMPFIRES.Count} campfires, none lit (in the {Map.CurrentPlace})");
            yield break;
        }
        Info("rest: the campfires", string.Join(" | ", Campfire.ALL_CAMPFIRES.Select(c => $"{c.transform.parent?.name}/{c.name} {c.state}, all near within {c.moraleBoostRadius:0.#}, {Vector3.Distance(c.transform.position, local.Center):0.0} m off, burns {c.burnsFor:0} s, leads to {c.advanceToSegment}, forced {c.forceLit}")));
        Info("rest: what warms there", string.Join(" | ", fire.GetComponentsInChildren<StatusEmitter>(true).Select(e => $"{e.name}: {e.statusType} {e.amount:0.###} within {e.radius:0.#} + {e.outerFade:0.#}, active {e.isActiveAndEnabled}")));
        Info("rest: the game's pace", $"vsync {QualitySettings.vSyncCount}, at most {Application.targetFrameRate} frames a second, the screen {UnityEngine.Screen.currentResolution.refreshRateRatio.value:0} Hz, "
            + $"physics step {Time.fixedDeltaTime:0.0000} s, longest frame {Time.maximumDeltaTime:0.000} s, longest particle step {Time.maximumParticleDeltaTime:0.000} s");
        Protect(true);
        yield return WarpOnto(fire.transform.position + Vector3.ProjectOnPlane(local.Center - fire.transform.position, Vector3.up).normalized * 4f);
        yield return new WaitForSeconds(2f);
        gameObject.AddComponent<StepCounter>();
        Harmony patches = new Harmony("restprobe");
        System.Reflection.MethodInfo[] plays = AccessTools.GetDeclaredMethods(typeof(SFX_Player)).Where(m => m.Name == "PlaySFX").ToArray();
        foreach (System.Reflection.MethodInfo play in plays)
        {
            patches.Patch(play, prefix: new HarmonyMethod(typeof(Runner), nameof(HeardSound)));
        }
        Dictionary<string, int> said = new Dictionary<string, int>();
        void Said(string text, string stack, LogType type)
        {
            if (type != LogType.Log)
            {
                string line = type + ": " + text.Split('\n')[0];
                said[line] = said.TryGetValue(line, out int times) ? times + 1 : 1;
            }
        }
        Application.logMessageReceived += Said;
        float pace = Time.timeScale, longest = Time.maximumDeltaTime;
        int vsync = QualitySettings.vSyncCount, frames = Application.targetFrameRate;
        (string name, float step, float speed, bool still, int drawn, bool free)[] ways =
        {
            ("as usual", 0f, 1f, false, 1, false),
            ("20 times, 0.1 s a frame at most", 0.1f, 20f, false, 1, false),
            ("20 times, 0.33 s a frame at most", 0.333f, 20f, false, 1, false),
            ("20 times, 0.33 s, the scout's body held", 0.333f, 20f, true, 1, false),
            ("40 times, 0.33 s, the scout's body held", 0.333f, 40f, true, 1, false),
            ("40 times, 0.33 s, held, no limit to the frames", 0.333f, 40f, true, 1, true),
            ("40 times, 0.1 s, held, every 2nd frame drawn", 0.1f, 40f, true, 2, false),
            ("40 times, 0.1 s, held, every 4th frame drawn, no limit to the frames", 0.1f, 40f, true, 4, true),
            ("40 times, 0.2 s, held, every 3rd frame drawn, no limit to the frames", 0.2f, 40f, true, 3, true),
            ("as usual again", 0f, 1f, false, 1, false),
        };
        try
        {
            foreach ((string name, float step, float speed, bool still, int drawn, bool free) in ways)
            {
                yield return new WaitForSecondsRealtime(1f);
                Dictionary<Rigidbody, Vector3> before = new Dictionary<Rigidbody, Vector3>();
                foreach (Rigidbody body in FindObjectsByType<Rigidbody>(FindObjectsSortMode.None))
                {
                    if (body.GetComponentInParent<Character>() != local)
                    {
                        before[body] = body.position;
                    }
                }
                Vector3 stood = local.Center;
                said.Clear();
                soundsHeard.Clear();
                if (still)
                {
                    local.refs.ragdoll.ToggleKinematic(true);
                }
                if (step > 0f)
                {
                    Time.maximumDeltaTime = step / speed;
                }
                Time.timeScale = speed;
                OnDemandRendering.renderFrameInterval = drawn;
                if (free)
                {
                    QualitySettings.vSyncCount = 0;
                    Application.targetFrameRate = -1;
                }
                int framesFrom = Time.frameCount, stepsFrom = StepCounter.Steps;
                double timeFrom = Time.timeAsDouble;
                float hour = DayNightManager.instance.timeOfDay, longestFrame = 0f, longestStep = 0f;
                Stopwatch real = Stopwatch.StartNew();
                double last = 0.0;
                while (real.Elapsed.TotalSeconds < 5.0)
                {
                    yield return null;
                    double now = real.Elapsed.TotalSeconds;
                    longestFrame = Mathf.Max(longestFrame, (float)(now - last));
                    longestStep = Mathf.Max(longestStep, Time.deltaTime);
                    last = now;
                }
                double took = real.Elapsed.TotalSeconds, passed = Time.timeAsDouble - timeFrom;
                int drew = Time.frameCount - framesFrom, steps = StepCounter.Steps - stepsFrom;
                float hours = Mathf.Repeat(DayNightManager.instance.timeOfDay - hour, 24f);
                Time.timeScale = pace;
                Time.maximumDeltaTime = longest;
                OnDemandRendering.renderFrameInterval = 1;
                QualitySettings.vSyncCount = vsync;
                Application.targetFrameRate = frames;
                if (still)
                {
                    local.refs.ragdoll.ToggleKinematic(false);
                }
                List<(Rigidbody body, float far, float down)> moved = before.Where(b => b.Key != null).Select(b => (b.Key, Vector3.Distance(b.Value, b.Key.position), b.Value.y - b.Key.position.y)).ToList();
                Info($"rest: {name}", $"{passed / took:0.0} times as fast, {drew / took:0} frames a second ({took / drew * 1000.0:0.0} ms each, the longest {longestFrame * 1000f:0}), {steps} physics steps ({steps / (double)drew:0.0} a frame), "
                    + $"the longest step {longestStep:0.000} s, {hours:0.00} hours ({hours * 25f:0} s of {passed:0}); the scout moved {Vector3.Distance(stood, local.Center):0.00} m; "
                    + $"{moved.Count} bodies, {moved.Count(m => m.far > 1f)} moved more than 1 m, {moved.Count(m => m.down > 20f)} fell more than 20 m: {string.Join(", ", moved.Where(m => m.down > 20f).Take(6).Select(m => m.body.name + " " + m.down.ToString("0")))}; "
                    + $"{soundsHeard.Values.Sum()} sounds: {string.Join(", ", soundsHeard.OrderByDescending(s => s.Value).Take(6).Select(s => $"{s.Key} {s.Value}"))}");
                foreach (KeyValuePair<string, int> line in said.OrderByDescending(s => s.Value).Take(6))
                {
                    Info($"rest: {name}: the log", $"{line.Value} times: {line.Key}");
                }
                Screenshot("restprobe-" + Array.FindIndex(ways, w => w.name == name));
                yield return new WaitForSecondsRealtime(0.5f);
            }
            int looked = 0, lost = 0;
            List<string> which = new List<string>();
            foreach (Transform one in FindObjectsByType<Transform>(FindObjectsSortMode.None))
            {
                looked++;
                Vector3 at = one.position, size = one.localScale;
                if (!Finite(at) || !Finite(size) || Mathf.Abs(size.x) > 1e6f)
                {
                    lost++;
                    if (which.Count < 8)
                    {
                        which.Add($"{one.parent?.name}/{one.name}");
                    }
                }
            }
            Check("rest: everything still has its place and size", lost == 0, $"{lost} of {looked} things lost: {string.Join(", ", which)}");
        }
        finally
        {
            Application.logMessageReceived -= Said;
            patches.UnpatchSelf();
            Time.timeScale = pace;
            Time.maximumDeltaTime = longest;
            OnDemandRendering.renderFrameInterval = 1;
            QualitySettings.vSyncCount = vsync;
            Application.targetFrameRate = frames;
            Protect(false);
        }
    }

    private static bool Finite(Vector3 at) => !float.IsNaN(at.x + at.y + at.z) && !float.IsInfinity(at.x + at.y + at.z);
}

internal sealed partial class Runner
{
    /// <summary>"-Only restcost" (any ascent, map and part): what the computer works on while the world runs fast by a lit campfire, with the scout's body held.</summary>
    private IEnumerator RestCost()
    {
        int part = Mathf.Max(1, PartsAsked().First());
        MapHandler.JumpToSegment((Segment)part);
        yield return new WaitForSeconds(9f);
        Character local = Local;
        Campfire fire = Campfire.ALL_CAMPFIRES.Where(c => c != null && c.Lit).OrderBy(c => Vector3.Distance(c.transform.position, local.Center)).FirstOrDefault();
        if (fire == null)
        {
            Fail("there is a lit campfire", $"{Campfire.ALL_CAMPFIRES.Count} campfires, none lit (in the {Map.CurrentPlace})");
            yield break;
        }
        Protect(true);
        yield return WarpOnto(fire.transform.position + Vector3.ProjectOnPlane(local.Center - fire.transform.position, Vector3.up).normalized * 4f);
        yield return new WaitForSeconds(2f);
        float pace = Time.timeScale, longest = Time.maximumDeltaTime;
        int vsync = QualitySettings.vSyncCount, frames = Application.targetFrameRate;
        try
        {
            foreach (bool methods in new[] { false, true })
            {
                if (methods)
                {
                    yield return MethodClock.Begin(said => Info("rest: methods timed", said));
                    CleanUpNow();
                }
                FrameBook.Begin();
                local.refs.ragdoll.ToggleKinematic(true);
                QualitySettings.vSyncCount = 0;
                Application.targetFrameRate = -1;
                yield return new WaitForSecondsRealtime(1f);
                foreach (float speed in new[] { 1f, 20f })
                {
                    Time.maximumDeltaTime = speed > 1f ? 0.333f / speed : longest;
                    Time.timeScale = speed;
                    yield return new WaitForSecondsRealtime(0.5f);
                    int which = FrameBook.Legs.Count;
                    double passed = Time.timeAsDouble, real = Time.realtimeSinceStartupAsDouble;
                    int drew = Time.frameCount;
                    FrameBook.Enter($"{speed} times");
                    yield return new WaitForSecondsRealtime(6f);
                    FrameBook.Leave();
                    drew = Time.frameCount - drew;
                    passed = Time.timeAsDouble - passed;
                    real = Time.realtimeSinceStartupAsDouble - real;
                    Info($"rest: {speed} times{(methods ? ", methods timed" : "")}", $"{passed / real:0.0} times as fast, {drew / real:0} frames a second ({real / drew * 1000.0:0.0} ms each), {passed / drew / Time.fixedDeltaTime:0.0} steps a frame");
                    Info($"rest: {speed} times{(methods ? ", methods timed" : "")}: the frame (ms)", FrameBook.Stages(which, 14));
                    if (methods)
                    {
                        Info($"rest: {speed} times: the methods (ms a frame)", FrameBook.Methods(which, 40));
                        Info($"rest: {speed} times: the mod's (ms a frame)", FrameBook.OwnMethods(which, 20));
                    }
                }
                Time.timeScale = pace;
                Time.maximumDeltaTime = longest;
                FrameBook.End();
                local.refs.ragdoll.ToggleKinematic(false);
            }
        }
        finally
        {
            Time.timeScale = pace;
            Time.maximumDeltaTime = longest;
            QualitySettings.vSyncCount = vsync;
            Application.targetFrameRate = frames;
            MethodClock.End();
            Protect(false);
        }
    }
}
