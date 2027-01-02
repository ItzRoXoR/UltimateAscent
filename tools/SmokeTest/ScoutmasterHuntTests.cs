using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using Photon.Pun;
using UltimateAscent.Core;
using UltimateAscent.Features;
using UnityEngine;
using Zorro.Core;

namespace UltimateAscent.SmokeTest;

/// <summary>
/// The Scoutmaster's hunt on a scout far ahead and alone, called off for real (smrule, 11), and him getting at a scout up
/// on the map's own small trees and rocks (smtrees, 17).
/// </summary>
internal sealed partial class Runner
{
    /// <summary>
    /// A stand-in for a second player's scout: a mushroom zombie with its mind off, counted among the scouts. It stays
    /// where it is put (nothing moves it).
    /// </summary>
    private sealed class StandIn
    {
        internal Character Scout;
        private Vector3 place;

        /// <summary>Held where it was put: every frame (the game lets a body fall again now and then).</summary>
        internal void Stay()
        {
            if (Scout.refs.ragdoll.partList.Any(p => !p.Rig.isKinematic) || Vector3.Distance(Scout.Center, place) > 0.5f)
            {
                Put(place);
            }
        }

        internal void Put(Vector3 at, Character scout = null)
        {
            Scout = scout ?? Scout;
            place = at;
            foreach (Bodypart part in Scout.refs.ragdoll.partList)
            {
                part.Rig.isKinematic = true;
            }
            // (Parts hang from one another: each to its own place, the outer ones first.)
            Vector3 by = at - Scout.Center;
            (Bodypart part, Vector3 to)[] parts = Scout.refs.ragdoll.partList.Select(p => (p, p.transform.position + by)).OrderBy(p => Depth(p.p.transform)).ToArray();
            foreach ((Bodypart part, Vector3 to) in parts)
            {
                part.transform.position = to;
                part.Rig.position = to;
            }
            Physics.SyncTransforms();
        }

        private static int Depth(Transform each)
        {
            int deep = 0;
            for (; each.parent != null; each = each.parent)
            {
                deep++;
            }
            return deep;
        }

        internal void Remove()
        {
            if (Scout != null)
            {
                Scout.isBot = true;
                Character.AllCharacters.Remove(Scout);
                PhotonNetwork.Destroy(Scout.gameObject);
            }
        }
    }

    private IEnumerator MakeStandIn(StandIn made, Vector3 at)
    {
        GameObject body = PhotonNetwork.Instantiate("MushroomZombie", at, Quaternion.identity, 0);
        MushroomZombie mind = body.GetComponent<MushroomZombie>();
        yield return null;
        yield return null;
        mind.enabled = false;
        // (Nothing of the zombie is left in it: it does not hear of falls and faints, and the game's keeper of zombies does not put it away.
        // Dead, a body held still as these are is thrown farther and farther by the game, until it is nowhere and so "far from everybody".)
        GlobalEvents.OnCharacterFell -= mind.TestCharacterFell;
        GlobalEvents.OnCharacterPassedOut -= mind.TestCharacterPassedOut;
        ZombieManager.Instance.DeRegisterZombie(mind);
        made.Scout = body.GetComponent<Character>();
        foreach (Bodypart part in made.Scout.refs.ragdoll.partList)
        {
            part.Rig.isKinematic = true;
        }
        Character.AllBotCharacters.Remove(made.Scout);
        made.Scout.isBot = false;
        Character.AllCharacters.Add(made.Scout);
        made.Put(at);
    }

    private static readonly System.Reflection.MethodInfo setWarping = AccessTools.PropertySetter(typeof(Character), "warping");
    private static readonly System.Reflection.MethodInfo setLastWarped = AccessTools.PropertySetter(typeof(Character), "timeLastWarped");

    /// <summary>
    /// The rule-zero hunt (11) as it goes on the host: it starts on the scout with the other one 200 m behind; the other
    /// one coming within 35 m, dying, or lying knocked out beside them calls it off; a scout being revived (a moment at the
    /// game's far-off place for the dead, then beside the scout) does not start one.
    /// </summary>
    private IEnumerator ScoutmasterRuleCheck()
    {
        Character local = Local;
        if (!Rules.Enabled(Lvl.RuleZero) || !Scoutmaster.GetPrimaryScoutmaster(out Scoutmaster scoutmaster))
        {
            Info("the Scoutmaster's hunt checks are skipped", $"testing ascent {target} (the hunt comes from 11)");
            yield break;
        }
        Protect(true);
        yield return UntilUp(local);
        StandIn other = new StandIn();
        yield return MakeStandIn(other, local.Center + Vector3.right * 5f);
        Vector3 Behind() => local.Center + Vector3.down * 200f;
        Vector3 Near() => local.Center + new Vector3(20f, 1f, 0f);
        bool Hunted() => scoutmaster.currentTarget == local;
        // The stand-in lives as a scout now (hunger, the cold and all): kept well, but where it is to lie knocked out.
        bool down = false;
        int fell = 0;
        void Well()
        {
            if (other.Scout.data.dead || down)
            {
                return;
            }
            fell += other.Scout.data.fullyConscious ? 0 : 1;
            Array.Clear(other.Scout.refs.afflictions.currentStatuses, 0, other.Scout.refs.afflictions.currentStatuses.Length);
            other.Scout.data.passedOut = other.Scout.data.fullyPassedOut = false;
            other.Scout.data.deathTimer = 0f;
        }
        // He stands by all through it: only whom he is after is looked at.
        IEnumerator Wait(float seconds, Func<bool> until, float[] took)
        {
            float from = Time.time;
            took[0] = -1f;
            while (Time.time - from < seconds)
            {
                scoutmaster.chillForSeconds = 1f;
                Well();
                other.Stay();
                yield return null;
                if (until())
                {
                    took[0] = Time.time - from;
                    yield break;
                }
            }
        }
        float[] t = new float[1];
        void Forget()
        {
            scoutmaster.targetForcedUntil = 0f;
            scoutmaster.SetCurrentTarget(null);
            A11_RuleZero.Reset();
        }
        try
        {
            Forget();
            Info("the stand-in for a second scout", $"counted among the scouts {Character.AllCharacters.Contains(other.Scout)}, conscious {other.Scout.data.fullyConscious}, {Vector3.Distance(other.Scout.Center, local.Center):0.0} m off");
            foreach (string end in new[] { "comes within 35 m", "dies", "lies knocked out beside them" })
            {
                down = false;
                other.Scout.data.dead = other.Scout.data.passedOut = other.Scout.data.fullyPassedOut = false;
                other.Put(Behind());
                yield return Wait(30f, Hunted, t);
                float started = t[0];
                bool forced = scoutmaster.targetForced;
                yield return Wait(3f, () => false, t);
                bool still = Hunted();
                float behind = Vector3.Distance(other.Scout.Center, local.Center);
                if (end == "comes within 35 m")
                {
                    // What it did before 1.7.0: told "nobody" while the hunt was forced, with the other one beside them.
                    A11_RuleZero.nextCheck = Time.time + 3f;
                    other.Put(Near());
                    scoutmaster.SetCurrentTarget(null);
                    yield return Wait(2.5f, () => !Hunted(), t);
                    Info("the old way of calling him off (telling him \"nobody\" during the hunt)", t[0] < 0f ? "does nothing: 2.5 s later he is still after them" : $"worked after {t[0]:0.00} s");
                    other.Put(Behind());
                    A11_RuleZero.nextCheck = 0f;
                    yield return Wait(0.5f, () => false, t);
                    still &= Hunted();
                }
                if (end == "dies")
                {
                    other.Scout.data.dead = other.Scout.data.passedOut = other.Scout.data.fullyPassedOut = true;
                    other.Put(Character.DeathPos());
                }
                else
                {
                    if (end != "comes within 35 m")
                    {
                        down = true;
                        other.Scout.data.passedOut = other.Scout.data.fullyPassedOut = true;
                    }
                    other.Put(Near());
                }
                yield return Wait(15f, () => !Hunted(), t);
                Check($"the Scoutmaster hunts a scout far ahead and alone, and gives up once the other one {end} (11)",
                    started >= 0f && forced && still && t[0] >= 0f && t[0] < 1f,
                    $"the hunt began after {started:0.0} s (forced {forced}), the other one {behind:0} m off, still on 3 s later {still}; that one then {Vector3.Distance(other.Scout.Center, local.Center):0} m off: given up {(t[0] >= 0f ? $"after {t[0]:0.00} s" : "not within 15 s")}");
                Forget();
            }

            down = false;
            // The Scoutmaster's Bugle (the item itself, in the scout's hands): whoever is near, he stays on them. Blown with
            // nobody after them, and blown while the rule's own hunt on them is on.
            Item bugle = ItemWith<Action_CallScoutmaster>();
            foreach (bool hunted in new[] { false, true })
            {
                string when = hunted ? "while he hunts them for being far ahead" : "with the other scout beside them";
                other.Scout.data.dead = other.Scout.data.passedOut = other.Scout.data.fullyPassedOut = false;
                other.Put(hunted ? Behind() : Near());
                if (bugle != null)
                {
                    yield return SpawnIntoHand(bugle);
                }
                if (held == null)
                {
                    Fail("a Scoutmaster's Bugle in the scout's hands", bugle == null ? "no such item" : "it did not get there");
                    break;
                }
                yield return Wait(hunted ? 30f : 3f, Hunted, t);
                bool before = Hunted();
                float had = scoutmaster.targetForcedUntil - Time.time;
                held.GetComponent<Action_CallScoutmaster>().RunAction();
                yield return null;
                float left = scoutmaster.targetForcedUntil - Time.time;
                bool called = Hunted();
                other.Put(Near());
                yield return Wait(12f, () => !Hunted(), t);
                float lost = t[0];
                other.Scout.data.dead = other.Scout.data.passedOut = other.Scout.data.fullyPassedOut = true;
                other.Put(Character.DeathPos());
                yield return Wait(4f, () => !Hunted(), t);
                Check($"the Scoutmaster's Bugle, blown {when}: he stays on them whoever is near",
                    before == hunted && called && left > 100f && lost < 0f && t[0] < 0f,
                    $"after them before {before}{(hunted ? $" ({had:0} s of it left)" : "")}; blown: after them {called}, for {left:0} s; the other one {Vector3.Distance(Near(), local.Center):0} m off for 12 s: {(lost < 0f ? "still after them" : $"gave up after {lost:0.0} s")}; then that one dead for 4 s: {(t[0] < 0f ? "still after them" : "gave up")}");
                Forget();
            }
            local.refs.items.EquipSlot(Optionable<byte>.None);
            yield return new WaitForSeconds(0.3f);
            foreach (ItemSlot slot in local.player.itemSlots.Where(i => !i.IsEmpty()))
            {
                local.player.EmptySlot(Optionable<byte>.Some(slot.itemSlotID), true);
            }

            // Sent by a Looker: whoever is near, he stays on them, for his 70 s. Sent with nobody after them, and in the very
            // first moment of the rule's own hunt on them.
            if (Rules.Enabled(Lvl.Hazards))
            {
                System.Reflection.MethodInfo summon = AccessTools.Method(typeof(A17_Looker), "Summon");
                foreach (bool hunted in new[] { true, false })
                {
                    other.Scout.data.dead = other.Scout.data.passedOut = other.Scout.data.fullyPassedOut = false;
                    other.Put(hunted ? Behind() : Near());
                    yield return Wait(hunted ? 30f : 3f, Hunted, t);
                    bool before = Hunted();
                    summon.Invoke(null, new object[] { local });
                    float sent = Time.time;
                    yield return null;
                    bool called = Hunted();
                    float time70 = scoutmaster.targetForcedUntil - Time.time;
                    other.Put(Near());
                    yield return Wait(12f, () => !Hunted(), t);
                    float lost = t[0];
                    other.Scout.data.dead = other.Scout.data.passedOut = other.Scout.data.fullyPassedOut = true;
                    other.Put(Character.DeathPos());
                    yield return Wait(4f, () => !Hunted(), t);
                    float alone = t[0];
                    other.Scout.data.dead = other.Scout.data.passedOut = other.Scout.data.fullyPassedOut = false;
                    other.Put(Near());
                    // (His whole time once.)
                    float until = -1f;
                    if (!hunted)
                    {
                        yield return Wait(75f, () => !Hunted(), t);
                        until = t[0] < 0f ? -1f : Time.time - sent;
                    }
                    Check($"the Scoutmaster sent by a Looker{(hunted ? " as he starts to hunt them for being far ahead" : "")} stays on them whoever is near (17)",
                        before == hunted && called && time70 > 69f && lost < 0f && alone < 0f && (hunted || (until > 69f && until < 72f)),
                        $"after them before {before}; sent: after them {called}, for {time70:0.0} s; the other one 20 m off for 12 s: {(lost < 0f ? "still after them" : $"gave up after {lost:0.0} s")}; that one dead for 4 s: {(alone < 0f ? "still after them" : "gave up")}"
                        + (hunted ? "" : $"; gave up in the end {(until < 0f ? "not within 90 s" : $"{until:0.0} s after being sent")}"));
                    Forget();
                }
            }

            // Blown by another scout while the rule's hunt is on: he turns to the one who blew it.
            other.Scout.data.dead = other.Scout.data.passedOut = other.Scout.data.fullyPassedOut = false;
            other.Put(Behind());
            yield return Wait(30f, Hunted, t);
            bool ruled = Hunted();
            scoutmaster.SetCurrentTarget(other.Scout, 180f);
            yield return null;
            bool turned = scoutmaster.currentTarget == other.Scout;
            float time = scoutmaster.targetForcedUntil - Time.time;
            other.Put(Near());
            yield return Wait(6f, () => scoutmaster.currentTarget != other.Scout, t);
            Check("another scout's Bugle, blown while he hunts one far ahead, turns him to the one who blew it", ruled && turned && time > 170f && t[0] < 0f,
                $"hunting the one ahead {ruled} (the other one knocked out of its own {fell} time(s), {Vector3.Distance(other.Scout.Center, local.Center):0} m off now); after the one who blew it {turned}, for {time:0} s; 6 s with the two 20 m apart: {(t[0] < 0f ? "still after them" : $"gave up after {t[0]:0.0} s")}");
            Forget();

            // The other scout, dead, is revived beside the scout, as another player's revive looks on the host's game:
            // alive at once, 1.5 s at the place of the dead, then beside them.
            other.Scout.data.dead = other.Scout.data.passedOut = other.Scout.data.fullyPassedOut = true;
            other.Put(Character.DeathPos());
            yield return Wait(8f, () => false, t);
            other.Scout.data.dead = other.Scout.data.passedOut = other.Scout.data.fullyPassedOut = false;
            setWarping.Invoke(other.Scout, new object[] { true });
            setLastWarped.Invoke(other.Scout, new object[] { Time.time });
            A11_RuleZero.nextCheck = 0f;
            Character wrong = null;
            yield return Wait(1.5f, () => (wrong = scoutmaster.currentTarget) != null, t);
            other.Put(Near());
            setWarping.Invoke(other.Scout, new object[] { false });
            float at = t[0];
            if (wrong == null)
            {
                yield return Wait(15f, () => (wrong = scoutmaster.currentTarget) != null, t);
            }
            Check("a scout revived beside another sends the Scoutmaster after nobody (11)", wrong == null,
                wrong == null ? "no hunt in the 16.5 s from the revive on" : $"he went after {(wrong == local ? "the scout beside them" : "the one just revived")}, {(at >= 0f ? at : t[0] + 1.5f):0.0} s after the revive");
            Forget();
        }
        finally
        {
            Forget();
            other.Remove();
            scoutmaster.chillForSeconds = 0f;
            Protect(false);
        }
    }

    private sealed class Perch
    {
        internal Vector3 Top;
        internal Vector3 Beside;
        internal float High;
        internal string Name;
        internal bool Tree;
    }

    private static string PathOf(Transform thing, int levels)
    {
        List<string> names = new List<string>();
        for (Transform each = thing; each != null && names.Count < levels; each = each.parent)
        {
            names.Add(each.name);
        }
        return string.Join(" < ", names);
    }

    /// <summary>Places round here a scout can stand on 1.8 to 7 m over the ground on all sides (a small tree, a stump, a rock), each on a thing of its own.</summary>
    private static List<Perch> Perches(Vector3 around, float reach)
    {
        List<Perch> found = new List<Perch>();
        WaterZone[] water = UnityEngine.Object.FindObjectsByType<WaterZone>(FindObjectsSortMode.None);
        string[] green = { "tree", "palm", "bush", "plant", "pine", "branch", "log", "stump", "trunk", "mushroom", "shroom", "cactus", "spruce", "leaf", "willow", "jungle" };
        // Trees first, each looked over on its own: the highest flat spot of its wood, with open air over it.
        IEnumerable<Collider> trees = Physics.OverlapSphere(around, reach, HelperFunctions.terrainMapMask, QueryTriggerInteraction.Ignore)
            .Where(c => c.GetType().Name != "TerrainCollider" && green.Any(g => PathOf(c.transform, 3).ToLowerInvariant().Contains(g))
                && c.bounds.size.x < 25f && c.bounds.size.z < 25f && c.bounds.size.y > 1.5f)
            .OrderBy(c => Vector3.Distance(c.bounds.center, around)).Take(120);
        foreach (Collider tree in trees)
        {
            Bounds box = tree.bounds;
            float step = Mathf.Max(0.3f, Mathf.Max(box.size.x, box.size.z) / 24f);
            Perch best = null;
            float bestFlat = 0f;
            for (float x = box.min.x; x <= box.max.x; x += step)
            {
                for (float z = box.min.z; z <= box.max.z; z += step)
                {
                    if (!tree.Raycast(new Ray(new Vector3(x, box.max.y + 1f, z), Vector3.down), out RaycastHit top, box.size.y + 2f) || top.normal.y < 0.7f
                        || Physics.CheckSphere(top.point + Vector3.up * 1.2f, 0.45f, HelperFunctions.terrainMapMask, QueryTriggerInteraction.Ignore))
                    {
                        continue;
                    }
                    float lowest = float.MaxValue;
                    Vector3 beside = Vector3.zero;
                    int sides = 0;
                    for (int k = 0; k < 8; k++)
                    {
                        Vector3 side = Quaternion.Euler(0f, k * 45f, 0f) * Vector3.forward;
                        if (Physics.Raycast(top.point + side * 2.5f + Vector3.up * 0.5f, Vector3.down, out RaycastHit low, 9f, HelperFunctions.terrainMapMask, QueryTriggerInteraction.Ignore)
                            && low.collider != tree && low.normal.y > 0.7f && top.point.y - low.point.y >= 1.8f && top.point.y - low.point.y <= 7f
                            && !GroundItems.InWater(low.point + Vector3.up * 0.5f, water))
                        {
                            sides++;
                            if (low.point.y < lowest)
                            {
                                lowest = low.point.y;
                                beside = low.point;
                            }
                        }
                    }
                    if (sides >= 5 && top.normal.y > bestFlat)
                    {
                        bestFlat = top.normal.y;
                        best = new Perch { Top = top.point, Beside = beside, High = top.point.y - lowest, Name = PathOf(tree.transform, 3), Tree = true };
                    }
                }
            }
            if (best != null)
            {
                found.Add(best);
            }
        }
        for (float x = -reach; x <= reach; x += 1.25f)
        {
            for (float z = -reach; z <= reach; z += 1.25f)
            {
                if (!Physics.Raycast(around + new Vector3(x, 25f, z), Vector3.down, out RaycastHit top, 60f, HelperFunctions.terrainMapMask) || top.normal.y < 0.75f
                    || Physics.CheckSphere(top.point + Vector3.up * 1.2f, 0.45f, HelperFunctions.terrainMapMask) || top.collider.GetType().Name == "TerrainCollider")
                {
                    continue;
                }
                List<Vector3> ground = new List<Vector3>();
                for (int k = 0; k < 8; k++)
                {
                    Vector3 side = Quaternion.Euler(0f, k * 45f, 0f) * Vector3.forward;
                    foreach (float off in new[] { 2.5f, 4f, 5.5f })
                    {
                        if (Physics.Raycast(top.point + side * off + Vector3.up * 0.5f, Vector3.down, out RaycastHit low, 12f, HelperFunctions.terrainMapMask) && low.collider != top.collider
                            && low.normal.y > 0.8f && !GroundItems.InWater(low.point + Vector3.up * 0.5f, water))
                        {
                            float high = top.point.y - low.point.y;
                            if (high >= 1.8f && high <= 7f)
                            {
                                ground.Add(low.point);
                                break;
                            }
                        }
                    }
                }
                if (ground.Count < 6 || ground.Max(g => g.y) - ground.Min(g => g.y) > 3f)
                {
                    continue;
                }
                string name = PathOf(top.collider.transform, 3);
                found.Add(new Perch
                {
                    Top = top.point,
                    Beside = ground.OrderBy(g => g.y).First(),
                    High = top.point.y - ground.Average(g => g.y),
                    Name = name,
                    Tree = green.Any(g => name.ToLowerInvariant().Contains(g)),
                });
            }
        }
        List<Perch> picked = new List<Perch>();
        foreach (Perch perch in found.OrderBy(p => p.Tree ? 0 : 1).ThenBy(p => Vector3.Distance(p.Top, around)))
        {
            if (picked.All(p => Vector3.Distance(p.Top, perch.Top) > 7f))
            {
                picked.Add(perch);
            }
        }
        return picked;
    }

    /// <summary>The scout up on the map's own small trees (and a few rocks), the Scoutmaster sent after them from 8 m off: does he get them?</summary>
    private IEnumerator ScoutmasterTreeCheck()
    {
        Character local = Local;
        if (!Scoutmaster.GetPrimaryScoutmaster(out Scoutmaster scoutmaster))
        {
            Info("the Scoutmaster's trees are skipped", "no Scoutmaster here");
            yield break;
        }
        Character him = scoutmaster.character;
        Protect(true);
        Harmony keep = KeepHisTarget();
        try
        {
            yield return UntilUp(local);
            yield return JumpOf(local, "the scout");
            Vector3 flat = GroundUnder(local.Center);
            scoutmaster.SetCurrentTarget(null);
            him.photonView.RPC("WarpPlayerRPC", RpcTarget.All, flat + new Vector3(3f, 1.2f, 0f), false);
            for (float until = Time.time + 2.5f; Time.time < until;)
            {
                scoutmaster.chillForSeconds = 1f;
                yield return null;
            }
            A17_ScoutmasterRoutes.JumpLikeAScout(him);
            yield return JumpOf(him, "the Scoutmaster", () => scoutmaster.chillForSeconds = 1f);

            int tried = 0, got = 0;
            List<string> missed = new List<string>();
            foreach (Segment where in new[] { Segment.Beach, Segment.Tropics })
            {
                if (where != Segment.Beach)
                {
                    MapHandler.JumpToSegment(where);
                    yield return Until("the next part", 25f, () => !local.warping && Map.CurrentSegment == where);
                    yield return new WaitForSeconds(4f);
                }
                List<Perch> perches = Perches(local.Center, 55f);
                Info($"small trees and rocks to stand on ({Map.CurrentPlace})", $"{perches.Count(p => p.Tree)} trees, {perches.Count(p => !p.Tree)} others: {string.Join("; ", perches.Take(16).Select(p => $"{p.Name} {p.High:0.0} m"))}");
                int here = 0;
                foreach (Perch perch in perches.Where(p => p.Tree).Take(9).Concat(perches.Where(p => !p.Tree).Take(3)))
                {
                    if (here >= 7)
                    {
                        break;
                    }
                    float[] result = new float[3];
                    yield return UpATree(scoutmaster, perch, result, missed, $"{Map.CurrentPlace}-{here}");
                    if (result[0] >= 0f)
                    {
                        here++;
                        tried++;
                        got += result[0] > 0f ? 1 : 0;
                    }
                }
            }
            Check("the Scoutmaster gets at a scout up on a small tree or rock (17)", tried >= 6 && got >= tried * 0.85f, $"{got} of {tried}; not: {string.Join(" | ", missed)}");
        }
        finally
        {
            keep.UnpatchSelf();
            scoutmaster.targetForcedUntil = 0f;
            scoutmaster.SetCurrentTarget(null);
            ClearStatuses(Afflictions);
            Protect(false);
        }
    }

    /// <summary>One jump where this one stands: how high, how long.</summary>
    private IEnumerator JumpOf(Character who, string name, Action each = null)
    {
        float rest = who.Center.y, ground = GroundUnder(who.Center).y, highest = 0f, from = Time.time;
        who.refs.movement.TryToJump();
        float down = 0f;
        while (Time.time - from < 2.5f)
        {
            each?.Invoke();
            yield return null;
            highest = Mathf.Max(highest, who.Center.y - rest);
            if (down == 0f && Time.time - from > 0.5f && who.data.isGrounded)
            {
                down = Time.time - from;
            }
        }
        Info($"a jump of {name}", $"{highest:0.00} m up, down again after {down:0.00} s; their middle {rest - ground:0.00} m over the ground, head {who.Head.y - who.Center.y + rest - ground:0.00}; impulse {who.refs.movement.jumpImpulse:0}, gravity {who.refs.movement.jumpGravity:0}/{who.refs.movement.maxGravity:0}, force {who.refs.movement.movementForce:0.0}×{who.refs.movement.sprintMultiplier:0.0}");
    }

    private IEnumerator UpATree(Scoutmaster scoutmaster, Perch perch, float[] result, List<string> missed, string picture)
    {
        Character local = Local;
        Character him = scoutmaster.character;
        result[0] = -1f;
        scoutmaster.targetForcedUntil = 0f;
        scoutmaster.SetCurrentTarget(null);
        yield return UntilUp(local);
        local.photonView.RPC("WarpPlayerRPC", RpcTarget.All, perch.Top + Vector3.up * 1.1f, false);
        Vector3 away = Vector3.ProjectOnPlane(perch.Beside - perch.Top, Vector3.up).normalized;
        Vector3 start = GroundUnder(perch.Top + away * 8f + Vector3.up * 1f);
        if (Mathf.Abs(start.y - perch.Beside.y) > 3f)
        {
            start = perch.Beside;
        }
        him.photonView.RPC("WarpPlayerRPC", RpcTarget.All, start + Vector3.up * 1.2f, false);
        for (float until = Time.time + 3f; Time.time < until;)
        {
            scoutmaster.chillForSeconds = 0.5f;
            yield return null;
        }
        float high = local.Center.y - perch.Beside.y;
        if (Vector3.Distance(local.Center, perch.Top + Vector3.up) > 1.5f || high < 1.8f)
        {
            Info($"the scout does not stay on {perch.Name}", $"{Vector3.Distance(local.Center, perch.Top + Vector3.up):0.0} m off it");
            yield break;
        }
        scoutmaster.chillForSeconds = 0f;
        Vector3 stood = local.Center;
        float began = Time.time, nearest = float.MaxValue, highest = float.MinValue, nextState = 0f;
        int jumps = 0;
        bool climbed = false, grabbed = false, wasJumping = false, shot = false;
        List<string> states = new List<string>();
        scoutmaster.SetCurrentTarget(local, 120f);
        while (Time.time - began < 25f && !grabbed)
        {
            scoutmaster.targetHasSeenMeCounter = Mathf.Max(scoutmaster.targetHasSeenMeCounter, 2f);
            scoutmaster.tpCounter = 0f;
            yield return null;
            nearest = Mathf.Min(nearest, Vector3.Distance(him.Center, local.Center));
            highest = Mathf.Max(highest, him.Center.y - perch.Beside.y);
            climbed |= him.data.isClimbing;
            jumps += him.data.isJumping && !wasJumping ? 1 : 0;
            wasJumping = him.data.isJumping;
            grabbed = local.data.grabbingPlayer == him;
            if (Time.time >= nextState)
            {
                nextState = Time.time + 4f;
                states.Add($"{Time.time - began:0}s {HelperFunctions.FlatDistance(him.Center, local.Center):0.0} across {local.Center.y - him.Center.y:0.0} under{(him.data.isGrounded ? " standing" : "")}{(him.data.isClimbing ? " climbing" : "")}");
            }
            if (!shot && Time.time - began > 14f)
            {
                shot = true;
                yield return ClownPicture(Vector3.Lerp(him.Center, local.Center, 0.5f), $"sm-{picture}");
            }
        }
        float took = Time.time - began;
        string trail = string.Join(" | ", A17_ScoutmasterRoutes.Trail.Where(e => e.time >= began).Select(e => $"{e.time - began:0}s {e.what}"));
        Info($"{(grabbed ? "got" : "NOT got")}: the scout on {perch.Name}, {high - 1f:0.0} m up",
            $"{took:0} s; nearest {nearest:0.0} m, highest {highest:0.0} m over the ground, {jumps} jumps, climbed {climbed}; the scout moved {Vector3.Distance(local.Center, stood):0.0} m; {string.Join(", ", states)}; his trail: {trail}");
        result[0] = grabbed ? 1f : 0f;
        if (!grabbed)
        {
            missed.Add($"{perch.Name} {high - 1f:0.0} m");
        }
        scoutmaster.targetForcedUntil = 0f;
        scoutmaster.SetCurrentTarget(null);
        for (float until = Time.time + 5f; Time.time < until && local.data.grabbingPlayer != null;)
        {
            yield return null;
        }
        yield return UntilUp(local);
        ClearStatuses(Afflictions);
    }
}
