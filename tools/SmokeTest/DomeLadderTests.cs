using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using UnityEngine;
using Tfa = UltimateAscent.Compat.Tfa;

namespace UltimateAscent.SmokeTest;

/// <summary>
/// True Final Ascent's ladder up a dome (a Kiln or a Citadel that goes down the mountain) on its own: "-Only domeladder" with
/// a chain whose second block is such a dome.
/// </summary>
internal sealed partial class Runner
{
    /// <summary>
    /// Pictures of the ladder, its surface from its foot to its top, and how far up a scout gets by walking, by walking and
    /// jumping, and by taking hold of whatever they look at on the way. Run on ascent 25 and on 1, where none of the rules
    /// are on: what differs is this mod's doing, what does not is the ladder's.
    /// </summary>
    private IEnumerator DomeLadderAlone()
    {
        List<Tfa.Stage> stages = Tfa.BuilderActive ? Tfa.Stages().ToList() : new List<Tfa.Stage>();
        Campfire fire = stages.Count > 1 && stages[1].Before != null ? stages[1].Before.GetComponentInChildren<Campfire>(true) : null;
        if (fire == null)
        {
            Info("the dome's ladder is skipped", $"{stages.Count} blocks, no campfire before the second");
            yield break;
        }
        Character local = Local;
        Protect(true);
        yield return WarpOnto(fire.transform.position + Vector3.back * 1.6f + Vector3.up * 1.2f);
        Step("light the campfire before the dome", () => fire.Interact_CastFinished(local));
        for (float until = Time.time + 25f; Time.time < until && (Tfa.CurrentStage == null || Tfa.CurrentStage.Terrain != stages[1].Terrain);)
        {
            yield return new WaitForSeconds(0.5f);
        }
        yield return new WaitForSeconds(5f);

        Transform Above(Transform t, string called)
        {
            while (t != null && t.name != called)
            {
                t = t.parent;
            }
            return t;
        }
        List<ClimbModifierSurface> pieces = FindObjectsByType<ClimbModifierSurface>(FindObjectsInactive.Exclude, FindObjectsSortMode.None)
            .Where(c => c.GetComponent<Collider>() != null && Above(c.transform, "FA_DomeLadders") != null).ToList();
        if (pieces.Count == 0)
        {
            Fail("the dome has a ladder", "none found");
            yield break;
        }
        HashSet<Collider> rungs = new HashSet<Collider>(pieces.Select(p => p.GetComponent<Collider>()));
        Bounds all = rungs.First().bounds;
        foreach (Collider rung in rungs)
        {
            all.Encapsulate(rung.bounds);
        }
        Transform piece = Above(pieces.OrderBy(p => p.GetComponent<Collider>().bounds.min.y).First().transform, "FA_DomeLadder");
        Vector3 into = Vector3.ProjectOnPlane(piece.forward, Vector3.up).normalized;
        Info("the dome's ladder", $"{pieces.Count} pieces of {string.Join("/", rungs.Select(r => r.GetType().Name + (r is MeshCollider m ? (m.convex ? " convex " : " ") + (m.sharedMesh != null ? m.sharedMesh.name : "-") : "")).Distinct())}, "
            + $"{all.min.y:0.0} to {all.max.y:0.0} m up, {all.size.x:0.0} m wide, leaning {all.size.z:0.0} m; costs {string.Join("/", pieces.Select(p => p.staminaUsageMultiplier.ToString("0.##")).Distinct())} of rock's stamina");

        // Its surface as a foot meets it: straight down, every 10 cm up its line, along its middle and by its rails.
        foreach (float side in new[] { 0f, 0.25f, -0.25f, 0.45f })
        {
            List<float> angles = new List<float>(), rises = new List<float>();
            int none = 0;
            float last = float.NaN;
            Vector3 low = new Vector3(all.center.x + side, all.max.y + 3f, into.z > 0f ? all.min.z : all.max.z);
            for (float off = 0f; off <= all.size.z; off += 0.1f)
            {
                RaycastHit hit = Physics.RaycastAll(low + into * off, Vector3.down, all.size.y + 6f, HelperFunctions.terrainMapMask).Where(h => rungs.Contains(h.collider)).OrderBy(h => h.distance).FirstOrDefault();
                if (hit.collider == null)
                {
                    none++;
                    last = float.NaN;
                    continue;
                }
                angles.Add(Vector3.Angle(hit.normal, Vector3.up));
                if (!float.IsNaN(last))
                {
                    rises.Add(hit.point.y - last);
                }
                last = hit.point.y;
            }
            Info($"its surface {side:0.00} m from its middle", angles.Count == 0 ? "never met" : $"met {angles.Count} times, missed {none} times; steepness {angles.Min():0}-{angles.Max():0} degrees, "
                + $"{angles.Count(a => a < 50f)} of them flat enough to stand on; from one 10 cm to the next {rises.DefaultIfEmpty(0f).Min():0.00} to {rises.DefaultIfEmpty(0f).Max():0.00} m up");
        }

        // Whether one sees it: its looks, what lies over it, and pictures of it from outside.
        Renderer[] looks = Above(piece, "FA_DomeLadders").GetComponentsInChildren<Renderer>(true);
        Info("its looks", string.Join("; ", looks.GroupBy(r => $"{r.name} ({r.GetType().Name}, layer {LayerMask.LayerToName(r.gameObject.layer)}, on {r.enabled && r.gameObject.activeInHierarchy}, material {(r.sharedMaterial != null ? r.sharedMaterial.name : "none")})")
            .Select(g => $"{g.Key} x{g.Count()}")) + $"; level-of-detail groups {Above(piece, "FA_DomeLadders").GetComponentsInChildren<LODGroup>(true).Length}");
        Dictionary<string, int> over = new Dictionary<string, int>();
        List<float> deep = new List<float>();
        for (float off = 0.5f; off < all.size.z; off += 1f)
        {
            Vector3 from = new Vector3(all.center.x, all.max.y + 60f, (into.z > 0f ? all.min.z : all.max.z) + into.z * off);
            RaycastHit[] hits = Physics.RaycastAll(from, Vector3.down, 140f, HelperFunctions.terrainMapMask).OrderBy(h => h.distance).ToArray();
            int own = Array.FindIndex(hits, h => rungs.Contains(h.collider));
            string first = own < 0 ? "no ladder there" : own == 0 ? "the sky" : hits[0].collider.name;
            over[first] = over.TryGetValue(first, out int n) ? n + 1 : 1;
            RaycastHit rock = hits.FirstOrDefault(h => !rungs.Contains(h.collider) && (own < 0 || h.distance > hits[own].distance));
            if (own >= 0 && rock.collider != null)
            {
                deep.Add(hits[own].point.y - rock.point.y);
            }
        }
        Info("what lies over it, every metre of its line", string.Join(", ", over.Select(o => $"{o.Key} x{o.Value}")) + $"; the rock beneath it {string.Join(" ", deep.Select(d => d.ToString("0.0")))} m lower, from its foot up");
        Vector3 lowEnd = new Vector3(all.center.x, all.min.y, into.z > 0f ? all.min.z : all.max.z);
        yield return LookFrom(lowEnd - into * 22f + Vector3.up * 16f, all.center, "domeladder-view-front");
        yield return LookFrom(all.center + Vector3.right * 26f - into * 10f + Vector3.up * 6f, all.center, "domeladder-view-right");
        yield return LookFrom(all.center - Vector3.right * 26f - into * 10f + Vector3.up * 6f, all.center, "domeladder-view-left");
        yield return LookFrom(lowEnd - into * 6f + Vector3.up * 5f + Vector3.right * 3f, lowEnd + into * 2f + Vector3.up * 2f, "domeladder-view-foot");

        // The foot: the ground before the lowest rung.
        Vector3 bottom = new Vector3(all.center.x, all.min.y, into.z > 0f ? all.min.z : all.max.z);
        Vector3 Ground(Vector3 at) => Physics.RaycastAll(at + Vector3.up * 6f, Vector3.down, 30f, HelperFunctions.terrainMapMask).Where(h => !rungs.Contains(h.collider)).OrderBy(h => h.distance).Select(h => h.point).DefaultIfEmpty(at).First();
        Vector3 foot = Ground(bottom - into * 0.6f);
        yield return WarpOnto(Ground(bottom - into * 7f) + Vector3.up * 1.2f);
        local.data.lookValues = HelperFunctions.DirectionToLook((all.center - local.Head).normalized);
        yield return new WaitForSeconds(1f);
        Screenshot("domeladder-from-its-foot");
        yield return new WaitForSeconds(0.5f);
        yield return WarpOnto(Ground(bottom - into * 2f + Vector3.right * 5f) + Vector3.up * 1.2f);
        local.data.lookValues = HelperFunctions.DirectionToLook((bottom + into * 4f + Vector3.up * 3f - local.Head).normalized);
        yield return new WaitForSeconds(1f);
        Screenshot("domeladder-from-its-side");
        yield return new WaitForSeconds(0.5f);

        // Its own line, as a player steers along it: the middle of whichever piece is there, so far from its foot.
        List<Bounds> parts = rungs.Select(r => r.bounds).OrderBy(b => b.min.y).ToList();
        Vector3 along = Vector3.ProjectOnPlane(parts[parts.Count - 1].center - parts[0].center, Vector3.up).normalized;
        float begins = Vector3.Dot(parts[0].center, along) - parts[0].extents.z, ends = Vector3.Dot(parts[parts.Count - 1].center, along) + parts[parts.Count - 1].extents.z;
        Vector3 Line(float off)
        {
            float at = begins + off;
            Bounds here = parts.OrderBy(b => Mathf.Max(0f, Mathf.Abs(Vector3.Dot(b.center, along) - at) - b.extents.z)).ThenBy(b => b.min.y).First();
            Vector3 middle = here.center + along * (at - Vector3.Dot(here.center, along));
            RaycastHit hit = Physics.RaycastAll(new Vector3(middle.x, all.max.y + 3f, middle.z), Vector3.down, all.size.y + 6f, HelperFunctions.terrainMapMask).Where(h => rungs.Contains(h.collider)).OrderBy(h => h.distance).FirstOrDefault();
            return hit.collider != null ? hit.point : new Vector3(middle.x, here.center.y, middle.z);
        }
        float OffOf(Vector3 at) => Vector3.Dot(at, along) - begins;
        Vector3 lowestRung = Line(0.2f), before = Ground(lowestRung - along * 0.9f);
        Info("the dome ladder's own line", $"{along:F2} (its pieces look {into:F2}), {ends - begins:0.0} m level; the pieces' middles {string.Join(" ", parts.Select(b => b.center.x.ToString("0.00")))}; its lowest rung {lowestRung:F1}, the ground 0.9 m before it {before:F1}, 2 m before it {Ground(lowestRung - along * 2f):F1}");

        Harmony keys = new Harmony("ultimateascent.smoketest.domeladderalone");
        keys.Patch(AccessTools.Method(typeof(CharacterInput), "Sample"), postfix: new HarmonyMethod(typeof(Runner), nameof(ForceInput)));
        List<string> told = new List<string>();
        bool anyTop = false;
        try
        {
            foreach (string how in new[] { "walking", "running", "walking and jumping", "walking, from its lowest rung", "walking, from 4 m along it", "running, from 4 m along it" })
            {
                if (anyTop && how != "walking, from 4 m along it")
                {
                    // (One way up is enough; what it is like half way is told all the same.)
                    continue;
                }
                local.refs.climbing.StopAnyClimbing();
                bool onIt = how.Contains("from ");
                yield return WarpOnto((onIt ? Line(how.Contains("4 m") ? 4f : 0.4f) : before) + Vector3.up * 1f);
                if (!onIt)
                {
                    yield return UntilUp(local);
                }
                float start = local.Center.y, highest = start, higher = Time.time, began = Time.time, jump = 0f, onGround = 0f, climbing = 0f, furthest = 0f;
                bool top = false, pictured = false;
                List<string> track = new List<string>();
                float nextTrack = 0f;
                forcedMove = new Vector2(0f, 1f);
                forcedSprint = how.StartsWith("running");
                forcingInput = true;
                while (Time.time - began < 90f && Time.time - higher < 5f && !top)
                {
                    // Towards its middle, a metre and a half on.
                    Vector3 toward = Line(OffOf(local.Center) + 1.5f) + Vector3.up * 1f;
                    local.data.lookValues = HelperFunctions.DirectionToLook((toward - local.Center).normalized);
                    furthest = Mathf.Max(furthest, OffOf(local.Center));
                    if (Time.time >= nextTrack && track.Count < 14)
                    {
                        nextTrack = Time.time + 0.5f;
                        Vector3 rail = Line(OffOf(local.Center));
                        track.Add($"{OffOf(local.Center):0.0}/{Vector3.Dot(local.Center - rail, Vector3.Cross(Vector3.up, along)):0.0}/{local.Center.y - rail.y:0.0}{(local.data.isGrounded ? "" : "*")}");
                    }
                    local.data.currentStamina = Mathf.Max(local.data.currentStamina, 0.5f);
                    if (how.Contains("jumping") && Time.time - jump > 0.8f && !local.data.isClimbing)
                    {
                        jump = Time.time;
                        forcedJump = true;
                    }
                    onGround += local.data.isGrounded ? Time.deltaTime : 0f;
                    climbing += local.data.isClimbing ? Time.deltaTime : 0f;
                    if (local.Center.y > highest + 0.05f)
                    {
                        highest = local.Center.y;
                        higher = Time.time;
                    }
                    if (!pictured && Time.time - began > 4f)
                    {
                        pictured = true;
                        Screenshot("domeladder-" + how.Replace(",", "").Replace(' ', '-'));
                    }
                    top = local.Center.y > all.max.y - 1.2f;
                    yield return null;
                }
                forcingInput = false;
                anyTop |= top;
                float took = Time.time - began;
                told.Add($"{how}: {(top ? "up" : "only")} {highest - start:0.0} of {all.max.y - start:0.0} m in {took:0} s (on the ground {onGround:0.0} s, climbing {climbing:0.0} s)");
                Info($"up the dome's ladder {how}", told.Last() + $", {furthest:0.0} of {ends - begins:0.0} m along; at the end {(local.Center - lowestRung):F1} from its lowest rung; every half second (along/aside/over it, * in the air): {string.Join(" ", track)}");
            }
        }
        finally
        {
            forcingInput = false;
            keys.UnpatchSelf();
        }
        float slope = 90f - Vector3.Angle(piece.up, Vector3.up);
        string found = $"it leans at {slope:0} degrees (the game lets a scout take hold only of what is steeper than 50); {string.Join("; ", told)}";
        if (slope < 50f && !anyTop)
        {
            Info($"nobody gets up True Final Ascent's ladder here (ascent {target}; the same on 1, where none of this mod's rules are on)", found);
        }
        else
        {
            Check($"a scout gets up the dome's ladder one way or another (ascent {target})", anyTop, found);
        }
    }
}
