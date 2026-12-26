using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;
using HarmonyLib;
using Photon.Pun;
using UnityEngine;

namespace UltimateAscent.Features;

/// <summary>
/// "Smoother Game", what the storms do for nothing.
/// <list type="bullet">
/// <item>In each step of the physics every storm pushes each zombie on the mountain and the Scoutmaster, and the wind every item somebody has had in
/// their hands as well: in calm weather too, with no force at all. For each it is looked at first how open to the wind it is, and each push of a zombie
/// is a message to every player: with ascent 25's three storms and 15 zombies, 2,250 a second. A push without force is left out, and so is one at the
/// Scoutmaster while he waits, kilometres off.</item>
/// <item>With nobody else in the room a push is not sent through the network's library to come back at once: the scout is just pushed.</item>
/// <item>The wind's streaks get a new point in every frame, hundreds of them over the length of one: the faster the game runs, the more there are, until
/// all the particles in view need more than the 1 MB the engine keeps ready for them. Then it asks Windows for new memory in every frame (0.8 ms). They
/// get one every 1.5 m, which draws the same line to within 2 cm.</item>
/// <item>A storm's picture asks in every frame whether its particles are flying, and to answer the engine first waits until all of them have been moved.
/// It asks four times a second.</item>
/// </list>
/// </summary>
internal static class StormSavings
{
    /// <summary>How far apart the points of the wind's streaks are at least, in their own measure (three times that in metres; the game: 0.2).</summary>
    internal static float PointsApart = 0.5f;

    private const float AskEvery = 0.25f;

    /// <summary>For the tests: all as in the game, or one of them; and how often there was nothing to push.</summary>
    internal static bool Off, StreaksOff, AskingOff;
    internal static long CalmSteps, NoPush, Direct;

    private static bool On => Plugin.SmootherGame.Value && !Off;

    /// <summary>How hard a storm blows now, before it is reckoned how open to it somebody is.</summary>
    private static float Strength(WindChillZone storm) => storm.windForce * (storm.useIntensityCurve ? Mathf.Clamp01(storm.windIntensity - 0.5f) * 2f : 1f);

    [HarmonyPatch(typeof(WindChillZone), nameof(WindChillZone.FixedUpdate))]
    private static class InCalmWeather
    {
        [HarmonyPriority(Priority.Last)]
        private static bool Prefix(WindChillZone __instance, bool __runOriginal)
        {
            if (!__runOriginal || !On || __instance.windActive || Character.localCharacter == null)
            {
                return true;
            }
            float strength = Strength(__instance), dies = Mathf.MoveTowards(__instance.currentForceMult, 0f, Time.fixedDeltaTime);
            if (strength * __instance.windPlayerFactor * dies != 0f || __instance.windMovesItems && strength * __instance.windItemFactor != 0f)
            {
                return true;
            }
            __instance.currentForceMult = dies;
            CalmSteps++;
            return false;
        }
    }

    [HarmonyPatch(typeof(WindChillZone), nameof(WindChillZone.AddWindForceToCharacter))]
    private static class Pushed
    {
        private static bool Prefix(WindChillZone __instance, Character character, float mult)
        {
            if (!On || Strength(__instance) * __instance.windPlayerFactor * mult != 0f && !ZombieBodies.WaitsFarOff(character))
            {
                return true;
            }
            NoPush++;
            return false;
        }
    }

    [HarmonyPatch(typeof(Character), nameof(Character.AddForceAtPosition))]
    private static class NobodyToTell
    {
        private static bool Prefix(Character __instance, Vector3 force, Vector3 point, float radius)
        {
            if (!On || !PhotonNetwork.OfflineMode && (PhotonNetwork.CurrentRoom == null || PhotonNetwork.CurrentRoom.PlayerCount > 1))
            {
                return true;
            }
            __instance.RPCA_AddForceAtPosition(force, point, radius);
            Direct++;
            return false;
        }
    }

    private sealed class Streaks
    {
        internal float[] asInTheGame;
        internal float apart;
    }

    private static readonly ConditionalWeakTable<StormVisual, Streaks> streaks = new ConditionalWeakTable<StormVisual, Streaks>();

    /// <summary>When each storm's particles were last seen flying.</summary>
    private static readonly Dictionary<ParticleSystem, float> flying = new Dictionary<ParticleSystem, float>();

    [HarmonyPatch(typeof(StormVisual), nameof(StormVisual.LateUpdate))]
    private static class Pictures
    {
        private static void Prefix(StormVisual __instance)
        {
            if (__instance.stormType != StormVisual.StormType.Wind || __instance.part == null)
            {
                return;
            }
            float apart = On && !StreaksOff ? PointsApart : 0f;
            Streaks of = streaks.GetOrCreateValue(__instance);
            if (of.apart == apart)
            {
                return;
            }
            of.apart = apart;
            of.asInTheGame ??= __instance.part.Select(p => p != null ? p.trails.minVertexDistance : 0f).ToArray();
            for (int i = 0; i < __instance.part.Length; i++)
            {
                if (__instance.part[i] != null)
                {
                    ParticleSystem.TrailModule trails = __instance.part[i].trails;
                    trails.minVertexDistance = Mathf.Max(of.asInTheGame[i], apart);
                }
            }
        }

        private static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
        {
            MethodInfo ask = AccessTools.PropertyGetter(typeof(ParticleSystem), nameof(ParticleSystem.isPlaying));
            return instructions.Select(i => i.Calls(ask) ? new CodeInstruction(i) { opcode = OpCodes.Call, operand = AccessTools.Method(typeof(StormSavings), nameof(IsPlaying)) } : i);
        }
    }

    private static bool IsPlaying(ParticleSystem storm)
    {
        if (!On || AskingOff)
        {
            return storm.isPlaying;
        }
        float now = Time.time;
        if (flying.TryGetValue(storm, out float seen) && now >= seen && now - seen < AskEvery)
        {
            return true;
        }
        if (flying.Count > 16)
        {
            flying.Clear();
        }
        bool playing = storm.isPlaying;
        if (playing)
        {
            flying[storm] = now;
        }
        return playing;
    }
}
