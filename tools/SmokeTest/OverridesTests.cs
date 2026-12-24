using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using UltimateAscent.Core;
using UnityEngine;

namespace UltimateAscent.SmokeTest;

/// <summary>
/// The game's own numbers that the rules change (<see cref="Overrides"/>): set as asked, without new memory for every one
/// that is set already, and all of them the game's own again once the climb ends.
/// </summary>
internal sealed partial class Runner
{
    private class InheritedNumber
    {
        private float inherited = 2f;

        internal float Inherited => inherited;
    }

    private sealed class SomeNumbers : InheritedNumber
    {
        public float plain = 1f;
        private float hidden = 3f;
        internal int whole = 4;
        internal bool yes;
        internal Vector2 pair = new Vector2(1f, 2f);

        internal float Property { get; set; } = 5f;

        internal string Said => $"{plain}/{Inherited}/{hidden}/{Property}/{whole}/{yes}/{pair.x},{pair.y}";
    }

    /// <summary>"-Only overrides" (it takes the rules' numbers back, so nothing comes after it).</summary>
    private IEnumerator OverridesCheck()
    {
        // The rules' own numbers in this climb, as they are now: every one of them back at the game's after it.
        yield return new WaitForSeconds(3f);
        const BindingFlags any = BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;
        IList changes = (IList)typeof(Overrides).GetField("changes", any).GetValue(null);
        Type kind = typeof(Overrides).GetNestedType("Change", any);
        FieldInfo ownerOf = kind.GetField("owner", any), memberOf = kind.GetField("member", any), originalOf = kind.GetField("original", any), numberOf = kind.GetField("number", any), appliedOf = kind.GetField("applied", any), appliedNumberOf = kind.GetField("appliedNumber", any);
        MethodInfo read = kind.GetMethod("Read", any);
        List<(object owner, object change, string name, object original, object now, object wanted)> set = new List<(object, object, string, object, object, object)>();
        foreach (object change in changes)
        {
            if (((WeakReference<object>)ownerOf.GetValue(change)).TryGetTarget(out object owner) && !(owner is UnityEngine.Object thing && thing == null))
            {
                MemberInfo member = (MemberInfo)memberOf.GetValue(change);
                object wanted = numberOf.GetValue(change) != null && appliedOf.GetValue(change) == null ? appliedNumberOf.GetValue(change) : appliedOf.GetValue(change);
                set.Add((owner, change, $"{owner.GetType().Name}.{member.Name}", originalOf.GetValue(change), read.Invoke(change, new[] { owner }), wanted));
            }
        }
        List<string> others = set.Where(s => !Equals(s.now, s.wanted)).Select(s => $"{s.name} {s.wanted} -> {s.now}").Distinct().ToList();
        Info("the rules' numbers in this climb", $"{set.Count} set on {set.Select(s => s.owner).Distinct().Count()} things, {set.Count(s => numberOf.GetValue(s.change) != null)} of them plain numbers: "
            + string.Join(", ", set.GroupBy(s => s.name).OrderByDescending(g => g.Count()).Select(g => $"{g.Key} x{g.Count()} ({g.First().original} -> {g.First().now})").Take(60)));
        Info("changed by something else since", others.Count == 0 ? "none" : string.Join(", ", others.Take(20)));

        SomeNumbers mine = new SomeNumbers(), second = new SomeNumbers();
        string fresh = mine.Said;
        void SetAll(SomeNumbers on)
        {
            Overrides.Set(on, nameof(SomeNumbers.plain), 10f);
            Overrides.Set(on, nameof(SomeNumbers.plain), 11f);
            Overrides.Set(on, "inherited", 20f);
            Overrides.Set(on, "hidden", 30f);
            Overrides.Set(on, nameof(SomeNumbers.Property), 50f);
            Overrides.Set(on, nameof(SomeNumbers.whole), 40);
            Overrides.Set(on, nameof(SomeNumbers.yes), true);
            Overrides.Set(on, nameof(SomeNumbers.pair), new Vector2(3f, 4f));
        }
        SetAll(mine);
        string changed = mine.Said;
        Check("numbers of every kind are set: plain, inherited, private, a property's, whole ones, yes or no, a pair", changed == "11/20/30/50/40/True/3,4", $"{fresh} -> {changed}");
        SetAll(second);
        second.plain = 99f;

        // One that is set already, again and again, as the rules do every frame.
        const int times = 100000;
        long begun = PerfMeter.Asked(), ticks = Stopwatch.GetTimestamp();
        for (int i = 0; i < times; i++)
        {
            Overrides.Set(mine, nameof(SomeNumbers.plain), 11f);
        }
        double now = (Stopwatch.GetTimestamp() - ticks) * 1000.0 / Stopwatch.Frequency;
        long asked = PerfMeter.Asked() - begun;
        yield return null;
        begun = PerfMeter.Asked();
        ticks = Stopwatch.GetTimestamp();
        object boxed = null;
        for (int i = 0; i < times; i++)
        {
            boxed = 11f;
            Overrides.Set(mine, nameof(SomeNumbers.plain), boxed);
        }
        double before = (Stopwatch.GetTimestamp() - ticks) * 1000.0 / Stopwatch.Frequency;
        long askedBefore = PerfMeter.Asked() - begun;
        Overrides.Set(mine, nameof(SomeNumbers.plain), 11f);
        Check("a number that is set already asks for no new memory", asked < 100000 && askedBefore > asked,
            $"{times} times: {asked / 1024.0:0} KB in {now:0} ms, the way it was before {askedBefore / 1024.0:0} KB in {before:0} ms (as {boxed})");

        // The climb's end, all in one frame (the rules set their numbers again with the next one).
        Overrides.RestoreAll();
        List<string> left = new List<string>();
        foreach ((object owner, object change, string name, object original, object was, object wanted) in set)
        {
            object holds = read.Invoke(change, new[] { owner });
            if (Equals(was, wanted) && !Equals(holds, original))
            {
                left.Add($"{name} {holds} (the game's {original})");
            }
        }
        Check("the climb's end puts every number back to the game's own", set.Count > 0 && left.Count == 0, $"{set.Count} numbers, {left.Count} not back: {string.Join(", ", left.Distinct().Take(12))}");
        Check("those of every kind too, and what somebody else has changed since is left alone", mine.Said == fresh && second.Said == fresh.Replace("1/2/3", "99/2/3"), $"{mine.Said}; the changed one {second.Said}");
        SetAll(mine);
        string again = mine.Said;
        Overrides.RestoreAll();
        Check("the next climb's are set and put back the same", again == changed && mine.Said == fresh, $"{again} -> {mine.Said}");
        yield return new WaitForSeconds(2f);
    }
}
