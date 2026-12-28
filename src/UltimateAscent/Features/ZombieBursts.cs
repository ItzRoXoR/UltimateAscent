using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using Photon.Pun;
using UltimateAscent.Core;
using UnityEngine;
using Object = UnityEngine.Object;

namespace UltimateAscent.Features;

/// <summary>
/// Ascent 17: a mushroom zombie that jumps at a scout and bites nobody bursts as it hits the ground, every time. It is the burst of the Shroomberry
/// that has one (<see cref="A14_Shroomberries"/>), under the zombie as it is under whoever ate the berry, and as strong as the berry's on that
/// ascent: it does no spores, it throws the scouts near it back and knocks them down. The zombie gets the little hop of the eater, lies there as long as
/// ever and goes on after the scouts; other zombies stay on their feet. The zombies on the peak (<see cref="PeakZombies"/>) do not burst: they fall and
/// lie there, as in the game.
/// <para>The game that owns the zombie (the host's) sees the jump end and the zombie hit the ground, and tells every game to let the burst off. Whether
/// it has bitten is known on the bitten scout's game alone: that one says so. Snapping at a scout as it climbs (<see cref="ZombieClimbs"/>)
/// is no jump.</para>
/// </summary>
internal static class ZombieBursts
{
    private const string BurstMessage = "zombieburst", BittenMessage = "zombiebit";

    /// <summary>What the zombie's burst is called, after the berry's name, so that it can be told from one.</summary>
    private const string OfAZombie = " (zombie)";

    /// <summary>The push up the eater of the berry gets (the game's).</summary>
    private const float Hop = 100f;

    /// <summary>Limp, it takes so long (s) at least to drop from its feet; its middle no higher than this above the ground (m), and no faster than this up or down (m/s), it has hit the ground.</summary>
    internal const float DropsFor = 0.3f, LiesWithin = 0.6f, Settled = 1.5f;

    /// <summary>So long (s) that near the ground it has hit it too, however fast it slides on down a slope; and lying still for so long on something that is no ground (in the sea), it bursts there.</summary>
    private const float Slides = 0.4f, LiesElsewhere = 2f;

    private sealed class Jump
    {
        /// <summary>When it was over (s; -1: not yet), and since when it has been near the ground, and still.</summary>
        internal float OverAt = -1f, NearSince = -1f, StillSince = -1f;
    }

    /// <summary>The zombies in a jump, or on their way down after one.</summary>
    private static readonly Dictionary<MushroomZombie, Jump> jumps = new Dictionary<MushroomZombie, Jump>();
    private static readonly List<MushroomZombie> done = new List<MushroomZombie>();

    private static bool given;

    /// <summary>For the tests: jumps begun, those that ended in a bite, and bursts (on this game's word, and let off here); and the last one's place.</summary>
    internal static int Jumps, Bitten, Bursts, Shown;
    internal static Vector3 LastAt;

    /// <summary>What it is made from (also got ready ahead, see <see cref="WarmUp"/>).</summary>
    internal static GameObject Prefab => Resources.Load<GameObject>(A14_Shroomberries.SporeBurst);

    internal static bool IsOne(AOE aoe) => aoe != null && aoe.name.EndsWith(OfAZombie, StringComparison.Ordinal);

    internal static void Reset() => jumps.Clear();

    internal static void Listen()
    {
        Net.Handle(BurstMessage, Show);
        Net.Handle(BittenMessage, args =>
        {
            if (args.Length > 0 && args[0] is int id && PhotonView.Find(id) is PhotonView view && view != null && view.TryGetComponent(out MushroomZombie zombie) && jumps.Remove(zombie))
            {
                Bitten++;
            }
        });
    }

    [HarmonyPatch(typeof(MushroomZombie), nameof(MushroomZombie.StartLunging))]
    private static class Jumping
    {
        private static void Postfix(MushroomZombie __instance)
        {
            if (__instance.currentState == MushroomZombie.State.Lunging && ZombieClimbs.Ours(__instance) && !PeakZombies.IsPeakZombie(__instance, out _))
            {
                Jumps++;
                jumps[__instance] = new Jump();
            }
        }
    }

    /// <summary>On the bitten scout's own game.</summary>
    [HarmonyPatch(typeof(MushroomZombie), nameof(MushroomZombie.OnBitCharacter))]
    private static class Bit
    {
        private static void Postfix(MushroomZombie __instance) => Net.SendTo(__instance.photonView.Controller, BittenMessage, __instance.photonView.ViewID);
    }

    /// <summary>Called every frame.</summary>
    internal static void Tick()
    {
        if (jumps.Count == 0)
        {
            return;
        }
        foreach (KeyValuePair<MushroomZombie, Jump> jump in jumps)
        {
            if (Over(jump.Key, jump.Value))
            {
                done.Add(jump.Key);
            }
        }
        foreach (MushroomZombie zombie in done)
        {
            jumps.Remove(zombie);
        }
        done.Clear();
    }

    /// <summary>Looks after one jump; true once there is nothing more to wait for.</summary>
    private static bool Over(MushroomZombie zombie, Jump jump)
    {
        if (zombie == null || !zombie.photonView.IsMine || !ZombieClimbs.Ours(zombie))
        {
            return true;
        }
        if (zombie.currentState == MushroomZombie.State.Lunging)
        {
            return false;
        }
        if (zombie.currentState != MushroomZombie.State.LungeRecovery && zombie.currentState != MushroomZombie.State.Dead)
        {
            // Up and about again without having hit the ground.
            return true;
        }
        if (jump.OverAt < 0f)
        {
            jump.OverAt = Time.time;
        }
        if (!HitTheGround(zombie.character, jump))
        {
            return false;
        }
        Bursts++;
        Net.SendAll(BurstMessage, zombie.character.Center);
        zombie.character.AddForceToBodyPart(zombie.character.GetBodypartRig(BodypartType.Hip), Vector3.zero, Vector3.up * Hop);
        return true;
    }

    private static bool HitTheGround(Character him, Jump jump)
    {
        if (Time.time - jump.OverAt < DropsFor)
        {
            return false;
        }
        bool still = Mathf.Abs(him.refs.hip.Rig.linearVelocity.y) <= Settled;
        bool near = Physics.Raycast(him.Center, Vector3.down, LiesWithin, HelperFunctions.terrainMapMask, QueryTriggerInteraction.Ignore);
        jump.StillSince = !still ? -1f : jump.StillSince < 0f ? Time.time : jump.StillSince;
        jump.NearSince = !near ? -1f : jump.NearSince < 0f ? Time.time : jump.NearSince;
        return near && (still || Time.time - jump.NearSince >= Slides) || still && Time.time - jump.StillSince >= LiesElsewhere;
    }

    /// <summary>On every game: the burst itself, which works on its own from here on (it goes off in the next frame).</summary>
    private static void Show(object[] args)
    {
        if (args.Length < 1 || !(args[0] is Vector3 at))
        {
            return;
        }
        GameObject prefab = Prefab;
        if (prefab == null)
        {
            if (!given)
            {
                given = true;
                Plugin.Log.LogWarning("The Shroomberry's burst was not found; zombies do not burst.");
            }
            return;
        }
        Object.Instantiate(prefab, at, Quaternion.identity).name = prefab.name + OfAZombie;
        LastAt = at;
        Shown++;
    }

    /// <summary>A zombie's burst goes past the zombies, the one that burst and all others.</summary>
    [HarmonyPatch(typeof(AOE), nameof(AOE.Explode))]
    private static class PastTheZombies
    {
        private static readonly MethodInfo find = AccessTools.Method(typeof(CharacterRagdoll), nameof(CharacterRagdoll.TryGetCharacterFromCollider));

        private static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
        {
            List<CodeInstruction> code = instructions.ToList();
            int at = code.FindIndex(instruction => instruction.Calls(find));
            if (at < 0 || code.FindIndex(at + 1, instruction => instruction.Calls(find)) >= 0)
            {
                Plugin.Log.LogWarning("Where an explosion looks for scouts was not found once; a zombie's burst knocks the other zombies down too.");
                return code;
            }
            // TryGetCharacterFromCollider(collider, out character)  ->  Find(collider, out character, this)
            code.Insert(at, new CodeInstruction(OpCodes.Ldarg_0).MoveLabelsFrom(code[at]));
            code[at + 1].opcode = OpCodes.Call;
            code[at + 1].operand = AccessTools.Method(typeof(PastTheZombies), nameof(Find));
            return code;
        }

        private static bool Find(Collider collider, out Character character, AOE aoe)
        {
            bool found = CharacterRagdoll.TryGetCharacterFromCollider(collider, out character);
            if (found && character != null && character.isZombie && IsOne(aoe))
            {
                character = null;
                return false;
            }
            return found;
        }
    }
}
