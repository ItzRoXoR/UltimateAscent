using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using UltimateAscent.Features;
using UnityEngine;
using Status = CharacterAfflictions.STATUSTYPE;

namespace UltimateAscent.SmokeTest;

/// <summary>
/// A scout who is knocked out of a small spirit's hold high over the ground comes down unhurt (17; the user: "no fall damage
/// upon landing"), also if they brush a ledge on the way down or tumble over one: touching it is not being back on their feet.
/// (What else hurts where they come down, like the Gloom's spiked fences, does so as ever.)
/// </summary>
internal sealed partial class Runner
{
    /// <summary>Every injury this player's scout gets, and what it comes from: a landing, or what they have touched.</summary>
    private static class Injuries
    {
        internal const string Landing = "the landing";
        internal static readonly List<(float amount, string from)> Told = new List<(float amount, string from)>();
        private static string touches;

        internal static void Touch(CollisionModifier __instance)
        {
            Transform at = __instance.transform;
            touches = at.name + (at.parent != null ? " in " + at.parent.name + (at.parent.parent != null ? " in " + at.parent.parent.name : "") : "");
        }

        internal static void TouchOver() => touches = null;

        internal static void Add(CharacterAfflictions __instance, Status statusType, float amount)
        {
            if (statusType != Status.Injury || !__instance.character.IsLocal || amount <= 0f || __instance.character.statusesLocked)
            {
                return;
            }
            List<string> callers = new System.Diagnostics.StackTrace(1, false).GetFrames().Select(f => f.GetMethod()?.Name ?? "").ToList();
            Told.Add((amount * Ascents.etcDamageMultiplier * 100f, callers.Any(c => c.Contains("CheckFallDamage")) ? Landing : touches ?? string.Join(" < ", callers.Skip(1).Take(4))));
        }
    }

    /// <summary>Dropped so many times over the drop beside a high place, and so many times onto the rim of a small ledge put in their way.</summary>
    private IEnumerator DroppedBySpirits(Vector3 top, int free, int ledges)
    {
        Character local = Local;
        System.Reflection.FieldInfo soft = AccessTools.Field(typeof(GloomSpirits), "softly");
        Harmony sources = new Harmony("UltimateAscent.SmokeTest.injuries");
        sources.Patch(AccessTools.Method(typeof(CollisionModifier), nameof(CollisionModifier.Collide)), prefix: new HarmonyMethod(typeof(Injuries), nameof(Injuries.Touch)) { priority = Priority.First }, finalizer: new HarmonyMethod(typeof(Injuries), nameof(Injuries.TouchOver)));
        sources.Patch(AccessTools.Method(typeof(CharacterAfflictions), nameof(CharacterAfflictions.AddStatus)), prefix: new HarmonyMethod(typeof(Injuries), nameof(Injuries.Add)));
        try
        {
            yield return DropsBySpirits(local, soft, top, free, ledges);
        }
        finally
        {
            sources.UnpatchSelf();
        }
    }

    private IEnumerator DropsBySpirits(Character local, System.Reflection.FieldInfo soft, Vector3 top, int free, int ledges)
    {
        // (So long in the air a landing hurts in the game, if they have not jumped.)
        const float Hurts = 1.5f + 0.125f;
        List<float> fell = new List<float>();
        List<string> others = new List<string>();
        int dropped = 0, brushed = 0, deadly = 0, hurt = 0;
        float worst = 0f, longest = 0f;
        for (int turn = 0; turn < free + ledges; turn++)
        {
            bool rim = turn >= free;
            SpiritsGone();
            GloomSpirits.BlindUntil = 0f;
            GloomSpirits.Wait = 60f;
            yield return WarpOnto(top + Vector3.up * 0.6f);
            yield return Steady(local);
            ClearStatuses(Afflictions);
            float deep = 0f;
            for (int tries = 0; tries < 60 && deep < 9f; tries++)
            {
                SpiritsGone();
                GloomSpirits.Call(local);
                if (GloomSpirits.Around.LastOrDefault()?.Flight is SpiritFlight path)
                {
                    deep = Physics.Raycast(path.At(1.3f), Vector3.down, out RaycastHit ground, 90f, HelperFunctions.terrainMapMask, QueryTriggerInteraction.Ignore) ? ground.distance : 0f;
                }
            }
            GloomSpirits.Spirit spirit = GloomSpirits.Around.LastOrDefault();
            if (spirit == null || spirit.Flight == null || deep < 9f)
            {
                Info($"drop {turn + 1} is left out", $"no flight over a drop ({deep:0.0} m)");
                continue;
            }
            float circles = Time.time + spirit.Seconds;
            while (spirit != null && spirit.Flight != null && spirit.Age < 1.3f)
            {
                yield return null;
            }
            dropped++;
            local.Fall(1.5f);
            Rigidbody hip = local.refs.hip.Rig;
            float began = Time.time, high = hip.position.y, touched = 0f, left = -1f, air = 0f, stands = 0f, stood = -1f, clear = -1f, unprotected = -1f;
            bool was = false, kept = true;
            string note = "";
            List<string> touches = new List<string>();
            Injuries.Told.Clear();
            GameObject ledge = null;
            bool ledgeDone = !rim;
            WaitForFixedUpdate step = new WaitForFixedUpdate();
            try
            {
                while (Time.time < began + 10f && !(stood >= 0f && (clear >= 0f || Time.time > stood + 4f)))
                {
                    yield return step;
                    float down = high - hip.position.y;
                    if (!ledgeDone && down > 0.4f)
                    {
                        ledgeDone = true;
                        Vector3 along = Flat(hip.linearVelocity).normalized;
                        ledge = TestBlock("Ledge", hip.position + along * 0.5f + Vector3.down * 1.35f, new Vector3(1.6f, 0.3f, 1.4f), along);
                    }
                    bool on = local.data.isGrounded;
                    if (on && !was)
                    {
                        touched = Time.time;
                        air = left < 0f ? air : Mathf.Max(air, Time.time - left);
                        note = $"{Time.time - began:0.00} s after the drop, {down:0.0} m lower, {-hip.linearVelocity.y:0} m/s down, {(local.data.fallSeconds > 0f ? "knocked down" : "on their feet")}";
                    }
                    else if (!on && was)
                    {
                        touches.Add(note + $", for {Time.time - touched:0.00} s");
                        left = Time.time;
                    }
                    was = on;
                    if (ledge != null && on && Time.time > touched + 0.5f)
                    {
                        // (Lying on it: it gives way, before they have got up.)
                        DestroyImmediate(ledge);
                    }
                    if (kept && !(bool)soft.GetValue(null))
                    {
                        (kept, unprotected) = (false, Time.time - began);
                    }
                    stands = on && local.data.fallSeconds <= 0f ? stands + Time.fixedDeltaTime : 0f;
                    if (stood < 0f && stands > 0.5f)
                    {
                        stood = Time.time - 0.5f;
                    }
                    if (clear < 0f && Time.time > circles && GloomSpirits.Blind <= 0f)
                    {
                        clear = Time.time;
                    }
                }
            }
            finally
            {
                if (ledge != null)
                {
                    DestroyImmediate(ledge);
                }
            }
            float depth = high - hip.position.y, injury = Afflictions.GetCurrentStatus(Status.Injury) * 100f;
            float landing = Injuries.Told.Where(i => i.from == Injuries.Landing).Sum(i => i.amount);
            fell.Add(depth);
            brushed += air > 0f ? 1 : 0;
            deadly += air > Hurts ? 1 : 0;
            longest = Mathf.Max(longest, air);
            hurt += landing > 0f ? 1 : 0;
            worst = Mathf.Max(worst, landing);
            others.AddRange(Injuries.Told.Where(i => i.from != Injuries.Landing).Select(i => $"{i.amount:0.0} by {i.from}"));
            Info($"drop {turn + 1}{(rim ? " onto a ledge's rim" : "")}", $"{depth:0.0} m lower, standing {(stood < 0f ? "never" : $"{stood - began:0.00} s")} after the drop; injury {injury:0.0} ({(Injuries.Told.Count == 0 ? "none" : string.Join(", ", Injuries.Told.Select(i => $"{i.amount:0.0} by {i.from}")))}); the protection over {(unprotected < 0f ? "never" : $"{unprotected:0.00} s")} after it; fell on for up to {air:0.00} s after a touch; "
                + $"touched on the way: {(touches.Count == 0 ? "nothing" : string.Join("; ", touches))}; the white fog gone {clear - circles:0.00} s after the circling, {clear - stood:0.00} s after they stood");
        }
        Check("a scout it has to let go of over a drop comes down unhurt, also if they touch something on the way (17)", dropped >= free && brushed > 0 && hurt == 0,
            $"{dropped} drops, {(fell.Count > 0 ? $"{fell.Min():0}-{fell.Max():0}" : "0")} m; {brushed} times they touched something and fell on, for up to {longest:0.00} s, {deadly} times long enough for the game to hurt them ({Hurts:0.0} s); hurt by the landing {hurt} times, at most {worst:0.0}; by other things: {(others.Count == 0 ? "never" : string.Join(", ", others.GroupBy(o => o).Select(o => $"{o.Count()} x {o.Key}")))}");
    }
}
