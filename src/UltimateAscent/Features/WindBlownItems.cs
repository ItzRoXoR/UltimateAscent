using System.Collections.Generic;
using HarmonyLib;
using UltimateAscent.Core;
using UnityEngine;

namespace UltimateAscent.Features;

/// <summary>
/// On every ascent: what a wind storm blows about does not set off the mushrooms that burst (the Roots' spore mines and
/// bombs, the Tropics' poison mines). In the game one bursts when a scout touches it or a loose item hits it at 5 m/s or
/// more, and the wind throws every loose item about faster than that: what was dropped, knocked out of a scout's hands or
/// left behind, a Spruce Branch that looks just like the debris flying by (the debris itself is only a picture: it never
/// set one off). Now an item the wind has got hold of bounces off them, and so it does for 10 s after its last push
/// (blown off a ledge, rolling on down a slope). An item a scout throws still bursts them, in the wind too, as does one
/// already flying fast when the wind gets at it (blown up, shot out of a cannon), and a scout's own touch.
/// <para>Only the host's game sets a mushroom off, so the host's is the one that counts; every game reckons it alike.</para>
/// </summary>
internal static class WindBlownItems
{
    /// <summary>For the tests: the game's way again (to compare), and how many hits hard enough to burst a mushroom did not.</summary>
    internal static bool Off;
    internal static int Spared;

    /// <summary>A push weaker than this (m/s²) does not get hold of an item: a gust's first and last moments, an item almost in full shelter.</summary>
    private const float LeastPush = 1f;

    /// <summary>The wind gets hold of an item that lies or moves slower than this (m/s; what it takes to burst a mushroom)...</summary>
    private const float SlowerThan = 5f;

    /// <summary>...unless a scout threw it less than this long ago...</summary>
    private const float ThrownSeconds = 5f;

    /// <summary>...and has it until this long after its last push.</summary>
    private const float HeldSeconds = 10f;

    /// <summary>The items the wind has hold of, with when it last pushed each.</summary>
    private static readonly Dictionary<int, float> held = new Dictionary<int, float>();

    /// <summary>The wind pushes a loose item this hard (called every physics step for each, see <see cref="SnowstormShelter"/>).</summary>
    internal static void Pushed(Item item, Vector3 push)
    {
        if (push.sqrMagnitude < LeastPush * LeastPush || item.rig.isKinematic)
        {
            return;
        }
        int id = item.GetInstanceID();
        if (item.lastThrownAmount > 0f && Time.time - item.lastThrownTime < ThrownSeconds)
        {
            return;
        }
        if (!Has(item) && item.rig.linearVelocity.sqrMagnitude > SlowerThan * SlowerThan)
        {
            return;
        }
        if (held.Count > 2048)
        {
            held.Clear();
        }
        held[id] = Time.time;
    }

    /// <summary>Whether the wind has hold of an item, or had less than 10 s ago.</summary>
    internal static bool Has(Item item) => held.TryGetValue(item.GetInstanceID(), out float at) && Time.time - at < HeldSeconds;

    /// <summary>An item hitting something that goes off at it: a mushroom the wind blew it into does not (one hit does not count as its one burst either).</summary>
    [HarmonyPatch(typeof(EventOnItemCollision), nameof(EventOnItemCollision.OnCollisionEnter))]
    private static class Hit
    {
        private static bool Prefix(EventOnItemCollision __instance, Collision collision)
        {
            if (Off || !Plugin.Ready || !Rules.InRun || !__instance.TryGetComponent(out TriggerEvent _))
            {
                return true;
            }
            Item item = collision.gameObject.GetComponentInParent<Item>();
            if (item == null || !Has(item))
            {
                return true;
            }
            if (item.itemState == ItemState.Ground && collision.relativeVelocity.magnitude > __instance.minCollisionVelocity)
            {
                Spared++;
            }
            return false;
        }
    }
}
