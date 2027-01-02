using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using UltimateAscent.Core;
using UltimateAscent.Features;
using UnityEngine;
using Status = CharacterAfflictions.STATUSTYPE;

namespace UltimateAscent.SmokeTest;

/// <summary>An unconscious scout's death timer runs twice as fast from ascent 19 on (the user, 2027-01-02; deathtimer, only when asked, every ascent).</summary>
internal sealed partial class Runner
{
    /// <summary>
    /// The scout knocked out by the game's own call, on 18, 19 and 23 and on 19 with its switch off: how long the timer takes at each of the game's paces (nobody left up
    /// and nothing on the bar that heals; something that heals; E held to give up; another scout up; carried by them; as a skeleton), and that of another scout as this game
    /// counts it. Then to the end: a Napberry fed to the scout on 18 and on 19, and a Blowgun's dart on 19.
    /// </summary>
    private IEnumerator DeathTimerCheck()
    {
        Character local = Local;
        CharacterAfflictions afflictions = Afflictions;
        CharacterData data = local.data;
        int climb = Ascents._currentAscent;
        bool rule = UltimateAscent.Plugin.AscentSwitches[Lvl.DeathTimer].Value;
        float speed = Time.timeScale;
        Vector3 home = local.Center;
        Action undo = CalmForMeasuring();
        Harmony keys = new Harmony("UltimateAscent.SmokeTest.deathtimer");
        DeathWatch death = new DeathWatch(local);
        (int ascent, bool on, float faster)[] climbs = { (18, true, 1f), (Lvl.DeathTimer, true, 2f), (23, true, 2f), (Lvl.DeathTimer, false, 1f) };
        Dictionary<int, List<string>> told = Enumerable.Range(0, climbs.Length).ToDictionary(i => i, _ => new List<string>());
        bool[] right = climbs.Select(_ => true).ToArray();

        void Climb(int ascent, bool on = true)
        {
            Ascents._currentAscent = ascent;
            UltimateAscent.Plugin.AscentSwitches[Lvl.DeathTimer].Value = on;
            HostOptions.Invalidate();
        }
        // A full bar: with drowsiness, which heals, or with an injury, which doesn't.
        void Fill(bool heals)
        {
            ClearStatuses(afflictions);
            afflictions.SetStatus(Status.Curse, 0.1f);
            afflictions.SetStatus(heals ? Status.Drowsy : Status.Injury, heals ? 2f : 1f);
        }
        IEnumerator Down()
        {
            Fill(true);
            if (!data.fullyPassedOut)
            {
                local.PassOutInstantly();
            }
            for (float until = Time.time + 6f; Time.time < until && !data.fullyPassedOut;)
            {
                yield return null;
            }
        }
        // (By the physics' own clock, which the timer runs on.)
        IEnumerator Measure(int which, string what, float seconds, Character whose, bool stays)
        {
            whose.data.deathTimer = 0f;
            float from = Time.fixedTime;
            for (float until = Time.time + 0.5f; Time.time < until;)
            {
                if (stays)
                {
                    death.Other.Stay();
                }
                yield return null;
            }
            float pace = whose.data.deathTimer / (Time.fixedTime - from), due = seconds > 0f ? climbs[which].faster / seconds : 0f;
            whose.data.deathTimer = 0f;
            right[which] &= data.fullyPassedOut && !data.dead && (due > 0f ? Mathf.Abs(pace / due - 1f) < 0.03f : pace == 0f);
            told[which].Add($"{what} {(pace > 0f ? $"{1f / pace:0.0} s" : "it stands still")}");
        }

        expectingDeath = true;
        Protect(false);
        forcedPull = false;
        keys.Patch(AccessTools.Method(typeof(CharacterInput), "Sample"), postfix: new HarmonyMethod(typeof(Runner), nameof(ForcePull)));
        try
        {
            yield return Down();
            if (!data.fullyPassedOut)
            {
                Fail("the scout is knocked out for the death timer's check", $"passed out {data.passedOut}, dead {data.dead}");
                yield break;
            }
            for (int i = 0; i < climbs.Length; i++)
            {
                Climb(climbs[i].ascent, climbs[i].on);
                Fill(false);
                yield return Measure(i, "alone with nothing that heals", 10f, local, false);
                Fill(true);
                yield return Measure(i, "with something that heals", 60f, local, false);
                forcedPull = true;
                yield return null;
                yield return null;
                yield return Measure(i, "giving up (E)", 1f / 0.33f, local, false);
                forcedPull = false;
                yield return null;
                yield return null;
            }
            yield return MakeStandIn(death.Other, death.Place);
            Character other = death.Other.Scout;
            for (int i = 0; i < climbs.Length; i++)
            {
                Climb(climbs[i].ascent, climbs[i].on);
                Fill(false);
                other.data.passedOut = other.data.fullyPassedOut = false;
                yield return Measure(i, "with another one up", 60f, local, true);
                data.carrier = other;
                yield return Measure(i, "carried", 0f, local, true);
                data.carrier = null;
                data.isSkeleton = true;
                yield return Measure(i, "a skeleton", 30f, local, true);
                data.isSkeleton = false;
                // (With an empty bar the game would have them wake up at once.)
                other.refs.afflictions.currentStatuses[(int)Status.Drowsy] = 2f;
                other.data.passedOut = other.data.fullyPassedOut = true;
                yield return Measure(i, "another scout on this game", 60f, other, true);
                other.data.passedOut = other.data.fullyPassedOut = false;
                other.refs.afflictions.currentStatuses[(int)Status.Drowsy] = 0f;
            }
            for (int i = 0; i < climbs.Length; i++)
            {
                Check($"an unconscious scout's death timer {(climbs[i].faster > 1f ? "runs twice as fast" : "runs as in the game")} on ascent {climbs[i].ascent}{(climbs[i].on ? "" : " with its switch off")}",
                    right[i], string.Join(", ", told[i]));
            }

            // To the end, three times as fast to watch: from the moment the scout lies there to their death or to the moment they come to.
            List<(string what, int ascent, bool died, float slept, float most)> ends = new List<(string, int, bool, float, float)>();
            foreach ((string name, string how, int ascent) in new[] { ("Napberry", "fed", 18), ("Napberry", "fed", Lvl.DeathTimer), ("HealingDart Variant", "darted", Lvl.DeathTimer) })
            {
                Time.timeScale = speed;
                Climb(ascent);
                ClearStatuses(afflictions);
                yield return death.Wait(8f, () => !data.passedOut && !data.fullyPassedOut && data.passOutValue < 0.01f);
                ClearStatuses(afflictions);
                afflictions.SetStatus(Status.Curse, 0.1f);
                // (The game's timer runs on while a scout is coming to, about a second, and the next faint is that much shorter: on every ascent.)
                data.deathTimer = 0f;
                Item prefab = ItemByName(name);
                if (prefab == null)
                {
                    Fail($"the {name} is in the item database");
                    continue;
                }
                float down = -1f, over = -1f, most = 0f;
                IEnumerator Watch()
                {
                    while (over < 0f)
                    {
                        if (down < 0f && data.fullyPassedOut)
                        {
                            down = Time.time;
                        }
                        if (down >= 0f && (data.dead || local.UnPassOutCalled))
                        {
                            over = Time.time;
                        }
                        else
                        {
                            most = Mathf.Max(most, data.deathTimer);
                        }
                        yield return null;
                    }
                }
                Coroutine watch = StartCoroutine(Watch());
                yield return UseCure(local, prefab, how, () => true);
                float drowsy = afflictions.GetCurrentStatus(Status.Drowsy);
                Time.timeScale = 3f;
                yield return death.Wait(90f, () => over >= 0f);
                Time.timeScale = speed;
                StopCoroutine(watch);
                ends.Add((name, ascent, data.dead, over - down, most));
                Info($"{name} ({how}) on ascent {ascent}", $"{drowsy * 100f:0} drowsiness; unconscious for {over - down:0.0} s, then {(data.dead ? "dead" : "awake")}, the timer at {most * 100f:0} % at most");
                if (data.dead)
                {
                    yield return death.Wait(2f);
                    yield return death.Revive();
                }
            }
            string All() => string.Join("; ", ends.Select(e => $"{e.what}, {e.ascent}: {e.slept:0.0} s, {(e.died ? "dead" : "awake")}"));
            Check("on ascent 18 a Napberry's sleep is over before the death timer is", ends.Any(e => e.what == "Napberry" && e.ascent == 18 && !e.died && e.slept > 30f && e.slept < 60f), All());
            Check("on ascent 19 an unconscious scout dies after 30 s, by the game's own way", ends.Any(e => e.what == "Napberry" && e.ascent == Lvl.DeathTimer && e.died && Mathf.Abs(e.slept - 30f) < 0.5f), All());
            Check("who comes to within the 30 s lives (19, a Blowgun's dart)", ends.Any(e => e.what != "Napberry" && !e.died && e.slept < 30f && e.most < 1f), All());
        }
        finally
        {
            Time.timeScale = speed;
            forcedPull = false;
            keys.UnpatchSelf();
            data.carrier = null;
            data.isSkeleton = false;
            Climb(climb, rule);
            undo();
            ClearStatuses(afflictions);
            data.deathTimer = data.passOutValue = 0f;
            death.End();
            expectingDeath = false;
            Protect(true);
        }
        yield return UntilUp(local);
        yield return BackTo(home);
    }

    /// <summary>
    /// True Final Ascent knocks the scout out with its own helper, as its sandstorm and its thunder do: the death timer keeps the game's pace, on 19 and on 24, where it
    /// stays a faint. Knocked out by the game's own call in between, half the time (with -Apocalypse).
    /// </summary>
    private IEnumerator TfaFaintsCheck()
    {
        System.Reflection.MethodInfo theirs = AccessTools.Method(AccessTools.TypeByName("TrueFinalAscent.FinalAscentRpcCompat"), "PassOut");
        if (!Compat.Tfa.ApocalypseActive || theirs == null)
        {
            Info("TFA's faints are skipped", $"True Final Ascent present {Compat.Tfa.Present}, Apocalypse {Compat.Tfa.ApocalypseActive}, its helper found {theirs != null}");
            yield break;
        }
        Character local = Local;
        CharacterAfflictions afflictions = Afflictions;
        CharacterData data = local.data;
        int climb = Ascents._currentAscent;
        Vector3 home = local.Center;
        Action undo = CalmForMeasuring();
        List<string> told = new List<string>();
        bool right = true;
        expectingDeath = true;
        Protect(false);
        try
        {
            foreach ((int ascent, bool tfas, float due) in new[] { (Lvl.DeathTimer, true, 60f), (Lvl.DeathTimer, false, 30f), (Lvl.NoUnconscious, true, 60f), (Lvl.DeathTimer, false, 30f) })
            {
                Ascents._currentAscent = ascent;
                HostOptions.Invalidate();
                ClearStatuses(afflictions);
                for (float until = Time.time + 9f; Time.time < until && (data.passedOut || data.fullyPassedOut || data.passOutValue > 0.01f);)
                {
                    yield return null;
                }
                afflictions.SetStatus(Status.Drowsy, 2f);
                if (tfas)
                {
                    theirs.Invoke(null, new object[] { local });
                }
                else
                {
                    local.PassOutInstantly();
                }
                for (float until = Time.time + 6f; Time.time < until && !data.fullyPassedOut && !data.dead;)
                {
                    yield return null;
                }
                data.deathTimer = 0f;
                float from = Time.fixedTime;
                yield return new WaitForSeconds(1f);
                float whole = (Time.fixedTime - from) / Mathf.Max(data.deathTimer, 0.0001f);
                right &= data.fullyPassedOut && !data.dead && Mathf.Abs(whole / due - 1f) < 0.03f;
                told.Add($"{ascent}, knocked out by {(tfas ? "TFA" : "the game")}: {(data.dead ? "dead at once" : $"{whole:0.0} s")}");
            }
        }
        finally
        {
            Ascents._currentAscent = climb;
            HostOptions.Invalidate();
            undo();
            ClearStatuses(afflictions);
            data.deathTimer = data.passOutValue = 0f;
            expectingDeath = false;
            Protect(true);
        }
        Check("True Final Ascent's own faints leave the scout the game's 60 s, others 30 (19)", right, string.Join("; ", told));
        yield return UntilUp(local);
        yield return BackTo(home);
    }
}
