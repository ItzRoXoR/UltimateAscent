using System.Collections;
using System.Collections.Generic;
using System.Linq;
using BepInEx.Configuration;
using Photon.Pun;
using UltimateAscent.Core;
using UltimateAscent.Features;
using UnityEngine;
using Zorro.Core;

namespace UltimateAscent.SmokeTest;

/// <summary>When a Mandrake screams (mandrake, 17).</summary>
internal sealed partial class Runner
{
    /// <summary>
    /// A buried Mandrake (what the game hides it as: a Medicinal Root to look at) pulled out as a player does it: silent in the
    /// ground, it screams at once as it comes out, and between its screams it is quiet for no longer than 1 s, also dropped and
    /// picked up all the time. With ascent 17's rules off it takes the game's 2 s.
    /// </summary>
    private IEnumerator MandrakePulledOut()
    {
        if (target < Lvl.Hazards)
        {
            Info("the Mandrake check is skipped", $"testing ascent {target} (its rule comes from 17)");
            yield break;
        }
        const string Buried = "Mandrake_Hidden";
        Character local = Local;
        Item prefab = ItemByName("Mandrake");
        ConfigEntry<bool> hazards = UltimateAscent.Plugin.AscentSwitches[Lvl.Hazards];
        bool hazardsWere = hazards.Value;
        Mandrake pulled = null;
        float inHand = -1f, screamAt = -1f, heardAt = -1f;
        int early = 0;

        // Out of the hands and the pockets again.
        IEnumerator Away()
        {
            local.refs.items.EquipSlot(Optionable<byte>.None);
            yield return new WaitForSeconds(0.3f);
            foreach (byte slot in new byte[] { 0, 1, 2, 250 })
            {
                ItemSlot itemSlot = local.player.GetItemSlot(slot);
                if (itemSlot != null && !itemSlot.IsEmpty() && itemSlot.prefab != null && itemSlot.prefab.itemID == prefab.itemID)
                {
                    local.player.EmptySlot(Optionable<byte>.Some(slot));
                }
            }
            foreach (Item left in Item.ALL_ITEMS.Where(i => i != null && i.GetComponent<Mandrake>() != null && i.photonView != null && i.photonView.IsMine).ToList())
            {
                PhotonNetwork.Destroy(left.gameObject);
            }
            yield return new WaitForSeconds(0.3f);
        }

        // One buried a step away, left there for 2.5 s, then picked up. Times from the moment it is picked up.
        IEnumerator PullOut()
        {
            pulled = null;
            inHand = screamAt = heardAt = -1f;
            early = 0;
            Vector3 at = local.Center + local.data.lookDirection_Flat.normalized + Vector3.down * 0.9f;
            Item buried = PhotonNetwork.InstantiateRoomObject("0_Items/" + Buried, at, Quaternion.identity).GetComponent<Item>();
            buried.SetKinematicNetworked(true);
            for (float until = Time.time + 2.5f; Time.time < until;)
            {
                yield return null;
                early += FindObjectsByType<Mandrake>(FindObjectsSortMode.None).Count(m => m.screaming);
            }
            local.refs.items.lastEquippedSlotTime = 0f;
            float from = Time.time;
            buried.Interact(local);
            for (float until = from + 6f; Time.time < until && (screamAt < 0f || heardAt < 0f);)
            {
                if (pulled == null && local.data.currentItem != null && (pulled = local.data.currentItem.GetComponent<Mandrake>()) != null)
                {
                    inHand = Time.time - from;
                }
                if (screamAt < 0f && pulled != null && pulled.screaming)
                {
                    screamAt = Time.time - from;
                }
                if (heardAt < 0f && screamAt >= 0f && FindObjectsByType<MandrakeScreamFX>(FindObjectsSortMode.None).Any(fx => fx.mandrake == pulled && fx.screaming))
                {
                    heardAt = Time.time - from;
                }
                yield return null;
            }
        }

        if (prefab == null)
        {
            Fail("the game's Mandrake");
            yield break;
        }
        RemoveTicks(local);
        Shield(true);
        try
        {
            // Three free pockets and free hands.
            local.refs.items.EquipSlot(Optionable<byte>.None);
            yield return new WaitForSeconds(0.3f);
            foreach (byte slot in new byte[] { 0, 1, 2, 250 })
            {
                local.player.EmptySlot(Optionable<byte>.Some(slot));
            }

            yield return PullOut();
            Check("pulled out of the ground, a Mandrake screams at once (17)",
                pulled != null && early == 0 && screamAt >= 0f && screamAt - inHand < 0.1f && heardAt >= 0f && heardAt - screamAt < 0.25f,
                pulled == null ? "no Mandrake in the hand" : $"in the hand {inHand:0.00} s after it is pulled, screaming at {screamAt:0.00} s, heard at {heardAt:0.00} s; screams while it was buried (2.5 s) {early}");
            if (pulled == null || screamAt < 0f)
            {
                yield break;
            }
            Screenshot("mandrake-pulled-out");

            // Six pauses, one after the other (the game's own would each be longer than 1 s four times out of five).
            List<float> pauses = new List<float>(), screams = new List<float>();
            bool was = pulled.screaming;
            float since = -1f;
            for (float until = Time.time + 40f; Time.time < until && pauses.Count < 6 && pulled != null;)
            {
                yield return null;
                if (pulled == null || pulled.screaming == was)
                {
                    continue;
                }
                if (since >= 0f)
                {
                    (was ? screams : pauses).Add(Time.time - since);
                }
                was = pulled.screaming;
                since = Time.time;
            }
            Check("between its screams it is quiet for no longer than 1 s (17)",
                pauses.Count == 6 && pauses.All(p => p > 0.7f && p <= 1f) && screams.All(s => Mathf.Abs(s - 3f) < 0.1f),
                $"pauses {string.Join(", ", pauses.Select(p => p.ToString("0.00")))} s; screams {string.Join(", ", screams.Select(s => s.ToString("0.00")))} s");

            // Passed around: dropped (it goes in no pocket) and picked up again every 0.35 s, each time a new copy of it.
            float quietFrom = -1f, longest = 0f;
            int handed = 0, begun = 0;
            bool loud = true;
            float next = Time.time;
            for (float until = Time.time + 13f; Time.time < until;)
            {
                yield return null;
                bool now = FindObjectsByType<Mandrake>(FindObjectsSortMode.None).Any(m => m.screaming);
                if (!now)
                {
                    quietFrom = loud ? Time.time : quietFrom;
                    longest = Mathf.Max(longest, Time.time - quietFrom);
                }
                begun += now && !loud ? 1 : 0;
                loud = now;
                if (Time.time < next)
                {
                    continue;
                }
                next = Time.time + 0.35f;
                local.refs.items.lastEquippedSlotTime = 0f;
                if (local.data.currentItem != null)
                {
                    local.refs.items.EquipSlot(Optionable<byte>.None);
                    handed++;
                }
                else if (Item.ALL_ITEMS.FirstOrDefault(i => i != null && i.itemState == ItemState.Ground && i.gameObject.activeSelf && i.GetComponent<Mandrake>() != null) is Item lying)
                {
                    lying.Interact(local);
                    handed++;
                }
            }
            Check("dropped and picked up again all the time, it is not quiet for longer either (17)", handed > 25 && begun >= 2 && longest > 0f && longest <= 1f,
                $"passed on {handed} times in 13 s: {begun} new screams, quiet for {longest:0.00} s at most");
            yield return Away();

            // Ascent 17's rules off, as on the ascents below: the game's own times.
            hazards.Value = false;
            HostOptions.Invalidate();
            yield return null;
            yield return PullOut();
            Check("below ascent 17 a Mandrake keeps the game's times: its first scream 2 s after it is pulled out",
                pulled != null && early == 0 && Mathf.Abs(screamAt - inHand - 2f) < 0.1f && Mathf.Approximately(pulled.screamWaitMax, 2f),
                pulled == null ? "no Mandrake in the hand" : $"in the hand {inHand:0.00} s after it is pulled, screaming at {screamAt:0.00} s; its pauses {pulled.screamWaitMin:0.##}-{pulled.screamWaitMax:0.##} s");
        }
        finally
        {
            hazards.Value = hazardsWere;
            HostOptions.Invalidate();
        }
        yield return Away();
        Shield(false);
        ClearStatuses(Afflictions);
        Protect(true);
    }
}
