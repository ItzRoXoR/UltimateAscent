using System.Collections;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using Photon.Pun;
using UltimateAscent.Core;
using UltimateAscent.Features.Fixes;
using UnityEngine;
using Zorro.Core;

namespace UltimateAscent.SmokeTest;

/// <summary>Every mine and bomb of the Roots or the Tropics: does each go off under a scout's feet (minecheck, only when asked)?</summary>
internal sealed partial class Runner
{
    /// <summary>What a check of all the mushrooms holds back meanwhile: their blasts (the scout goes from one to the next), and the zombies.</summary>
    private static class StepQuiet
    {
        internal static bool On;

        internal static readonly System.Type[] Patches = { typeof(NoBlast), typeof(NoZombies) };

        [HarmonyPatch(typeof(AOE), nameof(AOE.Explode))]
        private static class NoBlast
        {
            [HarmonyPriority(Priority.First)]
            private static bool Prefix() => !On;
        }

        [HarmonyPatch(typeof(MushroomZombieSpawner), nameof(MushroomZombieSpawner.ReadyToSpawn))]
        private static class NoZombies
        {
            private static void Postfix(ref bool __result) => __result &= !On;
        }
    }

    /// <summary>One of the mushrooms that burst: how it is wired up, what of it notices a scout, and how it went when stepped on.</summary>
    private sealed class MineFacts
    {
        internal TriggerEvent mine;
        internal string kind;
        internal string group;
        internal Vector3 at;
        internal string wiring = "";
        /// <summary>The relay would look its number up in the wrong place (the caves'), and the number the fix sends for it means it again.</summary>
        internal bool misnumbered;
        internal bool renumbered;
        internal float scale;
        internal float upright;
        internal Collider[] feels;
        internal Collider[] solids;
        internal Bounds look;
        /// <summary>Standing places over what is seen of it, how many of those are on the mushroom itself, and at how many a scout's foot is in what notices them.</summary>
        internal int places;
        internal int onIt;
        internal int felt;
        /// <summary>How far what notices a scout sticks out over the ground beside it (its top above the lowest place to stand).</summary>
        internal float sticksOut;
        internal string stepped = "";
        internal bool burst;
        internal bool touched;
        internal int tries;
    }

    private static string PathUp(Transform t, int most)
    {
        List<string> names = new List<string>();
        for (; t != null && names.Count < most; t = t.parent)
        {
            names.Insert(0, t.name);
        }
        return string.Join("/", names);
    }

    private static MineFacts LookOver(TriggerEvent mine, float foot)
    {
        Transform t = mine.transform;
        MineFacts facts = new MineFacts { mine = mine, kind = MineKind(mine), group = PathUp(t.parent, 4), at = t.position, scale = t.lossyScale.y, upright = t.up.y };
        List<string> wrong = new List<string>();
        PhotonView view = mine.GetComponentInParent<PhotonView>(true);
        if (view == null)
        {
            wrong.Add("no network view above it");
        }
        else
        {
            if (view.ViewID == 0 || PhotonNetwork.GetPhotonView(view.ViewID) != view)
            {
                wrong.Add($"its view {view.ViewID} is not the one the game knows by that number");
            }
            if (!view.TryGetComponent(out TriggerRelay relay))
            {
                wrong.Add($"no relay beside its view ('{view.name}')");
            }
            else
            {
                int index = t.GetSiblingIndex();
                Transform child = index < relay.transform.childCount ? relay.transform.GetChild(index) : null;
                if (child != t)
                {
                    facts.misnumbered = true;
                    int number = CaveMushrooms.NumberOf(t);
                    facts.renumbered = number < 0 && relay.GetComponentsInChildren<TriggerEvent>(true).ElementAtOrDefault(-1 - number) == mine;
                    wrong.Add($"its number {index} means '{(child != null ? child.name : "nothing")}' to the relay '{relay.name}' (it hangs under '{t.parent.name}')");
                }
            }
            if (mine.gameObject.activeInHierarchy && mine.view != view)
            {
                wrong.Add("it has not taken its view");
            }
        }
        if (mine.triggerChance < 1f)
        {
            wrong.Add($"goes off by chance {mine.triggerChance}");
        }
        if (!mine.enabled)
        {
            wrong.Add("switched off");
        }
        if (mine.hasActivated || mine.hasTriggered)
        {
            wrong.Add($"gone off already (sent {mine.hasActivated}, burst {mine.hasTriggered})");
        }
        // Only what is on the same object calls it (there is no rigidbody above).
        facts.feels = mine.GetComponents<Collider>().Where(c => c.enabled && c.isTrigger).ToArray();
        facts.solids = mine.GetComponentsInChildren<Collider>(true).Where(c => c.enabled && c.gameObject.activeInHierarchy && !c.isTrigger).ToArray();
        if (facts.feels.Length == 0)
        {
            wrong.Add($"nothing on it notices a scout (triggers below it {mine.GetComponentsInChildren<Collider>(true).Count(c => c.isTrigger)})");
        }
        else if (facts.feels.All(c => Physics.GetIgnoreLayerCollision(c.gameObject.layer, LayerMask.NameToLayer("Character"))))
        {
            wrong.Add($"its layer {LayerMask.LayerToName(t.gameObject.layer)} does not meet scouts");
        }
        facts.wiring = string.Join(", ", wrong);

        Renderer[] looks = mine.GetComponentsInChildren<Renderer>().Where(r => r.enabled && !(r is ParticleSystemRenderer)).ToArray();
        if (looks.Length == 0 || facts.feels.Length == 0)
        {
            return facts;
        }
        facts.look = looks[0].bounds;
        foreach (Renderer r in looks)
        {
            facts.look.Encapsulate(r.bounds);
        }
        // Where a scout can stand on what is seen of it (a grid over the oval it fills), and whether their foot or shin there is in what notices them.
        const int Grid = 9;
        float lowest = float.PositiveInfinity;
        for (int i = 0; i < Grid; i++)
        {
            for (int j = 0; j < Grid; j++)
            {
                float u = (i + 0.5f) / Grid * 2f - 1f, v = (j + 0.5f) / Grid * 2f - 1f;
                if (u * u + v * v > 0.85f)
                {
                    continue;
                }
                Vector3 over = new Vector3(facts.look.center.x + u * facts.look.extents.x, facts.look.max.y + 0.4f, facts.look.center.z + v * facts.look.extents.z);
                if (!Physics.Raycast(over, Vector3.down, out RaycastHit floor, facts.look.size.y + 0.8f, HelperFunctions.AllPhysicalExceptCharacter, QueryTriggerInteraction.Ignore))
                {
                    continue;
                }
                facts.places++;
                facts.onIt += facts.solids.Contains(floor.collider) ? 1 : 0;
                lowest = Mathf.Min(lowest, floor.point.y);
                bool felt = false;
                for (float h = foot; h <= 0.9f && !felt; h += 0.1f)
                {
                    Vector3 leg = floor.point + Vector3.up * h;
                    felt = facts.feels.Any(c => (c.ClosestPoint(leg) - leg).sqrMagnitude < foot * foot);
                }
                facts.felt += felt ? 1 : 0;
            }
        }
        facts.sticksOut = facts.feels.Max(c => c.bounds.max.y) - lowest;
        return facts;
    }

    private static string Shape(Collider c)
    {
        switch (c)
        {
            case SphereCollider s: return $"sphere r {s.radius:0.###} at {s.center:F2}";
            case CapsuleCollider p: return $"capsule r {p.radius:0.###} h {p.height:0.###} at {p.center:F2}";
            case BoxCollider b: return $"box {b.size:F2} at {b.center:F2}";
            case MeshCollider m: return $"mesh '{m.sharedMesh?.name}' convex {m.convex}";
            default: return c.GetType().Name;
        }
    }

    /// <summary>Each in its turn, always the nearest to the last.</summary>
    private static IEnumerable<MineFacts> InTurn(IEnumerable<MineFacts> some, Vector3 at)
    {
        List<MineFacts> left = some.ToList();
        while (left.Count > 0)
        {
            MineFacts next = left[0];
            foreach (MineFacts f in left)
            {
                next = (f.at - at).sqrMagnitude < (next.at - at).sqrMagnitude ? f : next;
            }
            left.Remove(next);
            at = next.at;
            yield return next;
        }
    }

    /// <summary>
    /// The scout dropped onto a mushroom, up to so many times: onto its middle, from higher up, then a little beside it
    /// (one growing down from an overhang: their body against it, on the side it grows to), till it has noticed them.
    /// </summary>
    private IEnumerator StepOnto(Character local, MineFacts next, int tries)
    {
        Vector3 middle = next.look.center;
        float top = Physics.Raycast(new Vector3(middle.x, next.look.max.y + 0.3f, middle.z), Vector3.down, out RaycastHit cap, next.look.size.y + 1f, HelperFunctions.AllPhysicalExceptCharacter, QueryTriggerInteraction.Ignore) ? cap.point.y : next.look.max.y;
        for (int attempt = 0; attempt < tries && !next.mine.hasActivated && !next.mine.hasTriggered; attempt++)
        {
            next.tries++;
            Vector3 beside = attempt == 2 ? Quaternion.Euler(0f, 137f, 0f) * Vector3.forward * 0.35f : Vector3.zero;
            Vector3 onto = attempt > 0 && next.upright < 0.3f
                ? next.feels[0].bounds.center + next.mine.transform.up * (attempt == 1 ? 1.1f : 0.8f)
                : new Vector3(middle.x, top + (attempt == 1 ? 1.7f : 1.25f), middle.z) + beside;
            int touchesBefore = MineWatch.Touches.Count;
            System.Action warp = () => local.photonView.RPC("WarpPlayerRPC", RpcTarget.All, onto, false);
            if (OtherHost.Leads)
            {
                // (Only the host warps a scout.)
                OtherHost.Acts(warp);
            }
            else
            {
                warp();
            }
            yield return null;
            float until = Time.time + 2.2f, downAt = -1f;
            while (Time.time < until && (local.warping || !next.mine.hasActivated))
            {
                yield return new WaitForFixedUpdate();
                if (!local.warping && !next.mine.hasActivated && local.data.isGrounded)
                {
                    // On its feet: half a second more there.
                    downAt = downAt < 0f ? Time.time : downAt;
                    if (Time.time - downAt > 0.5f)
                    {
                        break;
                    }
                }
            }
            next.touched |= MineWatch.Touches.Skip(touchesBefore).Any(t => t.mine == next.mine);
            next.stepped = $"the scout {(local.data.isGrounded ? "standing" : "in the air")} {Vector3.ProjectOnPlane(local.Center - middle, Vector3.up).magnitude:0.00} m from its middle, hips {local.Center.y - top:0.00} m above its top, touched {next.touched}, noticed {next.mine.hasActivated}";
        }
        // Its burst comes at the end of the frame it is told in.
        for (int frame = 0; frame < 4 && !next.mine.hasTriggered; frame++)
        {
            yield return null;
        }
        next.burst = next.mine.hasTriggered;
    }

    /// <summary>Everything else on the map that goes off by its number (geysers, jellyfish...), by name: how many, and how many the relay would look up in the wrong place.</summary>
    private static string OthersNumbered()
    {
        List<(string name, bool wrong)> others = new List<(string, bool)>();
        foreach (TriggerEvent other in FindObjectsByType<TriggerEvent>(FindObjectsInactive.Include, FindObjectsSortMode.None).Where(t => t.gameObject.scene.IsValid() && MineKind(t) == null))
        {
            PhotonView view = other.GetComponentInParent<PhotonView>(true);
            others.Add((other.name.Split('(')[0].Trim(), view == null || !view.TryGetComponent(out TriggerRelay _) || other.transform.parent != view.transform));
        }
        foreach (SlipperyJellyfish jelly in FindObjectsByType<SlipperyJellyfish>(FindObjectsInactive.Include, FindObjectsSortMode.None).Where(j => j.gameObject.scene.IsValid()))
        {
            TriggerRelay relay = jelly.GetComponentInParent<TriggerRelay>(true);
            others.Add((jelly.name.Split('(')[0].Trim(), relay == null || jelly.transform.parent != relay.transform));
        }
        return string.Join(", ", others.GroupBy(o => o.name).OrderBy(g => g.Key).Select(g => $"{g.Count()} x {g.Key} ({g.Count(o => o.wrong)} wrong)").DefaultIfEmpty("none"));
    }

    /// <summary>
    /// The Roots or the Tropics (any ascent). Every mushroom that bursts is looked over:
    /// its wiring (the network view it speaks through, the relay's number for it), what of it notices a scout and what is
    /// solid, and over how much of what is seen of it a scout's foot would be noticed. Then the scout is dropped onto
    /// each that has not gone off yet, up to three times (their blasts held back, so the scout gets to the next), and
    /// the ones that stay silent are told with all of that and pictured.
    /// </summary>
    private IEnumerator MineStepChecks()
    {
        Character local = Local;
        if (Map.CurrentPlace != Place.Roots && Map.CurrentPlace != Place.Tropics)
        {
            MapHandler.JumpToSegment(Segment.Tropics);
            yield return new WaitForSeconds(8f);
        }
        Place place = Map.CurrentPlace;
        if (place != Place.Roots && place != Place.Tropics)
        {
            Fail("the Roots or the Tropics", $"{place}");
            yield break;
        }
        Vector3 home = local.Center;
        Info("what else on this map goes off by its number", OthersNumbered());

        // The scout's own colliders, standing: the lowest is what steps on things.
        List<(string name, float radius, float low)> body = new List<(string, float, float)>();
        foreach (KeyValuePair<Collider, Character> part in CharacterRagdoll.COLLIDERS_TO_CHARACTERS.Where(p => p.Value == local && p.Key != null && p.Key.enabled))
        {
            CapsuleCollider capsule = part.Key as CapsuleCollider;
            body.Add((part.Key.transform.parent != null ? part.Key.transform.parent.name : part.Key.name, capsule != null ? capsule.radius * Mathf.Max(Mathf.Abs(capsule.transform.lossyScale.x), Mathf.Abs(capsule.transform.lossyScale.z)) : 0f, part.Key.bounds.min.y));
        }
        float ground = GroundUnder(local.Center).y;
        body.Sort((a, b) => a.low.CompareTo(b.low));
        float foot = Mathf.Clamp(body.Count > 0 ? body[0].radius : 0.12f, 0.05f, 0.3f);
        Info("the scout's own solid parts, from the lowest", string.Join("; ", body.Take(8).Select(b => $"{b.name} r {b.radius:0.00} from {b.low - ground:0.00} m above the ground")) + $"; {body.Count} in all, all of them registered of {local.refs.ragdoll.colliderList.Count}");

        List<MineFacts> all = new List<MineFacts>();
        foreach (TriggerEvent mine in FindObjectsByType<TriggerEvent>(FindObjectsInactive.Include, FindObjectsSortMode.None).Where(m => MineKind(m) != null && m.gameObject.scene.IsValid()))
        {
            all.Add(LookOver(mine, foot));
            if (all.Count % 40 == 0)
            {
                yield return null;
            }
        }
        foreach (IGrouping<string, MineFacts> kind in all.GroupBy(f => f.kind))
        {
            MineFacts one = kind.FirstOrDefault(f => f.feels.Length > 0) ?? kind.First();
            Info($"every {kind.Key} on the map", $"{kind.Count()}, {kind.Count(f => f.mine.gameObject.activeInHierarchy)} of them in the part of the map the scout is in; size {kind.Min(f => f.scale):0.00}-{kind.Max(f => f.scale):0.00}; "
                + $"noticed by [{string.Join(" | ", kind.SelectMany(f => f.feels.Select(Shape)).Distinct().Take(6))}] on layer {LayerMask.LayerToName(one.mine.gameObject.layer)}, solid [{string.Join(" | ", kind.SelectMany(f => f.solids.Select(Shape)).Distinct().Take(6))}]; "
                + $"when it goes off [{string.Join(", ", Enumerable.Range(0, one.mine.triggerEvent.GetPersistentEventCount()).Select(i => $"{(one.mine.triggerEvent.GetPersistentTarget(i) is Object target && target != null ? $"{target.GetType().Name} '{target.name}'" : "nothing")}.{one.mine.triggerEvent.GetPersistentMethodName(i)}"))}]");
        }
        List<MineFacts> here = all.Where(f => f.mine.gameObject.activeInHierarchy).ToList();
        foreach (IGrouping<string, MineFacts> group in here.GroupBy(f => $"{f.kind} under {f.group}").OrderBy(g => g.Key))
        {
            Info($"where they hang: {group.Key}", $"{group.Count()}, wired wrong {group.Count(f => f.wiring != "" && !f.wiring.StartsWith("gone off"))}");
        }
        List<MineFacts> misnumbered = here.Where(f => f.misnumbered).ToList();
        Info("the ones the game's relay looks up in the wrong place", $"{misnumbered.Count} ({string.Join(", ", misnumbered.GroupBy(f => f.kind).Select(g => $"{g.Count()} x {g.Key}"))}); the fix's number for them means them again: {misnumbered.Count(f => f.renumbered)}");
        List<MineFacts> miswired = here.Where(f => f.wiring != "").ToList();
        Info("wired wrong, or gone off already", miswired.Count == 0 ? "none" : $"{miswired.Count}: {string.Join("; ", miswired.Take(12).Select(f => $"{f.kind} at {f.at:F0}: {f.wiring}"))}");
        string Spread(IEnumerable<MineFacts> some)
        {
            List<float> shares = some.Where(f => f.places > 0).Select(f => (float)f.felt / f.places).ToList();
            return $"nowhere {shares.Count(s => s <= 0f)}, under a quarter {shares.Count(s => s > 0f && s < 0.25f)}, a quarter to a half {shares.Count(s => s >= 0.25f && s < 0.5f)}, over a half {shares.Count(s => s >= 0.5f && s < 0.95f)}, all of it {shares.Count(s => s >= 0.95f)}";
        }
        foreach (IGrouping<string, MineFacts> kind in here.GroupBy(f => f.kind))
        {
            Info($"over how much of a {kind.Key} a foot is noticed", Spread(kind) + $"; the seen size {kind.Average(f => f.look.size.x):0.0} x {kind.Average(f => f.look.size.y):0.0} x {kind.Average(f => f.look.size.z):0.0} m on average; stood on itself at {(float)kind.Sum(f => f.onIt) / Mathf.Max(1, kind.Sum(f => f.places)):P0} of the places; "
                + $"what notices sticks out {kind.Min(f => f.sticksOut):0.00} to {kind.Max(f => f.sticksOut):0.00} m");
        }

        Harmony watch = new Harmony("UltimateAscent.SmokeTest.minecheck");
        float speedWas = Time.timeScale;
        Protect(true);
        MineWatch.Clear();
        foreach (System.Type patch in MineWatch.Patches.Concat(StepQuiet.Patches))
        {
            watch.CreateClassProcessor(patch).Patch();
        }
        MineWatch.Listening = StepQuiet.On = true;
        HeldWeather.Hold(true);
        try
        {
            foreach (MushroomZombie zombie in FindObjectsByType<MushroomZombie>(FindObjectsSortMode.None).Where(z => z.photonView != null && z.photonView.IsMine))
            {
                PhotonNetwork.Destroy(zombie.gameObject);
            }
            // The game runs twice as fast meanwhile: the same physics steps, only sooner.
            Time.timeScale = 2f;
            // The ones the relay looks up in the wrong place, first by the game's own numbers: noticed, but do they burst?
            CaveMushrooms.Off = true;
            float began = Time.realtimeSinceStartup;
            foreach (MineFacts f in InTurn(misnumbered.Where(f => !f.mine.hasActivated && f.look.size.y > 0f), local.Center))
            {
                if (!f.mine.hasActivated)
                {
                    yield return StepOnto(local, f, 1);
                }
            }
            CaveMushrooms.Off = false;
            Check("by the game's own numbers the ones in the wrong place for the relay notice the scout, but none bursts (the bug)", misnumbered.Count == 0 || (misnumbered.Count(f => f.mine.hasActivated) >= misnumbered.Count * 0.9f && misnumbered.All(f => !f.mine.hasTriggered)),
                $"{misnumbered.Count(f => f.mine.hasActivated)} of {misnumbered.Count} noticed the scout, {misnumbered.Count(f => f.mine.hasTriggered)} burst, in {Time.realtimeSinceStartup - began:0} s");
            foreach (MineFacts f in misnumbered.Where(f => !f.mine.hasTriggered))
            {
                // As if never touched, for the fix's turn.
                f.mine.hasActivated = false;
                f.touched = f.burst = false;
                f.tries = 0;
            }

            // Then all of them, with the fix.
            List<MineFacts> left = here.Where(f => !f.mine.hasTriggered && !f.mine.hasActivated && f.look.size.y > 0f).ToList();
            int asked = left.Count, side = 0, sentBefore = CaveMushrooms.WentOff;
            began = Time.realtimeSinceStartup;
            List<MineFacts> done = new List<MineFacts>();
            foreach (MineFacts next in InTurn(left, local.Center))
            {
                if (next.mine.hasTriggered)
                {
                    // Off already: the scout brushed it on the way past.
                    next.burst = true;
                    next.stepped = "touched on the way to another";
                    side++;
                    continue;
                }
                done.Add(next);
                yield return StepOnto(local, next, 3);
                if (done.Count % 100 == 0)
                {
                    Info("stepping on the mushrooms", $"{done.Count} stepped on, {left.Count - done.Count - side} left, after {Time.realtimeSinceStartup - began:0} s");
                }
                if (Time.realtimeSinceStartup - began > 420f)
                {
                    Info("stepping on the mushrooms stops here", $"{left.Count - done.Count - side} left untried after {Time.realtimeSinceStartup - began:0} s");
                    break;
                }
            }
            Time.timeScale = speedWas;
            List<MineFacts> silent = done.Where(f => !f.burst).ToList();
            string Tell(MineFacts f) => $"{f.kind} at {f.at:F1} (size {f.scale:0.00}, upright {f.upright:0.00}, under '{f.mine.transform.parent.name}'): {(f.wiring != "" ? f.wiring + "; " : "")}noticed over {f.felt}/{f.places} of it, on it {f.onIt}, sticks out {f.sticksOut:0.00} m; {f.stepped}";
            Info("stepped on", $"{done.Count} of {asked}, counted by their bursts ({side} more went off as the scout brushed them) in {Time.realtimeSinceStartup - began:0} s; at the first try {done.Count(f => f.burst && f.tries == 1)}, at a later one {done.Count(f => f.burst && f.tries > 1)}, never {silent.Count}; "
                + string.Join(", ", done.GroupBy(f => f.kind).Select(g => $"{g.Key}: {g.Count(f => f.burst)} of {g.Count()}")));
            Info("went off only at a later try", string.Join(" || ", done.Where(f => f.burst && f.tries > 1).Take(15).Select(Tell).DefaultIfEmpty("none")));
            Info("the ones in the wrong place for the relay, stepped on", $"{done.Count(f => f.misnumbered && f.burst)} of {done.Count(f => f.misnumbered)} went off ({CaveMushrooms.WentOff - sentBefore} by the fix's number; as the scout brushed them {all.Count(f => f.misnumbered && f.burst) - done.Count(f => f.misnumbered && f.burst)})");
            Check($"every mine and bomb of the {place} goes off under a scout", silent.Count == 0, silent.Count == 0 ? $"{done.Count} stepped on" : $"{silent.Count} silent: {string.Join(" || ", silent.Take(25).Select(Tell))}");
            Info("noticed the scout, yet silent", $"{silent.Count(f => f.mine.hasActivated)}");
            Info("by the look alone (no foot noticed anywhere on it)", $"{here.Count(f => f.places > 0 && f.felt == 0)} of {here.Count}; of those stepped on {done.Count(f => f.felt == 0 && f.places > 0)}, silent {silent.Count(f => f.felt == 0 && f.places > 0)}");
            int picture = 0;
            foreach (MineFacts f in silent.GroupBy(f => f.kind).SelectMany(g => g.Take(3)))
            {
                local.photonView.RPC("WarpPlayerRPC", RpcTarget.All, f.look.center + Vector3.up * (f.look.extents.y + 1.25f), false);
                yield return new WaitForSeconds(1.5f);
                yield return ClownPicture(f.look.center, $"silent-mine-{++picture}");
            }
        }
        finally
        {
            Time.timeScale = speedWas;
            CaveMushrooms.Off = false;
            MineWatch.Listening = StepQuiet.On = false;
            HeldWeather.Hold(false);
            watch.UnpatchSelf();
            local.photonView.RPC("WarpPlayerRPC", RpcTarget.All, home + Vector3.up * 0.3f, false);
        }
        yield return new WaitForSeconds(1.5f);
    }
}
