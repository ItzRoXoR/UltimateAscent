using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using UltimateAscent.Core;
using UltimateAscent.Features;
using UnityEngine;

namespace UltimateAscent.SmokeTest;

/// <summary>The rain of arrows in the Citadel (18): whether every arrow that meets a scout is felt, and what drawing them costs.</summary>
internal sealed partial class Runner
{
    /// <summary>
    /// Places in the ring round the tower where a scout stands wholly in the rain: level floor for 1.2 m all round and nothing over it
    /// for 52 m; away from the Citadel's own dangers, and from each other.
    /// </summary>
    private IEnumerator OpenSpots(Vector3 axis, int wanted, float apart, List<Vector3> into)
    {
        int mask = HelperFunctions.terrainMapMask, tries = 0;
        System.Random dice = new System.Random(23);
        System.Diagnostics.Stopwatch slice = System.Diagnostics.Stopwatch.StartNew();
        ArrowShooter[] traps = FindObjectsByType<ArrowShooter>(FindObjectsSortMode.None).Where(t => t != null && t.isActiveAndEnabled).ToArray();
        List<Vector3> dangers = FindObjectsByType<Peak.SpikeTrap>(FindObjectsSortMode.None).Select(s => s.transform.position)
            .Concat(FindObjectsByType<Peak.SpikeRoller>(FindObjectsSortMode.None).Select(s => s.transform.position))
            .Concat(FindObjectsByType<SwingingAxe>(FindObjectsSortMode.None).Select(s => s.transform.position))
            .Concat(FindObjectsByType<Peak.MovingSawBlade>(FindObjectsSortMode.None).Select(s => s.transform.position)).ToList();
        bool Met(Vector3 from, Vector3 way, float far) => Physics.Raycast(from, way, far, mask, QueryTriggerInteraction.Ignore);
        for (; tries < 60000 && into.Count < wanted; tries++)
        {
            if (slice.ElapsedMilliseconds > 12)
            {
                yield return null;
                slice.Restart();
            }
            float r = Mathf.Sqrt(Mathf.Lerp(21f * 21f, 37f * 37f, (float)dice.NextDouble()));
            Vector3 p = new Vector3(axis.x, 830f + (float)dice.NextDouble() * 290f, axis.z) + Quaternion.Euler(0f, (float)dice.NextDouble() * 360f, 0f) * Vector3.forward * r;
            if (!Physics.Raycast(p, Vector3.down, out RaycastHit on, 20f, mask, QueryTriggerInteraction.Ignore) || on.normal.y < 0.97f
                || into.Any(o => Vector3.Distance(o, on.point) < apart) || dangers.Any(d => Vector3.Distance(d, on.point) < 12f)
                || traps.Any(t => Vector3.Dot(on.point + Vector3.up - t.pos, t.forward) is float ahead && ahead > 0f && ahead < 80f && Vector3.Distance(on.point + Vector3.up, t.pos + t.forward * ahead) < 2.5f))
            {
                continue;
            }
            bool open = true;
            for (int x = -3; x <= 3 && open; x++)
            {
                for (int z = -3; z <= 3 && open; z++)
                {
                    Vector3 at = on.point + new Vector3(x * 0.4f, 1.2f, z * 0.4f);
                    open = !Physics.CheckSphere(at, 0.15f, mask, QueryTriggerInteraction.Ignore) && Met(at, Vector3.down, 1.7f) && !Met(at, Vector3.up, 52f) && !Met(at + Vector3.up * 52f, Vector3.down, 51.5f);
                }
            }
            if (open)
            {
                into.Add(on.point);
            }
        }
        Info("places in the ring wholly open to the rain", $"{into.Count} found in {tries} tries: {string.Join("; ", into.Select(s => s.ToString("F1")))}");
    }

    /// <summary>
    /// "-Only rainhits" (18, a map with the Citadel): rain after rain on a scout standing in the open. Every arrow is followed on paper as
    /// well: how many went into the scout's body, against how many the mod counted as hits, and how far a hit throws them. Meanwhile
    /// the arrows are drawn and not drawn by quick turns: what drawing them costs, whatever else the computer is doing.
    /// </summary>
    private IEnumerator ArrowRainHits()
    {
        const int Rains = 9;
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
        Vector3 axis = OwnTrees.Above(fog.transform).Find("Central Tower Exit").position;
        List<Vector3> spots = new List<Vector3>();
        yield return OpenSpots(axis, Rains, 3f, spots);
        if (spots.Count == 0)
        {
            Fail("places for the arrow rain", "none found");
            yield break;
        }
        bool holding = true;
        IEnumerator Hold()
        {
            while (holding && fog != null)
            {
                // The fog stays at the bottom: nothing here is about it. The scout keeps no more than two arrows.
                fog.timeTraveled = Mathf.Min(fog.timeTraveled, 1f);
                local.data.currentStamina = 1f;
                if (local.refs.afflictions.physicalThorns.Count(t => t != null && t.isArrow && t.stuckIn) > 2)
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
        List<Renderer> drawn = new List<Renderer>();
        void Draw(bool on)
        {
            GameObject root = GameObject.Find("UltimateAscent Arrow Rain");
            if (root != null)
            {
                root.GetComponentsInChildren(true, drawn);
                foreach (Renderer r in drawn)
                {
                    r.forceRenderingOff = !on;
                }
            }
        }
        try
        {
            RainLaunches.All.Clear();
            RainTold.Times = 0;
            yield return WarpOnto(spots[0] + Vector3.up * 1.2f);
            for (float until = Time.time + 50f; Time.time < until && !GUIManager.instance.gloomRises.activeSelf;)
            {
                yield return null;
            }
            Application.targetFrameRate = -1;
            QualitySettings.vSyncCount = 0;
            Collider[] body = local.refs.ragdoll.partList.SelectMany(p => p.colliders).Select(c => (Collider)c.Col()).Where(c => c != null && c.enabled).ToArray();
            // How big they are from above (4 cm a cell).
            float Area()
            {
                int cells = 0;
                Vector3 c = local.Center;
                for (int x = -32; x <= 32; x++)
                {
                    for (int z = -32; z <= 32; z++)
                    {
                        cells += Physics.Raycast(new Vector3(c.x + x * 0.04f, c.y + 2.5f, c.z + z * 0.04f), Vector3.down, out RaycastHit on, 5f, LayerMask.GetMask("Character"), QueryTriggerInteraction.Ignore)
                            && CharacterRagdoll.TryGetCharacterFromCollider(on.collider, out Character who) && who == local ? 1 : 0;
                    }
                }
                return cells * 0.0016f;
            }

            List<string> each = new List<string>(), lost = new List<string>();
            List<double> its = new List<double>();
            List<float> differ = new List<float>(), shown = new List<float>(), thrown = new List<float>();
            int hits = 0, met = 0, most = 0;
            float expected = 0f;
            for (int rain = 0; rain < Rains; rain++)
            {
                Vector3 spot = spots[rain % spots.Count];
                int told = RainTold.Times;
                for (int tries = 0; tries < 4 && (Mathf.Abs(local.Center.x - spot.x) > 0.5f || Mathf.Abs(local.Center.z - spot.z) > 0.5f || Mathf.Abs(local.Center.y - spot.y) > 2f); tries++)
                {
                    yield return WarpOnto(spot + Vector3.up * 1.2f);
                }
                // Looking across the floor with the most room.
                Vector3 best = Vector3.forward;
                float room = -1f;
                for (int a = 0; a < 24; a++)
                {
                    Vector3 dir = Quaternion.Euler(0f, a * 15f, 0f) * Vector3.forward;
                    float far = Physics.Raycast(spot + Vector3.up * 1.5f, dir, out RaycastHit wall, 30f, HelperFunctions.terrainMapMask, QueryTriggerInteraction.Ignore) ? wall.distance : 30f;
                    float behind = Physics.Raycast(spot + Vector3.up * 1.5f, -dir, out wall, 4f, HelperFunctions.terrainMapMask, QueryTriggerInteraction.Ignore) ? wall.distance * 3f : 12f;
                    if (far + behind > room)
                    {
                        room = far + behind;
                        best = dir;
                    }
                }
                look.At = spot - best * 3f + Vector3.up * 1.7f;
                look.To = spot + best * 3f + Vector3.up * 2f;
                look.enabled = true;
                for (float until = Time.time + 60f; Time.time < until && RainTold.Times == told;)
                {
                    yield return null;
                }
                // From now on one follows the other.
                ArrowRain.Every = 14f;
                local.refs.afflictions.RemoveAllThorns();
                int first = RainLaunches.All.Count, hitsBefore = ArrowRain.Hits, hitsLast = hitsBefore, came = 0, close = 0;
                float area = Area();
                Vector3 stood = local.Center, hitAt = Vector3.zero;
                float hitTime = -1f, furthest = 0f;
                HashSet<int> through = new HashSet<int>();
                bool on = true;
                float flip = 0f, sum = 0f, before = -1f;
                int frames = 0, skip = 0, collections = GC.CollectionCount(0);
                while (ArrowRain.Into < End)
                {
                    yield return null;
                    // On paper: every arrow in the air near the scout, from where it was to where it is, against each part of their body.
                    float now = Time.time, then = now - Time.deltaTime;
                    Vector3 middle = local.Center;
                    for (int i = first; i < RainLaunches.All.Count; i++)
                    {
                        RainLaunches.One arrow = RainLaunches.All[i];
                        float dx = arrow.from.x - middle.x, dz = arrow.from.z - middle.z;
                        if (dx * dx + dz * dz > 1f || through.Contains(i))
                        {
                            continue;
                        }
                        float top = arrow.from.y - Mathf.Clamp((then - arrow.sets) * ArrowRain.Speed, 0f, arrow.down), low = arrow.from.y - Mathf.Clamp((now - arrow.sets) * ArrowRain.Speed, 0f, arrow.down);
                        if (now < arrow.sets || top <= low || top < middle.y - 1.5f || low > middle.y + 1.5f)
                        {
                            continue;
                        }
                        for (float y = top; y >= low && !through.Contains(i); y -= 0.02f)
                        {
                            Vector3 tip = new Vector3(arrow.from.x, y, arrow.from.z);
                            foreach (Collider part in body)
                            {
                                if ((part.ClosestPoint(tip) - tip).sqrMagnitude < 1e-8f)
                                {
                                    through.Add(i);
                                    break;
                                }
                            }
                        }
                    }
                    if (ArrowRain.Hits > hitsLast)
                    {
                        came += ArrowRain.Hits - hitsLast;
                        hitsLast = ArrowRain.Hits;
                        hitAt = middle;
                        hitTime = now;
                        furthest = 0f;
                    }
                    if (hitTime > 0f)
                    {
                        furthest = Mathf.Max(furthest, Vector3.Distance(hitAt, middle));
                        if (now > hitTime + 0.8f)
                        {
                            thrown.Add(furthest);
                            hitTime = -1f;
                        }
                    }
                    most = Mathf.Max(most, RainArrows.Lying);
                    // Drawn and not drawn, 0.3 s each.
                    if (ArrowRain.Into < ArrowRain.Warning + 1.0)
                    {
                        continue;
                    }
                    its.Add(ArrowRain.Milliseconds);
                    int cleanups = GC.CollectionCount(0);
                    if (cleanups != collections)
                    {
                        collections = cleanups;
                    }
                    else if (skip > 0)
                    {
                        skip--;
                    }
                    else
                    {
                        sum += Time.unscaledDeltaTime * 1000f;
                        frames++;
                    }
                    if (Time.unscaledTime < flip)
                    {
                        continue;
                    }
                    flip = Time.unscaledTime + 0.3f;
                    if (frames > 3)
                    {
                        float mean = sum / frames;
                        if (on)
                        {
                            shown.Add(mean);
                        }
                        if (before > 0f)
                        {
                            differ.Add(on ? mean - before : before - mean);
                        }
                        before = mean;
                    }
                    on = !on;
                    Draw(on);
                    sum = 0f;
                    frames = 0;
                    skip = 2;
                }
                Draw(true);
                close = Enumerable.Range(first, RainLaunches.All.Count - first).Count(i => new Vector2(RainLaunches.All[i].from.x - stood.x, RainLaunches.All[i].from.z - stood.z).sqrMagnitude < 0.25f);
                hits += came;
                met += through.Count;
                expected += ArrowRain.Spots / (ArrowRain.Section * ArrowRain.Section) * area;
                each.Add($"{came} hit(s), {through.Count} on paper ({close} within 0.5 m of where they stood, {area:0.00} m2, moved {Vector3.Distance(stood, local.Center):0.0} m)");
                look.enabled = false;
            }
            Info("rain by rain, standing in the open", string.Join("; ", each));
            Info("how far a hit throws a scout within 0.8 s", thrown.Count == 0 ? "none" : string.Join(", ", thrown.Select(t => $"{t:0.0}")) + " m");
            Check("every arrow that meets a scout is felt, and as many meet them as the rain is meant to be thick (18)", Mathf.Abs(hits - met) <= 1 + met / 10 && met >= expected * 0.7f && met <= expected * 1.4f,
                $"{hits} hits in {Rains} rains, {met} arrows went into their body on paper, {expected:0.0} expected from how big they are from above: {hits / (float)Rains:0.0} a rain");
            differ.Sort();
            shown.Sort();
            its.Sort();
            float At(List<float> sorted, float share) => sorted.Count == 0 ? float.NaN : sorted[Mathf.Clamp((int)(share * sorted.Count), 0, sorted.Count - 1)];
            float draw = At(differ, 0.5f), own = (float)its.Average(), frame = At(shown, 0.5f);
            Info("what the rain costs in the ring, drawn and not drawn by turns of 0.3 s", $"drawing the arrows {draw:+0.00;-0.00} ms a frame (middle of {differ.Count} turns; the middle half {At(differ, 0.25f):+0.00;-0.00} to {At(differ, 0.75f):+0.00;-0.00}); working them out {own:0.00} ms on average, "
                + $"{its[its.Count * 99 / 100]:0.00} in 1 of 100 frames, {its[its.Count - 1]:0.0} at worst; of a frame of {frame:0.00} ms while it rains ({1000f / frame:0} FPS): without it {1000f / (frame - draw - own):0} FPS, {(1f - (frame - draw - own) / frame) * -100f:+0.0;-0.0}%; most arrows lying {most}");
        }
        finally
        {
            holding = false;
            StopCoroutine(held);
            Draw(true);
            ArrowRain.Every = savedEvery;
            Application.targetFrameRate = savedRate;
            QualitySettings.vSyncCount = savedSync;
            Destroy(eye);
            local.refs.afflictions.RemoveAllThorns();
            Protect(true);
        }
    }
}
