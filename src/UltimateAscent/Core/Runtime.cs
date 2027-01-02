using System;
using ExitGames.Client.Photon;
using Photon.Pun;
using Photon.Realtime;
using UltimateAscent.Features;
using UltimateAscent.Features.Weather;

namespace UltimateAscent.Core;

/// <summary>Drives the per-frame logic of every rule and receives Photon room callbacks.</summary>
internal sealed class Runtime : MonoBehaviourPunCallbacks, IOnEventCallback
{
    private static readonly Action[] Ticks =
    {
        LatePatches.Tick,
        HostOptions.Publish,
        FastForward.Tick,
        LongSounds.Tick,
        WarmUp.Tick,
        QuietCleanup.Tick,
        SmallSavings.Tick,
        LeanPoints.Tick,
        FarAnimations.Tick,
        FarGeysers.Tick,
        AtRest.Tick,
        ManyAtOnce.Tick,
        Features.Fixes.SteadyRocks.Tick,
        OwnTrees.Tick,
        SilentLoops.Tick,
        SmoothArrival.Tick,
        Piecemeal.Tick,
        Brightness.Tick,
        BoardingPassUi.Tick,
        Features.Fixes.RopeFixes.Tick,
        Features.Fixes.ItemFixes.Tick,
        Features.Fixes.HostLossFixes.Tick,
        Features.Fixes.HostLossCampfires.Tick,
        Features.Fixes.GloomLights.Tick,
        A11_RuleZero.Tick,
        A19_NoReviveStatues.Tick,
        MiniRunGems.Tick,
        A20_BingBong.Tick,
        A23_HotSun.Tick,
        BurnedItems.Tick,
        // (After the burning: what that has taken out of a backpack stays out.)
        Features.Fixes.StashFixes.Tick,
        A17_BeeAmbush.Tick,
        A17_Looker.Tick,
        A17_BananaDarkness.Tick,
        A15_FoodPoison.Tick,
        ToxicDrink.Tick,
        A13_ButterFingers.Tick,
        A14_Items.Tick,
        A17_Traps.Tick,
        CitadelCorridor.Tick,
        GloomCrows.Tick,
        PeakZombies.Tick,
        ZombieBursts.Tick,
        Crabs.Tick,
        A22_Episodes.Tick,
        ClimbingChalkHands.Tick,
        CalderaTide.Tick,
        MoreNests.Tick,
        GloomFood.Tick,
        KilnAsh.Tick,
        GloomStairs.Tick,
        GloomUpperFog.Tick,
        GloomSpirits.Tick,
        ArrowRain.Tick,
        A17_Hazards.Tick,
        A17_HotRock.Tick,
        AlpineSnowfall.Tick,
        WeatherGrace.Tick,
        WeatherRotation.Tick,
        A25_AllWeather.Tick,
        StormFactory.Tick,
        Sandstorm.Tick,
        StormsInside.Tick,
        ExtraTornadoes.Tick,
        StrayEruptions.Tick,
        WindDebris.Tick,
        SixSlotBackpack.Tick,
        DeployKey.Tick,
        ChallengeModes.Tick,
        CosmeticUnlocks.Tick,
        PainSash.Tick,
        RunCounts.Tick,
        Compat.ItemStats.Watch,
    };

    private readonly bool[] failed = new bool[Ticks.Length];

    /// <summary>The first frame: the game's input system runs, and the mod's own keys can join it.</summary>
    private void Start() => OwnKeys.Listen();

    private void Update()
    {
        if (!Plugin.Ready)
        {
            return;
        }
        for (int i = 0; i < Ticks.Length; i++)
        {
            if (failed[i])
            {
                continue;
            }
            try
            {
                Ticks[i]();
            }
            catch (Exception ex)
            {
                // One broken rule must not take the others down; log it once and switch it off.
                failed[i] = true;
                Plugin.Log.LogError($"{Ticks[i].Method.DeclaringType?.Name}.{Ticks[i].Method.Name} failed and was switched off for this session: {ex}");
            }
        }
    }

    public override void OnDisable()
    {
        base.OnDisable();
        FastForward.GiveBack();
        QuietCleanup.GiveBack();
        SmallSavings.GiveBack();
        FarAnimations.GiveBack();
        FarGeysers.GiveBack();
        AtRest.GiveBack();
        ManyAtOnce.GiveBack();
        Features.Fixes.SteadyRocks.GiveBack();
        OwnTrees.GiveBack();
        SilentLoops.GiveBack();
    }

    public void OnEvent(EventData photonEvent)
    {
        Features.Fixes.HostLossFixes.Heard(photonEvent);
        Features.Fixes.HostLossCampfires.Heard(photonEvent);
        Features.Fixes.StashFixes.Heard(photonEvent);
        Net.Receive(photonEvent);
    }

    public override void OnPlayerEnteredRoom(Photon.Realtime.Player newPlayer) => AtRest.Greet(newPlayer);

    public override void OnJoinedRoom()
    {
        Net.SetLocalPlayer(BoardingPassUi.VersionKey, Plugin.Version);
        HostOptions.Publish();
    }

    public override void OnMasterClientSwitched(Photon.Realtime.Player newMasterClient)
    {
        Features.Fixes.HostLossFixes.HostChanged();
        Features.Fixes.SpentTriggers.HostChanged();
        A11_RuleZero.Reset();
        HostOptions.Publish();
    }

    public override void OnRoomPropertiesUpdate(Hashtable propertiesThatChanged)
    {
    }
}
