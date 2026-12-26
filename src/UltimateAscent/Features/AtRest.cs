using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using Peak;
using UnityEngine;
using Looked = Peak.ItemOptimizationManager.ItemOptimizationData;

namespace UltimateAscent.Features;

/// <summary>
/// "Smoother Game", what lies about on the mountain. The game switches off the scripts of an item nobody has touched yet; but one that isn't
/// held by the ground (130 sticks of dynamite in the Mesa, the stones, whatever has been put down once) keeps its scripts running in every
/// frame for good. And to know, it looks at every item on the map in every frame. That was up to 0.6 ms of a frame.
/// <list type="bullet">
/// <item>An item that has lain still for as long as the game remembers it was in use (30 s) has its scripts switched off too, until something moves it.</item>
/// <item>What somebody takes runs from that moment on, so whether an item is moved, and whether a scout is near one of the plants and the like that
/// the game switches by that, need only be looked at now and then (see <see cref="SmallSavings.Every"/>).</item>
/// <item>A stick of dynamite that isn't lit works out in every frame how far off the scout is: only with one about.</item>
/// <item>The wood for the campfires has a script that does nothing, in every frame.</item>
/// <item>The Gloom's worms are pushed upright and its frogs out of the water in every step of the physics, and what is pushed at never falls asleep in
/// the engine, however still it lies (0.4 ms of a frame there). Once one has lain still for a second it is let sleep, just as it lies, until something touches it.</item>
/// </list>
/// </summary>
internal static class AtRest
{
    /// <summary>A stick counts again with the scout this much (m) farther off than where it catches fire.</summary>
    private const float Margin = 15f;

    /// <summary>Slower than this (m or radians a second) for so long (s) it lies still.</summary>
    private const float Still = 0.02f, For = 1f;

    /// <summary>The items put to rest here (those nobody has touched, the game does itself), and the sticks.</summary>
    private static readonly HashSet<Item> lying = new HashSet<Item>();
    private static readonly List<Dynamite> unlit = new List<Dynamite>();

    /// <summary>What is pushed at, and since when it lies still.</summary>
    private static readonly Dictionary<Rigidbody, float> pushed = new Dictionary<Rigidbody, float>();

    /// <summary>The kinds of items that do nothing but what every item does.</summary>
    private static readonly Dictionary<Type, bool> plain = new Dictionary<Type, bool>();

    /// <summary>Another mod has a hand in what an item does in every frame: that goes on for those that lie still, too.</summary>
    private static bool? watched;

    /// <summary>For the tests: all as in the game; and how many rest.</summary>
    internal static bool Off;
    internal static int Lying => lying.Count;
    internal static int Unlit => unlit.Count;
    internal static int Asleep => pushed.Keys.Count(body => body != null && body.IsSleeping());

    private static bool On => Plugin.SmootherGame.Value && !Off;

    /// <summary>(The new map's may rest already: only what is gone goes.)</summary>
    internal static void Reset()
    {
        lying.RemoveWhere(item => item == null);
        unlit.RemoveAll(stick => stick == null);
        foreach (Rigidbody gone in pushed.Keys.Where(body => body == null).ToList())
        {
            pushed.Remove(gone);
        }
    }

    /// <summary>Every frame.</summary>
    internal static void Tick()
    {
        if (!On)
        {
            GiveBack();
        }
    }

    /// <summary>All of them run in every frame again, as in the game.</summary>
    internal static void GiveBack()
    {
        if (lying.Count + unlit.Count + pushed.Count == 0)
        {
            return;
        }
        foreach (Item item in lying.ToList())
        {
            if (item != null && ItemOptimizationManager.ITEM_DATA_LIST.TryGetValue(item, out Looked data))
            {
                Switch(data, true);
            }
        }
        lying.Clear();
        foreach (Dynamite stick in unlit)
        {
            if (stick != null)
            {
                stick.enabled = true;
            }
        }
        unlit.Clear();
        pushed.Clear();
    }

    /// <summary>Somebody joins: the game has every item whose script runs tell them about itself. So do those that rest.</summary>
    internal static void Greet(Photon.Realtime.Player newcomer)
    {
        foreach (Item item in lying.ToList())
        {
            if (item != null && !item.enabled && !item.rig.isKinematic)
            {
                item.OnPlayerEnteredRoom(newcomer);
            }
        }
    }

    [HarmonyPatch(typeof(ItemOptimizationManager), nameof(ItemOptimizationManager.Update))]
    private static class NowAndThen
    {
        [HarmonyPriority(Priority.Last)]
        private static bool Prefix(bool __runOriginal)
        {
            if (!__runOriginal || !On)
            {
                return __runOriginal;
            }
            // Only those in use have anything to count in every frame.
            List<Item> active = Item.ALL_ACTIVE_ITEMS;
            for (int i = active.Count - 1; i >= 0; i--)
            {
                Item item = active[i];
                if (item.itemState == ItemState.Held)
                {
                    item.WasActive();
                }
                else if (ItemOptimizationManager.ITEM_DATA_LIST.ContainsKey(item))
                {
                    item.UpdateEntryInActiveList();
                }
            }
            int every = SmallSavings.Every, turn = Time.frameCount & (every - 1), number = 0;
            foreach (KeyValuePair<Item, Looked> each in ItemOptimizationManager.ITEM_DATA_LIST)
            {
                if ((number++ & (every - 1)) == turn)
                {
                    Look(each.Value);
                }
            }
            List<GenericOptimizer> others = ItemOptimizationManager.GENERIC_LIST;
            for (int i = turn; i < others.Count; i += every)
            {
                others[i].UpdateOptimization();
            }
            Character scout = Character.localCharacter;
            Vector3 center = scout != null ? scout.Center : Vector3.zero;
            for (int i = unlit.Count - 1 - turn; i >= 0; i -= every)
            {
                Dynamite stick = unlit[i];
                if (stick == null || scout == null || stick.item.itemState != ItemState.Ground || Near(stick, center))
                {
                    unlit[i] = unlit[unlit.Count - 1];
                    unlit.RemoveAt(unlit.Count - 1);
                    if (stick != null)
                    {
                        stick.enabled = true;
                    }
                }
            }
            return false;
        }
    }

    private static void Look(Looked data)
    {
        Item item = data.item;
        if (item.itemState == ItemState.Held && !item.inActiveList)
        {
            item.WasActive();
        }
        bool rests = item.itemState == ItemState.Ground && (item.rig.isKinematic || !item.inActiveList && Plain(item) && (item.rig.IsSleeping() || LiesWhereItIsToldTo(item)));
        if (rests == data.scriptsActive)
        {
            Switch(data, !rests);
        }
    }

    /// <summary>
    /// On a guest's game an item is put back in every step to where the host's game last said it lies, and that keeps its body awake for good. Once it
    /// is there, and the last word is seconds old, it may sleep, until the next word or a push.
    /// </summary>
    private static bool LiesWhereItIsToldTo(Item item)
    {
        ItemPhysicsSyncer syncer = item.physicsSyncer;
        if (item.photonView == null || item.photonView.IsMine || syncer.RemoteValue.IsNone || syncer.sinceLastPackage < 2f)
        {
            return false;
        }
        Vector3 place = syncer.RemoteValue.Value.position;
        Quaternion turned = syncer.RemoteValue.Value.rotation;
        Rigidbody body = item.rig;
        if ((body.position - place).sqrMagnitude > 0.005f * 0.005f || Quaternion.Angle(body.rotation, turned) > 1f)
        {
            return false;
        }
        body.Sleep();
        return true;
    }

    /// <summary>As the game does it; and what the mod has added to its stones.</summary>
    private static void Switch(Looked data, bool on)
    {
        Item item = data.item;
        bool still = !on && !item.rig.isKinematic;
        data.scriptsActive = on;
        if (!still || !Watched)
        {
            item.enabled = on;
        }
        item.physicsSyncer.enabled = on;
        if (data.hasBreakable)
        {
            data.breakable.enabled = on;
        }
        if (data.hasImpactSFX)
        {
            data.impactSFX.enabled = on;
        }
        if (still)
        {
            lying.Add(item);
            if (item.TryGetComponent(out StoneFlight flight))
            {
                flight.enabled = false;
            }
        }
        else if (on && lying.Remove(item))
        {
            if (item.TryGetComponent(out StoneFlight flight))
            {
                flight.enabled = true;
            }
            if (item.itemState == ItemState.Ground && !item.rig.isKinematic)
            {
                // (Pushed, not taken: for the game it isn't in use for that.)
                item.RemoveFromActiveList();
            }
        }
    }

    private static bool Plain(Item item)
    {
        Type kind = item.GetType();
        if (!plain.TryGetValue(kind, out bool same))
        {
            same = true;
            for (Type own = kind; same && own != null && own != typeof(Item); own = own.BaseType)
            {
                same = !own.GetMethods(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly)
                    .Any(call => call.Name is "Update" or "LateUpdate" or "FixedUpdate" or "OnEnable" or "OnDisable");
            }
            plain[kind] = same;
        }
        return same;
    }

    /// <summary>(True Final Ascent has: for items in a backpack, and for those up where the game would do away with them.)</summary>
    private static bool Watched
    {
        get
        {
            if (watched == null)
            {
                Patches patches = Harmony.GetPatchInfo(AccessTools.Method(typeof(Item), nameof(Item.Update)));
                watched = patches != null && patches.Owners.Any(owner => !owner.StartsWith(Plugin.Guid, StringComparison.OrdinalIgnoreCase) && !owner.StartsWith(Compat.Tfa.Guid, StringComparison.OrdinalIgnoreCase));
            }
            return watched.Value;
        }
    }

    /// <summary>Taken, or packed: its scripts run from now on, whenever it is looked at next.</summary>
    [HarmonyPatch(typeof(Item), nameof(Item.SetState))]
    private static class Taken
    {
        private static void Postfix(Item __instance, ItemState setState)
        {
            if (setState == ItemState.Ground || !On)
            {
                return;
            }
            if (ItemOptimizationManager.ITEM_DATA_LIST.TryGetValue(__instance, out Looked data) && !data.scriptsActive)
            {
                Switch(data, true);
            }
            if (setState == ItemState.Held)
            {
                __instance.WasActive();
            }
            if (unlit.Count > 0 && __instance.TryGetComponent(out Dynamite stick))
            {
                Wake(stick);
            }
        }
    }

    /// <summary>The game that runs it says it moves.</summary>
    [HarmonyPatch(typeof(ItemPhysicsSyncer), nameof(ItemPhysicsSyncer.OnDataReceived))]
    private static class Moved
    {
        private static void Postfix(ItemPhysicsSyncer __instance)
        {
            if (!__instance.enabled && lying.Contains(__instance.m_item) && ItemOptimizationManager.ITEM_DATA_LIST.TryGetValue(__instance.m_item, out Looked data))
            {
                Switch(data, true);
            }
        }
    }

    /// <summary>So near (or nearly) that the stick catches fire.</summary>
    private static bool Near(Dynamite stick, Vector3 scout)
    {
        // (The game keeps the square of its reach.)
        float reach = Mathf.Sqrt(stick.lightFuseRadius) + Margin;
        return (scout - stick.dynamitePosition).sqrMagnitude < reach * reach;
    }

    [HarmonyPatch(typeof(Dynamite), nameof(Dynamite.Update))]
    private static class NobodyAbout
    {
        private static void Postfix(Dynamite __instance)
        {
            Character scout = Character.localCharacter;
            if (On && scout != null && __instance.item != null && __instance.item.itemState == ItemState.Ground && !Near(__instance, scout.Center)
                && !__instance.GetData<BoolItemData>(DataEntryKey.FlareActive).Value)
            {
                __instance.enabled = false;
                unlit.Add(__instance);
            }
        }
    }

    /// <summary>Lit, by whomever and whatever; or it hears that it is.</summary>
    [HarmonyPatch]
    private static class Lit
    {
        private static IEnumerable<MethodBase> TargetMethods()
        {
            yield return AccessTools.Method(typeof(Dynamite), nameof(Dynamite.SetFlareLitRPC));
            yield return AccessTools.Method(typeof(Dynamite), nameof(Dynamite.OnInstanceDataSet));
        }

        private static void Postfix(Dynamite __instance) => Wake(__instance);
    }

    private static void Wake(Dynamite stick)
    {
        if (!stick.enabled && unlit.Remove(stick))
        {
            stick.enabled = true;
        }
    }

    [HarmonyPatch(typeof(FireWoodItem), nameof(FireWoodItem.Start))]
    private static class DoesNothing
    {
        private static void Postfix(FireWoodItem __instance)
        {
            if (On)
            {
                __instance.enabled = false;
            }
        }
    }

    /// <summary>Whether what is pushed at sleeps, or has lain still for long enough to.</summary>
    private static bool Sleeps(Rigidbody body)
    {
        if (body.IsSleeping())
        {
            return true;
        }
        bool stirs = body.linearVelocity.sqrMagnitude > Still * Still || body.angularVelocity.sqrMagnitude > Still * Still;
        if (stirs || !pushed.TryGetValue(body, out float since))
        {
            pushed[body] = Time.fixedTime;
            return false;
        }
        if (Time.fixedTime - since < For)
        {
            return false;
        }
        body.Sleep();
        return true;
    }

    /// <summary>(Its first half second belongs to the game's own check that it hasn't been thrown out of the ground.)</summary>
    [HarmonyPatch(typeof(BackpackStabilizer), nameof(BackpackStabilizer.FixedUpdate))]
    private static class PushedUpright
    {
        private static bool Prefix(BackpackStabilizer __instance)
        {
            Item item = __instance.backpack;
            return !On || item == null || item.rig == null || item.itemState != ItemState.Ground
                || (__instance.timeSinceSpawned < 0.5f && item.lastThrownAmount < 0.15f && item.photonView.IsMine) || !Sleeps(item.rig);
        }
    }

    [HarmonyPatch(typeof(FrogTongue), nameof(FrogTongue.WaterRaycast))]
    private static class PushedOutOfTheWater
    {
        private static bool Prefix(FrogTongue __instance) => !On || __instance.rig == null || !Sleeps(__instance.rig);
    }
}
