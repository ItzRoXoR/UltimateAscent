using System.Collections.Generic;
using HarmonyLib;
using Photon.Pun;
using UltimateAscent.Core;
using UnityEngine;

namespace UltimateAscent.Features;

/// <summary>
/// Ascent 17: zombies on ropes, vines and chains, a tenth faster than a scout (up and down).
/// <list type="bullet">
/// <item>A scout who hangs on one out of its reach is followed onto it: from the ground, or from up where it is tied.</item>
/// <item>To a scout higher up, or beyond a gap, it takes one that leads near them, if that is no great way round.</item>
/// <item>Off its end it jumps, and reaches for the wall above, as the Scoutmaster does. A scout who has gone down again it drops after.</item>
/// <item>Zombies on the same one keep a body's length apart; one that would have to wait too long goes another way.</item>
/// </list>
/// The rescue helicopter's rope is left to the scouts.
/// </summary>
internal static partial class ZombieClimbs
{
    /// <summary>So many times as fast as a scout.</summary>
    internal const float Faster = 1.1f;

    /// <summary>A scout on one is gone for straight as long as they are no further up or down than this (m), over ground no further down than that.</summary>
    private const float Straight = 2.2f, StraightOver = 3.5f;

    /// <summary>A scout on their feet at least so much higher (m), or beyond a gap, is worth a way round; which ends so near them, and no further under their feet than that.</summary>
    private const float Higher = 2.5f, EndsNear = 4.5f, UnderFeet = 2f;

    /// <summary>It goes at most so far for one (m), and by one at most so many times the straight way and some (m).</summary>
    private const float GoesFor = 40f, TimesStraight = 1.6f, AndSome = 6f;

    /// <summary>It is taken from beside it: so near across (m), and so far under or over the middle of the body.</summary>
    private const float TakesAcross = 0.9f, TakesUnder = 1.3f, TakesOver = 1.7f;

    /// <summary>The last steps to it (m) it does not let itself be led off up a wall.</summary>
    private const float LastSteps = 4f;

    /// <summary>No nearer to it for so long (s): it is left alone for that long; for less if another zombie was in the way, and after having been on it.</summary>
    private const float Patience = 4f, AloneFor = 20f, AloneForLess = 5f;

    /// <summary>No further along it for so long (s): that was its end, or as far as it goes.</summary>
    private const float Stalls = 0.75f;

    /// <summary>Off its end it reaches for the wall above for so long (s).</summary>
    private const float ReachesFor = 1f;

    /// <summary>Its body is so far (m) from where its hands are: it is caught on something. It waits for it, and after so long (s) lets go.</summary>
    private const float Caught = 1.6f, CaughtFor = 1.2f;

    /// <summary>Zombies on the same one keep so far apart (m).</summary>
    private const float Apart = 1.4f;

    /// <summary>One lying on the ground is taken only where there is no better: it counts as so much further (m).</summary>
    private const float LiesUnder = 0.6f, LiesExtra = 3f;

    private const float LookEvery = 0.6f, RopesChange = 1f;

    /// <summary>A rope, vine or chain: its places from one end to the other (as the game counts them), and how high over the ground each is.</summary>
    private sealed class Hold
    {
        internal Rope Rope;
        internal JungleVine Vine;
        internal PhotonView View;
        internal Vector3[] Places;
        internal float[] Over;
        internal float Length, MeasuredAt = -100f, AroundAt = -100f;
        internal Bounds Around;

        internal Component Thing => Rope != null ? (Component)Rope : Vine;

        internal float Percent(int place) => place / (float)(Places.Length - 1);

        internal int At(float percent) => Mathf.Clamp(Mathf.RoundToInt(percent * (Places.Length - 1)), 0, Places.Length - 1);

        internal int Nearest(Vector3 to, out float off)
        {
            int nearest = 0;
            off = float.MaxValue;
            for (int i = 0; i < Places.Length; i++)
            {
                float distance = Vector3.Distance(Places[i], to);
                if (distance < off)
                {
                    off = distance;
                    nearest = i;
                }
            }
            return nearest;
        }
    }

    /// <summary>All ropes, vines and chains there are, from when each comes up (ropes and chains come and go as scouts put them up).</summary>
    private static readonly List<Component> things = new List<Component>();

    private static readonly Dictionary<Component, Hold> holds = new Dictionary<Component, Hold>();

    private static void ForgetHolds()
    {
        holds.Clear();
        things.RemoveAll(thing => thing == null);
    }

    [HarmonyPatch(typeof(JungleVine), nameof(JungleVine.Awake))]
    private static class VineComes
    {
        /// <summary>(A rope bridge is one of them too, but nothing to climb: its links are boxes.)</summary>
        private static void Postfix(JungleVine __instance)
        {
            if (__instance.colliderType == JungleVine.ColliderType.Capsule)
            {
                things.Add(__instance);
            }
        }
    }

    [HarmonyPatch(typeof(Rope), nameof(Rope.Awake))]
    private static class RopeComes
    {
        private static void Postfix(Rope __instance) => things.Add(__instance);
    }

    /// <summary>What a character hangs on: a rope, a vine or a chain, or nothing.</summary>
    private static Component Held(Character character)
        => character.data.isRopeClimbing ? character.data.heldRope : character.data.isVineClimbing ? (Component)character.data.heldVine : null;

    private static float HeldAt(Character character) => character.data.isRopeClimbing ? character.data.ropePercent : character.data.vinePercent;

    private static Hold Known(Component thing)
    {
        if (thing == null)
        {
            return null;
        }
        if (!holds.TryGetValue(thing, out Hold hold))
        {
            Rope rope = thing as Rope;
            JungleVine vine = thing as JungleVine;
            holds[thing] = hold = new Hold { Rope = rope, Vine = vine, View = rope != null ? rope.GetComponentInParent<PhotonView>() : vine.GetComponent<PhotonView>() };
        }
        return hold;
    }

    /// <summary>About where it is. (A vine or a chain stays as it was made; a rope swings.)</summary>
    private static Bounds Around(Hold hold)
    {
        if (hold.Vine != null ? hold.AroundAt >= 0f : Time.time - hold.AroundAt < RopesChange)
        {
            return hold.Around;
        }
        Bounds around = new Bounds(hold.Thing.transform.position, Vector3.zero);
        if (hold.Vine == null)
        {
            foreach (Transform segment in hold.Rope.GetRopeSegments())
            {
                around.Encapsulate(segment.position);
            }
            hold.AroundAt = Time.time;
        }
        else if (hold.Vine.colliderRoot != null && hold.Vine.colliderRoot.childCount > 0)
        {
            Transform links = hold.Vine.colliderRoot;
            for (int i = 0; i < links.childCount; i += 7)
            {
                around.Encapsulate(links.GetChild(i).position);
            }
            around.Encapsulate(links.GetChild(links.childCount - 1).position);
            hold.AroundAt = Time.time;
        }
        return hold.Around = around;
    }

    /// <summary>Its places as they are now (false: nobody can climb it).</summary>
    private static bool Measured(Hold hold)
    {
        if (hold.View == null || hold.Thing == null)
        {
            return false;
        }
        int count;
        if (hold.Vine != null)
        {
            if (hold.Places != null)
            {
                return true;
            }
            count = hold.Vine.colliderType == JungleVine.ColliderType.Capsule && hold.Vine.colliderRoot != null ? hold.Vine.colliderRoot.childCount : 0;
        }
        else
        {
            count = hold.Rope.attachmenState == Rope.ATTACHMENT.anchored && !hold.Rope.isHelicopterRope && hold.Rope.climbingAPI != null ? hold.Rope.SegmentCount : 0;
            if (hold.Places != null && hold.Places.Length == count && Time.time - hold.MeasuredAt < RopesChange)
            {
                return true;
            }
        }
        if (count < 4)
        {
            return false;
        }
        hold.MeasuredAt = Time.time;
        if (hold.Places == null || hold.Places.Length != count)
        {
            hold.Places = new Vector3[count];
            hold.Over = new float[count];
        }
        hold.Length = 0f;
        for (int i = 0; i < count; i++)
        {
            hold.Places[i] = hold.Vine != null ? hold.Vine.GetPosition(hold.Percent(i)) : hold.Rope.climbingAPI.GetPosition(hold.Percent(i));
            hold.Over[i] = A17_ScoutmasterRoutes.OverGround(hold.Places[i], hold.Thing.transform);
            hold.Length += i > 0 ? Vector3.Distance(hold.Places[i - 1], hold.Places[i]) : 0f;
        }
        return hold.Length > 0.5f;
    }

    /// <summary>It goes to one, climbs it or has just got off it this frame.</summary>
    private static bool ByAHold(MushroomZombie zombie, Hunt hunt)
    {
        Character him = zombie.character, scout = zombie.currentTarget;
        CharacterData data = him.data;
        if (data.isRopeClimbing || data.isVineClimbing)
        {
            hunt.SteeredAt = Time.time;
            AlongIt(zombie, hunt, him, scout);
            return true;
        }
        if (hunt.OnIt)
        {
            // Knocked off it, or it is gone.
            hunt.OnIt = false;
            hunt.Hold = null;
        }
        if (Time.time < hunt.ReachUntil)
        {
            if (!data.isClimbing && (!data.isGrounded || hunt.ReachUntil - Time.time > ReachesFor - 0.3f))
            {
                zombie.LookAt(scout.Head);
                him.input.movementInput = Vector2.up;
                data.currentStamina = 1f;
                if (!HopsUp(hunt, him, scout) && !A17_ScoutmasterRoutes.ReachForTheWall(him, scout))
                {
                    TakesTheWall(hunt, him, scout);
                }
                return true;
            }
            hunt.ReachUntil = 0f;
        }
        if (data.isClimbing && hunt.Hold == null)
        {
            return false;
        }
        if (Time.time >= hunt.LookAgain)
        {
            hunt.LookAgain = Time.time + LookEvery * Random.Range(0.8f, 1.2f);
            Hold before = hunt.Hold;
            hunt.Hold = WayTo(hunt, him, scout, before != null, out hunt.Place);
            if (hunt.Hold != before)
            {
                hunt.Nearest = float.MaxValue;
                hunt.NearerAt = Time.time;
                hunt.Waits = false;
            }
        }
        return hunt.Hold != null && GoesTo(zombie, hunt, him);
    }

    /// <summary>The rope, vine or chain by which to go after the scout, and where along it to take it; none if there is none, or no need for one.</summary>
    private static Hold WayTo(Hunt hunt, Character him, Character scout, bool already, out int place)
    {
        place = 0;
        Vector3 me = him.Center, them = scout.Center;
        float more = already ? 0.7f : 0f, up = them.y - me.y;
        Hold theirs = Known(Held(scout));
        if (theirs != null)
        {
            bool straight = Mathf.Abs(up) < Straight - more && A17_ScoutmasterRoutes.OverGround(them, theirs.Thing.transform) < StraightOver;
            return !straight && !Alone(hunt, theirs) && Measured(theirs) && Entry(theirs, me, theirs.At(HeldAt(scout)), out place, out _) ? theirs : null;
        }
        bool higher = up > Higher - more;
        if (!higher && !Gap(me, them))
        {
            return null;
        }
        Vector3 feet = A17_ScoutmasterRoutes.Feet(scout);
        Hold best = null;
        float shortest = TimesStraight * Vector3.Distance(me, them) + AndSome;
        for (int i = things.Count - 1; i >= 0; i--)
        {
            Component thing = things[i];
            if (thing == null)
            {
                holds.Remove(thing);
                things.RemoveAt(i);
                continue;
            }
            Hold hold = Known(thing);
            Bounds around = Around(hold);
            if (!thing.gameObject.activeInHierarchy || around.SqrDistance(them) > (EndsNear + 1f) * (EndsNear + 1f) || around.SqrDistance(me) > GoesFor * GoesFor || Alone(hunt, hold) || !Measured(hold))
            {
                continue;
            }
            int end = hold.Nearest(feet + Vector3.up, out float off);
            if (off > EndsNear + more || hold.Places[end].y < feet.y - UnderFeet || !Entry(hold, me, end, out int from, out float way))
            {
                continue;
            }
            if (higher ? hold.Places[end].y < hold.Places[from].y + 1.5f : HelperFunctions.FlatDistance(hold.Places[end], them) > HelperFunctions.FlatDistance(me, them) - 3f)
            {
                continue;
            }
            if (way + off < shortest)
            {
                shortest = way + off;
                best = hold;
                place = from;
            }
        }
        return best;
    }

    private static bool Alone(Hunt hunt, Hold hold) => hunt.LeftAlone.Count > 0 && hunt.LeftAlone.TryGetValue(hold.Thing, out float until) && Time.time < until;

    /// <summary>Where to take it: from the ground (or over an edge, from up there), by the shortest way there and along it to where it is to be left.</summary>
    private static bool Entry(Hold hold, Vector3 me, int end, out int place, out float way)
    {
        place = -1;
        way = float.MaxValue;
        float each = hold.Length / (hold.Places.Length - 1);
        for (int i = 0; i < hold.Places.Length; i++)
        {
            float there = Vector3.Distance(me, hold.Places[i]);
            if (there > GoesFor || hold.Over[i] > A17_ScoutmasterRoutes.ReachUp && !OverAnEdge(hold.Places[i], me))
            {
                continue;
            }
            float all = there + Mathf.Abs(i - end) * each + (hold.Over[i] < LiesUnder ? LiesExtra : 0f);
            if (all < way)
            {
                way = all;
                place = i;
            }
        }
        return place >= 0;
    }

    /// <summary>It hangs down beside where the zombie is, close enough to an edge to be taken from up there.</summary>
    private static bool OverAnEdge(Vector3 at, Vector3 me)
    {
        float over = at.y - me.y;
        if (over < -TakesUnder || over > TakesOver)
        {
            return false;
        }
        Vector3 back = me - at;
        back.y = 0f;
        return Physics.Raycast(at + Vector3.ClampMagnitude(back, TakesAcross - 0.1f) + Vector3.up * 0.5f, Vector3.down, out RaycastHit ground, 2.2f, HelperFunctions.terrainMapMask, QueryTriggerInteraction.Ignore)
            && ground.normal.y > 0.6f;
    }

    /// <summary>No ground between the two for a while: it would fall there.</summary>
    private static bool Gap(Vector3 me, Vector3 them)
    {
        Vector3 across = them - me;
        across.y = 0f;
        float far = across.magnitude;
        across /= Mathf.Max(far, 0.01f);
        for (float at = 2.5f; at < Mathf.Min(far - 1f, 12f); at += 2.5f)
        {
            Vector3 over = me + across * at + Vector3.up * Mathf.Max(0f, (them.y - me.y) * at / far);
            if (!Physics.Raycast(over, Vector3.down, 7f, HelperFunctions.terrainMapMask, QueryTriggerInteraction.Ignore))
            {
                return true;
            }
        }
        return false;
    }

    private static bool GoesTo(MushroomZombie zombie, Hunt hunt, Character him)
    {
        Hold hold = hunt.Hold;
        if (!Measured(hold))
        {
            hunt.Hold = null;
            return false;
        }
        Vector3 me = him.Center;
        int within = Within(hold, me);
        if (within >= 0 && him.refs.climbing.CanClimb())
        {
            hunt.Waits = Occupied(hold, hold.Percent(within), him, 0f);
            if (!hunt.Waits)
            {
                Take(zombie, hunt, him, within);
                return true;
            }
        }
        Vector3 at = hold.Places[Mathf.Min(hunt.Place, hold.Places.Length - 1)];
        float far = Vector3.Distance(me, at);
        if (far < hunt.Nearest - 0.5f)
        {
            hunt.Nearest = far;
            hunt.NearerAt = Time.time;
        }
        else if (Time.time - hunt.NearerAt > Patience)
        {
            hunt.LeftAlone[hold.Thing] = Time.time + (hunt.Waits ? AloneForLess : AloneFor);
            hunt.Hold = null;
            return false;
        }
        if (him.data.isClimbing)
        {
            zombie.ClimbTowards(at, 1f);
            if (at.y < me.y - 0.5f && HelperFunctions.LineCheck(me, at, HelperFunctions.LayerType.TerrainMap).transform == null)
            {
                him.refs.climbing.StopClimbing();
            }
            return true;
        }
        float across = HelperFunctions.FlatDistance(me, at);
        if (across > LastSteps)
        {
            zombie.WalkTowards(at, 1f);
            return true;
        }
        zombie.LookAt(at);
        him.input.movementInput = hunt.Waits ? Vector2.zero : Vector2.up;
        zombie.SetSprint(across > 1.5f);
        if (across < TakesAcross && at.y > me.y + TakesOver && him.data.isGrounded)
        {
            // A little too high to take: a jump for it.
            him.input.jumpWasPressed = true;
        }
        return true;
    }

    /// <summary>The place of it within its hands' reach, the nearest (-1: none).</summary>
    private static int Within(Hold hold, Vector3 me)
    {
        int nearest = -1;
        float least = float.MaxValue;
        for (int i = 0; i < hold.Places.Length; i++)
        {
            float over = hold.Places[i].y - me.y;
            if (over < -TakesUnder || over > TakesOver || HelperFunctions.FlatDistance(hold.Places[i], me) > TakesAcross)
            {
                continue;
            }
            float off = Vector3.Distance(hold.Places[i], me) + (hold.Over[i] < LiesUnder ? 1f : 0f);
            if (off < least)
            {
                least = off;
                nearest = i;
            }
        }
        return nearest;
    }

    /// <summary>Another zombie hangs on it within a body's length: there, or (as it climbs) on ahead that way.</summary>
    private static bool Occupied(Hold hold, float at, Character him, float way)
    {
        foreach (KeyValuePair<MushroomZombie, Hunt> each in hunts)
        {
            if (each.Key == null || each.Value.Hold != hold || !each.Value.OnIt || each.Key.character == him || Held(each.Key.character) != hold.Thing)
            {
                continue;
            }
            float off = (HeldAt(each.Key.character) - at) * hold.Length;
            if (Mathf.Abs(off) < Apart && (way == 0f || off * way > 0f))
            {
                return true;
            }
        }
        return false;
    }

    private static void Take(MushroomZombie zombie, Hunt hunt, Character him, int place)
    {
        Taken++;
        Hold hold = hunt.Hold;
        Character scout = Character.localCharacter;
        him.data.currentStamina = 1f;
        zombie.SetSprint(false);
        if (hold.Rope != null)
        {
            CharacterRopeHandling hands = him.refs.ropeHandling;
            hands.climbSpeed = scout != null ? scout.refs.ropeHandling.climbSpeed : hands.climbSpeed;
            hands.climbSpeedMod = Faster;
            // (It keeps hold however the rope bends, as the Scoutmaster does: over the edge it hangs from, and where it is taken off the ground.)
            hands.maxRopeAngle = 90f;
            TakesItsSide(zombie, hold, him, place);
            him.refs.view.RPC("GrabRopeRpc", RpcTarget.All, hold.View, place);
        }
        else
        {
            CharacterVineClimbing hands = him.refs.vineClimbing;
            hands.climbSpeed = scout != null ? scout.refs.vineClimbing.climbSpeed : hands.climbSpeed;
            hands.climbSpeedMod = Faster;
            A17_ScoutmasterRoutes.vineInput[him] = 0f;
            him.refs.view.RPC("GrabVineRpc", RpcTarget.All, hold.View, place);
        }
        hunt.OnIt = true;
        hunt.Along = hold.Percent(place);
        hunt.MovedAt = hunt.SteeredAt = hunt.FreeAt = Time.time;
        hunt.GoalAgain = 0f;
    }

    /// <summary>
    /// The game hangs a climber on that side of a rope they do not look to. Up it: from a side with room all the way, not from under the
    /// ledge it hangs from. Down it from up where it is tied: it turns round to the edge first, as a scout does (looking out over the
    /// edge, that side is where the ground is, and there it stayed).
    /// </summary>
    private static void TakesItsSide(MushroomZombie zombie, Hold hold, Character him, int place)
    {
        Character scout = zombie.currentTarget;
        if (scout == null)
        {
            return;
        }
        int goal = Held(scout) == hold.Thing ? hold.At(HeldAt(scout)) : hold.Nearest(scout.Center, out _);
        Vector3 from = hold.Places[place], to = hold.Places[goal];
        if (to.y > from.y - 1.5f)
        {
            A17_ScoutmasterRoutes.FromAnOpenSide(him, hold.Rope, hold.Percent(place), hold.Percent(goal));
            return;
        }
        Vector3 outward = to - from;
        outward.y = 0f;
        if (outward.magnitude < 0.5f)
        {
            outward = from - him.Center;
            outward.y = 0f;
        }
        if (outward.magnitude > 0.05f)
        {
            him.data.lookValues = HelperFunctions.DirectionToLook(-outward);
            him.RecalculateLookDirections();
        }
    }

    private static void LetGo(Character him)
    {
        A17_ScoutmasterRoutes.vineInput.Remove(him);
        if (him.data.isRopeClimbing)
        {
            him.refs.ropeHandling.Stop();
        }
        if (him.data.isVineClimbing)
        {
            him.refs.vineClimbing.Stop();
        }
    }

    private static void AlongIt(MushroomZombie zombie, Hunt hunt, Character him, Character scout)
    {
        Component held = Held(him);
        if (hunt.Hold == null || hunt.Hold.Thing != held)
        {
            hunt.Hold = Known(held);
            hunt.MovedAt = hunt.FreeAt = Time.time;
        }
        hunt.OnIt = true;
        Hold hold = hunt.Hold;
        if (hold == null || !Measured(hold))
        {
            LetGo(him);
            return;
        }
        zombie.LookAt(scout.Head);
        him.data.currentStamina = 1f;
        Vector3 me = him.Center, them = scout.Center;
        bool together = Held(scout) == held;
        if (together)
        {
            hunt.Goal = JustUnder(hold, HeldAt(scout));
        }
        else if (Time.time >= hunt.GoalAgain)
        {
            hunt.GoalAgain = Time.time + 0.25f;
            hunt.Goal = hold.Percent(hold.Nearest(them, out _));
            if (them.y < me.y - 1.5f && InTheOpen(him, scout) && LandsBy(me, scout))
            {
                // Down again: after them.
                LetGo(him);
                return;
            }
        }
        float at = HeldAt(him), toGo = (hunt.Goal - at) * hold.Length;
        bool waits = Occupied(hold, at, him, Mathf.Sign(toGo));
        if (Vector3.Distance(him.TorsoPos(), hold.Rope != null ? hold.Rope.climbingAPI.GetPosition(at) : hold.Vine.GetPosition(at) + Vector3.down) < Caught)
        {
            hunt.FreeAt = Time.time;
        }
        else if (Time.time - hunt.FreeAt > CaughtFor)
        {
            LetGo(him);
            hunt.LeftAlone[hold.Thing] = Time.time + AloneFor;
            return;
        }
        else
        {
            waits = true;
        }
        if (waits || Mathf.Abs(at - hunt.Along) * hold.Length > 0.05f)
        {
            hunt.Along = at;
            hunt.MovedAt = Time.time;
        }
        if (!together && (Mathf.Abs(toGo) < 0.3f || Time.time - hunt.MovedAt > Stalls))
        {
            // As far as it leads: off it up over the edge, onto the wall right there or, with a jump, up onto the one above, if there is one.
            LetGo(him);
            if (them.y > me.y - 0.5f && !HopsUp(hunt, him, scout) && !TakesTheWall(hunt, him, scout, offAHold: true))
            {
                A17_ScoutmasterRoutes.JumpLikeAScout(him);
                him.refs.view.RPC("JumpRpc", RpcTarget.All, false);
            }
            hunt.ReachUntil = Time.time + ReachesFor;
            hunt.LeftAlone[hold.Thing] = Time.time + AloneForLess;
            return;
        }
        float way = waits || together && Mathf.Abs(toGo) < 0.25f ? 0f : Mathf.Sign(toGo);
        if (hold.Rope != null)
        {
            // (Up is forward, as a scout's W; which way that is along the rope depends on how it hangs.)
            him.input.movementInput = new Vector2(0f, -way * hold.Rope.climbingAPI.UpMult(at));
        }
        else
        {
            A17_ScoutmasterRoutes.AlongAVine(him, way);
        }
    }

    /// <summary>A little further down it than there (where it hangs level: there).</summary>
    private static float JustUnder(Hold hold, float percent)
    {
        int at = hold.At(percent);
        Vector3 before = hold.Places[Mathf.Max(at - 1, 0)], after = hold.Places[Mathf.Min(at + 1, hold.Places.Length - 1)];
        float steep = (before.y - after.y) / Mathf.Max(Vector3.Distance(before, after), 0.01f);
        return Mathf.Clamp01(percent + steep * BitesFromUnder / hold.Length);
    }

    /// <summary>Letting go here, it lands about where the scout is, not at the bottom of a gorge.</summary>
    private static bool LandsBy(Vector3 me, Character scout)
        => Physics.Raycast(me, Vector3.down, out RaycastHit ground, 60f, HelperFunctions.terrainMapMask, QueryTriggerInteraction.Ignore) && ground.point.y > A17_ScoutmasterRoutes.Feet(scout).y - 3f;

    /// <summary>On its way to one, or not yet over the edge of where it has climbed to, it does not lunge at a scout out of its reach (it would miss, and lie there for a while).</summary>
    [HarmonyPatch(typeof(MushroomZombie), nameof(MushroomZombie.TryLunge))]
    private static class NoLungeInVain
    {
        private static bool Prefix(MushroomZombie __instance) => !hunts.TryGetValue(__instance, out Hunt hunt) || hunt.Hold == null && !hunt.Climbed || !Ours(__instance);
    }

    /// <summary>A scout who jumps at a vine slides along it for a moment; a zombie climbs from where it took it.</summary>
    [HarmonyPatch(typeof(CharacterVineClimbing), nameof(CharacterVineClimbing.GrabVineRpc))]
    private static class NoSlide
    {
        private static void Postfix(CharacterVineClimbing __instance)
        {
            if (__instance.character != null && __instance.character.isZombie)
            {
                __instance.attachVel = 0f;
            }
        }
    }
}
