using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using HarmonyLib;
using UltimateAscent.Core;
using UnityEngine;
using Status = CharacterAfflictions.STATUSTYPE;

namespace UltimateAscent.SmokeTest;

/// <summary>
/// The map's harmful zones (spores, gas), four times as strong from 17 on: what one gives a scout from its middle to its edge,
/// and nothing past it; a geyser's warm spot is made smaller however far away it is; and how long hundreds of them that lie
/// elsewhere take every frame (True Final Ascent's giant blocks have over 500).
/// </summary>
internal sealed partial class Runner
{
    private static StatusEmitter measuredZone;
    private static bool inMeasuredZone;
    private static float zoneGave;

    private static void ZoneBegins(StatusEmitter __instance) => inMeasuredZone = __instance == measuredZone;

    private static void ZoneEnds() => inMeasuredZone = false;

    private static bool WhatAZoneGives(float amount, ref bool __result)
    {
        if (!inMeasuredZone)
        {
            return true;
        }
        zoneGave += amount;
        __result = false;
        return false;
    }

    private static StatusEmitter TestZone(string name, Vector3 at, float amount, Transform parent = null)
    {
        GameObject made = new GameObject(name);
        made.transform.SetParent(parent, false);
        made.transform.position = at;
        StatusEmitter zone = made.AddComponent<StatusEmitter>();
        zone.statusType = amount < 0f ? Status.Cold : Status.Spores;
        zone.amount = amount;
        zone.radius = 3f;
        zone.outerFade = 2f;
        return zone;
    }

    /// <summary>"-Only zonereach".</summary>
    private IEnumerator ZoneCheck()
    {
        Character local = Local;
        Harmony looks = new Harmony("ultimateascent.smoketest.zones");
        List<GameObject> made = new List<GameObject>();
        looks.Patch(AccessTools.Method(typeof(StatusEmitter), nameof(StatusEmitter.Update)), prefix: new HarmonyMethod(typeof(Runner), nameof(ZoneBegins)) { priority = Priority.First },
            finalizer: new HarmonyMethod(typeof(Runner), nameof(ZoneEnds)) { priority = Priority.Last });
        looks.Patch(AccessTools.Method(typeof(CharacterAfflictions), nameof(CharacterAfflictions.AddStatus)), prefix: new HarmonyMethod(typeof(Runner), nameof(WhatAZoneGives)) { priority = Priority.First });
        int climbed = Ascents._currentAscent;
        void On(int ascent)
        {
            Ascents._currentAscent = ascent;
            HostOptions.Invalidate();
        }
        Protect(true);
        try
        {
            const float Strength = 0.01f;
            StatusEmitter zone = TestZone("Smoke Test Zone", local.Center, Strength);
            made.Add(zone.gameObject);
            measuredZone = zone;
            Dictionary<(int ascent, float away), float> gave = new Dictionary<(int, float), float>();
            float[] places = { 0.5f, 2.9f, 4.8f, 5.3f, 40f };
            foreach (int ascent in new[] { 16, 17 })
            {
                On(ascent);
                foreach (float away in places)
                {
                    zone.transform.position = local.Center + Vector3.up * away;
                    zone.timeSinceLastTick = 0f;
                    zoneGave = 0f;
                    float seconds = 0f;
                    while (seconds < 2.2f)
                    {
                        zone.transform.position = local.Center + Vector3.up * away;
                        yield return null;
                        seconds += Time.deltaTime;
                    }
                    gave[(ascent, away)] = zoneGave / Strength / 2f;
                }
            }
            string Said(int ascent) => string.Join(", ", places.Select(p => $"{p} m off {gave[(ascent, p)]:0.00}"));
            Check("a harmful zone gives the game's amount on 16 and four times that on 17, up to its edge at 5 m and nothing past it",
                places.All(p => Mathf.Abs(gave[(16, p)] - (p < 5f ? 1f : 0f)) < 0.05f && Mathf.Abs(gave[(17, p)] - (p < 5f ? 4f : 0f)) < 0.2f), $"times the zone's own strength, on 16: {Said(16)}; on 17: {Said(17)}");

            // A geyser's warm spot, far away.
            GameObject geyser = new GameObject("Geyser Smoke Test");
            made.Add(geyser);
            geyser.transform.position = local.Center + Vector3.up * 60f;
            StatusEmitter warm = TestZone("Warm", geyser.transform.position, -0.05f, geyser.transform);
            yield return null;
            yield return null;
            Check("a geyser's warm spot reaches 2 m on 17, set before a scout comes near", Mathf.Approximately(warm.radius, 2f) && warm.outerFade == 0f, $"{warm.radius} m and {warm.outerFade} m of fading out, 60 m from the scout");

            // Out of reach the game would start the zone's half second anew, and end its warning; a zone the wind stills keeps its time.
            measuredZone = null;
            Vector3 near = local.Center + Vector3.up, faraway = local.Center + Vector3.up * 60f;
            zone.transform.position = near;
            zone.inZoneWarning = true;
            zone.extraWarningTime = 0f;
            for (float until = Time.time + 0.3f; Time.time < until;)
            {
                zone.transform.position = local.Center + Vector3.up;
                yield return null;
            }
            bool warned = zone.inZone;
            float before = zone.timeSinceLastTick;
            zone.transform.position = faraway;
            yield return null;
            yield return null;
            Check("a scout who leaves a harmful zone: its warning ends and its half second starts anew, as in the game (17)", warned && before > 0.1f && !zone.inZone && zone.timeSinceLastTick == 0f,
                $"warning {warned} -> {zone.inZone}, its half second {before:0.00} -> {zone.timeSinceLastTick:0.00}");
            zone.inZoneWarning = false;
            zone.timeSinceLastTick = 0.2f;
            zone.emitterDisabledByWind = true;
            yield return null;
            yield return null;
            Check("and one the wind stills keeps its time, as in the game (17)", Mathf.Approximately(zone.timeSinceLastTick, 0.2f), $"{zone.timeSinceLastTick:0.00}");
            zone.emitterDisabledByWind = false;

            // Hundreds of zones elsewhere, on 17 and on 16 (the game alone).
            List<StatusEmitter> far = new List<StatusEmitter>();
            for (int i = 0; i < 557; i++)
            {
                StatusEmitter one = TestZone("Far Zone", local.Center + Quaternion.Euler(0f, i * 7f, 0f) * Vector3.forward * (80f + i), Strength);
                one.enabled = false;
                far.Add(one);
                made.Add(one.gameObject);
            }
            yield return null;
            double Frame()
            {
                Stopwatch watch = Stopwatch.StartNew();
                for (int round = 0; round < 50; round++)
                {
                    foreach (StatusEmitter one in far)
                    {
                        one.Update();
                    }
                }
                return watch.Elapsed.TotalMilliseconds / 50.0;
            }
            Frame();
            double harmful = Frame();
            foreach (StatusEmitter one in far)
            {
                one.amount = -0.05f;
            }
            Frame();
            double warming = Frame();
            On(16);
            yield return null;
            yield return null;
            double alone = Frame();
            Check("557 zones elsewhere cost no more on 17 than in the game alone", harmful < alone + 0.05 && warming < alone + 0.1, $"all of them once: {harmful:0.000} ms on 17, warming ones {warming:0.000} ms, on 16 {alone:0.000} ms");
        }
        finally
        {
            measuredZone = null;
            looks.UnpatchSelf();
            foreach (GameObject one in made)
            {
                Destroy(one);
            }
            On(climbed);
            Protect(false);
        }
    }
}
