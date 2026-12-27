using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using BepInEx.Configuration;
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
/// Pulling a tick off by holding the key (tickpull, 17), with a second scout in the run: presses, and holds given up too soon,
/// leave it on; a whole hold takes 2 s and works every other time; with five on a scout who walks, the hold stays on the one it
/// was begun on; with full pockets the ones that fell at the scout's feet are in no one's way; a teammate's, and one's own with
/// a teammate close by; knocked out in the middle of it; and up to ascent 16 a press is enough.
/// </summary>
internal sealed partial class Runner
{
    private IEnumerator TickPullCheck() => TicksHeld(false);

    /// <summary>Knocked out in the middle of a hold, and the press of the ascents below 17 (tickout, 17).</summary>
    private IEnumerator TickOutCheck() => TicksHeld(true);

    private IEnumerator TicksHeld(bool outOnly)
    {
        Character local = Local;
        Interaction hand = Interaction.instance;
        if (!Rules.Enabled(Lvl.Hazards))
        {
            Info("the tick pulling checks are skipped", $"testing ascent {target} (the key is held from 17 on)");
            yield break;
        }
        ConfigEntry<bool> hazards = UltimateAscent.Plugin.AscentSwitches[Lvl.Hazards];
        bool hazardsWere = hazards.Value;
        UI_UseItemProgress ring = FindAnyObjectByType<UI_UseItemProgress>(FindObjectsInactive.Include);
        Protect(true);
        yield return UntilUp(local);
        RemoveTicks(local);
        Vector3 home = GroundUnder(local.Center);
        GameObject floor = RouteFloor(local.Center, out Vector3 ground);
        if (floor == null || ring == null)
        {
            Fail("room for the tick checks (a floor of 24 × 22 m), and the game's ring");
            yield break;
        }
        StandIn other = new StandIn();
        Harmony keys = new Harmony("UltimateAscent.SmokeTest.tickpull");
        bool spared = true, down = false;
        Action look = null;

        List<Bugfix> TicksOn(Character scout) => Bugfix.AllAttachedBugs.Where(pair => pair.Value == scout && pair.Key != null).Select(pair => pair.Key).ToList();
        void DownAtMyself() => local.data.lookValues = new Vector2(local.data.lookValues.x, -80f);
        void Each()
        {
            if (other.Scout != null)
            {
                Array.Clear(other.Scout.refs.afflictions.currentStatuses, 0, other.Scout.refs.afflictions.currentStatuses.Length);
                other.Scout.data.passedOut = other.Scout.data.fullyPassedOut = down;
                other.Scout.data.deathTimer = 0f;
                other.Stay();
            }
            if (spared)
            {
                Array.Clear(Afflictions.currentStatuses, 0, Afflictions.currentStatuses.Length);
            }
            look?.Invoke();
        }
        IEnumerator Frames(float seconds, Func<bool> until = null)
        {
            for (float end = Time.time + seconds; Time.time < end && (until == null || !until());)
            {
                Each();
                yield return null;
            }
        }
        Bugfix put = null;
        IEnumerator Put(Character scout, BodypartType part, Vector3? toward)
        {
            put = PutTick(scout, part, toward);
            yield return Frames(3f, () => Bugfix.AllAttachedBugs.ContainsKey(put));
            yield return Frames(0.4f);
        }
        Item bandage = SingletonAsset<ItemDatabase>.Instance.itemLookup.Values.Where(i => i.canUseOnFriend && !i.overrideFeedAngle).OrderBy(i => i.gameObject.name.Contains("Bandage") ? 0 : i.gameObject.name.Contains("Aid") ? 1 : 2).FirstOrDefault();
        // Empty pockets and hands, and nothing of these checks lying about.
        IEnumerator Tidy()
        {
            local.refs.items.EquipSlot(Optionable<byte>.None);
            yield return Frames(0.4f);
            foreach (byte slot in new byte[] { 0, 1, 2, 250 })
            {
                if (local.player.GetItemSlot(slot) is ItemSlot pocket && !pocket.IsEmpty())
                {
                    local.player.EmptySlot(Optionable<byte>.Some(slot));
                }
            }
            foreach (Item lying in FindObjectsByType<Item>(FindObjectsSortMode.None).Where(i => (A14_WorseItems.Ticks.IsTick(i) || i.itemID == bandage.itemID) && i.itemState == ItemState.Ground).ToList())
            {
                PhotonNetwork.Destroy(lying.gameObject);
            }
            yield return Frames(0.2f);
        }
        void Face()
        {
            other.Scout.data.lookValues = HelperFunctions.DirectionToLook(-local.data.lookDirection_Flat);
            other.Scout.data.lookDirection = -local.data.lookDirection;
        }
        // What the crosshair is on, and if on nothing, what there is to say about that.
        string Why()
        {
            if (hand.currentHovered != null)
            {
                return OnWhat();
            }
            CharacterData my = local.data;
            Bugfix near = TickFixes.Aimed(hand.distance + hand.area, local, null, out TickFixes.Aim aim, out float angle);
            float pitch = Mathf.Asin(Mathf.Clamp(MainCamera.instance.transform.forward.y, -1f, 1f)) * Mathf.Rad2Deg;
            return $"nothing (can interact {hand.canInteract}, out {my.passedOut}/{my.fullyPassedOut}, input {local.CanDoInput()}, stuck {my.currentStickyItem != null}, limp {my.fallSeconds:0.0} s, looking {pitch:0}°, {TicksOn(local).Count} tick(s) on them, one by the crosshair {near != null} ({aim}, {angle:0}°))";
        }
        string OnWhat() => hand.currentHovered switch { null => "nothing", Item lying => $"{lying.gameObject.name} ({lying.itemState})", Component thing => thing.GetType().Name, _ => "?" };

        // One hold of the key, from a key that was let go: until the game is done with it (or it was lost), or let go after so long.
        float took = 0f, reached = 0f, shown = 0f;
        bool off = false, again = false, bothPrompts = false;
        int got = 0, elsewhere = 0;
        List<string> insteadOf = new List<string>();
        IEnumerator Hold(float letGoAfter = 99f, string picture = null)
        {
            forcedPull = false;
            yield return Frames(0.12f);
            took = reached = shown = 0f;
            off = again = bothPrompts = false;
            elsewhere = 0;
            int items = TickItems(local);
            Bugfix onto = null;
            float began = -1f;
            forcedPull = true;
            for (float until = Time.time + 4f; Time.time < until;)
            {
                Each();
                float frame = Time.time;
                yield return null;
                // (What that frame came to.)
                Bugfix held = A17_TickPull.Held(hand);
                if (began >= 0f)
                {
                    took = frame - began;
                }
                if (held == null)
                {
                    if (began >= 0f)
                    {
                        break;
                    }
                    continue;
                }
                if (began < 0f)
                {
                    began = frame;
                    onto = held;
                }
                reached = hand.currentInteractableHeldTime;
                shown = ring.fill.enabled ? Mathf.Max(shown, ring.fill.fillAmount) : shown;
                bothPrompts |= GUIManager.instance.interactPromptPrimary.activeSelf && GUIManager.instance.interactPromptSecondary.activeSelf;
                elsewhere += TickFixes.Aimed(hand.distance + hand.area, local, null, out _, out _) != held ? 1 : 0;
                if (picture != null && took > 1.2f)
                {
                    Screenshot(picture);
                    picture = null;
                }
                if (took >= letGoAfter)
                {
                    break;
                }
            }
            if (letGoAfter < 10f)
            {
                forcedPull = false;
            }
            if (ReferenceEquals(onto, null))
            {
                insteadOf.Add(Why());
            }
            // The key held on (or let go) for a moment more: no second hold comes of it.
            yield return Frames(0.35f, () => again |= A17_TickPull.Held(hand) != null && letGoAfter > 10f);
            off = !ReferenceEquals(onto, null) && !Bugfix.AllAttachedBugs.ContainsKey(onto);
            got = TickItems(local) - items;
            forcedPull = false;
        }

        int whole = 0, worked = 0, wrong = 0;
        List<string> times = new List<string>();
        // Whole holds until the scout has no tick left.
        IEnumerator PullAll(Character scout, int most, string picture = null)
        {
            for (int i = 0; i < most && TicksOn(scout).Count > 0; i++)
            {
                yield return Hold(picture: i == 0 ? picture : null);
                times.Add($"{took:0.00}{(off ? " off" : "")}");
                whole++;
                worked += off ? 1 : 0;
                wrong += Mathf.Abs(took - A17_TickPull.HoldSeconds) > 0.08f || reached < A17_TickPull.HoldSeconds - 0.1f || shown < 0.9f || again || got != (off ? 1 : 0) ? 1 : 0;
            }
        }

        try
        {
            keys.Patch(AccessTools.Method(typeof(CharacterInput), nameof(CharacterInput.Sample)), postfix: new HarmonyMethod(typeof(Runner), nameof(ForcePull)));
            keys.Patch(AccessTools.Method(typeof(CharacterInput), nameof(CharacterInput.Sample)), postfix: new HarmonyMethod(typeof(Runner), nameof(ForceInput)));
            local.photonView.RPC("WarpPlayerRPC", RpcTarget.All, ground + Vector3.up * 1.2f, false);
            yield return new WaitForSeconds(1.5f);
            yield return UntilUp(local);
            yield return MakeStandIn(other, local.Center + Vector3.forward * 7f);
            yield return Tidy();
            if (outOnly)
            {
                goto Out;
            }

            // One on the back. The key mashed; let go after 1.7 s; and the eyes taken off it after 1 s, the key held on.
            look = DownAtMyself;
            yield return Put(local, BodypartType.Torso, Vector3.back);
            int had = TickItems(local), frames = 0;
            for (float end = Time.time + 1.2f; Time.time < end;)
            {
                Each();
                forcedPull = frames++ % 4 < 2;
                yield return null;
            }
            forcedPull = false;
            yield return Frames(0.3f);
            bool mashed = TicksOn(local).Contains(put) && TickItems(local) == had;
            Check("pressing the key, however often, does not pull a tick off (17)", mashed, $"mashed for 1.2 s: still on {TicksOn(local).Contains(put)}, {TickItems(local) - had} tick item(s) got");

            yield return Hold(1.7f);
            bool soon = !off && got == 0 && took >= 1.69f && shown > 0.8f && !ring.fill.enabled;
            string soonSaid = $"let go after {took:0.00} s (the ring at {shown * 100f:0}%): off {off}, the ring gone {!ring.fill.enabled}";
            yield return Frames(0.2f);
            forcedPull = true;
            yield return Frames(1f);
            bool begun = A17_TickPull.Held(hand) != null;
            look = () => local.data.lookValues = new Vector2(local.data.lookValues.x, 15f);
            yield return Frames(0.4f);
            bool lost = A17_TickPull.Held(hand) == null;
            look = DownAtMyself;
            bool anew = false;
            yield return Frames(2.6f, () => anew |= A17_TickPull.Held(hand) != null);
            forcedPull = false;
            Check("a hold given up too soon, or looked away from, leaves the tick on (17)", soon && begun && lost && !anew && TicksOn(local).Contains(put) && TickItems(local) == had,
                $"{soonSaid}; looked away after 1 s: held before {begun}, lost {lost}, begun anew with the key still down {anew}; still on {TicksOn(local).Contains(put)}");

            yield return PullAll(local, 14, "tick-held");
            Check("held for 2 s, the key pulls a tick off one's own back, if not the first time then another (17)", TicksOn(local).Count == 0 && whole > 0 && wrong == 0,
                $"{whole} hold(s), s: {string.Join(", ", times)}; ones that were not as they should be {wrong}");
            yield return Tidy();

            // Five at once on a scout who walks in circles, looking down.
            int before = whole;
            times.Clear();
            wrong = 0;
            float yaw = local.data.lookValues.x;
            look = () => local.data.lookValues = new Vector2(yaw, -80f);
            foreach ((BodypartType part, float front) in new[] { (BodypartType.Torso, 1f), (BodypartType.Torso, -1f), (BodypartType.Hip, -1f), (BodypartType.Arm_L, 1f), (BodypartType.Knee_R, 1f) })
            {
                PutTick(local, part, local.data.lookDirection_Flat * front);
            }
            yield return Frames(3f, () => TicksOn(local).Count == 5);
            int five = TicksOn(local).Count, strayed = 0, holdsStrayed = 0;
            look = () => local.data.lookValues = new Vector2(yaw += 110f * Time.deltaTime, -80f);
            forcedMove = new Vector2(0f, 1f);
            forcedSprint = false;
            forcingInput = true;
            Vector3 from = local.Center;
            float walked = 0f;
            for (int i = 0; i < 40 && TicksOn(local).Count > 0; i++)
            {
                yield return Hold();
                times.Add($"{took:0.00}{(off ? " off" : "")}");
                whole++;
                worked += off ? 1 : 0;
                strayed += elsewhere;
                holdsStrayed += elsewhere > 0 ? 1 : 0;
                walked += Vector3.Distance(local.Center, from);
                from = local.Center;
                wrong += Mathf.Abs(took - A17_TickPull.HoldSeconds) > 0.08f || reached < A17_TickPull.HoldSeconds - 0.1f || again || got != (off ? 1 : 0) ? 1 : 0;
            }
            forcingInput = false;
            Check("with five ticks on a walking scout no hold is lost to the tick next to it (17)", five == 5 && TicksOn(local).Count == 0 && wrong == 0,
                $"{five} ticks off in {whole - before} holds, s: {string.Join(", ", times)}; not as they should be {wrong}; no hold got, but on {(insteadOf.Count == 0 ? "-" : string.Join(", ", insteadOf))}; moved some {walked:0} m; the crosshair alone would have gone to another tick in {holdsStrayed} of these holds ({strayed} frames)");
            yield return Tidy();

            // Three on a scout who stands, the pockets full: the first pulled off goes to the hands, the others fall at the feet.
            local.photonView.RPC("WarpPlayerRPC", RpcTarget.All, ground + Vector3.up * 1.2f, false);
            look = null;
            yield return Frames(1.5f);
            yield return UntilUp(local);
            before = whole;
            times.Clear();
            insteadOf.Clear();
            wrong = 0;
            for (int i = 0; i < 3; i++)
            {
                local.player.AddItem(bandage.itemID, null, out _);
            }
            local.data.lookValues = Vector2.zero;
            look = DownAtMyself;
            foreach ((BodypartType part, float front) in new[] { (BodypartType.Torso, -1f), (BodypartType.Hip, -1f), (BodypartType.Knee_R, 1f) })
            {
                PutTick(local, part, Vector3.forward * front);
            }
            yield return Frames(3f, () => TicksOn(local).Count == 3);
            int three = TicksOn(local).Count;
            yield return PullAll(local, 30);
            int atFeet = FindObjectsByType<Item>(FindObjectsSortMode.None).Count(i => A14_WorseItems.Ticks.IsTick(i) && i.itemState == ItemState.Ground && Vector3.Distance(i.Center(), local.Center) < 2f);
            Check("with full pockets the ticks pulled off lie at one's feet, and the next ones can still be pulled off (17)", three == 3 && TicksOn(local).Count == 0 && wrong == 0 && atFeet == 2,
                $"{three} ticks off in {whole - before} holds, s: {string.Join(", ", times)}; not as they should be {wrong}; no hold got, but on {(insteadOf.Count == 0 ? "-" : string.Join(", ", insteadOf))}; {atFeet} lie at the feet");
            yield return Tidy();

            // A teammate close by, something for them in the hands: one's own tick is offered all the same, and so is the healing.
            other.Put(local.Center + Vector3.forward * 0.9f);
            yield return SpawnIntoHand(bandage);
            look = () =>
            {
                local.data.lookValues = new Vector2(0f, -60f);
                Face();
            };
            yield return Put(local, BodypartType.Torso, Vector3.back);
            yield return Frames(0.5f);
            bool theyAreThere = Under(false) is CharacterInteractible;
            bool mine = hand.currentHovered is Bugfix hovered && hovered == put;
            bool healing = GUIManager.instance.interactPromptSecondary.activeSelf;
            Check("one's own tick is offered with a teammate close by, and so is healing them (17)", theyAreThere && mine && healing,
                $"the game's way on the teammate {theyAreThere}; now on {OnWhat()}, one's own {mine}, healing offered {healing}");
            RemoveTicks(local);
            yield return Tidy();

            // A teammate's: the first with something for them in the hands.
            before = whole;
            times.Clear();
            insteadOf.Clear();
            wrong = 0;
            other.Put(local.Center + Vector3.forward * 1.3f);
            look = () =>
            {
                LookAtPoint(local, put != null ? put.transform.position + Vector3.down * 0.15f : other.Scout.Center);
                Face();
            };
            yield return SpawnIntoHand(bandage);
            yield return Put(other.Scout, BodypartType.Torso, Vector3.back);
            yield return Hold(1.5f, "tick-held-teammate");
            bool fed = bothPrompts && !off && local.data.currentItem != null && local.data.currentItem.itemID == bandage.itemID;
            yield return PullAll(other.Scout, 14);
            // ...the last one with them knocked out (they are carried with a key of their own, E is for the tick).
            foreach (BodypartType part in new[] { BodypartType.Arm_L, BodypartType.Knee_R })
            {
                down = part == BodypartType.Knee_R;
                yield return Put(other.Scout, part, Vector3.back);
                yield return PullAll(other.Scout, 14);
            }
            down = false;
            Check("a teammate's ticks come off the same way, also with them knocked out (17)", TicksOn(other.Scout).Count == 0 && whole - before >= 3 && wrong == 0 && fed,
                $"3 ticks off in {whole - before} holds, s: {string.Join(", ", times)}; not as they should be {wrong}; with a {bandage.GetItemName()} in the hands it stays there and is offered to them meanwhile {fed}");
            yield return Tidy();

            // The chance: the real holds so far, and the roll by itself.
            int comes = 0;
            for (int i = 0; i < 20000; i++)
            {
                comes += A17_TickPull.ComesOff() ? 1 : 0;
            }
            Check("a tick comes off after half of the holds (17)", Mathf.Abs(comes / 20000f - 0.5f) < 0.015f && worked > 0 && worked < whole,
                $"{worked} of the {whole} real holds; {comes / 200f:0.0}% of 20,000 rolls");

            // One's own once more: nothing of all this stays behind.
            other.Put(local.Center + Vector3.forward * 7f);
            local.data.lookValues = Vector2.zero;
            look = DownAtMyself;
            yield return Put(local, BodypartType.Torso, Vector3.back);
            Check("after all this one's own tick is offered as before (17)", hand.currentHovered is Bugfix, $"on {Why()}");
            RemoveTicks(local);
            goto Over;

        Out:
            // Ascent 17's rules off, as on the ascents below: the game's own press.
            hazards.Value = false;
            HostOptions.Invalidate();
            local.data.lookValues = Vector2.zero;
            look = DownAtMyself;
            yield return Put(local, BodypartType.Torso, Vector3.back);
            had = TickItems(local);
            bool there = hand.currentHovered is Bugfix;
            string seen = Why();
            forcedPull = true;
            yield return Frames(0.05f);
            forcedPull = false;
            yield return Frames(0.6f);
            Check("below ascent 17 a press still pulls a tick off", there && TicksOn(local).Count == 0 && TickItems(local) - had == 1,
                $"offered {there} (on {seen}); pressed for 0.05 s: {TicksOn(local).Count} left on, {TickItems(local) - had} tick item(s) got");
            hazards.Value = hazardsWere;
            HostOptions.Invalidate();
            yield return Tidy();

            // The bar full: the view goes limp with the scout (the game's own way), and one's own back is soon out of reach.
            yield return Put(local, BodypartType.Torso, Vector3.back);
            float lostAt = -1f;
            string then = "";
            spared = false;
            Protect(false);
            Afflictions.SetStatus(Status.Poison, 1f);
            for (float until = Time.time + 8f; Time.time < until && lostAt < 0f && local.data.passOutValue < 0.9f;)
            {
                if (!(hand.currentHovered is Bugfix))
                {
                    lostAt = local.data.passOutValue * 5f;
                    then = Why();
                }
                Each();
                yield return null;
            }
            Info("the bar full, a tick on one's own back stays within reach", lostAt < 0f ? "all the time" : $"for {lostAt:0.0} s, then the view has gone too limp with the scout: {then}");
            spared = true;
            Afflictions.SetStatus(Status.Poison, 0f);
            yield return Frames(15f, () => local.data.passOutValue <= 0f && hand.currentHovered is Bugfix);
            yield return Frames(1f);

            // Knocked out all of a sudden in the middle of a hold, the key held on.
            seen = Why();
            forcedPull = true;
            yield return Frames(1f);
            bool holding = A17_TickPull.Held(hand) == put && put != null && ring.fill.enabled;
            float at = hand.currentInteractableHeldTime;
            local.PassOutInstantly();
            yield return Frames(0.6f);
            bool knockedOut = local.data.passedOut;
            bool ringLeft = ring.fill.enabled, heldLeft = hand.currentHeldInteractible != null;
            forcedPull = false;
            Check("knocked out in the middle of a hold, the scout lets go, and no ring asks for the key to be held on (17)", knockedOut && holding && at > 0.5f && !ringLeft && !heldLeft,
                $"on {seen}; held for {at:0.00} s with the ring {holding}, then knocked out {knockedOut}; 0.6 s later, the key still down: ring {ringLeft}, held {heldLeft}, death timer {local.data.deathTimer:0.00}; the tick still on {Bugfix.AllAttachedBugs.ContainsKey(put)}");
            RemoveTicks(local);
            look = null;
            yield return Frames(12f, () => !local.data.passedOut && !local.data.fullyPassedOut);
            Protect(true);
            yield return Frames(1f);
            yield return UntilUp(local);

        Over:
            look = null;
        }
        finally
        {
            forcedPull = forcingInput = false;
            keys.UnpatchSelf();
            hazards.Value = hazardsWere;
            HostOptions.Invalidate();
            RemoveTicks(local);
            if (other.Scout != null)
            {
                RemoveTicks(other.Scout);
            }
            other.Remove();
            Destroy(floor);
            look = null;
            local.data.lookValues = Vector2.zero;
            local.photonView.RPC("WarpPlayerRPC", RpcTarget.All, home + Vector3.up * 1.2f, false);
            ClearStatuses(Afflictions);
            Protect(false);
        }
        yield return new WaitForSeconds(2f);
        Info("the tick pulling checks are over");
    }
}
