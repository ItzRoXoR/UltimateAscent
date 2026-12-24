using UnityEngine;

namespace UltimateAscent.Features;

/// <summary>
/// Ascent 17: the Scoutmaster gets about as a scout does. In the game he never jumps but off an edge, stops 2.5 m short of
/// the spot under his target and grabs only with his feet on the ground, so under a scout up on a small tree he just stood.
/// Now
/// <list type="bullet">
/// <item>he jumps as high as a scout, whenever something holds him up on his way, and takes hold of a wall from the jump;</item>
/// <item>he goes on right up to the scout or what they stand on, also when he is above them or his hand keeps missing
/// them, and jumps up at a scout a little too high over him;</item>
/// <item>he climbs the side of what the scout stands on (a tree's trunk, a rock), and crosses a gap to them with a jump;</item>
/// <item>and he grabs a scout he comes within reach of in the air too.</item>
/// </list>
/// </summary>
internal static partial class A17_ScoutmasterRoutes
{
    /// <summary>His jump against a scout's of the same push: he is heavier on his feet (0.59 m up, a scout's 0.80), so this much harder gets him as high.</summary>
    private const float JumpHarder = 1.2f;
    private const float JumpEvery = 1f;

    /// <summary>Slower than this (m/s) on his feet while he walks, for this long: something is in his way.</summary>
    private const float BlockedSpeed = 0.8f;
    private const float BlockedSeconds = 0.35f;

    /// <summary>The game's grab: at a scout within 3 m. He comes a little nearer than that before he stops.</summary>
    private const float Grabs = 3f;
    private const float NearEnough = 2.8f;
    /// <summary>A scout right over him (this near across) and out of his grab by no more than a jump: he jumps at them.</summary>
    private const float JumpAtAcross = 1.6f;
    private const float JumpAtMost = 3.9f;

    /// <summary>A scout within his grab and still not in his hand after this long: he goes on at them, and after that much jumps too.</summary>
    private const float MissSeconds = 0.8f;
    private const float MissJumpSeconds = 1.8f;

    /// <summary>A jump across: to a scout at most this much over the place he jumps from, this far off.</summary>
    private const float LeapUp = 0.7f;
    private const float LeapAcross = 5f;

    /// <summary>Walls to climb are looked for this far round the scout; where he can take them standing or with a jump (this high over the ground).</summary>
    private const float WallsWithin = 5f;
    private const float WallLow = 0.9f;
    private const float WallHigh = 3.6f;
    /// <summary>A climb counts this much farther than a hold; up something else than what the scout stands on, this much more (it may not lead to them).</summary>
    private const float ClimbExtra = 3f;
    private const float OtherThing = 8f;
    private const float TakeSeconds = 2.5f;
    private const float ClimbPatience = 3f;

    /// <summary>For the tests: his jumps of this kind.</summary>
    internal static int Jumps;

    /// <summary>His jump as high as a scout's.</summary>
    internal static void JumpLikeAScout(Character him)
    {
        Character scout = Character.localCharacter;
        if (scout != null)
        {
            him.refs.movement.jumpImpulse = scout.refs.movement.jumpImpulse * JumpHarder;
        }
    }

    private static bool OnAHold(Character him) => him.data.isClimbing || him.data.isRopeClimbing || him.data.isVineClimbing;

    private static void JumpUp(Character him, Pursuit pursuit)
    {
        if (!him.data.isGrounded || OnAHold(him) || Time.time - pursuit.JumpedAt < JumpEvery)
        {
            return;
        }
        pursuit.JumpedAt = Time.time;
        JumpLikeAScout(him);
        him.data.currentStamina = 1f;
        him.input.jumpWasPressed = true;
        Jumps++;
    }

    /// <summary>After what the chase (the game's or a way of his) has him do this frame: on up to the scout, over what is in his way, and the grab in the air.</summary>
    private static void AsAScoutWould(Scoutmaster scoutmaster, Character him, Character target, Pursuit pursuit)
    {
        if (him.data.grabbedPlayer != null || OnAHold(him))
        {
            pursuit.BlockedSince = 0f;
            return;
        }
        float now = Time.time;
        Vector3 to = target.Center - him.Center;
        float across = HelperFunctions.FlatDistance(him.Center, target.Center);
        bool after = scoutmaster.targetHasSeenMeCounter > 1f || pursuit.Route != null;
        if (after && to.magnitude < Grabs && him.data.sinceClimb > 0.3f)
        {
            him.input.useSecondaryIsPressed = true;
        }
        pursuit.MissesSince = !after || to.magnitude > Grabs ? 0f : pursuit.MissesSince > 0f ? pursuit.MissesSince : now;
        float misses = pursuit.MissesSince > 0f ? now - pursuit.MissesSince : 0f;
        bool onPath = pursuit.Walk.Points != null;
        if (after && pursuit.Route == null && !onPath && him.input.movementInput.y <= 0f && (to.magnitude > NearEnough || misses > MissSeconds) && to.magnitude < 6f && across > 0.6f)
        {
            // The game stops him 2.5 m short: on to them, or to what they stand on (and up it, if he meets its side).
            him.input.movementInput = new Vector2(0f, 1f);
            if (to.y > 0.5f)
            {
                him.refs.climbing.TryClimb();
            }
        }
        if (misses > MissJumpSeconds)
        {
            JumpUp(him, pursuit);
        }
        if (after && across < JumpAtAcross && to.y > 2f && to.magnitude > NearEnough && to.magnitude < JumpAtMost)
        {
            JumpUp(him, pursuit);
        }

        bool walks = him.input.movementInput.y > 0f;
        Vector3 speed = him.data.avarageVelocity;
        speed.y = 0f;
        if (walks && him.data.isGrounded && speed.magnitude < BlockedSpeed)
        {
            pursuit.BlockedSince = pursuit.BlockedSince > 0f ? pursuit.BlockedSince : now;
            if (now - pursuit.BlockedSince > BlockedSeconds && to.magnitude > NearEnough)
            {
                JumpUp(him, pursuit);
            }
        }
        else
        {
            pursuit.BlockedSince = 0f;
        }
        if (walks && !him.data.isGrounded && now - pursuit.JumpedAt > 0.15f && now - pursuit.JumpedAt < 0.9f && to.y > 0.5f && !onPath)
        {
            // In the air of his jump: hold of the wall before him, level or higher up.
            Vector3 ahead = him.data.lookDirection_Flat.normalized;
            foreach (Vector3 way in new[] { ahead, (ahead + Vector3.up).normalized })
            {
                if (!him.data.isClimbing)
                {
                    him.refs.climbing.TryToStartWallClimb(forceAttempt: true, way, botGrab: true, 1.6f);
                }
            }
        }
    }

    /// <summary>Between these two places, not just a step: the ground falls away (a jump across, no walk).</summary>
    private static bool GapBetween(Vector3 from, Vector3 to)
    {
        float lower = Mathf.Min(from.y, to.y) - 1.2f;
        foreach (float share in new[] { 0.35f, 0.5f, 0.65f })
        {
            Vector3 at = Vector3.Lerp(from, to, share);
            at.y = Mathf.Max(from.y, to.y) + 0.5f;
            if (!Physics.Raycast(at, Vector3.down, out RaycastHit ground, 30f, HelperFunctions.terrainMapMask) || ground.point.y < lower)
            {
                return true;
            }
        }
        return false;
    }

    /// <summary>
    /// The nearest side of something to climb up to the scout: walls met from all round them at the heights he takes hold
    /// at, with ground before them for him to stand on; best the thing they stand on itself, its side not leaning over him.
    /// </summary>
    private static Route PlanClimb(Character him, Character target, Pursuit pursuit, Vector3 feet, ref float cheapest, out int walls)
    {
        walls = 0;
        Route best = null;
        int solid = HelperFunctions.terrainMapMask;
        Collider perch = Physics.Raycast(target.Center, Vector3.down, out RaycastHit under, 2.5f, solid, QueryTriggerInteraction.Ignore) ? under.collider : null;
        float ground = Feet(him).y;
        for (int k = 0; k < 16; k++)
        {
            Vector3 inward = Quaternion.Euler(0f, k * 22.5f, 0f) * Vector3.forward;
            Vector3 across = Vector3.Cross(Vector3.up, inward);
            for (float side = -WallsWithin; side <= WallsWithin; side += 0.7f)
            {
                foreach (float high in new[] { 1.4f, 2.3f, 3.2f })
                {
                    Vector3 from = feet - inward * (WallsWithin + 2f) + across * side;
                    from.y = ground + high;
                    if (!Physics.Raycast(from, inward, out RaycastHit wall, 2f * WallsWithin + 2f, solid, QueryTriggerInteraction.Ignore)
                        || wall.point.y > feet.y + 0.3f || !him.refs.climbing.AcceptableGrabAngle(wall.normal, wall.collider)
                        || (wall.collider.TryGetComponent(out ClimbModifierSurface surface) && surface.onlySlideDown))
                    {
                        continue;
                    }
                    Vector3 off = Vector3.ProjectOnPlane(wall.normal, Vector3.up).normalized;
                    if (!Physics.Raycast(wall.point + off * 0.8f + Vector3.up * 0.2f, Vector3.down, out RaycastHit stand, WallHigh + 0.3f, solid, QueryTriggerInteraction.Ignore) || stand.normal.y < 0.6f)
                    {
                        continue;
                    }
                    float over = wall.point.y - stand.point.y;
                    if (over < WallLow || over > WallHigh || Physics.CheckSphere(stand.point + Vector3.up * 1.4f, 0.3f, solid, QueryTriggerInteraction.Ignore)
                        || pursuit.GivenUp.Exists(g => Vector3.Distance(g.at, wall.point) < 0.8f))
                    {
                        continue;
                    }
                    walls++;
                    float cost = Vector3.Distance(him.Center, stand.point) + Mathf.Max(0f, feet.y - wall.point.y) + HelperFunctions.FlatDistance(wall.point, feet)
                        + (wall.collider == perch ? 0f : OtherThing) + Mathf.Max(0f, -wall.normal.y) * 8f + (over > 2.6f ? 1f : 0f) + ClimbExtra;
                    if (cost < cheapest)
                    {
                        cheapest = cost;
                        best = new Route { Way = Way.Climb, Start = wall.point, Stand = stand.point, End = feet, Wall = wall.collider };
                    }
                }
            }
        }
        return best;
    }

    /// <summary>Up a thing's side: to it, hold of it (with a jump, if it is over him), up it, and along its top to the scout.</summary>
    private static bool SteerUp(Scoutmaster scoutmaster, Character him, Character target, Pursuit pursuit)
    {
        Route route = pursuit.Route;
        float now = Time.time;
        float off = Vector3.Distance(him.Center, target.Center);
        if (off < NearEnough && !him.data.isClimbing)
        {
            Note($"is at {target.characterName} ({him.Center:F1})");
            Reached++;
            pursuit.Route = null;
            pursuit.Best = float.MaxValue;
            pursuit.BetterAt = now;
            return false;
        }
        if (route.Wall == null)
        {
            return GiveUp(scoutmaster, pursuit, "it is gone");
        }
        switch (route.Leg)
        {
            case Leg.ToIt:
            {
                if (him.data.isClimbing && (him.data.climbHit.collider == route.Wall || HelperFunctions.FlatDistance(him.Center, route.Start) < 1.5f))
                {
                    Note($"takes hold of {route.Wall.name} at {him.Center:F1}");
                    NextLeg(route, Leg.OnIt);
                    return true;
                }
                float near = Vector3.Distance(him.Center, route.Stand);
                if (near < route.Best - 0.5f)
                {
                    route.Best = near;
                    route.BetterAt = now;
                }
                float flat = HelperFunctions.FlatDistance(him.Center, route.Stand);
                if (!him.data.isClimbing && (flat < 0.9f || HelperFunctions.FlatDistance(him.Center, route.Start) < 1.2f))
                {
                    route.ReachUntil = route.ReachUntil > 0f ? route.ReachUntil : now + TakeSeconds;
                    if (now > route.ReachUntil)
                    {
                        return GiveUp(scoutmaster, pursuit, "cannot take hold of it");
                    }
                    Vector3 to = route.Start - him.Center;
                    scoutmaster.LookAt(route.Start);
                    him.input.movementInput = new Vector2(0f, 1f);
                    if (to.y > 0.5f && him.data.isGrounded)
                    {
                        JumpUp(him, pursuit);
                    }
                    else
                    {
                        him.refs.climbing.TryToStartWallClimb(forceAttempt: true, to.normalized, botGrab: true, Mathf.Min(to.magnitude + 0.4f, ReachForWall));
                    }
                    return true;
                }
                if (now - route.BetterAt > LegPatience * 0.67f)
                {
                    return GiveUp(scoutmaster, pursuit, $"no nearer to it, {near:0.0} m off");
                }
                if (flat < LastSteps && !him.data.isClimbing)
                {
                    scoutmaster.LookAt(new Vector3(route.Stand.x, him.Head.y, route.Stand.z));
                    him.input.movementInput = new Vector2(0f, 1f);
                    return true;
                }
                Go(scoutmaster, him, route.Stand + Vector3.up);
                return true;
            }
            case Leg.OnIt:
            {
                if (!him.data.isClimbing)
                {
                    Note($"is off its side at {him.Center:F1}");
                    NextLeg(route, Leg.Off);
                    return true;
                }
                // Nearer the scout, or higher: he gets on.
                float left = off - him.Center.y * 0.5f;
                if (left < route.Best - 0.3f)
                {
                    route.Best = left;
                    route.BetterAt = now;
                }
                if (now - route.BetterAt > ClimbPatience)
                {
                    him.refs.climbing.StopClimbing();
                    return GiveUp(scoutmaster, pursuit, $"gets no higher up it, {off:0.0} m off");
                }
                if (off < NearEnough && him.Center.y > target.Center.y - 0.5f)
                {
                    him.refs.climbing.StopClimbing();
                    return true;
                }
                scoutmaster.ClimbTowards(target.Head, 1f);
                return true;
            }
            default:
            {
                if (him.data.isClimbing)
                {
                    NextLeg(route, Leg.OnIt);
                    return true;
                }
                if (him.data.isGrounded && now - route.LegBegan > 0.5f && Feet(him).y < route.Stand.y + 1f)
                {
                    return GiveUp(scoutmaster, pursuit, "fell off it");
                }
                if (now - route.LegBegan > OffSeconds)
                {
                    return GiveUp(scoutmaster, pursuit, $"did not get to them from it, {off:0.0} m off");
                }
                scoutmaster.LookAt(target.Head);
                him.input.movementInput = new Vector2(0f, 1f);
                him.refs.climbing.TryClimb();
                return true;
            }
        }
    }
}
