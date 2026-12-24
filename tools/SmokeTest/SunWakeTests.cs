using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using UltimateAscent.Core;
using UltimateAscent.Features;
using UnityEngine;
using Status = CharacterAfflictions.STATUSTYPE;

namespace UltimateAscent.SmokeTest;

/// <summary>The scorching sun (23, Hot Mode) waits until the scout has woken up and stands.</summary>
internal sealed partial class Runner
{
    /// <summary>One frame of the scout waking up, as the game shows it.</summary>
    private struct WakeFrame
    {
        internal float At;
        internal float Closed;
        internal float Limp;
        internal float Control;
        internal float Head;
        internal float Eyes;
        internal bool Blinking;
        internal bool Sunlit;
        internal float Heat;
    }

    private readonly List<WakeFrame> wakeFrames = new List<WakeFrame>();
    private bool wakeTraced;
    private string wakeSky = "";

    /// <summary>"-Only mesawake -Biome M": the climb is a Mini Run that starts in the Mesa, at midday, under its own sun.</summary>
    private const string MesaWake = "mesawake";

    private bool MesaWakeAsked => only != null && only.Any(word => word.Equals(MesaWake, StringComparison.OrdinalIgnoreCase));

    private bool SunWakeAsked => only != null && only.Any(word => word.StartsWith("sunwake", StringComparison.OrdinalIgnoreCase));

    /// <summary>
    /// Follows the scout from the moment the game lays it on the beach (the loading screen may still be up) until it has
    /// been up for 4 s: its eyes, its body, its head's height, whether the sun shines on it and the heat added so far.
    /// </summary>
    private IEnumerator TraceWake()
    {
        for (float until = Time.realtimeSinceStartup + 300f; Time.realtimeSinceStartup < until;)
        {
            if (Rules.InRun && Local != null && Local.data != null && Local.data.passedOutOnTheBeach > 0f && Local.refs != null && Local.refs.afflictions != null)
            {
                break;
            }
            yield return null;
        }
        Character local = Local;
        if (local == null || local.data == null || local.data.passedOutOnTheBeach <= 0f)
        {
            wakeTraced = true;
            yield break;
        }
        CharacterAfflictions afflictions = local.refs.afflictions;
        EyeBlinkController eyes = local.GetComponentInChildren<EyeBlinkController>(true);
        float heat = 0f;
        Action<Status, float> listener = (type, amount) =>
        {
            if (type == Status.Hot)
            {
                heat += amount;
            }
        };
        afflictions.OnAddedIncrementalStatus += listener;
        float start = Time.time;
        float upSince = -1f;
        bool pictured = false;
        float placedAt = -1f;
        DayNightManager clock = DayNightManager.instance;
        if (clock != null && clock.sun != null && (MesaWakeAsked || clock.sun.intensity <= 1f))
        {
            clock.timeOfDay = (clock.dayStart + clock.dayEnd) / 2f;
            wakeSky = "the clock put to midday; ";
        }
        try
        {
            while (Time.time - start < 30f && local != null && (upSince < 0f || Time.time - upSince < 4f))
            {
                if (MesaWakeAsked && placedAt < 0f && Map.InMesa && !local.warping)
                {
                    // The game sets the waking scout down at the Mesa's campfire, which may lie in the shade or outside the
                    // sun's box: from there onto the nearest sunlit ground in the box, still limp.
                    placedAt = Time.time;
                    Vector3? spot = MesaSunSpot(local.Center);
                    wakeSky += spot != null ? $"put into the Mesa's sun {Vector3.Distance(spot.Value, local.Center):0} m away after {Time.time - start:0.00} s, limp for {local.data.fallSeconds:0.0} s more; "
                        : $"no sunlit ground in the Mesa's sun around {local.Center:F0} (boxes {string.Join(", ", MesaSuns().Select(b => b.ToString("F0")))}); ";
                    if (spot != null)
                    {
                        local.photonView.RPC("WarpPlayerRPC", Photon.Pun.RpcTarget.All, spot.Value + Vector3.up * 1.2f, false);
                    }
                    yield return null;
                }
                if (MesaWakeAsked && (placedAt < 0f || local.warping || Time.time - placedAt < 0.3f))
                {
                    // Followed from the Mesa on (its height is measured there).
                    yield return null;
                    continue;
                }
                bool blinking = eyes != null && eyes.enableEyeBlink;
                wakeFrames.Add(new WakeFrame
                {
                    At = Time.time - start,
                    Closed = local.data.passedOutOnTheBeach,
                    Limp = local.data.fallSeconds,
                    Control = local.data.currentRagdollControll,
                    Head = local.GetBodypart(BodypartType.Head).Rig.position.y,
                    Eyes = eyes != null ? eyes.eyeOpenValue : -1f,
                    Blinking = blinking,
                    Sunlit = MesaWakeAsked ? InMesaSun(local) : InSunlight(local),
                    Heat = heat,
                });
                if (!pictured && heat > 0f)
                {
                    pictured = true;
                    Screenshot("sunwake-first-heat");
                }
                bool up = local.data.passedOutOnTheBeach <= 0f && local.data.fallSeconds <= 0f && local.data.currentRagdollControll >= 0.99f && !blinking;
                upSince = !up ? -1f : upSince < 0f ? Time.time : upSince;
                yield return null;
            }
        }
        finally
        {
            if (afflictions != null)
            {
                afflictions.OnAddedIncrementalStatus -= listener;
            }
            clock = DayNightManager.instance;
            wakeSky += clock != null && clock.sun != null ? $"time {clock.timeOfDay:0.00}, sun strength {clock.sun.intensity:0.0}" : "no sun";
            wakeTraced = true;
        }
    }

    /// <summary>
    /// While the scout lies with its eyes closed, opens them and gets up, the sun shining on it does not heat it; from
    /// the moment it stands with its eyes open it heats at its full rate.
    /// </summary>
    private IEnumerator SunWakeCheck()
    {
        yield return Until("the scout up for 4 s", 60f, () => wakeTraced);
        if (wakeFrames.Count < 10)
        {
            Fail("the scout's waking up was followed", $"{wakeFrames.Count} frames");
            yield break;
        }
        bool hotMode = ChallengeModes.HotRoasts;
        if (MesaWakeAsked && !Map.InMesa)
        {
            Fail("the Mini Run starts in the Mesa", $"in {Map.CurrentPlace}: run it with -Biome M");
            yield break;
        }
        if (!A23_HotSun.ScorchingHere && !hotMode)
        {
            Info("the sun-while-waking check is skipped", $"no scorching sun here: ascent {Rules.Level}, Hot Mode {hotMode}, {Map.CurrentPlace}");
            yield break;
        }
        float next = 0f;
        foreach (WakeFrame f in wakeFrames)
        {
            if (f.At >= next)
            {
                next += 0.5f;
                Info($"waking {f.At:00.0} s", $"eyes shut for {Mathf.Max(0f, f.Closed):0.0} s, limp for {Mathf.Max(0f, f.Limp):0.0} s, control {f.Control:0.00}, head at {f.Head:0.00}, eyes {f.Eyes:0.00}{(f.Blinking ? " (opening)" : "")}, sunlit {f.Sunlit}, heat {f.Heat * 100f:0.000}");
            }
        }
        // Standing, by the body itself: the head within a tenth of the way up from where it lay to where it ends.
        float end = wakeFrames[wakeFrames.Count - 1].At;
        float standing = wakeFrames.Where(f => f.At > end - 1f).Average(f => f.Head);
        float lying = wakeFrames.Where(f => f.At > 1.5f && f.Limp > 0f).Select(f => f.Head).DefaultIfEmpty(standing).Min();
        float stood = wakeFrames.Where(f => f.Head < lying + (standing - lying) * 0.9f).Select(f => f.At).DefaultIfEmpty(0f).Max();
        float open = wakeFrames.Where(f => f.Blinking || f.Closed > 0f).Select(f => f.At).DefaultIfEmpty(0f).Max();
        float awake = Mathf.Max(stood, open);
        Info("awake", $"lying at {lying:0.00}, standing at {standing:0.00}: stood up after {stood:0.00} s, eyes open after {open:0.00} s; {wakeSky}");
        Check("the scout got up from the beach", standing - lying > 0.5f, $"head {lying:0.00} -> {standing:0.00}");

        WakeFrame before = wakeFrames.Last(f => f.At <= awake);
        WakeFrame last = wakeFrames[wakeFrames.Count - 1];
        float litBefore = Lit(0f, awake);
        float firstHeat = wakeFrames.Where(f => f.Heat > 0f).Select(f => f.At).DefaultIfEmpty(-1f).First();
        string sun = MesaWakeAsked ? "23, the Mesa's own sun" : hotMode ? $"Hot Mode on ascent {Rules.Level}" : "23";
        Check($"the sun does not heat the scout until it has woken up and stands ({sun})", litBefore > 2f && before.Heat <= 0f,
            $"{before.Heat * 100f:0.000} heat before it was up at {awake:0.00} s, in {litBefore:0.0} s of direct sunlight; the first heat at {firstHeat:0.00} s");
        float rate = MesaWakeAsked ? A18_ExtremeWeather.MesaSunHeat : hotMode ? ChallengeModes.HotModeHeatPerSecond : A23_HotSun.HeatPerSecond;
        float from = awake + 0.5f;
        float gained = last.Heat - wakeFrames.Last(f => f.At <= from).Heat;
        float expected = Lit(from, end) * rate;
        Check($"once it stands the sun heats it at its full rate, within half a second ({sun})", expected > 0f && Mathf.Abs(gained - expected) <= expected * (MesaWakeAsked ? 0.2f : 0.15f),
            $"{gained * 100f:0.000} heat in {end - from:0.0} s (expected {expected * 100f:0.000})");
    }

    /// <summary>The Mesa's own midday sun reaches the scout: in its box, at full strength, nothing in between.</summary>
    private static bool InMesaSun(Character scout)
    {
        return Map.InMesa && InSunlight(scout) && DayNightManager.instance.sun.intensity >= 5f && MesaSuns().Any(b => b.Contains(scout.Center));
    }

    private static List<Bounds> MesaSuns()
    {
        return FindObjectsByType<HotSun>(FindObjectsSortMode.None).Select(s => new Bounds(s.transform.position, s.transform.localScale)).ToList();
    }

    /// <summary>The nearest level ground in the Mesa sun's box with nothing between it and the midday sun.</summary>
    private static Vector3? MesaSunSpot(Vector3 from)
    {
        List<Bounds> boxes = MesaSuns();
        Vector3 toSun = -DayNightManager.instance.sun.transform.forward;
        for (int ring = 0; ring <= 30; ring++)
        {
            int steps = Mathf.Max(1, ring * 6);
            for (int k = 0; k < steps; k++)
            {
                Vector3 top = from + Quaternion.Euler(0f, k * 360f / steps, 0f) * Vector3.forward * (ring * 5f) + Vector3.up * 60f;
                if (Physics.Raycast(top, Vector3.down, out RaycastHit ground, 120f, HelperFunctions.terrainMapMask) && Vector3.Angle(ground.normal, Vector3.up) <= 20f)
                {
                    Vector3 body = ground.point + Vector3.up * 1.2f;
                    if (boxes.Any(b => b.Contains(body)) && !GroundItems.InWater(ground.point)
                        && HelperFunctions.LineCheck(body + toSun * 1000f, body, HelperFunctions.LayerType.AllPhysical).transform == null)
                    {
                        return ground.point;
                    }
                }
            }
        }
        return null;
    }

    /// <summary>How long the sun shone on the waking scout between these moments.</summary>
    private float Lit(float from, float to)
    {
        float lit = 0f;
        for (int i = 1; i < wakeFrames.Count; i++)
        {
            if (wakeFrames[i].Sunlit && wakeFrames[i].At > from && wakeFrames[i].At <= to)
            {
                lit += wakeFrames[i].At - wakeFrames[i - 1].At;
            }
        }
        return lit;
    }
}
