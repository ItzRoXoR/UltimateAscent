using System;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using UltimateAscent.Core;
using UnityEngine;
using UnityEngine.SceneManagement;
using Zorro.Core;
using MovingSawBlade = global::Peak.MovingSawBlade;
using Object = UnityEngine.Object;
using SpikeRoller = global::Peak.SpikeRoller;

namespace UltimateAscent.Features;

/// <summary>
/// "Smoother Game", what never stands still on the mountain. All of the mountain hangs below one object of the scene, and what hangs together
/// the engine keeps as one tree: 140,000 to 240,000 objects, with the parts of the mountain that are off. When one thing in it has
/// moved, the drawing goes through all of the tree to find out which, several times over, and so does the physics if it is solid. That was
/// every frame, for a Looker behind its rock. So these hang by themselves instead: the Lookers, the storms' pictures, which go where the scout and the
/// camera go in calm weather too, the Alps' sleepy berries, the Caldera's condors, its river of lava and the heat over it, the loose parts of the crashed
/// plane, the Gloom's fly traps and the surface of its sleepy fog, which goes where the scout goes, the Citadel's saws, spike balls and spike rollers,
/// which never stop, and what rises: the Citadel's fog, the Kiln's lava, the Nadir's ghosts.
/// Nothing else changes for them: they are where they were, and on and off with what they hung below.
/// <para>Not in True Final Ascent's own climbs: it looks for the things of the maps it builds by where they hang.</para>
/// </summary>
internal static class OwnTrees
{
    /// <summary>Stays where a thing hung: what becomes of that place becomes of the stand the thing hangs at now.</summary>
    internal sealed class Peg : MonoBehaviour
    {
        internal Transform Thing;
        internal GameObject Stand;
        internal int Place;

        private void OnEnable()
        {
            if (Stand != null)
            {
                Stand.SetActive(true);
            }
        }

        private void OnDisable()
        {
            if (Stand != null)
            {
                Stand.SetActive(false);
            }
        }

        private void OnDestroy()
        {
            if (Stand != null)
            {
                Destroy(Stand);
            }
        }

        internal void HangBack()
        {
            if (Thing != null && Stand != null && Thing.parent == Stand.transform)
            {
                Thing.SetParent(transform, false);
                Thing.SetSiblingIndex(Place);
            }
            if (Stand != null)
            {
                Destroy(Stand);
            }
            Stand = null;
            Destroy(this);
        }
    }

    /// <summary>Stands in for the place a thing hung at: just as it is, but by itself.</summary>
    private sealed class StandIn : MonoBehaviour
    {
        internal Transform Place;
    }

    /// <summary>A tree this small is gone through in no time.</summary>
    private const int Big = 5000;

    /// <summary>So many more fit into the mountain's tree without the engine making it anew (see <see cref="NoRoomToSpare"/>).</summary>
    private const int Spare = 20000;

    private static readonly List<Transform> things = new List<Transform>();
    private static readonly List<Peg> pegs = new List<Peg>();
    private static bool on;

    /// <summary>What all the stands hang below: a tree of a few thousand objects, gone through at once, where dozens of small ones would be gone through one by one.</summary>
    private static Transform grove;

    /// <summary>For the tests: everything hangs where the game has it.</summary>
    internal static bool Off;

    /// <summary>For the tests: how many places the mountain's tree had before the empty ones were taken away.</summary>
    internal static int RoomBefore { get; private set; }

    /// <summary>For the tests: where things hung that hang by themselves now, and all that should.</summary>
    internal static IReadOnlyList<Peg> Pegs => pegs;
    internal static IReadOnlyList<Transform> Things => things;

    private static bool Wanted => Plugin.SmootherGame.Value && !Off;

    internal static void Reset()
    {
        things.RemoveAll(thing => thing == null);
        pegs.RemoveAll(peg => peg == null);
    }

    /// <summary>The option may be switched in the middle of a climb.</summary>
    internal static void Tick()
    {
        if (on == Wanted)
        {
            return;
        }
        if (on)
        {
            GiveBack();
            return;
        }
        on = true;
        Reset();
        foreach (Transform thing in things)
        {
            HangOut(thing);
        }
    }

    internal static void GiveBack()
    {
        on = false;
        foreach (Peg peg in pegs)
        {
            if (peg != null)
            {
                peg.HangBack();
            }
        }
        pegs.Clear();
    }

    private static void Add(Transform thing)
    {
        if (thing == null || things.Contains(thing) || Compat.Tfa.FinalAscentActive || Compat.Tfa.BuilderActive)
        {
            return;
        }
        things.Add(thing);
        if (Wanted)
        {
            on = true;
            HangOut(thing);
        }
    }

    private static void HangOut(Transform thing)
    {
        Transform above = thing.parent;
        // (What hangs below something that hangs out already goes with it; what is solid and part of another body stays part of it.)
        if (above == null || thing.root == grove || thing.root.hierarchyCount < Big || !Plain(above) || above.GetComponentInParent<Rigidbody>(true) != null)
        {
            return;
        }
        GameObject stand = new GameObject("UltimateAscent " + thing.name);
        stand.SetActive(above.gameObject.activeInHierarchy);
        if (grove == null)
        {
            grove = new GameObject("UltimateAscent Own Trees").transform;
            SceneManager.MoveGameObjectToScene(grove.gameObject, above.gameObject.scene);
        }
        stand.transform.SetParent(grove, false);
        stand.transform.SetPositionAndRotation(above.position, above.rotation);
        stand.transform.localScale = above.lossyScale;
        stand.AddComponent<StandIn>().Place = above;
        Peg peg = above.gameObject.AddComponent<Peg>();
        peg.Thing = thing;
        peg.Place = thing.GetSiblingIndex();
        thing.SetParent(stand.transform, false);
        peg.Stand = stand;
        pegs.Add(peg);
    }

    /// <summary>Whether a place, a turn and a size are all there is to it: below something turned and stretched at once things are skewed, and by itself nothing can be.</summary>
    private static bool Plain(Transform above)
    {
        Vector3 scale = above.lossyScale;
        Matrix4x4 real = above.localToWorldMatrix, made = Matrix4x4.TRS(above.position, above.rotation, scale);
        float least = 0.0002f * Mathf.Max(Mathf.Abs(scale.x), Mathf.Abs(scale.y), Mathf.Abs(scale.z));
        for (int i = 0; i < 12; i++)
        {
            if (Mathf.Abs(real[i] - made[i]) > least)
            {
                return false;
            }
        }
        return true;
    }

    /// <summary>Whether a thing hangs below this place, as the game has it.</summary>
    internal static bool IsBelow(Transform thing, Transform place)
    {
        if (thing.IsChildOf(place))
        {
            return true;
        }
        if (grove == null || thing.root != grove)
        {
            return false;
        }
        StandIn stand = thing.GetComponentInParent<StandIn>(true);
        return stand != null && stand.Place != null && stand.Place.IsChildOf(place);
    }

    /// <summary>What a thing hangs below, as the game has it.</summary>
    internal static Transform Above(Transform thing)
    {
        Transform above = thing.parent;
        return above != null && above.TryGetComponent(out StandIn stand) && stand.Place != null ? stand.Place : above;
    }

    /// <summary>
    /// The engine makes a tree twice as big whenever it is full, and goes through its empty places too: a map has 230,000 objects and room
    /// for 470,000. (Behind the loading screen: all of it is written anew.)
    /// </summary>
    internal static string NoRoomToSpare()
    {
        MapHandler map = MapHandler.Exists ? Singleton<MapHandler>.Instance : null;
        GameObject ground = map != null && map.segments != null ? map.segments.FirstOrDefault(part => part != null && part.segmentParent != null)?.segmentParent : null;
        if (ground == null || Compat.Tfa.FinalAscentActive || Compat.Tfa.BuilderActive)
        {
            return "none here";
        }
        Transform tree = ground.transform.root;
        int before = RoomBefore = tree.hierarchyCapacity, wanted = tree.hierarchyCount + Spare;
        if (before > wanted + Spare)
        {
            tree.hierarchyCapacity = wanted;
        }
        return $"{tree.hierarchyCount} objects, room for {tree.hierarchyCapacity} (was {before})";
    }

    /// <summary>All of them hang below one object, which is all the game knows them by.</summary>
    [HarmonyPatch(typeof(Looker), nameof(Looker.Start))]
    private static class Lookers
    {
        private static void Postfix(Looker __instance) => Add(__instance.transform.parent);
    }

    /// <summary>(It has found its storm by now, which is what it hangs below.)</summary>
    [HarmonyPatch(typeof(StormVisual), nameof(StormVisual.Start))]
    private static class Storms
    {
        private static void Postfix(StormVisual __instance) => Add(__instance.transform);
    }

    /// <summary>A pane before the camera.</summary>
    [HarmonyPatch(typeof(LavaPost), nameof(LavaPost.Start))]
    private static class HeatOverTheLava
    {
        private static void Postfix(LavaPost __instance) => Add(__instance.transform);
    }

    [HarmonyPatch(typeof(OrbThatMakesYouSleepy), nameof(OrbThatMakesYouSleepy.Start))]
    private static class SleepyBerries
    {
        private static void Postfix(OrbThatMakesYouSleepy __instance) => Add(__instance.transform);
    }

    [HarmonyPatch(typeof(Condor), nameof(Condor.Start))]
    private static class Condors
    {
        private static void Postfix(Condor __instance) => Add(__instance.transform);
    }

    /// <summary>(It rises and falls, and its sound goes along with the scout.)</summary>
    [HarmonyPatch(typeof(Lava), nameof(Lava.Start))]
    private static class RiverOfLava
    {
        private static void Postfix(Lava __instance)
        {
            if (__instance.name == "River")
            {
                Add(__instance.transform);
            }
        }
    }

    [HarmonyPatch(typeof(WobbleSpinBounce), nameof(WobbleSpinBounce.Start))]
    private static class LooseParts
    {
        private static void Postfix(WobbleSpinBounce __instance) => Add(__instance.target);
    }

    [HarmonyPatch(typeof(MovingSawBlade), nameof(MovingSawBlade.Start))]
    private static class Saws
    {
        private static void Postfix(MovingSawBlade __instance) => Add(__instance.transform);
    }

    [HarmonyPatch(typeof(SwingingAxe), nameof(SwingingAxe.Start))]
    private static class SpikeBalls
    {
        private static void Postfix(SwingingAxe __instance) => Add(__instance.transform);
    }

    [HarmonyPatch(typeof(SpikeRoller), nameof(SpikeRoller.Start))]
    private static class SpikeRollers
    {
        private static void Postfix(SpikeRoller __instance) => Add(__instance.transform);
    }

    /// <summary>(Its bones never rest, whether anybody sees it or not.)</summary>
    [HarmonyPatch(typeof(VenusFlyTrap), nameof(VenusFlyTrap.Start))]
    private static class FlyTraps
    {
        private static void Postfix(VenusFlyTrap __instance) => Add(__instance.transform);
    }

    /// <summary>All of it: how high it goes, the fog or lava itself, and its surface, which goes where the scout goes.</summary>
    [HarmonyPatch(typeof(LavaRising), nameof(LavaRising.Start))]
    private static class WhatRises
    {
        private static void Postfix(LavaRising __instance) => Add(__instance.transform);
    }

    /// <summary>(The surface of a fog that rises rises with what it hangs below.)</summary>
    [HarmonyPatch(typeof(PlayerTrackParticles), nameof(PlayerTrackParticles.Start))]
    private static class FogSurface
    {
        private static void Postfix(PlayerTrackParticles __instance)
        {
            GameObject surface = __instance.fx;
            if (surface != null && __instance.repositionDelta < 1f && surface.transform.parent == __instance.transform && __instance.GetComponentInParent<LavaRising>(true) == null)
            {
                Add(surface.transform);
            }
        }
    }
}
