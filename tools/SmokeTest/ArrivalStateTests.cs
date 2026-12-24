using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using HarmonyLib;
using Photon.Pun;
using UltimateAscent.Core;
using UltimateAscent.Features;
using UnityEngine;
using UnityEngine.SceneManagement;
using Zorro.Core;

namespace UltimateAscent.SmokeTest;

/// <summary>Whether the next part of the map is all there after a campfire is lit, whichever way it comes, and how smoothly that goes.</summary>
internal sealed partial class Runner
{
    /// <summary>Which of the things that make items were asked for them, and how often.</summary>
    private static class SpawnerCalls
    {
        internal static readonly Dictionary<object, int> Of = new Dictionary<object, int>();
        private static bool on;

        internal static void Patch()
        {
            if (on)
            {
                return;
            }
            on = true;
            Harmony harmony = new Harmony("UltimateAscent.SmokeTest.SpawnerCalls");
            HashSet<MethodBase> done = new HashSet<MethodBase>();
            foreach (Assembly assembly in new[] { typeof(MapHandler).Assembly, typeof(SmoothArrival).Assembly })
            {
                foreach (Type type in AccessTools.GetTypesFromAssembly(assembly).Where(t => t.IsClass && !t.ContainsGenericParameters && typeof(ISpawner).IsAssignableFrom(t)))
                {
                    MethodInfo makes = AccessTools.DeclaredMethod(type, nameof(ISpawner.TrySpawnItems));
                    // (One of the game's calls the one it is made from.)
                    if (makes != null && !makes.IsAbstract && makes.GetBaseDefinition() == makes && done.Add(makes))
                    {
                        harmony.Patch(makes, new HarmonyMethod(typeof(SpawnerCalls), nameof(Count)));
                    }
                }
            }
        }

        private static void Count(object __instance) => Of[__instance] = Of.TryGetValue(__instance, out int before) ? before + 1 : 1;
    }

    private sealed class ArrivalThing
    {
        internal Transform it;
        internal string path;
        internal bool on;
    }

    /// <summary>Every thing of a part of the map, those asleep too, with its way there from the part's own (numbered, for many have the same name).</summary>
    private static List<ArrivalThing> ArrivalThings(GameObject ground)
    {
        List<ArrivalThing> all = new List<ArrivalThing>();
        Stack<(Transform it, string path)> open = new Stack<(Transform, string)>();
        open.Push((ground.transform, ground.name));
        while (open.Count > 0)
        {
            (Transform it, string path) = open.Pop();
            all.Add(new ArrivalThing { it = it, path = path, on = it.gameObject.activeSelf });
            for (int i = it.childCount - 1; i >= 0; i--)
            {
                Transform child = it.GetChild(i);
                open.Push((child, $"{path}/{i}:{child.name}"));
            }
        }
        return all;
    }

    /// <summary>The lava rivers here have the shape the engine would give them now, though they woke with the one made as the level loaded.</summary>
    private void RiversCheck(string into, GameObject ground, bool old)
    {
        Type kind = Type.GetType("UnityEngine.Splines.SplineExtrude, Unity.Splines");
        MethodInfo again = AccessTools.Method(kind, "Rebuild");
        Component[] rivers = ground.GetComponentsInChildren(kind).ToArray();
        if (rivers.Length == 0)
        {
            return;
        }
        List<string> said = new List<string>();
        int differ = 0;
        foreach (Component river in rivers)
        {
            Mesh shape = river.GetComponent<MeshFilter>().sharedMesh;
            MeshCollider solid = river.GetComponent<MeshCollider>();
            Mesh hard = solid != null ? solid.sharedMesh : null;
            if (shape == null)
            {
                differ++;
                said.Add($"{river.name} has none");
                continue;
            }
            Vector3[] points = shape.vertices, sides = shape.normals;
            Vector2[] laid = shape.uv;
            int[] faces = shape.triangles;
            Bounds bounds = shape.bounds;
            System.Diagnostics.Stopwatch watch = System.Diagnostics.Stopwatch.StartNew();
            again.Invoke(river, null);
            double ms = watch.Elapsed.TotalMilliseconds;
            Mesh fresh = river.GetComponent<MeshFilter>().sharedMesh;
            bool same = points.SequenceEqual(fresh.vertices) && sides.SequenceEqual(fresh.normals) && laid.SequenceEqual(fresh.uv) && faces.SequenceEqual(fresh.triangles) && bounds == fresh.bounds && (solid == null || hard == shape);
            differ += same ? 0 : 1;
            said.Add($"{river.name}: {points.Length} points, {faces.Length / 3} faces, {(same ? "the same" : "NOT THE SAME")}, {(solid != null ? "solid, " : "")}{ms:0.0} ms anew");
        }
        Check($"arrival: the {into}'s rivers have the shape they should", differ == 0 && (old || LavaRivers.AsTheyWere >= rivers.Length), $"{rivers.Length} rivers; kept {LavaRivers.Kept}, woke as they were {LavaRivers.AsTheyWere}; {string.Join("; ", said)}");
    }

    private static List<PhotonView> NetworkViews()
    {
        List<PhotonView> all = new List<PhotonView>();
        foreach (PhotonView view in PhotonNetwork.PhotonViewCollection)
        {
            if (view != null)
            {
                all.Add(view);
            }
        }
        return all;
    }

    /// <summary>
    /// "-Only arrivalstate": every campfire is lit with the scout before it, every frame timed; then the next part of the map is
    /// written down thing by thing (what is on, which scripts are off), to be compared with the same part come the game's own way
    /// ("arrivalold" with it). Each thing that makes items is asked for them once; the last part is off, and all in it as it was.
    /// </summary>
    private IEnumerator ArrivalState()
    {
        MapHandler map = Singleton<MapHandler>.Instance;
        bool old = AskedFor("arrivalold"), view = AskedFor("arrivalview");
        SmoothArrival.Off = old;
        FirstHeard.Begin();
        SpawnerCalls.Patch();
        lagEvents.Clear();
        Info("arrival: what was got ready", string.Join("; ", WarmUp.Said));
        yield return BeginBook();
        HeldWeather.Hold(true);
        try
        {
            for (int part = 0; part + 1 < map.segments.Length; part++)
            {
                for (float until = Time.time + 40f; Time.time < until && Piecemeal.Busy;)
                {
                    yield return new WaitForSeconds(0.25f);
                }
                Campfire fire = map.segments[part].segmentCampfire != null ? map.segments[part].segmentCampfire.GetComponentInChildren<Campfire>(true) : null;
                GameObject ground = map.segments[part].segmentParent, next = map.segments[part + 1].segmentParent, nextFire = map.segments[part + 1].segmentCampfire;
                if (fire == null || ground == null || next == null)
                {
                    break;
                }
                yield return WarpOnto(fire.transform.position + Vector3.back * 1.6f + Vector3.up * 1.2f);
                List<ArrivalThing> coming = ArrivalThings(next), going = ArrivalThings(ground);
                List<PhotonView> items = map.viewsToDestoryIfNotAlreadyWhenSwitchingSegments.Where(v => v != null).ToList();
                List<PhotonView> far = items.Where(v => Vector3.Distance(v.transform.position, Local.Center) >= 75f).ToList();
                int all = NetworkViews().Count, made = SmoothArrival.Made;
                Dictionary<string, int> views = NetworkViews().GroupBy(v => v.name.Split('(')[0].Trim()).ToDictionary(g => g.Key, g => g.Count());
                yield return new WaitForSeconds(2f);
                SpawnerCalls.Of.Clear();
                string name = $"{Map.CurrentPlace}'s campfire";
                FrameBook.Enter(name);
                LagEvent($"{name} is lit", "a campfire is lit", 15.5f);
                fire.Interact_CastFinished(Local);
                float lit = Time.time, off = -1f, on = -1f, fireOn = -1f, filled = -1f, stretch = -1f;
                int picture = 0;
                while (Time.time < lit + 16f || (SmoothArrival.Busy && Time.time < lit + 40f))
                {
                    float at = Time.time - lit;
                    off = off < 0f && !ground.activeSelf ? at : off;
                    on = on < 0f && next.activeInHierarchy ? at : on;
                    fireOn = fireOn < 0f && nextFire != null && nextFire.activeSelf ? at : fireOn;
                    filled = fireOn >= 0f && filled < 0f && !SmoothArrival.Busy ? at : filled;
                    stretch = stretch < 0f && CalderaPathEruptions.Ground.Count > 0 ? at : stretch;
                    if (view && picture < 12 && (on >= 0f || SmoothArrival.UnderWay) && at > 0.35f * picture + (off >= 0f ? off - 2f : 0f))
                    {
                        ScreenCapture.CaptureScreenshot(Path.Combine(Path.GetDirectoryName(resultPath), $"UltimateAscent.SmokeTest.arrival-{(old ? "old" : "new")}-{part + 1}-{++picture:00}-{at:0.0}.png"));
                    }
                    yield return null;
                }
                FrameBook.Leave();
                string into = $"{Map.CurrentPlace}";
                Info($"arrival: the {into}, its moments", $"seconds after the campfire: the next part's ground {on:0.00}, the last one off {off:0.00}, the next campfire {fireOn:0.00}, the items done {filled:0.00}{(part + 1 == (int)Segment.Caldera ? $", the last stretch known {stretch:0.00} ({CalderaPathEruptions.Ground.Count} spots)" : "")}; {SmoothArrival.Said}");
                Check($"arrival: the {into} comes {(old ? "the game's own way" : "in pieces")}", SmoothArrival.Made == made + (old ? 0 : 1) && next.activeInHierarchy && !SmoothArrival.Busy, $"{SmoothArrival.Made - made} in pieces; there {next.activeInHierarchy}, on its way still {SmoothArrival.Busy}");

                // The part itself, written down for the comparison.
                StringBuilder text = new StringBuilder();
                Dictionary<string, int> changed = new Dictionary<string, int>();
                List<Behaviour> scripts = new List<Behaviour>();
                int gone = 0;
                foreach (ArrivalThing thing in coming)
                {
                    if (thing.it == null)
                    {
                        gone++;
                        text.Append(thing.path).Append("\tgone\t").Append(thing.on ? '1' : '0').Append("\t\n");
                        continue;
                    }
                    bool now = thing.it.gameObject.activeSelf;
                    thing.it.GetComponents(scripts);
                    text.Append(thing.path).Append(now ? "\t1\t" : "\t0\t").Append(thing.on ? '1' : '0').Append('\t').Append(string.Join(",", scripts.Where(s => s != null && !s.enabled).Select(s => s.GetType().Name))).Append('\n');
                    if (now != thing.on)
                    {
                        string why = $"{(now ? "on" : "off")}: {string.Join("+", scripts.Where(s => s != null).Select(s => s.GetType().Name).Distinct().Take(4))}{(thing.it.parent != null ? $" in {string.Join("+", thing.it.parent.GetComponents<MonoBehaviour>().Where(s => s != null).Select(s => s.GetType().Name).Distinct().Take(3))}" : "")}";
                        changed[why] = changed.TryGetValue(why, out int n) ? n + 1 : 1;
                    }
                }
                File.WriteAllText(Path.ChangeExtension(resultPath, $"arrival.{SceneManager.GetActiveScene().name}.{part + 1}.tsv"), text.ToString());
                Info($"arrival: the {into}, what is not as it was asleep", $"{coming.Count} things, {gone} gone; {(changed.Count == 0 ? "nothing" : string.Join("; ", changed.OrderByDescending(c => c.Value).Take(14).Select(c => $"{c.Value} {c.Key}")))}");

                // The last one is off, and in it all as it was as the campfire was lit.
                // (The geysers switch their own hissing on and off all the while.)
                List<ArrivalThing> other = going.Skip(1).Where(t => t.it != null && t.it.gameObject.activeSelf != t.on && !t.it.name.StartsWith("SFX Geyser Idle", StringComparison.Ordinal)).ToList();
                Check($"arrival: the part before the {into} is off, all in it as it was", !ground.activeSelf && other.Count == 0, $"off {!ground.activeSelf}; {other.Count} of {going.Count} differ: {string.Join(", ", other.Take(8).Select(t => $"{t.path} was {(t.on ? "on" : "off")}"))}");

                // Everything that makes items made them once.
                List<ISpawner> spawners = next.GetComponentsInChildren<ISpawner>().ToList();
                // (The ending's flares ask nobody while they are not wanted.)
                List<string> never = spawners.Where(s => !SpawnerCalls.Of.ContainsKey(s) && !(s is global::Peak.EndgameFlareSpawner)).Select(s => $"{s.GetType().Name} {(s as Component)?.name}").ToList();
                // (Those of the peak, a part of the Kiln and of the Citadel, the game asks twice.)
                HashSet<object> peaks = new HashSet<object>(part + 1 == (int)Segment.TheKiln && Singleton<PeakHandler>.Instance != null ? Singleton<PeakHandler>.Instance.GetComponentsInChildren<ISpawner>(true) : Array.Empty<ISpawner>());
                List<string> twice = SpawnerCalls.Of.Where(c => c.Value > (peaks.Contains(c.Key) ? 2 : 1)).Select(c => $"{c.Key.GetType().Name} {(c.Key as Component != null ? ((Component)c.Key).name : "gone")} x{c.Value}").ToList();
                Check($"arrival: all that makes items in the {into} was asked for them once", never.Count == 0 && twice.Count == 0 && spawners.Count > 0,
                    $"{spawners.Count} there, {SpawnerCalls.Of.Count} asked; never: {never.Count} ({string.Join(", ", never.GroupBy(n => n).Take(6).Select(g => $"{g.Key} x{g.Count()}"))}); more than once: {twice.Count} ({string.Join(", ", twice.GroupBy(n => n).Take(6).Select(g => $"{g.Key} x{g.Count()}"))})");
                List<PhotonView> left = map.viewsToDestoryIfNotAlreadyWhenSwitchingSegments.Where(v => v != null).ToList();
                int still = far.Count(v => v != null && !(v.ViewID == 55 && v.name.Contains("Kiln")));
                Check($"arrival: the old items are gone, the {into}'s are there", still == 0 && (left.Count > 0 || spawners.All(s => s is global::Peak.EndgameFlareSpawner || SpawnerCalls.Of.ContainsKey(s)) && nextFire == null), $"{far.Count} old ones out of reach, {still} still there ({string.Join(", ", far.Where(v => v != null).Take(5).Select(v => $"{v.name} {v.ViewID}"))}); {left.Count} new ones, of them old {left.Count(items.Contains)}; {Item.ALL_ITEMS.Count} items in all");
                RiversCheck(into, next, old);
                Dictionary<string, int> after = NetworkViews().GroupBy(v => v.name.Split('(')[0].Trim()).ToDictionary(g => g.Key, g => g.Count());
                Info($"arrival: the {into}, what the network knows", $"{all} -> {NetworkViews().Count}; {string.Join(", ", after.Keys.Union(views.Keys).Select(k => (k, (after.TryGetValue(k, out int a) ? a : 0) - (views.TryGetValue(k, out int b) ? b : 0))).Where(d => d.Item2 != 0).OrderByDescending(d => Math.Abs(d.Item2)).Take(24).Select(d => $"{d.Item2:+0;-0} {d.k}"))}");

                Info($"arrival: the {into}, the game's own look at every item in every frame", ItemManagerCost());

                // What the mod adds to it, placed a little every frame once the part is there.
                for (float until = Time.time + 40f; Time.time < until && Piecemeal.Busy;)
                {
                    yield return new WaitForSeconds(0.25f);
                }
                (int count, string what) = Map.CurrentPlace switch
                {
                    Place.Tropics => (Snakes.All.Count(s => s != null), "snakes"),
                    Place.Alpine => (Goats.All.Count(g => g != null), "goats"),
                    Place.Caldera => (MoreNests.Built.Count(n => n != null), "nests more"),
                    Place.Gloom => (MoreNests.Built.Count(n => n != null), "nests more"),
                    _ => (-1, "nothing alive of the mod's own"),
                };
                if (count >= 0)
                {
                    Check($"arrival: the mod's own things of the {into} are there", count > 0 && !Piecemeal.Busy, $"{count} {what}, {Time.time - lit:0} s after the campfire at the latest");
                }
            }
        }
        finally
        {
            SmoothArrival.Off = false;
            HeldWeather.Hold(false);
            LagSaid();
            Info("arrival: sounds first unpacked as they were heard", FirstHeard.Told(40));
            FirstHeard.End();
            EndBook("arrival.");
            if (AskedFor("flytimers"))
            {
                MethodClock.End();
            }
        }
    }
}
