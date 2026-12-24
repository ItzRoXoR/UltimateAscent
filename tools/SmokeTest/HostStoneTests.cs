using System.Collections;
using System.Collections.Generic;
using System.Linq;
using BepInEx.Bootstrap;
using Peak.Afflictions;
using Photon.Pun;
using UltimateAscent.Core;
using UltimateAscent.Features;
using UnityEngine;

namespace UltimateAscent.SmokeTest;

/// <summary>
/// The Climbing Chalk's dust on the host's game, when the host throws no Stone (player report: "hasn't thrown any
/// stones, but the bug is still occurring"). The host's game makes every item a scout throws or drops and flies it
/// (CharacterItems.DropItemRpc), so a teammate's Stone shatters in the host's physics too, where Unity does not destroy
/// anything at once. For each thing that can make a session's first dust (a teammate's Stone, a chalk, a rock of the
/// wind, a Stone that only fell off a ledge), a chalk used for real after it is only a chalk: no Sunscreen sound, no
/// sunscreen on the scout.
/// </summary>
internal sealed partial class Runner
{
    /// <summary>How far ahead of its cloud's start the Sunscreen's protection is put on.</summary>
    private const float SprayAhead = 2.28f;

    private static int refusals;

    /// <summary>Unity's own message (in Player.log) when it does not destroy something at once.</summary>
    private static void CountRefusals(string message, string trace, LogType type)
    {
        if (message.Contains("not permitted during physics"))
        {
            refusals++;
        }
    }

    private const string NoSpray = "none that could run";

    /// <summary>The Sunscreen's parts in the chalk's dust, if any could still run.</summary>
    private static string LeftInDust() => ClimbingChalkItem.dustTemplate == null ? "no dust" : SprayLive(ClimbingChalkItem.dustTemplate) ? SprayParts(ClimbingChalkItem.dustTemplate) : NoSpray;

    /// <summary>As at the start of a session: no dust made yet.</summary>
    private static void ForgetDust()
    {
        ClimbingChalkItem.dustTemplate = null;
        ClimbingChalkItem.dustFailed = false;
        StoneItem.dustTemplate = null;
        StoneItem.dustFailed = false;
    }

    private IEnumerator HostStoneCheck()
    {
        Character local = Local;
        Item stone = ItemByName(StoneItem.PrefabName);
        Item chalk = ItemByName(ClimbingChalkItem.PrefabName);
        if (stone == null || chalk == null)
        {
            Info("the host's Stone checks are skipped", $"Stone {stone != null}, chalk {chalk != null}");
            yield break;
        }
        Info("the session", $"host {PhotonNetwork.IsMasterClient}; dust made before this: the chalk's {ClimbingChalkItem.dustTemplate != null}, the Stone's {StoneItem.dustTemplate != null}; "
            + $"mods {string.Join(", ", Chainloader.PluginInfos.Values.Select(p => $"{p.Metadata.Name} {p.Metadata.Version}"))}");
        Info("the chalk, part by part", string.Join(", ", chalk.GetComponents<MonoBehaviour>().Select(c => c.GetType().Name)));
        refusals = 0;
        Application.logMessageReceived += CountRefusals;
        SoundsTimed.Listening = true;
        try
        {
            // The session as it is, nothing reset: the host has thrown nothing and used no chalk yet.
            yield return StoneFlies(stone, thrown: true, "a teammate's Stone");
            yield return ChalkIsOnlyChalk(chalk, "a teammate's Stone shattered first", "hoststone-1-teammate");

            ForgetDust();
            yield return ChalkIsOnlyChalk(chalk, "nothing else (the session's first dust)", "hoststone-2-chalkfirst");
            yield return StoneFlies(stone, thrown: true, "a teammate's Stone");
            yield return ChalkIsOnlyChalk(chalk, "a chalk came first and a teammate's Stone shattered then", "hoststone-3-chalkthenstone");

            ForgetDust();
            int before = refusals;
            Net.SendAll(WindDebris.RockMessage, local.Center + Vector3.up * 0.5f);
            Info("a rock of the wind hits", $"the Sunscreen's parts left in the dust it made: {LeftInDust()}; Unity refused {refusals - before} times");
            yield return ChalkIsOnlyChalk(chalk, "a rock of the wind came first", "hoststone-4-windrock");

            ForgetDust();
            yield return StoneFlies(stone, thrown: false, "a Stone that only fell");
            yield return ChalkIsOnlyChalk(chalk, "a Stone fell off a ledge first (no throw at all)", "hoststone-5-fell");
        }
        finally
        {
            Application.logMessageReceived -= CountRefusals;
            SoundsTimed.Listening = false;
            TakeSunscreenOff();
            ForgetDust();
        }
    }

    /// <summary>The clouds an earlier case left go first (a broken one puts sunscreen on for as long as it is there, 9 s).</summary>
    private static int SweepPuffs()
    {
        List<GameObject> puffs = FindObjectsByType<ParticleSystem>(FindObjectsSortMode.None).Select(c => c.gameObject)
            .Where(g => g.name == "UltimateAscent Chalk Dust(Clone)" || g.name == "UltimateAscent Stone Dust(Clone)").ToList();
        puffs.ForEach(Destroy);
        return puffs.Count;
    }

    private static void TakeSunscreenOff()
    {
        foreach (Affliction effect in Afflictions.afflictionList.Where(a => a is Affliction_Sunscreen || a is Affliction_ClimbingChalk).ToList())
        {
            Afflictions.RemoveAffliction(effect);
        }
        Local.data.wearingSunscreen = false;
    }

    /// <summary>A Stone made and flown by the host's game, as it does for every scout's throw (25 m/s) or drop (26 m down), until it shatters.</summary>
    private IEnumerator StoneFlies(Item stone, bool thrown, string what)
    {
        Character local = Local;
        Vector3 ahead = Vector3.ProjectOnPlane(local.data.lookDirection, Vector3.up).normalized;
        int breaks = StoneItem.Breaks, refused = refusals, tries = 0;
        for (int turn = 0; turn < 8 && StoneItem.Breaks == breaks; turn++)
        {
            Vector3 side = Quaternion.AngleAxis(45f * turn, Vector3.up) * ahead;
            Vector3 from = local.Center + side * 5f + Vector3.up * (thrown ? 3f : 26f);
            if (Physics.Linecast(local.Center + Vector3.up * 1.5f, from, HelperFunctions.terrainMapMask))
            {
                continue;
            }
            tries++;
            GameObject made = PhotonNetwork.InstantiateItemRoom(stone.gameObject.name, from, Quaternion.identity);
            PhotonView view = made.GetComponent<PhotonView>();
            view.RPC("SetKinematicRPC", RpcTarget.AllBuffered, false, from, Quaternion.identity);
            if (thrown)
            {
                made.GetComponent<Rigidbody>().linearVelocity = (side + Vector3.down * 0.8f).normalized * 25f;
            }
            for (float until = Time.time + 4f; Time.time < until && StoneItem.Breaks == breaks;)
            {
                yield return null;
            }
            if (StoneItem.Breaks == breaks && made != null)
            {
                PhotonNetwork.Destroy(made);
            }
        }
        Info($"{what} shatters", $"{StoneItem.Breaks - breaks} ({tries} tries); Unity refused {refusals - refused} times; the Sunscreen's parts left in the chalk's dust: {LeftInDust()}");
        yield return new WaitForSeconds(2f);
    }

    /// <summary>A chalk used for real (held for its whole use): what the scout hears and wears after it.</summary>
    private IEnumerator ChalkIsOnlyChalk(Item chalk, string after, string picture)
    {
        int swept = SweepPuffs();
        TakeSunscreenOff();
        yield return new WaitForSeconds(1f);
        yield return SpawnIntoHand(chalk);
        if (held == null)
        {
            Fail("a chalk in the hand, after " + after, "it was not spawned");
            yield break;
        }
        Item inHand = held;
        SoundsTimed.Heard.Clear();
        Vector3 puff = inHand.transform.position;
        inHand.StartUsePrimary();
        for (float until = Time.time + 4f; Time.time < until && inHand != null && !inHand.finishedCast;)
        {
            puff = inHand.transform.position;
            inHand.ContinueUsePrimary();
            yield return null;
        }
        if (inHand != null)
        {
            inHand.CancelUsePrimary();
        }
        yield return new WaitForSeconds(0.7f);
        Screenshot(picture);
        yield return new WaitForSeconds(0.3f);
        bool atOnce = Afflictions.afflictionList.Any(a => a is Affliction_Sunscreen);
        // On through the spot beside the puff where the Sunscreen's cloud puts its protection on (2.28 m off, 1.5 m round, for as long as the cloud is there).
        Vector3 spot = puff + Vector3.forward * SprayAhead;
        if (Physics.Raycast(spot + Vector3.up * 1.5f, Vector3.down, out RaycastHit floor, 6f, HelperFunctions.terrainMapMask))
        {
            spot = floor.point + Vector3.up * 1.2f;
        }
        Vector3 back = Local.Center;
        Local.photonView.RPC("WarpPlayerRPC", RpcTarget.All, spot, false);
        yield return new WaitForSeconds(1.2f);
        Screenshot(picture + "-beside");
        List<string> spray = SoundsTimed.Heard.Select(h => h.name).Where(n => n.Contains("Sunspray")).Distinct().OrderBy(n => n).ToList();
        Affliction sunscreen = Afflictions.afflictionList.FirstOrDefault(a => a is Affliction_Sunscreen);
        bool chalked = ClimbingChalkItem.Chalked(Local);
        ScreenVFX edge = GUIManager.instance.sunscreenSVFX;
        float glow = edge != null && edge.gameObject.activeInHierarchy ? edge.renderer.material.GetFloat("_Intensity") : 0f;
        string left = LeftInDust();
        Check($"a chalk used after {after} is only a chalk: no Sunscreen sound, no sunscreen on the scout (9)",
            chalked && spray.Count == 0 && sunscreen == null && glow < 0.01f && left == NoSpray,
            $"earlier clouds swept {swept}; the chalk's effect {chalked}; the Sunscreen's sounds [{string.Join(", ", spray)}]; sunscreen on the scout where they used it {atOnce}, after stepping through the spot beside it {(sunscreen != null ? $"for {sunscreen.totalTime:0} s" : "none")}, its glow at the screen's edge {glow:0.00}; "
            + $"the Sunscreen's parts left in the dust: {left}");
        Local.photonView.RPC("WarpPlayerRPC", RpcTarget.All, back, false);
        yield return new WaitForSeconds(0.5f);
    }
}
