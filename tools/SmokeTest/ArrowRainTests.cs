using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using Photon.Pun;
using TMPro;
using UltimateAscent.Core;
using UltimateAscent.Features;
using UnityEngine;
using Object = UnityEngine.Object;

namespace UltimateAscent.SmokeTest;

/// <summary>The rain of arrows on the Citadel's outside (18).</summary>
internal sealed partial class Runner
{
    /// <summary>Every arrow the rain lets go, as it was worked out.</summary>
    [HarmonyPatch(typeof(RainArrows), nameof(RainArrows.Launch))]
    private static class RainLaunches
    {
        internal struct One
        {
            internal Vector3 from;
            internal float sets;
            internal float down;
            internal bool lands;
            internal bool moving;
            internal int wave;
            internal float head;
        }

        internal static readonly List<One> All = new List<One>();

        private static void Prefix(Vector3 from, float sets, float down, bool lands, Transform on) =>
            All.Add(new One { from = from, sets = sets, down = down, lands = lands, moving = on != null, wave = ArrowRain.WavesFallen, head = Character.localCharacter != null ? Character.localCharacter.Head.y : 0f });
    }

    /// <summary>How often the player was told of a rain, and when last.</summary>
    [HarmonyPatch(typeof(Announcement), nameof(Announcement.Show))]
    private static class RainTold
    {
        internal static int Times;
        internal static float At;

        private static void Postfix()
        {
            Times++;
            At = Time.time;
        }
    }

    /// <summary>What each part of the rain takes on the processor.</summary>
    private static class RainTimes
    {
        internal static readonly Dictionary<string, (int calls, double total, double worst)> Of = new Dictionary<string, (int, double, double)>();

        internal static Harmony Watch()
        {
            Of.Clear();
            Harmony harmony = new Harmony("UltimateAscent.SmokeTest.rain");
            HarmonyMethod before = new HarmonyMethod(typeof(RainTimes), nameof(Before)), after = new HarmonyMethod(typeof(RainTimes), nameof(After));
            foreach ((Type type, string names) in new[] { (typeof(ArrowRain), "Gather LookUp SetOff Fly Meet Sound"), (typeof(RainArrows), "Tick LayDown MakeBundle MakeQuiver PutAway"), (typeof(Announcement), "Show") })
            {
                foreach (string name in names.Split(' '))
                {
                    MethodInfo method = AccessTools.Method(type, name);
                    if (method != null)
                    {
                        harmony.Patch(method, before, after);
                    }
                }
            }
            return harmony;
        }

        private static void Before(out long __state) => __state = System.Diagnostics.Stopwatch.GetTimestamp();

        private static void After(MethodBase __originalMethod, long __state)
        {
            double took = (System.Diagnostics.Stopwatch.GetTimestamp() - __state) * 1000.0 / System.Diagnostics.Stopwatch.Frequency;
            (int calls, double total, double worst) = Of.TryGetValue(__originalMethod.Name, out (int, double, double) had) ? had : default;
            Of[__originalMethod.Name] = (calls + 1, total + took, Math.Max(worst, took));
        }

        internal static string Told() => string.Join(", ", Of.OrderByDescending(o => o.Value.total).Select(o => $"{o.Key} x{o.Value.calls} {o.Value.total / o.Value.calls:0.000} ms (worst {o.Value.worst:0.0})"));
    }

    /// <summary>The player's own camera held in one place, whatever happens to the scout.</summary>
    [DefaultExecutionOrder(32500)]
    private sealed class FixedEye : MonoBehaviour
    {
        internal Vector3 At;
        internal Vector3 To;

        /// <summary>How many degrees high the view is, if not as the game has it.</summary>
        internal float High;

        private void LateUpdate()
        {
            if (MainCamera.instance != null)
            {
                if (High > 0f)
                {
                    MainCamera.instance.cam.fieldOfView = High;
                }
                // (Never quite still, as in play: what follows the camera moves in every frame.)
                MainCamera.instance.transform.SetPositionAndRotation(At + Vector3.up * (0.004f * Mathf.Sin(Time.time * 5f)), Quaternion.LookRotation(To - At));
            }
        }
    }

    private sealed class RainSeen
    {
        internal int hits;
        internal int stuck;
        internal float bar;
        internal int first;
        internal int last;
        internal int lying;
        internal double cleared;
        internal double meanMs;
        internal double worstMs;
        internal float moved;
        internal bool climbing;
    }

    /// <summary>"-Only rainevery" (18, a map with the Citadel): the first rain, and how long after it the next one is announced, in real time.</summary>
    private IEnumerator ArrowRainEvery()
    {
        bool there = false;
        yield return ToTheCitadel(t => there = t);
        LavaRising fog = LavaRising.ALL_LAVA.FirstOrDefault(l => l != null && l.risingFieldType == LavaRising.RisingFieldType.Gloom && l.requiredSegment == Map.CurrentSegment);
        if (!there || fog == null || !Rules.Enabled(Lvl.ExtremeWeather))
        {
            Info("how often it rains arrows is skipped", $"Citadel {there}, fog {fog != null}, ascent {Rules.Level}");
            yield break;
        }
        Protect(true);
        List<Vector3> open = new List<Vector3>();
        yield return OpenSpots(OwnTrees.Above(fog.transform).Find("Central Tower Exit").position, 1, 8f, open);
        if (open.Count == 0)
        {
            Fail("a spot in the open for the arrow rain", "none found");
            yield break;
        }
        bool holding = true;
        IEnumerator Hold()
        {
            while (holding && fog != null)
            {
                // The fog stays at the bottom, and no arrow in the scout: they add up.
                fog.timeTraveled = Mathf.Min(fog.timeTraveled, 1f);
                Local.refs.afflictions.RemoveAllThorns();
                yield return null;
            }
        }
        StartCoroutine(Hold());
        try
        {
            RainTold.Times = 0;
            RainLaunches.All.Clear();
            yield return WarpOnto(open[0] + Vector3.up * 1.2f);
            float[] told = new float[2], first = new float[2], last = new float[2];
            for (int i = 0; i < 2; i++)
            {
                for (float until = Time.time + (i == 0 ? 90f : 100f); Time.time < until && RainTold.Times <= i;)
                {
                    yield return null;
                }
                told[i] = RainTold.At;
                if (RainTold.Times <= i)
                {
                    Fail("the rain of arrows comes", $"number {i + 1} is not announced");
                    yield break;
                }
                RainLaunches.All.Clear();
                yield return new WaitForSeconds(ArrowRain.Warning + ArrowRain.Seconds + 2f);
                first[i] = RainLaunches.All.Count > 0 ? RainLaunches.All.Min(one => one.sets) - told[i] : float.NaN;
                // (Those that miss the ledge fall on, up to 40 m under the scout.)
                last[i] = RainLaunches.All.Count > 0 ? RainLaunches.All.Max(one => one.sets + Mathf.Min(one.down, ArrowRain.Highest) / ArrowRain.Speed) - told[i] : float.NaN;
            }
            Check("it rains arrows every 55 s, from one announcement to the next; 3 s after each the first arrow sets off, by 11 s the last is down to where the scout is (18)",
                Mathf.Abs(told[1] - told[0] - 55f) < 0.15f && first.All(s => s > 2.8f && s < 3.4f) && last.All(s => s > 8f && s < 11.3f),
                $"the second {told[1] - told[0]:0.00} s after the first; first arrows after {first[0]:0.00} and {first[1]:0.00} s, the last down after {last[0]:0.00} and {last[1]:0.00} s, so {told[1] - told[0] - last[0]:0.0} s between a rain's end and the next announcement");
        }
        finally
        {
            holding = false;
        }
    }

    /// <summary>
    /// "-Only arrowrain" (18, a map with the Citadel): in the ring round the tower the fog begins to rise; 30-45 s later the first rain is
    /// announced in the arrows' colour with trumpets, and 3 s after that it falls, for 8 s, and is gone without a trace. How it
    /// falls: in 14 waves, no section in two that follow one another, out of the air 50 m over the head, through nothing solid, and never
    /// inside the tower. What it does to a scout: standing in the ring, hanging on a wall there, under a rock or a floor high over them.
    /// How many places are open to it. What it costs, by turns with and without. That it is over once the scout is in the top room.
    /// With "fanfare" asked for too only its announcement: 1.5 times as loud, as it comes out of the game, as that of the fog before it.
    /// </summary>
    private IEnumerator ArrowRainCheck()
    {
        bool there = false;
        yield return ToTheCitadel(t => there = t);
        LavaRising fog = LavaRising.ALL_LAVA.FirstOrDefault(l => l != null && l.risingFieldType == LavaRising.RisingFieldType.Gloom && l.requiredSegment == Map.CurrentSegment);
        if (!there || fog == null || !Rules.Enabled(Lvl.ExtremeWeather))
        {
            Info("the arrow rain check is skipped", $"Citadel {there}, fog {fog != null}, ascent {Rules.Level}");
            yield break;
        }
        const float End = ArrowRain.Warning + ArrowRain.Seconds;
        Character local = Local;
        Protect(true);
        int mask = HelperFunctions.terrainMapMask, solid = LayerMask.GetMask("Terrain", "Map", "Default");
        Vector3 axis = OwnTrees.Above(fog.transform).Find("Central Tower Exit").position;
        float FromAxis(Vector3 p) => new Vector2(p.x - axis.x, p.z - axis.z).magnitude;
        System.Random dice = new System.Random(11);
        System.Diagnostics.Stopwatch slice = System.Diagnostics.Stopwatch.StartNew();
        ArrowShooter[] traps = FindObjectsByType<ArrowShooter>(FindObjectsSortMode.None).Where(t => t != null && t.isActiveAndEnabled).ToArray();
        List<Vector3> dangers = FindObjectsByType<Peak.SpikeTrap>(FindObjectsSortMode.None).Select(s => s.transform.position)
            .Concat(FindObjectsByType<Peak.SpikeRoller>(FindObjectsSortMode.None).Select(s => s.transform.position))
            .Concat(FindObjectsByType<SwingingAxe>(FindObjectsSortMode.None).Select(s => s.transform.position))
            .Concat(FindObjectsByType<Peak.MovingSawBlade>(FindObjectsSortMode.None).Select(s => s.transform.position)).ToList();
        Info("a trap's shot", string.Join(", ", traps[0].shotSFX.Where(s => s != null).Select(s => $"{s.name}: volume {s.settings.volume}, heard {s.settings.range} m, blend {s.settings.spatialBlend}")));

        // Spots for the scout: the ground (or wall), of the kind asked for; the best of many.
        IEnumerator FindSpots(string zone, float near, float far, bool climbing, bool roofed, int wanted, List<RaycastHit> into)
        {
            List<(float open, RaycastHit on)> found = new List<(float, RaycastHit)>();
            for (int tries = 0; tries < 30000 && found.Count < 40; tries++)
            {
                if (slice.ElapsedMilliseconds > 12)
                {
                    yield return null;
                    slice.Restart();
                }
                float r = Mathf.Sqrt(Mathf.Lerp(near * near, far * far, (float)dice.NextDouble()));
                Vector3 p = new Vector3(axis.x, 830f + (float)dice.NextDouble() * 270f, axis.z) + Quaternion.Euler(0f, (float)dice.NextDouble() * 360f, 0f) * Vector3.forward * r;
                if (Physics.CheckSphere(p, 0.4f, mask, QueryTriggerInteraction.Ignore))
                {
                    continue;
                }
                Vector3 side = Quaternion.Euler(0f, (float)dice.NextDouble() * 360f, 0f) * Vector3.forward;
                if (!Physics.Raycast(p, climbing ? side : Vector3.down, out RaycastHit on, climbing ? 10f : 25f, mask, QueryTriggerInteraction.Ignore) || (climbing ? Mathf.Abs(on.normal.y) > 0.25f : on.normal.y < 0.97f)
                    || dangers.Any(d => Vector3.Distance(d, on.point) < 12f)
                    || traps.Any(t => Vector3.Dot(on.point + Vector3.up - t.pos, t.forward) is float ahead && ahead > 0f && ahead < 80f && Vector3.Distance(on.point + Vector3.up, t.pos + t.forward * ahead) < 2.5f))
                {
                    continue;
                }
                Vector3 head = climbing ? on.point + on.normal * 0.45f + Vector3.up * 0.5f : on.point + Vector3.up * 1.7f;
                if (Physics.CheckSphere(head, 0.25f, mask, QueryTriggerInteraction.Ignore) || Physics.Linecast(climbing ? p : on.point + Vector3.up * 0.1f, head, mask, QueryTriggerInteraction.Ignore))
                {
                    continue;
                }
                int covered = 0, open = 0, floor = 0, all = 0;
                float wide = roofed ? 0.9f : climbing ? 0.4f : 4f, gap = wide / 4f, high = 0f;
                for (float x = -wide; x <= wide + 0.01f; x += gap)
                {
                    for (float z = -wide; z <= wide + 0.01f; z += gap)
                    {
                        Vector3 over = head + new Vector3(x, 0f, z);
                        if (x * x + z * z > wide * wide + 0.01f)
                        {
                            continue;
                        }
                        all++;
                        if (Physics.Linecast(head, over, mask, QueryTriggerInteraction.Ignore))
                        {
                            continue;
                        }
                        float room = Physics.Raycast(over, Vector3.up, out RaycastHit roof, 50f, mask, QueryTriggerInteraction.Ignore) ? roof.distance : 50f;
                        covered += room > 6f && room < 45f ? 1 : 0;
                        open += room < 49.5f ? 0 : 1;
                        high += room / 50f;
                        floor += climbing || Physics.Raycast(over, Vector3.down, 2.2f, mask, QueryTriggerInteraction.Ignore) ? 1 : 0;
                    }
                }
                if (roofed ? covered > all * 0.99f : open > all * 0.7f)
                {
                    found.Add((roofed ? high / all : (open + floor) / (2f * all), on));
                }
            }
            into.AddRange(found.OrderByDescending(f => f.open).Take(wanted).Select(f => f.on));
            Info($"spots for the rain, {zone}", $"{found.Count} found; {string.Join("; ", into.Select(s => $"{s.point:F1}, {FromAxis(s.point):0} m from the axis"))}");
        }

        // How many of the places a scout can be in are open to it.
        IEnumerator Exposed(string zone, float near, float far, bool climbing)
        {
            int places = 0, open = 0, partly = 0;
            int[] clearTo = new int[4];
            for (int tries = 0; tries < 20000 && places < 500; tries++)
            {
                if (slice.ElapsedMilliseconds > 12)
                {
                    yield return null;
                    slice.Restart();
                }
                float r = Mathf.Sqrt(Mathf.Lerp(near * near, far * far, (float)dice.NextDouble()));
                Vector3 p = new Vector3(axis.x, 810f + (float)dice.NextDouble() * 330f, axis.z) + Quaternion.Euler(0f, (float)dice.NextDouble() * 360f, 0f) * Vector3.forward * r;
                Vector3 side = Quaternion.Euler(0f, (float)dice.NextDouble() * 360f, 0f) * Vector3.forward;
                if (Physics.CheckSphere(p, 0.4f, mask, QueryTriggerInteraction.Ignore)
                    || !Physics.Raycast(p, climbing ? side : Vector3.down, out RaycastHit on, climbing ? 10f : 25f, mask, QueryTriggerInteraction.Ignore) || (climbing ? Mathf.Abs(on.normal.y) > 0.5f : on.normal.y < 0.7f))
                {
                    continue;
                }
                Vector3 head = climbing ? on.point + on.normal * 0.45f + Vector3.up * 0.5f : on.point + Vector3.up * 1.7f;
                if (Physics.CheckSphere(head, 0.25f, mask, QueryTriggerInteraction.Ignore) || Physics.Linecast(climbing ? p : on.point + Vector3.up * 0.1f, head, mask, QueryTriggerInteraction.Ignore))
                {
                    continue;
                }
                Vector3 across = climbing ? Vector3.Cross(Vector3.up, on.normal).normalized : Vector3.right, away = climbing ? Vector3.ProjectOnPlane(on.normal, Vector3.up).normalized : Vector3.forward;
                int clear = 0;
                foreach (Vector3 off in new[] { Vector3.zero, across * 0.3f, across * -0.3f, away * 0.3f, away * -0.2f })
                {
                    clear += Physics.Raycast(head + off, Vector3.up, 50f, mask, QueryTriggerInteraction.Ignore) || Physics.Raycast(head + off + Vector3.up * 50f, Vector3.down, 49.5f, mask, QueryTriggerInteraction.Ignore) ? 0 : 1;
                }
                float room = Physics.Raycast(head, Vector3.up, out RaycastHit over, 50f, mask, QueryTriggerInteraction.Ignore) ? over.distance : 50f;
                for (int i = 0; i < clearTo.Length; i++)
                {
                    clearTo[i] += room >= 20f + i * 10f ? 1 : 0;
                }
                places++;
                open += clear == 5 ? 1 : 0;
                partly += clear > 0 ? 1 : 0;
            }
            Info($"open to the rain, {zone}", $"of {places} places {open * 100f / places:0}% wholly, {partly * 100f / places:0}% at least in part; nothing over the head for 20/30/40/50 m: {string.Join("/", clearTo.Select(n => $"{n * 100f / places:0}%"))}");
        }

        List<RaycastHit> ring = new List<RaycastHit>(), walls = new List<RaycastHit>(), roofs = new List<RaycastHit>();
        // (Wholly open ones, apart from each other: beside one of the first choice a beam sheltered half of the scout.)
        List<Vector3> inTheOpen = new List<Vector3>();
        yield return OpenSpots(axis, 2, 8f, inTheOpen);
        ring.AddRange(inTheOpen.Select(spot => new RaycastHit { point = spot, normal = Vector3.up }));
        bool wordsOnly = AskedFor("fanfare");
        if (!wordsOnly)
        {
            yield return FindSpots("in the ring, on a wall", 20f, 38f, true, false, 2, walls);
            yield return FindSpots("in the ring, under something 6-45 m up", 21f, 37f, false, true, 1, roofs);
            yield return Exposed("standing in the ring", 20f, 38.5f, false);
            yield return Exposed("hanging on a wall of the ring", 20f, 38.5f, true);
            yield return Exposed("standing past the outer wall", 42f, 75f, false);
        }
        if (ring.Count == 0)
        {
            Fail("spots for the arrow rain", "none found");
            yield break;
        }
        MethodInfo outside = AccessTools.Method(typeof(ArrowRain), "Outside");
        bool Rains(float x, float z, float level) => (bool)outside.Invoke(null, new object[] { x, z, level, 0f });

        ThornOnMe[] Stuck() => local.refs.afflictions.physicalThorns.Where(t => t != null && t.isArrow && t.stuckIn).ToArray();
        float Bar() => local.refs.afflictions.GetCurrentStatus(CharacterAfflictions.STATUSTYPE.Arrow) * 100f;
        // The scout keeps no more arrows than that (locked statuses do not keep arrows out, and they add up over the rains).
        int bears = 2;
        bool holding = true;
        IEnumerator Hold()
        {
            while (holding && fog != null)
            {
                // The fog stays at the bottom: nothing here is about it.
                fog.timeTraveled = Mathf.Min(fog.timeTraveled, 1f);
                local.data.currentStamina = 1f;
                if (Stuck().Length > bears)
                {
                    local.refs.afflictions.RemoveAllThorns();
                }
                yield return null;
            }
        }
        Coroutine held = StartCoroutine(Hold());
        GameObject eye = new GameObject("UltimateAscentFixedEye");
        FixedEye look = eye.AddComponent<FixedEye>();
        look.enabled = false;
        float savedEvery = ArrowRain.Every;
        int savedRate = Application.targetFrameRate, savedSync = QualitySettings.vSyncCount;
        List<GameObject> extra = new List<GameObject>();
        Harmony times = RainTimes.Watch();
        try
        {
            RainLaunches.All.Clear();
            RainTold.Times = 0;
            ListenerRecorder recorder = wordsOnly ? ListenerRecorder.Attach() : null;
            if (wordsOnly)
            {
                StartCoroutine(Hush());
            }
            yield return WarpOnto(ring[0].point + Vector3.up * 1.2f);
            for (float until = Time.time + 50f; Time.time < until && !GUIManager.instance.gloomRises.activeSelf;)
            {
                yield return null;
            }
            float fogAt = Time.time;
            Info("the fog is announced", $"{GUIManager.instance.gloomRises.activeSelf}; the scout at {local.Center:F1}; {RainArrows.Quivers} quivers, ready {RainArrows.Ready}; so far {RainTimes.Told()}");
            if (wordsOnly)
            {
                // (The gloom's own words are without their sound by now: FanfareCheck has heard it.)
                yield return new WaitForSeconds(9f);
                recorder.Begin();
            }
            Check("it can rain round the tower and out past its outer walls, but not in the tower nor in the entrance corridor (18)",
                Rains(0f, -30f, 807f) && Rains(25f, 10f, 950f) && Rains(0f, -60f, 880f) && !Rains(0f, -57f, 807f) && !Rains(0f, -40f, 807f) && !Rains(10f, 0f, 900f) && !Rains(12f, 14f, 1100f),
                $"ring {Rains(0f, -30f, 807f)}/{Rains(25f, 10f, 950f)}, past the wall {Rains(0f, -60f, 880f)}, corridor {Rains(0f, -57f, 807f)}/{Rains(0f, -40f, 807f)}, tower {Rains(10f, 0f, 900f)}/{Rains(12f, 14f, 1100f)}");

            // How big the scout is from above, as they are (4 cm a cell).
            const int Half = 32;
            bool[,] Shape(out float area)
            {
                bool[,] shape = new bool[Half * 2 + 1, Half * 2 + 1];
                int cells = 0;
                Vector3 c = local.Center;
                for (int x = -Half; x <= Half; x++)
                {
                    for (int z = -Half; z <= Half; z++)
                    {
                        if (Physics.Raycast(new Vector3(c.x + x * 0.04f, c.y + 2.5f, c.z + z * 0.04f), Vector3.down, out RaycastHit on, 5f, LayerMask.GetMask("Character"), QueryTriggerInteraction.Ignore)
                            && CharacterRagdoll.TryGetCharacterFromCollider(on.collider, out Character who) && who == local)
                        {
                            shape[x + Half, z + Half] = true;
                            cells++;
                        }
                    }
                }
                area = cells * 0.0016f;
                return shape;
            }
            yield return new WaitForSeconds(1f);
            bool[,] standing = Shape(out float size);
            Info("a scout from above, standing", $"{size:0.00} m2; {local.Center.y - ring[0].point.y:0.00} m from the ground to their middle");

            for (float until = Time.time + 60f; Time.time < until && RainTold.Times == 0;)
            {
                yield return null;
            }
            float rainAt = RainTold.At;
            Check("the first rain of arrows is announced 30-45 s after the fog (18)", RainTold.Times == 1 && rainAt - fogAt >= 29.9f && rainAt - fogAt <= 45.3f && RainLaunches.All.Count == 0,
                $"{rainAt - fogAt:0.00} s; told {RainTold.Times} time(s); {RainLaunches.All.Count} arrows so far");

            // The words: the colour of each letter as it is drawn, and the sound.
            yield return new WaitForSeconds(0.5f);
            GameObject shown = Announcement.shown;
            TMP_Text words = shown != null ? shown.GetComponentInChildren<TMP_Text>(true) : null;
            List<Color32> letters = new List<Color32>();
            if (words != null)
            {
                for (int i = 0; i < words.textInfo.characterCount; i++)
                {
                    TMP_CharacterInfo letter = words.textInfo.characterInfo[i];
                    if (letter.isVisible)
                    {
                        letters.Add(words.textInfo.meshInfo[letter.materialReferenceIndex].colors32[letter.vertexIndex]);
                    }
                }
            }
            AudioSource own = Announcement.LastSound;
            Check("it is announced like the fog, in the colour of the arrows on the stamina bar, and with trumpets (18)",
                words != null && letters.Count > 0 && letters.All(c => c.r == 0xD1 && c.g == 0xA0 && c.b == 0x72) && own != null && own.isPlaying && own.clip != null && own.clip.name == "UltimateAscent Fanfare",
                $"'{(words != null ? words.text : "-")}', {letters.Count} letters in {string.Join(", ", letters.Distinct().Select(c => $"#{c.r:X2}{c.g:X2}{c.b:X2}{c.a:X2}"))}; sound '{(own != null && own.clip != null ? own.clip.name : "-")}' playing {own != null && own.isPlaying}, volume {(own != null ? own.volume : 0f)}");

            if (wordsOnly)
            {
                Screenshot("fanfare-announced");
                yield return new WaitForSeconds(2.8f);
                recorder.End(LoudnessFile("played-arrows-rain-down"));
                Heard trumpets = Heard.Of(LoudnessFile("played-arrows-rain-down"));
                Check("in play its trumpets are 1.5 times as loud to the ear as the announcement of the gloom (18)", gloomHeard != null && gloomHeard.Loudest > -60f && Mathf.Abs(trumpets.Loudest - gloomHeard.Loudest - Louder) < AsLoud,
                    $"the gloom's {gloomHeard}; the trumpets {trumpets}, volume {(own != null ? own.volume : 0f):0.000}");
                Check("and the arrows still fall 3 s after it (18)", RainLaunches.All.Count > 0, $"{RainLaunches.All.Count} have set off {Time.time - rainAt:0.0} s after it");
                yield break;
            }

            // The rest of the first rain, on the scout as they are in a climb.
            Protect(false);
            local.refs.afflictions.RemoveAllThorns();
            IEnumerator Rest(RainSeen seen)
            {
                Vector3 stood = local.Center;
                int hits = ArrowRain.Hits;
                List<double> took = new List<double>();
                while (ArrowRain.Into < End)
                {
                    yield return null;
                    if (ArrowRain.Into > ArrowRain.Warning)
                    {
                        took.Add(ArrowRain.Milliseconds);
                    }
                    seen.lying = Mathf.Max(seen.lying, RainArrows.Lying);
                }
                seen.hits = ArrowRain.Hits - hits;
                seen.stuck = Stuck().Length;
                seen.bar = Bar();
                seen.moved = Vector3.Distance(stood, local.Center);
                seen.climbing = local.data.isClimbing;
                seen.meanMs = took.DefaultIfEmpty(0.0).Average();
                seen.worstMs = took.DefaultIfEmpty(0.0).Max();
                for (float until = Time.time + 6f; Time.time < until && (RainArrows.Lying > 0 || RainArrows.Riding > 0 || RainArrows.Out.Count > 0 || RainArrows.Bundles > 0);)
                {
                    yield return null;
                }
                seen.cleared = ArrowRain.Into - ArrowRain.Warning;
                seen.last = RainLaunches.All.Count;
            }
            // The next whole rain.
            IEnumerator Next(RainSeen seen)
            {
                int told = RainTold.Times;
                for (float until = Time.time + ArrowRain.Every + 5f; Time.time < until && RainTold.Times == told;)
                {
                    yield return null;
                }
                local.refs.afflictions.RemoveAllThorns();
                seen.first = RainLaunches.All.Count;
                yield return Rest(seen);
            }

            // Pictures while it falls: across the floor, up, and some of the traps' own arrows put beside those of the rain.
            IEnumerator Look(string where, Vector3 floor, Vector3 toward)
            {
                look.At = floor - toward * 3f + Vector3.up * 1.7f;
                look.To = floor + toward * 3f + Vector3.up * 1.2f;
                look.enabled = true;
                while (ArrowRain.Into < ArrowRain.Warning + 4.5f)
                {
                    yield return null;
                }
                Screenshot($"arrowrain-{where}");
                yield return new WaitForSeconds(0.2f);
                look.To = floor + toward * 3f + Vector3.up * 11f;
                yield return new WaitForSeconds(0.2f);
                Screenshot($"arrowrain-{where}-up");
                yield return new WaitForSeconds(0.2f);
                look.To = floor + toward * 3f + Vector3.up * 1.2f;
                GameObject arrow = traps[0].arrowPrefab;
                for (int i = 0; i < 4; i++)
                {
                    Vector3 spot = floor + Vector3.Cross(Vector3.up, toward) * (i - 1.5f) * 0.8f;
                    if (Physics.Raycast(spot + Vector3.up * 1.5f, Vector3.down, out RaycastHit g, 4f, mask, QueryTriggerInteraction.Ignore))
                    {
                        extra.Add(Object.Instantiate(arrow, g.point, Quaternion.LookRotation(Vector3.down, toward)));
                    }
                }
                while (ArrowRain.Into < End - 0.5f)
                {
                    yield return null;
                }
                Screenshot($"arrowrain-{where}-end");
                yield return new WaitForSeconds(0.2f);
                Info($"the picture of the rain {where}", $"at {floor:F1}; {RainArrows.Lying} arrows lying in {RainArrows.Bundles} models, {RainArrows.Out.Count} quivers out of {RainArrows.Quivers}, {RainArrows.Riding} in things that move; 4 of the traps' own put across the middle");
                foreach (GameObject g in extra)
                {
                    Destroy(g);
                }
                extra.Clear();
                look.enabled = false;
            }
            // The way with the most floor and air from a spot.
            Vector3 Widest(Vector3 floor)
            {
                Vector3 best = Vector3.forward;
                float most = -1f;
                for (int a = 0; a < 24; a++)
                {
                    Vector3 dir = Quaternion.Euler(0f, a * 15f, 0f) * Vector3.forward;
                    float far = (Physics.Raycast(floor + Vector3.up * 1.5f, dir, out RaycastHit wall, 30f, mask, QueryTriggerInteraction.Ignore) ? wall.distance : 30f)
                        + (Physics.Raycast(floor + Vector3.up * 1.5f, -dir, out wall, 4f, mask, QueryTriggerInteraction.Ignore) ? wall.distance * 3f : 12f);
                    if (far > most)
                    {
                        most = far;
                        best = dir;
                    }
                }
                return best;
            }

            RainSeen one = new RainSeen();
            bears = 5;
            StartCoroutine(Look("ring", ring[0].point, Widest(ring[0].point)));
            yield return Rest(one);
            float began = RainLaunches.All.Count > 0 ? RainLaunches.All.Min(a => a.sets) - rainAt : -1f, ended = RainLaunches.All.Count > 0 ? RainLaunches.All.Max(a => a.sets) - rainAt : -1f;
            Check("the first arrows set off 3 s after it is announced, the last ones so that they are down 8 s later (18)", began >= 2.95f && began < 3.3f && ended + ArrowRain.Highest / ArrowRain.Speed <= End + 0.1f,
                $"they set off from {began:0.00} to {ended:0.00} s after it");
            Check("an arrow of the rain takes 15 of the bar, as a trap's does from 17 on (18)", one.stuck > 0 && Mathf.Abs(one.bar - 15f * one.stuck) < 0.5f, $"the first rain's end: hit {one.hits} time(s), {one.stuck} arrows in the scout, {one.bar:0.#} on the bar; moved {one.moved:0.00} m");
            Check("the rain is gone without a trace 1.5 s after its 8 s, but for the arrows in the scout (18)", one.cleared < 10.0 && RainArrows.Lying == 0 && Stuck().Length == one.stuck,
                $"at most {one.lying} arrows lay about; none left {one.cleared:0.0} s after it began; {Stuck().Length} still in the scout");
            Protect(true);
            bears = 2;
            local.refs.afflictions.RemoveAllThorns();

            // From now on one follows the other.
            ArrowRain.Every = 13.5f;

            // How a rain falls (its arrows as they were worked out).
            void How(string where, RainSeen seen)
            {
                List<RainLaunches.One> fell = RainLaunches.All.Skip(seen.first).Take(seen.last - seen.first).ToList();
                List<IGrouping<int, RainLaunches.One>> waves = fell.GroupBy(a => a.wave).OrderBy(g => g.Key).ToList();
                (int, int) SectionOf(RainLaunches.One a) => (Mathf.FloorToInt(a.from.x / ArrowRain.Section), Mathf.FloorToInt(a.from.z / ArrowRain.Section));
                int twice = 0;
                for (int w = 1; w < waves.Count; w++)
                {
                    twice += waves[w].Select(SectionOf).Distinct().Intersect(waves[w - 1].Select(SectionOf)).Count();
                }
                int sections = fell.Select(SectionOf).Distinct().Count(), through = 0, offGround = 0, under = 0, looked = 0, low = 0;
                List<string> odd = new List<string>();
                foreach (RainLaunches.One a in fell.OrderBy(_ => dice.Next()).Take(600))
                {
                    looked++;
                    low += a.from.y < a.head + ArrowRain.Highest - 1.5f ? 1 : 0;
                    // (What moves may have been elsewhere then.)
                    bool Counts(RaycastHit h) => h.rigidbody == null && !Map.IsFogWall(h.collider);
                    RaycastHit[] way = Physics.RaycastAll(a.from, Vector3.down, a.down - 0.06f, solid, QueryTriggerInteraction.Ignore).Where(Counts).ToArray();
                    if (way.Length > 0 && !a.moving)
                    {
                        through++;
                        odd.Add($"through {way[0].collider.name} at {way[0].point:F1}");
                    }
                    if (a.lands && !a.moving && !Physics.RaycastAll(a.from + Vector3.down * (a.down - 0.3f), Vector3.down, 0.4f, solid, QueryTriggerInteraction.Ignore).Any(h => Counts(h) && Mathf.Abs(h.distance - 0.3f) < 0.05f))
                    {
                        offGround++;
                        odd.Add($"nothing at its end {(a.from + Vector3.down * a.down):F1}");
                    }
                    RaycastHit[] back = Physics.RaycastAll(a.from + Vector3.down * (a.down - 0.05f), Vector3.up, a.down - 0.05f, solid, QueryTriggerInteraction.Ignore).Where(Counts).ToArray();
                    if (back.Length > 0 && !a.moving)
                    {
                        under++;
                        odd.Add($"out of the underside of {back[0].collider.name} at {back[0].point:F1}");
                    }
                }
                List<float> flights = fell.Select(a => a.down).OrderBy(d => d).ToList();
                Check($"the rain {where}: 14 waves, no section in two that follow one another, each arrow out of the air 50 m over the head, through nothing solid (18)",
                    waves.Count == ArrowRain.Waves && twice == 0 && low == 0 && through + under <= looked / 200 && offGround <= looked / 100,
                    $"{fell.Count} arrows in {waves.Count} waves ({string.Join("/", waves.Select(w => w.Count()))}), {sections} sections, {twice} of them in two waves running; of {looked} arrows {low} from lower than 50 m over the head, {through} through the top of something, {under} out of the underside of something, "
                    + $"{offGround} with nothing at their end, {fell.Count(a => !a.lands)} of all fall out of sight{(odd.Count > 0 ? $" ({string.Join("; ", odd.Take(4))})" : "")}; they fall {flights[flights.Count / 4]:0}/{flights[flights.Count / 2]:0}/{flights[flights.Count * 3 / 4]:0} m (25/50/75%)");
                // Had others stood about: where there is a floor and 4 m of air over the head, how many arrows would each have met?
                List<int> met = new List<int>();
                Vector3 feet = local.Center;
                for (int tries = 0; tries < 6000 && met.Count < 400; tries++)
                {
                    float r = 9f * Mathf.Sqrt((float)dice.NextDouble());
                    Vector3 at = feet + Quaternion.Euler(0f, (float)dice.NextDouble() * 360f, 0f) * Vector3.forward * r + Vector3.up * 0.5f;
                    if (FromAxis(at) < 20f || !Physics.Raycast(at, Vector3.down, out RaycastHit floor, 3f, mask, QueryTriggerInteraction.Ignore) || floor.normal.y < 0.8f || Physics.CheckSphere(floor.point + Vector3.up * 1.2f, 0.5f, mask, QueryTriggerInteraction.Ignore)
                        || Physics.Raycast(floor.point + Vector3.up * 0.2f, Vector3.up, 51f, mask, QueryTriggerInteraction.Ignore))
                    {
                        continue;
                    }
                    float turn = (float)dice.NextDouble() * Mathf.PI * 2f, cos = Mathf.Cos(turn), sin = Mathf.Sin(turn);
                    met.Add(fell.Count(a =>
                    {
                        float dx = a.from.x - floor.point.x, dz = a.from.z - floor.point.z;
                        if (Mathf.Abs(dx) > 1.2f || Mathf.Abs(dz) > 1.2f || a.from.y < floor.point.y + 1.8f || a.from.y - a.down > floor.point.y + 1f)
                        {
                            return false;
                        }
                        int x = Mathf.RoundToInt((dx * cos + dz * sin) / 0.04f) + Half, z = Mathf.RoundToInt((dz * cos - dx * sin) / 0.04f) + Half;
                        return x >= 0 && z >= 0 && x <= Half * 2 && z <= Half * 2 && standing[x, z];
                    }));
                }
                Info($"the rain {where}, had scouts like this one stood about in the open", met.Count == 0 ? "no floor" : $"{met.Count} places within 9 m: {met.Average():0.00} arrows each on average, none for {met.Count(n => n == 0) * 100f / met.Count:0.0}%, one {met.Count(n => n == 1) * 100f / met.Count:0}%, two {met.Count(n => n == 2) * 100f / met.Count:0}%, three or more {met.Count(n => n > 2) * 100f / met.Count:0}%");
            }

            // Pictures of the next rain.
            IEnumerator Later(string where, Vector3 floor)
            {
                int told = RainTold.Times;
                while (RainTold.Times == told)
                {
                    yield return null;
                }
                yield return Look(where, floor, Widest(floor));
            }
            List<RainSeen> all = new List<RainSeen>();
            foreach (RaycastHit spot in ring)
            {
                yield return WarpOnto(spot.point + Vector3.up * 1.2f);
                RainSeen seen = new RainSeen();
                if (spot.point != ring[0].point)
                {
                    StartCoroutine(Later("ring-2", spot.point));
                }
                yield return Next(seen);
                all.Add(seen);
                How("in the ring", seen);
            }
            Info("a scout standing in the ring through whole rains", string.Join("; ", all.Select(r => $"hit {r.hits} time(s), moved {r.moved:0.0} m")) + $"; the rain's part of a frame {all.Average(r => r.meanMs):0.00} ms on average, {all.Max(r => r.worstMs):0.00} at worst; most arrows lying {all.Max(r => r.lying)}; all gone after {all.Max(r => r.cleared):0.0} s");
            Check("the rain reaches a scout standing in the ring (18)", all.Sum(r => r.hits) >= all.Count, $"{all.Sum(r => r.hits)} hits in {all.Count} rains");

            // On a wall of the ring.
            List<RainSeen> hung = new List<RainSeen>();
            foreach (RaycastHit wall in walls)
            {
                local.photonView.RPC("WarpPlayerRPC", RpcTarget.All, wall.point + wall.normal * 0.8f, false);
                for (float until = Time.time + 3f; Time.time < until && local.warping;)
                {
                    yield return null;
                }
                local.photonView.RPC("StartClimbRpc", RpcTarget.All, wall.point, wall.normal);
                yield return new WaitForSeconds(1f);
                bool holds = local.data.isClimbing;
                Shape(out float hanging);
                RainSeen seen = new RainSeen();
                yield return Next(seen);
                Info("a scout from above, hanging on a wall", $"{hanging:0.00} m2; climbing {holds}");
                if (holds)
                {
                    hung.Add(seen);
                }
            }
            Info("a scout hanging on a wall of the ring through whole rains", hung.Count == 0 ? "none held on" : string.Join("; ", hung.Select(r => $"hit {r.hits} time(s), moved {r.moved:0.0} m, still climbing {r.climbing}")));
            if (hung.Count > 0)
            {
                Check("the rain reaches a scout climbing in the ring (18)", hung.Sum(r => r.hits) > 0, $"{hung.Sum(r => r.hits)} hits in {hung.Count} rains");
            }
            local.refs.climbing.StopAnyClimbing();

            // Under something far over the head: a rock, a beam, a floor.
            if (roofs.Count > 0)
            {
                yield return WarpOnto(roofs[0].point + Vector3.up * 1f);
                StartCoroutine(Later("roof", roofs[0].point));
                RainSeen dry = new RainSeen();
                yield return Next(dry);
                bool over = Physics.Raycast(local.Head, Vector3.up, out RaycastHit what, 60f, mask, QueryTriggerInteraction.Ignore);
                Check("whatever is over a scout keeps the rain off them, however high up it is (18)", dry.hits == 0 && dry.last > dry.first, $"hit {dry.hits} time(s) in a rain of {dry.last - dry.first} arrows; moved {dry.moved:0.0} m; over them {(over ? $"'{what.collider.name}', {what.distance:0.0} m up" : "nothing")}");
            }
            float nearest = RainLaunches.All.Min(a => FromAxis(a.from));
            Check("inside the tower not one arrow falls (18)", nearest >= 18.99f, $"of all {RainLaunches.All.Count} in this test the nearest came down {nearest:0.0} m from its middle");

            // What it costs: the same view by turns, 8 s with the rain and 7 s without.
            Info("the rain's parts on the processor so far", RainTimes.Told());
            RainTimes.Of.Clear();
            Application.targetFrameRate = -1;
            QualitySettings.vSyncCount = 0;
            ArrowRain.Every = 20f;
            yield return WarpOnto(ring[0].point + Vector3.up * 1.2f);
            {
                Vector3 toward = Widest(ring[0].point);
                look.At = ring[0].point - toward * 3f + Vector3.up * 1.7f;
                look.To = ring[0].point + toward * 3f + Vector3.up * 2f;
                look.enabled = true;
                List<float> wet = new List<float>(), dry = new List<float>();
                List<double> its = new List<double>();
                int pauses = 0, most = 0, models = 0, came = ArrowRain.Number, sent = ArrowRain.Sent, collections = GC.CollectionCount(0);
                float nextCount = 0f;
                while (ArrowRain.Number < came + 6)
                {
                    yield return null;
                    double into = ArrowRain.Into;
                    int now = GC.CollectionCount(0);
                    if (now != collections)
                    {
                        collections = now;
                        pauses++;
                        continue;
                    }
                    if (ArrowRain.Number <= came)
                    {
                        sent = ArrowRain.Sent;
                        continue;
                    }
                    if (into > ArrowRain.Warning + 0.3 && into < End)
                    {
                        wet.Add(Time.unscaledDeltaTime * 1000f);
                        its.Add(ArrowRain.Milliseconds);
                        models = Mathf.Max(models, RainArrows.Bundles + RainArrows.Out.Count);
                        if (Time.time >= nextCount)
                        {
                            nextCount = Time.time + 0.5f;
                            most = Mathf.Max(most, RainArrows.Lying);
                        }
                    }
                    else if (into > End + 2.0 && into < ArrowRain.Every - 0.2)
                    {
                        dry.Add(Time.unscaledDeltaTime * 1000f);
                    }
                }
                float At(List<float> sorted, float share) => sorted[Mathf.Clamp((int)(share * sorted.Count), 0, sorted.Count - 1)];
                wet.Sort();
                dry.Sort();
                float with = wet.Take(wet.Count * 98 / 100).Average(), without = dry.Take(dry.Count * 98 / 100).Average();
                Info("what the rain costs in the ring, by turns", $"without it {without:0.00} ms a frame ({1000f / without:0} FPS; middle {At(dry, 0.5f):0.00}, 95% {At(dry, 0.95f):0.0}, 99% {At(dry, 0.99f):0.0}, slowest {dry[dry.Count - 1]:0.0}), "
                    + $"while it rains {with:0.00} ms ({1000f / with:0} FPS; middle {At(wet, 0.5f):0.00}, 95% {At(wet, 0.95f):0.0}, 99% {At(wet, 0.99f):0.0}, slowest {wet[wet.Count - 1]:0.0}): {with - without:+0.00;-0.00} ms, {(1000f / with / (1000f / without) - 1f) * 100f:+0.0;-0.0}% FPS; "
                    + $"{wet.Count} and {dry.Count} frames, {pauses} with a memory cleanup left out; the rain's own part on the processor {its.Average():0.00} ms on average, {its.OrderBy(m => m).ElementAt(its.Count * 99 / 100):0.00} in 1 of 100 frames, {its.Max():0.0} at worst; {(ArrowRain.Sent - sent) / 5} arrows a rain, most lying {most}, in up to {models} models, {RainArrows.Quivers} quivers");
                Info("the rain's parts on the processor", RainTimes.Told());
                // The engine's own numbers, once with it and once without.
                while (ArrowRain.Into < ArrowRain.Warning + 1.5)
                {
                    yield return null;
                }
                yield return Measure("while it rains in the ring", 6f);
                while (ArrowRain.Into < End + 2.0)
                {
                    yield return null;
                }
                yield return Measure("while it does not in the ring", 6f);
            }
            look.enabled = false;
            Application.targetFrameRate = savedRate;
            QualitySettings.vSyncCount = savedSync;

            // The end: up in the round room, in the middle of a rain.
            ArrowRain.Every = 13.5f;
            RaycastHit room = default;
            for (int a = 0; a < 24 && (room.collider == null || Mathf.Abs(room.point.y - ArrowRain.Roof) > 1.5f); a++)
            {
                room = Physics.RaycastAll(axis + new Vector3(0f, 32f, 0f) + Quaternion.Euler(0f, a * 15f, 0f) * Vector3.forward * 14f, Vector3.down, 30f, mask, QueryTriggerInteraction.Ignore).OrderBy(h => h.distance).FirstOrDefault();
            }
            bool before = ArrowRain.Over;
            while (ArrowRain.Into < ArrowRain.Warning + 1.5 || ArrowRain.Into > ArrowRain.Warning + 4.0)
            {
                yield return null;
            }
            local.photonView.RPC("WarpPlayerRPC", RpcTarget.All, room.point + Vector3.up * 1.2f, false);
            float went = Time.time;
            while (Time.time < went + 6f && !ArrowRain.Over)
            {
                yield return null;
            }
            float over_ = Time.time - went;
            int sentThen = ArrowRain.Sent, toldThen = RainTold.Times;
            yield return new WaitForSeconds(2.5f);
            int left = RainArrows.Lying + RainArrows.Out.Count + RainArrows.Bundles;
            yield return new WaitForSeconds(16f);
            Check("the rain is over for good as soon as the scout is in the round room on top (18)", !before && ArrowRain.Over && over_ < 3f && left == 0 && ArrowRain.Sent == sentThen && RainTold.Times == toldThen,
                $"over before {before}, now {ArrowRain.Over} {over_:0.0} s after the warp; the room's floor {room.point.y:0.0} m, taken for {ArrowRain.Roof:0.0}; the scout at {local.Center:F1}; {left} arrows and models left 2.5 s later; {ArrowRain.Sent - sentThen} more arrows and {RainTold.Times - toldThen} more announcements in 18 s");
            // Down again: it stays over.
            yield return WarpOnto(ring[0].point + Vector3.up * 1.2f);
            yield return new WaitForSeconds(14f);
            Check("and stays so when they come down again (18)", ArrowRain.Over && ArrowRain.Sent == sentThen && RainTold.Times == toldThen, $"{ArrowRain.Sent - sentThen} more arrows");
        }
        finally
        {
            holding = false;
            hush = false;
            StopCoroutine(held);
            times.UnpatchSelf();
            ArrowRain.Every = savedEvery;
            Application.targetFrameRate = savedRate;
            QualitySettings.vSyncCount = savedSync;
            Destroy(eye);
            foreach (GameObject g in extra)
            {
                Destroy(g);
            }
            local.refs.afflictions.RemoveAllThorns();
            Protect(true);
        }
    }
}
