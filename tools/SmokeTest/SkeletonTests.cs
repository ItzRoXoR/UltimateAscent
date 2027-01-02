using System;
using System.Collections;
using System.Linq;
using Photon.Pun;
using UltimateAscent.Features.Fixes;
using UnityEngine;
using Zorro.Core;
using Status = CharacterAfflictions.STATUSTYPE;

namespace UltimateAscent.SmokeTest;

/// <summary>A skeleton is knocked out when their stamina runs out, unless health damage ran it out (see <see cref="SkeletonFixes"/>).</summary>
internal sealed partial class Runner
{
    /// <summary>
    /// As a skeleton (the game's own message turns the scout into one): (1) the user's case, a nearly empty bar and an
    /// item picked up: knocked out, not killed, the death timer at twice a scout's pace (the game's own pace for that
    /// moment, from its own rules), and once the item has dropped they come to, still a skeleton; (2) an injury on the
    /// bar first, then the weight of an item empties it: knocked out too; (3) an injury empties the bar: dead at once,
    /// as in the game.
    /// </summary>
    private IEnumerator SkeletonKnockOutCheck()
    {
        Character local = Local;
        CharacterAfflictions afflictions = Afflictions;
        Vector3 home = local.Center + Vector3.up * 0.5f;
        string[] names = { "Lantern", "FirstAidKit", "PortableStovetopItem" };
        Item heavy = names.Select(ItemByName).FirstOrDefault(i => i != null && i.CarryWeight >= 1 && i.CarryWeight <= 4);
        if (heavy == null)
        {
            Fail("skeletons knocked out", "no item of 1 to 4 weight to pick up");
            yield break;
        }
        int knockedBefore = SkeletonFixes.KnockedOut;
        int killedBefore = SkeletonFixes.KilledByInjury;
        Action undo = CalmForMeasuring();
        Protect(false);

        IEnumerator Wait(float seconds, Func<bool> until)
        {
            for (float end = Time.time + seconds; Time.time < end && !until();)
            {
                yield return null;
            }
        }

        void EmptyPockets()
        {
            local.refs.items.EquipSlot(Optionable<byte>.None);
            for (byte slot = 0; slot < local.player.itemSlots.Length; slot++)
            {
                if (!local.player.GetItemSlot(slot).IsEmpty())
                {
                    local.player.EmptySlot(Optionable<byte>.Some(slot), true);
                }
            }
            if (!local.player.GetItemSlot(250).IsEmpty())
            {
                local.player.EmptySlot(Optionable<byte>.Some((byte)250), true);
            }
            afflictions.UpdateWeight();
        }

        IEnumerator BecomeSkeleton()
        {
            if (!local.data.isSkeleton)
            {
                local.data.SetSkeleton(true);
            }
            yield return Wait(2f, () => local.data.isSkeleton);
            yield return new WaitForSeconds(0.3f);
        }

        // The bar filled to 97.5% (the curse topping up what is there): the item's weight then empties it.
        void FillToTheBrim(float injury)
        {
            ClearStatuses(afflictions);
            afflictions.SetStatus(Status.Curse, 0f);
            if (injury > 0f)
            {
                afflictions.SetStatus(Status.Injury, injury);
            }
            float curse = 0.975f - afflictions.statusSum;
            afflictions.SetStatus(Status.Curse, Mathf.Max(0f, curse));
        }

        IEnumerator ComeTo(float seconds) => Wait(seconds, () => !local.data.passedOut && !local.data.fullyPassedOut && !local.data.dead);

        try
        {
            // (1) The user's case: an item picked up with the bar nearly empty.
            EmptyPockets();
            yield return new WaitForSeconds(0.5f);
            yield return BecomeSkeleton();
            FillToTheBrim(0f);
            float brim = afflictions.statusSum;
            yield return SpawnIntoHand(heavy);
            float full = afflictions.statusSum;
            float start = Time.time;
            yield return Wait(9f, () => local.data.passedOut || local.data.dead);
            float down = Time.time - start;
            bool knocked = local.data.passedOut && !local.data.dead && local.data.isSkeleton;
            Check("a skeleton whose stamina an item's weight runs out is knocked out after the usual fade, not killed (every ascent)",
                knocked && down > 4f && !SkeletonFixes.EmptiedByInjury(local),
                $"{heavy.name} ({heavy.CarryWeight} weight) picked up with the bar at {brim * 100f:0.#}%: {full * 100f:0.#}%; after {down:0.0} s knocked out {local.data.passedOut}, dead {local.data.dead}, still a skeleton {local.data.isSkeleton}");

            yield return Wait(4f, () => local.data.fullyPassedOut || local.data.dead);
            yield return new WaitForSeconds(0.3f);
            if (local.data.fullyPassedOut && !local.data.dead)
            {
                float timer0 = local.data.deathTimer;
                float t0 = Time.time;
                bool fast = !local.HasMeaningfulTempStatuses() && local.NobodyIsAlive();
                yield return new WaitForSeconds(1f);
                float pace = (local.data.deathTimer - timer0) / (Time.time - t0);
                bool stillFast = !local.HasMeaningfulTempStatuses() && local.NobodyIsAlive();
                float scout = (fast && stillFast ? 1f / 10f : 1f / 60f) * (UltimateAscent.Core.Rules.Enabled(UltimateAscent.Core.Lvl.DeathTimer) ? UltimateAscent.Features.A19_NoReviveStatues.DeathTimerPace : 1f);
                Check("a knocked-out skeleton's death timer runs twice as fast as a scout's (every ascent)",
                    fast == stillFast && Mathf.Abs(pace / scout - SkeletonFixes.DeathTimerPace) < 0.2f,
                    $"{pace * 100f:0.00}% a second; a scout's now {scout * 100f:0.00}% (nobody else up and the bar full without passing statuses: {fast}, then {stillFast}): x{pace / scout:0.00}");
            }
            else
            {
                Fail("a knocked-out skeleton's death timer runs twice as fast as a scout's (every ascent)", $"knocked out {local.data.fullyPassedOut}, dead {local.data.dead}");
            }

            // Knocked out, the item drops: the bar is no longer empty, and they come to.
            yield return ComeTo(8f);
            Check("the knocked-out skeleton comes to once the dropped item's weight is off the bar, still a skeleton",
                !local.data.passedOut && !local.data.dead && local.data.isSkeleton,
                $"knocked out {local.data.passedOut}, dead {local.data.dead}, a skeleton {local.data.isSkeleton}; the bar {afflictions.statusSum * 100f:0.#}%, the death timer {local.data.deathTimer:0.00}");

            // (2) An injury on the bar first, then an item's weight empties it (once the game's fade from the last time
            // has worn off: it takes 5 s, for any scout).
            EmptyPockets();
            ClearStatuses(afflictions);
            afflictions.SetStatus(Status.Curse, 0f);
            yield return Wait(7f, () => local.data.passOutValue < 0.01f);
            yield return BecomeSkeleton();
            FillToTheBrim(0.5f);
            brim = afflictions.statusSum;
            yield return SpawnIntoHand(heavy);
            start = Time.time;
            yield return Wait(9f, () => local.data.passedOut || local.data.dead);
            down = Time.time - start;
            Check("a skeleton with an injury on the bar whose stamina an item's weight then runs out is knocked out too (the last one counts)",
                local.data.passedOut && !local.data.dead && local.data.isSkeleton && down > 4f,
                $"{afflictions.GetCurrentStatus(Status.Injury) * 100f:0.#}% injury, the bar at {brim * 100f:0.#}%, {heavy.name} picked up: after {down:0.0} s knocked out {local.data.passedOut}, dead {local.data.dead}");
            ClearStatuses(afflictions);
            afflictions.SetStatus(Status.Curse, 0f);
            yield return ComeTo(8f);

            // (3) An injury empties the bar: dead at once, as in the game.
            EmptyPockets();
            yield return new WaitForSeconds(0.5f);
            yield return BecomeSkeleton();
            FillToTheBrim(0f);
            afflictions.SetStatus(Status.Curse, 0.9f);
            brim = afflictions.statusSum;
            start = Time.time;
            afflictions.AddStatus(Status.Injury, 0.025f);
            yield return Wait(3f, () => local.data.dead);
            float died = Time.time - start;
            Check("a skeleton whose stamina an injury runs out dies at once, as in the game",
                local.data.dead && died < 0.5f && !local.data.isSkeleton,
                $"the bar at {brim * 100f:0.#}%, an injury: dead {local.data.dead} after {died:0.00} s, the skeleton gone {!local.data.isSkeleton}");
            Info("skeletons knocked out instead of killed, and killed by health damage", $"{SkeletonFixes.KnockedOut - knockedBefore}, {SkeletonFixes.KilledByInjury - killedBefore}");
        }
        finally
        {
            if (local.data.dead || local.data.passedOut)
            {
                local.photonView.RPC("RPCA_ReviveAtPosition", RpcTarget.All, home, false, -1);
            }
            if (local.data.isSkeleton)
            {
                local.data.SetSkeleton(false);
            }
            ClearStatuses(afflictions);
            afflictions.SetStatus(Status.Curse, 0f);
            held = null;
            Protect(true);
            undo();
        }
        yield return Wait(8f, () => local.data.fullyConscious && !local.warping);
    }
}
