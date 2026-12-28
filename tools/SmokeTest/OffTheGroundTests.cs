using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using Photon.Pun;
using UltimateAscent.Core;
using UltimateAscent.Features;
using UltimateAscent.Features.Fixes;
using UnityEngine;
using Zorro.Core;
using Status = CharacterAfflictions.STATUSTYPE;

namespace UltimateAscent.SmokeTest;

/// <summary>
/// What the ground does ends where a scout leaves it, on every ascent. The Caldera (hotground): on an ordinary rock right over
/// the lava, up an Anti-Rope from it, over the same rock once the lava has it covered, on a wall, over open lava, on a Shelf
/// Fungus and a beanstalk, up in the air by the Initiative gem; each as in the game and with the fix. Water (outofwater, every
/// kind the map has): up an Anti-Rope out of it, jumping off that, thrown up by the gem, a plain jump.
/// </summary>
internal sealed partial class Runner
{
    /// <summary>What a lava burns the scout for, burn by burn, before the ascent makes it stronger.</summary>
    private static class LavaBurns
    {
        private static bool inside;
        internal static float Total, HighTotal, High = float.PositiveInfinity;
        internal static int Count, HighCount;

        internal static void Clear()
        {
            Total = HighTotal = 0f;
            Count = HighCount = 0;
        }

        internal static void Before() => inside = true;

        internal static void After() => inside = false;

        internal static void Added(CharacterAfflictions __instance, Status statusType, float amount)
        {
            if (!inside || statusType != Status.Hot || __instance.character != Character.localCharacter)
            {
                return;
            }
            Total += amount;
            Count++;
            if (__instance.character.Center.y > High)
            {
                HighTotal += amount;
                HighCount++;
            }
        }
    }

    /// <summary>The Caldera's lava is kept at this level (null: it goes its way).</summary>
    private static float? heldLava;

    private static bool HeldTide(Lava lava, ref bool __result)
    {
        if (heldLava == null || lava.name != "River")
        {
            return true;
        }
        Vector3 at = lava.transform.position;
        lava.transform.position = new Vector3(at.x, heldLava.Value, at.z);
        __result = true;
        return false;
    }

    /// <summary>The Anti-Rope Cannon's shot, straight at this ground.</summary>
    private static RopeAnchorWithRope AntiRope(Vector3 ground)
    {
        RopeShooter cannon = ItemByName("RopeShooterAnti")?.GetComponent<RopeShooter>();
        if (cannon == null)
        {
            return null;
        }
        GameObject spike = PhotonNetwork.Instantiate(cannon.ropeAnchorWithRopePref.name, ground + Vector3.up, Quaternion.identity, 0);
        spike.GetComponent<RopeAnchorProjectile>().photonView.RPC("GetShot", RpcTarget.AllBuffered, ground, 0.05f, cannon.length, Vector3.forward);
        return spike.GetComponent<RopeAnchorWithRope>();
    }

    private static void TakeRopeDown(RopeAnchorWithRope spike)
    {
        if (spike != null)
        {
            if (spike.rope != null)
            {
                PhotonNetwork.Destroy(spike.rope.photonView);
            }
            PhotonNetwork.Destroy(spike.gameObject);
        }
    }

    /// <summary>On the rope, by the climbing keys, until the chest is that high (its hands on it anywhere to begin with).</summary>
    private IEnumerator RopeTo(Rope rope, float height)
    {
        Character local = Local;
        for (int attempt = 0; attempt < 3 && !local.data.isRopeClimbing; attempt++)
        {
            local.photonView.RPC("GrabRopeRpc", RpcTarget.All, rope.photonView, 2);
            yield return new WaitForSeconds(0.4f);
        }
        for (float until = Time.time + 9f; Time.time < until && local.data.isRopeClimbing && Mathf.Abs(local.Center.y - height) > 0.12f;)
        {
            holdUp = local.Center.y < height;
            holdDown = !holdUp;
            local.data.currentStamina = 1f;
            yield return null;
        }
        holdUp = holdDown = false;
        for (float until = Time.time + 0.7f; Time.time < until;)
        {
            local.data.currentStamina = 1f;
            yield return null;
        }
    }

    /// <summary>The scout stays at this place in the air until told otherwise.</summary>
    private Vector3? hovers;

    private IEnumerator Hover()
    {
        Character local = Local;
        while (hovers.HasValue)
        {
            local.refs.ragdoll.HaltBodyVelocity(resetFallDamage: true);
            local.refs.ragdoll.MoveAllRigsInDirection(hovers.Value - local.Center);
            local.data.sinceGrounded = 0f;
            yield return new WaitForFixedUpdate();
        }
    }

    private static int SolidGround => HelperFunctions.terrainMapMask | HelperFunctions.DefaultMask;

    private static bool Room(Vector3 from, Vector3 to, float wide) => !Physics.CheckCapsule(from, to, wide, SolidGround, QueryTriggerInteraction.Ignore);

    private IEnumerator HotGroundCheck()
    {
        Character local = Local;
        Protect(true);
        if (Map.CurrentPlace != Place.Caldera)
        {
            MapHandler.JumpToSegment(Segment.Caldera);
            yield return new WaitForSeconds(8f);
        }
        Lava river = FindObjectsByType<Lava>(FindObjectsSortMode.None).FirstOrDefault(l => l.name == "River");
        if (!Map.InVolcano || river == null)
        {
            Fail("a Caldera with its lava", $"{Map.CurrentPlace}, lava {river != null}");
            yield break;
        }
        Action calm = CalmForMeasuring();
        Animator tide = river.GetComponent<Animator>();
        bool tideRan = tide != null && tide.enabled, pathHeld = CalderaPathEruptions.Held, straysHeld = StrayEruptions.Held;
        List<EruptionSpawner> spawners = FindObjectsByType<EruptionSpawner>(FindObjectsSortMode.None).Where(s => s.enabled).ToList();
        Harmony tests = new Harmony("UltimateAscent.SmokeTest.hotground");
        tests.Patch(AccessTools.Method(typeof(Lava), "Heat"), prefix: new HarmonyMethod(typeof(LavaBurns), nameof(LavaBurns.Before)) { priority = Priority.First + 100 },
            finalizer: new HarmonyMethod(typeof(LavaBurns), nameof(LavaBurns.After)));
        tests.Patch(AccessTools.Method(typeof(CharacterAfflictions), nameof(CharacterAfflictions.AddStatus)), prefix: new HarmonyMethod(typeof(LavaBurns), nameof(LavaBurns.Added)) { priority = Priority.First + 100 });
        tests.Patch(AccessTools.Method(typeof(CalderaTide), nameof(CalderaTide.Apply)), prefix: new HarmonyMethod(typeof(Runner), nameof(HeldTide)));
        tests.Patch(AccessTools.Method(typeof(CharacterInput), nameof(CharacterInput.Sample)), postfix: new HarmonyMethod(typeof(Runner), nameof(ClimbInput)));
        float strength = A15_StrongerAilments.Factor(Status.Hot);
        List<GameObject> made = new List<GameObject>();
        RopeAnchorWithRope spike = null;
        Vector3 started = local.Center;

        // As it lands on the bar, a second: in the game, and now.
        float game = 0f, now = 0f;
        IEnumerator Burns(float seconds, Action each = null)
        {
            foreach (bool off in new[] { true, false })
            {
                OffTheGround.Off = off;
                Shield(true);
                yield return null;
                LavaBurns.Clear();
                float from = Time.time;
                while (Time.time - from < seconds)
                {
                    local.data.currentStamina = 1f;
                    each?.Invoke();
                    yield return null;
                }
                (off ? ref game : ref now) = LavaBurns.Total * strength * 100f / (Time.time - from);
                Protect(true);
            }
        }
        string Rates() => $"in the game {game:0.0} heat a second, now {now:0.0}";
        bool Same() => game > 0.5f && Mathf.Abs(now - game) < game * 0.12f + 0.1f;
        float Over(float level) => local.Center.y - level;
        void Level(float at) => heldLava = at;

        try
        {
            CalderaPathEruptions.Held = StrayEruptions.Held = true;
            spawners.ForEach(s => s.enabled = false);
            if (tide != null)
            {
                tide.enabled = false;
            }
            Level(river.transform.position.y);
            yield return null;
            Bounds area = river.bounds;
            Info("the Caldera's lava", $"from x {area.min.x:0} to {area.max.x:0}, z {area.min.z:0} to {area.max.z:0}, at {river.transform.position.y:0.0}; every {river.heatRate:0.00} s {river.heat * 1.5f * strength * 100f:0.0} at its level (x{strength:0.0} on this ascent), "
                + $"none from {river.height:0} m up; the scout at {local.Center:0}");

            // An ordinary flat rock with nothing over it, the nearest one the tide could reach.
            System.Diagnostics.Stopwatch slice = System.Diagnostics.Stopwatch.StartNew();
            bool Inside(Vector3 at) => at.x > area.min.x + 3f && at.x < area.max.x - 3f && at.z > area.min.z + 3f && at.z < area.max.z - 3f;
            bool Below(Vector3 at, out RaycastHit hit) => Physics.Raycast(new Vector3(at.x, 818f, at.z), Vector3.down, out hit, 45f, SolidGround, QueryTriggerInteraction.Ignore);
            bool Plain(RaycastHit hit) => OffTheGround.IsGround(hit.collider) && hit.collider.GetComponentInParent<LavaRiver>() == null && hit.collider.GetComponentInParent<Lava>() == null
                && !hit.collider.GetComponents<CollisionModifier>().Any(c => c.statusType == Status.Hot || c.additionalMods.Any(m => m != null && m.statusType == Status.Hot));
            RaycastHit rock = default;
            int looked = 0;
            for (float off = 0f; off < 230f && rock.collider == null; off += 3f)
            {
                int around = Mathf.Max(1, Mathf.CeilToInt(off * 2f * Mathf.PI / 3f));
                for (int i = 0; i < around && rock.collider == null; i++)
                {
                    Vector3 at = started + Quaternion.Euler(0f, 360f * i / around, 0f) * Vector3.forward * off;
                    looked++;
                    if (Inside(at) && Below(at, out RaycastHit hit) && hit.point.y > 780.5f && hit.point.y < 800f && hit.normal.y > 0.96f && Plain(hit)
                        && Enumerable.Range(0, 8).All(k => Physics.Raycast(hit.point + Quaternion.Euler(0f, k * 45f, 0f) * Vector3.forward * 0.9f + Vector3.up, Vector3.down, out RaycastHit side, 1.3f, SolidGround)
                            && Mathf.Abs(side.point.y - hit.point.y) < 0.25f)
                        && Room(hit.point + Vector3.up * 1.2f, hit.point + Vector3.up * 16f, 0.9f))
                    {
                        rock = hit;
                    }
                }
                if (slice.ElapsedMilliseconds > 10)
                {
                    yield return null;
                    slice.Restart();
                }
            }
            if (rock.collider == null)
            {
                Fail("a flat rock over the lava", $"{looked} places looked at");
                yield break;
            }
            float top = rock.point.y;
            Level(top - 0.6f);
            Info("an ordinary rock", $"{rock.collider.name} ({LayerMask.LayerToName(rock.collider.gameObject.layer)}) at {rock.point:0.0}, the lava raised to 0.6 m under its top; {looked} places looked at");
            yield return WarpOnto(rock.point + Vector3.up * 1.2f);
            yield return UntilUp(local);
            yield return Burns(1.5f);
            float stands = Over(top), onRock = now;
            Check("standing on a rock right over the lava burns as in the game", local.data.isGrounded && Same(), $"{Rates()}; the chest {stands:0.00} m over the rock");

            // (A hop is no way out of it.)
            float hop = 0f;
            yield return Burns(2.4f, () =>
            {
                hop = Mathf.Max(hop, Over(top));
                pressJump = local.data.isGrounded;
                climbKeys = true;
            });
            climbKeys = false;
            Check("hopping on it burns as in the game", hop > stands + 0.5f && Same(), $"{Rates()}; the chest up to {hop:0.00} m over the rock");

            // Up an Anti-Rope planted on that rock.
            spike = AntiRope(rock.point);
            yield return new WaitForSeconds(6f);
            Rope rope = spike != null ? spike.rope : null;
            if (rope == null)
            {
                Fail("an Anti-Rope on that rock");
                yield break;
            }
            yield return WarpOnto(rock.point + Vector3.up * 1.2f);
            climbKeys = true;
            List<string> way = new List<string>();
            bool gone = true, fades = true;
            float last = float.PositiveInfinity;
            foreach (float high in new[] { 1.7f, 2.3f, 2.7f, 3.4f, 4.5f, 6.5f, 8.5f })
            {
                yield return RopeTo(rope, top + high);
                yield return Burns(1f);
                float chest = Over(top);
                way.Add($"{chest:0.0} m: {game:0.0} -> {now:0.0}{(local.data.isRopeClimbing ? "" : " (off the rope)")}");
                gone &= !local.data.isRopeClimbing || chest < OffTheGround.Gone + 0.05f || (now < 0.001f && (game > 0.5f || chest > 9f));
                fades &= now <= game + 0.3f && now <= last + 0.3f;
                last = now;
                if (high == 4.5f || high == 1.7f)
                {
                    Screenshot(high < 2f ? "hotground-rope-low" : "hotground-rope-high");
                }
            }
            Check("up an Anti-Rope from that rock its heat fades and is gone 3 m over it (the game: it goes on)", gone && fades && local.data.isRopeClimbing,
                "the chest over the rock, heat a second in the game and now: " + string.Join("; ", way));

            // The lava has the rock covered: open lava below, as in the game.
            yield return RopeTo(rope, top + 5.5f);
            Level(top + 0.5f);
            yield return new WaitForSeconds(0.5f);
            yield return Burns(1.5f);
            Check("with the rock covered by the lava, its heat rises to the scout on the rope as in the game", local.data.isRopeClimbing && Same(), $"{Rates()}; the chest {Over(top + 0.5f):0.0} m over the lava");
            Level(top - 0.6f);
            local.refs.ropeHandling.Stop();
            climbKeys = false;
            TakeRopeDown(spike);
            spike = null;

            // Thrown up from there by the Initiative gem.
            Item gem = ItemByName("Amulet_SuperJump");
            if (gem != null)
            {
                float[] burned = new float[2], peak = new float[2];
                int[] burns = new int[2];
                LavaBurns.High = top + OffTheGround.Gone + 0.2f;
                foreach (bool off in new[] { true, false })
                {
                    OffTheGround.Off = off;
                    yield return WarpOnto(rock.point + Vector3.up * 1.2f);
                    yield return UntilUp(local);
                    yield return SpawnIntoHand(gem);
                    Shield(true);
                    LavaBurns.Clear();
                    climbKeys = pressJump = true;
                    yield return new WaitForSeconds(0.25f);
                    held.GetComponent<Peak.Action_SuperJumpAmulet>().RunAction();
                    int k = off ? 0 : 1;
                    for (float until = Time.time + 5f; Time.time < until;)
                    {
                        peak[k] = Mathf.Max(peak[k], Over(top));
                        local.data.sinceGrounded = Mathf.Min(local.data.sinceGrounded, 0.5f);
                        yield return null;
                    }
                    climbKeys = false;
                    (burned[k], burns[k]) = (LavaBurns.HighTotal * strength * 100f, LavaBurns.HighCount);
                    Protect(true);
                    yield return UntilUp(local);
                }
                LavaBurns.High = float.PositiveInfinity;
                Check("in the air over that rock by the Initiative gem there is no heat", peak[1] > 3.6f && burns[0] > 3 && burns[1] == 0,
                    $"up to {peak[0]:0.0} and {peak[1]:0.0} m over the rock; more than 3.2 m up it burned for {burned[0]:0.0} in the game ({burns[0]} burns), {burned[1]:0.0} now ({burns[1]})");
                yield return PutAway(gem);
            }

            // Things scouts put up over that rock are no ground.
            yield return WarpOnto(rock.point + Vector3.up * 1.2f);
            GameObject shelf = PhotonNetwork.Instantiate("0_Items/" + ItemByName("ShelfShroom").GetComponent<ShelfShroom>().instantiateOnBreak.name, rock.point + Vector3.up * 5.5f, Quaternion.identity, 0);
            made.Add(shelf);
            yield return new WaitForSeconds(1.5f);
            Collider plank = shelf.GetComponentsInChildren<Collider>().FirstOrDefault(c => !c.isTrigger);
            if (plank != null)
            {
                Vector3 onIt = plank.bounds.center;
                foreach (Vector3 step in new[] { Vector3.zero, Vector3.right * 0.6f, Vector3.left * 0.6f, Vector3.forward * 0.6f, Vector3.back * 0.6f })
                {
                    if (plank.Raycast(new Ray(plank.bounds.center + step + Vector3.up * 5f, Vector3.down), out RaycastHit deck, 10f) && deck.normal.y > 0.8f)
                    {
                        onIt = deck.point;
                        break;
                    }
                }
                yield return WarpOnto(onIt + Vector3.up * 1.2f);
                yield return UntilUp(local);
                yield return Burns(1.2f);
                Check("standing on a Shelf Fungus over that rock there is no heat", local.data.isGrounded && Over(top) > 3.3f && game > 0.5f && now < 0.001f,
                    $"{Rates()}; the chest {Over(top):0.0} m over the rock, on the ground {local.data.isGrounded}; the fungus on layer {LayerMask.LayerToName(plank.gameObject.layer)}");
            }
            else
            {
                Fail("a Shelf Fungus to stand on", string.Join(", ", shelf.GetComponentsInChildren<Collider>().Select(c => c.name)));
            }
            PhotonNetwork.Destroy(shelf);
            made.Remove(shelf);

            yield return WarpOnto(rock.point + Vector3.up * 1.2f + Vector3.right * 0.5f);
            GameObject bean = PhotonNetwork.InstantiateRoomObject("MagicBeanVine", rock.point, Quaternion.identity, 0);
            made.Add(bean);
            bean.GetComponent<PhotonView>().RPC("RPC_GrowVine", RpcTarget.All, 14f, (float)PhotonNetwork.Time);
            for (float until = Time.time + 14f; Time.time < until && bean.GetComponent<MagicBeanVine>().currentLength < 13.9f;)
            {
                yield return null;
            }
            yield return new WaitForSeconds(0.5f);
            Vector3 stem = rock.point + Vector3.up * 6f, from = stem + Vector3.back * 6f;
            RaycastHit[] bark = Physics.RaycastAll(from, Vector3.forward, 8f, SolidGround, QueryTriggerInteraction.Ignore);
            RaycastHit face = bark.OrderBy(h => h.distance).FirstOrDefault(h => h.collider.GetComponentInParent<MagicBeanVine>() != null);
            if (face.collider != null)
            {
                climbKeys = true;
                yield return OnTheFace(face.point, face.normal);
                yield return Burns(1.2f);
                Check("climbing a beanstalk over that rock there is no heat", local.data.isClimbing && Over(top) > 3.3f && game > 0.5f && now < 0.001f,
                    $"{Rates()}; the chest {Over(top):0.0} m over the rock, climbing {local.data.isClimbing} ({(local.data.climbHit.collider != null ? local.data.climbHit.collider.name : "nothing")})");
                local.refs.climbing.StopAnyClimbing();
                climbKeys = false;
            }
            else
            {
                Fail("a beanstalk to climb", $"{bean.GetComponent<MagicBeanVine>().currentLength:0.0} m long; met {string.Join(", ", bark.Select(h => h.collider.name))}");
            }
            PhotonNetwork.Destroy(bean);
            made.Remove(bean);

            // A wall with the next rock well below: whoever holds on to it is on hot rock.
            Vector3 chestAt = default;
            RaycastHit wall = default;
            float foot = 0f;
            slice.Restart();
            for (float off = 0f; off < 200f && wall.collider == null; off += 4f)
            {
                int around = Mathf.Max(1, Mathf.CeilToInt(off * 2f * Mathf.PI / 5f));
                for (int i = 0; i < around && wall.collider == null; i++)
                {
                    Vector3 at = started + Quaternion.Euler(0f, 360f * i / around, 0f) * Vector3.forward * off;
                    if (!Inside(at) || !Below(at, out RaycastHit floor) || floor.point.y < 780.5f || floor.point.y > 798f || !Plain(floor))
                    {
                        continue;
                    }
                    Vector3 chest = floor.point + Vector3.up * 6.6f;
                    for (int k = 0; k < 8 && wall.collider == null; k++)
                    {
                        Vector3 to = Quaternion.Euler(0f, k * 45f, 0f) * Vector3.forward;
                        if (Physics.Raycast(chest, to, out RaycastHit hit, 5f, SolidGround, QueryTriggerInteraction.Ignore) && Mathf.Abs(hit.normal.y) < 0.2f && Vector3.Dot(hit.normal, -to) > 0.8f && Plain(hit)
                            && new[] { -1.4f, -0.7f, 0.7f, 1.4f }.All(d => Physics.Raycast(chest + Vector3.up * d, to, out RaycastHit near, 6f, SolidGround, QueryTriggerInteraction.Ignore) && Mathf.Abs(near.distance - hit.distance) < 0.4f)
                            && Room(chest + Vector3.down, chest + Vector3.up, 0.45f))
                        {
                            Vector3 body = hit.point + hit.normal * 0.7f;
                            if (Physics.Raycast(body, Vector3.down, out RaycastHit under, 9f, SolidGround, QueryTriggerInteraction.Ignore) && Plain(under) && under.distance > 5.2f && Room(body + Vector3.down * 4f, body + Vector3.up * 0.8f, 0.4f))
                            {
                                (wall, foot, chestAt) = (hit, under.point.y, body);
                            }
                        }
                    }
                }
                if (slice.ElapsedMilliseconds > 10)
                {
                    yield return null;
                    slice.Restart();
                }
            }
            if (wall.collider != null)
            {
                Level(foot - 0.6f);
                climbKeys = true;
                yield return OnTheFace(wall.point, wall.normal);
                yield return Burns(1.5f);
                Check("climbing a wall over the lava burns as in the game, however far the next rock is below", local.data.isClimbing && Over(foot) > 3.3f && Same(),
                    $"{Rates()}; climbing {local.data.isClimbing} ({wall.collider.name}), the chest {Over(foot):0.0} m over the next rock and {Over(heldLava.Value):0.0} m over the lava");
                local.refs.climbing.StopAnyClimbing();
                climbKeys = false;
            }
            else
            {
                Fail("a wall over the lava to climb", "none found");
            }

            // Open lava, no rock near.
            Level(784f);
            yield return new WaitForSeconds(0.5f);
            // (Whatever is solid over the lava counts as rock: nothing of it may be unseen.)
            Dictionary<string, int> unseen = new Dictionary<string, int>();
            int looks = 0, rocky = 0;
            slice.Restart();
            for (float x = area.min.x + 4f; x < area.max.x - 4f; x += 6f)
            {
                for (float z = area.min.z + 4f; z < area.max.z - 4f; z += 6f)
                {
                    looks++;
                    RaycastHit[] under = Physics.RaycastAll(new Vector3(x, 803f, z), Vector3.down, 18.8f, SolidGround, QueryTriggerInteraction.Ignore);
                    rocky += under.Length > 0 ? 1 : 0;
                    foreach (Collider solid in under.Select(h => h.collider).Distinct())
                    {
                        Renderer[] looksLike = (solid.GetComponentInParent<LODGroup>() is LODGroup group && group != null ? group.transform : solid.transform).GetComponentsInChildren<Renderer>();
                        if (OffTheGround.IsGround(solid) && !looksLike.Any(r => r.enabled && r.gameObject.activeInHierarchy))
                        {
                            string name = $"{(solid.transform.parent != null ? solid.transform.parent.name + "/" : "")}{solid.name} ({LayerMask.LayerToName(solid.gameObject.layer)}, {solid.GetType().Name})";
                            unseen[name] = (unseen.TryGetValue(name, out int before) ? before : 0) + 1;
                        }
                    }
                }
                if (slice.ElapsedMilliseconds > 10)
                {
                    yield return null;
                    slice.Restart();
                }
            }
            Info("what is solid over the lava", $"{looks} places looked at from 803 down to 784.2: {rocky} with something, {unseen.Values.Sum()} times something without a look of its own: {(unseen.Count == 0 ? "none" : string.Join("; ", unseen.OrderByDescending(u => u.Value).Take(14).Select(u => $"{u.Value}x {u.Key}")))}");
            Vector3? open = null;
            slice.Restart();
            for (float off = 0f; off < 220f && open == null; off += 4f)
            {
                int around = Mathf.Max(1, Mathf.CeilToInt(off * 2f * Mathf.PI / 5f));
                for (int i = 0; i < around && open == null; i++)
                {
                    Vector3 at = started + Quaternion.Euler(0f, 360f * i / around, 0f) * Vector3.forward * off;
                    if (Inside(at) && Enumerable.Range(0, 9).All(k => !Physics.Raycast(new Vector3(at.x, 797f, at.z) + (k == 8 ? Vector3.zero : Quaternion.Euler(0f, k * 45f, 0f) * Vector3.forward * 1.8f), Vector3.down, 12.7f, SolidGround, QueryTriggerInteraction.Ignore))
                        && Room(new Vector3(at.x, 786f, at.z), new Vector3(at.x, 795f, at.z), 0.8f))
                    {
                        open = new Vector3(at.x, 784f, at.z);
                    }
                }
                if (slice.ElapsedMilliseconds > 10)
                {
                    yield return null;
                    slice.Restart();
                }
            }
            if (open.HasValue)
            {
                List<string> over = new List<string>();
                bool same = true;
                hovers = open.Value + Vector3.up * 3f;
                local.photonView.RPC("WarpPlayerRPC", RpcTarget.All, hovers.Value, false);
                yield return new WaitForSeconds(0.3f);
                Coroutine hover = StartCoroutine(Hover());
                foreach (float high in new[] { 3f, 6f, 9f, 11f })
                {
                    hovers = open.Value + Vector3.up * high;
                    yield return new WaitForSeconds(0.8f);
                    yield return Burns(1.2f);
                    over.Add($"{Over(784f):0.0} m: {game:0.0} -> {now:0.0}");
                    same &= high > 10f ? now < 0.001f && game < 0.001f : high > 8.5f ? Mathf.Abs(now - game) < 0.6f : Same();
                }
                Check("over open lava its heat rises 10 m as in the game", same, "the chest over the lava, heat a second in the game and now: " + string.Join("; ", over));
                hovers = null;
                yield return new WaitForFixedUpdate();
                StopCoroutine(hover);
            }
            else
            {
                Fail("open lava with no rock near", "none found");
            }
            List<JungleVine> vines = FindObjectsByType<JungleVine>(FindObjectsSortMode.None).ToList();
            List<Collider> links = vines.SelectMany(v => v.GetComponentsInChildren<Collider>()).ToList();
            Info("the map's own vines are no ground either", $"{vines.Count} vines, {links.Count} links, {links.Count(OffTheGround.IsGround)} taken for ground");
        }
        finally
        {
            hovers = null;
            heldLava = null;
            OffTheGround.Off = false;
            LavaBurns.High = float.PositiveInfinity;
            climbKeys = holdUp = holdDown = holdGrab = pressJump = false;
            tests.UnpatchSelf();
            local.refs.climbing.StopAnyClimbing();
            TakeRopeDown(spike);
            foreach (GameObject thing in made.Where(t => t != null))
            {
                PhotonNetwork.Destroy(thing);
            }
            if (tide != null)
            {
                tide.enabled = tideRan;
            }
            spawners.Where(s => s != null).ToList().ForEach(s => s.enabled = true);
            CalderaPathEruptions.Held = pathHeld;
            StrayEruptions.Held = straysHeld;
            calm();
            Protect(true);
        }
        yield return WarpOnto(MapHandler.CurrentBaseCampSpawnPoint.position + Vector3.up * 1.2f);
    }

    /// <summary>What the water makes of the scout's own speed and jump at the moment (1 and 1: nothing).</summary>
    private static class WaterDrag
    {
        internal static float Move = 1f, Jump = 1f;

        internal static void Told(CharacterMovement __instance, float movement, float jump)
        {
            if (__instance.character == Character.localCharacter)
            {
                if (Time.fixedTime > at)
                {
                    (at, Move, Jump) = (Time.fixedTime, 1f, 1f);
                }
                Move = Mathf.Min(Move, movement);
                Jump = Mathf.Min(Jump, jump);
            }
        }

        private static float at;
    }

    private IEnumerator OutOfWaterCheck()
    {
        Character local = Local;
        Protect(true);
        Action calm = CalmForMeasuring();
        Harmony tests = new Harmony("UltimateAscent.SmokeTest.outofwater");
        tests.Patch(AccessTools.Method(typeof(CharacterMovement), nameof(CharacterMovement.SetWaterMovementModifier)), prefix: new HarmonyMethod(typeof(WaterDrag), nameof(WaterDrag.Told)));
        tests.Patch(AccessTools.Method(typeof(CharacterInput), nameof(CharacterInput.Sample)), postfix: new HarmonyMethod(typeof(Runner), nameof(ClimbInput)));
        Item gem = ItemByName("Amulet_SuperJump");
        string Drag() => $"speed x{WaterDrag.Move:0.00}, jumps x{WaterDrag.Jump:0.00}";
        bool Slowed() => WaterDrag.Move < 0.99f || WaterDrag.Jump < 0.99f;
        bool looking = true;
        IEnumerator NoGhosts()
        {
            while (looking)
            {
                if (Map.InGloom && Peak.GhostBallSpawner.Instance != null)
                {
                    Peak.GhostBallSpawner.Instance.tick = 0f;
                    SpiritsGone();
                }
                yield return null;
            }
        }
        StartCoroutine(NoGhosts());
        // (WarpOnto waits for the map's own ground: a water's bed is not everywhere of that.)
        IEnumerator Into(Vector3 bed)
        {
            for (int attempt = 0; attempt < 5; attempt++)
            {
                local.photonView.RPC("WarpPlayerRPC", RpcTarget.All, bed + Vector3.up * 1.2f, false);
                yield return new WaitForSeconds(1.2f);
                if (Vector3.Distance(local.Center, bed + Vector3.up) < 1.5f)
                {
                    break;
                }
            }
            yield return UntilUp(local);
        }
        try
        {
            foreach ((string name, Segment part) in new[] { ("the sea", Segment.Beach), ("the Roots", Segment.Tropics), ("the swamp", Segment.Caldera) })
            {
                if (part != Segment.Beach && Singleton<MapHandler>.Instance.GetCurrentSegment() != part)
                {
                    MapHandler.JumpToSegment(part);
                    yield return new WaitForSeconds(8f);
                }
                Vector3 home = part == Segment.Beach ? local.Center : MapHandler.CurrentBaseCampSpawnPoint.position;
                WaterZone[] waters = FindObjectsByType<WaterZone>(FindObjectsSortMode.None);

                // A place to stand in it, nothing over it, and water all the way for a leap from there.
                Vector3 floor = default, along = default;
                WaterZone water = null;
                System.Diagnostics.Stopwatch slice = System.Diagnostics.Stopwatch.StartNew();
                for (float off = 0f; off < 260f && water == null; off += 5f)
                {
                    int around = Mathf.Max(1, Mathf.CeilToInt(off * 2f * Mathf.PI / 6f));
                    for (int i = 0; i < around && water == null; i++)
                    {
                        Vector3 at = home + Quaternion.Euler(0f, 360f * i / around, 0f) * Vector3.forward * off;
                        WaterZone here = waters.Where(w => w.gameObject.activeInHierarchy && w.zoneBounds.Contains(new Vector3(at.x, w.zoneBounds.max.y - 0.05f, at.z))).OrderByDescending(w => w.zoneBounds.max.y).FirstOrDefault();
                        if (here == null)
                        {
                            continue;
                        }
                        float surface = here.zoneBounds.max.y;
                        bool Wet(Vector3 p, out RaycastHit bed) => Physics.Raycast(new Vector3(p.x, surface + 14f, p.z), Vector3.down, out bed, 16f, SolidGround, QueryTriggerInteraction.Ignore)
                            && bed.point.y < surface - 0.35f && bed.point.y > surface - 1.1f && Room(bed.point + Vector3.up * 0.7f, new Vector3(p.x, surface + 13f, p.z), 0.6f);
                        if (!Wet(at, out RaycastHit there))
                        {
                            continue;
                        }
                        for (int k = 0; k < 12 && water == null; k++)
                        {
                            Vector3 way = Quaternion.Euler(0f, k * 30f, 0f) * Vector3.forward;
                            if (Enumerable.Range(1, 7).All(d => Wet(there.point + way * d * 1.7f, out _)))
                            {
                                (water, floor, along) = (here, there.point, way);
                            }
                        }
                    }
                    if (slice.ElapsedMilliseconds > 10)
                    {
                        yield return null;
                        slice.Restart();
                    }
                }
                if (water == null)
                {
                    Info($"out of the water: {name} is skipped", $"no place in {waters.Length} waters to stand and leap from");
                    continue;
                }
                float top = water.zoneBounds.max.y;
                float Up() => Mathf.Min(local.GetBodypart(BodypartType.Foot_L).transform.position.y, local.GetBodypart(BodypartType.Foot_R).transform.position.y) - top;
                Vector2 look = new Vector2(Quaternion.LookRotation(along).eulerAngles.y, 0f);
                yield return Into(floor);
                Info($"{name}", $"{water.transform.parent?.name}/{water.name}, its surface at {top:0.0}, the scout in it at {floor:0.0} ({top - floor.y:0.0} m deep): {Drag()} standing, x{water.movementModifierJumping:0.00} in the air");

                // A plain jump out of it: as in the game.
                float[] highest = new float[2];
                bool[] kept = { true, true };
                foreach (bool off in new[] { true, false })
                {
                    OffTheGround.Off = off;
                    yield return Into(floor);
                    local.data.lookValues = look;
                    local.data.currentStamina = 1f;
                    climbKeys = holdUp = true;
                    yield return new WaitForSeconds(0.6f);
                    pressJump = true;
                    yield return new WaitForSeconds(0.15f);
                    for (float until = Time.time + 1.5f; Time.time < until && !(local.data.isGrounded && local.data.sinceJump > 0.3f);)
                    {
                        highest[off ? 0 : 1] = Mathf.Max(highest[off ? 0 : 1], Up());
                        kept[off ? 0 : 1] &= Slowed() || Up() > OffTheGround.Dry;
                        yield return null;
                    }
                    climbKeys = holdUp = false;
                }
                Check($"a jump out of {name} is as slow as in the game", kept[0] && kept[1], $"the feet up to {highest[0]:0.0} and {highest[1]:0.0} m over the surface, slowed all the way {kept[0]} and {kept[1]}");

                // Up an Anti-Rope standing in it, and off that with the jump key.
                RopeAnchorWithRope spike = AntiRope(floor);
                yield return new WaitForSeconds(6f);
                Rope rope = spike != null ? spike.rope : null;
                if (rope == null)
                {
                    Fail($"an Anti-Rope in {name}");
                    continue;
                }
                float[] flew = new float[2], rose = new float[2];
                string[] on = new string[2];
                bool[] slowed = new bool[2];
                foreach (bool off in new[] { true, false })
                {
                    int k = off ? 0 : 1;
                    OffTheGround.Off = off;
                    yield return Into(floor);
                    local.data.lookValues = look;
                    climbKeys = true;
                    yield return RopeTo(rope, top + 5f);
                    (on[k], slowed[k]) = ($"feet {Up():0.0} m over the surface{(local.data.isRopeClimbing ? "" : ", off the rope")}: {Drag()}", Slowed());
                    if (!off)
                    {
                        Screenshot($"outofwater-{name.Split(' ').Last().ToLowerInvariant()}");
                    }
                    float height = local.Center.y;
                    Vector3 began = local.Center;
                    local.data.currentStamina = 1f;
                    holdUp = pressJump = true;
                    for (float until = Time.time + 0.9f; Time.time < until;)
                    {
                        local.data.lookValues = look;
                        rose[k] = Mathf.Max(rose[k], local.Center.y - height);
                        yield return null;
                    }
                    flew[k] = Vector3.Dot(local.Center - began, along);
                    climbKeys = holdUp = false;
                    yield return UntilUp(local);
                    yield return new WaitForSeconds(0.5f);
                }
                Check($"up a rope out of {name} nothing of it is left (the game: it holds on)", slowed[0] && !slowed[1], $"in the game {on[0]}; now {on[1]}");
                Info($"a leap off that rope, the key for forwards held ({name})", $"in the first 0.9 s in the game {flew[0]:0.0} m far and {rose[0]:0.0} m up, now {flew[1]:0.0} m far and {rose[1]:0.0} m up");
                TakeRopeDown(spike);

                // Thrown up by the Initiative gem.
                if (gem != null)
                {
                    float[] far = new float[2], high = new float[2], held0 = new float[2];
                    foreach (bool off in new[] { true, false })
                    {
                        int k = off ? 0 : 1;
                        OffTheGround.Off = off;
                        for (int attempt = 0; attempt < 3; attempt++)
                        {
                            yield return Into(floor);
                            yield return SpawnIntoHand(gem);
                            local.data.lookValues = look;
                            climbKeys = holdUp = pressJump = true;
                            Vector3 began = local.Center;
                            yield return new WaitForSeconds(0.2f);
                            held.GetComponent<Peak.Action_SuperJumpAmulet>().RunAction();
                            float upFor = 0f, slowFor = 0f, told = -1f;
                            bool knocked = false;
                            List<string> way = new List<string>();
                            high[k] = 0f;
                            for (float since = Time.time; Time.time - since < 4.5f && !(Time.time - since > 0.8f && local.data.isGrounded);)
                            {
                                local.data.lookValues = look;
                                high[k] = Mathf.Max(high[k], Up());
                                knocked |= local.data.fallSeconds > 0f;
                                if (Up() > 1.15f)
                                {
                                    upFor += Time.deltaTime;
                                    slowFor += Slowed() ? Time.deltaTime : 0f;
                                }
                                far[k] = Vector3.Dot(local.Center - began, along);
                                if (Time.time - told > 0.4f)
                                {
                                    told = Time.time;
                                    way.Add($"{Up():0.0} up {far[k]:0.0} on{(Slowed() ? " slowed" : "")}{(local.data.fallSeconds > 0f ? " knocked over" : "")}");
                                }
                                yield return null;
                            }
                            held0[k] = upFor > 0f ? slowFor / upFor : -1f;
                            climbKeys = holdUp = false;
                            Info($"thrown up out of {name} by the gem, {(off ? "as in the game" : "now")}", $"{string.Join("; ", way)}{(knocked ? $"; it was knocked over ({string.Join(", ", Physics.OverlapSphere(local.Center, 2f, ~0, QueryTriggerInteraction.Collide).Where(c => c.GetComponentInParent<Character>() == null).Select(c => c.name).Distinct().Take(6))}): once more" : "")}");
                            yield return UntilUp(local);
                            if (!knocked)
                            {
                                break;
                            }
                        }
                    }
                    Check($"in the air over {name} by the Initiative gem nothing of it is left (the game: it holds on)", held0[0] > 0.9f && held0[1] >= 0f && held0[1] < 0.05f && far[1] > far[0],
                        $"in the game {high[0]:0.0} m up, {far[0]:0.0} m far, slowed for {held0[0] * 100f:0}% of the time up there; now {high[1]:0.0} m up, {far[1]:0.0} m far, slowed for {held0[1] * 100f:0}%");
                    yield return PutAway(gem);
                }
            }
        }
        finally
        {
            OffTheGround.Off = false;
            looking = false;
            climbKeys = holdUp = holdDown = pressJump = false;
            tests.UnpatchSelf();
            local.refs.climbing.StopAnyClimbing();
            calm();
            Protect(true);
        }
    }
}
