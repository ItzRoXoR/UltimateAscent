using System;
using System.Collections.Generic;
using HarmonyLib;
using Photon.Pun;
using UltimateAscent.Core;
using UnityEngine;

namespace UltimateAscent.Features;

/// <summary>
/// Ascent 11 (13DDA): rule zero is stricter.
/// A scout who is far ahead of somebody and has nobody within 35 m gets hunted by the Scoutmaster
/// for 30 s (70 s from ascent 17); a scout coming within 35 m calls him off, and so does the last of the others dying or
/// being knocked out. A hunt starts only once the scout has been alone for 5 s and everybody has been where they are for
/// 10 s: a scout just spawned, revived or warped is for a moment somewhere else on the host's game (a revived one at the
/// game's far-off place for the dead), and the others looked left behind by it. On every ascent the game's own
/// Scoutmaster also gives up on his target when another scout is within 35 m of them (the game: 15 m).
/// In a climb of True Final Ascent's Builder this keeps to what TFA asks of the Scoutmaster: nobody is hunted where the way
/// goes down the mountain (the one ahead is the lower one there), at a rest stop or in the lagoon, and in a block made
/// higher the lead must be as many times bigger.
/// Every death curses all the others, the dead among them too (each death of each scout, a scout turned into a mushroom
/// zombie too, but not a scout whose player left the lobby), and being thrown adds curse. Eating a scout poisons you for 50 and curses you for 25 (the game: 10
/// curse).
/// </summary>
internal static class A11_RuleZero
{
    private const float CheckInterval = 0.25f;
    /// <summary>The hunt starts on a scout alone this long, with everybody this long where they are (no spawn, revive or warp).</summary>
    internal const float AloneSeconds = 5f;
    internal const float SettledSeconds = 10f;
    /// <summary>Farther than this from one look to the next (a quarter of a second) is no walk or fall: put somewhere else.</summary>
    private const float Jump = 40f;
    private const float ForceSeconds = 30f;
    private const float HazardForceSeconds = 70f;

    /// <summary>Cannibalism: 50 poison from ascent 14 (28.6 below it, without that ascent's boost) and 25 curse in all (the game adds 10 curse itself).</summary>
    internal const float CannibalPoison = 0.5f;
    internal const float CannibalCurse = 0.25f;
    internal const float GameCannibalCurse = 0.1f;
    /// <summary>Nobody within this of a scout: alone (the hunt starts on them; anyone coming this near calls it off).</summary>
    internal const float CompanionRadius = 35f;
    private const double CompanionRadiusSq = CompanionRadius * CompanionRadius;
    private const double LeadDistance = 150.0;

    private readonly struct Scout
    {
        internal readonly int Id;
        internal readonly Vector3 Position;
        /// <summary>Not knocked out.</summary>
        internal readonly bool Up;
        /// <summary>Where True Final Ascent keeps the Scoutmaster away.</summary>
        internal readonly bool Safe;

        internal Scout(int id, Vector3 position, bool up, bool safe)
        {
            Id = id;
            Position = position;
            Up = up;
            Safe = safe;
        }

        /// <summary>How far up the mountain this scout is (the mountain rises along +Y and |Z|).</summary>
        internal double Progress => Position.y + Math.Abs(Position.z);
    }

    /// <summary>The living scouts.</summary>
    private static readonly List<Scout> scouts = new List<Scout>(16);
    /// <summary>Where each living scout was at the last look, and since when they have been there (not put there from elsewhere).</summary>
    private static readonly Dictionary<int, (Vector3 at, float since)> places = new Dictionary<int, (Vector3, float)>();
    /// <summary>The scout the hunt would start on, and since when it would.</summary>
    private static int wantedId;
    private static float wantedSince;
    private static Scoutmaster huntingScout;
    private static int huntedId;
    private static float nextCheck;

    /// <summary>This rule has the Scoutmaster hunting someone (host).</summary>
    internal static bool Hunting => huntingScout != null;

    internal static void Reset()
    {
        huntingScout = null;
        huntedId = 0;
        nextCheck = 0f;
        places.Clear();
        wantedId = 0;
    }

    /// <summary>
    /// He gives up at once, on every player's game. (While a hunt is forced the game lets nothing change his target, so
    /// telling him "nobody" alone did nothing until the 30 or 70 s were over: the force is ended first, by the game's own
    /// call with no time left.)
    /// </summary>
    private static void CallOff(Scoutmaster scoutmaster)
    {
        calling = true;
        try
        {
            scoutmaster.view.RPC("RPCA_SetCurrentTarget", RpcTarget.All, -1, NoTime);
            scoutmaster.view.RPC("RPCA_SetCurrentTarget", RpcTarget.All, -1, 0f);
        }
        finally
        {
            calling = false;
        }
    }

    /// <summary>This rule's own call is going out (it runs here at once).</summary>
    private static bool calling;

    /// <summary>
    /// Host: a hunt somebody calls for (the Scoutmaster's Bugle, a Looker) while this rule's is on takes its place, so this
    /// rule's end (company within 35 m) does not end it, and he goes after the one it is for. (The game, his target forced,
    /// would have kept him on this rule's scout for the time of the new call.)
    /// </summary>
    [HarmonyPatch(typeof(Scoutmaster), nameof(Scoutmaster.RPCA_SetCurrentTarget))]
    private static class CalledForElsewhere
    {
        private static void Prefix(Scoutmaster __instance, int targetViewID, float forceForTime, out bool __state)
        {
            __state = false;
            if (calling || forceForTime <= 0f || targetViewID == -1 || huntingScout == null || huntingScout != __instance || __instance.isThrowing || !Rules.IsHost)
            {
                return;
            }
            huntingScout = null;
            if (targetViewID != huntedId)
            {
                __instance.targetForcedUntil = 0f;
                __state = true;
            }
        }

        private static void Postfix(Scoutmaster __instance, int targetViewID, float forceForTime, bool __state)
        {
            if (__state)
            {
                __instance.view.RPC("RPCA_SetCurrentTarget", RpcTarget.Others, -1, NoTime);
                __instance.view.RPC("RPCA_SetCurrentTarget", RpcTarget.Others, targetViewID, forceForTime);
            }
        }
    }

    /// <summary>More than none, as the game asks, and too little to add to its clock: the force ends as it is set.</summary>
    private const float NoTime = 1e-10f;

    /// <summary>Host only; called every frame.</summary>
    internal static void Tick()
    {
        if (!Rules.Enabled(Lvl.RuleZero) || !Rules.IsHost || LoadingScreenHandler.loading || Time.time < nextCheck)
        {
            return;
        }
        nextCheck = Time.time + CheckInterval;
        // True Final Ascent's Blackout, Watch and Crimson Hunt send the Scoutmaster themselves: this rule's hunt steps aside. So
        // it does where the Builder's way goes down the mountain.
        if (Compat.Tfa.ScoutmasterEvent || Compat.Tfa.Descending)
        {
            if (huntingScout != null)
            {
                Character hunted = huntingScout.currentTarget;
                if (hunted != null && hunted.photonView != null && hunted.photonView.ViewID == huntedId && !huntingScout.isThrowing)
                {
                    CallOff(huntingScout);
                }
                huntingScout = null;
            }
            return;
        }
        bool settled = CollectScouts();

        if (huntingScout != null)
        {
            Character target = huntingScout.currentTarget;
            if (target == null || target.photonView == null || target.photonView.ViewID != huntedId)
            {
                // The Scoutmaster picked someone else on his own (or lost the target): not ours any more.
                huntingScout = null;
            }
            else if (!huntingScout.isThrowing && ShouldRelease())
            {
                CallOff(huntingScout);
                huntingScout = null;
                Plugin.Debug($"Rule zero: the Scoutmaster gives up on {target.characterName}.");
            }
            return;
        }

        int id = settled ? PickTarget() : -1;
        if (id != wantedId)
        {
            wantedId = id;
            wantedSince = Time.time;
        }
        if (id <= 0 || Time.time - wantedSince < AloneSeconds)
        {
            return;
        }
        if (Scoutmaster.AllScoutmasters.Count >= 2 || !Scoutmaster.GetPrimaryScoutmaster(out Scoutmaster scoutmaster))
        {
            return;
        }
        if (scoutmaster.currentTarget != null || scoutmaster.isThrowing || scoutmaster.preventSpawning)
        {
            return;
        }
        PhotonView view = PhotonView.Find(id);
        Character character = view != null ? view.GetComponent<Character>() : null;
        if (character == null)
        {
            return;
        }
        scoutmaster.SetCurrentTarget(character, Rules.Enabled(Lvl.Hazards) ? HazardForceSeconds : ForceSeconds);
        // (From here on a forced call is somebody else's: CalledForElsewhere.)
        huntingScout = scoutmaster;
        huntedId = id;
        // The next hunt (this one over) starts only after being alone that long again.
        wantedId = 0;
        Plugin.Debug($"Rule zero: the Scoutmaster now hunts {character.characterName}.");
    }

    /// <summary>The living scouts as they are now; true if all of them have been where they are for <see cref="SettledSeconds"/>.</summary>
    private static bool CollectScouts()
    {
        scouts.Clear();
        bool settled = true;
        foreach (Character character in Character.AllCharacters)
        {
            if (character == null || character.isBot || character.isScoutmaster || character.data == null || character.photonView == null)
            {
                continue;
            }
            int id = character.photonView.ViewID;
            if (character.data.dead)
            {
                places.Remove(id);
                continue;
            }
            Vector3 at = character.Center;
            float since = places.TryGetValue(id, out (Vector3 at, float since) last) && !character.warping && Vector3.Distance(at, last.at) < Jump ? last.since : Time.time;
            places[id] = (at, since);
            settled &= Time.time - since >= SettledSeconds;
            scouts.Add(new Scout(id, at, character.data.fullyConscious, Compat.Tfa.ScoutmasterSafe(character)));
        }
        return settled;
    }

    /// <summary>Another living scout within 35 m, knocked out or not (as the game's own Scoutmaster counts them).</summary>
    private static bool HasCompanion(Scout target)
    {
        foreach (Scout other in scouts)
        {
            if (other.Id != target.Id && (other.Position - target.Position).sqrMagnitude < CompanionRadiusSq)
            {
                return true;
            }
        }
        return false;
    }

    private static int PickTarget()
    {
        int best = -1;
        double bestProgress = double.NegativeInfinity;
        double lead = LeadDistance * Compat.Tfa.ScoutmasterLead;
        foreach (Scout target in scouts)
        {
            if (!target.Up || target.Safe || HasCompanion(target))
            {
                continue;
            }
            foreach (Scout other in scouts)
            {
                if (other.Up && other.Id != target.Id && target.Progress > other.Progress + lead &&
                    (target.Progress > bestProgress || (target.Progress == bestProgress && target.Id < best)))
                {
                    bestProgress = target.Progress;
                    best = target.Id;
                }
            }
        }
        return best;
    }

    /// <summary>Nobody else is up (as the game's own Scoutmaster asks for two), the hunted scout is not, or they have company or got somewhere safe.</summary>
    private static bool ShouldRelease()
    {
        int up = 0;
        bool hunted = false;
        foreach (Scout scout in scouts)
        {
            up += scout.Up ? 1 : 0;
            hunted |= scout.Id == huntedId && scout.Up && !scout.Safe && !HasCompanion(scout);
        }
        return up < 2 || !hunted;
    }

    /// <summary>The game's Scoutmaster gives up on a target with another scout this near (on every ascent; the game: 15 m).</summary>
    internal static float GiveUpDistance() => CompanionRadius;

    private const float GameGiveUpDistance = 15f;

    [HarmonyPatch(typeof(Scoutmaster), nameof(Scoutmaster.VerifyTarget))]
    private static class GivesUpNearOthers
    {
        private static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
        {
            List<CodeInstruction> code = new List<CodeInstruction>(instructions);
            List<int> at = new List<int>();
            for (int i = 0; i < code.Count; i++)
            {
                if (code[i].opcode == System.Reflection.Emit.OpCodes.Ldc_R4 && code[i].operand is float value && value == GameGiveUpDistance)
                {
                    at.Add(i);
                }
            }
            if (at.Count != 1)
            {
                Plugin.Log.LogWarning($"Scoutmaster: the game's 15 m give-up distance was found {at.Count} times; it stays the game's.");
                return code;
            }
            code[at[0]] = new CodeInstruction(System.Reflection.Emit.OpCodes.Call, AccessTools.Method(typeof(A11_RuleZero), nameof(GiveUpDistance))).MoveLabelsFrom(code[at[0]]);
            return code;
        }
    }

    /// <summary>A death curses the others only if the dead scout's player is still in the lobby this long after it.</summary>
    private const float LeaveGrace = 1.5f;

    /// <summary>The longest a curse waits for a scout whose body is being moved (a warp takes about a second).</summary>
    private const float MoveSeconds = 5f;

    /// <summary>The curse of a death, by the players in the lobby (whole steps of the bar, 2.5 each).</summary>
    internal static float DeathCurse(int players) => players <= 2 ? 0.075f : players <= 4 ? 0.05f : 0.025f;

    /// <summary>The others are cursed whenever a scout dies (every death: a revive makes the scout alive again).</summary>
    [HarmonyPatch(typeof(Character), nameof(Character.RPCA_Die))]
    private static class CurseOnDeath
    {
        private static void Prefix(Character __instance, out bool __state)
        {
            __state = __instance.data != null && __instance.data.dead;
        }

        private static void Postfix(Character __instance, bool __state)
        {
            if (!__state)
            {
                Died(__instance);
            }
        }
    }

    /// <summary>A scout who dies infected and turns into a mushroom zombie is dead too (the game marks it without RPCA_Die).</summary>
    [HarmonyPatch(typeof(Character), nameof(Character.FinishZombifying))]
    private static class CurseOnZombified
    {
        private static void Prefix(Character __instance, out bool __state)
        {
            __state = __instance.data != null && __instance.data.dead;
        }

        private static void Postfix(Character __instance, bool __state)
        {
            if (!__state)
            {
                Died(__instance);
            }
        }
    }

    /// <summary>
    /// A scout died: the local scout, alive or dead, is cursed (bigger lobbies get less), 1.5 s later, if the dead scout's
    /// player is still in the lobby then: a player leaving it takes their scout with them, and that is no death.
    /// </summary>
    private static void Died(Character dead)
    {
        // A scout who has only just appeared and dies is the game's dead-on-arrival for a joiner, not a death.
        if (!Rules.Enabled(Lvl.RuleZero) || dead.isBot || dead.isScoutmaster || LateJoiners.JustArrived(dead))
        {
            return;
        }
        Character local = Character.localCharacter;
        if (local == null || local == dead || !PlayerStays(dead))
        {
            return;
        }
        int players = 0;
        foreach (Character character in Character.AllCharacters)
        {
            if (character != null && !character.isBot && !character.isScoutmaster)
            {
                players++;
            }
        }
        local.StartCoroutine(CurseIfStillHere(local, dead, DeathCurse(players)));
    }

    private static System.Collections.IEnumerator CurseIfStillHere(Character local, Character dead, float curse)
    {
        yield return new WaitForSeconds(LeaveGrace);
        if (dead == null || !PlayerStays(dead))
        {
            yield break;
        }
        // The game takes no statuses while it moves a body, and it moves everyone who dies: of two who die one right after
        // the other, the second would miss the first one's curse.
        for (float until = Time.time + MoveSeconds; local != null && local.statusesLocked && Time.time < until;)
        {
            yield return null;
        }
        if (local != null)
        {
            local.refs.afflictions.AddStatus(CharacterAfflictions.STATUSTYPE.Curse, curse);
        }
    }

    /// <summary>The scout's player is in the lobby (not gone, not away waiting to come back).</summary>
    private static bool PlayerStays(Character scout)
    {
        if (!PhotonNetwork.InRoom || scout.photonView == null)
        {
            return true;
        }
        Photon.Realtime.Player owner = PhotonNetwork.CurrentRoom.GetPlayer(scout.photonView.OwnerActorNr);
        return owner != null && !owner.IsInactive;
    }

    [HarmonyPatch(typeof(CharacterInteractible), nameof(CharacterInteractible.GetEaten))]
    private static class Cannibalism
    {
        private static void Postfix(Character eater)
        {
            if (Rules.Enabled(Lvl.RuleZero) && eater != null && eater.IsLocal)
            {
                CharacterAfflictions.STATUSTYPE poison = CharacterAfflictions.STATUSTYPE.Poison;
                ExactStatus.Add(eater.refs.afflictions, poison, A15_StrongerAilments.FromAscent15(poison, CannibalPoison), "cannibalism");
                eater.refs.afflictions.AddStatus(CharacterAfflictions.STATUSTYPE.Curse, CannibalCurse - GameCannibalCurse);
            }
        }
    }

    /// <summary>Being thrown by the Scoutmaster adds 4 curse (not when True Final Ascent's Blackout, Watch or Crimson Hunt sent him).</summary>
    [HarmonyPatch(typeof(Scoutmaster), nameof(Scoutmaster.IThrow))]
    private static class CurseOnThrow
    {
        private static void Prefix(Scoutmaster __instance)
        {
            if (Rules.Enabled(Lvl.RuleZero) && Rules.Owns(__instance.currentTarget) && !Compat.Tfa.ScoutmasterEvent)
            {
                __instance.currentTarget.refs.afflictions.AddStatus(CharacterAfflictions.STATUSTYPE.Curse, 0.04f);
            }
        }
    }
}
