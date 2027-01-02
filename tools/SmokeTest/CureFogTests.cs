using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using Peak;
using Photon.Pun;
using UltimateAscent.Core;
using UltimateAscent.Features;
using UnityEngine;
using Status = CharacterAfflictions.STATUSTYPE;

namespace UltimateAscent.SmokeTest;

/// <summary>
/// "-Only curefog" (17; a map with a Gloom): a Cure-All clears the small spirits' white fog (the user, 2027-01-02), drunk with the button held, fed to the
/// scout by another player, or burst at their feet; neither a First Aid Kit nor a burst out of reach does. (Held up here: by itself it is gone 1.5 s after the
/// scout is back on their feet.) One drunk while the spirit still circles them keeps that spirit from blinding them, though it goes on chilling
/// them; the next one blinds them again.
/// </summary>
internal sealed partial class Runner
{
    private IEnumerator CureFogCheck()
    {
        Character local = Local;
        int climbed = Ascents._currentAscent;
        Item cureAll = ItemByName(BlindnessCures.CureAllPrefab), firstAid = ItemByName(BlindnessCures.FirstAidKitPrefab);
        if (cureAll == null || firstAid == null)
        {
            Fail("the Cure-All and the First Aid Kit in the item database");
            yield break;
        }
        List<GameObject> made = new List<GameObject>();
        StandIn stand = new StandIn();
        Action calm = CalmForMeasuring();
        Protect(true);
        bool running = true, others = false;
        Harmony button = new Harmony("UltimateAscent.SmokeTest.curefog");
        button.Patch(AccessTools.Method(typeof(CharacterInput), "Sample"), postfix: new HarmonyMethod(typeof(Runner), nameof(UseInput)));
        IEnumerator NoGhosts()
        {
            while (running)
            {
                GloomSpirits.Wait = 60f;
                if (GhostBallSpawner.Instance != null)
                {
                    GhostBallSpawner.Instance.tick = 0f;
                    if (GhostBallSpawner.Instance.currentGhostBall != null)
                    {
                        PhotonNetwork.Destroy(GhostBallSpawner.Instance.currentGhostBall.gameObject);
                    }
                }
                if (stand.Scout != null)
                {
                    stand.Stay();
                }
                yield return null;
            }
        }
        Vector3 floor = Vector3.zero, way = Vector3.zero;
        float pressed = 0f, used = -1f, clear = -1f, again = 0f;
        // Back on the open ground, with this in the hand.
        IEnumerator Ready(Item prefab)
        {
            Protect(true);
            SpiritsGone();
            GloomSpirits.BlindUntil = 0f;
            yield return WarpOnto(floor + Vector3.up * 1.1f);
            yield return Steady(local);
            LookAtPoint(local, floor + way * 6f + Vector3.up * 1.5f);
            if (prefab != null)
            {
                yield return Takes(prefab);
            }
            Protect(false);
            ClearStatuses(Afflictions);
        }
        bool Whole() => GloomSpirits.Blind >= 1f && GloomSpirits.White.WallShown;
        // The fog without a spirit, for longer than one brings it.
        IEnumerator White(float seconds)
        {
            GloomSpirits.BlindCloses = 0.3f;
            GloomSpirits.BlindUntil = Time.time + seconds;
            yield return new WaitForSeconds(0.8f);
        }
        // One that lies on the ground, picked up as the game does it: it has all its uses (one the game makes in the hand has none counted).
        IEnumerator Takes(Item prefab)
        {
            held = null;
            GameObject lying = PhotonNetwork.InstantiateItemRoom(prefab.gameObject.name, floor + way * 1.2f + Vector3.up * 0.5f, Quaternion.identity);
            made.Add(lying);
            yield return new WaitForSeconds(0.7f);
            local.refs.items.lastEquippedSlotTime = 0f;
            lying.GetComponent<Item>().Interact(local);
            for (float until = Time.time + 4f; Time.time < until && (local.data.currentItem == null || local.data.currentItem.itemID != prefab.itemID);)
            {
                yield return null;
            }
            yield return new WaitForSeconds(0.3f);
            held = local.data.currentItem;
        }
        // The use button held until what is in the hand has been used.
        IEnumerator Drinks()
        {
            Item item = held;
            pressed = Time.time;
            used = -1f;
            useButton = true;
            while (Time.time < pressed + 5f && used < 0f)
            {
                yield return null;
                used = item == null || item.lastFinishedCast > pressed ? Time.time : -1f;
            }
            useButton = false;
        }
        // The fog from now on: when it is gone, and how much of it comes back.
        IEnumerator Watch(float seconds)
        {
            clear = -1f;
            again = 0f;
            for (float until = Time.time + seconds; Time.time < until;)
            {
                if (clear >= 0f)
                {
                    again = Mathf.Max(again, GloomSpirits.Blind);
                }
                else if (GloomSpirits.Blind <= 0f)
                {
                    clear = Time.time;
                }
                yield return null;
            }
        }
        // With what is left in the jug: drunk while the spirit is still there.
        IEnumerator WhileItCircles()
        {
            Item drink = held;
            int had = UsesLeft(drink);
            yield return Ready(null);
            GloomSpirits.Call(local);
            GloomSpirits.Spirit spirit = GloomSpirits.Around.LastOrDefault();
            if (spirit == null || drink == null)
            {
                Fail("a spirit comes for a scout with a Cure-All in the hand", $"spirit {spirit != null}, Cure-All {drink != null}");
                yield break;
            }
            bool carried = spirit.Flight != null;
            float seconds = spirit.Seconds, began = Time.time, at = -1f, last = 0f, whitest = 0f, after = 0f, chilledThen = 0f;
            useButton = true;
            while (spirit != null)
            {
                last = spirit.Age;
                if (at < 0f)
                {
                    whitest = Mathf.Max(whitest, GloomSpirits.Blind);
                    if (drink == null || drink.lastFinishedCast > began)
                    {
                        at = last;
                        useButton = false;
                        chilledThen = Afflictions.GetCurrentStatus(Status.Cold);
                    }
                }
                else if (last > at + GloomSpirits.BlindClears + 0.05f)
                {
                    after = Mathf.Max(after, GloomSpirits.Blind);
                }
                yield return null;
            }
            useButton = false;
            float chilled = Afflictions.GetCurrentStatus(Status.Cold);
            yield return Watch(3f);
            Check("a Cure-All drunk while the spirit still circles the scout keeps it from blinding them; it goes on circling and chilling them (17)",
                at > 0f && at < seconds - 0.1f && last > seconds && after <= 0f && clear > 0f && again <= 0f && chilled > chilledThen + 0.02f && had == 1 && drink == null,
                $"its last use {had == 1}, the jug gone after it {drink == null}; flung about {carried}; drunk {at:0.00} s into its {seconds:0.00} s, {whitest:0.00} of the fog there by then; from {GloomSpirits.BlindClears:0.0} s later to its end at {last:0.00} s at most {after:0.00}, and {again:0.00} in the 3 s after it; cold {chilledThen * 100f:0.0} as it was drunk, {chilled * 100f:0.0} at the end");
        }
        try
        {
            Ascents._currentAscent = 17;
            HostOptions.Invalidate();
            yield return UntilUp(local);
            yield return ToTheGloom();
            if (!Map.InGloom)
            {
                Info("curing the spirits' fog is skipped", $"no Gloom on this map ({Map.CurrentPlace})");
                yield break;
            }
            StartCoroutine(NoGhosts());
            float surface = GloomUpperFog.SleepyFogTop;
            IEnumerable<Vector3> spots = FindObjectsByType<StatusFieldGloom>(FindObjectsSortMode.None).Where(f => f.isActiveAndEnabled).Select(f => f.transform.position)
                .Concat(FindObjectsByType<Item>(FindObjectsSortMode.None).Where(i => i.gameObject.name.StartsWith("Glizzy_CattailVariant")).Select(i => i.transform.position));
            if (!spots.Any(near => GhostLane(near, 7f, out floor, out way, out _, at => at.y + 3f < surface)))
            {
                Fail("open ground in the sleepy fog");
                yield break;
            }

            // In the fog: the Cure-All, then the First Aid Kit the same way.
            foreach (Item cure in new[] { cureAll, firstAid })
            {
                bool clears = cure == cureAll;
                yield return Ready(cure);
                if (held == null)
                {
                    Fail($"a {Plain(cure.GetItemName())} in the hand");
                    continue;
                }
                Item item = held;
                int had = UsesLeft(item);
                yield return White(60f);
                bool whole = Whole();
                if (clears)
                {
                    Screenshot("curefog-before");
                    yield return new WaitForSeconds(0.2f);
                }
                Afflictions.SetStatus(Status.Injury, 0.6f);
                yield return Drinks();
                float injury = Afflictions.GetCurrentStatus(Status.Injury);
                int has = item != null ? UsesLeft(item) : 0;
                yield return Watch(1.5f);
                float cleared = clear;
                if (clears)
                {
                    Screenshot("curefog-after");
                    yield return Watch(3f);
                }
                string found = $"the fog whole {whole}; the button held for {used - pressed:0.0} s (uses {had} to {has}, injury 60 to {injury * 100f:0.#}); clear {(cleared < 0f ? "never" : $"{cleared - used:0.00} s later")}; {GloomSpirits.Blind:0.00} of it there at the end";
                if (clears)
                {
                    Check("a Cure-All drunk in the spirits' white fog clears it within half a second, and for good (17)", whole && used > 0f && had == 3 && has == 1 && injury < 0.59f && cleared > 0f && cleared - used < 0.65f && again <= 0f && !GloomSpirits.White.WallShown, found);
                }
                else
                {
                    Check("a First Aid Kit does not (17)", whole && used > 0f && injury < 0.59f && cleared < 0f && Whole(), found);
                }
                if (clears)
                {
                    yield return WhileItCircles();
                }
                yield return PutAway(cure);
            }

            // Thrown hard at the ground before the scout's feet, where it breaks; then one that bursts beside them, and one out of its reach (3 m).
            yield return Ready(null);
            yield return White(30f);
            bool before = Whole();
            float from = Time.time;
            yield return UseCure(local, cureAll, "thrown at the feet", () => GloomSpirits.Blind <= 0f);
            Check("a Cure-All thrown at the scout's feet clears the fog (17)", before && GloomSpirits.Blind <= 0f && Time.time - from < 8f, $"whole before {before}; {GloomSpirits.Blind:0.00} of it left {Time.time - from:0.0} s after taking the Cure-All out (it would have stayed for 30 s)");
            List<string> bursts = new List<string>();
            bool near1 = false, far1 = false;
            foreach (float off in new[] { 2f, 4f })
            {
                yield return Ready(null);
                yield return White(30f);
                HashSet<AOE> there = new HashSet<AOE>(FindObjectsByType<AOE>(FindObjectsSortMode.None));
                Afflictions.SetStatus(Status.Injury, 0.6f);
                GameObject jug = PhotonNetwork.InstantiateItemRoom(cureAll.gameObject.name, floor + way * off + Vector3.up * 1.3f, Quaternion.identity);
                made.Add(jug);
                yield return new WaitForFixedUpdate();
                jug.GetComponent<Item>().rig.linearVelocity = Vector3.down * 14f;
                float distance = -1f;
                for (float until = Time.time + 3f; Time.time < until && distance < 0f;)
                {
                    yield return null;
                    AOE burst = FindObjectsByType<AOE>(FindObjectsSortMode.None).FirstOrDefault(a => !there.Contains(a) && a.name.StartsWith("AOE_CureAll"));
                    distance = burst != null ? Vector3.Distance(burst.transform.position, local.Center) : -1f;
                }
                yield return Watch(1.3f);
                float injury = Afflictions.GetCurrentStatus(Status.Injury);
                bool healed = injury < 0.59f, cleared = GloomSpirits.Blind <= 0f;
                near1 |= off < 3f && distance > 0f && healed && cleared;
                far1 |= off > 3f && distance > 3f && !healed && !cleared;
                bursts.Add($"{distance:0.0} m off: injury 60 to {injury * 100f:0.#}, {GloomSpirits.Blind:0.00} of the fog left");
            }
            Check("a Cure-All that bursts clears the fog of a scout it heals, and not of one out of its reach (17)", near1 && far1, string.Join("; ", bursts));

            // Another player feeds them one: all their game sends for it.
            yield return Ready(null);
            Vector3 theirs = floor + way * 1.8f + Vector3.up * 1.1f;
            OtherHost.Visit();
            others = true;
            Character second = OtherHost.Brings("Character", theirs, 1)?.GetComponent<Character>();
            global::Player slots = OtherHost.Brings("Player", Vector3.zero, 101)?.GetComponent<global::Player>();
            yield return new WaitForSeconds(0.5f);
            if (second == null || slots == null || second.player != slots || second.IsLocal)
            {
                Fail("a second player with a scout and slots of their own", $"scout {second != null}, slots {slots != null}");
                yield break;
            }
            stand.Scout = second;
            stand.Put(theirs);
            GameObject lying = PhotonNetwork.InstantiateItemRoom(cureAll.gameObject.name, theirs + way * 0.8f, Quaternion.identity);
            made.Add(lying);
            yield return new WaitForSeconds(0.3f);
            OtherHost.Asks(lying.GetComponent<PhotonView>(), nameof(Item.RequestPickup), second.photonView);
            byte slot = (byte)Array.FindIndex(slots.itemSlots, s => !s.IsEmpty());
            if (slot > 2)
            {
                Fail("the other player picks up a Cure-All", $"slots {string.Join(", ", slots.itemSlots.Select(s => s.GetPrefabName()))}");
                yield break;
            }
            GameObject inHand = OtherHost.Brings("0_Items/" + cureAll.gameObject.name, second.Center + Vector3.up * 0.3f, 210);
            made.Add(inHand);
            PhotonView view = inHand.GetComponent<PhotonView>();
            OtherHost.Asks(view, nameof(Item.SetItemInstanceDataRPC), slots.itemSlots[slot].data);
            OtherHost.Asks(second.photonView, nameof(CharacterItems.EquipSlotRpc), (int)slot, view.ViewID);
            yield return new WaitForSeconds(0.3f);
            Item theirItem = inHand.GetComponent<Item>();
            bool theyHold = !view.IsMine && second.data.currentItem == theirItem && theirItem.trueHolderCharacter == second;
            yield return White(60f);
            before = Whole();
            Afflictions.SetStatus(Status.Injury, 0.6f);
            float takes = theirItem.totalSecondaryUsingTime;
            OtherHost.Asks(view, "SendFeedDataRPC", second.photonView.ViewID, local.photonView.ViewID, (int)theirItem.itemID, takes);
            yield return new WaitForSeconds(takes);
            OtherHost.Asks(view, "RemoveFeedDataRPC", second.photonView.ViewID);
            OtherHost.Asks(local.photonView, nameof(Character.GetFedItemRPC), view.ViewID);
            OtherHost.Asks(view, "RemoveFeedDataRPC", (int)theirItem.itemID);
            float fed = Time.time, hurt = Afflictions.GetCurrentStatus(Status.Injury);
            yield return Watch(3f);
            Check("a Cure-All fed to a scout by another player clears the fog (17)", theyHold && before && hurt < 0.59f && clear > 0f && clear - fed < 0.65f && again <= 0f,
                $"the other player holds it {theyHold}; the fog whole before {before}; fed in {takes:0.0} s, injury 60 to {hurt * 100f:0.#}; clear {(clear < 0f ? "never" : $"{clear - fed:0.00} s later")}, {again:0.00} of it back in the next 2 s");
            stand.Scout = null;
            OtherHost.Remove();
            others = false;

            // The next one has nothing to do with it.
            yield return Ready(null);
            GloomSpirits.Call(local);
            FlightLog next = new FlightLog();
            yield return Follow(next);
            Check("the next spirit blinds the scout again (17)", next.Took && next.White > 0.9f, $"flung about {next.Took}, white fog {next.White:0.00}");
        }
        finally
        {
            running = false;
            useButton = useButtonBefore = false;
            button.UnpatchSelf();
            stand.Scout = null;
            if (others)
            {
                OtherHost.Remove();
            }
            SpiritsGone();
            GloomSpirits.BlindUntil = 0f;
            Ascents._currentAscent = climbed;
            HostOptions.Invalidate();
            ClearStatuses(Afflictions);
            Protect(true);
            calm();
            foreach (GameObject left in made.Where(m => m != null))
            {
                PhotonView of = left.GetComponent<PhotonView>();
                if (of != null && of.IsMine)
                {
                    PhotonNetwork.Destroy(left);
                }
                else
                {
                    UnityEngine.Object.Destroy(left);
                }
            }
        }
        yield return PutAway(cureAll);
        yield return UntilUp(local);
    }
}
