using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using Photon.Pun;
using UltimateAscent.Core;
using UnityEngine;

namespace UltimateAscent.Features;

/// <summary>
/// Ascent 17 (the user's, 2026-12-25): a zombie is at home on whatever a scout climbs. Every zombie, a scout who turned into one too;
/// only those True Final Ascent's weathers bring stay as they are.
/// <list type="bullet">
/// <item>Once on its feet it goes after a scout at once (the game: it looks about for two seconds first).</item>
/// <item>It climbs ropes, vines and chains after them (ZombieHolds.cs).</item>
/// <item>Up a wall it goes the way of a scout in a hurry: it lets go right after each grab and, while the pull of it still carries it,
/// grabs higher up.</item>
/// <item>It bites whoever it gets close enough to as it climbs, too (the game: only from the ground). It is the usual bite, and both let
/// go of what they hold and fall.</item>
/// </list>
/// A zombie is steered by the game that owns it (the host's); what it does goes out by the game's own messages.
/// </summary>
internal static partial class ZombieClimbs
{
    /// <summary>
    /// The way up a wall (the user picked it out of ten, 2026-12-26): it looks up so far (degrees) and lets go so long (s) after each
    /// grab, to grab higher up: twice as fast as hand over hand, on a level wall 2.1 m/s to 1.1. With 0 s it climbs on
    /// hand over hand, as in the game.
    /// </summary>
    internal const float LooksUp = 30f, LetsGoAfter = 0.2f;

    /// <summary>A scout at least so much higher (m) is gone after that way; nearer their height it climbs on hand over hand.</summary>
    private const float HurriesBelow = 1.2f;

    /// <summary>One who hangs there too, no further off across or up than this (m), nor further down than that, is gone for straight.</summary>
    private const float AtHand = 4f, BelowIt = 15f;

    /// <summary>How far its hands reach (the game's), what a grab gains at least (m), and how long (s) it looks for one with its hands off the wall.</summary>
    private const float Reach = 1.25f, GainsAtLeast = 0.3f, OffTheWall = 0.6f;

    /// <summary>A scout reaches from their view, which the game keeps so far (m) in front of the head: behind it, that is. A zombie does the same.</summary>
    private const float ViewInFront = -0.5f;

    /// <summary>It leans at most so far (degrees) to a scout's side as it grabs higher up.</summary>
    private const float Leans = 50f;

    /// <summary>Its teeth are higher up than its middle: to a scout beside or under it, it goes on to so far (m) under them.</summary>
    private const float BitesFromUnder = 0.45f;

    /// <summary>Only on its feet for so long (s) it is done with a climb; with no ground under its middle, for so long: a foot on the edge it is getting over is not standing up there.</summary>
    private const float Stood = 0.3f, StoodOnAnEdge = 1.5f;

    /// <summary>
    /// Up over the edge of what it has climbed it gets with a hop, as the game's own zombies do: with the edge no higher than its middle
    /// (and so much, m) and no lower under it than that (its feet are over it then). It is on its way up there for so long (s).
    /// </summary>
    private const float EdgeOver = 0.15f, EdgeUnder = 1f, HopLasts = 0.7f;

    /// <summary>Ground no steeper than this (its normal's height) is stood on, not climbed.</summary>
    private const float Level = 0.64f;

    /// <summary>So long (s) no higher up (by so much, m), and it leaves off what it does there: letting go to grab higher up, or holding on to an edge.</summary>
    private const float NoHigher = 0.8f, HigherBy = 0.25f;

    /// <summary>It snaps at a scout this near (m, from middle to middle) as it climbs, for so long (s), and then not for so long.</summary>
    internal const float SnapsWithin = 1.9f;
    private const float SnapSeconds = 1f, BetweenSnaps = 0.5f;

    private sealed class Hunt
    {
        /// <summary>The rope, vine or chain it goes to or hangs on, and where along it it means to take it.</summary>
        internal Hold Hold;
        internal int Place;
        internal bool OnIt;
        internal float LookAgain, SteeredAt, ReachUntil;

        /// <summary>On its way there: the nearest it has got, and when; and whether another one is in its way.</summary>
        internal float Nearest, NearerAt;
        internal bool Waits;

        /// <summary>On it: where along it it was when it last got on, and when; where along it it wants to be; and when its body was last where its hands are.</summary>
        internal float Along, MovedAt, Goal, GoalAgain, FreeAt;

        /// <summary>Those it found no way by, until when it leaves them alone.</summary>
        internal readonly Dictionary<Component, float> LeftAlone = new Dictionary<Component, float>();

        /// <summary>On a wall: when its hands last let go to grab higher up, and how the wall faces (or did where it last held on, on this climb).</summary>
        internal float LetGoAt = -10f;
        internal Vector3 Wall;

        /// <summary>It climbs, or has since it last stood on the ground; the highest it has got on that climb, and when; and when it last hopped up over an edge, and which way.</summary>
        internal bool Climbed;
        internal float Highest, HigherAt, HoppedAt = -10f;
        internal Vector3 HopsTo;

        /// <summary>It is snapping at a scout as it climbs, since when, and from when on it may again.</summary>
        internal bool Snaps;
        internal float SnapsSince, SnapsAgain;
    }

    private static readonly Dictionary<MushroomZombie, Hunt> hunts = new Dictionary<MushroomZombie, Hunt>();

    /// <summary>For the tests: another way up a wall for single zombies (looks up, lets go after); and how often each thing was done.</summary>
    internal static readonly Dictionary<MushroomZombie, Vector2> OtherWays = new Dictionary<MushroomZombie, Vector2>();
    internal static int Grabs, Snapped, Taken, Bites, Touched, Hops;

    private static bool On => Rules.Enabled(Lvl.Hazards);

    internal static bool Ours(MushroomZombie zombie) => On && zombie != null && zombie.character != null && !Compat.Tfa.Tagged(zombie.photonView);

    internal static void Reset()
    {
        hunts.Clear();
        OtherWays.Clear();
        ForgetHolds();
    }

    private static Hunt Of(MushroomZombie zombie)
    {
        if (!hunts.TryGetValue(zombie, out Hunt hunt))
        {
            if (hunts.Count >= 40)
            {
                foreach (MushroomZombie gone in hunts.Keys.Where(z => z == null).ToList())
                {
                    hunts.Remove(gone);
                }
            }
            hunts[zombie] = hunt = new Hunt();
        }
        return hunt;
    }

    /// <summary>Up on its feet, the game's zombie looks about for two seconds before it so much as looks for a scout.</summary>
    [HarmonyPatch(typeof(MushroomZombie), nameof(MushroomZombie.DoIdle))]
    private static class NoLookingAbout
    {
        private const float LooksAbout = 2f;

        private static void Prefix(MushroomZombie __instance)
        {
            if (__instance.idledFor <= LooksAbout && Ours(__instance))
            {
                __instance.idledFor = LooksAbout + 0.01f;
            }
        }
    }

    [HarmonyPatch(typeof(MushroomZombie), nameof(MushroomZombie.Chase))]
    private static class ClimbsAfterThem
    {
        private static bool Prefix(MushroomZombie __instance, bool __runOriginal)
        {
            if (!__runOriginal || !Ours(__instance))
            {
                return __runOriginal;
            }
            Hunt hunt = Of(__instance);
            bool climbs = Climbs(__instance, hunt);
            SnapAt(__instance, hunt);
            return !climbs;
        }
    }

    /// <summary>It is steered along a rope, a vine, a chain or a wall this frame (else the game's own chase goes on).</summary>
    private static bool Climbs(MushroomZombie zombie, Hunt hunt)
    {
        CharacterData data = zombie.character.data;
        float high = zombie.character.Center.y;
        bool climbed = data.isClimbingAnything || hunt.Climbed && data.groundedFor < (data.groundedFor < Stood || GroundUnder(zombie.character) ? Stood : StoodOnAnEdge);
        if (climbed && !hunt.Climbed)
        {
            hunt.Wall = Vector3.zero;
        }
        if (climbed && (!hunt.Climbed || high > hunt.Highest + HigherBy || high < hunt.Highest - 1f))
        {
            hunt.Highest = high;
            hunt.HigherAt = Time.time;
        }
        hunt.Climbed = climbed;
        return ByAHold(zombie, hunt) || UpAWall(zombie, hunt);
    }

    private static bool UpAWall(MushroomZombie zombie, Hunt hunt)
    {
        Character him = zombie.character, scout = zombie.currentTarget;
        CharacterData data = him.data;
        Vector2 how = OtherWays.Count > 0 && OtherWays.TryGetValue(zombie, out Vector2 other) ? other : new Vector2(LooksUp, LetsGoAfter);
        if (!data.isClimbing)
        {
            if (!hunt.Climbed)
            {
                return false;
            }
            if (Time.time - hunt.LetGoAt < OffTheWall)
            {
                GrabHigher(him, Upwards(him, scout, hunt.Wall, how.x));
                return true;
            }
            // In the air off a climb: on at them, up over an edge, or onto the wall again to one who is not below. (That high over the
            // ground the game has a zombie press the jump key, which lets go of a wall at once: from the top of a rope it slid back down
            // the ledge.)
            zombie.LookAt(scout.Head);
            him.input.movementInput = Vector2.up;
            data.currentStamina = 1f;
            if (!HopsUp(hunt, him, scout))
            {
                TakesTheWall(hunt, him, scout);
            }
            return true;
        }
        hunt.Wall = data.climbNormal;
        data.currentStamina = 1f;
        zombie.SetSprint(false);
        Vector3 way = scout.Center - him.Center;
        bool stays = Time.time - hunt.HigherAt > NoHigher;
        bool beside = way.y < HurriesBelow && way.y > -BelowIt && HelperFunctions.FlatDistance(scout.Center, him.Center) < AtHand && HangsOnSomething(scout);
        if (stays && !beside && way.y > 0f && EdgeBefore(hunt, him, scout) != Vector3.zero)
        {
            // Holding on to the edge itself.
            him.refs.climbing.StopClimbing();
            HopsUp(hunt, him, scout);
            return true;
        }
        if (way.y < HurriesBelow)
        {
            bool seen = InTheOpen(him, scout);
            if (seen && beside)
            {
                zombie.LookAt(scout.Head);
                him.input.movementInput = Beside(way + Vector3.down * BitesFromUnder, hunt.Wall);
            }
            else if (seen && way.y < 0f)
            {
                // (As in the game: a jump down to them.)
                him.refs.climbing.StopClimbing();
            }
            else
            {
                zombie.ClimbTowards(scout.Head, 1f);
            }
            return true;
        }
        zombie.ClimbTowards(scout.Head, 1f);
        if (how.y <= 0f)
        {
            return true;
        }
        Vector3 up = Upwards(him, scout, hunt.Wall, how.x);
        data.lookValues = HelperFunctions.DirectionToLook(up);
        if (!stays && data.sinceStartClimb >= how.y && Hands(him, up, out RaycastHit above) && above.point.y > data.climbPos.y + GainsAtLeast)
        {
            him.refs.climbing.StopClimbing();
            hunt.LetGoAt = Time.time;
        }
        return true;
    }

    /// <summary>Its hands off the wall: on up it by the pull of the last grab, until they may take hold again (the game: after 0.2 s).</summary>
    private static void GrabHigher(Character him, Vector3 up)
    {
        him.data.lookValues = HelperFunctions.DirectionToLook(up);
        him.input.movementInput = Vector2.up;
        him.data.currentStamina = 1f;
        if (!him.refs.climbing.CanClimb())
        {
            return;
        }
        if (Hands(him, up, out RaycastHit hold))
        {
            Grabs++;
            him.refs.view.RPC("StartClimbRpc", RpcTarget.All, hold.point, hold.normal);
        }
        else
        {
            him.refs.climbing.TryClimb();
        }
    }

    /// <summary>
    /// Up over the edge in front of it with a hop: it is on its way up there. (A climb ends at the edge with the legs still under it; it
    /// grabbed at the same spot again and again, for seconds: the user saw it coming, 2026-12-26.)
    /// </summary>
    private static bool HopsUp(Hunt hunt, Character him, Character scout)
    {
        if (Time.time - hunt.HoppedAt > HopLasts)
        {
            Vector3 over = scout.Center.y < him.Center.y - 0.5f ? Vector3.zero : EdgeBefore(hunt, him, scout);
            if (over == Vector3.zero)
            {
                return false;
            }
            hunt.HoppedAt = Time.time;
            hunt.HopsTo = over;
            if (him.data.sinceJump > HopLasts)
            {
                // (Else it has just jumped, off the end of a rope, and that carries it over.)
                Hops++;
                A17_ScoutmasterRoutes.JumpLikeAScout(him);
                him.refs.view.RPC("JumpRpc", RpcTarget.All, false);
            }
        }
        him.data.lookValues = HelperFunctions.DirectionToLook(hunt.HopsTo);
        return true;
    }

    /// <summary>Which way over the top of what it climbs: straight at the scout or, with them off to a side, over the wall it held last; none if it is not up at an edge.</summary>
    private static Vector3 EdgeBefore(Hunt hunt, Character him, Character scout)
    {
        Vector3 toward = Vector3.ProjectOnPlane(scout.Center - him.Center, Vector3.up).normalized;
        if (AtAnEdge(him, toward))
        {
            return toward;
        }
        toward = Vector3.ProjectOnPlane(-hunt.Wall, Vector3.up).normalized;
        return AtAnEdge(him, toward) ? toward : Vector3.zero;
    }

    private static bool GroundUnder(Character him) => Physics.Raycast(him.Center, Vector3.down, 1.6f, HelperFunctions.terrainMapMask, QueryTriggerInteraction.Ignore);

    /// <summary>
    /// In front of it that way is the top of what it climbs: ground to stand on about as high as its middle or a little lower, room over
    /// it, and a step up to it (up there already, it hopped once more, right over the scout).
    /// </summary>
    private static bool AtAnEdge(Character him, Vector3 toward)
    {
        const QueryTriggerInteraction solid = QueryTriggerInteraction.Ignore;
        int mask = HelperFunctions.terrainMapMask;
        Vector3 me = him.Center, over = me + Vector3.up * 1.2f;
        if (toward == Vector3.zero || Physics.Linecast(me, over, mask, solid))
        {
            return false;
        }
        for (float on = 0.6f; on < 1.5f; on += 0.4f)
        {
            Vector3 there = over + toward * on;
            if (Physics.Linecast(over, there, mask, solid))
            {
                return false;
            }
            if (Physics.Raycast(there, Vector3.down, out RaycastHit top, 1.2f + EdgeUnder, mask, solid) && top.normal.y > Level)
            {
                return top.point.y < me.y + EdgeOver && (!Physics.Raycast(me, Vector3.down, out RaycastHit under, 1.3f, mask, solid) || under.normal.y < Level
                    || Physics.Raycast(under.point + Vector3.up * 0.3f, toward, out RaycastHit step, on + 0.2f, mask, solid) && step.normal.y < Level);
            }
        }
        return false;
    }

    /// <summary>
    /// Onto the wall right in front of it (the scout's way, or where it held on last), to a scout who is not below: at its middle or,
    /// hanging over the edge it wants to get up on, further down. Off a rope, a vine or a chain it takes it at once, without the moment
    /// (0.2 s) the game has everybody wait.
    /// </summary>
    private static bool TakesTheWall(Hunt hunt, Character him, Character scout, bool offAHold = false)
    {
        Vector3 me = him.Center;
        if (scout.Center.y < me.y - 0.5f || !offAHold && !him.refs.climbing.CanClimb())
        {
            return false;
        }
        for (int i = 0; i < 6; i++)
        {
            Vector3 toward = Vector3.ProjectOnPlane(i < 3 ? scout.Center - me : -hunt.Wall, Vector3.up).normalized;
            Vector3 from = me + Vector3.down * (0.4f * (i % 3));
            RaycastHit face = HelperFunctions.LineCheck(from, from + toward * Reach, HelperFunctions.LayerType.TerrainMap);
            if (face.transform && him.refs.climbing.AcceptableGrabAngle(face.normal, face.collider))
            {
                him.refs.view.RPC("StartClimbRpc", RpcTarget.All, face.point, face.normal);
                return true;
            }
        }
        return false;
    }

    /// <summary>What to hold (as a scout's keys) to climb straight at one beside it.</summary>
    private static Vector2 Beside(Vector3 way, Vector3 wall)
    {
        Vector3 up = Vector3.ProjectOnPlane(Vector3.up, wall).normalized;
        float over = Vector3.Dot(way, up), right = -Vector3.Dot(way, Vector3.Cross(up, wall).normalized);
        // (Down a wall it goes three times as fast, however lightly the key is held: only for one well below.)
        return Vector2.ClampMagnitude(new Vector2(Mathf.Abs(right) < 0.2f ? 0f : right, over < -0.6f ? -1f : Mathf.Max(0f, over)), 1f);
    }

    private static bool InTheOpen(Character him, Character scout) => HelperFunctions.LineCheck(him.Center, scout.Center, HelperFunctions.LayerType.TerrainMap).transform == null;

    private static bool HangsOnSomething(Character character) => character.data.isClimbingAnything || character.data.currentClimbHandle != null;

    /// <summary>Which way it reaches: at the wall and so many degrees up along it, a little to the scout's side.</summary>
    private static Vector3 Upwards(Character him, Character scout, Vector3 wall, float degrees)
    {
        Vector3 up = Vector3.ProjectOnPlane(Vector3.up, wall).normalized;
        Vector3 there = Vector3.ProjectOnPlane(scout.Head - him.Center, wall).normalized;
        if (there != Vector3.zero)
        {
            up = Vector3.RotateTowards(up, there, Leans * Mathf.Deg2Rad, 0f);
        }
        return (Mathf.Cos(degrees * Mathf.Deg2Rad) * -wall + Mathf.Sin(degrees * Mathf.Deg2Rad) * up).normalized;
    }

    /// <summary>What its hands find to hold on to that way, from where a scout's view would be.</summary>
    private static bool Hands(Character him, Vector3 way, out RaycastHit hold)
    {
        Vector3 from = him.GetCameraPos(ViewInFront), to = from + way * Reach;
        hold = default;
        for (float thick = 0f; thick <= 0.11f && !hold.transform; thick += 0.05f)
        {
            hold = HelperFunctions.LineCheck(from, to, HelperFunctions.LayerType.TerrainMap, thick);
        }
        return hold.transform && him.refs.climbing.AcceptableGrabAngle(hold.normal, hold.collider);
    }

    /// <summary>
    /// Close enough to a scout as it climbs (or in the air off a climb, until it stands on the ground again), it bites as it does when it
    /// lunges: every game lets its teeth bite while it is in that state, and the bitten scout's own game does the rest. It climbs on at
    /// them meanwhile.
    /// </summary>
    private static void SnapAt(MushroomZombie zombie, Hunt hunt)
    {
        Character him = zombie.character;
        if (zombie.currentState != MushroomZombie.State.Chasing || Time.time < hunt.SnapsAgain || !hunt.Climbed)
        {
            return;
        }
        foreach (Character scout in Character.AllCharacters)
        {
            if (scout != null && zombie.TargetIsValid(scout) && Vector3.Distance(scout.Center, him.Center) < SnapsWithin && InTheOpen(him, scout))
            {
                Snapped++;
                hunt.Snaps = true;
                hunt.SnapsSince = Time.time;
                zombie.timeSpentLunging = 0f;
                zombie.currentState = MushroomZombie.State.Lunging;
                return;
            }
        }
    }

    [HarmonyPatch(typeof(MushroomZombie), nameof(MushroomZombie.DoLunging))]
    private static class SnapsAsItClimbs
    {
        private static bool Prefix(MushroomZombie __instance, bool __runOriginal)
        {
            if (!__runOriginal || !hunts.TryGetValue(__instance, out Hunt hunt) || !hunt.Snaps)
            {
                return __runOriginal;
            }
            if (__instance.character.data.fallSeconds > 0f)
            {
                // It has bitten a scout of another player's (the host's own scout brings it down by himself): down it goes, as after every bite.
                hunt.Snaps = false;
                __instance.TestCharacterFell(__instance.character, 0f);
                return false;
            }
            if (__instance.currentTarget != null && Ours(__instance) && Time.time - hunt.SnapsSince < SnapSeconds && Climbs(__instance, hunt))
            {
                return false;
            }
            // Nobody there any more: on after them.
            hunt.Snaps = false;
            hunt.SnapsAgain = Time.time + BetweenSnaps;
            __instance.currentState = MushroomZombie.State.Chasing;
            return false;
        }
    }

    /// <summary>
    /// On the scout's own game: its teeth are in front of its face, so hanging right where a scout hangs, its head in theirs, it snapped
    /// past them for good. Whomever its head is at as it climbs, it bites.
    /// </summary>
    [HarmonyPatch(typeof(MushroomZombie), nameof(MushroomZombie.Update))]
    private static class BitesWhomItIsAt
    {
        /// <summary>From its head to the middle of any part of their body (m).</summary>
        private const float AtThem = 0.6f;

        private static void Postfix(MushroomZombie __instance)
        {
            Character him = __instance.character, scout = Character.localCharacter;
            if (__instance.currentState != MushroomZombie.State.Lunging || him == null || scout == null || !him.data.isClimbingAnything
                || Vector3.Distance(him.Head, scout.Center) > 2f || !Ours(__instance) || !__instance.TargetIsValid(scout) || !InTheOpen(him, scout))
            {
                return;
            }
            foreach (Bodypart part in scout.refs.ragdoll.partList)
            {
                if (part.colliders.Count > 0 && Vector3.Distance(him.Head, part.transform.position) < AtThem)
                {
                    MushroomZombieBiteCollider teeth = __instance.biteColliderObject.GetComponentInChildren<MushroomZombieBiteCollider>(true);
                    if (teeth != null)
                    {
                        Touched++;
                        teeth.OnTriggerEnter(part.colliders[0].Col());
                    }
                    return;
                }
            }
        }
    }

    /// <summary>On the bitten scout's own game: they let go of what they hold at once (the game: once their body has gone limp, and not of everything).</summary>
    [HarmonyPatch(typeof(MushroomZombieBiteCollider), nameof(MushroomZombieBiteCollider.OnTriggerEnter))]
    private static class BittenLetsGo
    {
        private static void Prefix(MushroomZombieBiteCollider __instance, out float __state) => __state = __instance.lastBitLocalCharacter;

        private static void Postfix(MushroomZombieBiteCollider __instance, float __state)
        {
            Character scout = Character.localCharacter;
            if (__instance.lastBitLocalCharacter == __state || scout == null || !Ours(__instance.parentZombie))
            {
                return;
            }
            Bites++;
            if (HangsOnSomething(scout))
            {
                scout.refs.climbing.StopAnyClimbing();
            }
        }
    }

    /// <summary>A zombie lets go of a rope, a vine or a chain as it is knocked down (its bite does that too), and when it has nobody to go after. (Of a wall the game lets a limp one go.)</summary>
    [HarmonyPatch(typeof(MushroomZombie), nameof(MushroomZombie.Update))]
    private static class LetsGo
    {
        /// <summary>(Not one another mod holds still, as True Final Ascent's frost does.)</summary>
        private static void Postfix(MushroomZombie __instance, bool __runOriginal)
        {
            Character him = __instance.character;
            if (!__runOriginal || him == null || !(him.data.isRopeClimbing || him.data.isVineClimbing) || !__instance.photonView.IsMine)
            {
                return;
            }
            if (him.data.fallSeconds > 0f || him.data.passedOut || Time.time - Of(__instance).SteeredAt > 0.5f)
            {
                LetGo(him);
            }
        }
    }
}
