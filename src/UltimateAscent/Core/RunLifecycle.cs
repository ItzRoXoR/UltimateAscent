using System;
using UltimateAscent.Features;
using UltimateAscent.Features.Fixes;
using UltimateAscent.Features.Weather;
using UnityEngine.SceneManagement;

namespace UltimateAscent.Core;

/// <summary>Clears per-climb state whenever a new scene becomes active.</summary>
internal static class RunLifecycle
{
    private static readonly Action[] Resets =
    {
        Overrides.RestoreAll,
        WholeMap.Reset,
        WarmUp.Reset,
        SmoothArrival.Reset,
        LavaRivers.Reset,
        SmallSavings.Reset,
        BarSavings.Reset,
        FarAnimations.Reset,
        FarGeysers.Reset,
        AtRest.Reset,
        OwnTrees.Reset,
        SteadyRocks.Reset,
        SilentLoops.Reset,
        BoardingPassUi.OnSceneChanged,
        BuilderMaps.Look,
        FogSphereRules.Reset,
        A11_RuleZero.Reset,
        A19_NoReviveStatues.Reset,
        A20_BingBong.Reset,
        MiniRunGems.Reset,
        A23_HotSun.Reset,
        BurnedItems.Reset,
        A17_BeeAmbush.Reset,
        A17_Hazards.Reset,
        A17_HotRock.Reset,
        A17_BananaDarkness.Reset,
        A17_Looker.Reset,
        A17_ScoutmasterRoutes.Reset,
        A17_Traps.Reset,
        CitadelCorridor.Reset,
        GloomCrows.Reset,
        PeakZombies.Reset,
        ScatteredBees.Reset,
        A22_Episodes.Reset,
        CalderaPathEruptions.Reset,
        ZombieTargets.Reset,
        ZombieBodies.Reset,
        ZombieFrames.Reset,
        ZombieClimbs.Reset,
        ZombieBursts.Reset,
        A17_ScoutmasterHands.Reset,
        A15_FoodPoison.Reset,
        ToxicDrink.Reset,
        A13_ButterFingers.Reset,
        A14_Items.Reset,
        ClimbingChalkItem.Reset,
        ClimbingChalkHands.Reset,
        ExactStatus.Reset,
        A14_WorseItems.Reset,
        Crabs.Reset,
        Piecemeal.Reset,
        A18_AlpineNights.Reset,
        CalderaTide.Reset,
        MoreNests.Reset,
        GloomFood.Reset,
        KilnAsh.Reset,
        GloomStairs.Reset,
        GloomUpperFog.Reset,
        GloomSpirits.Reset,
        ArrowRain.Reset,
        AlpineSnowfall.Reset,
        ChallengeModes.Reset,
        WeatherRotation.Reset,
        WeatherPhases.Reset,
        WeatherGrace.Reset,
        Sandstorm.Reset,
        StormsInside.Reset,
        A25_AllWeather.Reset,
        ExtraTornadoes.Reset,
        StrayEruptions.Reset,
        Compat.Tfa.Reset,
        WildFoods.OnMapLoaded,
        RunCounts.Reset,
        PainSash.Reset,
        ClownFlyTrap.Reset,
        WindDebris.Reset,
        SpruceNeedles.Reset,
        ItemFixes.Reset,
        HostLossFixes.Reset,
        HostLossCampfires.Reset,
        StashFixes.Reset,
        SpentTriggers.Reset,
        TickFixes.Reset,
        LaunchFixes.Reset,
        CarryFixes.Reset,
    };

    internal static void OnSceneChanged(Scene next)
    {
        foreach (Action reset in Resets)
        {
            try
            {
                reset();
            }
            catch (Exception ex)
            {
                Plugin.Log.LogWarning($"Resetting {reset.Method.DeclaringType?.Name} failed: {ex.Message}");
            }
        }
        if (Rules.InRun && Rules.Level >= Lvl.First)
        {
            Plugin.Log.LogInfo($"Climb started on ascent {Rules.Level}" + (Compat.Tfa.Present ? " (True Final Ascent installed)." : "."));
        }
    }
}
