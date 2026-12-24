using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using Photon.Pun;
using UltimateAscent.Core;
using UltimateAscent.Features;
using UnityEngine;
using UnityEngine.InputSystem;
using Zorro.Core;

namespace UltimateAscent.SmokeTest;

/// <summary>
/// A coconut nobody has touched yet, hit hard (coconut; a player's two logs: a NullReferenceException in Breakable.Break,
/// once in the first minute of a climb and once after the first campfire). The game puts an item that lies still to sleep
/// before its first Start, which is what gives it data of its own (so does a look at it from close by); the break reads that
/// data after the first half has come out.
/// </summary>
internal sealed partial class Runner
{
    private const string CoconutName = "Item_Coconut";

    /// <summary>
    /// Every break: of what, whether it had no data of its own yet, the items that came out of it, and the error that cut
    /// it short. First and last of all the patches there, so it sees what the game had before the mod's own.
    /// </summary>
    [HarmonyPatch(typeof(Breakable), nameof(Breakable.Break))]
    internal static class BreakWatch
    {
        internal sealed class Seen
        {
            public int Id;
            public string Item;
            public bool Untouched;
            public HashSet<Item> Before;
            public List<string> Pieces = new List<string>();
            public Exception Error;
        }

        internal static readonly List<Seen> All = new List<Seen>();

        [HarmonyPriority(Priority.First)]
        private static void Prefix(Breakable __instance, out Seen __state)
        {
            Item item = __instance.item;
            __state = __instance.alreadyBroke || item == null ? null : new Seen
            {
                Id = item.GetInstanceID(),
                Item = item.gameObject.name.Replace("(Clone)", ""),
                Untouched = item.data == null,
                Before = new HashSet<Item>(Item.ALL_ITEMS),
            };
        }

        [HarmonyPriority(Priority.Last)]
        private static void Finalizer(Seen __state, Exception __exception)
        {
            if (__state != null)
            {
                __state.Pieces.AddRange(Item.ALL_ITEMS.Where(i => i != null && !__state.Before.Contains(i)).Select(i => i.gameObject.name.Replace("(Clone)", "")));
                __state.Error = __exception;
                All.Add(__state);
            }
        }
    }

    /// <summary>What gave an item its data: the calls that led there, by the data's number (only while a check asks).</summary>
    [HarmonyPatch(typeof(ItemInstanceDataHandler), nameof(ItemInstanceDataHandler.AddInstanceData))]
    internal static class DataMakers
    {
        internal static bool Listening;
        internal static readonly Dictionary<Guid, string> By = new Dictionary<Guid, string>();

        private static void Postfix(ItemInstanceData __0)
        {
            if (Listening && __0 != null)
            {
                By[__0.guid] = string.Join(" < ", new System.Diagnostics.StackTrace(false).GetFrames().Select(f => f.GetMethod()).Where(m => m != null)
                    .Select(m => $"{m.DeclaringType?.Name}.{m.Name}").Where(n => !n.Contains("DataMakers")).Take(7));
            }
        }
    }

    private static bool Named(Item item, string prefab) => item != null && item.gameObject.name.Replace("(Clone)", "").Trim() == prefab;

    private static List<Item> Lying(string prefab) => Item.ALL_ITEMS.Where(i => Named(i, prefab) && i.itemState == ItemState.Ground).ToList();

    private static string Asleep(Item item) => $"fixed {item.rig.isKinematic}, asleep {!item.enabled}, data of its own {item.data != null}";

    private IEnumerator CoconutCheck()
    {
        Character local = Local;
        Item coconut = ItemByName(CoconutName), half = SingletonAsset<ItemDatabase>.Instance.itemLookup.Values.FirstOrDefault(i => i != null && i.gameObject.name.ToLowerInvariant().Contains("coconut") && i != ItemByName(CoconutName));
        foreach (Item kind in SingletonAsset<ItemDatabase>.Instance.itemLookup.Values.Where(i => i != null && i.GetComponent<Breakable>() != null))
        {
            Breakable b = kind.GetComponent<Breakable>();
            Info("breaks: " + kind.gameObject.name, $"on collision {b.breakOnCollision} above {b.minBreakVelocity} m/s into items {Names(b.instantiateOnBreak)} (fixed {b.spawnsItemsKinematic}), other things {Names(b.instantiateNonItemOnBreak)}, sounds {b.breakSFX?.Count ?? 0}");
        }
        Info("a coconut's half", half != null ? half.gameObject.name : "not found");
        List<Item> all = Item.ALL_ITEMS.Where(i => i != null && i.itemState == ItemState.Ground).ToList();
        Info("items on the map", $"{all.Count}: {all.Count(i => i.data == null)} without data of their own ({all.Count(i => i.data == null && !i.enabled && i.rig.isKinematic)} of them asleep and fixed), "
            + $"with data {string.Join(", ", all.Where(i => i.data != null).GroupBy(i => i.gameObject.name.Replace("(Clone)", "")).Select(g => $"{g.Key} x{g.Count()}"))}");
        foreach (IGrouping<string, Item> kind in all.Where(i => i.GetComponent<Breakable>() != null).GroupBy(i => i.gameObject.name.Replace("(Clone)", "")))
        {
            Info("breakable on the map: " + kind.Key, $"{kind.Count()}, {kind.Count(i => i.data == null)} without data");
        }
        List<Item> nuts = Lying(CoconutName).Where(i => i.data == null && i.rig.isKinematic).OrderBy(i => Vector3.Distance(i.transform.position, local.Center)).ToList();
        Info("untouched coconuts", $"{nuts.Count}; the nearest: {string.Join("; ", nuts.Take(4).Select(i => $"{Vector3.Distance(i.transform.position, local.Center):0} m off, {HeightOver(i.transform.position):0.0} m over the ground, {Asleep(i)}"))}");
        if (nuts.Count == 0)
        {
            Fail("a coconut on the beach nobody has touched");
            yield break;
        }
        InputSettings.BackgroundBehavior background = InputSystem.settings.backgroundBehavior;
        InputSystem.settings.backgroundBehavior = InputSettings.BackgroundBehavior.IgnoreFocus;
        Protect(true);
        try
        {
            // ---- what a player does: a coconut thrown at one that hangs or lies there; then something that does not break itself
            Item bugle = ItemByName("Bugle");
            yield return HitUntouched(nuts, "a coconut", coconut, "a thrown coconut", 2);
            yield return HitUntouched(nuts, "a coconut", bugle, "a thrown Bugle", 2);
        }
        finally
        {
            InputSystem.settings.backgroundBehavior = background;
        }
    }

    /// <summary>
    /// The same with an egg in a nest, which breaks by the same code. Something falls on it from 3 m over it: thrown from the
    /// ground, a thing only ever hits the nest around it (the user, watching).
    /// </summary>
    private IEnumerator UntouchedEggCheck()
    {
        if (!(Map.InVolcanoCaldera || Map.InGloom))
        {
            MapHandler.JumpToSegment(Segment.Caldera);
            yield return new WaitForSeconds(10f);
        }
        Character local = Local;
        const string name = "a Bugle falling on an egg nobody has touched breaks it, and it is gone (every ascent)";
        List<Item> eggs = Item.ALL_ITEMS.Where(i => i != null && i.itemState == ItemState.Ground && i.gameObject.name.StartsWith("NestEgg")).ToList();
        List<Item> untouched = eggs.Where(i => i.data == null && i.rig.isKinematic).OrderBy(i => Vector3.Distance(i.transform.position, local.Center)).ToList();
        Info("eggs in the nests", $"{eggs.Count}, {untouched.Count} of them without data of their own");
        Protect(true);
        DataMakers.Listening = true;
        foreach (Item egg in untouched)
        {
            Vector3 at = egg != null ? egg.Center() : Vector3.zero, above = at + Vector3.up * 3f;
            if (egg == null || egg.data != null || !ThrowingSpot(at, out Vector3 spot)
                || (Physics.SphereCast(above, 0.2f, Vector3.down, out RaycastHit first, 3f, ~0, QueryTriggerInteraction.Ignore) && first.collider.GetComponentInParent<Item>() != egg))
            {
                continue;
            }
            local.photonView.RPC("WarpPlayerRPC", RpcTarget.All, spot + Vector3.up * 1.1f, false);
            for (float until = Time.time + 1.5f; Time.time < until;)
            {
                LookAtPoint(local, at);
                yield return null;
            }
            Info("an egg to hit", $"{Vector3.Distance(at, local.Center):0.0} m from the scout; {Asleep(egg)}");
            int id = egg.GetInstanceID();
            BreakWatch.All.Clear();
            Item bugle = PhotonNetwork.InstantiateItemRoom("Bugle", above, Quaternion.identity).GetComponent<Item>();
            bugle.rig.linearVelocity = Vector3.down * 10f;
            BreakWatch.Seen broke = null;
            for (float until = Time.time + 2f; Time.time < until && broke == null;)
            {
                LookAtPoint(local, at);
                broke = BreakWatch.All.FirstOrDefault(b => b.Id == id);
                yield return null;
            }
            if (broke != null && broke.Untouched)
            {
                yield return new WaitForSeconds(0.3f);
                Screenshot("untouched-egg-Bugle");
                yield return new WaitForSeconds(0.6f);
                BrokeWell(name, egg, broke, 1);
                PhotonNetwork.Destroy(bugle.gameObject);
                yield break;
            }
            Info("an egg that was not hit, or not untouched any more", $"{(egg != null ? Asleep(egg) : "gone")}"
                + (egg != null && egg.data != null && DataMakers.By.TryGetValue(egg.data.guid, out string by) ? "; its data came from " + by : ""));
            PhotonNetwork.Destroy(bugle.gameObject);
        }
        Fail(name, "none was hit");
    }

    /// <summary>What came of the break of something nobody had touched: its pieces, no error, and it is gone.</summary>
    private void BrokeWell(string name, Item target, BreakWatch.Seen broke, int pieces) =>
        Check(name, target == null && broke.Error == null && broke.Pieces.Count == pieces,
            $"out of it came [{string.Join(", ", broke.Pieces)}] ({pieces} wanted); it is {(target != null ? $"still there, whole ({Asleep(target)})" : "gone")}; {(broke.Error != null ? "cut short by " + broke.Error.GetType().Name : "no error")}");

    private static float HeightOver(Vector3 at) => Physics.Raycast(at, Vector3.down, out RaycastHit floor, 40f, HelperFunctions.terrainMapMask) ? floor.distance : -1f;

    /// <summary>
    /// A spot on the ground 6 to 9 m from a point, from where a scout sees it with nothing in between. No nearer: an item in
    /// the hand's reach gets its data as soon as the scout looks at it (the game asks it for its name).
    /// </summary>
    private static bool ThrowingSpot(Vector3 at, out Vector3 spot)
    {
        foreach (float off in new[] { 7f, 8f, 6f, 9f })
        {
            for (int turn = 0; turn < 24; turn++)
            {
                Vector3 beside = at + Quaternion.Euler(0f, turn * 15f, 0f) * Vector3.forward * off;
                if (!Physics.Raycast(beside + Vector3.up * 2f, Vector3.down, out RaycastHit floor, 14f, HelperFunctions.terrainMapMask) || floor.normal.y < 0.85f || at.y - floor.point.y > 9f)
                {
                    continue;
                }
                Vector3 eyes = floor.point + Vector3.up * 1.6f;
                if (Physics.CheckCapsule(floor.point + Vector3.up * 0.7f, floor.point + Vector3.up * 1.7f, 0.4f, HelperFunctions.terrainMapMask) || Physics.SphereCast(eyes, 0.25f, (at - eyes).normalized, out _, Vector3.Distance(eyes, at) - 0.6f, HelperFunctions.terrainMapMask))
                {
                    continue;
                }
                spot = floor.point;
                return true;
            }
        }
        spot = Vector3.zero;
        return false;
    }

    /// <summary>
    /// Something nobody has touched, hit by something thrown at it with the button, fully charged (aimed anew after a miss;
    /// one a near miss has knocked loose is awake, and left alone): it breaks into its pieces and is gone.
    /// </summary>
    private IEnumerator HitUntouched(List<Item> things, string what, Item thrown, string with, int pieces)
    {
        Character local = Local;
        CharacterItems hands = local.refs.items;
        string name = $"{with} at {what} nobody has touched breaks it, and it is gone (every ascent)";
        for (int each = 0; each < 5; each++)
        {
            Item target = null;
            Vector3 spot = Vector3.zero;
            while (target == null && things.Count > 0)
            {
                Item next = things[0];
                things.RemoveAt(0);
                target = next != null && next.data == null && ThrowingSpot(next.transform.position, out spot) ? next : null;
            }
            if (target == null)
            {
                Fail(name, "none left that a throw reaches");
                yield break;
            }
            int id = target.GetInstanceID();
            Vector3 at = target.transform.position;
            local.photonView.RPC("WarpPlayerRPC", RpcTarget.All, spot + Vector3.up * 1.1f, false);
            yield return new WaitForSeconds(1.5f);
            Info($"{what} to hit", $"{Vector3.Distance(at, local.Center):0.0} m from the scout, {HeightOver(at):0.0} m over the ground; {Asleep(target)}");
            BreakWatch.All.Clear();
            DataMakers.Listening = true;
            BreakWatch.Seen broke = null;
            Vector3 aimOff = Vector3.up * 0.5f;
            for (int tries = 0; tries < 10 && broke == null && target != null && target.data == null; tries++)
            {
                yield return SpawnIntoHand(thrown);
                if (held == null)
                {
                    yield break;
                }
                List<Item> known = Item.ALL_ITEMS.Where(i => i != null).ToList();
                yield return Tap(Key.Q, hands.delayBeforeThrowCharge + hands.throwChargeTime + 0.3f, () => LookAtPoint(local, at + aimOff));
                // The thrown one on its way: how near it comes, and by how much it misses.
                Item flying = null;
                float nearest = float.MaxValue, speed = 0f;
                Vector3 miss = Vector3.zero;
                for (float until = Time.time + 2.5f; Time.time < until && broke == null;)
                {
                    flying = flying != null ? flying : Item.ALL_ITEMS.FirstOrDefault(i => i != null && i.itemID == thrown.itemID && i.itemState == ItemState.Ground && i != target && !known.Contains(i));
                    if (flying != null && Vector3.Distance(flying.transform.position, at) < nearest)
                    {
                        nearest = Vector3.Distance(flying.transform.position, at);
                        miss = flying.transform.position - at;
                        speed = Mathf.Max(speed, flying.rig.linearVelocity.magnitude);
                    }
                    broke = BreakWatch.All.FirstOrDefault(b => b.Id == id);
                    yield return null;
                }
                if (broke != null)
                {
                    Info($"{with} hits it", $"throw {tries + 1}, {speed:0.0} m/s");
                    break;
                }
                aimOff -= Vector3.ClampMagnitude(miss, 2f) * 0.8f;
                if (flying != null)
                {
                    PhotonNetwork.Destroy(flying.gameObject);
                }
            }
            if (broke == null || !broke.Untouched)
            {
                Info($"{what} that was awake before it was hit hard", $"left alone; {(target != null ? Asleep(target) : "gone")}"
                    + (target != null && target.data != null && DataMakers.By.TryGetValue(target.data.guid, out string by) ? "; its data came from " + by : ""));
                continue;
            }
            yield return new WaitForSeconds(0.4f);
            Screenshot($"untouched-{what.Split(' ').Last()}-{thrown.gameObject.name}");
            yield return new WaitForSeconds(0.6f);
            BrokeWell(name, target, broke, pieces);
            if (target == null)
            {
                yield break;
            }
            // What a player has now: hit again, nothing; picked up, it is a new one.
            BreakWatch.All.Clear();
            Vector3 now = target.transform.position;
            yield return SpawnIntoHand(thrown);
            if (held != null)
            {
                yield return Tap(Key.Q, hands.delayBeforeThrowCharge + hands.throwChargeTime + 0.3f, () => LookAtPoint(local, target != null ? target.Center() : now));
                yield return new WaitForSeconds(1.5f);
                Info("the same one hit once more", $"still there {target != null}, breaks of it {BreakWatch.All.Count(b => b.Id == id)}");
            }
            if (target != null)
            {
                for (byte slot = 0; slot < 3; slot++)
                {
                    local.player.EmptySlot(Optionable<byte>.Some(slot), true);
                }
                local.refs.items.lastEquippedSlotTime = 0f;
                target.Interact(local);
                yield return new WaitForSeconds(1.5f);
                Item mine = local.data.currentItem;
                Info("the one left whole, picked up", mine != null ? $"in the hand: {mine.gameObject.name}, takes itself for broken {mine.TryGetComponent(out Breakable again) && again.alreadyBroke}" : "nothing in the hand");
            }
            yield break;
        }
        Fail(name, "each was awake before it was hit hard");
    }
}
