using System;
using HarmonyLib;
using UltimateAscent.Compat;
using UltimateAscent.Features;
using Zorro.Core;

namespace UltimateAscent.SmokeTest;

/// <summary>
/// What comes from the sky and kills a scout in checks about something else: the rising fog (poison from ascent 18), the sun
/// (23, and the Mesa's) and the nights' cold. While <see cref="Spares"/> is on, a check lets statuses through (to see an
/// injury land, say) and is not about these: they add nothing then. While <see cref="FogWaits"/> is on, the fog does not start
/// to rise at all (on ascent 9 and up it would 20 s into every climb). True Final Ascent's FINAL ASCENT moves its fog itself.
/// </summary>
internal static class HeldSky
{
    internal static bool Spares;
    internal static bool FogWaits = true;

    internal static readonly Type[] Patches = { typeof(FogStart), typeof(FogHarm), typeof(SunHeat), typeof(MesaSunHeat), typeof(NightScope), typeof(NightCold) };

    /// <summary>How deep in the game's update of the statuses that come by themselves (the nights' cold is one).</summary>
    private static int night;

    /// <summary>The fog waits again where it starts in this part of the map.</summary>
    internal static void FogBack()
    {
        OrbFogHandler fog = Singleton<OrbFogHandler>.Instance;
        if (Tfa.FinalAscentActive || fog == null || fog.sphere == null || fog.origins == null || fog.currentID < 0 || fog.currentID >= fog.origins.Length)
        {
            return;
        }
        fog.isMoving = false;
        fog.hasArrived = false;
        fog.currentWaitTime = 0f;
        fog.InitNewSphere(fog.origins[fog.currentID]);
        fog.sphere.ENABLE = 0f;
    }

    /// <summary>Locks the scout's statuses for as long as one of the game's calls lasts (false: nothing to undo).</summary>
    private static bool Lock()
    {
        Character local = Character.localCharacter;
        if (!Spares || local == null || local.statusesLocked)
        {
            return false;
        }
        local.statusesLocked = true;
        return true;
    }

    private static void Unlock(bool locked)
    {
        if (locked && Character.localCharacter != null)
        {
            Character.localCharacter.statusesLocked = false;
        }
    }

    [HarmonyPatch(typeof(OrbFogHandler), nameof(OrbFogHandler.WaitToMove))]
    private static class FogStart
    {
        [HarmonyPriority(Priority.First)]
        private static bool Prefix() => !FogWaits || Tfa.FinalAscentActive;
    }

    [HarmonyPatch(typeof(FogSphere), nameof(FogSphere.SetSharderVars))]
    private static class FogHarm
    {
        private static void Prefix(out bool __state) => __state = Lock();

        private static void Finalizer(bool __state) => Unlock(__state);
    }

    /// <summary>Ascent 23's sun (and Hot Mode's). What is held up to it still roasts.</summary>
    [HarmonyPatch(typeof(A23_HotSun), nameof(A23_HotSun.Sunbathe))]
    private static class SunHeat
    {
        private static void Prefix(ref float heat)
        {
            if (Spares)
            {
                heat = 0f;
            }
        }
    }

    [HarmonyPatch(typeof(HotSun), nameof(HotSun.Update))]
    private static class MesaSunHeat
    {
        private static void Prefix(out bool __state) => __state = Lock();

        private static void Finalizer(bool __state) => Unlock(__state);
    }

    [HarmonyPatch(typeof(CharacterAfflictions), nameof(CharacterAfflictions.UpdateNormalStatuses))]
    private static class NightScope
    {
        private static void Prefix() => night++;

        private static void Finalizer() => night--;
    }

    /// <summary>Asked by the game (and by ascent 18's longer nights) right before the cold is added.</summary>
    [HarmonyPatch(typeof(Ascents), "get_" + nameof(Ascents.isNightCold))]
    private static class NightCold
    {
        [HarmonyPriority(Priority.Last)]
        private static void Postfix(ref bool __result)
        {
            if (Spares && night > 0)
            {
                __result = false;
            }
        }
    }
}
