using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using UltimateAscent.Core;
using UltimateAscent.Features;
using UnityEngine;
using Zorro.Core;
using Status = CharacterAfflictions.STATUSTYPE;
using Tfa = UltimateAscent.Compat.Tfa;

namespace UltimateAscent.SmokeTest;

/// <summary>
/// What the Kiln's hot rock gives a scout (17; the user's numbers of 2026-12-28): 2.5 heat a second within its reach, 5 standing on it,
/// 7.5 climbing it, all in all. Measured by the heat's landings on the bar, from the first to the last.
/// </summary>
internal sealed partial class Runner
{
    /// <summary>
    /// "-Only hotrock" (17, a map with the Kiln): near one rock, near two, standing on one, walking about on it, holding on to its face,
    /// climbing it by letting go and gripping again (the user's way), standing on a hot bridge, and out of reach of all of them.
    /// </summary>
    private IEnumerator HotRocks()
    {
        if (!Rules.Enabled(Lvl.Hazards))
        {
            Info("the hot rock is skipped", $"ascent {Rules.Level}");
            yield break;
        }
        Protect(true);
        if (Map.CurrentPlace != Place.Kiln)
        {
            MapHandler.JumpToSegment(Segment.TheKiln);
            yield return new WaitForSeconds(6f);
        }
        LavaRising rising = LavaRising.ALL_LAVA.FirstOrDefault(l => l != null && l.requiredSegment == Segment.TheKiln && l.risingFieldType == LavaRising.RisingFieldType.Lava);
        if (!Map.InVolcanoKiln || rising == null)
        {
            Fail("a Kiln with hot rock", $"{Map.CurrentPlace}, lava {rising != null}");
            yield break;
        }
        Character local = Local;
        int mask = HelperFunctions.terrainMapMask;
        List<CollisionModifier> solids = FindObjectsByType<CollisionModifier>(FindObjectsSortMode.None).Where(c => A17_HotRock.SurfaceOf(c).rock).ToList();
        Dictionary<CollisionModifier, StatusEmitter> zones = new Dictionary<CollisionModifier, StatusEmitter>();
        foreach (StatusEmitter zone in FindObjectsByType<StatusEmitter>(FindObjectsSortMode.None).Where(z => A17_HotRock.RockOf(z).rock))
        {
            zones[A17_HotRock.RockOf(zone).solid] = zone;
        }
        Check("the Kiln's 25 magma rocks, each with its heat, and its 5 hot bridges are known (17)", zones.Count == 25 && solids.Count == 30,
            $"{solids.Count} hot to the touch, {zones.Count} with heat round them: {string.Join(", ", solids.GroupBy(c => c.transform.parent.name.Split('(')[0].Trim()).Select(g => $"{g.Count()}x {g.Key}"))}");
        HashSet<Collider> hot = new HashSet<Collider>(solids.Select(c => c.GetComponent<Collider>()));
        float low = rising.lava.position.y + 25f, high = rising.topTransform.position.y - 5f;

        // How many rocks reach a scout there; none if one of them just does or does not (within 0.7 m).
        int Reaching(Vector3 at, out bool clear)
        {
            int count = 0;
            clear = true;
            foreach (StatusEmitter zone in zones.Values)
            {
                float over = Vector3.Distance(at, zone.transform.position) - (zone.radius + zone.outerFade);
                count += over < 0f ? 1 : 0;
                clear &= Mathf.Abs(over) > 0.7f;
            }
            return count;
        }
        // Level ground that so many rocks reach, with none of them within a step.
        IEnumerator Ground(int reached, float from, float to, Action<Vector3> found)
        {
            System.Diagnostics.Stopwatch slice = System.Diagnostics.Stopwatch.StartNew();
            foreach (Vector3 middle in zones.Values.Select(z => z.transform.position).Where(m => m.y > low && m.y < high))
            {
                for (int turn = 0; turn < 360; turn += 15)
                {
                    for (float away = from; away <= to; away += 0.75f)
                    {
                        if (slice.ElapsedMilliseconds > 12)
                        {
                            yield return null;
                            slice.Restart();
                        }
                        Vector3 over = middle + Quaternion.Euler(0f, turn, 0f) * Vector3.forward * away + Vector3.up * 6f;
                        if (!Physics.Raycast(over, Vector3.down, out RaycastHit hit, 14f, mask) || hit.normal.y < 0.88f || hot.Contains(hit.collider)
                            || Physics.CheckCapsule(hit.point + Vector3.up * 0.7f, hit.point + Vector3.up * 1.8f, 0.4f, mask, QueryTriggerInteraction.Ignore)
                            || Physics.OverlapCapsule(hit.point, hit.point + Vector3.up * 1.8f, 1.3f, ~0, QueryTriggerInteraction.Ignore).Any(hot.Contains)
                            || Reaching(hit.point + Vector3.up, out bool clear) != reached || !clear)
                        {
                            continue;
                        }
                        found(hit.point);
                        yield break;
                    }
                }
            }
        }

        // Where one can stand on this, by a close look at all of it (something else may hang over it).
        IEnumerable<Vector3> Decks(CollisionModifier what)
        {
            Collider body = what.GetComponent<Collider>();
            Bounds box = body.bounds;
            for (int i = 0; i < 100; i++)
            {
                Vector3 over = new Vector3(Mathf.Lerp(box.min.x, box.max.x, (i % 10 + 0.5f) / 10f), box.max.y + 2f, Mathf.Lerp(box.min.z, box.max.z, (i / 10 + 0.5f) / 10f));
                foreach (RaycastHit hit in Physics.RaycastAll(over, Vector3.down, box.size.y + 4f, mask, QueryTriggerInteraction.Ignore).Where(h => h.collider == body && h.normal.y > 0.85f))
                {
                    if (!Physics.CheckCapsule(hit.point + Vector3.up * 0.7f, hit.point + Vector3.up * 2f, 0.45f, mask, QueryTriggerInteraction.Ignore))
                    {
                        yield return hit.point;
                    }
                }
            }
        }

        bool holding = true;
        IEnumerator Hold()
        {
            // (The lava stays down, and with its clock standing nothing breaks out.)
            while (holding)
            {
                rising.timeTraveled = Mathf.Min(rising.timeTraveled, 0.5f);
                yield return null;
            }
        }
        // The heat's landings while that goes on: so many steps from the first to the last.
        IEnumerator Measure(string name, float wanted, float seconds, CollisionModifier on, Action each, string picture)
        {
            List<(float at, float amount)> landed = new List<(float, float)>();
            Action<Status, float> listener = (type, amount) =>
            {
                if (type == Status.Hot)
                {
                    landed.Add((Time.time, amount * 100f));
                }
            };
            CharacterAfflictions afflictions = Afflictions;
            Shield(true);
            for (float until = Time.time + 0.7f; Time.time < until;)
            {
                each?.Invoke();
                yield return null;
            }
            A17_HotRock.Surface surface = on != null ? A17_HotRock.SurfaceOf(on) : null;
            HeatSources.Clear();
            HeatSources.On = true;
            afflictions.OnAddedStatus += listener;
            float from = Time.time, apartTouch = 0f, apartClimb = 0f;
            int climbing = 0, frames = 0, reached = Reaching(local.Center, out _);
            bool pictured = false, same = true;
            try
            {
                while (Time.time - from < seconds)
                {
                    each?.Invoke();
                    frames++;
                    climbing += local.data.isClimbing ? 1 : 0;
                    same &= Reaching(local.Center, out _) == reached;
                    if (surface != null)
                    {
                        apartTouch = Mathf.Max(apartTouch, Time.time - surface.touched);
                        apartClimb = Mathf.Max(apartClimb, Time.time - surface.climbed);
                    }
                    if (!pictured && Time.time - from > seconds * 0.5f)
                    {
                        pictured = true;
                        Screenshot(picture);
                    }
                    yield return null;
                }
            }
            finally
            {
                afflictions.OnAddedStatus -= listener;
                HeatSources.On = false;
                Protect(true);
            }
            float rate = landed.Count > 1 ? landed.Skip(1).Sum(l => l.amount) / (landed[landed.Count - 1].at - landed[0].at) : landed.Sum(l => l.amount) / seconds;
            string others = string.Join(", ", HeatSources.Totals.Where(t => t.Key != "A17_HotRock.Tick").Select(t => $"{t.Key} {t.Value * 100f:0.0}"));
            Check($"{name}: {wanted:0.0} heat a second (17)", Mathf.Abs(rate - wanted) <= wanted * 0.03f && others.Length == 0 && same,
                $"{rate:0.00} a second, {landed.Count} steps in {seconds:0} s; within the reach of {reached} rocks{(same ? "" : ", not all the time")}; climbing {climbing * 100f / Mathf.Max(1, frames):0} % of it"
                + (surface != null ? $"; longest without a touch {(apartTouch > 90f ? "always" : apartTouch.ToString("0.00") + " s")}, without a hold {(apartClimb > 90f ? "always" : apartClimb.ToString("0.00") + " s")}" : "")
                + (others.Length > 0 ? $"; other heat: {others}" : ""));
        }

        Harmony keys = new Harmony("ultimateascent.smoketest.hotrock");
        keys.Patch(AccessTools.Method(typeof(CharacterInput), "Sample"), postfix: new HarmonyMethod(typeof(Runner), nameof(ClimbInput)));
        climbKeys = true;
        StartCoroutine(Hold());
        try
        {
            Vector3? spot = null;
            yield return Ground(1, 7.5f, 10.5f, s => spot = s);
            if (spot.HasValue)
            {
                yield return WarpOnto(spot.Value + Vector3.up * 1.2f);
                yield return Measure("near a hot rock", 2.5f, 9f, null, null, "hotrock-near");
            }
            else
            {
                Fail("level ground within the reach of one hot rock", "none found");
            }
            spot = null;
            yield return Ground(2, 7.5f, 10.5f, s => spot = s);
            if (spot.HasValue)
            {
                yield return WarpOnto(spot.Value + Vector3.up * 1.2f);
                yield return Measure("near two hot rocks, as in the game each for itself", 5f, 7f, null, null, "hotrock-two");
            }
            else
            {
                Info("no level ground within the reach of two hot rocks here", "");
            }
            spot = null;
            yield return Ground(0, 12f, 18f, s => spot = s);
            if (spot.HasValue)
            {
                yield return WarpOnto(spot.Value + Vector3.up * 1.2f);
                yield return Measure("out of the hot rocks' reach", 0f, 4f, null, null, "hotrock-out");
            }
            else
            {
                Fail("level ground out of the hot rocks' reach", "none found");
            }

            // On top of one that no other reaches.
            (CollisionModifier rock, Vector3 top) = zones.Keys.Where(c => c.transform.position.y > low && c.transform.position.y < high).Select(c => (c, top: TopOf(c)))
                .Where(t => t.top.HasValue && Reaching(t.top.Value + Vector3.up, out bool clear) == 1 && clear).Select(t => (t.c, t.top.Value)).FirstOrDefault();
            if (rock != null)
            {
                yield return WarpOnto(top + Vector3.up * 1.2f);
                yield return Measure("standing on a hot rock", 5f, 7f, rock, null, "hotrock-standing");
                yield return WarpOnto(top + Vector3.up * 1.2f);
                float turn = 0f;
                yield return Measure("walking about on a hot rock", 5f, 6f, rock, () =>
                {
                    // (Back to the middle before the rock falls away: its side is steep.)
                    Vector3 back = Vector3.ProjectOnPlane(top - local.Center, Vector3.up);
                    turn = back.magnitude > 1.2f ? Quaternion.LookRotation(back).eulerAngles.y : turn + 130f * Time.deltaTime;
                    holdUp = true;
                    local.data.lookValues = new Vector2(turn, 0f);
                }, "hotrock-walking");
                holdUp = false;
            }
            else
            {
                Fail("a hot rock with an open top that no other reaches", "none found");
            }

            // On the steep side of one: held, then the user's way, up and down about the same place.
            bool climbed = false;
            foreach (CollisionModifier one in zones.Keys.Where(c => c.transform.position.y > low && c.transform.position.y < high).ToList())
            {
                Collider body = one.GetComponent<Collider>();
                Vector3 middle = zones[one].transform.position;
                for (int turn = 0; turn < 360 && !climbed; turn += 30)
                {
                    Vector3 way = Quaternion.Euler(0f, turn, 0f) * Vector3.forward;
                    if (!Physics.Raycast(middle + way * 10f, -way, out RaycastHit face, 10f, mask) || face.collider != body || Mathf.Abs(face.normal.y) > 0.3f
                        || Physics.CheckCapsule(face.point + face.normal * 0.8f + Vector3.up * 1.2f, face.point + face.normal * 0.8f + Vector3.down * 1.2f, 0.4f, mask, QueryTriggerInteraction.Ignore)
                        || Reaching(face.point + face.normal * 0.5f, out bool clear) != 1 || !clear)
                    {
                        continue;
                    }
                    Vector3 normal = Vector3.ProjectOnPlane(face.normal, Vector3.up).normalized;
                    yield return OnTheFace(face.point, normal);
                    if (!local.data.isClimbing || Time.time - A17_HotRock.SurfaceOf(one).climbed > 0.1f)
                    {
                        holdGrab = false;
                        continue;
                    }
                    climbed = true;
                    void Fresh()
                    {
                        local.data.currentStamina = 1f;
                        local.data.extraStamina = 0f;
                        local.data.lookValues = HelperFunctions.DirectionToLook(-normal);
                    }
                    yield return Measure("holding on to a hot rock", 7.5f, 6f, one, Fresh, "hotrock-holding");
                    yield return OnTheFace(face.point, normal);
                    int letGo = -1, grips = 0;
                    float highest = float.MinValue, lowest = float.MaxValue;
                    yield return Measure("climbing a hot rock, letting go and gripping again", 7.5f, 6f, one, () =>
                    {
                        // (A new grip takes hold where one looks, so half a metre higher: looking down brings the scout back.)
                        Fresh();
                        float above = local.Center.y - face.point.y;
                        highest = Mathf.Max(highest, above);
                        lowest = Mathf.Min(lowest, above);
                        local.data.lookValues = HelperFunctions.DirectionToLook((-normal + Vector3.down * (above > 0.3f ? 1.4f : above > -0.3f ? 0.5f : 0f)).normalized);
                        if (local.data.isClimbing && holdGrab && local.data.sinceStartClimb >= 0.2f)
                        {
                            holdGrab = false;
                            letGo = Time.frameCount;
                            grips++;
                        }
                        else if (!local.data.isClimbing && !holdGrab && Time.frameCount > letGo)
                        {
                            holdGrab = true;
                        }
                    }, "hotrock-climbing");
                    Info("gripped again while climbing the hot rock", $"{grips} times, between {lowest:0.0} and {highest:0.0} m from where it began");
                }
                if (climbed)
                {
                    break;
                }
            }
            holdUp = holdGrab = false;
            local.refs.climbing.StopAnyClimbing();
            if (!climbed)
            {
                Fail("the side of a hot rock to hold on to", "none found");
            }

            // A hot bridge has no heat round it; the rocks near it may.
            CollisionModifier bridge = null;
            Vector3 deck = default;
            int near = int.MaxValue, places = 0;
            List<CollisionModifier> bridges = solids.Where(c => !zones.ContainsKey(c)).ToList();
            foreach (CollisionModifier one in bridges)
            {
                foreach (Vector3 at in Decks(one))
                {
                    places++;
                    int count = Reaching(at + Vector3.up, out bool clear);
                    if (clear && count < near && at.y > rising.lava.position.y + 15f)
                    {
                        (bridge, deck, near) = (one, at, count);
                    }
                }
                yield return null;
            }
            if (bridge != null)
            {
                yield return WarpOnto(deck + Vector3.up * 1.2f);
                yield return Measure($"standing on a hot bridge{(near > 0 ? $", {near} hot rocks near it" : "")}", 5f + 2.5f * near, 6f, bridge, null, "hotrock-bridge");
            }
            else
            {
                Fail("a place to stand on a hot bridge", $"{places} places on {bridges.Count} bridges: {string.Join(", ", bridges.Select(c => $"{c.transform.position:F0}, {c.GetComponent<Collider>().bounds.size:F0} m"))}; lava at {rising.lava.position.y:0}");
            }
        }
        finally
        {
            holding = false;
            climbKeys = holdUp = holdGrab = heldGrab = false;
            keys.UnpatchSelf();
            HeatSources.On = false;
            Protect(true);
        }
    }

    /// <summary>"-Only hotrockfreeze" (17, with -Apocalypse, a map with the Kiln): one of the Kiln's hot rocks before, in and after True Final Ascent's Flash Freeze.</summary>
    private IEnumerator HotRockFreeze()
    {
        TfaByHand tfa = new TfaByHand();
        if (!tfa.Works || !Rules.Enabled(Lvl.Hazards) || Tfa.freezeHolds == null)
        {
            Fail("TFA's Flash Freeze", $"{tfa.Why}; asked about it {Tfa.freezeHolds != null}; ascent {Rules.Level}");
            yield break;
        }
        Action calm = CalmForMeasuring();
        Protect(true);
        tfa.Manual(true);
        try
        {
            yield return tfa.Off();
            MapHandler.JumpToSegment(Segment.TheKiln);
            yield return new WaitForSeconds(7f);
            yield return FrozenRock(tfa);
        }
        finally
        {
            tfa.Stop();
            tfa.Manual(false);
            calm();
            Protect(true);
        }
    }
}
