using System;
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

/// <summary>
/// "-Only smashed" (every ascent): coconuts (Beehives, eggs) smashed on the ground by the hundred, as from a scout's hand, and where what comes out of them
/// is afterwards (the user, 2026-12-29: "sometimes when you smash a coconut against the ground, one of its halves clips through the ground and falls
/// underneath it"; see <see cref="ItemFixes"/>).
/// </summary>
internal sealed partial class Runner
{
    /// <summary>Each break of something on something: where, on what, and what came out of it.</summary>
    private static class SmashWatch
    {
        internal sealed class Smash
        {
            public int Id;
            public Vector3 Point, Normal, Middle, Before, After;
            public string On = "";
            public bool Solid;
            public int Steps;
            public HashSet<Item> Known;
            public readonly List<Item> Pieces = new List<Item>();

            /// <summary>How high the middle of each piece is over the ground's plane at the break: as it is made, and at most in the first second.</summary>
            public readonly List<float> Born = new List<float>(), Top = new List<float>();

            /// <summary>Each piece's middle in the step before, whether the ground is between it and the open, and after which step it went through (0: made there).</summary>
            public readonly List<Vector3> Last = new List<Vector3>();
            public readonly List<bool> Inside = new List<bool>();
            public readonly List<int> Went = new List<int>();

            public float Height(Vector3 at) => Vector3.Dot(at - Point, Normal);
        }

        internal static readonly Dictionary<int, Smash> All = new Dictionary<int, Smash>();
        private static Harmony patches;

        [HarmonyPriority(Priority.First)]
        private static void Before(Breakable __instance, Collision coll, out Smash __state)
        {
            __state = null;
            if (__instance.alreadyBroke || __instance.item == null || coll == null || coll.contactCount == 0)
            {
                return;
            }
            ContactPoint at = coll.GetContact(0);
            __state = new Smash
            {
                Id = __instance.item.GetInstanceID(), Point = at.point, Normal = at.normal, Middle = __instance.rig.worldCenterOfMass, Before = __instance.lastVelocity, After = __instance.rig.linearVelocity,
                On = coll.collider.name, Solid = ((1 << coll.collider.gameObject.layer) & HelperFunctions.terrainMapMask) != 0, Known = new HashSet<Item>(Item.ALL_ITEMS),
            };
        }

        [HarmonyPriority(Priority.Last)]
        private static void Afterwards(Smash __state)
        {
            if (__state == null)
            {
                return;
            }
            foreach (Item piece in Item.ALL_ITEMS.Where(i => i != null && !__state.Known.Contains(i)))
            {
                Vector3 middle = piece.rig.worldCenterOfMass;
                bool inside = Through(__state.Middle, middle);
                __state.Pieces.Add(piece);
                __state.Born.Add(__state.Height(middle));
                __state.Top.Add(__state.Height(middle));
                __state.Last.Add(middle);
                __state.Inside.Add(inside);
                __state.Went.Add(inside ? 0 : -1);
            }
            __state.Known = null;
            All[__state.Id] = __state;
        }

        /// <summary>What the mod has put back over the ground.</summary>
        internal static readonly List<string> PutBack = new List<string>();

        private static void BeforePut(out int __state) => __state = ItemFixes.PiecesPutBack;

        private static void AfterPut(ItemFixes.FreshPiece __instance, int __state)
        {
            if (ItemFixes.PiecesPutBack > __state)
            {
                PutBack.Add($"{__instance.name.Replace("(Clone)", "")} {ItemFixes.PieceWatched - (__instance.until - Time.fixedTime):0.00} s after the break, {__instance.piece.rig.linearVelocity.magnitude:0.0} m/s");
            }
        }

        internal static void Watch()
        {
            patches = new Harmony("UltimateAscent.SmokeTest.SmashWatch");
            patches.Patch(AccessTools.Method(typeof(ItemFixes.FreshPiece), nameof(ItemFixes.FreshPiece.FixedUpdate)), new HarmonyMethod(typeof(SmashWatch), nameof(BeforePut)), new HarmonyMethod(typeof(SmashWatch), nameof(AfterPut)));
            patches.Patch(AccessTools.Method(typeof(Breakable), nameof(Breakable.Break)), new HarmonyMethod(typeof(SmashWatch), nameof(Before)), new HarmonyMethod(typeof(SmashWatch), nameof(Afterwards)));
        }

        internal static void Stop()
        {
            patches?.UnpatchSelf();
            patches = null;
            All.Clear();
        }

        /// <summary>Whether something on the straight way from one place to the other goes into the ground (rays meet a surface from outside only).</summary>
        private static bool Through(Vector3 from, Vector3 to) => Physics.Linecast(from, to, HelperFunctions.terrainMapMask, QueryTriggerInteraction.Ignore);

        /// <summary>After every step of the physics.</summary>
        internal static void Step()
        {
            foreach (Smash smash in All.Values)
            {
                smash.Steps++;
                for (int i = 0; i < smash.Pieces.Count; i++)
                {
                    if (smash.Pieces[i] == null)
                    {
                        continue;
                    }
                    Vector3 now = smash.Pieces[i].rig.worldCenterOfMass;
                    if (smash.Steps <= 60)
                    {
                        smash.Top[i] = Mathf.Max(smash.Top[i], smash.Height(now));
                    }
                    if (!smash.Inside[i] && Through(smash.Last[i], now))
                    {
                        smash.Inside[i] = true;
                        smash.Went[i] = smash.Steps;
                    }
                    else if (smash.Inside[i] && Through(now, smash.Last[i]))
                    {
                        smash.Inside[i] = false;
                    }
                    smash.Last[i] = now;
                }
            }
        }
    }

    private static string Shape(Item kind) => string.Join(", ", kind.GetComponentsInChildren<Collider>(true).Select(c => (c switch
    {
        SphereCollider s => $"ball of {s.radius * s.transform.lossyScale.x:0.00} m",
        BoxCollider b => $"box {Vector3.Scale(b.size, b.transform.lossyScale):0.00}",
        MeshCollider m => $"shape {(m.sharedMesh != null ? Vector3.Scale(m.sharedMesh.bounds.size, m.transform.lossyScale).ToString("0.00") : "none")}, convex {m.convex}",
        _ => c.GetType().Name,
    }) + (c.isTrigger ? " (trigger)" : c.enabled ? "" : " (off)")));

    private IEnumerator CoconutHalvesCheck()
    {
        Character local = Local;
        CharacterItems hands = local.refs.items;
        Protect(true);
        yield return UntilUp(local);
        foreach (Item kind in SingletonAsset<ItemDatabase>.Instance.itemLookup.Values.Where(i => i != null && i.TryGetComponent(out Breakable b) && b.instantiateOnBreak.Count + b.alternateInstantiateOnBreak.Count > 0))
        {
            Breakable b = kind.GetComponent<Breakable>();
            Info("breaks into items: " + kind.gameObject.name, $"{Shape(kind)}; above {b.minBreakVelocity} m/s into {Names(b.instantiateOnBreak)} (stuck to the ground {b.spawnsItemsKinematic}), by {b.alternateChance:0.##} into {Names(b.alternateInstantiateOnBreak)}, "
                + $"made at {string.Join(" ", b.instantiatePoints.Select(p => p == kind.transform ? "its own spot" : kind.transform.InverseTransformPoint(p.position).ToString("0.00")))}; the first: {Shape(b.instantiateOnBreak[0].GetComponent<Item>())}");
            foreach (Item thing in new[] { kind, b.instantiateOnBreak[0].GetComponent<Item>() })
            {
                int[] solid = thing.GetComponentsInChildren<Collider>().Where(c => !c.isTrigger).Select(c => c.gameObject.layer).Distinct().ToArray();
                Info("... and what it bumps into: " + thing.gameObject.name, $"itself on {LayerMask.LayerToName(thing.gameObject.layer)}, solid on {string.Join("/", solid.Select(LayerMask.LayerToName))}: "
                    + string.Join(", ", Enumerable.Range(0, 32).Where(l => LayerMask.LayerToName(l) != "" && solid.Length > 0 && !Physics.GetIgnoreLayerCollision(solid[0], l)).Select(LayerMask.LayerToName))
                    + "; not into: " + string.Join(", ", Enumerable.Range(0, 32).Where(l => LayerMask.LayerToName(l) != "" && solid.Length > 0 && Physics.GetIgnoreLayerCollision(solid[0], l)).Select(LayerMask.LayerToName)));
            }
        }
        SmashWatch.All.Clear();
        SmashWatch.Watch();
        int cap = Application.targetFrameRate, sync = QualitySettings.vSyncCount;
        Vector3 home = local.Center;
        UnityEngine.Random.State dice = UnityEngine.Random.state;
        List<Item> left = new List<Item>();
        void Clear()
        {
            foreach (Item item in left.Concat(SmashWatch.All.Values.SelectMany(s => s.Pieces)).Where(i => i != null).ToList())
            {
                PhotonNetwork.Destroy(item.gameObject);
            }
            left.Clear();
            SmashWatch.All.Clear();
        }
        Item Thrown(Item kind, Vector3 from, Quaternion turn, Vector3 speed, bool spins)
        {
            Item item = PhotonNetwork.InstantiateItemRoom(kind.gameObject.name, from, turn).GetComponent<Item>();
            if (item.TryGetComponent(out Beehive hive))
            {
                hive.spawnBees = false;
            }
            item.photonView.RPC(nameof(Item.SetKinematicRPC), RpcTarget.All, false, from, turn);
            item.rig.linearVelocity = speed;
            item.rig.angularVelocity = spins ? Vector3.Cross(speed, Vector3.up) : Vector3.zero;
            left.Add(item);
            return item;
        }
        // How a coconut is turned that comes down (this way) with the middle of one half, as the game makes it, right under its own.
        Quaternion OneHalfDown(int which, Vector3 way)
        {
            Item nut = ItemByName(CoconutName);
            Breakable parts = nut.GetComponent<Breakable>();
            GameObject half = parts.instantiateOnBreak[which];
            MeshCollider shape = half.GetComponentsInChildren<MeshCollider>().First(m => !m.isTrigger), whole = nut.GetComponentsInChildren<MeshCollider>().First(m => !m.isTrigger);
            Vector3 middle = parts.instantiatePoints[which].position + parts.instantiatePoints[which].rotation * (Quaternion.Inverse(half.transform.rotation) * (shape.transform.TransformPoint(shape.sharedMesh.bounds.center) - half.transform.position));
            return Quaternion.FromToRotation(Quaternion.Inverse(nut.transform.rotation) * (middle - whole.transform.TransformPoint(whole.sharedMesh.bounds.center)), way);
        }
        // So many of a kind thrown at the ground round the beach, each as hard as a scout does who holds the button for a while or longer. (Aimed: with one half down.)
        IEnumerator Round(string name, string prefab, int number, int rate, bool asInGame, int pieces, Action<int, int, float[]> then, bool aimed = false, bool turkeys = false)
        {
            SmashWatch.PutBack.Clear();
            Item kind = ItemByName(prefab);
            UnityEngine.Random.InitState(20261229 + rate);
            QualitySettings.vSyncCount = 0;
            Application.targetFrameRate = rate;
            ItemFixes.PiecesInTheGround = asInGame;
            int lifted = ItemFixes.PiecesLifted, putBack = ItemFixes.PiecesPutBack, thrown = 0, broken = 0, all = 0, lost = 0, born = 0, under = 0, wrong = 0, frames = Time.frameCount;
            float began = Time.realtimeSinceStartup;
            Dictionary<int, int> after = new Dictionary<int, int>();
            Dictionary<string, int[]> on = new Dictionary<string, int[]>();
            List<float> tops = new List<float>();
            List<string> told = new List<string>();
            while (thrown < number)
            {
                int now = 0;
                for (int tries = 0; tries < 600 && now < 40 && thrown < number; tries++)
                {
                    Vector2 off = UnityEngine.Random.insideUnitCircle * 60f;
                    // Ground under the open sky, not too steep, over the sea; the throw comes down on it from 2.5 m off, freely.
                    if (!Physics.Raycast(home + new Vector3(off.x, 60f, off.y), Vector3.down, out RaycastHit ground, 120f, HelperFunctions.terrainMapMask, QueryTriggerInteraction.Ignore) || ground.normal.y < 0.5f || ground.point.y < 1f)
                    {
                        continue;
                    }
                    Vector3 way = Quaternion.Euler(UnityEngine.Random.Range(20f, 85f), UnityEngine.Random.Range(0f, 360f), 0f) * Vector3.forward, from = ground.point - way * 2.5f;
                    if (Vector3.Dot(way, ground.normal) > -0.3f || Physics.CheckSphere(from, 0.4f, HelperFunctions.terrainMapMask, QueryTriggerInteraction.Ignore)
                        || Physics.SphereCast(from, 0.3f, way, out RaycastHit first, 2f, HelperFunctions.terrainMapMask, QueryTriggerInteraction.Ignore) && first.distance < 1.5f)
                    {
                        continue;
                    }
                    float speed = Mathf.Lerp(hands.minThrowForce, hands.maxThrowForce, UnityEngine.Random.Range(0.65f, 1f)) * 0.5f;
                    Thrown(kind, from, aimed ? Quaternion.Euler(UnityEngine.Random.Range(-25f, 25f), 0f, UnityEngine.Random.Range(-25f, 25f)) * OneHalfDown(thrown % 2, -ground.normal) : UnityEngine.Random.rotation, way * speed, !aimed);
                    if (turkeys)
                    {
                        left[left.Count - 1].GetComponent<Breakable>().alternateChance = 1f;
                    }
                    now++;
                    thrown++;
                }
                if (now == 0)
                {
                    break;
                }
                for (float until = Time.time + 2.5f; Time.time < until;)
                {
                    yield return new WaitForFixedUpdate();
                    SmashWatch.Step();
                }
                foreach (SmashWatch.Smash smash in SmashWatch.All.Values.Where(s => s.Solid))
                {
                    broken++;
                    wrong += smash.Pieces.Count != pieces ? 1 : 0;
                    if (!on.TryGetValue(smash.On, out int[] count))
                    {
                        on[smash.On] = count = new int[2];
                    }
                    count[0]++;
                    count[1] += smash.Inside.Any(i => i) ? 1 : 0;
                    for (int i = 0; i < smash.Pieces.Count; i++)
                    {
                        all++;
                        born += smash.Born[i] < 0f ? 1 : 0;
                        tops.Add(smash.Top[i]);
                        Item piece = smash.Pieces[i];
                        Vector3 here = piece != null ? piece.rig.worldCenterOfMass : Vector3.down * 9999f;
                        float top = smash.Middle.y + 2.5f;
                        // Under the ground by where it is, too: there is ground between just over the place of the break and the piece, and none it could lie on.
                        bool below = here.y < top && Physics.Raycast(new Vector3(here.x, top, here.z), Vector3.down, top - here.y - 0.15f, HelperFunctions.terrainMapMask, QueryTriggerInteraction.Ignore)
                            && !Physics.Raycast(here, Vector3.down, 0.5f, HelperFunctions.terrainMapMask, QueryTriggerInteraction.Ignore);
                        under += below && !smash.Inside[i] ? 1 : 0;
                        lost += smash.Inside[i] ? 1 : 0;
                        if (smash.Inside[i])
                        {
                            after[smash.Went[i]] = after.TryGetValue(smash.Went[i], out int n) ? n + 1 : 1;
                        }
                        if ((smash.Inside[i] || below) && told.Count < (asInGame ? 3 : 12))
                        {
                            told.Add($"{(piece != null ? piece.gameObject.name.Replace("(Clone)", "") : "gone")} on {smash.On}, slope {Vector3.Angle(smash.Normal, Vector3.up):0} deg, came with {smash.Before.magnitude:0.0} m/s; what broke had its middle {smash.Height(smash.Middle):0.00} m over the ground, "
                                + $"the piece was made at {smash.Born[i]:0.00} m; went in after step {smash.Went[i]}, inside {smash.Inside[i]}, nothing to lie on {below}; now {here.y - smash.Point.y:0.0} m, {(piece != null ? piece.rig.linearVelocity.magnitude : 0f):0.0} m/s, by "
                                + string.Join(", ", Physics.OverlapSphere(here, 0.6f, ~0, QueryTriggerInteraction.Ignore).Where(c => piece == null || !c.transform.IsChildOf(piece.transform)).Select(c => $"{c.name} ({LayerMask.LayerToName(c.gameObject.layer)})").Distinct().DefaultIfEmpty("nothing")));
                        }
                    }
                }
                Clear();
                yield return null;
            }
            float[] high = tops.OrderBy(t => t).ToArray();
            float At(float part) => high.Length == 0 ? 0f : high[Mathf.Min(high.Length - 1, (int)(part * high.Length))];
            Info($"{name}, {(asInGame ? "as in the game" : "now")}, at {(Time.frameCount - frames) / (Time.realtimeSinceStartup - began):0} fps", $"{thrown} thrown, {broken} broken on the ground, {all} pieces ({wrong} broke into another number than {pieces}); {lost} pieces fell under the ground ({100f * lost / Mathf.Max(1, broken):0.0} in 100 that broke)"
                + $"{(after.Count > 0 ? ", after step " + string.Join(", ", after.OrderBy(a => a.Key).Select(a => $"{a.Key}: {a.Value}")) : "")}; made with the middle in there {born}; over nothing without having gone through {under}; put farther out {ItemFixes.PiecesLifted - lifted} times, one put back {ItemFixes.PiecesPutBack - putBack} times; "
                + $"how high they jump in the first second: half of them {At(0.5f):0.00} m, one in ten {At(0.9f):0.00} m, the highest {At(1f):0.00} m; on {string.Join(", ", on.OrderByDescending(o => o.Value[0]).Take(6).Select(o => $"{o.Key} {o.Value[1]} of {o.Value[0]}"))}");
            foreach (string each in told)
            {
                Info("a piece that is gone", each);
            }
            if (SmashWatch.PutBack.Count > 0)
            {
                Info("put back", string.Join("; ", SmashWatch.PutBack));
            }
            then(broken, lost, new[] { wrong, At(0.5f), At(0.9f), At(1f) });
        }
        try
        {
            int nuts = 0, gone = 0;
            float[] jumps = null;
            yield return Round("coconuts", CoconutName, 160, 100, true, 2, (broken, lost, more) => (nuts, gone, jumps) = (broken, lost, more));
            Check("in the game a half of a smashed coconut falls through the ground now and then (so that this check is known to see it)", nuts > 100 && gone >= 4, $"{gone} of {nuts} coconuts");
            yield return Round("coconuts", CoconutName, 480, 100, false, 2, (broken, lost, more) => Check("no half of a smashed coconut falls through the ground (100 fps, every ascent)",
                broken > 400 && lost == 0 && more[0] == 0f, $"{lost} of {broken} coconuts; the halves jump {more[1]:0.00}/{more[2]:0.00}/{more[3]:0.00} m high (half of them, one in ten, the highest), in the game {jumps[1]:0.00}/{jumps[2]:0.00}/{jumps[3]:0.00} m"));
            yield return Round("coconuts", CoconutName, 240, 30, false, 2, (broken, lost, _) => Check("... nor at 30 fps", broken > 200 && lost == 0, $"{lost} of {broken} coconuts"));
            yield return Round("coconuts with one half down", CoconutName, 40, 100, true, 2, (broken, lost, more) => (nuts, gone, jumps) = (broken, lost, more), true);
            yield return Round("coconuts with one half down", CoconutName, 400, 100, false, 2, (broken, lost, more) => Check("... nor does one that lands with a half right under its middle, again and again", broken > 350 && lost == 0,
                $"{lost} of {broken} coconuts, in the game {gone} of {nuts}; the halves jump {more[1]:0.00}/{more[2]:0.00}/{more[3]:0.00} m high, in the game {jumps[1]:0.00}/{jumps[2]:0.00}/{jumps[3]:0.00} m"), true);
            yield return Round("Beehives", "Beehive", 80, 100, true, 4, (broken, lost, _) => (nuts, gone) = (broken, lost));
            yield return Round("Beehives", "Beehive", 160, 100, false, 4, (broken, lost, _) => Check("no honeycomb of a smashed Beehive falls through the ground (every ascent)", broken > 120 && lost == 0, $"{lost} honeycombs of {broken} hives; in the game {gone} of {nuts}"));
            yield return Round("eggs", "NestEgg", 80, 100, false, 1, (broken, _, more) => Check("... and a smashed egg gives one egg on the ground as ever", broken > 60 && more[0] == 0f, $"{broken} broken, {more[0]} of them into something else"));
            yield return Round("eggs with a turkey", "NestEgg", 80, 100, true, 1, (broken, lost, more) => (nuts, gone, jumps) = (broken, lost, more), false, true);
            yield return Round("eggs with a turkey", "NestEgg", 160, 100, false, 1, (broken, lost, more) => Check("... nor does the turkey out of an egg fall through the ground (every ascent)", broken > 120 && lost == 0 && more[0] == 0f,
                $"{lost} of {broken}, in the game {gone} of {nuts}; they jump {more[1]:0.00}/{more[2]:0.00}/{more[3]:0.00} m high, in the game {jumps[1]:0.00}/{jumps[2]:0.00}/{jumps[3]:0.00} m"), false, true);

            // The worst of it, before the scout's eyes: a coconut that comes down on flat ground with one half's spot right under its middle.
            Application.targetFrameRate = 100;
            Item nut = ItemByName(CoconutName);
            Vector3 flat = Vector3.zero;
            for (int turn = 0; turn < 72 && flat == Vector3.zero; turn++)
            {
                Vector3 there = local.Center + Quaternion.Euler(0f, turn * 25f, 0f) * Vector3.forward * (3f + turn / 24);
                if (Physics.Raycast(there + Vector3.up * 2f, Vector3.down, out RaycastHit ground, 6f, HelperFunctions.terrainMapMask, QueryTriggerInteraction.Ignore) && ground.normal.y > 0.97f && Mathf.Abs(ground.point.y - GroundUnder(local.Center).y) < 1f
                    && !Physics.Linecast(local.Center, ground.point + Vector3.up * 0.4f, HelperFunctions.terrainMapMask, QueryTriggerInteraction.Ignore))
                {
                    flat = ground.point;
                }
            }
            foreach (bool asInGame in new[] { true, false })
            {
                ItemFixes.PiecesInTheGround = asInGame;
                List<string> seen = new List<string>();
                int lost = 0;
                for (int i = 0; i < 2; i++)
                {
                    int id = Thrown(nut, flat + Vector3.up * 2f, OneHalfDown(i, Vector3.down), Vector3.down * 20f, false).GetInstanceID();
                    SmashWatch.Smash smash = null;
                    float hit = 0f;
                    bool shot = false;
                    for (float until = Time.time + 2.5f; Time.time < until;)
                    {
                        LookAtPoint(local, flat);
                        yield return new WaitForFixedUpdate();
                        SmashWatch.Step();
                        if (smash == null && SmashWatch.All.TryGetValue(id, out smash))
                        {
                            hit = Time.time;
                        }
                        if (smash != null && !shot && Time.time > hit + 1.2f)
                        {
                            shot = true;
                            Screenshot($"smashed-{(asInGame ? "game" : "now")}-{i + 1}");
                        }
                    }
                    lost += smash?.Inside.Count(inside => inside) ?? 0;
                    seen.Add(smash == null ? "it did not break" : $"half {i + 1} down: made at {string.Join(" and ", smash.Born.Select(b => b.ToString("0.00")))} m, {smash.Inside.Count(inside => inside)} fell through");
                    Clear();
                    yield return new WaitForSeconds(0.3f);
                }
                if (asInGame)
                {
                    Info("a coconut that lands with one half's spot right under its middle, as in the game", string.Join("; ", seen));
                }
                else
                {
                    Check("a coconut that lands with one half's spot right under its middle leaves both on the ground", lost == 0 && seen.All(s => !s.StartsWith("it")), string.Join("; ", seen));
                }
            }

            // Pushed through a moment later all the same (one coconut in some hundreds): the same done to a half by hand, in the sixth step after the break.
            int backs = ItemFixes.PiecesPutBack, broke = Thrown(nut, flat + Vector3.up * 2f, OneHalfDown(0, Vector3.down), Vector3.down * 20f, false).GetInstanceID();
            SmashWatch.Smash last = null;
            float under = 0f;
            for (float until = Time.time + 2.5f; Time.time < until;)
            {
                yield return new WaitForFixedUpdate();
                SmashWatch.Step();
                if (SmashWatch.All.TryGetValue(broke, out last) && last.Steps == 6)
                {
                    under = last.Height(last.Pieces[0].rig.worldCenterOfMass) + 0.15f;
                    last.Pieces[0].rig.position -= last.Normal * under;
                }
            }
            Check("... and a half that is pushed through the ground a moment later is put back on it", last != null && under > 0f && ItemFixes.PiecesPutBack > backs && last.Inside.All(inside => !inside) && last.Height(last.Pieces[0].rig.worldCenterOfMass) > 0.05f,
                last == null ? "it did not break" : $"put {under:0.00} m down, 0.15 m under the ground; put back {ItemFixes.PiecesPutBack - backs} times; its middle is {last.Height(last.Pieces[0].rig.worldCenterOfMass):0.00} m over it in the end");
        }
        finally
        {
            Clear();
            SmashWatch.Stop();
            ItemFixes.PiecesInTheGround = false;
            UnityEngine.Random.state = dice;
            Application.targetFrameRate = cap;
            QualitySettings.vSyncCount = sync;
        }
    }
}
