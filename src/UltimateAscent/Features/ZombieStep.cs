using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using UltimateAscent.Features.Fixes;
using UnityEngine;

namespace UltimateAscent.Features;

/// <summary>
/// "Smoother Game", a step of an awake zombie's body. The game goes through its eighteen parts with one small call after another, and
/// each asks the engine again for what the one before it knew: some six hundred questions a step. Here a part's place and speeds are
/// asked for once, and its new speeds are worked out from all that pulls at it (its animation, its weight, its legs, its drag, and
/// whatever struck it) and told once: by the game's own rules and in the game's own order, so it moves as in the game. What it is
/// pulled towards goes evenly from one look at its animation to the next (<see cref="ZombieBodies"/> looks in every fourth step).
/// </summary>
internal sealed class ZombieStep
{
    private sealed class Part
    {
        internal Bodypart body;
        internal Rigidbody rig;
        internal Transform at;
        internal float mass;

        /// <summary>What it hangs on: that and the hip are each pulled back half as hard as it is pulled.</summary>
        internal Bodypart holder;

        /// <summary>Its joint, and the joint's own directions: what it aims at is before * inverse(turn) * after.</summary>
        internal ConfigurableJoint joint;
        internal Quaternion before, after;

        /// <summary>Where the animation has it: its place seen from the hip, its directions, its turn. From one look to the next.</summary>
        internal Vector3 offset, offsetTo, forward, forwardTo, up, upTo;
        internal Quaternion turn, turnTo;
    }

    private readonly Character character;
    private readonly Part[] parts;
    private readonly Bodypart hip;

    /// <summary>The steps since the last look at its animation, and those until the next.</summary>
    private int since, until;
    private bool posed;
    private float head, headTo, height, heightTo;

    /// <summary>Whether its parts have been left to the world's pull (a limp one's are), as last told.</summary>
    private bool? falls;

    /// <summary>For the tests: each step as in the game; and how many were worked out here.</summary>
    internal static bool Off;
    internal static int Steps;

    /// <summary>What a step is made of is the game's own (another mod may have changed it), and whether a part's drag is.</summary>
    private static bool? own;
    private static bool ownDrag;

    internal static void Reset() => own = null;

    /// <summary>It can be worked out here: nobody else has a hand in what a step is made of.</summary>
    internal static bool Works
    {
        get
        {
            if (own == null)
            {
                string[] made =
                {
                    nameof(Bodypart.Animate), nameof(Bodypart.FollowRotation_Joint), nameof(Bodypart.FollowRotation_Rotation), nameof(Bodypart.FollowRotation_Position), nameof(Bodypart.WorldTargetPos),
                    nameof(Bodypart.WorldCenterOfMass), nameof(Bodypart.Gravity), nameof(Bodypart.AddForce), nameof(Bodypart.ToggleUseGravity), nameof(Bodypart.AddMovementForce), nameof(Bodypart.ApplyForces),
                };
                string others = string.Join(", ", made.Select(name => AccessTools.Method(typeof(Bodypart), name))
                    .Append(AccessTools.Method(typeof(CharacterMovement), nameof(CharacterMovement.UpdateVariables))).Where(ChangedByOthers).Select(m => m.Name));
                own = others.Length == 0;
                ownDrag = !ChangedByOthers(AccessTools.Method(typeof(Bodypart), nameof(Bodypart.Drag)));
                if (own == false)
                {
                    Plugin.Log.LogInfo($"Smoother Game: another mod changes how bodies are steered ({others}); zombies are steered as in the game.");
                }
            }
            return own.Value && !Off;
        }
    }

    private static bool ChangedByOthers(MethodBase method)
    {
        Patches patches = method != null ? Harmony.GetPatchInfo(method) : null;
        return method == null || patches != null && patches.Owners.Any(owner => !owner.StartsWith(Plugin.Guid, StringComparison.OrdinalIgnoreCase));
    }

    internal ZombieStep(Character character)
    {
        this.character = character;
        hip = character.refs.hip;
        parts = character.refs.ragdoll.partList.Select(body =>
        {
            Part part = new Part { body = body, rig = body.Rig, at = body.transform, holder = body.jointParent, joint = body.joint };
            if (part.joint != null)
            {
                // (As ConfigurableJointExtensions.SetTargetRotationLocal has it, worked out once.)
                Vector3 axis = part.joint.axis;
                Vector3 ahead = Vector3.Cross(axis, part.joint.secondaryAxis).normalized;
                Quaternion joint = Quaternion.LookRotation(ahead, Vector3.Cross(ahead, axis).normalized);
                part.before = Quaternion.Inverse(joint);
                part.after = body.startLocal * joint;
            }
            return part;
        }).ToArray();
    }

    /// <summary>Its animation has been worked out: what its parts are pulled towards from now on, for so many steps.</summary>
    internal void Posed(int steps)
    {
        float share = Share;
        for (int i = 0; i < parts.Length; i++)
        {
            Part part = parts[i];
            Bodypart body = part.body;
            // (On from where it has got to.)
            part.offset = posed ? Vector3.LerpUnclamped(part.offset, part.offsetTo, share) : body.targetOffsetRelativeToHip;
            part.forward = posed ? Vector3.LerpUnclamped(part.forward, part.forwardTo, share) : body.targetForward;
            part.up = posed ? Vector3.LerpUnclamped(part.up, part.upTo, share) : body.targetUp;
            part.turn = posed ? Between(part.turn, part.turnTo, share) : body.targetRotation;
            part.offsetTo = body.targetOffsetRelativeToHip;
            part.forwardTo = body.targetForward;
            part.upTo = body.targetUp;
            part.turnTo = body.targetRotation;
            part.mass = part.rig.mass;
        }
        CharacterData data = character.data;
        head = posed ? Mathf.LerpUnclamped(head, headTo, share) : data.targetHeadHeight;
        height = posed ? Mathf.LerpUnclamped(height, heightTo, share) : data.targetHipHeight;
        headTo = data.targetHeadHeight;
        heightTo = data.targetHipHeight;
        since = 0;
        until = steps;
        posed = true;
        falls = null;
    }

    /// <summary>How far it has got from the last pose towards this one.</summary>
    private float Share => since >= until ? 1f : since / (float)until;

    /// <summary>One step of the body (false: it is the game's to do).</summary>
    internal bool Step(CharacterMovement movement)
    {
        CharacterData data = character.data;
        if (!posed || data.isKinecmatic || !Works)
        {
            posed = false;
            return false;
        }
        Steps++;
        since++;
        float share = Share;
        data.targetHeadHeight = Mathf.LerpUnclamped(head, headTo, share);
        data.targetHipHeight = Mathf.LerpUnclamped(height, heightTo, share);

        // From here on it is the game's own step (CharacterMovement.FixedUpdate), the parts in one go.
        Vector3 speeds = default;
        for (int i = 0; i < parts.Length; i++)
        {
            speeds += parts[i].rig.linearVelocity;
        }
        data.avarageLastFrameVelocity = data.avarageVelocity;
        data.avarageVelocity = speeds / parts.Length;
        movement.RaycastGroundCheck();
        movement.EvaluateGroundChecks();
        if (data.isGrounded && character.CheckStand())
        {
            movement.Stand();
        }
        Vector3 gravity = movement.GetGravityForce();
        float walk = movement.GetMovementForce();
        if (data.shouldPetrify)
        {
            walk *= 1f - data.passOutValue;
        }
        if (data.currentItem)
        {
            character.refs.items.AddGravity(gravity);
            character.refs.items.AddMovementForce(walk);
            character.refs.items.AddDrag(movement.drag);
        }
        Steer(movement, data, gravity, walk, share);
        movement.ResetFixedVars();
        return true;
    }

    private void Steer(CharacterMovement movement, CharacterData data, Vector3 gravity, float walk, float share)
    {
        float control = data.currentRagdollControll, step = Time.fixedDeltaTime;
        float pull = movement.animationForce * control, twist = movement.animationTorque * control * step;
        // What every part gets by its weight: its own (in the air), and where the legs go.
        Vector3 each = data.worldMovementInput_Lerp * (walk * control);
        if (!data.isGrounded)
        {
            each += gravity * (control * movement.balloonFloatMultiplier);
        }
        bool limp = control < 0.9f, bounced = control < 1f && LaunchFixes.InBounceFlight(data);
        float drag = Mathf.Lerp(1f, movement.drag, control);
        // (A joint's aim is felt softly: every other step is enough to follow evenly.)
        bool aims = since == until || since < until && (since & 1) == 0;
        Vector3 hipAt = hip.transform.position;
        for (int i = 0; i < parts.Length; i++)
        {
            Part part = parts[i];
            Bodypart body = part.body;
            Rigidbody rig = part.rig;
            if (aims && (object)part.joint != null)
            {
                Quaternion turn = share >= 1f ? part.turnTo : Between(part.turn, part.turnTo, share);
                part.joint.targetRotation = part.before * new Quaternion(-turn.x, -turn.y, -turn.z, turn.w) * part.after;
            }
            if (falls != limp)
            {
                body.ToggleUseGravity(limp);
            }
            if (!ownDrag)
            {
                body.Drag(movement.drag);
            }
            Vector3 speed = rig.linearVelocity, spin = rig.angularVelocity;
            if (ownDrag)
            {
                float keeps = bounced && speed.y > 0f ? movement.drag : drag;
                speed.x *= keeps;
                speed.y *= keeps;
                speed.z *= keeps;
                spin.x *= keeps;
                spin.y *= keeps;
                spin.z *= keeps;
            }
            if (control > 0f)
            {
                part.at.GetPositionAndRotation(out Vector3 at, out Quaternion facing);
                Turn(facing, part, share, twist, ref spin);
                if ((object)body != hip)
                {
                    Vector3 offset = share >= 1f ? part.offsetTo : Vector3.LerpUnclamped(part.offset, part.offsetTo, share);
                    if (offset != Vector3.zero)
                    {
                        float hard = pull * part.mass;
                        Vector3 force = new Vector3((hipAt.x + offset.x - at.x) * hard, (hipAt.y + offset.y - at.y) * hard, (hipAt.z + offset.z - at.z) * hard);
                        body.forcesToAdd += force;
                        if ((object)part.holder != null)
                        {
                            force *= -0.5f;
                            part.holder.forcesToAdd += force;
                            hip.forcesToAdd += force;
                        }
                    }
                }
            }
            // (What is handed to a part that has had its turn counts in the next step, as in the game.)
            Vector3 forces = body.forcesToAdd;
            body.forcesToAdd = default;
            float ratio = body.fixedDeltaTimeRatio * step, light = ratio / part.mass;
            speed.x += forces.x * light + each.x * ratio;
            speed.y += forces.y * light + each.y * ratio;
            speed.z += forces.z * light + each.z * ratio;
            rig.linearVelocity = speed;
            rig.angularVelocity = spin;
        }
        falls = limp;
    }

    /// <summary>Turned towards where the animation has it facing, and its head end up, by as much as each is off (in degrees).</summary>
    private static void Turn(Quaternion facing, Part part, float share, float twist, ref Vector3 spin)
    {
        // (forward and up of a turn, as Quaternion * Vector3 has them)
        float x2 = facing.x * 2f, y2 = facing.y * 2f, z2 = facing.z * 2f;
        float xx = facing.x * x2, yy = facing.y * y2, zz = facing.z * z2, xy = facing.x * y2, xz = facing.x * z2, yz = facing.y * z2, wx = facing.w * x2, wy = facing.w * y2, wz = facing.w * z2;
        Towards(xz + wy, yz - wx, 1f - (xx + yy), part.forward, part.forwardTo, share, twist, ref spin);
        Towards(xy - wz, 1f - (xx + zz), yz + wx, part.up, part.upTo, share, twist, ref spin);
    }

    private static void Towards(float x, float y, float z, Vector3 from, Vector3 to, float share, float twist, ref Vector3 spin)
    {
        float tx = from.x + (to.x - from.x) * share, ty = from.y + (to.y - from.y) * share, tz = from.z + (to.z - from.z) * share;
        float cx = y * tz - z * ty, cy = z * tx - x * tz, cz = x * ty - y * tx;
        float across = (float)Math.Sqrt(cx * cx + cy * cy + cz * cz);
        if (across < 1E-05f)
        {
            return;
        }
        // (The angle between them, from the cross and the dot product: the same as Vector3.Angle's, whatever their lengths.)
        float turned = (float)Math.Atan2(across, x * tx + y * ty + z * tz) * Mathf.Rad2Deg * twist / across;
        spin.x += cx * turned;
        spin.y += cy * turned;
        spin.z += cz * turned;
    }

    /// <summary>Between two turns, the short way.</summary>
    private static Quaternion Between(Quaternion from, Quaternion to, float share)
    {
        float other = from.x * to.x + from.y * to.y + from.z * to.z + from.w * to.w < 0f ? -share : share, one = 1f - share;
        float x = from.x * one + to.x * other, y = from.y * one + to.y * other, z = from.z * one + to.z * other, w = from.w * one + to.w * other;
        float length = (float)Math.Sqrt(x * x + y * y + z * z + w * w);
        return length < 1E-05f ? to : new Quaternion(x / length, y / length, z / length, w / length);
    }
}
