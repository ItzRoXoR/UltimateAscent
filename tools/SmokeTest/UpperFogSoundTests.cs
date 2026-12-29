using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using BepInEx;
using Peak;
using Photon.Pun;
using UltimateAscent.Core;
using UltimateAscent.Features;
using UnityEngine;
using Zorro.Core;

namespace UltimateAscent.SmokeTest;

/// <summary>
/// The sound the Gloom's upper fog comes with (18; the user, 2026-12-25): the one the game's fog clears with ahead of the next
/// location, once a campfire is lit.
/// </summary>
internal sealed partial class Runner
{
    /// <summary>
    /// The campfire before the Gloom is lit as a scout does it, and what the game plays as its fog clears is noted. Then the
    /// upper fog comes by the clock: with that same sound, once, as it begins to close in. None as it goes, none twice at once,
    /// none on the stairs up to the Citadel, and one again back in the sleepy fog. Both are recorded as the scout hears them.
    /// </summary>
    private IEnumerator UpperFogSound()
    {
        if (Rules.Enabled(Lvl.AllWeather))
        {
            Info("the upper fog's sound is skipped", $"testing ascent {target} (from 25 on it takes turns with the storms: turns, strayfog)");
            yield break;
        }
        Character local = Local;
        int climbed = Ascents._currentAscent;
        float Phase() => (float)(Net.Clock % GloomUpperFog.Period);
        Action calm = CalmForMeasuring();
        Protect(true);
        bool running = true;
        List<float> comes = new List<float>();
        List<(float at, float reveal)> cleared = new List<(float, float)>();
        IEnumerator Watch()
        {
            float before = GloomUpperFog.Drawn;
            while (running)
            {
                yield return null;
                if (before <= 0f && GloomUpperFog.Drawn > 0f)
                {
                    comes.Add(Time.time);
                }
                before = GloomUpperFog.Drawn;
                OrbFogHandler fog = Singleton<OrbFogHandler>.Instance;
                if (fog != null && fog.sphere != null)
                {
                    cleared.Add((Time.time, fog.sphere.REVEAL_AMOUNT));
                }
                // Neither the big ghost nor the small ones meanwhile.
                GloomSpirits.Wait = 60f;
                if (GhostBallSpawner.Instance != null)
                {
                    GhostBallSpawner.Instance.tick = 0f;
                    if (GhostBallSpawner.Instance.currentGhostBall != null)
                    {
                        PhotonNetwork.Destroy(GhostBallSpawner.Instance.currentGhostBall.gameObject);
                    }
                }
            }
        }
        void On(int ascent)
        {
            Ascents._currentAscent = ascent;
            HostOptions.Invalidate();
        }
        void Anew()
        {
            comes.Clear();
            SoundsTimed.Heard.Clear();
        }
        List<(float at, string name)> Fogs() => SoundsTimed.Heard.Where(h => h.name.Contains("Fog")).Select(h => (h.at, h.name)).ToList();
        string Told(float from) => Fogs().Count == 0 ? "no fog's sound" : string.Join(", ", Fogs().Select(h => $"{h.name} at {h.at - from:0.00} s"));
        try
        {
            On(17);
            yield return UntilUp(local);
            MapHandler map = Singleton<MapHandler>.Instance;
            if (map.currentSegment < 2)
            {
                MapHandler.JumpToSegment(Segment.Alpine);
                yield return new WaitForSeconds(8f);
            }
            Campfire fire = map.currentSegment == 2 && map.segments[2].segmentCampfire != null ? map.segments[2].segmentCampfire.GetComponentInChildren<Campfire>(true) : null;
            if (fire == null)
            {
                Fail("the campfire before the Gloom", $"the climb at {map.currentSegment}");
                yield break;
            }
            yield return WarpOnto(fire.transform.position + Vector3.back * 1.6f + Vector3.up * 1.2f);
            yield return new WaitForSeconds(3f);
            StartCoroutine(Watch());

            // The game's own.
            SoundsTimed.Listening = true;
            Anew();
            ListenerRecorder recorder = ListenerRecorder.Attach();
            recorder.Begin();
            float lit = Time.time;
            Step("light the campfire before the Gloom", () => fire.Interact_CastFinished(local));
            // (Its fog has cleared: from nothing to all within 5 s.)
            bool Clear() => cleared.Count > 1 && cleared[cleared.Count - 1].reveal >= 1f && cleared.Any(c => c.at > lit + 1f && c.reveal > 0.02f && c.reveal < 0.98f);
            for (float until = Time.time + 45f; Time.time < until && !Clear();)
            {
                yield return null;
            }
            yield return new WaitForSeconds(1f);
            recorder.End(System.IO.Path.Combine(Paths.BepInExRootPath, "UltimateAscent.SmokeTest.fogsound-game.wav"));
            float began = cleared.Where(c => c.at > lit + 1f && c.reveal > 0.02f && c.reveal < 0.98f).Select(c => c.at).DefaultIfEmpty(-1f).First();
            List<(float at, string name)> own = Fogs().Where(h => h.at > began - 0.3f && h.at < began + 5f).ToList();
            string clearing = own.Count > 0 ? own[0].name : "";
            FogSphere[] spheres = FindObjectsByType<FogSphere>(FindObjectsInactive.Include, FindObjectsSortMode.None);
            Info("the game's fog after the campfire", $"{Told(lit)} after it was lit; it began to clear at {began - lit:0.00} s; its spheres: "
                + string.Join(", ", spheres.Select(s => $"{s.name} ({(s.gameObject.activeInHierarchy ? "on" : "off")}{(Singleton<OrbFogHandler>.Instance.sphere == s ? ", the one it moves" : "")}): {string.Join("+", s.fogReveal.Select(f => f.name))}")));
            Check("the game's fog clears with one sound of its own", own.Count == 1 && Map.InGloom, $"{clearing}, {own.Count} then; in the {Map.CurrentPlace}");
            if (own.Count != 1 || !Map.InGloom)
            {
                yield break;
            }

            // The upper fog's, by the clock.
            float surface = GloomUpperFog.SleepyFogTop;
            GloomStairs.Flight flight = StairsHere(surface);
            Vector3? low = flight != null ? BeforeTheStairs(flight, surface) : null, high = flight != null ? OnTheStairs(flight, surface + 3f) : null;
            if (low == null || high == null)
            {
                Fail("the stairs up to the Citadel, and the ground before them");
                yield break;
            }
            yield return WarpOnto(low.Value);
            On(18);
            for (float until = Time.time + 75f; Time.time < until && !(Phase() > 58.5f && GloomUpperFog.Drawn <= 0f);)
            {
                yield return null;
            }
            Anew();
            float listened = Time.time;
            recorder.Begin();
            yield return new WaitForSeconds(8.5f);
            recorder.End(System.IO.Path.Combine(Paths.BepInExRootPath, "UltimateAscent.SmokeTest.fogsound-upper.wav"));
            Check("the upper fog comes with that sound, once, as it begins to close in (18)", comes.Count == 1 && Fogs().Count == 1 && Fogs()[0].name == clearing && Mathf.Abs(Fogs()[0].at - comes[0]) < 0.05f && GloomUpperFog.Drawn >= 1f,
                $"it came {comes.Count} time(s), at {(comes.Count > 0 ? comes[0] - listened : -1f):0.00} s; {Told(listened)}; {Phase():0.0} s into the minute {GloomUpperFog.Drawn:0.00} of it");

            // As it goes; as it comes again; gone and back at once.
            Anew();
            GloomUpperFog.ForTests = false;
            yield return new WaitForSeconds(GloomUpperFog.FadeSeconds + 1f);
            int going = Fogs().Count;
            float left = GloomUpperFog.Drawn;
            GloomUpperFog.ForTests = true;
            yield return new WaitForSeconds(0.15f);
            int again = Fogs().Count;
            GloomUpperFog.ForTests = false;
            yield return new WaitForSeconds(0.4f);
            float blink = GloomUpperFog.Drawn;
            GloomUpperFog.ForTests = true;
            yield return new WaitForSeconds(GloomUpperFog.FadeSeconds + 0.5f);
            Check("none as it goes, one as it comes again, and never two at once (18)", going == 0 && left <= 0f && again == 1 && blink <= 0f && comes.Count == 2 && Fogs().Count == 1 && GloomUpperFog.Drawn >= 1f,
                $"as it went {going}, as it came again {again}, gone for a moment and back {Fogs().Count - again} more; it came {comes.Count} times");

            // On the stairs, and back.
            yield return new WaitForSeconds(3f);
            Anew();
            yield return WarpOnto(high.Value);
            yield return new WaitForSeconds(GloomUpperFog.FadeSeconds + 0.5f);
            GloomUpperFog.ForTests = false;
            yield return new WaitForSeconds(0.3f);
            GloomUpperFog.ForTests = true;
            yield return new WaitForSeconds(1f);
            bool reached = GloomStairs.Reached(local);
            int above = Fogs().Count;
            yield return WarpOnto(low.Value);
            yield return new WaitForSeconds(GloomUpperFog.FadeSeconds + 0.5f);
            Check("on the stairs up to the Citadel it is not heard either, back in the sleepy fog it is (18)", reached && above == 0 && Fogs().Count == 1 && comes.Count == 1 && GloomUpperFog.Drawn >= 1f,
                $"on the stairs {reached}: {above}; back in the fog {Fogs().Count}, {GloomUpperFog.Drawn:0.00} of it");
            GloomUpperFog.ForTests = null;
        }
        finally
        {
            running = false;
            SoundsTimed.Listening = false;
            GloomUpperFog.ForTests = null;
            GloomSpirits.Wait = 60f;
            Ascents._currentAscent = climbed;
            HostOptions.Invalidate();
            Protect(true);
            calm();
        }
        yield return UntilUp(local);
    }
}
