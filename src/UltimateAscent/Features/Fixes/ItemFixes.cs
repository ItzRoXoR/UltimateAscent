using System;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using Peak;
using Peak.Afflictions;
using Peak.Network;
using Photon.Pun;
using UltimateAscent.Core;
using UnityEngine;

namespace UltimateAscent.Features.Fixes;

/// <summary>
/// Game bugs of items, fixed on every ascent (the user's list of 2026-11-04), and the balloons' new pops.
/// <list type="bullet">
/// <item>A dropped or thrown item could end up inside the rock: the host makes it appear right where the hand held it,
/// and a held item pressed into a corner sits in the rock (a held item is pulled to the hand by a spring); what drops
/// out of the other slots (by the item-dropping rules, a scout passing out, the backpack among them, stacked half a
/// metre apart over the hip) and the backpack a scout drops to carry another appear where the game puts them, in
/// rock or not. Now every such item appears there only if nothing solid lies between the scout's middle and there;
/// otherwise just short of what does (several at once spaced along the way). The Warp Fungus's warps through
/// corners start here too (see <see cref="WarpFixes"/>).</item>
/// <item>A stick of dynamite could explode twice: its fuse and cooking set it off by separate ways, and a cooked stick
/// taken out of a backpack again exploded anew. Each stick now explodes once.</item>
/// <item>A checkpoint flag brought a scout back with none of the statuses it kept if they died invincible (milk, a
/// Shroomberry, a gem, Bing Bong's shield): the flag puts them back as any status is added, which invincibility keeps
/// off. The flag's statuses and thorns now come back; the invincibility goes on after.</item>
/// <item>Tied balloons now pop when they touch lava (a lava river, a lava pillar, or under the lava's surface) and in
/// an explosion that reaches them (the user's).</item>
/// <item>A lit Lantern, Faerie Lantern, Torch or Candle put in a backpack burns on there, but only the host's did: lighting
/// one changes only its holder's copy of its data, and the host, who fills the backpack and makes what shows in it, used
/// their own copy, still unlit, so a guest's went out. The guest's game now sends its copy just before the stash, ahead
/// of the stash's own message, so every game has it lit when the backpack takes it (the user's).</item>
/// <item>Such a lamp in a guest's backpack cost no charge: what a backpack shows is the host's, and only the host's game
/// burned its fuel down. As the guest took the backpack off, their game sent its own copy of all that is in there to
/// everyone, with the charge the lamp had been put in with; even one that had burned out in there was lit again. Every
/// game now burns the fuel in its own copy along with the host's (the user's, 2026-12-29).</item>
/// <item>The fuse of a lit stick of dynamite burned down the same way in one game only, that of whoever has the stick: put
/// in a backpack by a guest, it went on from where it had been as they picked the stick up (the host's copy), and as they
/// took the backpack off, from where it had been as it was put in (theirs). Every game's copy burns down along now.</item>
/// <item>A Candle guards everyone within 7 m of it from the gloom and its ghosts, but the game tells the other players only
/// of its flame, not that it guards (it does with a Faerie Lantern). So one lit in a scout's hand took the drowsiness off the
/// others within 5 m again, by a field of its own, but cleared the fog for none of them and kept no ghost off them; a guest's
/// didn't even keep the big ghost, which the host's game runs, off the guest. And one that burned out on the ground went on
/// guarding the guests. What a candle guards goes by its flame now, in every game (the user's, 2026-12-29).</item>
/// <item>Numbness (a Shroomberry, a Mandrake, ascent 22's spores) hides the stamina bar on its scout's screen. The game
/// ended it only when it ran out or the scout was revived, and a dead player's bar shows the scout they watch, so they
/// saw nobody's for up to two minutes. A dead scout is no longer numb, nor does a Shroomberry numb one who died in the
/// 3 s before it works (the user's; the game's blindness leaves a dead player's screen by itself).</item>
/// <item>The looks of Sunscreen, an Energy Drink, a Heat Pack and infinite stamina (with its rainbow on the stamina bar)
/// stayed on a dead player's screen the same way, over the scout they watch. They leave it with the scout's death (the
/// user's).</item>
/// <item>A coconut nobody has touched yet broke halfway when something hit it hard: the game puts an item that lies or
/// hangs still to sleep before its Start, which is what gives an item its data, and the break stops at reading how cooked
/// the coconut is. One half came out and the coconut stayed, whole. It has its data now before it breaks. (That is every
/// coconut on the beach, which the game fills in its Update; later parts it fills after it, where Start comes first. The
/// eggs of the mod's new nests are filled in an Update too.)</item>
/// <item>A half of a smashed coconut could fall through the ground, one coconut in nine: the game makes the halves at fixed
/// spots in the coconut, turned as it is just then, and a half is longer than the coconut is thick. One that pointed at the
/// ground had its middle in there, and the physics pushed it out on the wrong side. What something breaks into (a Beehive's
/// honeycombs too) now comes out far enough from the ground for the middle of each piece to be over it. And should a piece
/// be pushed through all the same in its first second, by the other half on top of it, it is put back (the user's).</item>
/// </list>
/// </summary>
internal static class ItemFixes
{
    /// <summary>How wide an item's way from the scout's middle to the hand is looked along for something solid.</summary>
    private const float DropRadius = 0.12f;

    /// <summary>How far short of what is in the way an item then appears, and how far apart several moved at once are kept.</summary>
    private const float DropShort = 0.05f;
    private const float DropApart = 0.25f;

    /// <summary>Where items were put short this frame (several dropped at once are spaced along their way).</summary>
    private static readonly List<Vector3> movedThisFrame = new List<Vector3>();
    private static int movedFrame = -1;

    /// <summary>For the tests: drops put short of something solid, second explosions held back, flags that brought statuses back past invincibility, balloons popped by lava or blasts.</summary>
    internal static int DropsMoved;
    internal static int RepeatBlasts;
    internal static int FlagsPastInvincibility;
    internal static int BalloonsPopped;
    internal static string LastPop = "";

    /// <summary>For the tests: lamps whose data a guest's game sent ahead of putting them in a backpack, and the game's way with what burns in somebody else's game again (to compare).</summary>
    internal static int LampsSentAhead;
    internal static bool BurnsInOneGame;

    /// <summary>How far the middle of a piece that breaks off is at least from the ground there, and how far behind the piece the ground is looked for.</summary>
    private const float PieceClear = 0.1f;
    private const float PieceLook = 0.3f;

    /// <summary>For so long (s) a new piece is watched, and it is put back so far (m) over the ground it was pushed through.</summary>
    private const float PieceWatched = 1f;
    private const float PieceBack = 0.02f;

    /// <summary>For the tests: what breaks leaves its pieces in the ground, as in the game (to compare); how often they were put farther out, and how often one was put back.</summary>
    internal static bool PiecesInTheGround;
    internal static int PiecesLifted;
    internal static int PiecesPutBack;

    /// <summary>For the tests: a dead scout's own effects stay on its player's screen, as in the game (and the banana peel's darkness).</summary>
    internal static bool ShownPastDeath;

    /// <summary>The dead scout's effects whose looks have been taken off the screen.</summary>
    private static readonly HashSet<Affliction> offScreen = new HashSet<Affliction>();

    private static readonly HashSet<string> exploded = new HashSet<string>();

    /// <summary>
    /// Every frame: this game's scout, once dead, is not numb, and the looks of its other effects go off the screen. Those
    /// effects themselves run on: the game gives a scout revived before they are over the drowsiness that follows an
    /// Energy Drink or a lollipop, and ended here it would be gone.
    /// </summary>
    internal static void Tick()
    {
        Character local = Character.localCharacter;
        GUIManager screen = GUIManager.instance;
        if (local == null || !local.data.dead || screen == null || ShownPastDeath)
        {
            offScreen.Clear();
            return;
        }
        local.refs.afflictions.RemoveAffliction(Affliction.AfflictionType.Numb);
        foreach (Affliction effect in local.refs.afflictions.afflictionList)
        {
            if (!offScreen.Add(effect))
            {
                continue;
            }
            switch (effect)
            {
                case Affliction_Sunscreen _:
                    screen.EndSunscreen();
                    break;
                case Affliction_FasterBoi _:
                    screen.EndEnergyDrink();
                    break;
                case Affliction_AdjustColdOverTime _:
                    screen.EndHeat();
                    break;
                case Affliction_InfiniteStamina _:
                    screen.EndSugarRush();
                    break;
            }
        }
    }

    internal static void Reset()
    {
        exploded.Clear();
    }

    private static readonly RaycastHit[] dropHits = new RaycastHit[16];

    private static int DropMask => HelperFunctions.AllPhysicalExceptCharacter | LayerMask.GetMask("InvisWall");

    /// <summary>Where an item dropped at this spot appears: there, or just short of the first thing solid between the dropper's middle and there.</summary>
    private static Vector3 ClearDrop(Character dropper, Vector3 spot) => dropper == null ? spot : ClearDrop(dropper.Center, spot, dropper.data.currentItem);

    internal static Vector3 ClearDrop(Vector3 from, Vector3 spot, Item held)
    {
        Vector3 way = spot - from;
        float length = way.magnitude;
        if (length < DropShort)
        {
            return spot;
        }
        Vector3 direction = way / length;
        float nearest = float.PositiveInfinity;
        int count = Physics.SphereCastNonAlloc(from, DropRadius, direction, dropHits, length, DropMask, QueryTriggerInteraction.Ignore);
        for (int i = 0; i < count; i++)
        {
            RaycastHit hit = dropHits[i];
            // What the sphere is already in at the scout's middle comes back at 0 with no point: their own body, what they hold.
            if (hit.collider == null || (hit.distance <= 0f && hit.point == Vector3.zero) || hit.collider.GetComponentInParent<Character>() != null
                || (held != null && hit.collider.transform.IsChildOf(held.transform)))
            {
                continue;
            }
            nearest = Mathf.Min(nearest, hit.distance);
        }
        if (float.IsPositiveInfinity(nearest))
        {
            return spot;
        }
        DropsMoved++;
        if (movedFrame != Time.frameCount)
        {
            movedFrame = Time.frameCount;
            movedThisFrame.Clear();
        }
        float reach = Mathf.Max(0f, nearest - DropShort);
        Vector3 put = from + direction * reach;
        while (reach > 0f && movedThisFrame.Any(p => Vector3.Distance(p, put) < DropApart))
        {
            reach = Mathf.Max(0f, reach - DropApart);
            put = from + direction * reach;
        }
        movedThisFrame.Add(put);
        return put;
    }

    [HarmonyPatch(typeof(CharacterItems), nameof(CharacterItems.DropItemRpc))]
    private static class ClearDropFromHand
    {
        private static void Prefix(CharacterItems __instance, ref Vector3 spawnPos)
        {
            if (PhotonNetwork.IsMasterClient)
            {
                spawnPos = ClearDrop(__instance.character, spawnPos);
            }
        }
    }

    [HarmonyPatch(typeof(CharacterItems), nameof(CharacterItems.DropItemFromSlotRPC))]
    private static class ClearDropFromSlot
    {
        private static void Prefix(CharacterItems __instance, ref Vector3 spawnPosition)
        {
            if (PhotonNetwork.IsMasterClient)
            {
                spawnPosition = ClearDrop(__instance.character, spawnPosition);
            }
        }
    }

    /// <summary>The scout whose backpack the game drops as they pick up another scout (the host makes it appear at the carried scout's middle).</summary>
    [ThreadStatic] private static Character carrying;

    [HarmonyPatch(typeof(CharacterCarrying), nameof(CharacterCarrying.RPCA_StartCarry))]
    private static class BackpackDroppedToCarry
    {
        private static void Prefix(Character ___character, out Character __state)
        {
            __state = carrying;
            carrying = ___character;
        }

        private static Exception Finalizer(Character __state, Exception __exception)
        {
            carrying = __state;
            return __exception;
        }
    }

    [HarmonyPatch(typeof(PhotonNetwork), nameof(PhotonNetwork.InstantiateItemRoom))]
    private static class ClearCarryDrop
    {
        private static void Prefix(ref Vector3 position)
        {
            if (carrying != null)
            {
                position = ClearDrop(carrying, position);
            }
        }
    }

    /// <summary>Whether this is a stick's first explosion on this game (a stick goes by its instance data, the same in and out of a backpack).</summary>
    private static bool FirstBlast(Item item)
    {
        if (item == null)
        {
            return true;
        }
        string stick = item.data != null && item.data.guid != Guid.Empty ? item.data.guid.ToString() : "view:" + item.GetInstanceID();
        return exploded.Add(stick);
    }

    [HarmonyPatch(typeof(Dynamite), "RPC_Explode")]
    private static class DynamiteOnce
    {
        private static bool Prefix(Dynamite __instance)
        {
            if (FirstBlast(__instance.item))
            {
                return true;
            }
            RepeatBlasts++;
            __instance.gameObject.SetActive(false);
            return false;
        }
    }

    [HarmonyPatch(typeof(ItemCooking), "CookingExplodeImpl")]
    private static class CookedDynamiteOnce
    {
        private static void Prefix(ItemCooking __instance, out GameObject __state)
        {
            __state = null;
            if (__instance.GetComponent<Dynamite>() == null || FirstBlast(__instance.item))
            {
                return;
            }
            // A stick that has exploded already: only the clearing up (out of the hand, off the map), no second blast.
            RepeatBlasts++;
            __state = __instance.explosionPrefab;
            __instance.explosionPrefab = null;
        }

        private static Exception Finalizer(ItemCooking __instance, GameObject __state, Exception __exception)
        {
            if (__state != null)
            {
                __instance.explosionPrefab = __state;
            }
            return __exception;
        }
    }

    [HarmonyPatch(typeof(Character), nameof(Character.TryCheckpoint))]
    private static class FlagPastInvincibility
    {
        private static void Prefix(Character __instance, out bool __state)
        {
            __state = __instance.data.isInvincible && __instance.WillDoCheckpoint(out _);
            if (__state)
            {
                __instance.data.isInvincible = false;
                __instance.data.isInvincibleMilk = false;
                FlagsPastInvincibility++;
            }
        }

        private static Exception Finalizer(Character __instance, bool __state, Exception __exception)
        {
            if (__state)
            {
                __instance.data.RecalculateInvincibility();
            }
            return __exception;
        }
    }

    private static void Pop(TiedBalloon balloon, string why)
    {
        if (balloon == null || !balloon.photonView.IsMine)
        {
            return;
        }
        BalloonsPopped++;
        LastPop = why;
        balloon.Pop();
    }

    [HarmonyPatch(typeof(TiedBalloonCollision), "OnCollisionEnter")]
    private static class BalloonPopsOnLava
    {
        private static void Postfix(TiedBalloonCollision __instance, Collision collision)
        {
            if (collision != null && collision.collider != null && ClimbFixes.IsLava(collision.collider.GetComponentInParent<CollisionModifier>()))
            {
                Pop(__instance.tiedBalloon, "lava");
            }
        }
    }

    private static readonly AccessTools.FieldRef<Lava, Bounds> LavaBounds = AccessTools.FieldRefAccess<Lava, Bounds>("bounds");

    /// <summary>Whether a spot is under a lava's surface, inside its area (as the game takes a scout to be in it).</summary>
    internal static bool InLava(Vector3 spot)
    {
        foreach (Lava lava in WholeMap.All<Lava>())
        {
            if (lava == null || !lava.isActiveAndEnabled)
            {
                continue;
            }
            Bounds area = LavaBounds(lava);
            if (area.size != Vector3.zero && spot.y < lava.transform.position.y && spot.x >= area.min.x && spot.x <= area.max.x && spot.z >= area.min.z && spot.z <= area.max.z)
            {
                return true;
            }
        }
        return false;
    }

    [HarmonyPatch(typeof(TiedBalloon), "FixedUpdate")]
    private static class BalloonPopsInLava
    {
        private static void Postfix(TiedBalloon __instance)
        {
            if (__instance != null && __instance.photonView.IsMine && __instance.rb != null && InLava(__instance.rb.position))
            {
                Pop(__instance, "lava");
            }
        }
    }

    /// <summary>A blast: an area effect that throws what it reaches (not a Shroomberry's spores, a cooked Toxic Drink's cloud, a Mandrake's scream, nor what True Final Ascent's events set off).</summary>
    private static bool IsBlast(AOE aoe) => aoe != null && aoe.range > 0f && aoe.knockback > 0f && !A14_Shroomberries.IsSporeBurst(aoe) && !ToxicDrink.IsBurst(aoe)
        && aoe.GetComponentInParent<Mandrake>() == null && !Compat.Tfa.Spawned(aoe) && !Compat.Tfa.Causing;

    [HarmonyPatch(typeof(AOE), nameof(AOE.Explode))]
    private static class BalloonPopsInBlast
    {
        private static void Postfix(AOE __instance)
        {
            if (!IsBlast(__instance))
            {
                return;
            }
            Vector3 at = __instance.transform.position;
            foreach (Character scout in Character.AllCharacters.Where(c => c != null && c.refs != null && c.refs.balloons != null))
            {
                foreach (TiedBalloon balloon in scout.refs.balloons.tiedBalloons.ToList())
                {
                    if (balloon != null && balloon.rb != null && Vector3.Distance(balloon.rb.position, at) <= __instance.range)
                    {
                        Pop(balloon, "blast");
                    }
                }
            }
        }
    }

    /// <summary>An item the game put to sleep before its Start has no data yet: it gets it here, as in Item.GetData, and the break goes on to its end.</summary>
    [HarmonyPatch(typeof(Breakable), nameof(Breakable.Break))]
    private static class UntouchedBreaks
    {
        private static void Prefix(Breakable __instance)
        {
            Item item = __instance.item;
            if (item != null && item.data == null)
            {
                item.data = new ItemInstanceData(Guid.NewGuid());
                ItemInstanceDataHandler.AddInstanceData(item.data);
            }
        }
    }

    /// <summary>
    /// The spots where the pieces of what breaks are made: moved out of the ground, all by the same way, if one piece would have its middle in there. (All of
    /// them, so that the pieces lie to each other as ever: moved alone, one would be made inside the other, which pushes it down again.)
    /// </summary>
    [HarmonyPatch(typeof(Breakable), nameof(Breakable.Break))]
    private static class PiecesOverTheGround
    {
        private static void Prefix(Breakable __instance, out int? __state)
        {
            __state = null;
            if (__instance.alreadyBroke || __instance.rig == null || PiecesInTheGround)
            {
                return;
            }
            __state = Item.ALL_ITEMS.Count;
            // (An egg's stick to the ground where it broke, but for the odd one that something else comes out of.)
            List<(int spot, Vector3 middle)> pieces = new List<(int, Vector3)>();
            if (!__instance.spawnsItemsKinematic)
            {
                Middles(__instance, __instance.instantiateOnBreak, pieces);
            }
            if (__instance.alternateChance > 0f)
            {
                Middles(__instance, __instance.alternateInstantiateOnBreak, pieces);
            }
            // What breaks is outside: its own shape keeps it there.
            Vector3 outside = __instance.rig.worldCenterOfMass, lift = Vector3.zero;
            for (int round = 0; round < 4; round++)
            {
                Vector3 before = lift;
                foreach ((int _, Vector3 middle) in pieces)
                {
                    if (GroundBefore(__instance.transform, outside, middle + lift, PieceLook, out RaycastHit ground))
                    {
                        lift += ground.normal * Mathf.Max(0f, PieceClear - Vector3.Dot(middle + lift - ground.point, ground.normal));
                    }
                }
                if (lift == before)
                {
                    break;
                }
            }
            if (lift == Vector3.zero)
            {
                return;
            }
            PiecesLifted++;
            Vector3[] spots = __instance.instantiatePoints.Select(s => s != null ? s.position + lift : Vector3.zero).ToArray();
            foreach ((int spot, Vector3 middle) in pieces)
            {
                // No room there (between two rocks): in the middle of what breaks.
                if (GroundBefore(__instance.transform, outside, middle + lift, 0f, out _))
                {
                    spots[spot] = __instance.instantiatePoints[spot].position + outside - middle;
                }
            }
            for (int i = 0; i < spots.Length; i++)
            {
                if (__instance.instantiatePoints[i] != null)
                {
                    __instance.instantiatePoints[i].position = spots[i];
                }
            }
        }

        /// <summary>The pieces (the last ones the game has heard of): watched for a moment. (An egg that sticks to the ground needs nobody to.)</summary>
        private static void Postfix(int? __state)
        {
            for (int i = __state ?? int.MaxValue; i < Item.ALL_ITEMS.Count; i++)
            {
                Item piece = Item.ALL_ITEMS[i];
                if (piece != null && piece.rig != null && !piece.rig.isKinematic)
                {
                    piece.gameObject.AddComponent<FreshPiece>().Watch(piece);
                }
            }
        }

        /// <summary>Where the middle of each piece would be, and the spot it is made at.</summary>
        private static void Middles(Breakable broken, List<GameObject> kinds, List<(int, Vector3)> pieces)
        {
            for (int i = 0; kinds != null && i < kinds.Count && i < broken.instantiatePoints.Count; i++)
            {
                if (kinds[i] != null && broken.instantiatePoints[i] != null)
                {
                    pieces.Add((i, broken.instantiatePoints[i].position + broken.instantiatePoints[i].rotation * MiddleOf(kinds[i])));
                }
            }
        }

        /// <summary>The middle of what the kind of item is solid with, seen from where it is put. (A prefab's colliders don't know their bounds.)</summary>
        private static Vector3 MiddleOf(GameObject kind)
        {
            Vector3 sum = Vector3.zero;
            int solid = 0;
            foreach (Collider part in kind.GetComponentsInChildren<Collider>())
            {
                Vector3? center = part.isTrigger ? null
                    : part is MeshCollider mesh ? mesh.sharedMesh != null ? mesh.sharedMesh.bounds.center : (Vector3?)null
                    : part is BoxCollider box ? box.center
                    : part is SphereCollider ball ? ball.center
                    : part is CapsuleCollider capsule ? capsule.center : (Vector3?)null;
                if (center != null)
                {
                    sum += part.transform.TransformPoint(center.Value);
                    solid++;
                }
            }
            return solid == 0 ? Vector3.zero : Quaternion.Inverse(kind.transform.rotation) * (sum / solid - kind.transform.position);
        }
    }

    /// <summary>The first thing on the way there, and a bit beyond, that is solid and stays where it is. (A ray meets a surface from outside only.)</summary>
    private static bool GroundBefore(Transform itself, Vector3 from, Vector3 to, float beyond, out RaycastHit ground)
    {
        ground = default;
        Vector3 way = to - from;
        float nearest = float.PositiveInfinity;
        int count = Physics.RaycastNonAlloc(from, way.normalized, dropHits, way.magnitude + beyond, DropMask, QueryTriggerInteraction.Ignore);
        for (int i = 0; i < count; i++)
        {
            RaycastHit hit = dropHits[i];
            if (hit.distance > 0f && hit.distance < nearest && (hit.rigidbody == null || hit.rigidbody.isKinematic) && !hit.collider.transform.IsChildOf(itself))
            {
                nearest = hit.distance;
                ground = hit;
            }
        }
        return nearest < float.PositiveInfinity;
    }

    /// <summary>
    /// A piece of something that broke, in its first second and in the game that made it: after every step of the physics, whether its middle has gone through
    /// a surface since the last one. If so, it is put back all of it over that, and goes no farther in.
    /// </summary>
    private sealed class FreshPiece : MonoBehaviour
    {
        private Item piece;
        private Vector3 last;
        private float until;

        internal void Watch(Item made)
        {
            piece = made;
            last = made.rig.worldCenterOfMass;
            until = Time.fixedTime + PieceWatched;
        }

        private void FixedUpdate()
        {
            Rigidbody body = piece != null ? piece.rig : null;
            if (body == null || body.isKinematic || piece.itemState != ItemState.Ground || Time.fixedTime > until)
            {
                Destroy(this);
                return;
            }
            Vector3 now = body.worldCenterOfMass;
            if (now != last && GroundBefore(transform, last, now, 0f, out RaycastHit ground))
            {
                // How far its lowest point is in there.
                float deep = 0f;
                foreach (Collider part in piece.colliders)
                {
                    if (part != null && part.enabled && !part.isTrigger && !(part is MeshCollider mesh && !mesh.convex))
                    {
                        deep = Mathf.Max(deep, Vector3.Dot(ground.point - part.ClosestPoint(now - ground.normal * 5f), ground.normal));
                    }
                }
                Vector3 back = ground.normal * (deep + PieceBack);
                body.position += back;
                body.linearVelocity -= ground.normal * Mathf.Min(0f, Vector3.Dot(body.linearVelocity, ground.normal));
                now += back;
                PiecesPutBack++;
            }
            last = now;
        }
    }

    /// <summary>Into a backpack on the ground (or held by someone).</summary>
    [HarmonyPatch(typeof(Backpack), nameof(Backpack.Stash))]
    private static class LitIntoBackpack
    {
        private static void Prefix(Character interactor) => SendLampAhead(interactor);
    }

    /// <summary>Into a backpack on someone's back.</summary>
    [HarmonyPatch(typeof(CharacterBackpackHandler), nameof(CharacterBackpackHandler.StashInBackpack))]
    private static class LitIntoWornBackpack
    {
        private static void Prefix(Character interactor) => SendLampAhead(interactor);
    }

    /// <summary>
    /// A guest about to put the lamp in their hands in a backpack: their copy of its data (lit or not, its fuel) goes to
    /// every other game first, by the game's own message, which the host then fills the backpack from. Whether it burns is
    /// taken from the lamp itself: with every inventory the host sends them while they hold it (as they put on a backpack,
    /// or somebody takes something out of theirs) their copy is the host's again, which never heard that it was lit.
    /// </summary>
    private static void SendLampAhead(Character interactor)
    {
        if (!PhotonNetwork.InRoom || PhotonNetwork.IsMasterClient || interactor == null || !interactor.IsLocal)
        {
            return;
        }
        Item item = interactor.data.currentItem;
        if (item == null || item.data == null || item.photonView == null)
        {
            return;
        }
        bool lit;
        if (item.TryGetComponent(out Lantern lantern))
        {
            lit = lantern.lit;
        }
        else if (item.TryGetComponent(out Candle candle))
        {
            lit = candle.lit;
        }
        else
        {
            return;
        }
        item.GetData<BoolItemData>(DataEntryKey.FlareActive).Value = lit;
        item.photonView.RPC(nameof(Item.SetItemInstanceDataRPC), RpcTarget.Others, item.data);
        LampsSentAhead++;
    }

    /// <summary>The Lantern, the Faerie Lantern and the Torch.</summary>
    [HarmonyPatch(typeof(Lantern), nameof(Lantern.UpdateFuel))]
    private static class LanternInBackpack
    {
        private static void Postfix(Lantern __instance) => BurnAlong(__instance, __instance.lit, __instance.startingFuel, ref __instance.fuel);
    }

    [HarmonyPatch(typeof(Candle), nameof(Candle.UpdateFuel))]
    private static class CandleAsItBurns
    {
        private static void Postfix(Candle __instance)
        {
            BurnAlong(__instance, __instance.lit, __instance.startingFuel, ref __instance.fuel);
            // Whoever's candle it is tells the others only of its flame: what it guards goes by that, wherever it is.
            if (__instance.gloomSafeZone.isLit != __instance.lit && !BurnsInOneGame)
            {
                __instance.gloomSafeZone.isLit = __instance.lit;
            }
        }
    }

    /// <summary>
    /// A lit stick of dynamite, in every frame and wherever it is: unless it is this game's own, which burns its fuse and blows it up, the fuse in this game's
    /// copy of its data burns down along. So whichever copy is passed on is right: the host's as a guest puts the stick in a backpack or is sent their
    /// inventory, a guest's as they take the backpack off.
    /// </summary>
    [HarmonyPatch(typeof(Dynamite), nameof(Dynamite.Update))]
    private static class FuseInEveryGame
    {
        private static void Postfix(Dynamite __instance)
        {
            if (!BurnsInOneGame && !__instance.photonView.IsMine && __instance.GetData<BoolItemData>(DataEntryKey.FlareActive).Value)
            {
                FloatItemData left = __instance.GetData(DataEntryKey.Fuel, __instance.SetupDefaultFuel);
                left.Value = Mathf.Max(0f, left.Value - Time.deltaTime);
            }
        }
    }

    /// <summary>
    /// A lamp in a backpack, in every frame: this game's copy of its data says whether it burns as one sees it (that comes from the host's all the time),
    /// and unless this game is the host's, which burns the fuel itself, the copy's fuel burns down along. It starts out right: the host sends the data with
    /// each lamp it puts there to be seen, and whatever charge the host sends later is taken on.
    /// </summary>
    private static void BurnAlong(ItemComponent lamp, bool lit, float full, ref float fuel)
    {
        Item item = lamp.item;
        if (item == null || item.itemState != ItemState.InBackpack || item.data == null || BurnsInOneGame)
        {
            return;
        }
        bool wentOut = false;
        if (item.data.TryGetDataEntry(DataEntryKey.FlareActive, out BoolItemData burns))
        {
            wentOut = burns.Value && !lit;
            burns.Value = lit;
        }
        if (lamp.HasAuthority())
        {
            return;
        }
        if ((lit || wentOut) && item.data.TryGetDataEntry(DataEntryKey.Fuel, out FloatItemData left))
        {
            // (As the host's burns out, this one may be a moment behind.)
            left.Value = lit ? Mathf.Max(0f, left.Value - Time.deltaTime) : left.Value < 1f ? 0f : left.Value;
            fuel = left.Value;
            item.SetUseRemainingPercentage(fuel / full);
        }
    }
}
