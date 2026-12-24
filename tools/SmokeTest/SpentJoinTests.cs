using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using Photon.Pun;
using UltimateAscent.Features.Fixes;
using UnityEngine;
using Zorro.Core;

namespace UltimateAscent.SmokeTest;

/// <summary>
/// The Alps' flash plants and the exit of the Mesa's temple, gone off before a player joined, have done so on that player's
/// map too (see <see cref="SpentTriggers"/>; flashjoin and exitjoin, only when asked).
/// </summary>
internal sealed partial class Runner
{
    /// <summary>Whose flash (or blast) went off, each time.</summary>
    [HarmonyPatch(typeof(AOE), nameof(AOE.Explode))]
    private static class Flashes
    {
        internal static readonly List<TriggerEvent> Seen = new List<TriggerEvent>();

        private static void Prefix(AOE __instance)
        {
            TriggerEvent whose = __instance.GetComponentInParent<TriggerEvent>(true);
            if (whose != null)
            {
                Seen.Add(whose);
            }
        }
    }

    /// <summary>What the scout has come into that goes off.</summary>
    [HarmonyPatch(typeof(TriggerEvent), nameof(TriggerEvent.OnTriggerEnter))]
    private static class CameInto
    {
        internal static readonly HashSet<TriggerEvent> Those = new HashSet<TriggerEvent>();

        private static void Prefix(TriggerEvent __instance, Collider other)
        {
            if (!other.isTrigger && CharacterRagdoll.TryGetCharacterFromCollider(other, out Character who) && who.IsLocal)
            {
                Those.Add(__instance);
            }
        }
    }

    private static bool IsFlashPlant(TriggerEvent one) => one.onlyOnce && one.name.StartsWith("FlashPlant");

    private static Animator RockOf(TriggerEvent one) => Enumerable.Range(0, one.triggerEvent.GetPersistentEventCount()).Select(i => one.triggerEvent.GetPersistentTarget(i) as Animator).FirstOrDefault(a => a != null);

    private static bool IsTempleExit(TriggerEvent one) => one.onlyOnce && RockOf(one) != null;

    private static TriggerEvent[] Around(Func<TriggerEvent, bool> which) => FindObjectsByType<TriggerEvent>(FindObjectsInactive.Exclude, FindObjectsSortMode.None).Where(t => which(t) && t.GetComponentInParent<TriggerRelay>(true) != null).ToArray();

    /// <summary>On to the next part of the map that has such things, as the host (none has: the scout stays).</summary>
    private static IEnumerator OnTo(Func<TriggerEvent, bool> which)
    {
        if (Around(which).Length > 0)
        {
            yield break;
        }
        MapHandler map = Singleton<MapHandler>.Instance;
        int part = FindObjectsByType<TriggerEvent>(FindObjectsInactive.Include, FindObjectsSortMode.None).Where(which)
            .Select(t => Array.FindIndex(map.segments, s => s != null && s.segmentParent != null && t.transform.IsChildOf(s.segmentParent.transform)))
            .Where(i => i > (int)MapHandler.CurrentSegmentNumber).DefaultIfEmpty(-1).Min();
        if (part > 0)
        {
            MapHandler.JumpToSegment((Segment)part);
            yield return new WaitForSeconds(8f);
        }
    }

    /// <summary>The numbers a host's game would tell of these by (counted here, beside the mod's own way).</summary>
    private static int[] NumbersOf(IEnumerable<TriggerEvent> some) => some.SelectMany(one =>
    {
        TriggerRelay relay = one.GetComponentInParent<TriggerRelay>(true);
        return new[] { relay.GetComponent<PhotonView>().ViewID, Array.IndexOf(relay.GetComponentsInChildren<TriggerEvent>(true), one) };
    }).ToArray();

    /// <summary>The scout is put there (only the host may, so for a moment this game acts as its).</summary>
    private static void PutScout(Character local, Vector3 at)
    {
        void Warp() => local.photonView.RPC("WarpPlayerRPC", RpcTarget.All, at, false);
        if (OtherHost.Leads)
        {
            OtherHost.Acts(Warp);
        }
        else
        {
            Warp();
        }
    }

    /// <summary>The scout is put against it from one side after another, till they have come into what notices them (it grows on walls, too).</summary>
    private static IEnumerator ComeInto(Character local, TriggerEvent one)
    {
        CameInto.Those.Remove(one);
        Transform t = one.transform;
        Vector3 middle = one.GetComponent<Collider>().bounds.center;
        foreach (Vector3 side in new[] { Vector3.up, t.up, t.forward, -t.forward, t.right, -t.right })
        {
            PutScout(local, middle + side * 0.7f);
            for (float until = Time.time + 1.5f; Time.time < until && !CameInto.Those.Contains(one);)
            {
                yield return new WaitForFixedUpdate();
            }
            if (CameInto.Those.Contains(one))
            {
                break;
            }
        }
        // It goes off at the end of the frame it is told in, and its flash starts in the next.
        for (int frame = 0; frame < 6; frame++)
        {
            yield return null;
        }
    }

    /// <summary>What the host's game answered the made-up player who joined.</summary>
    private static int[] HostTells()
    {
        OtherHost.Visit();
        SpentMessages.Sent.Clear();
        OtherHost.Says(OtherHost.Actor, SpentAsk);
        return SpentMessages.Sent.Where(s => s.kind == SpentTold && s.to == OtherHost.Actor).Select(s => s.args.Length == 1 ? s.args[0] as int[] : null).LastOrDefault();
    }

    /// <summary>
    /// The Alps' flash plants. As the host the scout sets some off, and a player who joined is told which. Then this game is
    /// a joiner's, and plants nobody has touched here have flashed for the others: first without the fix, then with it.
    /// </summary>
    private IEnumerator FlashJoinCheck()
    {
        Character local = Local;
        Harmony watch = new Harmony("UltimateAscent.SmokeTest.flashjoin");
        foreach (Type patch in new[] { typeof(SpentMessages), typeof(HostNamed), typeof(Flashes), typeof(CameInto) })
        {
            watch.CreateClassProcessor(patch).Patch();
        }
        float speedWas = Time.timeScale;
        Vector3 home = local.Center;
        Protect(true);
        try
        {
            yield return OnTo(IsFlashPlant);
            TriggerEvent[] all = Around(IsFlashPlant);
            if (all.Length < 12)
            {
                Fail("a part of the map with flash plants", $"{Core.Map.CurrentPlace}, {all.Length} plants");
                yield break;
            }
            home = local.Center;
            HeldWeather.Hold(true);
            Segment part = MapHandler.CurrentSegmentNumber;
            Time.timeScale = 2f;
            GameObject Orb(TriggerEvent t) => t.transform.Find("Mesh/Orb").gameObject;
            GameObject Flash(TriggerEvent t) => t.transform.Find("Explosion")?.gameObject;
            bool Fresh(TriggerEvent t) => t.gameObject.activeInHierarchy && Orb(t).activeSelf && Flash(t) != null && !Flash(t).activeSelf && !t.hasTriggered && !t.hasActivated;
            bool Used(TriggerEvent t) => t.gameObject.activeInHierarchy && !Orb(t).activeSelf && t.hasTriggered && t.hasActivated;
            TriggerEvent[] near = all.Where(Fresh).OrderBy(t => (t.transform.position - home).sqrMagnitude).ToArray();
            Info("the flash plants", $"{all.Length} in {Core.Map.CurrentPlace}, {near.Length} fresh, the nearest {Vector3.Distance(home, near[0].transform.position):0} m from the start of this part; what notices a scout: {string.Join("; ", near.Take(4).Select(t => $"{t.GetComponent<Collider>().bounds.size.x:0.0} m wide, its top points up {t.transform.up.y:0.0}"))}");

            // As the host.
            Flashes.Seen.Clear();
            TriggerEvent[] stepped = near.Take(3).ToArray();
            foreach (TriggerEvent t in stepped)
            {
                yield return ComeInto(local, t);
            }
            TriggerEvent[] used = all.Where(t => t.hasTriggered).ToArray();
            Check("as the host: the flash plants the scout comes into flash, and their orb is out", stepped.All(t => Used(t) && Flashes.Seen.Contains(t)) && used.All(Used), $"{stepped.Count(Used)} of {stepped.Length} used, {stepped.Count(Flashes.Seen.Contains)} flashes; {used.Length} used in all");
            int[] told = HostTells();
            Check("the host tells a player who joined exactly which have flashed", told != null && told.Length == 2 * used.Length && MeantBy(told).SetEquals(used) && told.SequenceEqual(NumbersOf(MeantBy(told))), $"{SpentMessages.Told}; {(told != null ? told.Length / 2 : 0)} told of {used.Length}");

            // This game as a joiner's: three nobody has touched here have flashed for the others.
            TriggerEvent[] theirs = near.Where(Fresh).Take(3).ToArray();
            int lastRevived = Singleton<MapHandler>.Instance.LastRevivedSegment;
            SpentMessages.Sent.Clear();
            Flashes.Seen.Clear();
            OtherHost.Enter();
            SpentTriggers.Off = true;
            MapHandler.SetSegmentOnSpawn(part, lastRevived);
            yield return ComeInto(local, theirs[0]);
            Check("a joiner without the fix: a used one looks fresh, and nothing happens in it (the bug)", SpentMessages.Sent.Count == 0 && theirs.All(Fresh) && CameInto.Those.Contains(theirs[0]) && Flashes.Seen.Count == 0,
                $"{theirs.Count(Fresh)} of {theirs.Length} look fresh; the scout came into one: {CameInto.Those.Contains(theirs[0])}, flashes {Flashes.Seen.Count}; asked {SpentMessages.Told}");
            SpentTriggers.Off = false;
            MapHandler.SetSegmentOnSpawn(part, lastRevived);
            bool asked = SpentMessages.Sent.Count == 1 && SpentMessages.Sent[0].to == OtherHost.Actor && SpentMessages.Sent[0].kind == SpentAsk;
            int before = SpentTriggers.CaughtUp;
            OtherHost.Says(OtherHost.Actor, SpentTold, ((object[])ThroughPhoton(new object[] { SpentTold, NumbersOf(theirs) }))[1]);
            bool atOnce = theirs.All(Used);
            yield return new WaitForSeconds(1f);
            TriggerEvent[] others = all.Except(used).Except(theirs).ToArray();
            Check("a joiner's game asks the host, and then those have no orb there either, and all the others still do", asked && atOnce && theirs.All(Used) && others.All(Fresh), $"asked {SpentMessages.Told}; {theirs.Count(Used)} of {theirs.Length} used ({SpentTriggers.CaughtUp - before} told), {others.Count(Fresh)} of {others.Length} others fresh");
            Check("they do not flash for it", Flashes.Seen.Count == 0 && theirs.All(t => Flash(t) != null && !Flash(t).activeSelf), $"{Flashes.Seen.Count} flashes");
            foreach (TriggerEvent t in theirs.Take(2))
            {
                yield return ComeInto(local, t);
            }
            Check("nothing happens as the scout comes into them", theirs.Take(2).All(CameInto.Those.Contains) && Flashes.Seen.Count == 0 && theirs.All(Used), $"came into {theirs.Count(CameInto.Those.Contains)}, flashes {Flashes.Seen.Count}");

            // What flashes from now on does so here too, on a guest's game and, once this game is the host's, under the scout.
            TriggerEvent[] last = near.Where(Fresh).Take(2).ToArray();
            OtherHost.Calls(last[0].GetComponentInParent<PhotonView>(), nameof(TriggerRelay.RPCA_Trigger), last[0].transform.GetSiblingIndex());
            yield return new WaitForSeconds(1f);
            Check("one that flashes later does so on the joiner's game as well", Used(last[0]) && Flashes.Seen.Contains(last[0]), $"used {Used(last[0])}, {Flashes.Seen.Count} flash");
            OtherHost.Remove();
            yield return new WaitForSeconds(0.3f);
            TriggerEvent[] now = all.Where(Used).ToArray();
            Check("a joiner who becomes the host later can tell the next one of all of them", MeantBy(SpentTriggers.Spent()).SetEquals(now) && now.Length == used.Length + theirs.Length + 1, $"{SpentTriggers.Spent().Length / 2} known, {now.Length} used");
            yield return ComeInto(local, last[1]);
            Check("as the host after that, a fresh one flashes as the scout comes into it", Used(last[1]) && Flashes.Seen.Contains(last[1]), $"came into it {CameInto.Those.Contains(last[1])}, used {Used(last[1])}");
        }
        finally
        {
            Time.timeScale = speedWas;
            SpentTriggers.Off = false;
            HeldWeather.Hold(false);
            if (OtherHost.Here)
            {
                OtherHost.Remove();
            }
            watch.UnpatchSelf();
            PutScout(local, home + Vector3.up * 0.3f);
        }
        yield return new WaitForSeconds(1.5f);
    }

    /// <summary>
    /// The places a scout fits in, a metre apart, that can be got to from there within 40 m, and how many of them are under
    /// the open sky (it stops at 300 of those).
    /// </summary>
    private static (int places, int outside) WayOut(Vector3 from)
    {
        Physics.SyncTransforms();
        int solid = HelperFunctions.AllPhysicalExceptCharacter;
        bool Fits(Vector3 at) => !Physics.CheckSphere(at, 0.4f, solid, QueryTriggerInteraction.Ignore);
        // (Both ways: a rock's faces stop a line only from outside.)
        bool Between(Vector3 a, Vector3 b) => !Physics.Linecast(a, b, solid, QueryTriggerInteraction.Ignore) && !Physics.Linecast(b, a, solid, QueryTriggerInteraction.Ignore);
        Queue<Vector3Int> next = new Queue<Vector3Int>();
        HashSet<Vector3Int> seen = new HashSet<Vector3Int> { Vector3Int.zero };
        next.Enqueue(Vector3Int.zero);
        int places = 0, outside = 0;
        while (next.Count > 0 && outside < 300 && places < 60000)
        {
            Vector3Int cell = next.Dequeue();
            Vector3 at = from + cell;
            places++;
            outside += Physics.Raycast(at, Vector3.up, 200f, solid, QueryTriggerInteraction.Ignore) ? 0 : 1;
            foreach (Vector3Int step in new[] { Vector3Int.up, Vector3Int.down, Vector3Int.left, Vector3Int.right, Vector3Int.forward, Vector3Int.back })
            {
                Vector3Int to = cell + step;
                if (Mathf.Abs(to.x) <= 40 && Mathf.Abs(to.z) <= 40 && to.y >= -15 && to.y <= 40 && !seen.Contains(to) && Fits(from + to) && Between(at, from + to))
                {
                    seen.Add(to);
                    next.Enqueue(to);
                }
            }
        }
        return (places, outside);
    }

    /// <summary>The exit from within, looking up at the rock, and from outside above it.</summary>
    private IEnumerator ExitPictures(Vector3 from, Bounds rock, string name)
    {
        GameObject holder = new GameObject("UltimateAscentTestCamera");
        try
        {
            Camera camera = holder.AddComponent<Camera>();
            camera.depth = (Camera.main != null ? Camera.main.depth : 0f) + 10f;
            camera.fieldOfView = 80f;
            camera.nearClipPlane = 0.05f;
            camera.farClipPlane = 1500f;
            Vector3 along = Vector3.ProjectOnPlane(rock.center - from, Vector3.up).normalized;
            foreach ((string side, Vector3 at, Vector3 to) in new[]
            {
                ("inside", from - along * 4f + Vector3.up, Vector3.Lerp(from, rock.center, 0.7f)),
                ("outside", rock.center + along * 28f + Vector3.up * 22f, rock.center),
            })
            {
                holder.transform.position = at;
                holder.transform.LookAt(to);
                yield return new WaitForSeconds(0.4f);
                Screenshot($"temple-exit-{side}-{name}");
                yield return new WaitForSeconds(0.3f);
            }
        }
        finally
        {
            Destroy(holder);
        }
    }

    /// <summary>
    /// The exit of the Mesa's temple. As the host the scout opens it, and a player who joined is told. Then this game's map
    /// is made a joiner's (the rock in the exit shut again): first without the fix (the scout stands in the exit and it stays
    /// shut), then with it (the rock is where it is for the others at once, though nobody sees it).
    /// </summary>
    private IEnumerator ExitJoinCheck()
    {
        Character local = Local;
        Harmony watch = new Harmony("UltimateAscent.SmokeTest.exitjoin");
        foreach (Type patch in new[] { typeof(SpentMessages), typeof(HostNamed), typeof(CameInto) })
        {
            watch.CreateClassProcessor(patch).Patch();
        }
        Vector3 home = local.Center;
        Protect(true);
        try
        {
            yield return OnTo(IsTempleExit);
            TriggerEvent exit = Around(IsTempleExit).FirstOrDefault();
            if (exit == null)
            {
                Fail("a part of the map with the temple", $"{Core.Map.CurrentPlace}");
                yield break;
            }
            home = local.Center;
            HeldWeather.Hold(true);
            Segment part = MapHandler.CurrentSegmentNumber;
            Animator rock = RockOf(exit);
            MeshCollider stone = rock.GetComponentInChildren<MeshCollider>();
            Collider notices = exit.GetComponent<Collider>();
            (Vector3 at, Quaternion turn, Vector3 size) Pose() => (stone.transform.position, stone.transform.rotation, stone.transform.lossyScale);
            float Apart((Vector3 at, Quaternion turn, Vector3 size) a, (Vector3 at, Quaternion turn, Vector3 size) b) => Vector3.Distance(a.at, b.at) + Quaternion.Angle(a.turn, b.turn) / 90f + Vector3.Distance(a.size, b.size);
            Bounds shutBounds = stone.bounds;
            var shut = Pose();
            string Clips() => string.Join(", ", rock.runtimeAnimatorController.animationClips.Select(c => $"'{c.name}' {c.length:0.00} s, loops {c.isLooping}, events {string.Join("+", c.events.Select(e => $"{e.functionName}@{e.time:0.00}").DefaultIfEmpty("none"))}"));
            Info("the temple's exit", $"in {Core.Map.CurrentPlace}, {Vector3.Distance(home, shutBounds.center):0} m from the start of this part; the rock {shutBounds.size:F1} at {shutBounds.center:F1}, what notices a scout {notices.bounds.size:F1} at {notices.bounds.center:F1}; its animator: layers {rock.layerCount}, culling {rock.cullingMode}, update {rock.updateMode}, keeps its state when off {rock.keepAnimatorStateOnDisable}, clips {Clips()}");

            // Can a scout get out from where they set it off? (Every place they fit in, from one to the next, till the open sky.)
            Vector3 from = notices.bounds.center;
            (int places, int outside) shutWay = WayOut(from);
            Info("the way out before it opens", $"{shutWay.places} places a metre apart from where the scout sets it off, {shutWay.outside} of them under the open sky");
            yield return ExitPictures(from, shutBounds, "shut");

            // As the host: the scout goes into the exit, and the rock moves.
            CameInto.Those.Clear();
            PutScout(local, from);
            float began = Time.time, movedAt = -1f, still = Time.time;
            var was = Pose();
            while (Time.time - began < 25f && (movedAt < 0f || Time.time - still < 1.5f))
            {
                yield return null;
                var now = Pose();
                if (Apart(now, was) > 0.0005f)
                {
                    movedAt = movedAt < 0f ? Time.time : movedAt;
                    still = Time.time;
                }
                was = now;
            }
            var open = Pose();
            Physics.SyncTransforms();
            (int places, int outside) openWay = WayOut(from);
            yield return ExitPictures(from, shutBounds, "open");
            AnimatorStateInfo state = rock.GetCurrentAnimatorStateInfo(0);
            Check("as the host: the scout in the temple's exit opens it", exit.hasTriggered && CameInto.Those.Contains(exit) && Vector3.Distance(open.at, shut.at) + Quaternion.Angle(open.turn, shut.turn) / 90f > 0.5f && shutWay.outside == 0 && openWay.outside > 0,
                $"the rock went {Vector3.Distance(open.at, shut.at):0.00} m ({open.at - shut.at:F2}) and turned {Quaternion.Angle(open.turn, shut.turn):0} degrees in {(movedAt < 0f ? 0f : still - movedAt):0.0} s; places to get to from there {shutWay.places}, {shutWay.outside} of them outside, before, and {openWay.places}, {openWay.outside} outside, after; its state now 'open' {state.IsName("TempleDoorOpen")} at {state.normalizedTime:0.00}");
            int[] told = HostTells();
            Check("the host tells a player who joined that it is open", told != null && told.Length == 2 && MeantBy(told).SetEquals(new[] { exit }) && told.SequenceEqual(NumbersOf(new[] { exit })), $"{SpentMessages.Told}; {(told != null ? string.Join("/", told) : "nothing")}");

            // This game's map as a joiner's: shut, and the scout far off at the start of this part.
            PutScout(local, home + Vector3.up * 0.3f);
            yield return new WaitForSeconds(2f);
            rock.Rebind();
            rock.Update(0f);
            exit.hasActivated = exit.hasTriggered = false;
            SpentTriggers.Reset();
            yield return null;
            Info("the rock put back as on a map just loaded", $"{Apart(Pose(), shut):0.000} off its first place, {WayOut(from).outside} places outside to get to");
            int lastRevived = Singleton<MapHandler>.Instance.LastRevivedSegment;
            SpentMessages.Sent.Clear();
            CameInto.Those.Clear();
            OtherHost.Enter();
            SpentTriggers.Off = true;
            MapHandler.SetSegmentOnSpawn(part, lastRevived);
            yield return null;
            PutScout(local, from);
            yield return new WaitForSeconds(5f);
            Check("a joiner without the fix: the scout stands in the exit and it stays shut (the bug)", SpentMessages.Sent.Count == 0 && CameInto.Those.Contains(exit) && !exit.hasTriggered && Apart(Pose(), shut) < 0.01f && WayOut(from).outside == 0,
                $"came into it {CameInto.Those.Contains(exit)}, gone off {exit.hasTriggered}, the rock {Apart(Pose(), shut):0.000} off its first place, {WayOut(from).outside} places outside to get to; asked {SpentMessages.Told}");
            PutScout(local, home + Vector3.up * 0.3f);
            yield return new WaitForSeconds(2f);
            SpentTriggers.Off = false;
            MapHandler.SetSegmentOnSpawn(part, lastRevived);
            bool asked = SpentMessages.Sent.Count == 1 && SpentMessages.Sent[0].to == OtherHost.Actor && SpentMessages.Sent[0].kind == SpentAsk;
            bool seen = stone.GetComponent<Renderer>().isVisible;
            OtherHost.Says(OtherHost.Actor, SpentTold, ((object[])ThroughPhoton(new object[] { SpentTold, told }))[1]);
            float atOnce = Apart(Pose(), open);
            yield return new WaitForSeconds(0.3f);
            float soon = Apart(Pose(), open);
            (int places, int outside) way = WayOut(from);
            yield return new WaitForSeconds(3f);
            Check("a joiner's game asks the host, and the rock is out of the way there too, at once", asked && atOnce < 0.02f && soon < 0.02f && Apart(Pose(), open) < 0.02f && way == openWay && exit.hasTriggered,
                $"asked {SpentMessages.Told}; the rock {atOnce:0.000} off where it is for the others at once, {soon:0.000} after 0.3 s, {Apart(Pose(), open):0.000} after 3 s; places outside to get to {way.outside} (for the others {openWay.outside}); the rock in sight then {seen}, {Vector3.Distance(local.Center, stone.bounds.center):0} m away");
            CameInto.Those.Clear();
            PutScout(local, from);
            yield return new WaitForSeconds(4f);
            Check("it stays so as the scout comes to it", CameInto.Those.Contains(exit) && Apart(Pose(), open) < 0.02f && WayOut(from) == openWay, $"came into it {CameInto.Those.Contains(exit)}, the rock {Apart(Pose(), open):0.000} off, {WayOut(from).outside} places outside to get to");
            OtherHost.Remove();
            yield return new WaitForSeconds(0.3f);
            Check("a joiner who becomes the host later can tell the next one of it", MeantBy(SpentTriggers.Spent()).SetEquals(new[] { exit }), $"{SpentTriggers.Spent().Length / 2} known");
        }
        finally
        {
            SpentTriggers.Off = false;
            HeldWeather.Hold(false);
            if (OtherHost.Here)
            {
                OtherHost.Remove();
            }
            watch.UnpatchSelf();
            PutScout(local, home + Vector3.up * 0.3f);
        }
        yield return new WaitForSeconds(1.5f);
    }
}
