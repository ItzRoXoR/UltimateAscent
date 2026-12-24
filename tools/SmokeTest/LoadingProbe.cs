using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using Photon.Pun;
using UltimateAscent.Core;
using UltimateAscent.Features;
using UnityEngine;
using UnityEngine.Profiling;
using UnityEngine.SceneManagement;
using UnityEngine.Scripting;

namespace UltimateAscent.SmokeTest;

/// <summary>
/// What goes on behind the loading screen, frame by frame (word "loadingprobe"): how far the level is, how long each frame took,
/// and which pieces of the scout's music are ready at each moment. "loadhigh", "loadnormal" and "loadlow" have the engine put the
/// level's things in with that much of each frame while the screen is closed (the game leaves it at the engine's own). With
/// "loadtimers" the methods are timed that run behind the screen; with "loadmanual" and "loadnogc" the memory is cleaned up
/// less, or not at all, until the screen opens.
/// </summary>
internal sealed class LoadingProbe : MonoBehaviour
{
    internal Action<string, string> Say;
    internal string File;
    internal ThreadPriority? Priority;
    internal GarbageCollector.Mode? Cleaning;

    private readonly List<string> rows = new List<string> { "t;ms;progress;scene;scout;ready;cleaned;used;reserved;music;said" };
    private readonly List<(float at, float ms, string what)> frames = new List<(float, float, string)>();
    private readonly List<string> methods = new List<string>();
    private readonly Dictionary<string, (double own, double whole, int calls)> longest = new Dictionary<string, (double, double, int)>();
    private double timed;
    private int cleaned, cleanedBefore;
    private readonly List<string> marks = new List<string>();
    private readonly List<(string field, AudioClip clip)> music = new List<(string, AudioClip)>();
    private bool was;
    private float began, last;
    private string scene, states = "";
    private int progress, said;
    private bool scout;
    private ThreadPriority before;

    private void Awake() => SceneManager.activeSceneChanged += Changed;

    private void OnDestroy() => SceneManager.activeSceneChanged -= Changed;

    private void Changed(Scene from, Scene to) => Mark($"the scene is {to.name}");

    private void Mark(string what) => marks.Add($"{Time.realtimeSinceStartup - began:0.00} s {what}");

    private void Update()
    {
        bool loading = LoadingScreenHandler.loading;
        float now = Time.realtimeSinceStartup;
        if (loading && !was)
        {
            began = now;
            last = now;
            rows.RemoveRange(1, rows.Count - 1);
            frames.Clear();
            marks.Clear();
            progress = said = 0;
            scout = Character.localCharacter != null;
            scene = SceneManager.GetActiveScene().name;
            FindMusic();
            states = States();
            Mark($"the screen closes over {scene}; music {states}");
            before = Application.backgroundLoadingPriority;
            Mark($"the engine's loading priority {before}");
            cleaned = cleanedBefore = GC.CollectionCount(0);
            methods.Clear();
            longest.Clear();
            timed = 0.0;
            if (Cleaning != null && GarbageCollector.GCMode == GarbageCollector.Mode.Enabled)
            {
                GarbageCollector.GCMode = Cleaning.Value;
                Mark($"cleaning up the memory: {GarbageCollector.GCMode}");
            }
            if (Priority != null)
            {
                Application.backgroundLoadingPriority = Priority.Value;
                Mark($"set to {Priority}");
            }
        }
        if (loading || was)
        {
            float ms = (now - last) * 1000f;
            last = now;
            float level = PhotonNetwork.LevelLoadingProgress;
            string nowScene = SceneManager.GetActiveScene().name;
            int cleanups = GC.CollectionCount(0) - cleaned;
            cleaned += cleanups;
            float used = Profiler.GetMonoUsedSizeLong() / 1048576f, reserved = Profiler.GetMonoHeapSizeLong() / 1048576f;
            string scripts = "";
            if (MethodClock.On && !FrameBook.Writing)
            {
                (List<(string name, double own, double whole, int calls)> most, double all, int _) = MethodClock.EndFrame(true, MethodClock.Unit, 400);
                timed += all;
                scripts = $", methods {all:0} ms";
                if (ms > 60f)
                {
                    methods.Add($"at {now - began:0.00} s, {ms:0} ms, methods {all:0}: {string.Join(", ", most.Take(ms > 1000f ? 60 : 12).Select(m => $"{m.name} {m.own:0.0}{(m.whole > m.own + 1.0 ? $" (whole {m.whole:0.0})" : "")}{(m.calls > 1 ? $" x{m.calls}" : "")}"))}");
                }
                foreach ((string name, double own, double whole, int calls) in most)
                {
                    longest.TryGetValue(name, out (double own, double whole, int calls) sum);
                    longest[name] = (sum.own + own, sum.whole + whole, sum.calls + calls);
                }
            }
            frames.Add((now - began, ms, $"level {level:0.00}, {nowScene}{(Character.localCharacter != null ? ", scout" : "")}, {WarmUp.Said.Count} done{(cleanups > 0 ? $", memory cleaned up {cleanups}x" : "")}, {used:0} of {reserved:0} MB{scripts}"));
            rows.Add(string.Format(CultureInfo.InvariantCulture, "{0:0.000};{1:0.0};{2:0.000};{3};{4};{5};{6};{7:0};{8:0};{9};{10}", now - began, ms, level, nowScene, Character.localCharacter != null ? 1 : 0,
                WarmUp.Busy ? 1 : 0, cleanups, used, reserved, states, WarmUp.Said.Count));
            if ((int)(level * 10f) != progress)
            {
                progress = (int)(level * 10f);
                Mark($"level at {level:0.00}");
            }
            if (Character.localCharacter != null != scout)
            {
                scout = !scout;
                Mark(scout ? "the scout is there" : "the scout is gone");
                FindMusic();
            }
            for (; said < WarmUp.Said.Count; said++)
            {
                Mark($"ready: {WarmUp.Said[said]}");
            }
            said = WarmUp.Said.Count;
            string music = States();
            if (music != states)
            {
                states = music;
                Mark($"music {states}");
            }
        }
        if (!loading && was)
        {
            Mark("the screen has opened");
            if (Priority != null)
            {
                Application.backgroundLoadingPriority = before;
            }
            if (Cleaning != null && GarbageCollector.GCMode == Cleaning.Value)
            {
                GarbageCollector.GCMode = GarbageCollector.Mode.Enabled;
                System.Diagnostics.Stopwatch watch = System.Diagnostics.Stopwatch.StartNew();
                float full = Profiler.GetMonoUsedSizeLong() / 1048576f;
                GC.Collect();
                Mark($"cleaned up at last: {full:0} -> {Profiler.GetMonoUsedSizeLong() / 1048576f:0} MB in {watch.Elapsed.TotalMilliseconds:0} ms");
            }
            Report();
        }
        was = loading;
    }

    private void FindMusic()
    {
        music.Clear();
        GameObject prefab = ModItems.GamePool()?.ResourceCache is { } cache && cache.TryGetValue("Character", out GameObject found) ? found : null;
        AmbienceAudio of = prefab != null ? prefab.GetComponentInChildren<AmbienceAudio>(true) : null;
        if (of == null)
        {
            return;
        }
        foreach (FieldInfo field in typeof(AmbienceAudio).GetFields(BindingFlags.Instance | BindingFlags.Public))
        {
            if (field.GetValue(of) is AudioClip one && one != null)
            {
                music.Add((field.Name, one));
            }
            else if (field.GetValue(of) is AudioClip[] several)
            {
                music.AddRange(several.Where(clip => clip != null).Select((clip, i) => ($"{field.Name}[{i}]", clip)));
            }
        }
    }

    /// <summary>One letter for each piece: ready, coming, failed, or not (small: it would come off the disk as it plays, or be unpacked as it plays).</summary>
    private string States()
    {
        StringBuilder all = new StringBuilder();
        foreach ((string _, AudioClip clip) in music)
        {
            char state = clip == null ? 'x' : clip.loadState == AudioDataLoadState.Loaded ? 'R' : clip.loadState == AudioDataLoadState.Loading ? 'C' : clip.loadState == AudioDataLoadState.Failed ? 'F' : 'N';
            all.Append(clip != null && clip.loadType != AudioClipLoadType.DecompressOnLoad ? char.ToLowerInvariant(state) : state);
        }
        return all.ToString();
    }

    private void Report()
    {
        string to = SceneManager.GetActiveScene().name;
        Say($"loading {to}", $"{frames[frames.Count - 1].at:0.00} s behind the screen, {frames.Count} frames, longest {frames.Max(f => f.ms):0} ms; memory cleaned up {cleaned - cleanedBefore}x, {Profiler.GetMonoUsedSizeLong() / 1048576f:0} MB in use of {Profiler.GetMonoHeapSizeLong() / 1048576f:0}");
        if (longest.Count > 0)
        {
            Say($"loading {to}: the methods", $"{timed:0} ms in all; " + string.Join("; ", longest.OrderByDescending(m => m.Value.own).Take(70).Select(m => $"{m.Key} {m.Value.own:0.0}{(m.Value.whole > m.Value.own + 1.0 ? $" (whole {m.Value.whole:0.0})" : "")} x{m.Value.calls}")));
            foreach (string each in methods)
            {
                Say($"loading {to}: a long frame's methods", each);
            }
        }
        Say($"loading {to}: what happened", string.Join("; ", marks));
        Say($"loading {to}: the longest frames", string.Join("; ", frames.OrderByDescending(f => f.ms).Take(24).OrderBy(f => f.at).Select(f => $"{f.at:0.00} s {f.ms:0} ms ({f.what})")));
        Say($"loading {to}: the music", string.Join("; ", music.Select(m => m.clip == null ? $"{m.field}: gone"
            : $"{m.field}: {m.clip.name} {m.clip.length:0} s {m.clip.loadType} {(m.clip.preloadAudioData ? "preload " : "")}{(m.clip.loadInBackground ? "in the background " : "")}{m.clip.loadState}")));
        try
        {
            System.IO.File.WriteAllLines(Path.ChangeExtension(File, $"loading.{to}.csv"), rows);
        }
        catch (IOException)
        {
        }
    }
}
