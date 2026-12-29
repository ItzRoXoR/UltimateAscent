using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using Photon.Pun;
using UltimateAscent.Core;
using UltimateAscent.Features;
using UltimateAscent.Features.Fixes;
using UnityEngine;
using GloomSafeZone = global::Peak.GloomSafeZone;
using Status = CharacterAfflictions.STATUSTYPE;

namespace UltimateAscent.SmokeTest;

/// <summary>
/// "-Only matescandle" (every ascent; a map with a Gloom): a lit Candle in another player's hand keeps the gloom, the little spirits and the big ghost off
/// everyone within 7 m of it, them too (the user, 2026-12-29: "Fix the candle bug"; see <see cref="ItemFixes"/>). In the game it only takes the drowsiness off
/// the others within 5 m again, by a field of its own. The other player is a guest here and this game the host's, which runs the big ghost; how their candle
/// comes to this game is the same if they are the host. Then the same scout 10 m from a lit bell tower: neither a candle 8 m off nor a lit Lantern in their own
/// hand takes away what it does for them, nor the Lantern what the other player's candle does (see <see cref="GloomLights"/>). (A bell tower, too, takes the
/// drowsiness off by a field of its own, within 8 m.)
/// </summary>
internal sealed partial class Runner
{
    private IEnumerator MatesCandleCheck()
    {
        yield return ToTheGloom();
        Peak.GhostBallSpawner spawner = Peak.GhostBallSpawner.Instance;
        if (!Map.InGloom || spawner == null)
        {
            Info("the teammate's candle is skipped", $"no Gloom on this map (place {Map.CurrentPlace})");
            yield break;
        }
        Character local = Local;
        int climbed = Ascents._currentAscent;
        Peak.StatusFieldGloom[] fogs = FindObjectsByType<Peak.StatusFieldGloom>(FindObjectsSortMode.None);
        bool InFog(Vector3 at) => fogs.Any(f => f != null && f.isActiveAndEnabled && f.PointInField(at));
        Vector3 start = Vector3.zero, way = Vector3.zero;
        IEnumerable<Vector3> floor = fogs.Where(f => f.isActiveAndEnabled).Select(f => f.transform.position)
            .Concat(FindObjectsByType<Item>(FindObjectsSortMode.None).Where(i => i.gameObject.name.StartsWith("Glizzy_CattailVariant")).Select(i => i.transform.position));
        if (!floor.Any(near => GhostLane(near, 5f, out start, out way, out _, at => InFog(at + Vector3.up * 1.8f))))
        {
            Fail("flat open ground in the Gloom's fog", $"none, the scout at {local.Center:F0}");
            yield break;
        }
        foreach (Campfire camp in Campfire.ALL_CAMPFIRES.Where(c => c != null && c.state == Campfire.FireState.Lit && c.view.IsMine))
        {
            camp.beenBurningFor = camp.burnsFor + 1f;
        }
        List<GloomSafeZone> On() => GloomSafeZone.ALL_GLOOM_SAFE_ZONES.Where(z => z != null && z.isLit && Vector3.Distance(z.transform.position, start) < 60f).ToList();
        for (float until = Time.time + 4f; Time.time < until && On().Count > 0;)
        {
            yield return null;
        }
        float Sight() => Shader.GetGlobalFloat("GloomVisibiltyOffset");
        List<GameObject> made = new List<GameObject>();
        GhostFire tower = null;
        bool others = false;
        StandIn stand = new StandIn();
        Action calm = CalmForMeasuring();
        try
        {
            // The game's own ascent 1: none of the mod's ghosts and fogs in between.
            Ascents._currentAscent = 1;
            HostOptions.Invalidate();
            Protect(true);
            Vector3 here = start + Vector3.up * 1.1f, theirs = start + way * 2.5f + Vector3.up * 1.1f;
            yield return WarpOnto(here);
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
            // They pick a candle up; their game makes it in their hand and tells everyone of it.
            GameObject lying = PhotonNetwork.InstantiateItemRoom("Candle", theirs + way * 0.8f, Quaternion.identity);
            made.Add(lying);
            yield return new WaitForSeconds(0.3f);
            OtherHost.Asks(lying.GetComponent<PhotonView>(), nameof(Item.RequestPickup), second.photonView);
            byte slot = (byte)Array.FindIndex(slots.itemSlots, s => !s.IsEmpty());
            if (slot > 2)
            {
                Fail("the other player picks up a candle", $"slots {string.Join(", ", slots.itemSlots.Select(s => s.GetPrefabName()))}");
                yield break;
            }
            GameObject inHand = OtherHost.Brings("0_Items/Candle", second.Center + Vector3.up * 0.3f, 210);
            made.Add(inHand);
            PhotonView view = inHand.GetComponent<PhotonView>();
            OtherHost.Asks(view, nameof(Item.SetItemInstanceDataRPC), slots.itemSlots[slot].data);
            OtherHost.Asks(second.photonView, nameof(CharacterItems.EquipSlotRpc), (int)slot, view.ViewID);
            yield return new WaitForSeconds(0.3f);
            Item theirItem = inHand.GetComponent<Item>();
            Candle candle = inHand.GetComponent<Candle>();
            bool theyHold = !view.IsMine && second.data.currentItem == theirItem && theirItem.itemState == ItemState.Held;
            // Lit or put out in their hand: their game's word of it, as it comes several times a second.
            void Flame(bool lit) => ((IPunObservable)candle).OnPhotonSerializeView(new PhotonStream(false, new object[] { lit }), default);
            float Off(Character scout) => Vector3.Distance(candle.gloomSafeZone.transform.position, scout.Center);
            void Move(Vector3 to)
            {
                inHand.transform.position += to - second.Center;
                stand.Put(to);
            }
            // How drowsy the fog makes this scout in a while, and how far they see at the end.
            float gained = 0f, sees = 0f;
            IEnumerator Drowsier(float seconds = 4f)
            {
                Protect(false);
                Afflictions.SetStatus(Status.Drowsy, 0f);
                Afflictions.currentIncrementalStatuses[(int)Status.Drowsy] = 0f;
                for (float until = Time.time + seconds; Time.time < until;)
                {
                    spawner.tick = 0f;
                    stand.Stay();
                    LookAtPoint(local, second.Center);
                    yield return null;
                }
                gained = (Afflictions.GetCurrentStatus(Status.Drowsy) + Afflictions.GetIncrementalStatus(Status.Drowsy)) * 100f;
                sees = Sight();
                Protect(true);
                Afflictions.SetStatus(Status.Drowsy, 0f);
            }
            // The game's big ghost, risen already, brought in 12 m behind a scout, until it arms or for 8 s.
            bool pushed = false, armed = false, afterThem = false;
            float closest = 0f;
            IEnumerator Ghost(Character prey, Vector3 behind)
            {
                pushed = armed = false;
                afterThem = true;
                closest = float.MaxValue;
                if (spawner.currentGhostBall != null)
                {
                    PhotonNetwork.Destroy(spawner.currentGhostBall.gameObject);
                }
                Vector3 at = prey.Center + behind * 12f;
                at.y = Mathf.Max(prey.Center.y + 0.5f, spawner.chaseHeightTransform.position.y + 0.1f);
                Peak.GhostBall ghost = PhotonNetwork.Instantiate(spawner.ghostBallPrefab.name, at, Quaternion.identity, 0).GetComponent<Peak.GhostBall>();
                ghost.maxHeight = spawner.maxHeightTransform.position.y;
                ghost.chaseHeight = spawner.chaseHeightTransform.position.y;
                spawner.currentGhostBall = ghost;
                for (float until = Time.time + 8f; Time.time < until && ghost != null && !armed;)
                {
                    yield return null;
                    stand.Stay();
                    if (ghost != null)
                    {
                        // Never burned to death: that would be an achievement.
                        ghost.burnHealth = 3f;
                        closest = Mathf.Min(closest, Vector3.Distance(ghost.transform.position, prey.Center));
                        afterThem &= ghost.target == null || ghost.target == prey;
                        pushed |= ghost.burnTick > 0f;
                        armed |= ghost.readyToExplode;
                    }
                }
                if (ghost != null)
                {
                    PhotonNetwork.Destroy(ghost.gameObject);
                }
                spawner.tick = 0f;
            }

            Flame(false);
            yield return Drowsier();
            float bare = gained, dark = sees;
            bool inFog = GloomSpirits.InTheFog(local) && GloomSpirits.InTheFog(second);
            foreach (bool asInGame in new[] { true, false })
            {
                ItemFixes.BurnsInOneGame = asInGame;
                Flame(true);
                // Farther off than the candle's own field reaches, within what it guards.
                Move(here + way * 5.3f);
                yield return new WaitForSeconds(0.5f);
                yield return Drowsier();
                float far = Off(local), farDrowsier = gained, farSight = sees;
                Move(theirs);
                yield return new WaitForSeconds(0.5f);
                yield return Drowsier(8f);
                bool burns = LampShines(theirItem), spirits = GloomSpirits.InTheFog(local), theirSpirits = GloomSpirits.InTheFog(second);
                float near = Off(local), drowsier = gained, sight = sees;
                Screenshot(asInGame ? "matescandle-game" : "matescandle-now");
                yield return null;
                yield return Ghost(second, way);
                string seen = $"their candle burns {burns} (its flame told to the others {view.ObservedComponents.Contains(candle)}), in their hand {theyHold}; {far:0.0} m off: {farDrowsier:0.0} drowsier in 4 s (without it {bare:0.0}), sight {farSight:0.0} (without it {dark:0.0}); "
                    + $"{near:0.0} m off: {drowsier:0.0} drowsier in 8 s, sight {sight:0.0}; a spirit may come for this scout {spirits}, for them {theirSpirits} (without it for both {inFog}); the big ghost, after them {afterThem}: pushed back {pushed}, armed {armed}, came within {closest:0.0} m";
                theyHold &= view.ObservedComponents.Contains(candle) && far > 5f && far < 7f && near < 4.5f;
                if (asInGame)
                {
                    Check("in the game a teammate's lit candle clears the fog for nobody else and keeps no ghost off, and from 5 m on not the drowsiness either (so that this check is known to see it)", theyHold && burns && inFog
                        && bare > 2.5f && Mathf.Abs(farDrowsier - bare) < 0.6f && drowsier < 2.6f && farSight < 0.2f && sight < 0.2f && spirits && theirSpirits && afterThem && !pushed && armed, seen);
                }
                else
                {
                    Check("a teammate's lit candle keeps the gloom, the spirits and the big ghost off everyone near it (every ascent)", theyHold && burns && farDrowsier < 0.05f && drowsier < 0.05f && farSight > 1f && sight > 2.5f
                        && !spirits && !theirSpirits && afterThem && pushed && !armed, seen);
                }
            }
            // As far as the candle reaches, and no longer than it burns.
            bool Guarded(Character scout) => GloomSafeZone.CharacterProtectedFromStatus(scout, out GloomSafeZone by, out _) && by == candle.gloomSafeZone;
            List<string> reach = new List<string>();
            bool right = true;
            foreach (float far in new[] { 5.8f, 7.2f })
            {
                Move(here + way * far);
                yield return new WaitForSeconds(0.5f);
                bool guards = Guarded(local);
                right &= guards == Off(local) <= candle.gloomSafeZone.statusProtectionRadius && guards == far < 7f;
                reach.Add($"{Off(local):0.0} m off {guards}");
            }
            Move(theirs);
            yield return new WaitForSeconds(0.5f);
            bool back = Guarded(local);
            Flame(false);
            yield return null;
            yield return null;
            bool after = Guarded(local) || Guarded(second);
            yield return Drowsier();
            Check("... within 7 m of it, and no longer than it burns", right && back && !after && Mathf.Abs(gained - bare) < 0.6f, $"it reaches {candle.gloomSafeZone.statusProtectionRadius:0.#} m; this scout is guarded {string.Join(", ", reach)}; "
                + $"back beside them {back}; once it is out {after}, {gained:0.0} drowsier in 4 s");

            // Flat ground in the fog, some 10 m from a bell tower: out of its own field's reach, within what it guards.
            WaterZone[] waters = FindObjectsByType<WaterZone>(FindObjectsSortMode.None);
            Vector3 foot = Vector3.zero, off = Vector3.zero;
            foreach (GhostFire each in FindObjectsByType<GhostFire>(FindObjectsSortMode.None).Where(t => !t.isLit))
            {
                StatusField own = each.GetComponentInChildren<StatusField>(true);
                for (int i = 0; i < 36 * 11 && tower == null; i++)
                {
                    Vector3 to = Quaternion.Euler(0f, i / 11 * 10f, 0f) * Vector3.forward;
                    if (Physics.Raycast(each.transform.position + to * (6f + i % 11 * 0.5f) + Vector3.up * 8f, Vector3.down, out RaycastHit hit, 40f, HelperFunctions.terrainMapMask) && FlatOpen(hit.point) is Vector3 ground
                        && InFog(ground + Vector3.up * 1.8f) && !Hazard(ground + Vector3.up, 1.5f) && !waters.Any(w => w.zoneBounds.Contains(ground + Vector3.up * 0.2f))
                        && Vector3.Distance(ground + Vector3.up * 1.4f, each.transform.position) < 10.4f && Vector3.Distance(ground + Vector3.up, own.transform.position) > own.radius + 0.7f)
                    {
                        (tower, foot, off) = (each, ground, to);
                    }
                }
            }
            if (tower == null)
            {
                Fail("flat ground in the fog 10 m from a bell tower", "none");
                yield break;
            }
            IEnumerator ToTheFoot() => WarpOnto(foot + Vector3.up * 1.1f);
            float FromTheTower() => Vector3.Distance(tower.transform.position, local.Head);
            yield return ToTheFoot();
            Move(local.Center + off * 7.5f);
            yield return new WaitForSeconds(0.5f);
            Move(second.Center + off * (8.1f - Off(local)));
            yield return new WaitForSeconds(0.5f);
            yield return Drowsier();
            float unlit = gained;
            tower.isLit = true;
            yield return Drowsier();
            float byTower = gained, towerOff = FromTheTower();
            Flame(true);
            GloomLights.Off = true;
            yield return Drowsier();
            float candleBefore = gained, candleOff = Vector3.Distance(candle.gloomSafeZone.transform.position, local.Head);
            GloomLights.Off = false;
            yield return Drowsier();
            Check("a teammate's lit candle too far off to reach a scout doesn't take a bell tower's protection from them (every ascent)", unlit > 2.5f && byTower < 0.05f && candleOff > 7f && candleOff < towerOff && towerOff < 11f
                && Mathf.Abs(candleBefore - unlit) < 0.6f && gained < 0.05f, $"{towerOff:0.0} m from the bell tower: {unlit:0.0} drowsier in 4 s, {byTower:0.0} once it is lit; then the candle, {candleOff:0.0} m off, lit too: {candleBefore:0.0} if only the nearest light counts, {gained:0.0} now");
            Flame(false);
            yield return SpawnIntoHand(ItemByName("Lantern"));
            Burn(held, true);
            yield return new WaitForSeconds(0.8f);
            bool lamp = LampShines(held);
            Vector3 aside = Vector3.Cross(Vector3.up, off);
            // The other player out of the big ghost's way: it goes for the nearest.
            Vector3 there = second.Center;
            List<string> told = new List<string>();
            bool asExpected = true;
            foreach (bool nearestOnly in new[] { true, false })
            {
                GloomLights.Off = nearestOnly;
                yield return ToTheFoot();
                yield return Drowsier();
                float drowsier = gained, at = FromTheTower();
                bool spirits = GloomSpirits.InTheFog(local);
                Move(there + off * 25f);
                yield return Ghost(local, aside);
                Move(there);
                asExpected &= LampShines(held) && at < 11f && afterThem && (nearestOnly ? Mathf.Abs(drowsier - unlit) < 0.6f && spirits && !pushed && armed : drowsier < 0.05f && !spirits && pushed && !armed);
                told.Add($"{(nearestOnly ? "in the game" : "now")}, {at:0.0} m from it: {drowsier:0.0} drowsier in 4 s, a spirit may come {spirits}, the big ghost, after them {afterThem}, pushed back {pushed}, armed {armed}, came within {closest:0.0} m");
            }
            Check("nor does a lit Lantern in their own hand, which protects nobody (every ascent)", lamp && asExpected, string.Join("; ", told));
            tower.isLit = false;
            yield return ToTheFoot();
            yield return Drowsier();
            Check("... and by itself it still doesn't", Mathf.Abs(gained - unlit) < 0.6f, $"the bell tower out, the Lantern lit {LampShines(held)}: {gained:0.0} drowsier in 4 s");
            // The other player's candle, near enough: for a scout with a lit Lantern too.
            Flame(true);
            Move(second.Center + off * (6f - Off(local)));
            yield return new WaitForSeconds(0.5f);
            GloomLights.Off = true;
            yield return Drowsier();
            float beside = gained, candleBeside = Off(local);
            GloomLights.Off = false;
            yield return Drowsier();
            Check("a teammate's lit candle protects a scout with a lit Lantern in their own hand too (every ascent)", LampShines(held) && candleBeside > 5f && candleBeside < 7f && Mathf.Abs(beside - unlit) < 0.6f && gained < 0.05f
                && !GloomSpirits.InTheFog(local), $"the candle {candleBeside:0.0} m off: {beside:0.0} drowsier in 4 s if only the nearest light counts, {gained:0.0} now");
            yield return PutAway(ItemByName("Lantern"));
        }
        finally
        {
            ItemFixes.BurnsInOneGame = false;
            GloomLights.Off = false;
            if (tower != null)
            {
                tower.isLit = false;
            }
            if (others)
            {
                OtherHost.Remove();
            }
            Ascents._currentAscent = climbed;
            HostOptions.Invalidate();
            Afflictions.SetStatus(Status.Drowsy, 0f);
            calm();
            Protect(true);
            if (spawner.currentGhostBall != null)
            {
                PhotonNetwork.Destroy(spawner.currentGhostBall.gameObject);
            }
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
    }
}
