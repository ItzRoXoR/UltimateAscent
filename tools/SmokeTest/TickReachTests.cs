using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using Photon.Pun;
using UltimateAscent.Core;
using UltimateAscent.Features;
using UltimateAscent.Features.Fixes;
using UnityEngine;
using Zorro.Core;

namespace UltimateAscent.SmokeTest;

/// <summary>
/// Taking hold of a tick (tickreach, 17), with a second scout in the run: how far off it the crosshair may be, the game's
/// own way and the mod's measured on the same frames; pulled off with the key; and what else the crosshair is on keeps its place.
/// </summary>
internal sealed partial class Runner
{
    /// <summary>A tick on a scout's body part, at its surface toward a direction (none: the game's own place on the right knee).</summary>
    private static Bugfix PutTick(Character scout, BodypartType part, Vector3? toward)
    {
        object[] anchor = null;
        if (toward.HasValue)
        {
            Collider body = BodyCollider(scout, part);
            Vector3 surface = body.ClosestPoint(body.bounds.center + toward.Value.normalized * 2f);
            Vector3 local = scout.GetBodypartRig(part).transform.InverseTransformPoint(surface);
            anchor = new object[] { A17_Hazards.TickMarker, (int)part, local.x, local.y, local.z };
        }
        Bugfix tick = PhotonNetwork.Instantiate("BugfixOnYou", Vector3.zero, Quaternion.identity, 0, anchor).GetComponent<Bugfix>();
        tick.AttachBug(scout.photonView.ViewID);
        return tick;
    }

    private static IInteractible Under(bool wide)
    {
        TickFixes.Wide = wide;
        try
        {
            Interaction.instance.DoInteractableRaycasts(out IInteractible found);
            return found;
        }
        finally
        {
            TickFixes.Wide = true;
        }
    }

    /// <summary>What the crosshair would be on looking that way (the camera turned and back within the frame).</summary>
    private static IInteractible Under(bool wide, Vector3 way)
    {
        Transform camera = MainCamera.instance.transform;
        Quaternion was = camera.rotation;
        camera.rotation = Quaternion.LookRotation(way);
        IInteractible found = Under(wide);
        camera.rotation = was;
        return found;
    }

    private static Vector3 OffBy(Vector3 way, float angle, float round)
    {
        Vector3 side = Vector3.Cross(way, Vector3.up).normalized;
        return Quaternion.AngleAxis(round, way) * (Quaternion.AngleAxis(angle, side) * way);
    }

    /// <summary>How far off the tick, on average over eight ways, the crosshair still finds it (degrees).</summary>
    private static float FoundWithin(bool wide, Bugfix tick)
    {
        Vector3 way = (tick.transform.position - MainCamera.instance.transform.position).normalized;
        float sum = 0f;
        for (int round = 0; round < 8; round++)
        {
            for (float angle = 0f; angle < 45f && Under(wide, OffBy(way, angle, round * 45f)) is Bugfix found && found == tick; angle += 0.5f)
            {
                sum += 0.5f / 8f;
            }
        }
        return sum;
    }

    /// <summary>Tick items there are: in the slots, and lying about.</summary>
    private static int TickItems(Character local)
    {
        int slots = local.player.itemSlots.Append(local.player.GetItemSlot(250)).Count(s => !s.IsEmpty() && s.prefab != null && A14_WorseItems.Ticks.IsTick(s.prefab));
        return slots + FindObjectsByType<Item>(FindObjectsSortMode.None).Count(i => A14_WorseItems.Ticks.IsTick(i) && i.itemState == ItemState.Ground);
    }

    private static float reachTimes = 1f;

    /// <summary>What True Final Ascent does before the game looks for what the crosshair is on, for a scout who is not of the usual size.</summary>
    private static void ReachOfItsOwn(Interaction __instance, ref float overrideDistance)
    {
        overrideDistance = (overrideDistance == -1f ? __instance.distance : overrideDistance) * reachTimes;
    }

    private IEnumerator TickReachCheck()
    {
        Character local = Local;
        Interaction hand = Interaction.instance;
        if (!Rules.Enabled(Lvl.Hazards))
        {
            Info("the tick reach checks are skipped", $"testing ascent {target} (ticks anywhere on the body come from 17)");
            yield break;
        }
        Protect(true);
        yield return UntilUp(local);
        RemoveTicks(local);
        Vector3 home = GroundUnder(local.Center);
        GameObject floor = RouteFloor(local.Center, out Vector3 ground);
        if (floor == null)
        {
            Fail("room for the tick checks (a floor of 24 × 22 m)");
            yield break;
        }
        BepInEx.Configuration.ConfigEntry<bool> hazards = UltimateAscent.Plugin.AscentSwitches[Lvl.Hazards];
        bool hazardsWere = hazards.Value;
        StandIn other = new StandIn();
        List<GameObject> things = new List<GameObject> { floor };
        bool down = false;
        void Each()
        {
            if (other.Scout != null)
            {
                Array.Clear(other.Scout.refs.afflictions.currentStatuses, 0, other.Scout.refs.afflictions.currentStatuses.Length);
                other.Scout.data.passedOut = other.Scout.data.fullyPassedOut = down;
                other.Scout.data.deathTimer = 0f;
                other.Stay();
            }
            Array.Clear(Afflictions.currentStatuses, 0, Afflictions.currentStatuses.Length);
        }
        IEnumerator Frames(float seconds, Func<bool> until = null, Action each = null)
        {
            for (float end = Time.time + seconds; Time.time < end && (until == null || !until());)
            {
                Each();
                each?.Invoke();
                yield return null;
            }
        }
        try
        {
            local.photonView.RPC("WarpPlayerRPC", RpcTarget.All, ground + Vector3.up * 1.2f, false);
            yield return new WaitForSeconds(1.5f);
            yield return UntilUp(local);
            yield return MakeStandIn(other, local.Center + Vector3.forward * 7f);
            GameObject prefab = Resources.Load<GameObject>("BugfixOnYou");
            Info("the tick and the game's reach", $"{string.Join(", ", prefab.GetComponentsInChildren<Collider>(true).Select(c => $"{c.GetType().Name} on '{c.name}' ({LayerMask.LayerToName(c.gameObject.layer)}{(c.isTrigger ? ", trigger" : "")})"))}; reach {hand.distance} m, look-around {hand.area} m; {Character.AllCharacters.Count} scouts; eyes {MainCamera.instance.transform.position.y - ground.y:0.00} m up, middle {local.Center.y - ground.y:0.00}");

            // Their own ticks: the real view swept from straight up to straight down, the body as it stands and moves.
            List<string> swept = new List<string>();
            float leastNew = float.MaxValue;
            int unreachable = 0;
            (string name, string part, float front)[] spots =
            {
                ("the game's place, the right knee", "Knee_R", 0f), ("left foot", "Foot_L", 1f), ("left leg, behind", "Leg_L", -1f), ("hip, behind", "Hip", -1f),
                ("chest", "Torso", 1f), ("back", "Torso", -1f), ("left arm", "Arm_L", 1f), ("right hand", "Hand_R", 1f), ("back of the head", "Head", -1f),
            };
            foreach ((string name, string partName, float front) in spots)
            {
                if (!Enum.TryParse(partName, out BodypartType part) || BodyCollider(local, part) == null)
                {
                    Info("no such body part", partName);
                    continue;
                }
                float yaw = 0f;
                yield return Frames(0.7f, null, () => local.data.lookValues = new Vector2(yaw, 84f));
                Bugfix tick = PutTick(local, part, front == 0f ? (Vector3?)null : local.data.lookDirection_Flat * front);
                yield return Frames(3f, () => Bugfix.AllAttachedBugs.ContainsKey(tick));
                yield return Frames(0.2f, null, () => local.data.lookValues = new Vector2(yaw, 84f));
                float Pitch() => Mathf.Asin(Mathf.Clamp(MainCamera.instance.transform.forward.y, -1f, 1f)) * Mathf.Rad2Deg;
                float last = Pitch(), all = 0f, old = 0f, now = 0f, size = tick.transform.localScale.x;
                for (float pitch = 84f; pitch > -85f; pitch -= 100f * Time.deltaTime)
                {
                    Each();
                    local.data.lookValues = new Vector2(yaw, pitch);
                    yield return null;
                    float at = Pitch(), step = Mathf.Abs(at - last);
                    last = at;
                    all += step;
                    old += Under(false) is Bugfix a && a == tick ? step : 0f;
                    now += Under(true) is Bugfix b && b == tick ? step : 0f;
                }
                swept.Add($"{name} {old:0}° -> {now:0}°");
                leastNew = Mathf.Min(leastNew, now);
                unreachable += old < 0.5f ? 1 : 0;
                RemoveTicks(local);
                yield return null;
            }
            Check("a tick anywhere on oneself is found looking roughly its way (17)", swept.Count == spots.Length && leastNew >= 20f,
                $"of the 169° from straight up to straight down, the game's way -> now: {string.Join("; ", swept)}; never found the game's way: {unreachable} of {swept.Count}");

            // A teammate's, from 1 m and 1.6 m: how far off it the crosshair may be.
            foreach (float apart in new[] { 1f, 1.6f })
            {
                List<string> said = new List<string>();
                float least = float.MaxValue;
                other.Put(local.Center + Vector3.forward * apart);
                foreach ((string partName, float front) in new[] { ("Torso", 1f), ("Torso", -1f), ("Knee_R", 1f), ("Foot_L", 1f), ("Arm_L", 1f), ("Head", 1f) })
                {
                    BodypartType part = (BodypartType)Enum.Parse(typeof(BodypartType), partName);
                    if (BodyCollider(other.Scout, part) == null)
                    {
                        Info("no such body part on the stand-in", partName);
                        continue;
                    }
                    Bugfix tick = PutTick(other.Scout, part, Vector3.back * front);
                    yield return Frames(3f, () => Bugfix.AllAttachedBugs.ContainsKey(tick), () => LookAtPoint(local, other.Scout.Center));
                    yield return Frames(0.4f, null, () => LookAtPoint(local, other.Scout.Center));
                    float off = Vector3.Distance(tick.transform.position, MainCamera.instance.transform.position);
                    float old = Mathf.Tan(FoundWithin(false, tick) * Mathf.Deg2Rad) * off, now = Mathf.Tan(FoundWithin(true, tick) * Mathf.Deg2Rad) * off;
                    said.Add($"{partName}{(front < 0f ? " (far side)" : "")} at {off:0.0} m: {old * 100f:0} -> {now * 100f:0} cm");
                    least = Mathf.Min(least, now);
                    if (partName == "Torso" && front > 0f)
                    {
                        float half = tick.GetComponentInChildren<Collider>().bounds.extents.x;
                        tick.lifeTime = 60f;
                        yield return Frames(0.1f);
                        said.Add($"the same one fully grown ({half * 100f:0} -> {tick.GetComponentInChildren<Collider>().bounds.extents.x * 100f:0} cm from its middle to its edge): {Mathf.Tan(FoundWithin(false, tick) * Mathf.Deg2Rad) * off * 100f:0} -> {Mathf.Tan(FoundWithin(true, tick) * Mathf.Deg2Rad) * off * 100f:0} cm");
                    }
                    RemoveTicks(other.Scout);
                    yield return null;
                }
                Check($"a teammate's tick is found with the crosshair up to some 30 cm off it, {apart} m away (17)", said.Count >= 4 && least >= 0.25f, $"the game's way -> now: {string.Join("; ", said)}");
            }

            // Where another mod puts a reach of its own in (True Final Ascent does, for a scout it has made smaller or bigger).
            {
                other.Put(local.Center + Vector3.forward * 1.6f);
                Bugfix tick = PutTick(other.Scout, BodypartType.Torso, Vector3.back);
                yield return Frames(3f, () => Bugfix.AllAttachedBugs.ContainsKey(tick), () => LookAtPoint(local, other.Scout.Center));
                yield return Frames(0.4f, null, () => LookAtPoint(local, other.Scout.Center));
                float off = Vector3.Distance(tick.transform.position, MainCamera.instance.transform.position);
                float usual = FoundWithin(true, tick), given, small;
                HarmonyLib.Harmony reach = new HarmonyLib.Harmony("UltimateAscent.SmokeTest.reach");
                try
                {
                    reach.Patch(HarmonyLib.AccessTools.Method(typeof(Interaction), nameof(Interaction.DoInteractableRaycasts)), prefix: new HarmonyLib.HarmonyMethod(typeof(Runner), nameof(ReachOfItsOwn)));
                    reachTimes = 1.05f;
                    given = FoundWithin(true, tick);
                    reachTimes = 0.1f;
                    small = FoundWithin(true, tick);
                }
                finally
                {
                    reach.UnpatchSelf();
                }
                Check("with a reach another mod puts in (as True Final Ascent does for its Mini and Mega scouts), a tick is found just as well, but only within it (17)",
                    usual > 3f && Mathf.Abs(given - usual) < 1.5f && small <= 0f, $"{off:0.0} m away: found up to {usual:0.0}° off it; with 1.05 times the reach put in up to {given:0.0}°, with a tenth of it up to {small:0.0}°");
                RemoveTicks(other.Scout);
                yield return null;
            }

            // With the key, as up to ascent 16 (from 17 on it has to be held, see tickpull): one on the back looking down, one on a
            // teammate 20 cm beside the crosshair; the key mashed, one tick each.
            foreach (bool mine in new[] { true, false })
            {
                Character scout = mine ? local : other.Scout;
                other.Put(local.Center + Vector3.forward * (mine ? 7f : 1.3f));
                yield return Frames(0.5f, null, () => local.data.lookValues = new Vector2(0f, 0f));
                Bugfix tick = PutTick(scout, BodypartType.Torso, Vector3.back);
                yield return Frames(3f, () => Bugfix.AllAttachedBugs.ContainsKey(tick));
                void Look()
                {
                    if (mine)
                    {
                        local.data.lookValues = new Vector2(0f, -80f);
                    }
                    else if (tick != null)
                    {
                        LookAtPoint(local, tick.transform.position + Vector3.right * 0.2f);
                    }
                }
                yield return Frames(0.8f, null, Look);
                bool hovered = hand.currentHovered is Bugfix h && h == tick;
                bool oldWay = Under(false) is Bugfix o && o == tick;
                string prompt = GUIManager.instance.interactPromptPrimary.activeInHierarchy ? GUIManager.instance.interactPromptText.text : "none";
                Screenshot(mine ? "tick-own-back" : "tick-teammate");
                yield return null;
                hazards.Value = false;
                HostOptions.Invalidate();
                yield return Frames(0.1f, null, Look);
                int before = TickItems(local);
                int frame = 0;
                yield return Frames(1.2f, null, () =>
                {
                    Look();
                    local.input.interactIsPressed = frame++ % 4 < 2;
                });
                int got = TickItems(local) - before;
                bool gone = !Bugfix.AllAttachedBugs.Any(pair => pair.Value == scout);
                hazards.Value = hazardsWere;
                HostOptions.Invalidate();
                Check(mine ? "a tick on one's own back comes off with the key, looking down (up to 16)" : "a teammate's tick comes off with the key, the crosshair 20 cm beside it (up to 16)",
                    hovered && !oldWay && gone && got == 1, $"shown {hovered} (prompt '{prompt}'; the game's way {oldWay}); the key mashed for 1.2 s: gone {gone}, {got} tick item(s) got");
                RemoveTicks(scout);
            }

            // What else is there keeps its place. A knocked-out teammate with a tick on the knee: carried, but for the tick itself
            // (with E, as in the game: with the mod's own key for it E is free for the tick, see carrykey).
            UltimateAscent.Plugin.CarryByKey.Value = false;
            other.Put(local.Center + Vector3.forward * 1.3f);
            Bugfix knee = PutTick(other.Scout, BodypartType.Knee_R, Vector3.back);
            down = true;
            yield return Frames(3f, () => Bugfix.AllAttachedBugs.ContainsKey(knee));
            knee.lifeTime = 60f;
            yield return Frames(0.8f, null, () => LookAtPoint(local, other.Scout.Center));
            CharacterInteractible body = other.Scout.refs.interactible;
            int carried = 0, kept = 0, onTick = 0, taken = 0;
            Vector3 eye = MainCamera.instance.transform.position;
            Vector3 toKnee = knee.transform.position - eye;
            float big = knee.GetComponentInChildren<Collider>().bounds.extents.x;
            for (float angle = 0f; angle < 45f; angle += 1.5f)
            {
                for (int round = 0; round < 16; round++)
                {
                    Vector3 way = OffBy(toKnee.normalized, angle, round * 22.5f);
                    float past = Vector3.Cross(way, toKnee).magnitude;
                    if (past < 0.1f)
                    {
                        onTick++;
                        taken += Under(true, way) is Bugfix ? 1 : 0;
                    }
                    else if (past > TickFixes.Core + 0.02f && ReferenceEquals(Under(false, way), body))
                    {
                        carried++;
                        kept += ReferenceEquals(Under(true, way), body) ? 1 : 0;
                    }
                }
            }
            Check("a knocked-out teammate with a tick can still be picked up beside it, and the tick pulled off (17)", carried > 10 && kept == carried && onTick > 3 && taken == onTick,
                $"a fully grown tick ({big * 100f:0} cm from its middle to its edge): picked up at {kept} of {carried} places more than 17 cm off its middle; the tick at {taken} of {onTick} within 10 cm of it");
            down = false;
            UltimateAscent.Plugin.CarryByKey.Value = true;

            // Something in the hands for them: the tick shows, and they can still be fed.
            Item bandage = SingletonAsset<ItemDatabase>.Instance.itemLookup.Values.Where(i => i.canUseOnFriend && !i.overrideFeedAngle).OrderBy(i => i.gameObject.name.Contains("Bandage") ? 0 : i.gameObject.name.Contains("Aid") ? 1 : 2).FirstOrDefault();
            if (bandage == null)
            {
                Fail("an item to feed or heal a teammate with");
                yield break;
            }
            yield return SpawnIntoHand(bandage);
            RemoveTicks(other.Scout);
            Bugfix chest = PutTick(other.Scout, BodypartType.Torso, Vector3.back);
            void Face()
            {
                other.Scout.data.lookValues = HelperFunctions.DirectionToLook(-local.data.lookDirection_Flat);
                other.Scout.data.lookDirection = -local.data.lookDirection;
                if (chest != null)
                {
                    LookAtPoint(local, chest.transform.position + Vector3.down * 0.15f);
                }
            }
            yield return Frames(1f, null, Face);
            Face();
            bool fedBefore = ReferenceEquals(Under(false), body);
            bool tickShown = hand.currentHovered is Bugfix;
            bool feeds = hand.hasValidTargetCharacter && ReferenceEquals(hand.bestCharacter, body);
            bool both = GUIManager.instance.interactPromptPrimary.activeSelf && GUIManager.instance.interactPromptSecondary.activeSelf;
            Screenshot("tick-and-feeding");
            yield return null;
            Check("a teammate with a tick can still be fed or healed, with the tick offered too (17)", fedBefore && tickShown && feeds && both,
                $"{bandage.GetItemName()} in hand; the game's way on the teammate {fedBefore}; now the tick shown {tickShown}, the teammate still the one to be fed {feeds}; prompts '{GUIManager.instance.interactPromptText.text}' and '{GUIManager.instance.secondaryInteractPromptText.text}' both {both}");
            RemoveTicks(other.Scout);

            // An item beside a teammate's tick, and one at one's feet with a tick on the knee: aimed at, it is the item.
            List<string> picks = new List<string>();
            bool right = true;
            foreach (bool mine in new[] { false, true })
            {
                Character scout = mine ? local : other.Scout;
                other.Put(local.Center + Vector3.forward * (mine ? 7f : 1.3f));
                Bugfix tick = PutTick(scout, BodypartType.Knee_R, mine ? (Vector3?)null : Vector3.back);
                yield return Frames(3f, () => Bugfix.AllAttachedBugs.ContainsKey(tick));
                yield return Frames(0.3f);
                Vector3 place = mine ? ground + (local.Center - ground) - Vector3.up * (local.Center.y - ground.y - 0.15f) + Vector3.forward * 0.8f : tick.transform.position + Vector3.right * 0.3f + Vector3.back * 0.05f;
                Item lying = PhotonNetwork.InstantiateItemRoom(bandage.gameObject.name, place, Quaternion.identity).GetComponent<Item>();
                things.Add(lying.gameObject);
                Rigidbody rig = lying.GetComponent<Rigidbody>();
                rig.isKinematic = true;
                yield return Frames(0.6f, null, () =>
                {
                    rig.isKinematic = true;
                    LookAtPoint(local, lying.Center());
                });
                Vector3 from = MainCamera.instance.transform.position;
                bool oldItem = ReferenceEquals(Under(false, lying.Center() - from), lying);
                bool item = ReferenceEquals(Under(true, lying.Center() - from), lying);
                bool onIt = Under(true, tick.transform.position - from) is Bugfix;
                picks.Add($"{(mine ? "at one's feet" : "beside a teammate's")}, {Vector3.Angle(lying.Center() - from, tick.transform.position - from):0}° from the tick: the item {item} (the game's way {oldItem}), on the tick the tick {onIt}");
                right &= oldItem && item && onIt;
                RemoveTicks(scout);
                PhotonNetwork.Destroy(lying.gameObject);
                yield return null;
            }
            Check("an item near a tick is still picked up when aimed at (17)", right, string.Join("; ", picks));
        }
        finally
        {
            TickFixes.Wide = true;
            hazards.Value = hazardsWere;
            HostOptions.Invalidate();
            UltimateAscent.Plugin.CarryByKey.Value = true;
            RemoveTicks(local);
            if (other.Scout != null)
            {
                RemoveTicks(other.Scout);
            }
            other.Remove();
            foreach (GameObject thing in things.Where(g => g != null && g != floor))
            {
                PhotonNetwork.Destroy(thing);
            }
            Destroy(floor);
            local.data.lookValues = Vector2.zero;
            local.photonView.RPC("WarpPlayerRPC", RpcTarget.All, home + Vector3.up * 1.2f, false);
            ClearStatuses(Afflictions);
            Protect(false);
        }
        yield return new WaitForSeconds(2f);
        Info("the tick reach checks are over");
    }
}
