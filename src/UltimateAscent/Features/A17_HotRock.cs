using System.Collections.Generic;
using System.Runtime.CompilerServices;
using HarmonyLib;
using UltimateAscent.Core;
using UnityEngine;
using Status = CharacterAfflictions.STATUSTYPE;

namespace UltimateAscent.Features;

/// <summary>
/// Ascent 17: hot rock. The Kiln's (25 magma rocks and 5 hot bridges on every map that has one, nowhere else) gives 2.5 heat a second
/// to a scout within a magma rock's reach (the game's: 11 m from its middle, some 5 m from its face; the bridges have none), 5 to one
/// who stands on it or touches it and 7.5 to one who climbs it. That is all it gives, as it lands on the bar from ascent 14 on (the
/// user's numbers, 2026-12-28; until then its reach, a touch and climbing each gave their own, 15 to 23 in all). Every rock counts for
/// itself, as in the game: two close together heat twice.
/// The Caldera's lava pillars and streams, which add heat to what else they do, burn while you climb them the way ice rocks chill
/// you: 2.5 heat every 0.3 s, on top of touching them. The game gives none of them a climbing effect. (Ice rocks and petrifying
/// stones have one of their own; see <see cref="A17_Hazards"/>.) Not while True Final Ascent's Flash Freeze has them cold.
/// </summary>
internal static class A17_HotRock
{
    /// <summary>The Kiln's hot rock: heat a second within its reach, standing on it, climbing it.</summary>
    internal const float Near = 0.025f;
    internal const float Standing = 0.05f;
    internal const float Climbing = 0.075f;

    /// <summary>
    /// What a scout last did on a rock holds for this long, so that neither a step nor a new grip breaks it off (walking leaves up to
    /// 0.23 s between two touches). In the game a touch counts for 0.75 s.
    /// </summary>
    internal const float Holds = 0.5f;

    /// <summary>The rest of what is hot: ice rocks' climbing interval, and what one of their ticks puts on the bar.</summary>
    private const float TickSeconds = 0.3f;
    private const float HeatPerTick = 0.025f;

    private const string HeatSource = "hot rock";

    private static float lastTick = -10f;

    private sealed class Surface
    {
        internal CollisionModifier solid;

        /// <summary>Hot to the touch. The Kiln's rock is nothing else; the Caldera's lava adds heat to what else it does.</summary>
        internal bool hot, rock;

        internal bool listed;
        internal int reachedIn = -10;
        internal float touched = -10f, climbed = -10f;

        /// <summary>What this rock gives the scout now, a second.</summary>
        internal float Heat => Time.time < climbed + Holds ? Climbing : Time.time < touched + Holds ? Standing : Time.frameCount <= reachedIn + 1 ? Near : 0f;
    }

    private static readonly Surface Cool = new Surface();

    private static readonly ConditionalWeakTable<CollisionModifier, Surface> surfaces = new ConditionalWeakTable<CollisionModifier, Surface>();
    private static readonly ConditionalWeakTable<StatusEmitter, Surface> zones = new ConditionalWeakTable<StatusEmitter, Surface>();

    /// <summary>The rocks that heat the scout now.</summary>
    private static readonly List<Surface> warm = new List<Surface>();

    internal static void Reset()
    {
        lastTick = -10f;
        foreach (Surface rock in warm)
        {
            rock.listed = false;
        }
        warm.Clear();
    }

    /// <summary>(Never asked while the freeze has it cold: what it is then is not what it is.)</summary>
    private static Surface SurfaceOf(CollisionModifier solid)
    {
        if (!surfaces.TryGetValue(solid, out Surface surface))
        {
            surface = new Surface { solid = solid };
            if (solid.applyEffects && !solid.applyPetrify)
            {
                surface.rock = solid.statusType == Status.Hot && solid.damage > 0f;
                surface.hot = surface.rock || (solid.additionalMods != null && solid.additionalMods.Exists(mod => mod != null && mod.statusType == Status.Hot && mod.amount > 0f));
            }
            surfaces.Add(solid, surface);
        }
        return surface;
    }

    /// <summary>The rock whose heat this is: it hangs beside it. (A campfire's and the like have none.)</summary>
    private static Surface RockOf(StatusEmitter zone)
    {
        if (!zones.TryGetValue(zone, out Surface surface))
        {
            surface = Cool;
            if (zone.statusType == Status.Hot && zone.transform.parent != null)
            {
                foreach (CollisionModifier solid in zone.transform.parent.GetComponentsInChildren<CollisionModifier>(true))
                {
                    if (SurfaceOf(solid).rock)
                    {
                        surface = SurfaceOf(solid);
                        break;
                    }
                }
            }
            zones.Add(zone, surface);
        }
        return surface;
    }

    private static void List(Surface rock)
    {
        if (!rock.listed)
        {
            rock.listed = true;
            warm.Add(rock);
        }
    }

    /// <summary>The scout is within the reach of this zone: true if it is a hot rock's, whose heat is given here instead.</summary>
    internal static bool Reaches(StatusEmitter zone)
    {
        Surface surface = RockOf(zone);
        if (!surface.rock)
        {
            return false;
        }
        surface.reachedIn = Time.frameCount;
        List(surface);
        return true;
    }

    /// <summary>Someone touches this: true if it is hot rock, whose heat is given here instead (to the local scout; the game gives nobody else any either).</summary>
    internal static bool Touches(CollisionModifier solid, Character character)
    {
        Surface surface = SurfaceOf(solid);
        if (!surface.rock)
        {
            return false;
        }
        if (character != null && character.IsLocal)
        {
            surface.touched = Time.time;
            List(surface);
        }
        return true;
    }

    internal static void Tick()
    {
        if (warm.Count == 0)
        {
            return;
        }
        Character local = Character.localCharacter;
        bool on = Rules.Enabled(Lvl.Hazards) && local != null && !local.data.dead;
        float all = 0f;
        for (int i = warm.Count - 1; i >= 0; i--)
        {
            Surface rock = warm[i];
            float heat = on && rock.solid != null && !Compat.Tfa.TurnedCold(rock.solid) ? rock.Heat : 0f;
            if (heat <= 0f)
            {
                rock.listed = false;
                warm.RemoveAt(i);
            }
            all += heat;
        }
        if (all > 0f)
        {
            ExactStatus.Add(local.refs.afflictions, Status.Hot, A15_StrongerAilments.FromAscent15(Status.Hot, all) * Time.deltaTime, HeatSource);
        }
    }

    /// <summary>The game samples the wall every physics step while you climb.</summary>
    [HarmonyPatch(typeof(CharacterClimbing), nameof(CharacterClimbing.SampleWall))]
    private static class HotRockClimbing
    {
        private static void Postfix(CharacterClimbing __instance, RaycastHit __result)
        {
            Character character = __instance.character;
            if (character == null || !character.IsLocal || !character.data.isClimbing || character.data.climbMod != null || __result.collider == null || !Rules.Enabled(Lvl.Hazards))
            {
                return;
            }
            CollisionModifier solid = __result.collider.GetComponent<CollisionModifier>();
            if (solid == null || Compat.Tfa.TurnedCold(solid))
            {
                return;
            }
            Surface surface = SurfaceOf(solid);
            if (surface.rock)
            {
                surface.climbed = Time.time;
                List(surface);
            }
            else if (surface.hot && Time.time >= lastTick + TickSeconds)
            {
                lastTick = Time.time;
                character.refs.afflictions.AddStatus(Status.Hot, A15_StrongerAilments.Raw(Status.Hot, HeatPerTick));
            }
        }
    }
}
