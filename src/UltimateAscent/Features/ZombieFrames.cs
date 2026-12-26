using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using UnityEngine;

namespace UltimateAscent.Features;

/// <summary>
/// "Smoother Game", what a zombie does in every frame, though it changes far more slowly:
/// <list type="bullet">
/// <item>It tells its mouth to be shut (or open, while it lunges), by the picture's settings' names: 10 millionths of a second each time.
/// It is told as that changes, and once a second.</item>
/// <item>It looks whether it can see whom it is after up to three times over, each by a ray through the whole mountain: what it saw
/// counts for a twentieth of a second.</item>
/// <item>As it runs it feels for a wall to climb within a metre and a quarter, by up to three more of them: on the ground a look every
/// twentieth of a second is plenty; in the air it looks in every frame, as in the game.</item>
/// <item>It hands its animation some thirty settings (how fast it runs, whether it climbs, falls, jumps...), though the animation is looked
/// at only every fifteenth of a second (<see cref="ZombieBodies"/>): it hands them on that often, for all the time since; asleep, twice a second.</item>
/// </list>
/// </summary>
internal static class ZombieFrames
{
    private const float MouthEvery = 1f, SightEvery = 0.05f, SettingsEvery = 0.045f, SettingsAsleep = 0.5f;

    private sealed class Known
    {
        internal bool told, open;
        internal float tellAgain;

        internal Character target;
        internal bool sees;
        internal float lookAgain, feelAgain;

        internal MushroomZombie zombie;
        internal float waited = SettingsEvery;
    }

    private static readonly Dictionary<Character, Known> zombies = new Dictionary<Character, Known>();

    /// <summary>For the tests: each of them as in the game.</summary>
    internal static bool MouthOff, SightOff, SettingsOff, WallsOff;

    /// <summary>The time the settings being handed on stand for.</summary>
    private static float elapsed;

    internal static void Reset() => zombies.Clear();

    private static Known Of(Character character)
    {
        if (!zombies.TryGetValue(character, out Known known))
        {
            if (zombies.Count >= 40)
            {
                foreach (Character gone in zombies.Keys.Where(c => c == null).ToList())
                {
                    zombies.Remove(gone);
                }
            }
            zombies[character] = known = new Known { zombie = character.GetComponent<MushroomZombie>() };
        }
        return known;
    }

    [HarmonyPatch(typeof(MushroomZombie), nameof(MushroomZombie.UpdateMouth))]
    private static class Mouth
    {
        private static bool Prefix(MushroomZombie __instance)
        {
            if (!Plugin.SmootherGame.Value || MouthOff || __instance.character == null)
            {
                return true;
            }
            Known known = Of(__instance.character);
            bool open = __instance._currentState == MushroomZombie.State.Lunging;
            if (known.told && known.open == open && Time.time < known.tellAgain)
            {
                return false;
            }
            known.told = true;
            known.open = open;
            known.tellAgain = Time.time + MouthEvery;
            return true;
        }
    }

    [HarmonyPatch(typeof(MushroomZombie), nameof(MushroomZombie.CanSeeTarget))]
    private static class Sight
    {
        private static bool Prefix(MushroomZombie __instance, Character currentTarget, ref bool __result, out Known __state)
        {
            __state = null;
            if (!Plugin.SmootherGame.Value || SightOff || __instance.character == null || currentTarget == null)
            {
                return true;
            }
            Known known = Of(__instance.character);
            if ((object)known.target == currentTarget && Time.time < known.lookAgain)
            {
                __result = known.sees;
                return false;
            }
            __state = known;
            return true;
        }

        private static void Postfix(Character currentTarget, bool __result, Known __state)
        {
            if (__state != null)
            {
                __state.target = currentTarget;
                __state.sees = __result;
                __state.lookAgain = Time.time + SightEvery;
            }
        }
    }

    [HarmonyPatch(typeof(CharacterClimbing), nameof(CharacterClimbing.TryClimb))]
    private static class FeelsForAWall
    {
        private static bool Prefix(CharacterClimbing __instance)
        {
            Character character = __instance.character;
            if (!Plugin.SmootherGame.Value || WallsOff || character == null || !character.isZombie || !character.data.isGrounded)
            {
                return true;
            }
            Known known = Of(character);
            if (Time.time < known.feelAgain)
            {
                return false;
            }
            known.feelAgain = Time.time + SightEvery;
            return true;
        }
    }

    [HarmonyPatch(typeof(CharacterAnimations), nameof(CharacterAnimations.Update))]
    private static class Settings
    {
        [HarmonyPriority(Priority.Last)]
        private static bool Prefix(CharacterAnimations __instance, bool __runOriginal)
        {
            elapsed = Time.deltaTime;
            Character character = __instance.character;
            if (!__runOriginal || character == null || !character.isZombie || !Plugin.SmootherGame.Value || SettingsOff || ZombieBodies.Off)
            {
                return __runOriginal;
            }
            Known known = Of(character);
            known.waited += elapsed;
            if (known.waited < (ZombieBodies.AtRest(known.zombie) ? SettingsAsleep : SettingsEvery))
            {
                return false;
            }
            elapsed = known.waited;
            known.waited = 0f;
            return true;
        }

        private static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
        {
            MethodInfo time = AccessTools.PropertyGetter(typeof(Time), nameof(Time.deltaTime));
            return instructions.Select(i => i.Calls(time) ? new CodeInstruction(i) { operand = AccessTools.Method(typeof(ZombieFrames), nameof(Elapsed)) } : i);
        }
    }

    private static float Elapsed() => elapsed;
}
