using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using Peak;
using Photon.Pun;
using UltimateAscent.Core;
using UltimateAscent.Features;
using UnityEngine;
using Zorro.Core;
using Object = UnityEngine.Object;

namespace UltimateAscent.SmokeTest;

/// <summary>For the tests: the items that tell somebody who joins about themselves.</summary>
[HarmonyPatch(typeof(Item), nameof(Item.OnPlayerEnteredRoom))]
internal static class Greeted
{
    internal static readonly HashSet<Item> By = new HashSet<Item>();

    private static bool Prefix(Item __instance)
    {
        By.Add(__instance);
        return false;
    }
}

internal sealed partial class Runner
{
    private static bool Dynamic(Item item) => item != null && item.itemState == ItemState.Ground && item.gameObject.activeInHierarchy && !item.rig.isKinematic;

    private static List<Item> Resting() => ItemOptimizationManager.ITEM_DATA_LIST.Keys.Where(i => Dynamic(i) && !i.enabled).ToList();

    private static string Most<T>(IEnumerable<T> all, Func<T, string> name, int most = 8) =>
        string.Join(", ", all.GroupBy(name).OrderByDescending(g => g.Count()).Take(most).Select(g => $"{g.Count()}x {g.Key}"));

    /// <summary>What lies about there, what of it rests, and what doesn't and why.</summary>
    private void WhatRests(string where)
    {
        string Name(Component one) => one.name.Replace("(Clone)", "");
        string Why(Item i) => i.rig.isKinematic ? (i.enabled ? "held by the ground, running" : "held by the ground") : !i.enabled ? "resting" : i.inActiveList ? "in use lately" : i.rig.IsSleeping() ? "lying still but running" : "stirring";
        Item[] ground = ItemOptimizationManager.ITEM_DATA_LIST.Keys.Where(i => i != null && i.itemState == ItemState.Ground && i.gameObject.activeInHierarchy).ToArray();
        Info($"rest: {where}: items on the ground", $"{ground.Length}: " + string.Join("; ", ground.GroupBy(Why).OrderByDescending(g => g.Count()).Select(g => $"{g.Count()} {g.Key} ({Most(g, Name)})")));
        Dynamite[] sticks = FindObjectsByType<Dynamite>(FindObjectsInactive.Exclude, FindObjectsSortMode.None);
        Info($"rest: {where}: sticks of dynamite", $"{sticks.Length}, {sticks.Count(s => s.enabled)} running, {AtRest.Unlit} looked at in turns");
        Rigidbody[] bodies = FindObjectsByType<Rigidbody>(FindObjectsInactive.Exclude, FindObjectsSortMode.None);
        Info($"rest: {where}: bodies", $"{bodies.Length}; awake: {Most(bodies.Where(b => !b.isKinematic && !b.IsSleeping()), b => MoveWatch.Owner(b.transform), 12)}");
        EarlyWorm[] worms = FindObjectsByType<EarlyWorm>(FindObjectsInactive.Exclude, FindObjectsSortMode.None);
        FrogTongue[] frogs = FindObjectsByType<FrogTongue>(FindObjectsInactive.Exclude, FindObjectsSortMode.None);
        if (worms.Length + frogs.Length > 0)
        {
            Info($"rest: {where}: worms and frogs", $"{worms.Length} worms, {worms.Count(w => w.item.rig.IsSleeping())} asleep, off upright by {string.Join(" ", worms.Take(8).Select(w => $"{Vector3.Angle(w.item.transform.up, Vector3.up):0.0}"))}, the first turns '{(worms.Length > 0 && worms[0].rotate != null ? worms[0].rotate.tf.name : "")}'"
                + $" by {(worms.Length > 0 && worms[0].rotate != null ? worms[0].rotate.rotation.ToString() : "")}; {frogs.Length} frogs, {frogs.Count(f => f.rig.IsSleeping())} asleep, {frogs.Count(f => f.sleeping)} with nobody near, {frogs.Count(f => f.inWater)} over ground or water; "
                + string.Join(" ", frogs.Take(6).Select(f => $"[{f.rig.linearVelocity.magnitude:0.000} m/s, {f.rig.angularVelocity.magnitude:0.000}, threshold {f.rig.sleepThreshold:0.000}, on '{(f.waterCastHit.transform != null ? f.waterCastHit.transform.tag : "nothing")}']")));
        }
        Info($"rest: {where}: animations", $"{FarAnimations.Known} known, {FarAnimations.Over} over, {FarAnimations.InTurns} in turns; the engine runs {Most(FindObjectsByType<Animator>(FindObjectsInactive.Exclude, FindObjectsSortMode.None).Where(a => a.isActiveAndEnabled && a.runtimeAnimatorController != null), a => MoveWatch.Owner(a.transform), 14)}");
        IGrouping<Type, MonoBehaviour>[] kinds = FindObjectsByType<MonoBehaviour>(FindObjectsInactive.Exclude, FindObjectsSortMode.None).Where(s => s.isActiveAndEnabled).GroupBy(s => s.GetType()).ToArray();
        string Calls(string call)
        {
            var these = kinds.Where(k => Has(k.Key, call)).OrderByDescending(k => k.Count()).ToList();
            return $"{these.Sum(k => k.Count())} ({string.Join(", ", these.Take(16).Select(k => $"{k.Count()}x {k.Key.Name}"))})";
        }
        Info($"rest: {where}: scripts called", $"in a frame {Calls("Update")}; at its end {Calls("LateUpdate")}; in a step of the physics {Calls("FixedUpdate")}");
    }

    /// <summary>(Without the line Harmony writes to the log for each method that isn't there.)</summary>
    private static bool Has(Type kind, string call)
    {
        const System.Reflection.BindingFlags own = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.DeclaredOnly;
        for (Type at = kind; at != null && at != typeof(MonoBehaviour); at = at.BaseType)
        {
            if (at.GetMethod(call, own, null, Type.EmptyTypes, null) != null)
            {
                return true;
            }
        }
        return false;
    }

    /// <summary>"atrest": what lies there rests, and does all it does in the game as soon as it matters.</summary>
    private IEnumerator RestIsHarmless(string where, Vector3 home, Vector3 along)
    {
        WhatRests(where);
        // (That was one very long frame: the next one would count as a third of a second.)
        yield return new WaitForSeconds(1f);
        yield return Pushed(where);
        yield return TakenAndDropped(where);
        yield return Newcomer(where);
        yield return OnAGuestsGame(where);
        yield return SticksLight(where, home, along);
        yield return WormsStandUp(where);
    }

    private IEnumerator Pushed(string where)
    {
        // (Those here: the ground of the part before this one is gone, and what lay on it lies far below on something else.)
        List<Item> some = Resting().Where(i => Vector3.Distance(i.transform.position, Local.Center) < 350f).OrderBy(i => i.GetInstanceID()).Take(6).ToList();
        if (some.Count == 0)
        {
            Info($"rest: {where}: nothing rests to be pushed");
            yield break;
        }
        foreach (Item item in some)
        {
            item.rig.linearVelocity = Vector3.up * 4f;
        }
        yield return new WaitForSeconds(0.15f);
        int run = some.Count(i => i != null && i.enabled && i.physicsSyncer.enabled), used = some.Count(i => i != null && i.inActiveList);
        float until = Time.time + 12f;
        while (Time.time < until && some.Any(i => i != null && i.enabled))
        {
            yield return null;
        }
        some.RemoveAll(i => i == null);
        Check($"{where}: an item that is pushed runs at once, and rests again as soon as it lies still", run == some.Count && used == 0 && some.All(i => !i.enabled),
            $"{some.Count} pushed ({Most(some, i => i.name.Replace("(Clone)", ""))}): {run} ran after 0.15 s, {used} of them as if used; {some.Count(i => !i.enabled)} rest after {12f - (until - Time.time):0.0} s");
    }

    private IEnumerator TakenAndDropped(string where)
    {
        Item item = Resting().FirstOrDefault(i => i.GetComponent<Dynamite>() == null && i.UIData.canPocket);
        if (item == null || Local.data.currentItem != null)
        {
            Info($"rest: {where}: nothing rests that could be taken");
            yield break;
        }
        string name = item.name.Replace("(Clone)", "");
        CharacterItems hands = Local.refs.items;
        hands.lastEquippedSlotTime = 0f;
        item.Interact(Local);
        for (float until = Time.time + 3f; Time.time < until && Local.data.currentItem == null;)
        {
            yield return null;
        }
        yield return new WaitForSeconds(0.5f);
        Item held = Local.data.currentItem;
        bool runs = held != null && held.enabled && held.inActiveList && Item.ALL_ACTIVE_ITEMS.Contains(held);
        if (held != null)
        {
            byte slot = hands.currentSelectedSlot.Value;
            ItemInstanceData data = Local.player.GetItemSlot(slot).data;
            hands.photonView.RPC("DropItemRpc", RpcTarget.All, 0f, slot, held.transform.position, Vector3.zero, held.transform.rotation, data, false);
            yield return new WaitForSeconds(0.8f);
            Item lies = Item.ALL_ITEMS.FirstOrDefault(i => i != null && i.data == data && i.itemState == ItemState.Ground);
            Check($"{where}: an item that rests is taken and dropped as ever", runs && lies != null && lies.enabled && lies.inActiveList, $"{name}: in the hands {runs}, dropped {(lies != null ? $"runs {lies.enabled}, in use {lies.inActiveList}" : "gone")}");
        }
        else
        {
            Fail($"{where}: an item that rests is taken", $"{name}: not in the hands");
        }
    }

    private IEnumerator Newcomer(string where)
    {
        Harmony listen = new Harmony("ua.smoketest.greeted");
        listen.CreateClassProcessor(typeof(Greeted)).Patch();
        List<Item> Tell()
        {
            Greeted.By.Clear();
            // (What was switched on or off since is still waiting to get on or off Photon's list; the game brings it up to date before it tells anybody.)
            AccessTools.Method(typeof(Photon.Realtime.LoadBalancingClient), "UpdateCallbackTargets").Invoke(PhotonNetwork.NetworkingClient, null);
            foreach (Item item in ((IEnumerable)AccessTools.Field(typeof(Photon.Realtime.LoadBalancingClient), "InRoomCallbackTargets").GetValue(PhotonNetwork.NetworkingClient)).OfType<Item>().ToList())
            {
                item.OnPlayerEnteredRoom(PhotonNetwork.LocalPlayer);
            }
            AtRest.Greet(PhotonNetwork.LocalPlayer);
            return Greeted.By.Where(i => i != null).ToList();
        }
        yield return null;
        int rest = Resting().Count;
        List<Item> now = Tell();
        AtRest.Off = true;
        yield return FramesPass(12);
        List<Item> game = Tell();
        AtRest.Off = false;
        listen.UnpatchSelf();
        yield return FramesPass(12);
        Check($"{where}: somebody who joins is told of the same items as in the game", rest > 0 && now.Count == game.Count && !now.Except(game).Any(), $"{rest} rest; {now.Count} tell, in the game {game.Count}; one too many: {Most(now.Except(game), i => i.name)}; missing: {Most(game.Except(now), i => i.name)}");
    }

    private IEnumerator OnAGuestsGame(string where)
    {
        yield return new WaitForSeconds(1f);
        List<Item> some = Resting().Where(i => i.GetComponent<Dynamite>() == null || i.GetComponent<Dynamite>() is Dynamite s && !s.enabled).OrderBy(i => i.GetInstanceID()).Skip(6).Take(5).ToList();
        if (some.Count == 0)
        {
            yield break;
        }
        List<(ItemPhysicsSyncData lay, int whose)> was = some.Select(i => (i.physicsSyncer.GetDataToWrite(), i.photonView.ControllerActorNr)).ToList();
        for (int i = 0; i < some.Count; i++)
        {
            some[i].photonView.ControllerActorNr = 99;
            some[i].physicsSyncer.RemoteValue = Optionable<ItemPhysicsSyncData>.Some(was[i].lay);
            some[i].physicsSyncer.OnDataReceived(was[i].lay);
            some[i].rig.WakeUp();
        }
        yield return new WaitForSeconds(0.3f);
        int run = some.Count(i => i.enabled && !i.photonView.IsMine);
        float from = Time.time;
        while (Time.time < from + 10f && some.Any(i => i.enabled))
        {
            yield return null;
        }
        float took = Time.time - from;
        float off = some.Select((it, i) => Vector3.Distance(it.rig.position, was[i].lay.position)).Max();
        int rest = some.Count(i => !i.enabled && i.rig.IsSleeping());
        for (int i = 0; i < some.Count; i++)
        {
            ItemPhysicsSyncData moved = was[i].lay;
            moved.position += new Unity.Mathematics.float3(0f, 1f, 0f);
            moved.linearVelocity = new Unity.Mathematics.float3(0f, 1f, 0f);
            some[i].physicsSyncer.RemoteValue = Optionable<ItemPhysicsSyncData>.Some(moved);
            some[i].physicsSyncer.OnDataReceived(moved);
        }
        yield return new WaitForSeconds(0.4f);
        int follow = some.Where((it, i) => it.enabled && it.physicsSyncer.enabled && it.rig.position.y > was[i].lay.position.y + 0.5f).Count();
        for (int i = 0; i < some.Count; i++)
        {
            some[i].physicsSyncer.RemoteValue = Optionable<ItemPhysicsSyncData>.Some(was[i].lay);
            some[i].physicsSyncer.OnDataReceived(was[i].lay);
        }
        yield return new WaitForSeconds(6f);
        float back = some.Select((it, i) => Vector3.Distance(it.rig.position, was[i].lay.position)).Max();
        int again = some.Count(i => !i.enabled);
        for (int i = 0; i < some.Count; i++)
        {
            some[i].physicsSyncer.RemoteValue = Optionable<ItemPhysicsSyncData>.None;
            some[i].photonView.ControllerActorNr = was[i].whose;
        }
        Check($"{where}: on a guest's game items rest where the host's says they lie, and follow at once when it says they move", run == some.Count && rest == some.Count && off < 0.006f && follow == some.Count && again == some.Count && back < 0.006f,
            $"{some.Count} as if somebody else's: {run} run at a word, {rest} rest {took:0.0} s later, at most {off * 1000f:0.0} mm off; {follow} follow the next word; {again} rest again back in their places, at most {back * 1000f:0.0} mm off");
    }

    private IEnumerator SticksLight(string where, Vector3 home, Vector3 along)
    {
        List<Dynamite> all = FindObjectsByType<Dynamite>(FindObjectsInactive.Exclude, FindObjectsSortMode.None).ToList();
        if (all.Count == 0)
        {
            yield break;
        }
        float reach = Mathf.Sqrt(all[0].lightFuseRadius);
        Dynamite stick = all.Where(s => !s.enabled && (s.transform.position - s.dynamitePosition).magnitude < 0.5f && Vector3.Distance(s.transform.position, home) > 60f)
            .OrderBy(s => all.Count(o => o != s && Vector3.Distance(o.transform.position, s.transform.position) < 15f)).FirstOrDefault();
        if (stick == null)
        {
            Fail($"{where}: a stick of dynamite that rests, away from here", $"{all.Count} sticks, {all.Count(s => !s.enabled)} rest");
            yield break;
        }
        Vector3 place = stick.dynamitePosition;
        bool Burns(Dynamite s) => s != null && s.GetData<BoolItemData>(DataEntryKey.FlareActive).Value;
        // Two metres outside its reach first: it runs, and doesn't burn. Then inside.
        yield return GoTo(place + Vector3.up * (reach + 4f));
        bool near = stick != null && stick.enabled, early = Burns(stick);
        float gap = Vector3.Distance(Local.Center, place);
        yield return GoTo(place + Vector3.up * (reach - 2.5f));
        float since = Time.time;
        while (Time.time < since + 3f && stick != null && !Burns(stick))
        {
            yield return null;
        }
        bool burns = stick == null || Burns(stick);
        string took = $"{Time.time - since:0.00} s after getting within {Vector3.Distance(Local.Center, place):0.0} m of its {reach:0.0}";
        yield return HangAt(home, along);
        Check($"{where}: a stick of dynamite that rests runs with a scout about, and catches fire where it does in the game", near && !early && burns, $"{gap:0.0} m off: running {near}, burning {early}; burning {burns}, {took}");
    }

    private IEnumerator GoTo(Vector3 at)
    {
        LandFlight();
        Local.photonView.RPC("WarpPlayerRPC", RpcTarget.All, at, false);
        yield return null;
        wings = Local.gameObject.AddComponent<Wings>();
        wings.Scout = Local;
        wings.Take(new List<Vector3> { at }, 5f);
        yield return new WaitForSeconds(1f);
    }

    private IEnumerator WormsStandUp(string where)
    {
        List<EarlyWorm> worms = FindObjectsByType<EarlyWorm>(FindObjectsInactive.Exclude, FindObjectsSortMode.None).Where(w => Map.InGloom && Dynamic(w.item) && w.item.rig.IsSleeping()).Take(5).ToList();
        if (worms.Count == 0)
        {
            yield break;
        }
        List<(Vector3 at, float off)> was = worms.Select(w => (w.item.rig.position, Vector3.Angle(w.item.transform.up, Vector3.up))).ToList();
        foreach (EarlyWorm worm in worms)
        {
            worm.item.rig.angularVelocity = worm.item.transform.right * 4f;
        }
        yield return new WaitForSeconds(0.2f);
        int awake = worms.Count(w => !w.item.rig.IsSleeping());
        float most = worms.Max(w => Vector3.Angle(w.item.transform.up, Vector3.up));
        for (float until = Time.time + 15f; Time.time < until && worms.Any(w => !w.item.rig.IsSleeping());)
        {
            yield return null;
        }
        Check($"{where}: a worm that is knocked over is pushed upright again, then sleeps", awake == worms.Count && worms.All(w => w.item.rig.IsSleeping()) && worms.Select((w, i) => Vector3.Angle(w.item.transform.up, Vector3.up) - was[i].off).Max() < 8f,
            $"{worms.Count}: {awake} woke, tipped by up to {most:0} degrees; {worms.Count(w => w.item.rig.IsSleeping())} asleep, off upright by {string.Join(" ", worms.Select(w => $"{Vector3.Angle(w.item.transform.up, Vector3.up):0.0}"))} (before {string.Join(" ", was.Select(w => $"{w.off:0.0}"))})");
    }
}
