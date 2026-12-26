using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using BepInEx.Configuration;
using HarmonyLib;
using Photon.Pun;
using UltimateAscent.Core;
using UltimateAscent.Features;
using UnityEngine;
using Status = CharacterAfflictions.STATUSTYPE;

namespace UltimateAscent.SmokeTest;

/// <summary>
/// Zombies that climb (zombieclimbs, 17), on a stage seen from outside: once up they chase at once; up a rope, a Chain Launcher's chain
/// and a wall after a scout who hangs there, bitten there, both letting go; down a rope from a ledge; up a rope and a chain to a scout on
/// a ledge, three of them on the rope; over the top of a wall. The Scoutmaster on the rope and the chain: his hands hold it. On one of
/// the map's own vines, where the second place has any.
/// </summary>
internal sealed partial class Runner
{
    /// <summary>The stage: a floor so far over the ground (the sea washes over it else), a ledge so high over it (nothing under it), and a wall beside that with its face so far to the side.</summary>
    private const float ZombieFloorUp = 2.5f, ZombieLedge = 12f, ZombieWallFace = 9.5f, ZombieWallHigh = 16f;

    /// <summary>A scout's own arms on a rope and on a vine or a chain, as measured last: what a zombie's and the Scoutmaster's are held against.</summary>
    private static Arms scoutsOnARope, scoutsOnAVine;

    /// <summary>How somebody on a rope, a vine or a chain holds on to it: how far their hands are from it, how those go along it, and what the game plays meanwhile.</summary>
    private sealed class Arms
    {
        /// <summary>One hand: how far along the hold from the body, up to where it last went one way before it turned.</summary>
        private sealed class Hand
        {
            internal float Off, Least = float.MaxValue, Most = float.MinValue;
            internal int Strokes;
            private float turned = float.NaN;
            private int way;

            internal void At(float along, float off)
            {
                Off += off;
                Least = Mathf.Min(Least, along);
                Most = Mathf.Max(Most, along);
                turned = float.IsNaN(turned) ? along : turned;
                if (way == 0 || (along - turned) * way < 0f)
                {
                    if (Mathf.Abs(along - turned) > 0.12f)
                    {
                        way = along > turned ? 1 : -1;
                        turned = along;
                        Strokes++;
                    }
                }
                else
                {
                    turned = along;
                }
            }
        }

        private readonly Hand left = new Hand(), right = new Hand();
        private readonly Dictionary<string, float> plays = new Dictionary<string, float>();
        private float seconds;
        private int held;

        internal int Looks;

        /// <summary>For how much of the time at least one hand is on it (within 0.2 m).</summary>
        internal float Holds => Looks > 0 ? held / (float)Looks : 0f;

        /// <summary>How far the body was at most from where it is to hang (m).</summary>
        internal float Behind;

        /// <summary>How far from the hold the hands are on the average, the nearer one's and the other's (m).</summary>
        internal float Near => Looks > 0 ? Mathf.Min(left.Off, right.Off) / Looks : 9f;
        internal float Far => Looks > 0 ? Mathf.Max(left.Off, right.Off) / Looks : 9f;
        internal float Swing => Looks > 5 ? Mathf.Min(left.Most - left.Least, right.Most - right.Least) : 0f;
        internal float Strokes => seconds > 0.2f ? (left.Strokes + right.Strokes) / seconds : 0f;

        /// <summary>The hands are about where a scout's are on such a one, and go along it about as a scout's do.</summary>
        internal bool Like(Arms scouts) => Looks > 5 && scouts != null && Near < scouts.Near + 0.25f && Far < scouts.Far + 0.35f && Strokes > scouts.Strokes * 0.5f;

        internal void See(Character who)
        {
            CharacterData d = who.data;
            Func<float, Vector3> at;
            float percent;
            if (d.isRopeClimbing && d.heldRope != null)
            {
                at = d.heldRope.climbingAPI.GetPosition;
                percent = d.ropePercent;
            }
            else if (d.isVineClimbing && d.heldVine != null)
            {
                JungleVine vine = d.heldVine;
                at = p => vine.GetPosition(p);
                percent = d.vinePercent;
            }
            else
            {
                return;
            }
            Looks++;
            seconds += Time.deltaTime;
            Behind = Mathf.Max(Behind, Vector3.Distance(who.TorsoPos(), at(percent) + (d.isRopeClimbing ? Vector3.zero : Vector3.down)));
            Vector3 along = (at(Mathf.Min(percent + 0.03f, 1f)) - at(Mathf.Max(percent - 0.03f, 0f))).normalized, body = who.GetBodypart(BodypartType.Torso).transform.position;
            Vector3[] line = Enumerable.Range(-15, 31).Select(i => at(Mathf.Clamp01(percent + i * 0.01f))).ToArray();
            float nearest = float.MaxValue;
            foreach ((Hand hand, BodypartType part) in new[] { (left, BodypartType.Hand_L), (right, BodypartType.Hand_R) })
            {
                Vector3 its = who.GetBodypart(part).transform.position;
                float off = line.Zip(line.Skip(1), (a, b) => OffLine(its, a, b)).Min();
                nearest = Mathf.Min(nearest, off);
                hand.At(Vector3.Dot(its - body, along), off);
            }
            held += nearest < 0.2f ? 1 : 0;
            Animator animator = who.refs.animator;
            for (int layer = 0; layer < animator.layerCount; layer++)
            {
                float weight = layer == 0 ? 1f : animator.GetLayerWeight(layer);
                foreach (AnimatorClipInfo clip in animator.GetCurrentAnimatorClipInfo(layer))
                {
                    string name = $"{layer}:{(clip.clip != null ? clip.clip.name : "none")}";
                    plays[name] = (plays.TryGetValue(name, out float before) ? before : 0f) + weight * clip.weight;
                }
            }
        }

        private static float OffLine(Vector3 at, Vector3 a, Vector3 b)
        {
            Vector3 way = b - a;
            float along = way.sqrMagnitude > 0.0001f ? Mathf.Clamp01(Vector3.Dot(at - a, way) / way.sqrMagnitude) : 0f;
            return Vector3.Distance(at, a + way * along);
        }

        public override string ToString() => $"the hands are {Near:0.00} and {Far:0.00} m from it (one is on it {Holds * 100f:0} % of the time), go {Swing:0.00} m to and fro, {Strokes:0.0} strokes a second; the body at most {Behind:0.0} m behind; the game plays "
            + (Looks == 0 ? "nothing seen" : string.Join(", ", plays.Where(p => p.Value / Looks > 0.04f).OrderByDescending(p => p.Value).Take(6).Select(p => $"{p.Key} {p.Value / Looks * 100f:0} %")));
    }

    private static readonly HashSet<string> controllersTold = new HashSet<string>();

    /// <summary>What a character's movements are taken from: the animator's controller, its layers, and whether it knows ropes and vines.</summary>
    private void TellController(string who, Character character)
    {
        Animator animator = character.refs.animator;
        RuntimeAnimatorController controller = animator.runtimeAnimatorController;
        if (controller == null || !controllersTold.Add(who))
        {
            return;
        }
        HashSet<string> knows = new HashSet<string>(animator.parameters.Select(p => p.name));
        string[] wanted = { "Climb Rope", "Climb Surface", "Vine Hang", "Vine Type", "Vine Slide", "Input Y", "Reach", "Is Grounded" };
        string[] clips = controller.animationClips.Where(c => c != null).Select(c => c.name).Distinct().ToArray();
        Info($"the movements of {who}", $"{controller.name} ({controller.GetType().Name}{(controller is AnimatorOverrideController over && over.runtimeAnimatorController != null ? $" of {over.runtimeAnimatorController.name}" : "")}); layers "
            + string.Join(", ", Enumerable.Range(0, animator.layerCount).Select(l => $"{animator.GetLayerName(l)} {(l == 0 ? 1f : animator.GetLayerWeight(l)):0.0}"))
            + $"; it knows {string.Join(", ", wanted.Select(w => $"{w}: {knows.Contains(w)}"))}; all it knows: {string.Join("/", knows)}; {clips.Length} clips, of ropes and the like: "
            + string.Join(", ", clips.Where(c => System.Text.RegularExpressions.Regex.IsMatch(c, "vine|rope|climb|hang|reach", System.Text.RegularExpressions.RegexOptions.IgnoreCase))));
    }

    /// <summary>A camera that goes along with one who climbs, seen from the side (the Scoutmaster's darkness taken off the picture, so that he can be seen).</summary>
    private sealed class GoesAlong : MonoBehaviour
    {
        internal Character Who;
        internal Vector3 From;
        internal Material Dark;

        private void LateUpdate()
        {
            if (Dark != null)
            {
                Dark.SetFloat("_Strength", 0f);
            }
            if (Who != null)
            {
                Vector3 at = Who.Center + Vector3.up * 0.5f;
                transform.SetPositionAndRotation(at + From, Quaternion.LookRotation(-From));
            }
        }
    }

    /// <summary>What one zombie did that was sent after the scout.</summary>
    private sealed class ZombieSeen
    {
        internal float IdleAt = -1f, ChaseAt = -1f, HoldAt = -1f, BittenAt = -1f, ScoutOffAt = -1f, ZombieOffAt = -1f, Began, HoldReal = -1f, BittenReal = -1f;
        internal float Speed, Across, Injury, Spores, Stun, ScoutFell, ZombieFell, Nearest = float.MaxValue, OffAtBite;
        internal int Snaps;
        internal bool ScoutHung, ZombieHung, ByItsHead;
        internal string Last, Grabs = "";
        internal readonly Arms Arms = new Arms();
        internal readonly List<string> Trail = new List<string>();

        internal string Went => "; its way: " + string.Join(" | ", Trail);

        internal float LooksAbout => IdleAt >= 0f && ChaseAt >= 0f ? ChaseAt - IdleAt : -1f;
        internal bool Bitten => BittenAt >= 0f;

        public override string ToString() => $"up and chasing after {LooksAbout:0.00} s; took hold {(HoldAt < 0f ? "never" : $"{HoldAt - ChaseAt:0.0} s later")}; {Speed:0.00} m/s{(Across > 0.3f ? $" (and {Across:0.0} m sideways)" : "")}{Grabs}; "
            + (Bitten ? $"bit after {BittenAt - ChaseAt:0.0} s ({OffAtBite:0.0} m from middle to middle, {Snaps} snap(s){(ByItsHead ? ", its head at them" : "")}), injury +{Injury * 100f:0.#}, spores +{Spores * 100f:0.#}, stunned {Stun:0.0} s; "
                + $"the scout hung there {ScoutHung}, off {(ScoutOffAt < 0f ? "never" : $"{ScoutOffAt - BittenAt:0.00} s")} after the bite and {ScoutFell:0.0} m lower 0.9 s after it; "
                + $"the zombie hung there {ZombieHung}, off {(ZombieOffAt < 0f ? "never" : $"{ZombieOffAt - BittenAt:0.00} s")} after, {ZombieFell:0.0} m lower"
                : $"no bite ({Nearest:0.0} m at the nearest, {Snaps} snap(s))") + $"; at the end {Last}";
    }

    /// <summary>Every grab at a wall: who, when, how high.</summary>
    private static readonly List<(Character who, float at, float high)> grabNotes = new List<(Character who, float at, float high)>();

    private static void NoteGrab(CharacterClimbing __instance, Vector3 climbPos) => grabNotes.Add((__instance.GetComponent<Character>(), Time.time, climbPos.y));

    private static string GrabsOf(Character who, float since)
    {
        List<(Character who, float at, float high)> grabs = grabNotes.Where(g => g.who == who && g.at >= since).ToList();
        if (grabs.Count < 3)
        {
            return $", {grabs.Count} grabs";
        }
        (Character _, float firstAt, float low) = grabs[0];
        (Character _, float lastAt, float high) = grabs[grabs.Count - 1];
        return $", {grabs.Count} grabs, one every {(lastAt - firstAt) / (grabs.Count - 1):0.00} s, each {(high - low) / (grabs.Count - 1):0.00} m higher";
    }

    /// <summary>A camera there, with the game's own look.</summary>
    private static GameObject WatchFrom(Vector3 at, Vector3 to, float view = 68f)
    {
        GameObject holder = new GameObject("UltimateAscentTestCamera");
        Camera camera = holder.AddComponent<Camera>();
        camera.depth = (Camera.main != null ? Camera.main.depth : 0f) + 10f;
        camera.fieldOfView = view;
        camera.nearClipPlane = 0.05f;
        LikeTheGames(camera);
        holder.transform.SetPositionAndRotation(at, Quaternion.LookRotation(to - at));
        return holder;
    }

    private static MushroomZombie ZombieAt(Vector3 floor, Vector3 facing)
    {
        Vector3 way = facing - floor;
        way.y = 0f;
        GameObject made = PhotonNetwork.Instantiate("MushroomZombie", floor + Vector3.up * 0.9f, Quaternion.LookRotation(way), 0);
        MushroomZombie zombie = made != null ? made.GetComponent<MushroomZombie>() : null;
        if (zombie != null)
        {
            // (It wakes when it is told to.)
            zombie.distanceBeforeWakeup = 0f;
        }
        return zombie;
    }

    private static string Doing(Character him)
    {
        CharacterData d = him.data;
        return $"{(d.isGrounded ? "on the ground" : "in the air")}{(d.isClimbing ? ", on a wall" : "")}{(d.isRopeClimbing ? ", on a rope" : "")}{(d.isVineClimbing ? ", on a vine" : "")}{(d.fallSeconds > 0f ? $", down for {d.fallSeconds:0.0} s" : "")}";
    }

    /// <summary>Pictures one after the other as soon as that is so (how the arms go).</summary>
    private IEnumerator PicturesOnce(Func<bool> when, string name, int many, float within, bool holdsUp = false)
    {
        for (float until = Time.time + within; Time.time < until && !when();)
        {
            yield return null;
        }
        for (int i = 1; i <= many && when(); i++)
        {
            Screenshot($"{name}-{i}", holdsUp);
            yield return new WaitForSeconds(0.13f);
        }
    }

    /// <summary>
    /// A zombie put there, woken, and left to itself until it has bitten the scout (who does what "stay" says until then): when it took
    /// hold, how fast it went along ("along" tells where it is, in metres), and what the bite did to both.
    /// </summary>
    private IEnumerator ZombieComes(Vector3 from, Action<MushroomZombie> stay, Func<Character, bool> onIt, Func<Character, float> along, string picture, float seconds, Action<ZombieSeen> done)
    {
        Character local = Local;
        ZombieSeen seen = new ZombieSeen();
        MushroomZombie zombie = ZombieAt(from, local.Center);
        MushroomZombieBiteCollider bite = zombie != null ? zombie.GetComponentInChildren<MushroomZombieBiteCollider>(true) : null;
        if (bite == null)
        {
            Fail("a mushroom zombie to climb", "the game's MushroomZombie could not be made");
            done(null);
            yield break;
        }
        Character him = zombie.character;
        try
        {
            Vector3 lay = him.Center;
            for (float until = Time.time + 4f; Time.time < until && zombie != null && !zombie.visible;)
            {
                lay = him.Center;
                stay(zombie);
                yield return null;
            }
            if (zombie == null)
            {
                Fail("the zombie is there for the check", $"the game took it away as it slept: last at {lay:F1}, {from.y - lay.y:0.0} m under where it was put and {Vector3.Distance(lay, from):0.0} m from there; the scout at {local.Center:F1}");
                done(null);
                yield break;
            }
            TellController("a zombie", him);
            zombie.WakeUpFromSleep();
            Protect(false);
            ClearStatuses(Afflictions);
            seen.Began = Time.time;
            int snapped = ZombieClimbs.Snapped, touched = ZombieClimbs.Touched;
            bool pictures = picture != null;
            List<(float at, float along, Vector3 where)> way = new List<(float at, float along, Vector3 where)>();
            float pictureAt = -1f, trailAt = 0f;
            while (Time.time - seen.Began < seconds)
            {
                stay(zombie);
                yield return null;
                if (zombie == null)
                {
                    Fail("the zombie is there for the check", $"the game took it away {Time.time - seen.Began:0.0} s after it woke{seen.Went}");
                    done(null);
                    yield break;
                }
                if (bite.lastBitLocalCharacter > 0f)
                {
                    break;
                }
                if (Time.time >= trailAt)
                {
                    trailAt = Time.time + 0.5f;
                    if (seen.Trail.Count < 90)
                    {
                        seen.Trail.Add($"{Time.time - seen.Began:0.0}s {zombie.currentState}, {Doing(him)}, {him.Center.y - from.y:0.0} m up, {Vector3.Distance(him.Center, local.Center):0.0} m off{(him.data.isRopeClimbing || him.data.isVineClimbing ? $", at {(him.data.isRopeClimbing ? him.data.ropePercent : him.data.vinePercent) * 100f:0} % (the scout {(local.data.isRopeClimbing ? local.data.ropePercent : local.data.vinePercent) * 100f:0} %)" : "")}");
                    }
                }
                seen.ScoutHung = local.data.isClimbingAnything;
                seen.ZombieHung = him.data.isClimbingAnything || !him.data.isGrounded;
                if (zombie.currentState == MushroomZombie.State.Idle && seen.IdleAt < 0f)
                {
                    seen.IdleAt = Time.time;
                }
                if (zombie.currentState == MushroomZombie.State.Chasing && seen.ChaseAt < 0f)
                {
                    seen.ChaseAt = Time.time;
                    seen.IdleAt = seen.IdleAt < 0f ? Time.time : seen.IdleAt;
                }
                seen.Nearest = Mathf.Min(seen.Nearest, Vector3.Distance(him.Center, local.Center));
                if (onIt != null && onIt(him))
                {
                    seen.HoldReal = seen.HoldAt < 0f ? Time.realtimeSinceStartup : seen.HoldReal;
                    seen.HoldAt = seen.HoldAt < 0f ? Time.time : seen.HoldAt;
                    pictureAt = pictureAt < 0f ? Time.time + 1.2f : pictureAt;
                    if (Time.time - seen.HoldAt > 0.3f && Mathf.Abs(along(him) - along(local)) > 1.3f)
                    {
                        way.Add((Time.time, along(him), him.Center));
                        seen.Arms.See(him);
                    }
                }
                if (picture != null && pictureAt >= 0f && Time.time >= pictureAt)
                {
                    Screenshot(picture);
                    picture = null;
                }
            }
            seen.Snaps = ZombieClimbs.Snapped - snapped;
            seen.ByItsHead = ZombieClimbs.Touched > touched;
            if (way.Count > 5)
            {
                (float beganAt, float beganAlong, Vector3 beganWhere) = way[0];
                (float endedAt, float endedAlong, Vector3 endedWhere) = way[way.Count - 1];
                seen.Speed = Mathf.Abs(endedAlong - beganAlong) / Mathf.Max(endedAt - beganAt, 0.01f);
                seen.Across = HelperFunctions.FlatDistance(beganWhere, endedWhere);
            }
            if (bite.lastBitLocalCharacter > 0f)
            {
                seen.BittenAt = Time.time;
                seen.BittenReal = Time.realtimeSinceStartup;
                seen.OffAtBite = Vector3.Distance(him.Center, local.Center);
                float scoutAt = local.Center.y, zombieAt = him.Center.y;
                seen.Injury = Afflictions.GetCurrentStatus(Status.Injury);
                seen.Spores = Afflictions.GetCurrentStatus(Status.Spores);
                // (That is what the bite did; the landing is not to hurt them.)
                ClearStatuses(Afflictions);
                Protect(true);
                for (float until = Time.time + 0.9f; Time.time < until;)
                {
                    seen.Stun = Mathf.Max(seen.Stun, local.data.fallSeconds);
                    seen.ScoutOffAt = seen.ScoutOffAt < 0f && !local.data.isClimbingAnything ? Time.time : seen.ScoutOffAt;
                    seen.ZombieOffAt = seen.ZombieOffAt < 0f && !him.data.isClimbingAnything ? Time.time : seen.ZombieOffAt;
                    if (pictures && pictureAt > 0f && Time.time > seen.BittenAt + 0.3f)
                    {
                        pictureAt = -1f;
                        Screenshot("zombie-climb-bitten");
                    }
                    yield return null;
                }
                seen.ScoutFell = scoutAt - local.Center.y;
                seen.ZombieFell = zombieAt - him.Center.y;
            }
            seen.Grabs = grabNotes.Any(g => g.who == him) ? GrabsOf(him, seen.Began) : "";
            seen.Last = $"{zombie.currentState}, {Doing(him)}, {him.Center.y - from.y:0.0} m over where it began";
        }
        finally
        {
            Protect(true);
            if (zombie != null && zombie.photonView != null)
            {
                PhotonNetwork.Destroy(zombie.gameObject);
            }
            Afflictions.RemoveAffliction(Peak.Afflictions.Affliction.AfflictionType.ZombieBite);
        }
        yield return new WaitForSeconds(0.5f);
        yield return UntilUp(local);
        done(seen);
    }

    /// <summary>The scout brought there and holding on to what "take" takes, still, with full stamina.</summary>
    private IEnumerator HangOnto(Vector3 at, Action take, Func<bool> holding)
    {
        Character local = Local;
        for (int attempt = 0; attempt < 5 && !holding(); attempt++)
        {
            yield return UntilUp(local);
            local.refs.climbing.StopAnyClimbing();
            local.photonView.RPC("WarpPlayerRPC", RpcTarget.All, at, false);
            yield return new WaitForSeconds(0.1f);
            for (float until = Time.time + 3f; Time.time < until && local.warping;)
            {
                yield return null;
            }
            local.refs.ropeHandling.lastInteractedRopeTime = 0f;
            local.refs.vineClimbing.lastInteractedVineTime = 0f;
            local.AddStamina(1f);
            for (float until = Time.time + 1f; Time.time < until && !holding();)
            {
                take();
                yield return null;
            }
            yield return new WaitForSeconds(0.3f);
        }
    }

    /// <summary>How fast the scout climbs up what they hold on to (W held), in metres along it a second, and how their arms go.</summary>
    private IEnumerator ScoutClimbs(Func<Character, float> along, Func<bool> holding, float seconds, Arms arms, Action<float> done)
    {
        Character local = Local;
        holdUp = true;
        float began = -1f, from = 0f;
        for (float until = Time.time + seconds; Time.time < until && holding();)
        {
            local.data.currentStamina = 1f;
            local.data.extraStamina = 0f;
            yield return null;
            if (began < 0f && Time.time > until - seconds + 0.3f)
            {
                began = Time.time;
                from = along(local);
            }
            if (began >= 0f)
            {
                arms?.See(local);
            }
        }
        holdUp = false;
        done(began > 0f && Time.time > began ? Mathf.Abs(along(local) - from) / (Time.time - began) : 0f);
    }

    /// <summary>What a zombie did that climbed after a scout who hung there: its way up, its arms, its bite.</summary>
    private void BitesThere(string where, ZombieSeen z, ZombieSeen usual, float scouts, Arms arms)
    {
        if (z == null)
        {
            return;
        }
        Check($"a zombie goes up {where} after a scout who hangs there, {ZombieClimbs.Faster:0.0} times as fast as a scout (17)", z.HoldAt >= 0f && scouts > 0.1f && Mathf.Abs(z.Speed / scouts - ZombieClimbs.Faster) < 0.03f,
            $"{z.Speed:0.00} m/s, a scout {scouts:0.00} m/s ({z.Speed / Mathf.Max(scouts, 0.01f):0.00} times); {z}");
        Check($"it goes up {where} hand over hand, holding on to it as a scout does", z.Arms.Like(arms), $"the zombie: {z.Arms}; a scout: {arms}");
        BiteThere(where, z, usual);
    }

    private void BiteThere(string where, ZombieSeen z, ZombieSeen usual)
        => Check($"it bites them there, as hard as on the ground, and both let go of {where} and fall (17)",
            z.Bitten && z.ScoutHung && z.ZombieHung && Mathf.Abs(z.Injury - usual.Injury) < 0.006f && Mathf.Abs(z.Spores - usual.Spores) < 0.006f && Mathf.Abs(z.Stun - usual.Stun) < 0.2f
                && z.ScoutOffAt >= 0f && z.ScoutOffAt - z.BittenAt < 0.15f && z.ZombieOffAt >= 0f && z.ZombieOffAt - z.BittenAt < 0.15f && z.ScoutFell > 1f && z.ZombieFell > 0.7f,
            $"injury +{z.Injury * 100f:0.#} (on the ground +{usual.Injury * 100f:0.#}), spores +{z.Spores * 100f:0.#} (+{usual.Spores * 100f:0.#}), stunned {z.Stun:0.0} s ({usual.Stun:0.0}); {z}");

    /// <summary>The check's parts: all of them, or only those asked for by name beside zombieclimbs.</summary>
    private static readonly string[] zombieParts = { "zground", "zrope", "zdown", "zunder", "zthree", "zchain", "zchaintop", "zmaster", "zthrow", "zwall", "zwalldown", "zover", "zvine", "zframes" };

    private bool ZombiePart(params string[] parts) => !zombieParts.Any(AskedFor) || parts.Any(AskedFor);

    private IEnumerator ZombieClimbChecks()
    {
        if (!Rules.Enabled(Lvl.Hazards))
        {
            Info("the climbing zombies' checks are skipped", $"testing ascent {target}");
            yield break;
        }
        Character local = Local;
        Protect(true);
        HeldWeather.NoTornado();
        yield return UntilUp(local);
        Vector3 home = GroundUnder(local.Center);
        GameObject floor = RouteFloor(local.Center, out Vector3 ground, ZombieFloorUp);
        if (floor == null)
        {
            HeldWeather.NoTornadoes = false;
            Fail("room for the zombies' test stage (24 × 22 m with nothing over it for 15 m, the ground under it at most 8 m uneven)");
            yield break;
        }
        ConfigEntry<bool> hazards = UltimateAscent.Plugin.AscentSwitches[Lvl.Hazards];
        bool saved = hazards.Value;
        Vector2 look = local.data.lookValues;
        Vector3 top = ground + Vector3.up * ZombieLedge;
        List<GameObject> stage = new List<GameObject> { floor };
        GameObject camera = null, anchor = null;
        Rope rope = null;
        JungleVine chain = null;
        Scoutmaster scoutmaster = FindObjectsByType<Scoutmaster>(FindObjectsSortMode.None).FirstOrDefault();
        // (What the bite does on the ground, until it is measured: the game's 10 injury and 15 spores, and the mod's 4 s.)
        ZombieSeen usual = new ZombieSeen { Injury = 0.1f, Spores = 0.15f, Stun = 4f };
        grabNotes.Clear();
        scoutsOnARope = scoutsOnAVine = null;
        controllersTold.Clear();
        Harmony keys = new Harmony("UltimateAscent.SmokeTest.zombiekeys");
        keys.Patch(AccessTools.Method(typeof(CharacterInput), "Sample"), postfix: new HarmonyMethod(typeof(Runner), nameof(ClimbInput)));
        keys.Patch(AccessTools.Method(typeof(CharacterInput), "Sample"), postfix: new HarmonyMethod(typeof(Runner), nameof(StillMouse)));
        keys.Patch(AccessTools.Method(typeof(CharacterClimbing), "StartClimbRpc"), postfix: new HarmonyMethod(typeof(Runner), nameof(NoteGrab)));
        keys.Patch(AccessTools.Method(typeof(Scoutmaster), "FixedUpdate"), prefix: new HarmonyMethod(typeof(Runner), nameof(LeavesTheReachOn)) { priority = Priority.First }, postfix: new HarmonyMethod(typeof(Runner), nameof(SeesThePull)));
        reachStaysOn = c => c.data.isRopeClimbing || c.data.isVineClimbing || c.data.sinceLetGoOfFriend < 6f;
        climbKeys = true;
        holdUp = holdGrab = heldGrab = pressJump = false;
        Caption caption = Caption.Show();
        void Say(string title, string under)
        {
            caption.Title = title;
            caption.Under = under;
        }
        void Look(Vector3 at, Vector3 to)
        {
            if (camera != null)
            {
                Destroy(camera);
            }
            camera = WatchFrom(at, to);
        }
        void Along(Character who, Vector3 from, Material dark = null)
        {
            GoesAlong goes = camera.GetComponent<GoesAlong>();
            goes = goes != null ? goes : camera.AddComponent<GoesAlong>();
            goes.Who = who;
            goes.From = from;
            goes.Dark = dark;
        }
        void Overview() => Look(ground + new Vector3(-9.5f, 6f, 5f), ground + new Vector3(0f, 6f, 4f));
        void Still()
        {
            local.data.currentStamina = 1f;
            local.data.extraStamina = 0f;
        }
        IEnumerator Stand(Vector3 at)
        {
            yield return UntilUp(local);
            local.refs.climbing.StopAnyClimbing();
            local.photonView.RPC("WarpPlayerRPC", RpcTarget.All, at + Vector3.up * 1.1f, false);
            yield return new WaitForSeconds(1.2f);
            yield return UntilUp(local);
        }
        IEnumerator TheScoutmaster(A17_ScoutmasterRoutes.Way way, string what, string picture)
        {
            if (scoutmaster == null)
            {
                Info("the Scoutmaster's climb is skipped", "no Scoutmaster here");
                yield break;
            }
            TellController("the Scoutmaster", scoutmaster.character);
            // (With "zagain" three times, for somebody who watches: from one side, from the other, and the whole way from further off.)
            int times = AskedFor("zagain") ? 3 : 1;
            for (int time = 1; time <= times; time++)
            {
                string which = times > 1 ? $", {time} of {times}" : "";
                Say("The Scoutmaster", $"on {what}{which} (his darkness is taken off the picture, to see him)");
                Harmony keep = KeepHisTarget();
                FrameNotes notes = new GameObject("UltimateAscentTestFrames").AddComponent<FrameNotes>();
                List<float> changes = new List<float>();
                StartCoroutine(HisChanges(scoutmaster.character, changes, notes));
                try
                {
                    if (time < 3)
                    {
                        Along(scoutmaster.character, new Vector3(time == 1 ? -4.6f : 4.6f, 0.2f, 0.4f), scoutmaster.mat);
                    }
                    else
                    {
                        Look(ground + new Vector3(-11.5f, 7f, 5f), ground + new Vector3(0f, 7f, 3f));
                        Along(null, Vector3.zero, scoutmaster.mat);
                    }
                    StartCoroutine(PicturesOnce(() => (scoutmaster.character.data.isVineClimbing || scoutmaster.character.data.isRopeClimbing) && scoutmaster.character.Center.y > ground.y + 3.5f, time == 1 ? picture : $"{picture}-{time}", 4, 60f));
                    StartCoroutine(AfterHisThrow(scoutmaster, what + which, 80f, 8f, null, (pulled, _) =>
                    {
                        if (pulled >= 0f)
                        {
                            Check($"after his throw his hand is not drawn after the scout ({what}{which})", pulled < 0.05f, $"for {pulled:0.00} s");
                        }
                    }));
                    // (The first time from right under the ledge: on that side of the rope he would climb up against it.)
                    bool under = way == A17_ScoutmasterRoutes.Way.Rope && time == 1;
                    int goes = A17_ScoutmasterRoutes.Taken[(int)way];
                    yield return WayUp(scoutmaster, top, ground, way, what + which, under ? new Vector3(0f, 1f, 0f) : (Vector3?)null);
                    goes = A17_ScoutmasterRoutes.Taken[(int)way] - goes;
                    Check($"he gets up {what}{which} at the first go{(under ? ", from under the ledge" : "")} (17)", goes == 1, $"took it {goes} time(s)");
                }
                finally
                {
                    keep.UnpatchSelf();
                    Info($"the longest frames as the Scoutmaster takes hold of {what}{which} and lets go", string.Join(" | ", changes.Take(6).Select(c => notes.Around(c, 0.05f, 0.1f))));
                    Destroy(notes.gameObject);
                    scoutmaster.SetCurrentTarget(null);
                    if (scoutmaster.character.data.grabbedPlayer != null)
                    {
                        scoutmaster.character.photonView.RPC("RPCA_GrabUnattach", RpcTarget.All);
                    }
                    scoutmaster.tpCounter = 10f;
                    scoutmaster.TeleportFarAway();
                    Overview();
                }
                yield return UntilUp(local);
            }
        }
        IEnumerator HisThrow(Action<float, float> done)
        {
            const string when = "having got hold of the scout in the middle of his reaching";
            Say("The Scoutmaster's throw", "he stays where he is afterwards (in the game his hand dragged him after the scout)");
            yield return Stand(ground + new Vector3(4f, 0f, 7f));
            Character him = scoutmaster.character;
            him.photonView.RPC("WarpPlayerRPC", RpcTarget.All, ground + new Vector3(-2f, 1f, 7f), false);
            Along(him, new Vector3(0.4f, 1.6f, 6.5f), scoutmaster.mat);
            for (float until = Time.time + 3f; Time.time < until;)
            {
                scoutmaster.tpCounter = 0f;
                scoutmaster.chillForSeconds = 0.5f;
                yield return null;
            }
            scoutmaster.chillForSeconds = 0f;
            Harmony keep = KeepHisTarget();
            try
            {
                scoutmaster.SetCurrentTarget(local, 60f);
                bool over = false;
                // (From the throw on his target is the game's own business again, as with more scouts about.)
                StartCoroutine(AfterHisThrow(scoutmaster, when, 25f, 6f, keep.UnpatchSelf, (pulled, moved) => { over = true; done(pulled, moved); }));
                for (float until = Time.time + 40f; Time.time < until && !over;)
                {
                    scoutmaster.targetHasSeenMeCounter = Mathf.Max(scoutmaster.targetHasSeenMeCounter, local.data.grabbingPlayer == null ? 2f : 0f);
                    scoutmaster.tpCounter = 0f;
                    yield return null;
                }
            }
            finally
            {
                keep.UnpatchSelf();
                scoutmaster.SetCurrentTarget(null);
                scoutmaster.tpCounter = 10f;
                scoutmaster.TeleportFarAway();
                Overview();
            }
            yield return UntilUp(local);
            ClearStatuses(Afflictions);
        }
        try
        {
            local.refs.items.EquipSlot(Zorro.Core.Optionable<byte>.None);
            Info("the zombies' test stage", $"a floor at {ground:F0} ({Map.CurrentPlace}), a ledge {ZombieLedge} m over it, a wall {ZombieWallHigh} m tall; their way up a wall: {ZombieClimbs.LooksUp} degrees, let go after {ZombieClimbs.LetsGoAfter} s");
            TellController("the scout", local);
            if (AskedFor("zpictures"))
            {
                // What the test's own pictures do to the game: four in a row, as while something climbs.
                FrameNotes frames = new GameObject("UltimateAscentTestFrames").AddComponent<FrameNotes>();
                yield return new WaitForSeconds(1f);
                float since = Time.realtimeSinceStartup;
                yield return PicturesOnce(() => true, "pictures", 4, 1f);
                yield return new WaitForSeconds(1.5f);
                Check("four pictures by the test do not hold the game up", frames.Longest(since, 0f, 2f) < 60f, frames.Around(since, 0f, 2f));
                Destroy(frames.gameObject);
            }

            // On the ground: the usual bite, and no looking about before the chase (with the rule off: 2 s of it).
            if (ZombiePart("zground"))
            {
                Look(ground + new Vector3(-1f, 3.5f, -9.5f), ground + new Vector3(-1f, 1f, 3f));
                ZombieSeen before = null, now = null;
                foreach (bool on in new[] { false, true })
                {
                    Say(on ? "Zombies now" : "Zombies before", on ? "up on its feet, it chases at once" : "up on its feet, it looks about for 2 seconds first");
                    hazards.Value = on;
                    HostOptions.Invalidate();
                    yield return Stand(ground + new Vector3(-7f, 0f, 4f));
                    yield return ZombieComes(ground + new Vector3(6f, 0f, 4f), _ => Still(), null, null, null, on ? 30f : 9f, z => { if (on) { now = z; } else { before = z; } });
                }
                if (before != null && now != null)
                {
                    Check("a zombie that has got up goes after the scout at once (17); with the rule off it looks about for 2 s first (the game's)", now.LooksAbout >= 0f && now.LooksAbout < 0.35f && before.LooksAbout > 1.9f,
                        $"now {now.LooksAbout:0.00} s, with the rule off {before.LooksAbout:0.00} s");
                    Check("on the ground it bites as before", now.Bitten && now.Injury > 0f, now.ToString());
                    usual = now;
                }
            }

            stage.Add(RouteBlock("Ledge", ground + Vector3.up * (ZombieLedge - LedgeThick / 2f), new Vector3(5f, LedgeThick, 5f)));
            Overview();
            if (ZombiePart("zthrow") && scoutmaster != null)
            {
                float pulled = -1f, moved = 0f;
                yield return HisThrow((p, m) => { pulled = p; moved = m; });
                Check("the Scoutmaster stays where he is after his throw, his hand not drawn after the scout (every ascent; the game: for 2 s, and 4.4 m on)", pulled >= 0f && pulled < 0.05f && moved < 1.5f,
                    $"drawn after them for {pulled:0.00} s, he goes {moved:0.0} m in the 2 s after it");
            }
            if (ZombiePart("zrope", "zdown", "zunder", "zthree", "zmaster"))
            {
                // A rope from the ledge's edge (a Rope Shooter's), the scout high up on it.
                Say("Zombie on a rope", "first the scout climbs it, then the zombie comes");
                rope = ShotRope(ground + new Vector3(0f, 0f, 2.75f), ZombieLedge, out anchor);
                yield return new WaitForSeconds(5f);
                RopeSegment SegmentAt(float high) => (rope != null ? rope.GetRopeSegments() : new List<Transform>()).Select(s => s.GetComponent<RopeSegment>()).Where(s => s != null)
                    .OrderBy(s => Mathf.Abs(s.transform.position.y - ground.y - high)).FirstOrDefault();
                RopeSegment low = SegmentAt(1.6f), high = SegmentAt(8f);
                if (low == null || high == null)
                {
                    Fail("a rope hanging from the test ledge");
                }
                else
                {
                    float length = rope.GetTotalLength();
                    float AlongRope(Character c) => c.data.ropePercent * length;
                    bool OnRope() => local.data.isRopeClimbing;
                    float at = 0f;
                    if (ZombiePart("zrope", "zmaster"))
                    {
                        float scouts = 0f;
                        Arms arms = new Arms();
                        Along(local, new Vector3(-4.6f, 0.2f, 0.4f));
                        yield return HangOnto(low.transform.position + Vector3.left * 0.5f, () => low.Interact(local), OnRope);
                        StartCoroutine(PicturesOnce(() => local.data.isRopeClimbing && local.Center.y > ground.y + 3.5f, "scout-rope", 3, 4f));
                        yield return ScoutClimbs(AlongRope, OnRope, 2.3f, arms, v => scouts = v);
                        scoutsOnARope = arms;
                        if (ZombiePart("zrope"))
                        {
                            yield return HangOnto(high.transform.position + Vector3.left * 0.5f, () => high.Interact(local), OnRope);
                            at = local.data.ropePercent;
                            ZombieSeen z = null;
                            MushroomZombie comes = null;
                            StartCoroutine(PicturesOnce(() => comes != null && comes.character.data.isRopeClimbing && comes.character.Center.y > ground.y + 3f, "zombie-rope-arms", 3, 40f));
                            Overview();
                            yield return ZombieComes(ground + new Vector3(-5f, 0f, 9f), zombie =>
                            {
                                Still();
                                local.data.ropePercent = local.data.isRopeClimbing ? at : local.data.ropePercent;
                                if (comes == null && zombie.character.data.isRopeClimbing)
                                {
                                    comes = zombie;
                                    Along(zombie.character, new Vector3(-5f, 1.2f, 0.4f));
                                }
                            }, c => c.data.isRopeClimbing, AlongRope, "zombie-climb-rope", 40f, r => z = r);
                            BitesThere("a rope", z, usual, scouts, arms);
                        }
                        Overview();
                    }
                    if (ZombiePart("zmaster"))
                    {
                        yield return TheScoutmaster(A17_ScoutmasterRoutes.Way.Rope, "a rope hanging from the ledge", "scoutmaster-rope");
                    }
                    if (ZombiePart("zdown"))
                    {
                        // Down it from the ledge: the scout is up there first, and takes the rope once the zombie is after them.
                        foreach (bool teeth in new[] { true, false })
                        {
                            Say("Zombie above", teeth ? "down the rope after the scout" : "once more, its teeth switched off by the test: it bites once its head is at the scout");
                            Overview();
                            yield return Stand(top + new Vector3(1.7f, 0f, 1.7f));
                            RopeSegment under = SegmentAt(5f);
                            bool goes = false;
                            int tries = 0;
                            ZombieSeen down = null;
                            yield return ZombieComes(top + new Vector3(-1.6f, 0f, -1.6f), zombie =>
                            {
                                Still();
                                foreach (Collider tooth in zombie.biteColliderObject.GetComponentsInChildren<Collider>(true))
                                {
                                    tooth.enabled = teeth;
                                }
                                if (!goes && zombie.currentState == MushroomZombie.State.Chasing)
                                {
                                    goes = true;
                                    local.photonView.RPC("WarpPlayerRPC", RpcTarget.All, under.transform.position + Vector3.forward * 0.6f, false);
                                }
                                else if (goes && !local.warping && !local.data.isRopeClimbing && tries < 5)
                                {
                                    local.refs.ropeHandling.lastInteractedRopeTime = 0f;
                                    under.Interact(local);
                                    tries++;
                                    at = local.data.ropePercent;
                                }
                                else if (goes && local.data.isRopeClimbing)
                                {
                                    local.data.ropePercent = at;
                                }
                            }, c => c.data.isRopeClimbing, AlongRope, teeth ? "zombie-climb-down" : null, 20f, r => down = r);
                            if (down != null)
                            {
                                bool good = down.HoldAt >= 0f && down.Bitten && down.ScoutHung && down.ZombieHung && (teeth || down.ByItsHead);
                                Check($"a zombie on a ledge climbs down a rope to a scout who hangs below, and bites them there{(teeth ? "" : ", by its head at them alone")} (17)", good, $"{down}; {down.Arms}{(good ? "" : down.Went)}");
                            }
                        }
                    }
                    if (ZombiePart("zunder"))
                    {
                        // From under the ledge the rope hangs from: on that side of it the zombie would climb up against the ledge.
                        foreach (bool edge in new[] { true, false })
                        {
                            string stands = edge ? "at its edge" : "further in";
                            Say("Zombie on a rope", $"it comes from under the ledge, the scout stands on top, {stands}");
                            Overview();
                            yield return Stand(top + new Vector3(1.9f, 0f, 2.2f));
                            ZombieSeen z = null;
                            bool put = false;
                            yield return ZombieComes(ground + new Vector3(-4f, 0f, 10f), zombie =>
                            {
                                Still();
                                if (!put && zombie.currentState == MushroomZombie.State.Chasing)
                                {
                                    // (It has seen the scout; from down there it could not.)
                                    put = true;
                                    zombie.character.photonView.RPC("WarpPlayerRPC", RpcTarget.All, ground + new Vector3(0f, 1f, 0f), false);
                                    if (!edge)
                                    {
                                        local.photonView.RPC("WarpPlayerRPC", RpcTarget.All, top + new Vector3(-0.5f, 1.1f, -0.6f), false);
                                    }
                                }
                            }, c => c.data.isRopeClimbing, AlongRope, edge ? "zombie-rope-under" : "zombie-rope-under-in", 30f, r => z = r);
                            if (z != null)
                            {
                                bool good = z.HoldAt >= 0f && z.Bitten && !z.ScoutHung && z.BittenAt - z.HoldAt < 9f;
                                Check($"a zombie that comes from under the ledge climbs its rope to the scout up there, {stands}, at the first go, and bites them (17)", good, $"{z.BittenAt - z.HoldAt:0.0} s after it took hold; {z}{(good ? "" : z.Went)}");
                            }
                        }
                    }
                    if (ZombiePart("zthree"))
                    {
                        yield return ThreeZombies(ground, top, length, Stand, Say);
                    }
                }
                if (anchor != null)
                {
                    PhotonNetwork.Destroy(anchor);
                    anchor = null;
                }
                if (rope != null && rope.photonView != null)
                {
                    PhotonNetwork.Destroy(rope.photonView);
                    rope = null;
                }
            }

            if (ZombiePart("zchain", "zchaintop", "zmaster", "zframes"))
            {
                // A Chain Launcher's chain up to the ledge.
                Say("Zombie on a chain", "first the scout climbs it, then the zombie comes, hand over hand");
                chain = LaunchedChain(ground + new Vector3(0f, 1.5f, 11f), top + new Vector3(0f, -0.2f, 2.5f));
                if (chain == null)
                {
                    Fail("a Chain Launcher's chain up to the test ledge");
                }
                else
                {
                    yield return new WaitForSeconds(1f);
                    JungleVine link = chain;
                    float PercentAt(float height) => Enumerable.Range(2, 96).Select(i => i / 100f).OrderBy(p => Mathf.Abs(link.GetPosition(p).y - ground.y - height)).First();
                    if (ZombiePart("zchain", "zmaster"))
                    {
                        yield return OnAVine("a chain", link, PercentAt(2.2f), PercentAt(9f), ground + new Vector3(-6f, 0f, 7f), usual, "chain", new Vector3(-4.6f, 0.2f, 0.4f), Along, Overview, ZombiePart("zchain"));
                    }
                    if (ZombiePart("zframes"))
                    {
                        Say("Does the game freeze?", "a zombie climbs the chain three times without a picture being taken, then twice with four");
                        Overview();
                        yield return FramesAsItClimbs("a chain", link, PercentAt(9f), ground + new Vector3(-6f, 0f, 7f));
                    }
                    if (ZombiePart("zchaintop"))
                    {
                        Say("Zombie on a chain", "the scout stands on the ledge");
                        Overview();
                        // (At the edge, where it sees them from down there.)
                        yield return Stand(top + new Vector3(1.9f, 0f, 2.2f));
                        ZombieSeen z = null;
                        yield return ZombieComes(ground + new Vector3(-4f, 0f, 10f), _ => Still(), c => c.data.isVineClimbing, c => c.data.vinePercent * link.totalLength, "zombie-chain-top", 40f, r => z = r);
                        if (z != null)
                        {
                            bool good = z.HoldAt >= 0f && z.Bitten && !z.ScoutHung;
                            Check("a zombie climbs a chain to a scout on a ledge that nothing else leads to, gets up onto it and bites them (17)", good, z + (good ? "" : z.Went));
                        }
                    }
                    if (ZombiePart("zmaster"))
                    {
                        yield return TheScoutmaster(A17_ScoutmasterRoutes.Way.Vine, "a Chain Launcher's chain up to the ledge", "scoutmaster-chain");
                    }
                    PhotonNetwork.Destroy(chain.GetComponent<PhotonView>());
                    chain = null;
                    yield return UntilUp(local);
                }
            }

            if (ZombiePart("zwall", "zwalldown", "zover"))
            {
                // The wall: a scout's ways up it, the zombie's to one who hangs on it, and over its top.
                Say("Scout on a wall", "the usual way, then method 3");
                stage.Add(RouteBlock("Wall", ground + new Vector3(ZombieWallFace + 2f, ZombieWallHigh / 2f - 0.5f, 0f), new Vector3(4f, ZombieWallHigh + 1f, 12f)));
                Look(ground + new Vector3(-4.5f, 7f, -9f), ground + new Vector3(ZombieWallFace, 7.5f, 0f));
                Vector3 face = ground + new Vector3(ZombieWallFace, 2f, 1f), hang = ground + new Vector3(ZombieWallFace, 11.5f, 1f);
                float High(Character c) => c.Center.y;
                float hands = 1.15f;
                if (ZombiePart("zwall"))
                {
                    yield return OnTheFace(face, Vector3.left);
                    holdGrab = true;
                    yield return ScoutClimbs(High, () => local.data.isClimbing, 2.3f, null, v => hands = v);
                    climbCaption = null;
                    climbWeather = "dry";
                    float since = Time.time + 0.5f;
                    ClimbTry byThree = null;
                    yield return Climb(face, Vector3.left, ZombieClimbs.LooksUp, ZombieClimbs.LetsGoAfter, t => byThree = t, null);
                    string scoutsGrabs = GrabsOf(local, since);
                    float hurries = byThree != null ? byThree.Speed : 0f;
                    Say("Zombie on a wall", "method 3: look 30 degrees up, let go 0.2 s after each grab");
                    yield return OnTheFace(hang, Vector3.left);
                    ZombieSeen z = null;
                    yield return ZombieComes(ground + new Vector3(2f, 0f, 1f), _ => { Still(); holdGrab = true; }, c => c.Center.y > ground.y + 2f, High, "zombie-climb-wall", 40f, r => z = r);
                    holdGrab = false;
                    if (z != null)
                    {
                        Check("a zombie goes up a wall after a scout who hangs there, the way the user chose, as fast as a scout who climbs that way (17)", z.HoldAt >= 0f && hurries > hands * 1.7f && Mathf.Abs(z.Speed / hurries - 1f) < 0.1f,
                            $"{z.Speed:0.00} m/s; a scout that way {hurries:0.00} m/s{scoutsGrabs}; a scout the usual way {hands:0.00} m/s; {z}");
                        BiteThere("a wall", z, usual);
                    }
                }
                if (ZombiePart("zwalldown"))
                {
                    Say("Zombie on a wall", "the scout hangs below it");
                    yield return OnTheFace(ground + new Vector3(ZombieWallFace, 4.5f, 1f), Vector3.left);
                    Vector3 hold = ground + new Vector3(ZombieWallFace, 12.5f, 1.3f);
                    ZombieSeen z = null;
                    float put = 0f, hung = 0f, from = 0f, off = 0f;
                    bool hangs = false;
                    Vector3? held = null;
                    yield return ZombieComes(ground + new Vector3(2f, 0f, 1f), zombie =>
                    {
                        Still();
                        holdGrab = true;
                        if (local.data.isClimbing)
                        {
                            // (Hanging still a scout slowly slips down, as far as the floor by now.)
                            held ??= local.data.climbPos;
                            local.data.climbPos = held.Value;
                        }
                        Character him = zombie.character;
                        if (put == 0f && zombie.currentState == MushroomZombie.State.Chasing)
                        {
                            // (Put there by the test, 8 m over the scout.)
                            put = Time.time;
                            him.photonView.RPC("WarpPlayerRPC", RpcTarget.All, hold + Vector3.left * 0.6f, false);
                        }
                        else if (put > 0f && !hangs && Time.time > put + 0.1f && !him.warping)
                        {
                            // (It takes hold right where it is; in the air it had the jump key down, and would let go again at once.)
                            hangs = true;
                            hung = Time.time;
                            from = him.Center.y - local.Center.y;
                            him.input.jumpWasPressed = false;
                            him.refs.ragdoll.HaltBodyVelocity();
                            him.photonView.RPC("StartClimbRpc", RpcTarget.All, new Vector3(hold.x, him.Center.y, him.Center.z), Vector3.left);
                        }
                        else if (hangs && !him.data.isClimbing && him.data.fallSeconds <= 0f)
                        {
                            off += Time.deltaTime;
                        }
                    }, c => hangs && c.data.isClimbing, High, "zombie-climb-wall-down", 20f, r => z = r);
                    holdGrab = false;
                    if (z != null)
                    {
                        Check("a zombie on a wall climbs down to a scout who hangs below it, and bites them there (17)", hangs && z.Bitten && z.BittenAt - hung < 6f && off < 0.1f && z.ScoutHung && z.ZombieHung && z.ScoutFell > 1f && z.ZombieFell > 1f,
                            $"{z.BittenAt - hung:0.0} s after it took hold {from:0.0} m over them (they hang {(held.HasValue ? $"{held.Value.y - ground.y:0.0} m up" : "nowhere")}), off the wall for {off:0.00} s of it; {z}{z.Went}");
                    }
                }
                if (ZombiePart("zover"))
                {
                    Say("Zombie on a wall", "the scout stands on top");
                    Vector3 comes = ground + new Vector3(2f, 0f, 1f);
                    for (float edge = 0.6f; edge > 0.1f; edge -= 0.15f)
                    {
                        yield return Stand(ground + new Vector3(ZombieWallFace + edge, ZombieWallHigh, 1f));
                        if (HelperFunctions.LineCheck(comes + Vector3.up * 2f, local.Center + Vector3.down * 0.2f, HelperFunctions.LayerType.TerrainMap).transform == null)
                        {
                            // (Where it sees them from down there.)
                            break;
                        }
                    }
                    ZombieSeen z = null;
                    bool back = false;
                    yield return ZombieComes(comes, zombie =>
                    {
                        Still();
                        if (!back && zombie.currentState == MushroomZombie.State.Chasing)
                        {
                            // (Seen at the edge; then they step back from it.)
                            back = true;
                            local.photonView.RPC("WarpPlayerRPC", RpcTarget.All, ground + new Vector3(ZombieWallFace + 3.2f, ZombieWallHigh + 1.1f, 1f), false);
                        }
                    }, c => c.Center.y > ground.y + 2f && c.Center.y < ground.y + ZombieWallHigh - 1f, High, "zombie-climb-over", 40f, r => z = r);
                    if (z != null)
                    {
                        bool good = z.Bitten && z.Speed > hands * 1.7f;
                        Check("a zombie gets over the top of a wall to a scout who stands there (17)", good, $"{z.Speed:0.00} m/s; {z}{(good ? "" : z.Went)}");
                    }
                }
            }
        }
        finally
        {
            caption.Over();
            climbKeys = false;
            holdUp = holdGrab = heldGrab = pressJump = false;
            hazards.Value = saved;
            HostOptions.Invalidate();
            if (camera != null)
            {
                Destroy(camera);
            }
            if (anchor != null)
            {
                PhotonNetwork.Destroy(anchor);
            }
            if (rope != null && rope.photonView != null)
            {
                PhotonNetwork.Destroy(rope.photonView);
            }
            if (chain != null)
            {
                PhotonNetwork.Destroy(chain.GetComponent<PhotonView>());
            }
            foreach (GameObject block in stage)
            {
                Destroy(block);
            }
            local.data.lookValues = look;
            Protect(true);
        }
        local.refs.climbing.StopAnyClimbing();
        local.photonView.RPC("WarpPlayerRPC", RpcTarget.All, home + Vector3.up, false);
        yield return new WaitForSeconds(1f);
        yield return UntilUp(local);
        try
        {
            climbKeys = true;
            if (ZombiePart("zvine", "zframes"))
            {
                yield return MapsVineWithAZombie(usual);
            }
        }
        finally
        {
            climbKeys = false;
            holdUp = false;
            keys.UnpatchSelf();
            reachStaysOn = null;
            HeldWeather.NoTornadoes = false;
            Protect(true);
        }
        yield return UntilUp(local);
        ClearStatuses(Afflictions);
    }

    /// <summary>
    /// What the Scoutmaster does once he has thrown the scout. The game draws his right hand to his target, however far off, while his
    /// reaching is played and he holds nobody: for how long it still does so after the throw, and where to that takes him.
    /// </summary>
    private IEnumerator AfterHisThrow(Scoutmaster scoutmaster, string when, float grabsWithin, float seconds, Action thrown = null, Action<float, float> done = null)
    {
        Character him = scoutmaster.character;
        for (float until = Time.time + grabsWithin; Time.time < until && him.data.grabbedPlayer == null;)
        {
            yield return null;
        }
        if (him.data.grabbedPlayer == null)
        {
            Info($"after his throw ({when})", "he grabbed nobody");
            done?.Invoke(-1f, 0f);
            yield break;
        }
        for (float until = Time.time + 8f; Time.time < until && him.data.grabbedPlayer != null;)
        {
            yield return new WaitForFixedUpdate();
        }
        thrown?.Invoke();
        Rigidbody hip = him.GetBodypartRig(BodypartType.Hip), hand = him.GetBodypartRig(BodypartType.Hand_R), shoulder = him.GetBodypartRig(BodypartType.Arm_R);
        Vector3 from = hip.position;
        float at = Time.time, pulled = 0f, last = 0f, farthest = 0f, soon = 0f, fastest = 0f, longest = 0f, tell = 0f;
        List<string> went = new List<string>();
        string before = null;
        while (Time.time - at < seconds && him != null && !him.warping)
        {
            yield return new WaitForFixedUpdate();
            float t = Time.time - at;
            bool reaching = scoutmaster.animVars.reaching, target = scoutmaster.currentTarget != null, pull = drawnAt >= Time.fixedTime - 0.001f;
            if (pull)
            {
                pulled += Time.fixedDeltaTime;
                last = t;
            }
            farthest = Mathf.Max(farthest, Vector3.Distance(hip.position, from));
            soon = t < 1.95f ? farthest : soon;
            fastest = Mathf.Max(fastest, hip.linearVelocity.magnitude);
            longest = Mathf.Max(longest, Vector3.Distance(hand.position, shoulder.position));
            AnimatorClipInfo[] clips = him.refs.animator.GetCurrentAnimatorClipInfo(0);
            string plays = clips.Length > 0 ? clips.OrderByDescending(c => c.weight).First().clip.name : "nothing";
            string now = $"{(pull ? "DRAWN" : "not drawn")} (reaching {reaching}, its key {him.data.isReaching}, target {target}), plays {plays}";
            if ((now != before || t >= tell) && went.Count < 30)
            {
                tell = t + 0.5f;
                went.Add($"{t:0.00}s {(now != before ? now : "the same")}, {hip.linearVelocity.magnitude:0.0} m/s, {Vector3.Distance(hip.position, from):0.0} m on, {Doing(him)}, the scout {Vector3.Distance(him.Center, Local.Center):0} m off");
                before = now;
            }
        }
        Info($"after his throw ({when})", $"his hand is drawn after the scout for {pulled:0.00} s (last {last:0.00} s after it, by {scoutmaster.reachForce:0} m/s²); he goes {farthest:0.0} m, at most {fastest:0.0} m/s, the hand at most {longest:0.0} m from the shoulder: {string.Join(" | ", went)}");
        done?.Invoke(pulled, soon);
    }

    /// <summary>When the test leaves his reaching on, as the game does when it is broken off (after about every second grab); and the last step of the physics in which his hand was drawn to the scout.</summary>
    private static Func<Character, bool> reachStaysOn;
    private static float drawnAt = -1f;

    private static void LeavesTheReachOn(Scoutmaster __instance)
    {
        if (reachStaysOn != null && __instance.character.data.grabbedPlayer == null && reachStaysOn(__instance.character))
        {
            __instance.animVars.reaching = true;
        }
    }

    private static void SeesThePull(Scoutmaster __instance, bool __runOriginal)
    {
        if (__runOriginal && __instance.animVars.reaching && __instance.currentTarget != null && __instance.character.data.grabbedPlayer == null)
        {
            drawnAt = Time.fixedTime;
        }
    }

    /// <summary>When he takes hold of a rope, a vine or a chain and when he lets go of it, for as long as the frames are noted.</summary>
    private static IEnumerator HisChanges(Character him, List<float> changes, FrameNotes notes)
    {
        bool before = false;
        while (notes != null && him != null)
        {
            bool now = him.data.isRopeClimbing || him.data.isVineClimbing;
            if (now != before)
            {
                changes.Add(Time.realtimeSinceStartup);
                before = now;
            }
            yield return null;
        }
    }

    /// <summary>Three of them, to a scout on the ledge: nothing but the rope leads up there.</summary>
    private IEnumerator ThreeZombies(Vector3 ground, Vector3 top, float length, Func<Vector3, IEnumerator> stand, Action<string, string> say)
    {
        say("Three zombies, one rope", "the scout stands on the ledge");
        yield return stand(top + new Vector3(2.1f, 0f, 2.1f));
        List<MushroomZombie> three = new List<MushroomZombie>();
        for (int i = 0; i < 3; i++)
        {
            three.Add(ZombieAt(ground + new Vector3(-6f + i * 1.8f, 0f, 9f), top));
        }
        List<MushroomZombieBiteCollider> teeth = three.Select(t => t.GetComponentInChildren<MushroomZombieBiteCollider>(true)).ToList();
        yield return new WaitForSeconds(1.6f);
        three.ForEach(t => t.WakeUpFromSleep());
        float began = Time.time, closest = float.MaxValue, first = -1f, last = -1f;
        int most = 0;
        HashSet<MushroomZombie> up = new HashSet<MushroomZombie>(), took = new HashSet<MushroomZombie>();
        bool shot = false;
        List<string>[] went = { new List<string>(), new List<string>(), new List<string>() };
        int hops = ZombieClimbs.Hops, fell = 0;
        float tell = 0f, put = 0f;
        while (Time.time - began < 60f && up.Count < 3)
        {
            // (Seen at the edge by all three; then they step back from it. Off the ledge they are put back: on the floor nobody would need the rope.)
            bool off = Local.Center.y < top.y - 0.5f && Time.time > put + 2f;
            if (off || put == 0f && three.All(t => t == null || t.currentState == MushroomZombie.State.Chasing))
            {
                put = Time.time;
                fell += off ? 1 : 0;
                Local.photonView.RPC("WarpPlayerRPC", RpcTarget.All, top + new Vector3(-0.5f, 1.1f, -0.6f), false);
            }
            if (Time.time - began >= tell)
            {
                for (int i = 0; i < 3; i++)
                {
                    if (three[i] != null && !up.Contains(three[i]))
                    {
                        went[i].Add($"{tell:0}s {three[i].currentState}, {Doing(three[i].character)}, {three[i].character.Center.y - ground.y:0.0} m up");
                    }
                }
                tell += 1f;
            }
            // (Nobody is bitten here, and one who has got up there makes room for the next.)
            teeth.Where(t => t != null).ToList().ForEach(t => t.lastBitLocalCharacter = Time.time);
            yield return null;
            List<MushroomZombie> on = three.Where(t => t != null && t.character.data.isRopeClimbing).ToList();
            took.UnionWith(on);
            most = Mathf.Max(most, on.Count);
            foreach (MushroomZombie a in on)
            {
                foreach (MushroomZombie b in on.Where(b => b != a))
                {
                    closest = Mathf.Min(closest, Mathf.Abs(a.character.data.ropePercent - b.character.data.ropePercent) * length);
                }
            }
            if (!shot && on.Count >= 2)
            {
                shot = true;
                Screenshot("zombie-climb-three");
            }
            foreach (MushroomZombie t in three.Where(t => t != null && !up.Contains(t) && t.character.Center.y > top.y + 0.3f && t.character.data.isGrounded).ToList())
            {
                up.Add(t);
                last = Time.time - began;
                first = first < 0f ? last : first;
                PhotonNetwork.Destroy(t.gameObject);
            }
        }
        Check("three zombies climb the one rope to a scout on a ledge that nothing else leads to, get up onto it, and keep apart on the rope (17)", up.Count == 3 && took.Count == 3 && closest > 0.9f,
            $"{took.Count} of 3 took the rope (at most {most} at once, {(closest == float.MaxValue ? "never two" : $"{closest:0.0} m apart at the closest")}); {up.Count} got up onto the ledge, the first after {first:0.0} s, the last after {last:0.0} s; {ZombieClimbs.Hops - hops} hop(s) over the edge; the scout off the ledge {fell} time(s)"
            + string.Join("", three.Select((t, i) => up.Contains(t) ? "" : $" || number {i + 1}: {(t == null ? "gone; " : "")}" + string.Join(" | ", went[i]))));
        foreach (MushroomZombie t in three.Where(t => t != null))
        {
            PhotonNetwork.Destroy(t.gameObject);
        }
        yield return UntilUp(Local);
    }

    /// <summary>How long every frame took, by the real clock.</summary>
    private sealed class FrameNotes : MonoBehaviour
    {
        private readonly List<(float at, float ms)> frames = new List<(float at, float ms)>(8000);

        private void Update() => frames.Add((Time.realtimeSinceStartup, Time.unscaledDeltaTime * 1000f));

        /// <summary>The longest frames within so long before and after a moment, and what they last as a rule there.</summary>
        internal string Around(float moment, float before, float after)
        {
            (float at, float ms)[] there = frames.Where(f => f.at > moment - before && f.at <= moment + after).ToArray();
            return moment < 0f || there.Length < 5 ? "not seen"
                : $"{string.Join(", ", there.OrderByDescending(f => f.ms).Take(3).Select(f => $"{f.ms:0} ms at {f.at - moment:+0.00;-0.00} s"))} (as a rule {there.OrderBy(f => f.ms).ElementAt(there.Length / 2).ms:0.0} ms)";
        }

        internal float Longest(float moment, float before, float after) => frames.Where(f => f.at > moment - before && f.at <= moment + after).Select(f => f.ms).DefaultIfEmpty(0f).Max();
    }

    /// <summary>
    /// Whether the game stands still for a moment as a zombie takes hold of it, climbs and bites: three times with no picture taken, once
    /// with four the way the test took them so far, and once with four as it takes them now.
    /// </summary>
    private IEnumerator FramesAsItClimbs(string what, JungleVine vine, float high, Vector3 from)
    {
        Character local = Local;
        FrameNotes notes = new GameObject("UltimateAscentTestFrames").AddComponent<FrameNotes>();
        List<string> said = new List<string>();
        float longest = 0f;
        try
        {
            for (int round = 0; round < 5; round++)
            {
                bool pictures = round > 2;
                yield return HangOnto(vine.GetPosition(high) + Vector3.down, () => vine.Interact(local), () => local.data.isVineClimbing);
                ZombieSeen z = null;
                MushroomZombie comes = null;
                if (pictures)
                {
                    StartCoroutine(PicturesOnce(() => comes != null && comes.character.data.isVineClimbing, round == 3 ? "zombie-frames-old" : "zombie-frames-new", 4, 30f, round == 3));
                }
                yield return ZombieComes(from, zombie =>
                {
                    comes = zombie;
                    local.data.currentStamina = 1f;
                    if (local.data.isVineClimbing)
                    {
                        local.refs.vineClimbing.attachVel = 0f;
                        local.data.vinePercent = high;
                    }
                }, c => c.data.isVineClimbing, c => c.data.vinePercent * vine.totalLength, null, 30f, r => z = r);
                if (z == null)
                {
                    continue;
                }
                said.Add($"{(round == 3 ? "with four pictures as they were taken so far" : round == 4 ? "with four pictures as they are taken now" : $"no pictures, round {round + 1}")}: as it takes hold {notes.Around(z.HoldReal, 0.3f, 1.2f)}; as it bites {notes.Around(z.BittenReal, 0.1f, 0.6f)}");
                if (!pictures)
                {
                    longest = Mathf.Max(longest, notes.Longest(z.HoldReal, 0.3f, 1.2f), notes.Longest(z.BittenReal, 0.1f, 0.6f));
                }
            }
        }
        finally
        {
            Destroy(notes.gameObject);
        }
        Check($"nothing holds the game up as a zombie takes hold of {what}, climbs it and bites", said.Count == 5 && longest < 60f, string.Join(" | ", said));
    }

    /// <summary>
    /// A vine or a chain: the scout climbs it from low on up (how fast, how the arms go), then hangs high up on it as a zombie comes for
    /// them. The camera goes along with whoever climbs, from that side.
    /// </summary>
    private IEnumerator OnAVine(string what, JungleVine vine, float low, float high, Vector3 from, ZombieSeen usual, string picture, Vector3 side, Action<Character, Vector3, Material> along, Action overview, bool withAZombie)
    {
        Character local = Local;
        float Along(Character c) => c.data.vinePercent * vine.totalLength;
        bool On() => local.data.isVineClimbing;
        void Keep(float percent)
        {
            local.data.currentStamina = 1f;
            local.data.extraStamina = 0f;
            if (local.data.isVineClimbing)
            {
                local.refs.vineClimbing.attachVel = 0f;
                local.data.vinePercent = percent;
            }
        }
        float towards = Mathf.Sign(high - low), scouts = 0f;
        Arms arms = new Arms();
        along(local, side, null);
        yield return HangOnto(vine.GetPosition(low) + Vector3.down, () => vine.Interact(local), On);
        for (float until = Time.time + 0.8f; Time.time < until;)
        {
            Keep(low);
            yield return null;
        }
        // (W goes the way the scout looks.)
        Vector3 there = Vector3.ProjectOnPlane(vine.GetPosition(low + towards * 0.05f) - vine.GetPosition(low), Vector3.up).normalized;
        local.data.lookValues = HelperFunctions.DirectionToLook(there);
        yield return null;
        yield return null;
        float began = Time.time;
        StartCoroutine(PicturesOnce(() => local.data.isVineClimbing && Time.time - began > 0.9f, $"scout-{picture}", 3, 3f));
        yield return ScoutClimbs(Along, On, 2f, arms, v => scouts = v);
        scoutsOnAVine = arms;
        Info($"a scout on {what}", $"{scouts:0.00} m/s; {arms}");
        overview();
        if (!withAZombie)
        {
            yield break;
        }
        yield return HangOnto(vine.GetPosition(high) + Vector3.down, () => vine.Interact(local), On);
        ZombieSeen z = null;
        MushroomZombie comes = null;
        float tookAt = 0f;
        StartCoroutine(PicturesOnce(() => comes != null && comes.character.data.isVineClimbing && Time.time - tookAt > 0.7f, $"zombie-{picture}-arms", 4, 40f));
        yield return ZombieComes(from, zombie =>
        {
            Keep(high);
            if (comes == null && zombie.character.data.isVineClimbing)
            {
                comes = zombie;
                tookAt = Time.time;
                along(zombie.character, side * 1.1f + Vector3.up, null);
            }
        }, c => c.data.isVineClimbing, Along, $"zombie-climb-{picture}", 40f, r => z = r);
        if (z != null && z.HoldAt < 0f)
        {
            Info($"the zombie's way to {what}", z.Went);
        }
        BitesThere(what, z, usual, scouts, arms);
        overview();
    }

    /// <summary>
    /// The second place's own vines (the jungle's, the roots'): one that can be taken from the ground, the scout hanging high up on it, and
    /// a zombie on level ground near its low end.
    /// </summary>
    private IEnumerator MapsVineWithAZombie(ZombieSeen usual)
    {
        Character local = Local;
        MapHandler.JumpToSegment(Segment.Tropics);
        yield return new WaitForSeconds(6f);
        int mask = HelperFunctions.terrainMapMask;
        List<JungleVine> vines = FindObjectsByType<JungleVine>(FindObjectsSortMode.None)
            .Where(v => v != null && v.colliderType == JungleVine.ColliderType.Capsule && v.colliderRoot != null && v.colliderRoot.transform.childCount >= 48 && v.totalLength > 8f).ToList();
        bool Level(Vector3 at) => Enumerable.Range(0, 8).All(i => Physics.Raycast(at + Quaternion.Euler(0f, i * 45f, 0f) * Vector3.forward * 1.3f + Vector3.up * 1.5f, Vector3.down, out RaycastHit ground, 2.4f, mask, QueryTriggerInteraction.Ignore) && ground.normal.y > 0.7f);
        int fromGround = 0, tried = 0;
        JungleVine chosen = null;
        int low = 0, high = 0;
        Vector3 spot = default;
        foreach (JungleVine v in vines.OrderBy(v => Vector3.Distance(v.transform.position, local.Center)))
        {
            Transform links = v.colliderRoot.transform;
            float[] over = Enumerable.Range(0, links.childCount).Select(i => A17_ScoutmasterRoutes.OverGround(links.GetChild(i).position, v.transform)).ToArray();
            int[] taken = Enumerable.Range(1, links.childCount - 2).Where(i => over[i] > 0.8f && over[i] < A17_ScoutmasterRoutes.ReachUp).ToArray();
            if (taken.Length == 0)
            {
                continue;
            }
            fromGround++;
            if (chosen != null)
            {
                continue;
            }
            float each = v.totalLength / 49f;
            foreach (int l in taken)
            {
                int h = Enumerable.Range(1, links.childCount - 2).Where(i => over[i] > 4.5f && Mathf.Abs(i - l) * each > 7f && Mathf.Abs(i - l) * each < 18f && links.GetChild(i).position.y > links.GetChild(l).position.y + 2f)
                    .OrderBy(i => Mathf.Abs(i - l)).DefaultIfEmpty(-1).First();
                if (h < 0)
                {
                    continue;
                }
                tried++;
                Vector3 foot = links.GetChild(l).position + Vector3.down * over[l], scoutAt = links.GetChild(h).position + Vector3.down;
                for (int turn = 0; turn < 48 && chosen == null; turn++)
                {
                    Vector3 off = Quaternion.Euler(0f, turn % 12 * 30f, 0f) * Vector3.forward * (2.5f + turn / 12 * 1.5f);
                    if (Physics.Raycast(foot + off + Vector3.up * 2.5f, Vector3.down, out RaycastHit hit, 5f, mask, QueryTriggerInteraction.Ignore) && hit.normal.y > 0.85f && Mathf.Abs(hit.point.y - foot.y) < 1.2f && Level(hit.point)
                        && !Physics.CheckCapsule(hit.point + Vector3.up * 0.8f, hit.point + Vector3.up * 1.7f, 0.4f, mask, QueryTriggerInteraction.Ignore)
                        && !Physics.Linecast(scoutAt, hit.point + Vector3.up * 2f, mask) && !Physics.Linecast(hit.point + Vector3.up, foot + Vector3.up, mask))
                    {
                        chosen = v;
                        low = l;
                        high = h;
                        spot = hit.point;
                    }
                }
                if (chosen != null)
                {
                    break;
                }
            }
        }
        Info($"vines in the {Map.CurrentPlace}", $"{vines.Count}, {fromGround} of them can be taken from the ground, {tried} places tried" + (chosen != null ? $"; the one for the check is {chosen.name}, {chosen.totalLength:0} m long" : ""));
        if (chosen == null)
        {
            Info("the zombie on one of the map's vines is skipped", "none here with level ground at its low end and room to hang over it");
            yield break;
        }
        // Seen from the side, from where nothing is in the way of either end of the climb.
        Transform its = chosen.colliderRoot.transform;
        Vector3 lowAt = its.GetChild(low).position + Vector3.down, highAt = its.GetChild(high).position + Vector3.down, middle = (lowAt + highAt) / 2f;
        Vector3 across = Vector3.Cross(Vector3.up, Vector3.ProjectOnPlane(highAt - lowAt, Vector3.up)).normalized;
        Vector3 side = new[] { across, -across }.SelectMany(a => new[] { 5f, 4f, 3f }.Select(m => a * m + Vector3.up * 0.3f))
            .OrderByDescending(s => Enumerable.Range(0, 9).Count(i => !Physics.Linecast(Vector3.Lerp(lowAt, highAt, i / 8f), Vector3.Lerp(lowAt, highAt, i / 8f) + s, mask))).First();
        GameObject camera = WatchFrom(middle + side * 2f, middle);
        GoesAlong goes = camera.AddComponent<GoesAlong>();
        Caption caption = Caption.Show();
        caption.Title = "Zombie on a vine";
        caption.Under = $"one of the {Map.CurrentPlace}' own; first the scout climbs it, then the zombie comes";
        try
        {
            if (ZombiePart("zframes"))
            {
                yield return FramesAsItClimbs("one of the map's vines", chosen, chosen.GetPercentFromSegmentIndex(high), spot);
            }
            if (!ZombiePart("zvine"))
            {
                yield break;
            }
            yield return OnAVine("one of the map's vines", chosen, chosen.GetPercentFromSegmentIndex(low), chosen.GetPercentFromSegmentIndex(high), spot, usual, "vine", side,
                (who, from, _) => { goes.Who = who; goes.From = from; }, () => goes.Who = null, true);
        }
        finally
        {
            caption.Over();
            Destroy(camera);
        }
    }
}
