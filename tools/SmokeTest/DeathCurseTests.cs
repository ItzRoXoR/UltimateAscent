using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using Photon.Pun;
using UltimateAscent.Core;
using UltimateAscent.Features;
using UnityEngine;
using Status = CharacterAfflictions.STATUSTYPE;

namespace UltimateAscent.SmokeTest;

/// <summary>A scout's death curses all the others by the size of the lobby, the dead among them too (deathcurse, 11).</summary>
internal sealed partial class Runner
{
    /// <summary>
    /// Stand-ins for up to five more players die by the game's own call: what each death puts on the scout's bar in lobbies
    /// of 2 to 6, then what a dead scout gets (one death just before its own, one after it), and that it is still there
    /// once the scout is revived.
    /// </summary>
    private IEnumerator DeathCurseCheck()
    {
        Character local = Local;
        if (!Rules.Enabled(Lvl.RuleZero))
        {
            Info("the death curse checks are skipped", $"testing ascent {target} (it comes from 11)");
            yield break;
        }
        Protect(true);
        yield return UntilUp(local);
        Vector3 beside = local.Center;
        HashSet<Skelleton> bones = new HashSet<Skelleton>(FindObjectsByType<Skelleton>(FindObjectsSortMode.None));
        List<StandIn> others = new List<StandIn>();
        Vector3 Place(int i) => beside + Quaternion.Euler(0f, 72f * i, 0f) * Vector3.forward * 4f + Vector3.up * 0.5f;
        float Curse() => Afflictions.GetCurrentStatus(Status.Curse) * 100f;
        void Kill(Character scout) => scout.photonView.RPC("RPCA_Die", RpcTarget.All);
        // The living stand-ins are kept well where they stand.
        IEnumerator Wait(float seconds, Func<bool> until)
        {
            for (float end = Time.time + seconds; Time.time < end && !until();)
            {
                foreach (StandIn other in others.Where(o => !o.Scout.data.dead))
                {
                    Array.Clear(other.Scout.refs.afflictions.currentStatuses, 0, other.Scout.refs.afflictions.currentStatuses.Length);
                    other.Scout.data.passedOut = other.Scout.data.fullyPassedOut = false;
                    other.Scout.data.deathTimer = 0f;
                    other.Stay();
                }
                yield return null;
            }
        }
        // This many scouts in the lobby, all alive and no curse on the bar.
        IEnumerator Lobby(int players)
        {
            yield return Wait(5f, () => others.All(o => !o.Scout.warping));
            for (int i = 0; i < others.Count; i++)
            {
                Character scout = others[i].Scout;
                Character.AllCharacters.Remove(scout);
                if (i < players - 1)
                {
                    Character.AllCharacters.Add(scout);
                }
                scout.data.dead = scout.data.passedOut = scout.data.fullyPassedOut = false;
                scout.data.deathTimer = 0f;
                others[i].Put(Place(i));
            }
            Afflictions.SetStatus(Status.Curse, 0f);
        }
        try
        {
            for (int i = 0; i < 5; i++)
            {
                StandIn other = new StandIn();
                yield return MakeStandIn(other, Place(i));
                others.Add(other);
                if (other.Scout.refs.stats == null)
                {
                    // (A zombie keeps no record of its climb; a scout's death writes one.)
                    other.Scout.refs.stats = other.Scout.gameObject.AddComponent<CharacterStats>();
                    other.Scout.refs.stats.enabled = false;
                    other.Scout.refs.stats.lost = true;
                }
            }
            // A death within 10 s of appearing is an arrival's, not a real one.
            yield return Wait(15f, () => others.All(o => !LateJoiners.JustArrived(o.Scout)));
            Protect(false);
            foreach ((int players, float wanted) in new[] { (2, 7.5f), (3, 5f), (4, 5f), (5, 2.5f), (6, 2.5f) })
            {
                yield return Lobby(players);
                int counted = Character.AllCharacters.Count(c => c != null && !c.isBot && !c.isScoutmaster);
                Kill(others[0].Scout);
                float died = Time.time;
                yield return Wait(5f, () => Curse() > 0f);
                float after = Time.time - died;
                yield return Wait(0.3f, () => false);
                Check($"a death among {players} players: {wanted} curse for a living scout (11)", counted == players && others[0].Scout.data.dead && !local.data.dead && Mathf.Abs(Curse() - wanted) < 0.1f,
                    $"{counted} scouts counted, the other one dead {others[0].Scout.data.dead}; {Curse():0.0} curse {after:0.0} s later");
            }

            // The scout dies itself, a second after one of the other three.
            yield return Lobby(4);
            Kill(others[0].Scout);
            float first = Time.time;
            yield return Wait(0.9f, () => false);
            Kill(local);
            yield return Wait(1.55f - (Time.time - first), () => false);
            bool moved = local.statusesLocked;
            yield return Wait(6f, () => Curse() > 0f);
            yield return Wait(0.3f, () => false);
            float own = Curse();
            Check("a scout who dies right after another one still gets that death's curse, none for its own", local.data.dead && Mathf.Abs(own - 5f) < 0.1f,
                $"dead {local.data.dead}, its body still being moved when the curse was due {moved}; {own:0.0} curse");
            Kill(others[1].Scout);
            yield return Wait(5f, () => Curse() > own);
            yield return Wait(0.3f, () => false);
            float dead = Curse();
            // One already dead dies no second time.
            Kill(others[1].Scout);
            yield return Wait(2.5f, () => false);
            Check("a dead scout gets curse when a living one dies, not for one already dead", local.data.dead && Mathf.Abs(dead - own - 5f) < 0.1f && Mathf.Abs(Curse() - dead) < 0.1f,
                $"dead {local.data.dead}; {own:0.0} -> {dead:0.0} curse, the dead one killed again: {Curse():0.0}");
            float revival = Ascents.revivalCurse * 100f;
            local.photonView.RPC("RPCA_ReviveAtPosition", RpcTarget.All, beside, true, -1);
            yield return Wait(8f, () => local.data.fullyConscious && !local.warping);
            Check("revived, the scout still has the curse it got while dead, and the revive's", !local.data.dead && Mathf.Abs(Curse() - dead - revival) < 0.1f,
                $"alive {!local.data.dead}; {dead:0.0} + the revive's {revival:0.0} -> {Curse():0.0}");
        }
        finally
        {
            if (local.data.dead)
            {
                local.photonView.RPC("RPCA_ReviveAtPosition", RpcTarget.All, beside, false, -1);
            }
            foreach (StandIn other in others)
            {
                other.Remove();
            }
            foreach (Skelleton left in FindObjectsByType<Skelleton>(FindObjectsSortMode.None).Where(b => !bones.Contains(b)))
            {
                Destroy(left.gameObject);
            }
            ClearStatuses(Afflictions);
            Afflictions.SetStatus(Status.Curse, 0f);
            Protect(true);
        }
        yield return UntilUp(local);
    }
}
