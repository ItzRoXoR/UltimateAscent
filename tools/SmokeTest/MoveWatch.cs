using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using UnityEngine;

namespace UltimateAscent.SmokeTest;

/// <summary>
/// "flymoves": what moves, shows or hides itself in the frames in which bringing the renderers up to date takes long, against the
/// calm frames between them. Asks every renderer and every body each frame, so it is only for finding out, never for measuring.
/// </summary>
internal static class MoveWatch
{
    private const string Stage = "PostLateUpdate.UpdateAllRenderers";

    private sealed class Seen
    {
        internal int frame, moved, toggled, sighted, awake;
        internal readonly Dictionary<int, int> movers = new Dictionary<int, int>();
        internal readonly Dictionary<int, int> toggles = new Dictionary<int, int>();
        internal readonly Dictionary<int, int> wakers = new Dictionary<int, int>();
    }

    private static readonly List<string> names = new List<string>();
    private static readonly Dictionary<string, int> numbers = new Dictionary<string, int>();

    private static int Number(string name)
    {
        if (!numbers.TryGetValue(name, out int number))
        {
            numbers[name] = number = names.Count;
            names.Add(name);
        }
        return number;
    }

    private static string Plain(string name) => Regex.Replace(name.Replace("(Clone)", ""), @"[\s_]*[\(\d]+[\d\)\.]*$", "").Trim();

    /// <summary>Whose it is: the nearest object above it with a script of the game's or the mod's, or else its first two parents.</summary>
    internal static string Owner(Transform at)
    {
        for (Transform up = at; up != null; up = up.parent)
        {
            foreach (MonoBehaviour script in up.GetComponents<MonoBehaviour>())
            {
                if (script != null && (script.GetType().Assembly.GetName().Name == "Assembly-CSharp" || script.GetType().Namespace?.StartsWith("UltimateAscent") == true))
                {
                    return $"{script.GetType().Name} '{Plain(up.name)}'";
                }
            }
        }
        return $"no script '{Plain(at.name)}' in '{(at.parent != null ? Plain(at.parent.name) : "")}' of '{Plain(at.root.name)}'";
    }

    private static void Add(Dictionary<int, int> to, int number) => to[number] = to.TryGetValue(number, out int now) ? now + 1 : 1;

    internal static IEnumerator Watch(string where, float seconds, Action<string, string> say)
    {
        Renderer[] renderers = UnityEngine.Object.FindObjectsByType<Renderer>(FindObjectsInactive.Include, FindObjectsSortMode.None);
        Transform[] places = renderers.Select(r => r.transform).ToArray();
        int[] owners = renderers.Select(r => Number(r.GetType().Name + " of " + Owner(r.transform))).ToArray();
        Rigidbody[] bodies = UnityEngine.Object.FindObjectsByType<Rigidbody>(FindObjectsInactive.Include, FindObjectsSortMode.None);
        int[] bodyOwners = bodies.Select(b => Number("body of " + Owner(b.transform))).ToArray();
        bool[] shown = new bool[renderers.Length], sight = new bool[renderers.Length];
        for (int i = 0; i < renderers.Length; i++)
        {
            places[i].hasChanged = false;
            shown[i] = renderers[i].enabled && renderers[i].gameObject.activeInHierarchy;
            sight[i] = renderers[i].isVisible;
        }
        List<Seen> frames = new List<Seen>();
        WaitForEndOfFrame end = new WaitForEndOfFrame();
        FrameBook.Enter($"{where}, watched for what moves");
        yield return end;
        for (float until = Time.time + seconds; Time.time < until;)
        {
            yield return end;
            Seen seen = new Seen { frame = FrameBook.Frames.Count };
            for (int i = 0; i < renderers.Length; i++)
            {
                Renderer one = renderers[i];
                if (one == null)
                {
                    continue;
                }
                bool on = one.enabled && one.gameObject.activeInHierarchy;
                if (on != shown[i])
                {
                    shown[i] = on;
                    seen.toggled++;
                    Add(seen.toggles, owners[i]);
                }
                if (places[i].hasChanged)
                {
                    places[i].hasChanged = false;
                    if (on)
                    {
                        seen.moved++;
                        Add(seen.movers, owners[i]);
                    }
                }
                bool visible = on && one.isVisible;
                if (visible != sight[i])
                {
                    sight[i] = visible;
                    seen.sighted++;
                }
            }
            for (int i = 0; i < bodies.Length; i++)
            {
                if (bodies[i] != null && !bodies[i].isKinematic && !bodies[i].IsSleeping() && bodies[i].gameObject.activeInHierarchy)
                {
                    seen.awake++;
                    Add(seen.wakers, bodyOwners[i]);
                }
            }
            frames.Add(seen);
        }
        yield return null;
        yield return null;
        FrameBook.Leave();
        double Took(Seen s) => s.frame < FrameBook.Frames.Count ? FrameBook.StageOf(s.frame, Stage) : 0.0;
        List<Seen> slow = frames.Where(s => Took(s) >= 4.0).ToList(), calm = frames.Where(s => Took(s) < 1.2 && Took(s) > 0.0).ToList();
        string Mean(List<Seen> of, Func<Seen, float> what) => of.Count == 0 ? "-" : of.Average(what).ToString("0.0");
        say($"fly: what moves, {where}", $"{renderers.Length} renderers and {bodies.Length} bodies watched for {frames.Count} frames; slow ones {slow.Count}, calm ones {calm.Count}; "
            + $"renderers moved a frame: slow {Mean(slow, s => s.moved)}, calm {Mean(calm, s => s.moved)}; shown or hidden: slow {Mean(slow, s => s.toggled)}, calm {Mean(calm, s => s.toggled)}; "
            + $"came into or went out of sight: slow {Mean(slow, s => s.sighted)}, calm {Mean(calm, s => s.sighted)}; bodies awake: slow {Mean(slow, s => s.awake)}, calm {Mean(calm, s => s.awake)}");
        void Top(string what, Func<Seen, Dictionary<int, int>> of)
        {
            Dictionary<int, double> more = new Dictionary<int, double>();
            foreach ((List<Seen> list, double sign) in new[] { (slow, 1.0), (calm, -1.0) })
            {
                foreach (KeyValuePair<int, int> one in list.SelectMany(s => of(s)))
                {
                    more[one.Key] = (more.TryGetValue(one.Key, out double now) ? now : 0.0) + sign * one.Value / Math.Max(1, list.Count);
                }
            }
            say($"fly: what moves, {where}, {what}", string.Join("; ", more.OrderByDescending(p => Math.Abs(p.Value)).Take(14)
                .Select(p => $"{names[p.Key]} {(p.Value > 0 ? "+" : "")}{p.Value:0.0} (calm {(calm.Count == 0 ? 0.0 : calm.Average(s => of(s).TryGetValue(p.Key, out int n) ? n : 0)):0.0})")));
        }
        Top("more of these move in slow frames", s => s.movers);
        Top("more of these are shown or hidden in slow frames", s => s.toggles);
        Top("more of these bodies are awake in slow frames", s => s.wakers);
        // What there is of it in every frame, slow or not.
        void Usual(string what, Func<Seen, Dictionary<int, int>> of) => say($"fly: what moves, {where}, {what} in a usual frame", string.Join("; ", frames.SelectMany(s => of(s)).GroupBy(p => p.Key)
            .Select(g => (g.Key, share: g.Sum(p => p.Value) / (double)Math.Max(1, frames.Count))).OrderByDescending(p => p.share).Take(24).Select(p => $"{names[p.Key]} {p.share:0.0}")));
        Usual("things drawn that move", s => s.movers);
        Usual("things shown or hidden", s => s.toggles);
        Usual("bodies awake", s => s.wakers);
        // How it goes over time, a third of a second at a time.
        say($"fly: what moves, {where}, over time", string.Join(" ", frames.GroupBy(s => (int)(FrameBook.Frames[Math.Min(s.frame, FrameBook.Frames.Count - 1)].at / 0.33f))
            .Select(g => $"{g.Average(Took):0.0}|{g.Average(s => s.moved):0}|{g.Average(s => s.awake):0}")));
    }
}
