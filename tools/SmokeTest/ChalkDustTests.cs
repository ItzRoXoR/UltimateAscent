using System.Collections;
using System.Collections.Generic;
using System.Linq;
using Photon.Pun;
using UltimateAscent.Features;
using UnityEngine;

namespace UltimateAscent.SmokeTest;

/// <summary>
/// The Climbing Chalk's dust (a copy of the Sunscreen's spray cloud without its sound, its sun protection and its
/// timer) made for the first time while a Stone shatters on the ground, inside the physics' collision callback where
/// Unity does not destroy anything at once: it must still have none of the three, and a chalk puff made from it must
/// neither sound like the Sunscreen nor put sunscreen on the scout.
/// </summary>
internal sealed partial class Runner
{
    private static string SprayParts(GameObject dust)
    {
        if (dust == null)
        {
            return "none";
        }
        string Part(Behaviour b) => $"{b.GetType().Name} on '{b.gameObject.name}' (enabled {b.enabled}, active {b.gameObject.activeSelf})";
        List<string> parts = dust.GetComponentsInChildren<SFX_PlayOneShot>(true).Cast<Behaviour>()
            .Concat(dust.GetComponentsInChildren<AOE>(true))
            .Concat(dust.GetComponentsInChildren<TimeEvent>(true))
            .Select(Part).ToList();
        return parts.Count == 0 ? "no sound, sun protection or timer" : string.Join("; ", parts);
    }

    /// <summary>Whether any of the spray's sound, sun protection or timer could still run in a copy of this.</summary>
    private static bool SprayLive(GameObject dust)
    {
        bool Live(Behaviour b)
        {
            for (Transform t = b.transform; t != null && t != dust.transform.parent; t = t.parent)
            {
                if (!t.gameObject.activeSelf && t != dust.transform)
                {
                    return false;
                }
            }
            return b.enabled;
        }
        return dust.GetComponentsInChildren<SFX_PlayOneShot>(true).Any(Live)
            || dust.GetComponentsInChildren<AOE>(true).Any(Live)
            || dust.GetComponentsInChildren<TimeEvent>(true).Any(Live);
    }

    private IEnumerator ChalkDustChecks()
    {
        Character local = Local;
        Item stone = ItemByName(StoneItem.PrefabName);
        if (stone == null)
        {
            Info("the chalk dust checks are skipped", "no Stone");
            yield break;
        }
        // As at the start of a session: no dust made yet.
        ForgetDust();
        Vector2 look = local.data.lookValues;
        bool hadSunscreen = local.data.wearingSunscreen;
        try
        {
            // The first dust of the session: a Stone thrown hard at the ground shatters (inside the collision).
            yield return SpawnIntoHand(stone);
            if (held == null)
            {
                Fail("a Stone in the hand", "it was not spawned");
                yield break;
            }
            local.data.lookValues = new Vector2(look.x, -55f);
            yield return new WaitForSeconds(0.5f);
            int breaksBefore = StoneItem.Breaks, dustBefore = StoneItem.DustClouds;
            SoundsTimed.Heard.Clear();
            SoundsTimed.Listening = true;
            byte slot = local.refs.items.currentSelectedSlot.Value;
            local.refs.items.photonView.RPC("DropItemRpc", RpcTarget.All, 1f, slot, held.transform.position, Vector3.zero, held.transform.rotation, local.player.GetItemSlot(slot).data, false);
            for (float until = Time.time + 3f; Time.time < until && StoneItem.Breaks == breaksBefore;)
            {
                yield return null;
            }
            GameObject chalkDust = ClimbingChalkItem.dustTemplate;
            Info("the dust made while a Stone shattered", $"breaks {StoneItem.Breaks - breaksBefore}, dust clouds {StoneItem.DustClouds - dustBefore}; "
                + $"the chalk's dust: {SprayParts(chalkDust)}; the Stone's: {SprayParts(StoneItem.dustTemplate)}");
            yield return new WaitForSeconds(1.5f);
            List<string> atBreak = SoundsTimed.Heard.Select(h => h.name).Distinct().OrderBy(n => n).ToList();

            // A chalk puff made from it, round the scout, as a use makes it.
            local.data.wearingSunscreen = false;
            SoundsTimed.Heard.Clear();
            float madeAt = Time.time;
            GameObject puff = chalkDust != null ? Instantiate(chalkDust, local.Center, Quaternion.identity) : null;
            yield return new WaitForSeconds(2.5f);
            SoundsTimed.Listening = false;
            List<string> heard = SoundsTimed.Around(madeAt, 2.5f, local.Center, 6f);
            bool sunscreen = local.data.wearingSunscreen;
            Check("the chalk's dust made for the first time while a Stone shatters has none of the Sunscreen's sound, sun protection or timer, and a puff of it neither sounds like the Sunscreen nor puts sunscreen on (9)",
                StoneItem.Breaks > breaksBefore && chalkDust != null && !SprayLive(chalkDust) && StoneItem.dustTemplate != null && !SprayLive(StoneItem.dustTemplate)
                    && puff != null && !sunscreen && heard.Count == 0 && !atBreak.Any(n => n.Contains("Sunspray")),
                $"the Stone shattered {StoneItem.Breaks > breaksBefore}; the chalk's dust: {SprayParts(chalkDust)}; the Stone's dust: {SprayParts(StoneItem.dustTemplate)}; "
                + $"a puff made: {puff != null} ({(puff != null ? SprayParts(puff) : "")}); sunscreen on the scout after it {sunscreen}; heard near it [{string.Join(", ", heard)}]; "
                + $"heard as the Stone shattered (its own first cloud) [{string.Join(", ", atBreak)}]");
        }
        finally
        {
            SoundsTimed.Listening = false;
            local.data.lookValues = look;
            local.data.wearingSunscreen = hadSunscreen;
        }
    }
}
