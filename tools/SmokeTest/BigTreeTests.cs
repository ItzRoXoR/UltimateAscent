using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using UltimateAscent.Core;
using UltimateAscent.Features;
using UnityEngine;
using UnityEngine.SceneManagement;
using Object = UnityEngine.Object;

namespace UltimateAscent.SmokeTest;

/// <summary>
/// The engine keeps all that hangs below one object of the scene in one tree. When a thing in it moves, each of the engine's parts that wants to
/// know (the drawing, the physics, the sounds) goes through the whole tree to find it, and the mountain is one tree: how big it is, what
/// moves in it, and what it takes.
/// </summary>
internal sealed partial class Runner
{
    private const int BigTree = 3000, WholeThing = 400;

    /// <summary>What everything that was hung out hangs below.</summary>
    private const string OwnTree = "UltimateAscent Own Trees";

    /// <summary>What was hung out of its tree, and where it belongs.</summary>
    private readonly List<(Transform thing, Transform parent, int place)> hungOut = new List<(Transform, Transform, int)>();

    private static List<Transform> AllTrees()
    {
        List<Transform> roots = new List<Transform>();
        for (int i = 0; i < SceneManager.sceneCount; i++)
        {
            roots.AddRange(SceneManager.GetSceneAt(i).GetRootGameObjects().Select(o => o.transform));
        }
        GameObject stays = new GameObject("UA_Stays");
        DontDestroyOnLoad(stays);
        roots.AddRange(stays.scene.GetRootGameObjects().Where(o => o != stays).Select(o => o.transform));
        Destroy(stays);
        return roots;
    }

    private static string WayTo(Transform at, int most = 5)
    {
        List<string> names = new List<string>();
        for (Transform up = at; up != null; up = up.parent)
        {
            names.Insert(0, up.name);
        }
        return names.Count <= most ? string.Join("/", names) : names[0] + "/../" + string.Join("/", names.Skip(names.Count - most + 1));
    }

    /// <summary>What moves in the big trees, in how many of the frames looked at; and the whole things it belongs to.</summary>
    private IEnumerator WhatMovesInBigTrees(string where, List<Transform> things)
    {
        List<Transform> roots = AllTrees();
        Info($"trees: {where}", $"{roots.Count} trees with {roots.Sum(r => r.hierarchyCount)} objects; the biggest: "
            + string.Join(", ", roots.OrderByDescending(r => r.hierarchyCount).Take(8).Select(r => $"'{r.name}' {r.hierarchyCount} (room for {r.hierarchyCapacity}{(r.gameObject.activeInHierarchy ? "" : ", off")})")));
        const int frames = 40;
        WaitForEndOfFrame end = new WaitForEndOfFrame();
        foreach (Transform root in roots.Where(r => r.hierarchyCount >= BigTree && r.name != OwnTree).OrderByDescending(r => r.hierarchyCount))
        {
            Transform[] all = root.GetComponentsInChildren<Transform>(true);
            Info($"trees: {where}: '{root.name}'", $"{all.Length} objects, {all.Count(t => t.gameObject.activeInHierarchy)} of them on; right below it: "
                + string.Join(", ", Enumerable.Range(0, root.childCount).Select(root.GetChild).OrderByDescending(c => c.GetComponentsInChildren<Transform>(true).Length).Take(8).Select(c => $"'{c.name}' {c.GetComponentsInChildren<Transform>(true).Length}{(c.gameObject.activeInHierarchy ? "" : " (off)")}")));
            Dictionary<Transform, int> size = new Dictionary<Transform, int>();
            foreach (Transform one in all)
            {
                for (Transform up = one; up != null; up = up.parent)
                {
                    size[up] = size.TryGetValue(up, out int now) ? now + 1 : 1;
                }
            }
            Dictionary<Transform, int> moved = new Dictionary<Transform, int>();
            int total = 0, some = 0;
            yield return end;
            foreach (Transform one in all)
            {
                one.hasChanged = false;
            }
            for (int f = 0; f < frames; f++)
            {
                yield return end;
                int here = 0;
                foreach (Transform one in all)
                {
                    if (one != null && one.hasChanged)
                    {
                        here++;
                        if (one.parent == null || !one.parent.hasChanged)
                        {
                            moved[one] = moved.TryGetValue(one, out int now) ? now + 1 : 1;
                        }
                    }
                }
                foreach (Transform one in all)
                {
                    if (one != null)
                    {
                        one.hasChanged = false;
                    }
                }
                total += here;
                some += here > 0 ? 1 : 0;
            }
            Transform Whole(Transform at)
            {
                Transform whole = at;
                while (whole.parent != null && size.TryGetValue(whole.parent, out int with) && with <= WholeThing)
                {
                    whole = whole.parent;
                }
                return whole;
            }

            string Kind(Transform of) => $"{(of.GetComponentInChildren<Renderer>(true) != null ? "drawn" : "not drawn")}{(of.GetComponentInChildren<Collider>(true) != null ? ", solid" : "")}{(of.GetComponentInChildren<AudioSource>(true) != null ? ", sounds" : "")}{(of.GetComponentInChildren<Light>(true) != null ? ", light" : "")}";
            List<Transform> wholes = moved.Keys.Where(t => t != null).Select(Whole).Distinct().ToList();
            things.AddRange(wholes);
            Info($"trees: {where}: '{root.name}': what moves", $"in {some} of {frames} frames something, {(float)total / frames:0.0} objects a frame; {moved.Count} that move by themselves, of {wholes.Count} things: "
                + string.Join("; ", moved.Where(m => m.Key != null).GroupBy(m => MoveWatch.Owner(m.Key)).OrderByDescending(g => g.Sum(m => m.Value)).Take(16)
                    .Select(g => $"{g.Count()}x {g.Key}, {g.Sum(m => m.Value) / (float)frames:0.0} a frame ({Kind(g.First().Key)}; {WayTo(g.First().Key)})")));
        }
    }

    private void HangOut(List<Transform> things)
    {
        foreach (Transform thing in things)
        {
            if (thing != null && thing.parent != null)
            {
                hungOut.Add((thing, thing.parent, thing.GetSiblingIndex()));
                thing.SetParent(null, true);
            }
        }
    }

    private void HangBack()
    {
        for (int i = hungOut.Count - 1; i >= 0; i--)
        {
            (Transform thing, Transform parent, int place) = hungOut[i];
            if (thing != null && parent != null)
            {
                thing.SetParent(parent, true);
                thing.SetSiblingIndex(place);
            }
        }
        hungOut.Clear();
    }

    /// <summary>What hangs by itself is on where the place it hung at is on, and off where that is off.</summary>
    private void OwnTreesFollow(string when)
    {
        List<OwnTrees.Peg> pegs = OwnTrees.Pegs.Where(p => p != null).ToList();
        List<OwnTrees.Peg> wrong = pegs.Where(p => p.Thing != null && p.Thing.gameObject.activeInHierarchy != p.gameObject.activeInHierarchy).ToList();
        List<Transform> still = OwnTrees.Things.Where(t => t != null && t.root.hierarchyCount >= 5000 && t.root.name != OwnTree).ToList();
        if (still.Count > 0)
        {
            Info($"trees: {when}: still in a big tree", string.Join("; ", still.GroupBy(t => t.name).Select(g => $"{g.Count()}x '{g.Key}' below '{g.First().parent.name}' (size {g.First().parent.lossyScale})")));
        }
        Check($"{when}: what hangs by itself is on and off with the place it hung at", wrong.Count == 0,
            $"{pegs.Count} things, {pegs.Count(p => p.gameObject.activeInHierarchy)} places on; " + string.Join(", ", pegs.GroupBy(p => $"'{(p.Thing != null ? p.Thing.name : "gone")}'").Select(g => $"{g.Count()}x {g.Key}"))
            + (wrong.Count > 0 ? "; not so: " + string.Join(", ", wrong.Select(p => p.Thing.name)) : ""));
    }

    private IEnumerator BigTrees(string where)
    {
        OwnTreesFollow(where);
        CloudBytes(where);
        yield return WhatIsPending(where);
        RealCalm(true);
        yield return new WaitForSeconds(2f);
        List<Transform> things = new List<Transform>(), more = new List<Transform>();
        yield return WhatMovesInBigTrees(where, things);

        // (And in the place's own weather.)
        Place place = Map.CurrentPlace;
        string storm = place == Place.Roots ? "wind" : place == Place.Tropics ? "rain" : place == Place.Alpine ? "snow" : null;
        if (storm != null || place == Place.Gloom)
        {
            if (storm != null)
            {
                Blow(storm, true, 60f);
            }
            GloomUpperFog.ForTests = storm == null;
            yield return new WaitForSeconds(5f);
            yield return WhatMovesInBigTrees($"{where}, {storm ?? "upper fog"}", more);
            RealCalm(true);
            yield return new WaitForSeconds(4f);
        }

        // (Do they still move? The far ones have their animation in turns.)
        List<Transform> own = OwnTrees.Pegs.Where(p => p != null && p.Thing != null && p.Thing.gameObject.activeInHierarchy).Select(p => p.Thing).ToList();
        Dictionary<Transform, (Vector3 at, Quaternion turn)> before = own.SelectMany(t => t.GetComponentsInChildren<Transform>()).ToDictionary(t => t, t => (t.position, t.rotation));
        yield return new WaitForSeconds(2f);
        int still = own.Count(t => t.GetComponentsInChildren<Transform>().All(c => !before.TryGetValue(c, out var was) || (c.position - was.at).sqrMagnitude < 1e-10f && Quaternion.Angle(c.rotation, was.turn) < 0.01f));
        Info($"trees: {where}: what hangs by itself", $"{own.Count} on, {still} of them stood still for 2 s; " + string.Join(", ", own.Take(12).Select(t => $"'{t.name}' {t.hierarchyCount}")));

        Transform mountain = Zorro.Core.Singleton<MapHandler>.Instance.segments[0].segmentParent.transform.root;
        int room = mountain.hierarchyCapacity, before2 = OwnTrees.RoomBefore;
        Info($"trees: {where}: the mountain's", $"{mountain.hierarchyCount} objects, room for {room}, before for {before2}");
        void Room(bool game)
        {
            if (before2 > room)
            {
                mountain.hierarchyCapacity = game ? before2 : room;
            }
        }

        List<(string, Action, Action)> ways = new List<(string, Action, Action)>
        {
            ("as it is", null, null),
            ($"all in the mountain's tree, as in the game ({own.Count} things back)", () => OwnTrees.Off = true, () => OwnTrees.Off = false),
            ("with the tree's empty places, as in the game", () => Room(true), () => Room(false)),
            ("both as in the game", () =>
            {
                Room(true);
                OwnTrees.Off = true;
            }, () =>
            {
                OwnTrees.Off = false;
                Room(false);
            }),
            ($"the {things.Count} other things that move hung out too", () => HangOut(things), HangBack),
        };
        yield return InTurns($"{where}, trees", ways, 8, 0.6f, 0.6f);
        RealCalm(false);
        yield return new WaitForSeconds(0.5f);
        Check($"{where}: all that was hung out hangs where it was", hungOut.Count == 0, $"{things.Count} things");
        OwnTreesFollow($"{where}, hung out again");
    }

    /// <summary>Nothing happens for a while: for a look at the game from outside.</summary>
    private IEnumerator HoldStill(string where)
    {
        where = where.Replace(' ', '-');
        Info($"hold: {where}", "begins");
        FrameBook.Enter($"{where}, held still");
        for (float until = Time.realtimeSinceStartup + 48f; Time.realtimeSinceStartup < until;)
        {
            yield return new WaitForSecondsRealtime(0.25f);
            string names = ScriptNames.Answer();
            if (names != null)
            {
                Info($"hold: {where}", names);
            }
        }
        FrameBook.Leave();
        Info($"hold: {where}", "ends");
    }
}
