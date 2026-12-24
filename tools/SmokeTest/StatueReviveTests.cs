using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using Photon.Pun;
using UltimateAscent.Core;
using UltimateAscent.Features;
using UnityEngine;
using Zorro.Core;
using Status = CharacterAfflictions.STATUSTYPE;

namespace UltimateAscent.SmokeTest;

/// <summary>Scout statues revive the dead only; a knocked-out scout does not keep them from giving their item.</summary>
internal sealed partial class Runner
{
    /// <summary>While recording, whom a revive is sent to is written down and the revive itself left out.</summary>
    [HarmonyPatch(typeof(Character), nameof(Character.RPCA_ReviveAtPosition))]
    internal static class RevivesSent
    {
        internal static List<Character> Recorded;

        /// <summary>All revives sent so far, the ones left out included.</summary>
        internal static int Count;

        private static bool Prefix(Character __instance)
        {
            Count++;
            Recorded?.Add(__instance);
            return Recorded == null;
        }
    }

    /// <summary>
    /// The Shore's statue, opened as by a teammate's finished hold while the scout lies knocked out with the death timer
    /// running: its item appears, the scout stays down. Then the Tropics' statue: with one scout dead and another knocked
    /// out only the dead one is revived; with the mod's change taken off for a moment the game's own behaviour is seen
    /// again (so these checks would notice it); opened with the scout dead, it revives them.
    /// </summary>
    private IEnumerator StatueReviveCheck()
    {
        if (Rules.Enabled(Lvl.NoReviveStatues))
        {
            Info("the statue checks are skipped", $"no statues at ascent {target}: run it below 19");
            yield break;
        }
        Character local = Local;
        RespawnChest statue = MapHandler.CurrentScoutStatue;
        if (statue == null || statue.IsSpent)
        {
            Fail("the Shore's scout statue is there, unused", statue == null ? "none" : "spent");
            yield break;
        }
        string touch = LocalizedText.GetText("TOUCH");
        string revive = LocalizedText.GetText("REVIVESCOUTS");
        Vector3 beside = statue.transform.position + statue.transform.forward * 2.5f + Vector3.up;
        local.photonView.RPC("WarpPlayerRPC", RpcTarget.All, beside, false);
        yield return new WaitForSeconds(2.5f);
        Protect(false);
        try
        {
            // The game's own "pass out" command: starving, and down.
            Afflictions.AddStatus(Status.Hunger, 1f);
            local.photonView.RPC("RPCA_PassOut", RpcTarget.All);
            yield return Until("the scout knocked out", 5f, () => local.data.fullyPassedOut);
            // Gone limp it may roll first: the statue is used once the body lies still.
            Vector3 fell = local.Center;
            Vector3 at = fell;
            float stillSince = Time.time;
            for (float until = Time.time + 4f; Time.time < until && Time.time - stillSince < 0.5f;)
            {
                yield return null;
                if (Vector3.Distance(local.Center, at) > 0.1f)
                {
                    at = local.Center;
                    stillSince = Time.time;
                }
            }
            Info("knocked out, the scout rolled before it lay still", $"{Vector3.Distance(local.Center, fell):0.0} m, still for {Time.time - stillSince:0.0} s");
            int revives = RevivesSent.Count;
            HashSet<Item> before = new HashSet<Item>(FindObjectsByType<Item>(FindObjectsSortMode.None));
            float timer = local.data.deathTimer;
            string says = statue.GetInteractionText();
            Vector3 lay = local.Center;
            statue.Interact_CastFinished(local);
            List<Item> given = new List<Item>();
            for (float until = Time.time + 3f; Time.time < until && given.Count == 0;)
            {
                yield return null;
                given = FindObjectsByType<Item>(FindObjectsSortMode.None).Where(i => !before.Contains(i) && Vector3.Distance(i.transform.position, statue.transform.position) < 6f).ToList();
            }
            yield return new WaitForSeconds(1f);
            Check("a statue used while a scout is knocked out gives its item", statue.IsSpent && given.Count > 0, $"open {statue.IsSpent}, given: {string.Join(", ", given.Select(i => i.GetItemName()))}");
            Check("the knocked-out scout stays down where they lay, the death timer running on",
                local.data.fullyPassedOut && !local.data.dead && local.data.deathTimer > timer && RevivesSent.Count == revives && Vector3.Distance(local.Center, lay) < 1f,
                $"revives sent {RevivesSent.Count - revives}, down {local.data.fullyPassedOut}, dead {local.data.dead}, death timer {timer:0.00} -> {local.data.deathTimer:0.00}, moved {Vector3.Distance(local.Center, lay):0.0} m");
            Check("looked at meanwhile, the statue offers its item, not a revive", says == touch && touch != revive, $"'{says}' (the revive's: '{revive}')");
            Screenshot("statue-item-knocked-out");
            yield return null;
            local.photonView.RPC("RPCA_ReviveAtPosition", RpcTarget.All, beside, false, -1);
            yield return Until("the scout back on its feet", 8f, () => local.data.fullyConscious && !local.warping);
        }
        finally
        {
            Afflictions.SetStatus(Status.Hunger, 0f);
            Protect(true);
        }

        MapHandler.JumpToSegment(Segment.Tropics);
        yield return Until("the Tropics' scout statue", 20f, () => !local.warping && Map.CurrentSegment == Segment.Tropics && MapHandler.CurrentScoutStatue != null);
        yield return new WaitForSeconds(3f);
        statue = MapHandler.CurrentScoutStatue;
        Scoutmaster scoutmaster = FindAnyObjectByType<Scoutmaster>(FindObjectsInactive.Include);
        Character other = scoutmaster != null ? scoutmaster.GetComponent<Character>() : null;
        if (statue == null || statue.IsSpent || other == null)
        {
            Fail("the Tropics' scout statue, and a second figure to stand in for another scout", $"statue {statue != null}, spent {statue != null && statue.IsSpent}, figure {other != null}");
            yield break;
        }
        string Names(List<Character> who) => who.Count == 0 ? "nobody" : string.Join(", ", who.Select(c => c == local ? "the scout" : c == other ? "the second scout" : c.name));
        List<Character> revived = WhoTheStatueRevives(statue, other, localDead: true);
        Check("with one scout dead and another knocked out, a statue revives only the dead one", revived.Count == 1 && revived[0] == local, $"revived: {Names(revived)}");

        Harmony mod = new Harmony(Plugin.Guid);
        foreach (MethodBase method in StatueRevives.OnlyTheDead.TargetMethods())
        {
            mod.Unpatch(method, HarmonyPatchType.Transpiler, Plugin.Guid);
        }
        List<Character> gameDown = WhoTheStatueRevives(statue, null, localDead: false);
        List<Character> gameBoth = WhoTheStatueRevives(statue, other, localDead: true);
        mod.CreateClassProcessor(typeof(StatueRevives.OnlyTheDead)).Patch();
        Check("without the mod's change these checks see the game's behaviour: the knocked-out are revived", gameDown.Count == 1 && gameBoth.Count == 2,
            $"one knocked out: {Names(gameDown)}; one dead, one knocked out: {Names(gameBoth)}");
        List<Character> again = WhoTheStatueRevives(statue, other, localDead: true);
        Check("with it back on, only the dead one again", again.Count == 1 && again[0] == local, $"revived: {Names(again)}");

        Protect(false);
        try
        {
            local.SetDead();
            string offers = statue.GetInteractionText();
            statue.Interact_CastFinished(local);
            yield return Until("the statue's revive", 6f, () => !local.data.dead && local.data.fullyConscious && !local.warping);
            Check("a dead scout is still revived by a statue, and it says so", !local.data.dead && local.data.fullyConscious && offers == revive && Vector3.Distance(local.Center, statue.transform.position) < 12f,
                $"alive {!local.data.dead}, {Vector3.Distance(local.Center, statue.transform.position):0.0} m from the statue; it said '{offers}'");
        }
        finally
        {
            Protect(true);
        }
    }

    /// <summary>
    /// Whom this statue would revive with the scout dead (or only knocked out) and, if given, a second figure among the
    /// scouts knocked out: the statue's own code, within one frame, nobody really revived and everything put back.
    /// </summary>
    private List<Character> WhoTheStatueRevives(RespawnChest statue, Character other, bool localDead)
    {
        Character local = Local;
        MapHandler map = Singleton<MapHandler>.Instance;
        int last = map.LastRevivedSegment;
        bool skeleton = statue.skeleton.activeSelf;
        bool otherWas = other != null && other.data.fullyPassedOut;
        RevivesSent.Recorded = new List<Character>();
        try
        {
            local.data.dead = localDead;
            local.data.fullyPassedOut = true;
            if (other != null)
            {
                Character.AllCharacters.Add(other);
                other.data.fullyPassedOut = true;
            }
            statue.SpawnItems(statue.GetSpawnSpots());
            return RevivesSent.Recorded;
        }
        finally
        {
            RevivesSent.Recorded = null;
            local.data.dead = false;
            local.data.fullyPassedOut = false;
            if (other != null)
            {
                Character.AllCharacters.Remove(other);
                other.data.fullyPassedOut = otherWas;
            }
            statue.skeleton.SetActive(skeleton);
            map.LastRevivedSegment = last;
        }
    }
}
