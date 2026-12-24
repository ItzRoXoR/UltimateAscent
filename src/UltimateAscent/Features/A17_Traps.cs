using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using HarmonyLib;
using UltimateAscent.Core;
using UnityEngine;
using MovingSawBlade = global::Peak.MovingSawBlade;
using SpikeRoller = global::Peak.SpikeRoller;
using SpikeTrap = global::Peak.SpikeTrap;
using TrickLuggage = global::Peak.TrickLuggage;

namespace UltimateAscent.Features;

/// <summary>
/// Ascent 17: the Citadel's traps and chests, and the Alpine's napberries.
/// <list type="bullet">
/// <item>Wall saws hit for 30 on the first touch (the game: 15); the Central Tower's saw for 7.5 a
/// second (the game: nothing, its damage is left empty). Spike rollers hit for 10 (the game: 5),
/// swinging spike balls for up to 60 by their speed (the game: 25). Arrows and spiked fences: see
/// <see cref="A17_Hazards"/>.</item>
/// <item>The traps move 1.5 times as fast: the spike rollers (the Central Tower's ring saws among them) sweep
/// round and turn on their axles, the spike balls swing and turn their heads, and the saws run along their walls,
/// their blades wobbling 1.5 times as fast too. Every scout's game moves them by the run's shared clock, so they
/// stay in step. The pressure plates' spikes come up 1.5 times as soon (0.53 s after the
/// step; the game: 0.8 s).</item>
/// <item>Ladders help less: climbing one is 1.5 times as fast as climbing rock (the game: 3 times) and costs 75%
/// of its stamina (the game: 25%). Ladders another mod made easier stay as they are (<see cref="MadeEasier"/>).</item>
/// <item>Mimic chests release gas that puts 5 drowsiness, 2.5 poison and 2.5 spores on you every 0.5 s
/// (the game: 5 drowsiness), and look like ordinary chests (the game gives its mimics a chest of their own). A
/// 35% share of the ordinary chests in the Citadel are mimics too, picked anew for each climb (the same ones for
/// every player): they release the same gas when opened, and keep their loot like the game's own mimics.</item>
/// <item>Napberries pulse once a second (the game: twice every 3 s).</item>
/// <item>An arrow trap's green warning line reaches only 5 m out of its opening (the game: all the way to where
/// the arrow would land), except for 3 s in every 20, when it reaches all the way; the same moment for every player
/// (the room's clock).</item>
/// </list>
/// </summary>
internal static class A17_Traps
{
    private static bool On => Rules.Enabled(Lvl.Hazards);

    private const float SawFirstHit = 0.3f;
    private const float TowerSawHit = 0.075f;
    private const float RollerInjury = 0.1f;
    private const float SpikeBallInjury = 0.6f;

    /// <summary>How much faster the spike rollers and the swinging spike balls move.</summary>
    internal const float TrapSpeed = 1.5f;

    /// <summary>A ladder's climbing speed and stamina, against climbing rock (the game's: 3 and 0.25).</summary>
    internal const float LadderSpeed = 1.5f;
    internal const float LadderStamina = 0.75f;

    /// <summary>The game counts a climbing surface this cheap as a ladder (its ladder crosshair).</summary>
    internal const float GameLadderStamina = 0.34f;

    /// <summary>
    /// A ladder cheaper than this is none of the game's (0.25): another mod made it easier on purpose. True Final Ascent's
    /// Builder has such ladders (0.1) up the domes of a Kiln or a Citadel that goes down the mountain: 40-50 m in one go,
    /// the only way out, so that a full bar always gets a scout to the top.
    /// </summary>
    internal const float MadeEasier = 0.2f;

    /// <summary>The share of the Citadel's ordinary chests that are mimics.</summary>
    internal const float MimicShare = 0.35f;

    /// <summary>What the mimic gas puts on the bar every tick (0.5 s): drowsiness, and poison and spores each.</summary>
    internal const float GasDrowsy = 0.05f;
    internal const float GasPoisonSpores = 0.025f;

    /// <summary>The napberry animation holds two pulses in a 3 s loop; played 1.5x as fast, that is one a second.</summary>
    private const float NapberryPace = 1.5f;

    /// <summary>How long a mimic's gas object stays around after it is released (its gas lasts 10 s).</summary>
    private const float GasCleanupSeconds = 20f;

    [HarmonyPatch(typeof(MovingSawBlade), nameof(MovingSawBlade.OnTriggerStay))]
    private static class Saws
    {
        private static void Prefix(MovingSawBlade __instance)
        {
            if (!On)
            {
                return;
            }
            float first = Overrides.Original(__instance, "initial", __instance.initialInjury);
            if (first > 0f)
            {
                Overrides.Set(__instance, nameof(MovingSawBlade.initialInjury), SawFirstHit);
            }
            else if (Overrides.Original(__instance, "cooldown", __instance.initialInjuryCooldown) <= 0f)
            {
                // The Central Tower's saw: every hit counts as a first hit, once per its 1 s timeout.
                Overrides.Set(__instance, nameof(MovingSawBlade.initialInjury), TowerSawHit * Overrides.Original(__instance, "timeout", __instance.timeout));
            }
        }
    }

    /// <summary>
    /// A spike roller's sweep, as the game sets it from the run's clock, 1.5 times as fast, and its rollers turn on
    /// their axles 1.5 times as fast too.
    /// </summary>
    [HarmonyPatch(typeof(SpikeRoller), nameof(SpikeRoller.UpdateSpin))]
    private static class FasterRollers
    {
        private static bool Prefix(SpikeRoller __instance)
        {
            if (!On || RunManager.Instance == null)
            {
                return true;
            }
            float time = RunManager.Instance.TimeSinceRunStarted;
            __instance.rb.MoveRotation(Quaternion.Euler(0f, time * TrapSpeed * __instance.spinnerSpeed % 360f, 0f));
            foreach (Transform roller in __instance.roller)
            {
                roller.localEulerAngles = new Vector3(time * TrapSpeed * __instance._finalRollerSpeed % 360f, 0f, 0f);
            }
            return false;
        }
    }

    /// <summary>
    /// A swinging spike ball swings and turns its head 1.5 times as fast (also where it works out its swing again
    /// after bumping into rock).
    /// </summary>
    [HarmonyPatch]
    private static class FasterSpikeBalls
    {
        private static System.Collections.Generic.IEnumerable<System.Reflection.MethodBase> TargetMethods()
        {
            yield return AccessTools.Method(typeof(SwingingAxe), nameof(SwingingAxe.SetAxeRotation));
            yield return AccessTools.Method(typeof(SwingingAxe), nameof(SwingingAxe.OnCollisionEnter));
        }

        private static void Prefix(SwingingAxe __instance, out float[] __state)
        {
            __state = null;
            if (On)
            {
                __state = new[] { __instance.swingSpeed, __instance.spikeHeadRotateSpeed };
                __instance.swingSpeed *= TrapSpeed;
                __instance.spikeHeadRotateSpeed *= TrapSpeed;
            }
        }

        private static Exception Finalizer(SwingingAxe __instance, float[] __state, Exception __exception)
        {
            if (__state != null)
            {
                __instance.swingSpeed = __state[0];
                __instance.spikeHeadRotateSpeed = __state[1];
            }
            return __exception;
        }
    }

    /// <summary>
    /// The game takes a spike ball away once it has bumped into rock too often within 1.75 s of its last bump (it counts
    /// as stuck). At 1.5 times the speed every bump comes that much sooner, so balls that swing freely went too (2 of 16 on
    /// map 126, 2026-12-24). The time since the last bump therefore counts 1.5 times: the same balls go as in the plain game.
    /// </summary>
    [HarmonyPatch(typeof(SwingingAxe), nameof(SwingingAxe.OnCollisionEnter))]
    private static class SpikeBallsStay
    {
        [HarmonyPriority(Priority.Last)]
        private static void Prefix(SwingingAxe __instance, out float __state)
        {
            __state = __instance._timeLastBounced;
            float since = Time.time - __state;
            if (On && since > SwingingAxe.debounce)
            {
                __instance._timeLastBounced = Time.time - since * TrapSpeed;
            }
        }

        [HarmonyPriority(Priority.First)]
        private static Exception Finalizer(SwingingAxe __instance, float __state, Exception __exception)
        {
            // a bump into rock has set it to this very moment; after anything else the real time comes back
            if (__instance._timeLastBounced != Time.time)
            {
                __instance._timeLastBounced = __state;
            }
            return __exception;
        }
    }

    /// <summary>A ladder's speed and stamina while the climbing works them out (the crosshair still shows a ladder).</summary>
    [HarmonyPatch]
    private static class WeakerLadders
    {
        private static System.Collections.Generic.IEnumerable<System.Reflection.MethodBase> TargetMethods()
        {
            yield return AccessTools.Method(typeof(CharacterClimbing), nameof(CharacterClimbing.Update));
            yield return AccessTools.Method(typeof(CharacterClimbing), nameof(CharacterClimbing.FixedUpdate));
        }

        private static void Prefix(CharacterClimbing __instance, out LadderValues __state)
        {
            __state = null;
            ClimbModifierSurface ladder = __instance.character != null ? __instance.character.data.climbMod : null;
            if (!On || ladder == null || ladder.staminaUsageMultiplier > GameLadderStamina || ladder.staminaUsageMultiplier < MadeEasier)
            {
                return;
            }
            __state = new LadderValues { ladder = ladder, speed = ladder.speedMultiplier, stamina = ladder.staminaUsageMultiplier };
            ladder.speedMultiplier = LadderSpeed;
            ladder.staminaUsageMultiplier = LadderStamina;
        }

        private static Exception Finalizer(LadderValues __state, Exception __exception)
        {
            // The same ladder, even if the scout moved on to another surface meanwhile.
            if (__state != null && __state.ladder != null)
            {
                __state.ladder.speedMultiplier = __state.speed;
                __state.ladder.staminaUsageMultiplier = __state.stamina;
            }
            return __exception;
        }
    }

    private sealed class LadderValues
    {
        internal ClimbModifierSurface ladder;
        internal float speed;
        internal float stamina;
    }

    /// <summary>
    /// A saw runs along its wall 1.5 times as fast (its back-and-forth by the run's clock), and its blade wobbles 1.5
    /// times as fast too (the game's only turning of the blade).
    /// </summary>
    [HarmonyPatch(typeof(MovingSawBlade), nameof(MovingSawBlade.Update))]
    private static class FasterSaws
    {
        private static void Prefix(MovingSawBlade __instance)
        {
            if (!On)
            {
                return;
            }
            Overrides.Set(__instance, nameof(MovingSawBlade.pathLength), Overrides.Original(__instance, "pathLength", __instance.pathLength) * TrapSpeed);
            Overrides.Set(__instance, nameof(MovingSawBlade.sawOscillateSpeed), Overrides.Original(__instance, "oscillate", __instance.sawOscillateSpeed) * TrapSpeed);
        }
    }

    /// <summary>A pressure plate's spikes come up 1.5 times as soon after the step (every scout's game runs the plate's own timing).</summary>
    [HarmonyPatch(typeof(SpikeTrap), nameof(SpikeTrap.SpikeTrapRPC))]
    private static class QuickerPlates
    {
        private static void Prefix(SpikeTrap __instance)
        {
            if (On)
            {
                Overrides.Set(__instance, nameof(SpikeTrap.spikeWaitTime), Overrides.Original(__instance, "wait", __instance.spikeWaitTime) / TrapSpeed);
                Overrides.Set(__instance, nameof(SpikeTrap.readyTweenTime), Overrides.Original(__instance, "ready", __instance.readyTweenTime) / TrapSpeed);
            }
        }
    }

    [HarmonyPatch(typeof(SpikeRoller), nameof(SpikeRoller.OnCollisionEnter))]
    private static class Rollers
    {
        private static void Prefix(SpikeRoller __instance)
        {
            if (On)
            {
                Overrides.Set(__instance, nameof(SpikeRoller.injury), RollerInjury);
            }
        }
    }

    [HarmonyPatch(typeof(SwingingAxe), nameof(SwingingAxe.OnCollisionEnter))]
    private static class SpikeBalls
    {
        private static void Prefix(SwingingAxe __instance)
        {
            if (On)
            {
                Overrides.Set(__instance, nameof(SwingingAxe.maxInjury), SpikeBallInjury);
            }
        }
    }

    private sealed class GasFlag
    {
        internal bool gas;
    }

    private static readonly ConditionalWeakTable<StatusField, GasFlag> gasFields = new ConditionalWeakTable<StatusField, GasFlag>();

    private static bool IsMimicGas(StatusField field)
    {
        if (!gasFields.TryGetValue(field, out GasFlag flag))
        {
            flag = new GasFlag { gas = field.GetComponent<TrickLuggage>() != null };
            gasFields.Add(field, flag);
        }
        return flag.gas;
    }

    /// <summary>Mimic gas: 5 drowsiness, 2.5 poison and 2.5 spores every tick, exactly.</summary>
    [HarmonyPatch(typeof(StatusField), nameof(StatusField.TickStatus))]
    private static class MimicGas
    {
        private static bool Prefix(StatusField __instance)
        {
            if (!On || !__instance.tickBased || Character.localCharacter == null || !IsMimicGas(__instance))
            {
                return true;
            }
            __instance.tick += Time.deltaTime;
            if (__instance.tick >= __instance.timeBetweenTicks)
            {
                __instance.tick = 0f;
                CharacterAfflictions afflictions = Character.localCharacter.refs.afflictions;
                afflictions.AddStatus(CharacterAfflictions.STATUSTYPE.Drowsy, A15_StrongerAilments.Raw(CharacterAfflictions.STATUSTYPE.Drowsy, GasDrowsy));
                afflictions.AddStatus(CharacterAfflictions.STATUSTYPE.Poison, A15_StrongerAilments.Raw(CharacterAfflictions.STATUSTYPE.Poison, GasPoisonSpores));
                afflictions.AddStatus(CharacterAfflictions.STATUSTYPE.Spores, A15_StrongerAilments.Raw(CharacterAfflictions.STATUSTYPE.Spores, GasPoisonSpores));
            }
            return false;
        }
    }

    /// <summary>
    /// An ordinary chest in the Citadel (not a statue, a clown chest or one of the game's own mimics).
    /// The Citadel shares the Gloom's biome, so its chests are found by the Citadel's segment.
    /// </summary>
    internal static bool IsCitadelChest(Luggage luggage)
    {
        if (luggage == null || luggage is RespawnChest || luggage.CompareTag("ClownLuggage"))
        {
            return false;
        }
        if (luggage.activateOnOpen != null && luggage.activateOnOpen.GetComponent<TrickLuggage>() != null)
        {
            return false;
        }
        return Map.InCitadelSegment(luggage);
    }

    /// <summary>
    /// One of the 35% of chests that are mimics in this climb: by its network id and the climb's own id, which every
    /// player agrees on (a campfire save keeps the climb's id).
    /// </summary>
    internal static bool IsMimicChest(Luggage luggage)
    {
        if (luggage.photonView == null)
        {
            return false;
        }
        uint hash = 2166136261;
        foreach (char c in (Net.RunKey ?? "") + "/" + luggage.photonView.ViewID)
        {
            hash = (hash ^ c) * 16777619;
        }
        return hash % 1000 < MimicShare * 1000f;
    }

    /// <summary>The game's own mimic (a chest of its own, with the gas inside).</summary>
    internal static bool IsGameMimic(Luggage luggage) => luggage != null && luggage.activateOnOpen != null && luggage.activateOnOpen.GetComponent<TrickLuggage>() != null;

    private const string PlainChest = "LuggageSmall";
    private const string BodyName = "luggage";
    private const string LidName = "Lid";
    private const string MimicLidMesh = "Mesh";

    private static Mesh plainBody;
    private static Material[] plainBodyMaterials;
    private static Mesh plainLid;
    private static Material[] plainLidMaterials;

    /// <summary>The ordinary small chest's body and lid (the game's mimic chest is that chest with a face).</summary>
    private static bool FindPlainChest()
    {
        if (plainBody != null && plainLid != null)
        {
            return true;
        }
        // (The map's own first; only if it has none, whatever else is loaded.)
        foreach (Luggage chest in WholeMap.All<Luggage>().Concat(Loaded<Luggage>()))
        {
            if (chest == null || chest.name != PlainChest || IsGameMimic(chest))
            {
                continue;
            }
            Transform body = chest.transform.Find(BodyName);
            Transform lid = body != null ? body.Find(LidName) : null;
            MeshFilter bodyMesh = body != null ? body.GetComponent<MeshFilter>() : null;
            MeshFilter lidMesh = lid != null ? lid.GetComponent<MeshFilter>() : null;
            if (bodyMesh == null || lidMesh == null || bodyMesh.sharedMesh == null || lidMesh.sharedMesh == null)
            {
                continue;
            }
            plainBody = bodyMesh.sharedMesh;
            plainBodyMaterials = body.GetComponent<MeshRenderer>().sharedMaterials;
            plainLid = lidMesh.sharedMesh;
            plainLidMaterials = lid.GetComponent<MeshRenderer>().sharedMaterials;
            return true;
        }
        return false;
    }

    private static readonly System.Collections.Generic.HashSet<Luggage> disguised = new System.Collections.Generic.HashSet<Luggage>();
    private static float nextDisguise;

    internal static void Reset()
    {
        disguised.Clear();
        nextDisguise = 0f;
        // The arrow traps are kept: the level's traps wake before a climb starts; gone ones drop out in the tick.
    }

    /// <summary>How far an arrow trap's warning line reaches out of its opening (where the line leaves the trap's housing).</summary>
    internal const float WarningLineReach = 5f;

    /// <summary>Every 20 s the warning lines reach all the way, for 3 s.</summary>
    internal const float FullLineEvery = 20f;
    internal const float FullLineSeconds = 3f;

    /// <summary>Seconds into the warning lines' cycle, by the room's clock (the same for every player).</summary>
    internal static float LinePhase => (float)((Photon.Pun.PhotonNetwork.InRoom ? Photon.Pun.PhotonNetwork.Time : Time.timeAsDouble) % FullLineEvery);

    /// <summary>The warning lines reach all the way now (the first 3 s of each 20).</summary>
    internal static bool FullLineNow => LinePhase < FullLineSeconds;

    /// <summary>The lines were drawn whole at the last look (the rule off or the full stretch).</summary>
    private static bool linesWhole;

    /// <summary>An arrow trap of the level, and whether its warning line is cut short now.</summary>
    private sealed class KnownTrap
    {
        internal ArrowShooter trap;
        internal bool cut;
    }

    private static readonly List<KnownTrap> arrowTraps = new List<KnownTrap>();

    /// <summary>Each trap's line is looked at this often: whose turn it was last, and how many looks are due by now.</summary>
    private const float LooksASecond = 4f;
    private static int turn;
    private static float due;

    /// <summary>As the full stretch begins or ends, all the lines follow within this many frames: how many still have to.</summary>
    private const int ChangeFrames = 8;
    private static int toChange;

    /// <summary>
    /// The game draws the warning line from the opening to where the arrow would land (when the trap wakes, and again
    /// after it reloads); the line is cut short every couple of seconds (<see cref="Tick"/>), so a line the game draws
    /// again is cut too. Its drawing is inlined into the game's own methods, so it cannot be followed there.
    /// </summary>
    [HarmonyPatch(typeof(ArrowShooter), nameof(ArrowShooter.OnEnable))]
    private static class KnownArrowTraps
    {
        private static void Postfix(ArrowShooter __instance)
        {
            if (!arrowTraps.Exists(known => ReferenceEquals(known.trap, __instance)))
            {
                arrowTraps.Add(new KnownTrap { trap = __instance });
            }
        }
    }

    /// <summary>
    /// The line ends 5 m past the trap's mouth (it starts inside the housing, behind the muzzle: cut a fixed length from
    /// there, less of it showed), never past the game's end.
    /// </summary>
    private static bool Shorten(ArrowShooter trap)
    {
        LineRenderer line = trap.lineRenderer;
        if (line == null || line.positionCount < 2)
        {
            return false;
        }
        Vector3 end = line.useWorldSpace ? line.GetPosition(1) : line.transform.TransformPoint(line.GetPosition(1));
        float reach = GameFixes.Bore(trap).mouth + WarningLineReach;
        if (Vector3.Dot(end - trap.pos, trap.forward) > reach + 0.001f)
        {
            end = trap.pos + trap.forward * reach;
            line.SetPosition(1, line.useWorldSpace ? end : line.transform.InverseTransformPoint(end));
        }
        return true;
    }

    /// <summary>
    /// The warning lines: cut short while the rule is on, but drawn whole (the game's way) for the first 3 s of every 20
    /// and when the rule is switched off. They are looked at by turns, each 4 times a second, and all of them within a few
    /// frames as the stretch begins or ends (all in one frame held the game up, most of all in True Final Ascent's enlarged
    /// Citadels); a line the game draws whole again after a reload is cut at the next look.
    /// </summary>
    private static void Lines()
    {
        bool whole = !On || FullLineNow;
        if (whole != linesWhole)
        {
            linesWhole = whole;
            toChange = arrowTraps.Count;
        }
        due = Mathf.Min(due + (toChange > 0 ? 1f + (float)arrowTraps.Count / ChangeFrames : arrowTraps.Count * LooksASecond * Time.deltaTime), arrowTraps.Count);
        for (; due >= 1f && arrowTraps.Count > 0; due--)
        {
            toChange = Mathf.Max(toChange - 1, 0);
            turn = turn + 1 < arrowTraps.Count ? turn + 1 : 0;
            KnownTrap known = arrowTraps[turn];
            if (known.trap == null)
            {
                arrowTraps.RemoveAt(turn);
                turn--;
            }
            else if (whole)
            {
                if (known.cut)
                {
                    known.trap.DrawWarningLine();
                    known.cut = false;
                }
            }
            else if (known.trap.isActiveAndEnabled)
            {
                // (Most of the level's traps sleep in parts nobody is in.)
                known.cut = Shorten(known.trap);
            }
        }
    }

    /// <summary>The game's mimic chests look like the ordinary small chest (each player's game dresses its own, once the level is there).</summary>
    internal static void Tick()
    {
        if (!Map.Ready)
        {
            return;
        }
        Lines();
        if (Time.time < nextDisguise)
        {
            return;
        }
        nextDisguise = Time.time + 2f;
        if (!On)
        {
            return;
        }
        foreach (Luggage luggage in Luggage.ALL_LUGGAGE)
        {
            if (luggage != null && !disguised.Contains(luggage) && IsGameMimic(luggage) && Disguise(luggage))
            {
                disguised.Add(luggage);
            }
        }
    }

    internal static bool Disguise(Luggage mimic)
    {
        Transform body = mimic.transform.Find(BodyName);
        Transform lid = body != null ? body.Find(LidName + "/" + MimicLidMesh) : null;
        MeshFilter bodyMesh = body != null ? body.GetComponent<MeshFilter>() : null;
        MeshFilter lidMesh = lid != null ? lid.GetComponent<MeshFilter>() : null;
        if (bodyMesh == null || lidMesh == null || !FindPlainChest())
        {
            Plugin.Log.LogWarning("Ascent 17: a mimic chest could not be made to look ordinary (its parts or the ordinary chest were not found).");
            return false;
        }
        bodyMesh.sharedMesh = plainBody;
        body.GetComponent<MeshRenderer>().sharedMaterials = plainBodyMaterials;
        lidMesh.sharedMesh = plainLid;
        lid.GetComponent<MeshRenderer>().sharedMaterials = plainLidMaterials;
        // The ordinary chest's lid mesh sits on the lid itself.
        lid.localPosition = Vector3.zero;
        lid.localRotation = Quaternion.identity;
        lid.localScale = Vector3.one;
        return true;
    }

    private static GameObject gasTemplate;

    /// <summary>Everything of a kind that is loaded, prefabs too (looked for only once it is asked for the first of them).</summary>
    private static IEnumerable<T> Loaded<T>() where T : Component
    {
        foreach (T one in Resources.FindObjectsOfTypeAll<T>())
        {
            yield return one;
        }
    }

    /// <summary>What the mimics need, ahead of the first one (see <see cref="WarmUp"/>): the ordinary chest's look and the gas.</summary>
    internal static void Prepare()
    {
        FindPlainChest();
        GasTemplate();
    }

    private static GameObject GasTemplate()
    {
        if (gasTemplate != null)
        {
            return gasTemplate;
        }
        foreach (TrickLuggage trick in WholeMap.All<TrickLuggage>().Concat(Loaded<TrickLuggage>()))
        {
            if (trick != null && trick.statusField != null)
            {
                return gasTemplate = trick.gameObject;
            }
        }
        return null;
    }

    /// <summary>Opening runs on every client, so each one releases the gas for its own scout.</summary>
    [HarmonyPatch(typeof(Luggage), nameof(Luggage.OpenLuggageRPC))]
    private static class CitadelMimics
    {
        private static void Prefix(Luggage __instance, out bool __state)
        {
            __state = __instance.state != Luggage.LuggageState.Open;
        }

        private static void Postfix(Luggage __instance, bool spawnItems, bool __state)
        {
            if (!On || !__state || !spawnItems || !Rules.Hazard(RunSettings.SETTINGTYPE.Hazard_TrapChest) || !IsCitadelChest(__instance) || !IsMimicChest(__instance))
            {
                return;
            }
            GameObject template = GasTemplate();
            if (template == null)
            {
                Plugin.Log.LogWarning("Ascent 17: no mimic gas found to release from a Citadel chest.");
                return;
            }
            GameObject gas = UnityEngine.Object.Instantiate(template, __instance.transform.position + Vector3.up * 0.5f, __instance.transform.rotation);
            gas.SetActive(true);
            UnityEngine.Object.Destroy(gas, GasCleanupSeconds);
            Plugin.Debug("Ascent 17: a Citadel chest was a mimic.");
        }
    }

    [HarmonyPatch(typeof(OrbThatMakesYouSleepy), nameof(OrbThatMakesYouSleepy.LateUpdate))]
    private static class NapberryPulse
    {
        private static void Prefix(OrbThatMakesYouSleepy __instance)
        {
            if (On)
            {
                Overrides.Set(__instance, nameof(OrbThatMakesYouSleepy.animSpeed), NapberryPace);
            }
        }
    }
}
