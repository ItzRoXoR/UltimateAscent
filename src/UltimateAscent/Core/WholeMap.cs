using System;
using System.Collections.Generic;
using Photon.Pun;
using UnityEngine;

namespace UltimateAscent.Core;

/// <summary>
/// The map's own things of a kind, in all of its parts, those asleep too. The engine finds them by going through everything
/// there is (15-40 ms, in True Final Ascent's giant blocks 100: a stutter each time), so each kind is looked for once a climb,
/// if it can be behind the loading screen (see <see cref="Features.WarmUp"/>), and remembered. Not for what comes and goes
/// (items, creatures, ropes). In TFA's own climbs, whose maps it builds and changes itself, each is looked for whenever asked.
/// </summary>
internal static class WholeMap
{
    private static readonly Dictionary<Type, Component[]> known = new Dictionary<Type, Component[]>();

    /// <summary>All of a kind (some may be gone by now, and be null).</summary>
    internal static T[] All<T>() where T : Component
    {
        if (known.TryGetValue(typeof(T), out Component[] found))
        {
            return (T[])found;
        }
        T[] all = UnityEngine.Object.FindObjectsByType<T>(FindObjectsInactive.Include, FindObjectsSortMode.None);
        if (!Compat.Tfa.FinalAscentActive && !Compat.Tfa.BuilderActive)
        {
            known[typeof(T)] = all;
        }
        return all;
    }

    /// <summary>All of these kinds in one look through the map (which takes hardly longer than one for a single kind).</summary>
    internal static void LookForAll(params Type[] kinds)
    {
        if (Compat.Tfa.FinalAscentActive || Compat.Tfa.BuilderActive)
        {
            return;
        }
        List<Component>[] found = new List<Component>[kinds.Length];
        for (int i = 0; i < kinds.Length; i++)
        {
            found[i] = new List<Component>();
        }
        // (By a script's own type: which of the kinds it is one of.)
        Dictionary<Type, int[]> which = new Dictionary<Type, int[]>();
        foreach (MonoBehaviour script in UnityEngine.Object.FindObjectsByType<MonoBehaviour>(FindObjectsInactive.Include, FindObjectsSortMode.None))
        {
            Type type = script.GetType();
            if (!which.TryGetValue(type, out int[] of))
            {
                which[type] = of = Array.FindAll(Array.ConvertAll(kinds, kind => kind.IsAssignableFrom(type) ? Array.IndexOf(kinds, kind) : -1), i => i >= 0);
            }
            foreach (int i in of)
            {
                found[i].Add(script);
            }
        }
        for (int i = 0; i < kinds.Length; i++)
        {
            Component[] all = (Component[])Array.CreateInstance(kinds[i], found[i].Count);
            for (int k = 0; k < all.Length; k++)
            {
                all[k] = found[i][k];
            }
            known[kinds[i]] = all;
        }
    }

    /// <summary>All of a kind in one part of the map, those asleep too (some may be gone by now, and be left out).</summary>
    internal static T[] Under<T>(Component part) where T : Component
    {
        Transform place = part.transform;
        // (What hangs by itself by now is not found from there.)
        return known.ContainsKey(typeof(T)) || Features.OwnTrees.Pegs.Count > 0
            ? Array.FindAll(All<T>(), one => one != null && Features.OwnTrees.IsBelow(one.transform, place)) : part.GetComponentsInChildren<T>(true);
    }

    /// <summary>
    /// What comes and goes of a kind (creatures, ropes), those awake: anything the players share has a network number, and the
    /// network's own list of them is gone through in no time. Only for scripts that sit where their network number does.
    /// </summary>
    internal static List<T> Networked<T>() where T : Component
    {
        List<T> all = new List<T>();
        foreach (PhotonView view in PhotonNetwork.PhotonViewCollection)
        {
            if (view != null && view.gameObject.activeInHierarchy && view.TryGetComponent(out T one))
            {
                all.Add(one);
            }
        }
        return all;
    }

    /// <summary>The first of a kind that is still there, or null.</summary>
    internal static T Any<T>() where T : Component
    {
        foreach (T one in All<T>())
        {
            if (one != null)
            {
                return one;
            }
        }
        return null;
    }

    internal static void Reset() => known.Clear();
}
