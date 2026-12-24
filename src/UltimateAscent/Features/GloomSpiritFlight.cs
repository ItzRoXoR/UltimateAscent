using System.Collections.Generic;
using HarmonyLib;
using UnityEngine;

namespace UltimateAscent.Features;

/// <summary>
/// The flight one of the Gloom's small spirits (<see cref="GloomSpirits"/>, 17) takes its scout on while it circles them (the
/// user's, 2026-12-24): a couple of metres up into the air, from side to side as fast as the spirit itself flies, never more
/// than 10 m from where they were, and gently down again somewhere else.
/// The way is picked before it begins, from what is free around the scout: no wall, tree or other scout stands in it, and it
/// ends on ground they can stand on. It is told to the others with the spirit, and every player's game flies its own copy of
/// the scout along it. (The game draws the others' copies only softly to where a scout was a moment ago: at this speed they
/// would lag metres behind.)
/// </summary>
internal sealed class SpiritFlight
{
    /// <summary>How high it takes them (metres): the first of these that gives a good way.</summary>
    private static readonly float[] Lifts = { 2.2f, 2.2f, 3f, 1.5f, 3.8f };
    private const float LeastLift = 0.8f;

    /// <summary>They stay within the first distance of where they were, and are put down at least the second one away from it if there is any place for that.</summary>
    internal const float Within = 10f;
    internal const float Apart = 5f;

    /// <summary>The place they are put down at lies at most so much higher, or lower (from a wall, lower still).</summary>
    private const float MostUp = 2f;
    private const float MostDown = 3.5f;
    private const float MostDownClimbing = 7f;

    /// <summary>A swing starts from rest and comes to rest within these shares of its time, so on average it is this much slower than at its fastest.</summary>
    private const float Ramp = 0.25f;
    private const float Average = 1f - Ramp;

    /// <summary>
    /// No swing is shorter than this (seconds), and one shorter than this (metres) takes as long as if it were not: where there
    /// is little room they go slower. The last one, down to where they are put, is between the third and the fourth long.
    /// </summary>
    private const float LeastSwing = 0.45f;
    private const float LeastLength = 4f;
    private const float LeastLast = 5f;
    private const float MostLast = 10f;

    /// <summary>Within this share of the way up they come away from what they stand at or hang on.</summary>
    private const float Away = 0.6f;

    /// <summary>What going up and down leaves of the time for the swings (seconds less than all of it).</summary>
    private const float UpAndDown = 0.47f;

    /// <summary>
    /// A scout's body: the hips stand so high over the ground, and over them the rest reaches so far up. Going up and down, what
    /// is just over the feet must be free, this far to every side; in full flight the legs hang lower, and it is wider.
    /// </summary>
    private const float Stands = 0.5f;
    private const float OverFeet = 0.12f;
    private const float Hang = 0.7f;
    private const float OverHips = 1.2f;
    private const float Slim = 0.42f;
    private const float Wide = 0.6f;

    /// <summary>How hard a body off its way is drawn back to it (1/s), and the most its speed is changed by in one step of the physics (m/s).</summary>
    private const float Pull = 10f;
    private const float MostPush = 6f;

    /// <summary>In how many directions it looks for room.</summary>
    private const int Ways = 24;

    private static readonly RaycastHit[] hits = new RaycastHit[64];
    private static readonly Collider[] touched = new Collider[64];
    private static readonly float[] far = new float[Ways];
    private static readonly Vector3[] ends = new Vector3[Ways * 6];
    private static readonly float[] worse = new float[Ways * 6];
    private static Character me;

    /// <summary>The hips' way: where they were, over it, the swings' ends, over the place they are put down at, that place.</summary>
    private readonly Vector3[] points;
    private readonly float seconds;

    /// <summary>The time to go up and to go down; the swings begin and end within them. When each point of the level way is reached.</summary>
    private readonly float rise;
    private readonly float sink;
    private readonly float[] reached;

    /// <summary>How far the body's middle is over its hips; how long it has been flying, and how far off its way the body is now.</summary>
    private float above = -1f;
    internal float Flown { get; private set; }
    internal float Off { get; private set; }

    internal Vector3 Start => points[0];
    internal Vector3 End => points[points.Length - 1];
    internal IReadOnlyList<Vector3> Points => points;

    private SpiritFlight(Vector3[] points, float seconds)
    {
        this.points = points;
        this.seconds = seconds;
        int over = points.Length - 2;
        rise = Mathf.Clamp((points[1].y - points[0].y) / 5f, 0.35f, 0.6f);
        sink = Mathf.Clamp((points[over].y - points[over + 1].y) / 7f, 0.4f, 1.1f);
        float from = rise * Away, until = seconds - sink * 0.5f, all = 0f;
        for (int i = 1; i < over; i++)
        {
            all += Length(i);
        }
        reached = new float[points.Length];
        reached[1] = from;
        for (int i = 1; i < over; i++)
        {
            reached[i + 1] = reached[i] + (until - from) * Length(i) / all;
        }
    }

    private float Length(int swing) => Mathf.Max(LeastLength, Vector3.Distance(points[swing], points[swing + 1]));

    /// <summary>As numbers, for the other players' games; and back again (nothing, unless it is a way near that scout).</summary>
    internal float[] Told()
    {
        float[] told = new float[points.Length * 3];
        for (int i = 0; i < points.Length; i++)
        {
            (told[3 * i], told[3 * i + 1], told[3 * i + 2]) = (points[i].x, points[i].y, points[i].z);
        }
        return told;
    }

    internal static SpiritFlight From(float[] told, float seconds, Vector3 near)
    {
        if (told == null || told.Length < 12 || told.Length > 60 || told.Length % 3 != 0 || !(seconds > 1.5f))
        {
            return null;
        }
        Vector3[] points = new Vector3[told.Length / 3];
        for (int i = 0; i < points.Length; i++)
        {
            points[i] = new Vector3(told[3 * i], told[3 * i + 1], told[3 * i + 2]);
            if (!((points[i] - near).sqrMagnitude < 30f * 30f))
            {
                return null;
            }
        }
        return new SpiritFlight(points, seconds);
    }

    /// <summary>Where the hips are after so many seconds.</summary>
    internal Vector3 At(float age)
    {
        int over = points.Length - 2, swing = 1;
        while (swing < over - 1 && age >= reached[swing + 1])
        {
            swing++;
        }
        Vector3 at = over > 1 ? Vector3.Lerp(points[swing], points[swing + 1], Ramped(Mathf.InverseLerp(reached[swing], reached[swing + 1], age), Ramp)) : points[1];
        float up = Ramped(Mathf.Clamp01(age / rise), 0.5f), aside = Ramped(Mathf.Clamp01(age / (rise * Away)), 0.5f), down = Ramped(Mathf.InverseLerp(seconds - sink, seconds, age), 0.35f);
        at += Flat(points[0] - points[1]) * (1f - aside);
        return at + Vector3.up * ((points[0].y - points[1].y) * (1f - up) + (End.y - points[over].y) * down);
    }

    /// <summary>How far along something is that gathers pace within the first share of its time and slows down within the last (0 to 1).</summary>
    internal static float Ramped(float done, float ramp)
    {
        float left = 1f - done;
        return done < ramp ? done * done / (2f * ramp * (1f - ramp)) : left < ramp ? 1f - left * left / (2f * ramp * (1f - ramp)) : (done - ramp / 2f) / (1f - ramp);
    }

    /// <summary>One step of the physics along it: the whole body is given the speed that keeps it on its way, whatever else moves it.</summary>
    internal void Fly(Character scout)
    {
        float step = Time.fixedDeltaTime, mass = 0f;
        Vector3 middle = Vector3.zero, moves = Vector3.zero;
        List<Bodypart> parts = scout.refs.ragdoll.partList;
        foreach (Bodypart part in parts)
        {
            Rigidbody rig = part.Rig;
            if (!rig.isKinematic)
            {
                // (Its speed after this step, with all that pushes it.)
                mass += rig.mass;
                middle += rig.worldCenterOfMass * rig.mass;
                moves += (rig.linearVelocity + (rig.useGravity ? Physics.gravity * step : Vector3.zero)) * rig.mass + rig.GetAccumulatedForce(step) * step;
            }
        }
        if (mass > 0f)
        {
            middle /= mass;
            if (above < 0f)
            {
                above = Mathf.Clamp(middle.y - scout.refs.hip.Rig.position.y, 0f, 0.4f);
            }
            Vector3 now = At(Flown), off = now + Vector3.up * above - middle;
            Vector3 change = Vector3.ClampMagnitude((At(Flown + step) - now) / step + off * Pull - moves / mass, MostPush);
            Off = off.magnitude;
            foreach (Bodypart part in parts)
            {
                if (!part.Rig.isKinematic)
                {
                    part.Rig.AddForce(change, ForceMode.VelocityChange);
                }
            }
            Item held = scout.data.currentItem;
            if (held != null && held.rig != null && !held.rig.isKinematic)
            {
                held.rig.AddForce(change, ForceMode.VelocityChange);
            }
        }
        Flown += step;
    }

    /// <summary>
    /// Picks a way for this scout, their hips being here, at its fastest this fast: as high as there is room, from side to side
    /// between places far apart, and down where they can stand. None if there is no room at all.
    /// </summary>
    internal static SpiritFlight Plan(Character scout, Vector3 start, float seconds, float speed)
    {
        bool backs = Physics.queriesHitBackfaces;
        me = scout;
        // (Much of the map is a shell: a wall is a wall from behind too.)
        Physics.queriesHitBackfaces = true;
        try
        {
            if (!FreeNear(start, out Vector3 off))
            {
                return null;
            }
            float lowest = start.y - (scout.data.isClimbingAnything || scout.data.currentClimbHandle != null ? MostDownClimbing : MostDown);
            SpiritFlight best = null;
            float most = float.NegativeInfinity;
            for (int look = 0; look < Lifts.Length && most < Good; look++)
            {
                SpiritFlight way = Plan(start, off, Lifts[look], lowest, seconds, speed, out float worth);
                if (way != null && worth > most)
                {
                    best = way;
                    most = worth;
                }
            }
            return best;
        }
        finally
        {
            Physics.queriesHitBackfaces = backs;
            me = null;
        }
    }

    /// <summary>What makes a way worth taking: wide swings, a place well away from where they were, and the right speed.</summary>
    private const float Good = 22f;

    private static SpiritFlight Plan(Vector3 start, Vector3 off, float lift, float lowest, float seconds, float speed, out float worth)
    {
        worth = 0f;
        float up = Reaches(off, Vector3.up, lift, Slim);
        if (up < LeastLift)
        {
            return null;
        }
        Vector3 top = Roomy(off + Vector3.up * up);
        float turned = Random.Range(0f, 360f / Ways), room = Within - Flat(top - start).magnitude - 0.1f;
        for (int i = 0; i < Ways; i++)
        {
            far[i] = Reaches(top, Way(i, turned), room, Wide);
        }
        // So far they have to go in all, to be as fast as asked.
        float wanted = speed * Average * (seconds - UpAndDown), left = wanted, widest = 0f;
        int most = Mathf.FloorToInt((seconds - UpAndDown) / LeastSwing);
        List<Vector3> points = new List<Vector3> { start, top };
        Vector3 at = top, came = Vector3.zero;
        while (points.Count <= most && (left > MostLast || points.Count == 2) && Across(at, came, top, turned, left - LeastLast, out Vector3 to))
        {
            came = to - at;
            at = to;
            left -= Mathf.Max(LeastLength, came.magnitude);
            widest = Mathf.Max(widest, came.magnitude);
            points.Add(to);
        }
        if (!Landing(start, at, came, top, turned, Mathf.Max(left, 0f), lowest, out Vector3 over, out Vector3 end))
        {
            // Down where they were: from over that place all is free that was looked at.
            over = top;
            if (!Down(top, start.y, lowest, out end))
            {
                return null;
            }
        }
        points.Add(over);
        points.Add(end);
        SpiritFlight flight = new SpiritFlight(points.ToArray(), seconds);
        if (!flight.UpAndDownFree())
        {
            return null;
        }
        float apart = Flat(end - start).magnitude;
        left -= Mathf.Max(LeastLength, Vector3.Distance(at, over));
        worth = Mathf.Min(widest, 12f) + 2f * Mathf.Min(apart, Apart) + (apart < Apart ? 0f : 4f) - 40f * Mathf.Max(0f, Mathf.Abs(left / wanted) - 0.12f);
        return flight;
    }

    /// <summary>The end of the next swing: on the other side of where it came from, far off but no farther than this, with nothing in between.</summary>
    private static bool Across(Vector3 at, Vector3 came, Vector3 top, float turned, float farthest, out Vector3 to)
    {
        int count = 0;
        float longest = 0f;
        for (int i = 0; i < Ways; i++)
        {
            for (int part = 0; part < 3; part++)
            {
                Vector3 end = top + Way(i, turned) * (far[i] * (1f - 0.25f * part)), way = end - at;
                float length = way.magnitude;
                if (length > 1.5f && (came == Vector3.zero || Vector3.Angle(came, way) > 110f))
                {
                    ends[count] = end;
                    worse[count++] = length;
                    longest = Mathf.Max(longest, length);
                }
            }
        }
        float wish = Mathf.Min(longest * Random.Range(0.7f, 1f), Mathf.Max(farthest, LeastLength));
        for (int i = 0; i < count; i++)
        {
            worse[i] = Mathf.Abs(worse[i] - wish) + Random.Range(0f, 1.5f);
        }
        System.Array.Sort(worse, ends, 0, count);
        for (int i = 0; i < Mathf.Min(count, 10); i++)
        {
            if (Open(at, ends[i], Wide))
            {
                to = ends[i];
                return true;
            }
        }
        to = at;
        return false;
    }

    /// <summary>Where they are put down, as the end of the last swing, about this long: well away from where they were; if there is no such place, nearer.</summary>
    private static bool Landing(Vector3 start, Vector3 at, Vector3 came, Vector3 top, float turned, float length, float lowest, out Vector3 over, out Vector3 end)
    {
        for (int look = 0; look < 2; look++)
        {
            int count = 0;
            for (int i = 0; i < Ways; i++)
            {
                for (int part = 0; part < 6; part++)
                {
                    Vector3 there = top + Way(i, turned) * (far[i] * (0.98f - 0.15f * part)), way = there - at;
                    if (Flat(there - start).magnitude >= Apart == (look == 0) && (came == Vector3.zero || Vector3.Angle(came, way) > 75f))
                    {
                        ends[count] = there;
                        worse[count++] = Mathf.Abs(way.magnitude - length) + Random.Range(0f, 1f) + (look == 0 ? 0f : 2f * (Apart - Flat(there - start).magnitude));
                    }
                }
            }
            System.Array.Sort(worse, ends, 0, count);
            for (int i = 0; i < Mathf.Min(count, 16); i++)
            {
                if (Down(ends[i], start.y, lowest, out end) && Open(at, ends[i], Wide))
                {
                    over = ends[i];
                    return true;
                }
            }
        }
        over = end = top;
        return false;
    }

    /// <summary>Where the hips are of a scout let down here, if that is firm, about level ground, neither too high nor too low, and does no harm.</summary>
    private static bool Down(Vector3 from, float startsAt, float lowest, out Vector3 lands)
    {
        lands = from;
        float deep = from.y - lowest;
        if (!Nearest(from, Vector3.down, deep, Slim, out RaycastHit floor) || floor.distance <= 0f || ((1 << floor.collider.gameObject.layer) & HelperFunctions.terrainMapMask) == 0)
        {
            return false;
        }
        lands = from + Vector3.down * Mathf.Max(0f, floor.distance - OverFeet);
        return lands.y <= startsAt + MostUp && Physics.Raycast(from, Vector3.down, out RaycastHit ground, deep + Stands + 0.5f, HelperFunctions.terrainMapMask, QueryTriggerInteraction.Ignore)
            && ground.normal.y > 0.77f && lands.y - Stands - ground.point.y < 0.5f && Harmless(lands);
    }

    private static bool Harmless(Vector3 at)
    {
        int count = Physics.OverlapSphereNonAlloc(at, 1.8f, touched, ~0, QueryTriggerInteraction.Collide);
        for (int i = 0; i < count; i++)
        {
            Collider thing = touched[i];
            CollisionModifier hurts = thing.GetComponentInParent<CollisionModifier>();
            if ((hurts != null && hurts.applyEffects && (hurts.damage > 0f || hurts.applyPetrify)) || thing.GetComponentInParent<VenusFlyTrap>() != null || thing.GetComponentInParent<StatusTrigger>() != null
                || thing.GetComponentInParent<StatusEmitter>() != null || thing.GetComponentInParent<Beehive>() != null)
            {
                return false;
            }
        }
        return true;
    }

    /// <summary>The way up from the ground and down to it, which bends (the swings themselves are straight, and looked at one by one).</summary>
    private bool UpAndDownFree()
    {
        const float Step = 0.06f;
        bool clear = false;
        for (float age = 0f; age < rise + Step; age += Step)
        {
            // (What they stand at or hang on they touch until they have come away from it.)
            bool open = Open(At(age), At(age + Step), Slim);
            if (!open && (clear || age > rise * Away))
            {
                return false;
            }
            clear |= open;
        }
        for (float age = seconds - sink; age + Step < seconds; age += Step)
        {
            if (!Open(At(age), At(age + Step), Slim))
            {
                return false;
            }
        }
        return true;
    }

    private static Vector3 Way(int i, float turned)
    {
        float angle = (360f / Ways * i + turned) * Mathf.Deg2Rad;
        return new Vector3(Mathf.Cos(angle), 0f, Mathf.Sin(angle));
    }

    private static Vector3 Flat(Vector3 way) => new Vector3(way.x, 0f, way.z);

    /// <summary>The nearest place to where they are that touches nothing and has room over it (they may be leaning against a wall, or hanging on it).</summary>
    private static bool FreeNear(Vector3 at, out Vector3 free)
    {
        for (int look = 0; look < 26; look++)
        {
            Vector3 by = look < 2 ? Vector3.up * (0.25f * look) : Way((look - 2) % 8 * 3, 0f) * (0.4f + 0.4f * ((look - 2) / 8)) + Vector3.up * 0.2f;
            free = at + by;
            if (Free(free, Slim) && Reaches(free, Vector3.up, LeastLift, Slim) >= LeastLift && !Physics.Linecast(at, free, HelperFunctions.terrainMapMask, QueryTriggerInteraction.Ignore))
            {
                return true;
            }
        }
        free = at;
        return false;
    }

    /// <summary>The nearest place to this one up in the air that has room enough for a scout in full flight.</summary>
    private static Vector3 Roomy(Vector3 at)
    {
        for (int look = 0; look < 17; look++)
        {
            Vector3 there = look == 0 ? at : at + Way((look - 1) % 8 * 3, 0f) * (look < 9 ? 0.4f : 0.8f);
            if (Free(there, Wide) && Open(at, there, Slim))
            {
                return there;
            }
        }
        return at;
    }

    private static Vector3 Low(Vector3 hips, float wide) => hips + Vector3.down * ((wide > Slim ? Hang : Stands - OverFeet) - wide);
    private static Vector3 High(Vector3 hips, float wide) => hips + Vector3.up * (OverHips - wide);

    private static bool Free(Vector3 hips, float wide)
    {
        int count = Physics.OverlapCapsuleNonAlloc(Low(hips, wide), High(hips, wide), wide, touched, HelperFunctions.AllPhysical, QueryTriggerInteraction.Ignore);
        for (int i = 0; i < count; i++)
        {
            if (!Theirs(touched[i]))
            {
                return false;
            }
        }
        return true;
    }

    private static bool Open(Vector3 from, Vector3 to, float wide)
    {
        Vector3 way = to - from;
        float length = way.magnitude;
        return length < 0.001f || !Nearest(from, way / length, length, wide, out _);
    }

    /// <summary>How far a scout can go this way (a little short of what stops them).</summary>
    private static float Reaches(Vector3 from, Vector3 way, float most, float wide) =>
        Nearest(from, way, most + 0.25f, wide, out RaycastHit stop) ? Mathf.Max(0f, stop.distance - 0.25f) : most;

    /// <summary>The first thing a scout moving this way runs into: anything solid, other scouts too, but not themselves or what they hold.</summary>
    private static bool Nearest(Vector3 from, Vector3 way, float length, float wide, out RaycastHit nearest)
    {
        nearest = default;
        bool any = false;
        int count = Physics.CapsuleCastNonAlloc(Low(from, wide), High(from, wide), wide, way, hits, length, HelperFunctions.AllPhysical, QueryTriggerInteraction.Ignore);
        if (count == hits.Length)
        {
            // (More than it can tell apart: no way through there.)
            nearest = hits[0];
            nearest.distance = 0f;
            return true;
        }
        for (int i = 0; i < count; i++)
        {
            if ((!any || hits[i].distance < nearest.distance) && !Theirs(hits[i].collider))
            {
                nearest = hits[i];
                any = true;
            }
        }
        return any;
    }

    private static bool Theirs(Collider thing)
    {
        if (CharacterRagdoll.TryGetCharacterFromCollider(thing, out Character who))
        {
            return who == me || who == me.data.carriedPlayer;
        }
        return thing.transform.IsChildOf(me.transform) || (me.data.currentItem != null && thing.transform.IsChildOf(me.data.currentItem.transform));
    }

    /// <summary>Something has hold of a scout: a fly trap, a web, the Scoutmaster, a condor. A spirit does not tear them away from it.</summary>
    internal static bool Held(Character scout)
    {
        CharacterData now = scout.data;
        CharacterAfflictions has = scout.refs.afflictions;
        return now.grabbingPlayer != null || now.carrier != null || now.carrierCondor != null || has.isWebbed || has.GetCurrentStatus(CharacterAfflictions.STATUSTYPE.FlyTrap) > 0.001f;
    }

    /// <summary>A scout in the air with a spirit cannot take hold of a wall.</summary>
    [HarmonyPatch(typeof(CharacterClimbing), "TryToStartWallClimb")]
    private static class NoGrip
    {
        private static bool Prefix(CharacterClimbing __instance) => !GloomSpirits.Carries(__instance.character);
    }

    /// <summary>The others' copies of that scout fly along the way themselves; the game would draw them to where they were a moment ago.</summary>
    [HarmonyPatch(typeof(CharacterSyncer), "FixedUpdate")]
    private static class NotDrawnBack
    {
        private static bool Prefix(CharacterSyncer __instance) => !GloomSpirits.Carries(__instance.m_character);
    }
}
