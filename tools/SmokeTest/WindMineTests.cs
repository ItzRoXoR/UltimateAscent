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
using Kind = UltimateAscent.Features.WindDebris.Kind;

namespace UltimateAscent.SmokeTest;

/// <summary>What the wind blows about sets off no mines and bombs (see <see cref="WindBlownItems"/>; windmines, only when asked).</summary>
internal sealed partial class Runner
{
    /// <summary>What hits, touches and sets off the mushrooms that burst, while a check listens.</summary>
    private static class MineWatch
    {
        internal sealed class ItemHit
        {
            internal float at;
            internal TriggerEvent mine;
            internal Item item;
            internal string name;
            internal float speed;
            /// <summary>How long ago the wind last pushed it, and a scout threw it (infinity: never).</summary>
            internal float sincePush;
            internal float sinceThrow;
            internal Vector3 where;
        }

        internal static bool Listening;
        internal static readonly List<ItemHit> Hits = new List<ItemHit>();
        internal static readonly List<(float at, TriggerEvent mine, string who, float speed, bool down, Vector3 where)> Touches = new List<(float, TriggerEvent, string, float, bool, Vector3)>();
        internal static readonly List<(float at, TriggerEvent mine)> Bursts = new List<(float, TriggerEvent)>();
        internal static readonly Dictionary<Item, float> Pushed = new Dictionary<Item, float>();

        internal static void Clear()
        {
            Hits.Clear();
            Touches.Clear();
            Bursts.Clear();
        }

        internal static readonly System.Type[] Patches = { typeof(ItemHits), typeof(BodyTouches), typeof(GoesOff), typeof(Pushes) };

        [HarmonyPatch(typeof(EventOnItemCollision), nameof(EventOnItemCollision.OnCollisionEnter))]
        private static class ItemHits
        {
            [HarmonyPriority(Priority.First)]
            private static void Prefix(EventOnItemCollision __instance, Collision collision)
            {
                Item item = Listening ? collision.gameObject.GetComponentInParent<Item>() : null;
                if (item == null || !__instance.TryGetComponent(out TriggerEvent mine))
                {
                    return;
                }
                Hits.Add(new ItemHit
                {
                    at = Time.time,
                    mine = mine,
                    item = item,
                    name = item.gameObject.name.Replace("(Clone)", ""),
                    speed = collision.relativeVelocity.magnitude,
                    sincePush = Pushed.TryGetValue(item, out float pushed) ? Time.time - pushed : float.PositiveInfinity,
                    sinceThrow = item.lastThrownAmount > 0f ? Time.time - item.lastThrownTime : float.PositiveInfinity,
                    where = mine.transform.position,
                });
            }
        }

        [HarmonyPatch(typeof(TriggerEvent), nameof(TriggerEvent.OnTriggerEnter))]
        private static class BodyTouches
        {
            private static void Prefix(TriggerEvent __instance, Collider other)
            {
                if (Listening && !other.isTrigger && CharacterRagdoll.TryGetCharacterFromCollider(other, out Character who) && MineKind(__instance) != null)
                {
                    Touches.Add((Time.time, __instance, who.IsLocal ? "the scout" : who.gameObject.name.Replace("(Clone)", ""), who.data.avarageVelocity.magnitude, who.data.fallSeconds > 0f, __instance.transform.position));
                }
            }
        }

        [HarmonyPatch(typeof(TriggerEvent), nameof(TriggerEvent.Trigger))]
        private static class GoesOff
        {
            private static void Prefix(TriggerEvent __instance)
            {
                if (Listening && MineKind(__instance) != null && !__instance.hasTriggered)
                {
                    Bursts.Add((Time.time, __instance));
                }
            }
        }

        [HarmonyPatch(typeof(WindChillZone), nameof(WindChillZone.AddWindForceToItem))]
        private static class Pushes
        {
            [HarmonyPriority(Priority.First)]
            private static void Prefix(WindChillZone __instance, Item item)
            {
                if (Listening && item != null && (!__instance.useIntensityCurve || __instance.windIntensity > 0.5f))
                {
                    Pushed[item] = Time.time;
                }
            }
        }

        /// <summary>What set a mushroom off: the item that hit it or the body that touched it just before (the latest), if any was seen.</summary>
        internal static string Cause((float at, TriggerEvent mine) burst)
        {
            ItemHit hit = Hits.LastOrDefault(h => h.mine == burst.mine && h.at <= burst.at + 0.05f && burst.at - h.at < 0.6f);
            (float at, TriggerEvent mine, string who, float speed, bool down, Vector3 where) touch = Touches.LastOrDefault(t => t.mine == burst.mine && t.at <= burst.at + 0.05f && burst.at - t.at < 0.6f);
            if (touch.mine != null && (hit == null || touch.at > hit.at))
            {
                return $"{touch.who}{(touch.down ? " (knocked down)" : "")} touching it at {touch.speed:0.0} m/s";
            }
            return hit != null ? $"{hit.name} hitting it at {hit.speed:0.0} m/s ({Ago("pushed by the wind", hit.sincePush)}, {Ago("thrown", hit.sinceThrow)})" : "nothing seen";
        }

        private static string Ago(string what, float seconds) => float.IsInfinity(seconds) ? "never " + what : $"{what} {seconds:0.00} s before";
    }

    /// <summary>The kind of a mushroom that bursts, by its name; null for anything else that goes off.</summary>
    private static string MineKind(TriggerEvent mine)
    {
        for (Transform t = mine != null ? mine.transform : null; t != null; t = t.parent)
        {
            if (t.name.Contains("SporeFungus"))
            {
                return "spore mine";
            }
            if (t.name.Contains("SporeMushroomExplo"))
            {
                return "bomb";
            }
            if (t.name.Contains("SporeMushroom"))
            {
                return "poison mine";
            }
        }
        return null;
    }

    private static Collider MineBody(TriggerEvent mine) => mine.GetComponentsInChildren<Collider>().FirstOrDefault(c => c.enabled && !c.isTrigger);

    /// <summary>The wind blowing one way at one strength for as long as a check needs it: at the spot of its gust where it blows this hard (0-1).</summary>
    private static float SteadyWind(WindChillZone zone, Vector3 wind, float strength)
    {
        const float Long = 100000f;
        float progress = 0f, blows = 0f;
        for (int i = 0; i <= 200; i++)
        {
            float push = Mathf.Clamp01(zone.windIntensityCurve.Evaluate(i / 200f) - 0.5f) * 2f;
            if (i == 0 || Mathf.Abs(push - strength) < Mathf.Abs(blows - strength) - 0.001f)
            {
                (progress, blows) = (i / 200f, push);
            }
        }
        zone.RPCA_ToggleWind(true, wind, Long);
        zone.untilSwitch = Long * (1f - progress);
        return blows;
    }

    /// <summary>
    /// The wind off, at once: cut short in the middle of a gust the game goes on pushing loose items as hard as it last
    /// blew (a gust that runs out dies down to nothing by itself; the mod's own ends set it to nothing too).
    /// </summary>
    private static void Calm(WindChillZone zone, Vector3 wind, float seconds = 100000f)
    {
        zone.RPCA_ToggleWind(false, wind, seconds);
        zone.windIntensity = 0f;
    }

    /// <summary>
    /// The Roots, on ascent 18 and above. First what the mushrooms are made of (what each asks of an item that hits it).
    /// Then what sets them off in the Roots' wind, every burst and its cause written down: two of its own gusts with the
    /// scout in the open among them and its debris flying (no loose items about), and each kind of debris sent straight at
    /// them: none may burst. Then Spruce Branches let loose 3.5 m upwind of mines and bombs in the full wind: with the
    /// game's own rule (the fix off) they burst them, with the fix none does, in the very same places. And what must
    /// still burst them, in the wind: a branch a scout throws, one flying fast already when the wind gets at it, a scout's
    /// touch; in the calm: a branch falling on one.
    /// </summary>
    private IEnumerator WindMineChecks()
    {
        if (!Rules.Enabled(Lvl.ExtremeWeather))
        {
            Info("the wind's mines and bombs are skipped", $"testing ascent {target}; the debris comes from ascent 18");
            yield break;
        }
        Character local = Local;
        if (Map.CurrentPlace != Place.Roots)
        {
            MapHandler.JumpToSegment(Segment.Tropics);
            yield return new WaitForSeconds(8f);
        }
        WindChillZone zone = RootsWind.instance != null ? RootsWind.instance.windZone : null;
        Item branch = SpruceBranch.Template;
        if (Map.CurrentPlace != Place.Roots || zone == null || branch == null)
        {
            Fail("the Roots, their wind and the Spruce Branch", $"{Map.CurrentPlace}, wind {zone != null}, branch {branch != null}; run with -Biome R");
            yield break;
        }

        // What they are, and what else asks to be hit by an item.
        foreach (IGrouping<string, EventOnItemCollision> kind in FindObjectsByType<EventOnItemCollision>(FindObjectsInactive.Include, FindObjectsSortMode.None)
            .GroupBy(e => $"{e.gameObject.name.Split('(')[0].Trim()}, TriggerEvent beside it {e.TryGetComponent(out TriggerEvent _)}, an item {e.GetComponentInParent<Item>(true) != null}"))
        {
            EventOnItemCollision one = kind.First();
            one.TryGetComponent(out TriggerEvent goes);
            Collider body = one.GetComponentsInChildren<Collider>(true).FirstOrDefault(c => !c.isTrigger);
            Info($"asks to be hit by an item: {kind.Key}", $"{kind.Count()} of them, {kind.Count(e => e.gameObject.activeInHierarchy)} active; hit harder than {string.Join("/", kind.Select(e => e.minCollisionVelocity).Distinct())} m/s, only once {one.onlyOnce}, only while kinematic {one.onlyWhenImKinematic}; "
                + $"does [{string.Join(", ", Enumerable.Range(0, one.eventOnCollided.GetPersistentEventCount()).Select(i => $"{one.eventOnCollided.GetPersistentTarget(i)?.GetType().Name}.{one.eventOnCollided.GetPersistentMethodName(i)}"))}]; "
                + (goes != null ? $"goes off by chance {goes.triggerChance}, only once {goes.onlyOnce}; " : "")
                + $"body {(body != null ? $"{body.GetType().Name} {body.bounds.size:F2}" : "none")}");
        }
        List<TriggerEvent> mines = FindObjectsByType<TriggerEvent>(FindObjectsSortMode.None).Where(t => MineKind(t) != null && MineBody(t) != null).ToList();
        Info("the mushrooms that burst, in the Roots", string.Join(", ", mines.GroupBy(MineKind).Select(g => $"{g.Count()} x {g.Key} ({g.Count(m => zone.windZoneBounds.Contains(m.transform.position))} in the storm)")));
        Info("the Roots' wind", $"force {zone.windForce}, on items x{zone.windItemFactor}, moves items {zone.windMovesItems}, a gust lasts {zone.windTimeRangeOn} s, off {zone.windTimeRangeOff} s; name '{zone.name}'");

        Harmony watch = new Harmony("UltimateAscent.SmokeTest.minewatch");
        Vector3 wind = Vector3.Lerp(Vector3.right, Vector3.forward, 0.2f).normalized;
        GameObject wall = null;
        List<Item> loose = new List<Item>();
        void Clear()
        {
            foreach (Item item in loose.Where(i => i != null && i.photonView != null))
            {
                PhotonNetwork.Destroy(item.gameObject);
            }
            loose.Clear();
        }
        Protect(true);
        MineWatch.Clear();
        MineWatch.Pushed.Clear();
        foreach (System.Type patch in MineWatch.Patches)
        {
            watch.CreateClassProcessor(patch).Patch();
        }
        MineWatch.Listening = true;
        try
        {
            Calm(zone, wind);

            // The thickest of them in the storm with open ground to stand on.
            List<TriggerEvent> inStorm = mines.Where(m => zone.windZoneBounds.Contains(m.transform.position)).ToList();
            Vector3? stand = null;
            float openness = 0f;
            List<Vector3> tried = new List<Vector3>();
            foreach (TriggerEvent middle in inStorm.OrderByDescending(m => inStorm.Count(o => Vector3.Distance(o.transform.position, m.transform.position) < 20f)))
            {
                if (tried.Any(t => Vector3.Distance(t, middle.transform.position) < 40f))
                {
                    continue;
                }
                tried.Add(middle.transform.position);
                stand = DebrisSpot(zone, middle.transform.position, wind, true, out openness, out _);
                if ((stand.HasValue && Vector3.Distance(stand.Value, middle.transform.position) < 45f) || tried.Count >= 8)
                {
                    break;
                }
                yield return null;
            }
            if (stand == null)
            {
                Fail("open ground among the mushrooms that burst, in the storm", $"{tried.Count} places tried (the most open {openness:0.00})");
                yield break;
            }
            float Away(TriggerEvent mine) => Vector3.Distance(mine.transform.position, stand.Value);
            Info("where the scout stands", $"{stand.Value:F0} ({openness:0.00} open); mushrooms within 15 m {inStorm.Count(m => Away(m) < 15f)}, within 35 m {inStorm.Count(m => Away(m) < 35f)}, the nearest {inStorm.Min(Away):0.0} m");
            wall = WindWall(stand.Value, wind, shelters: false);
            local.photonView.RPC("WarpPlayerRPC", RpcTarget.All, stand.Value + Vector3.up * 1.2f, false);
            yield return new WaitForSeconds(2f);

            string Told(float from) => string.Join("; ", MineWatch.Bursts.Where(b => b.at >= from).Select(b => $"{MineKind(b.mine)} {Away(b.mine):0} m off at {b.at - from:0.0} s: {MineWatch.Cause(b)}").DefaultIfEmpty("no bursts"));

            // Two of the wind's own gusts, its own debris, nothing loose about.
            float began = Time.time;
            int[] sentBefore = WindDebris.Sent.ToArray();
            int onMines = 0;
            for (int gust = 0; gust < 2; gust++)
            {
                WindDebris.StoppedBy.Clear();
                zone.RPCA_ToggleWind(true, wind, 14f + gust);
                yield return new WaitForSeconds(7f);
                if (gust == 0)
                {
                    LookAtPoint(local, stand.Value - wind * 10f + Vector3.up);
                    yield return new WaitForSeconds(0.3f);
                    Screenshot("windmines-gust");
                }
                yield return new WaitForSeconds(6.7f + gust);
                Calm(zone, wind);
                yield return new WaitForSeconds(3f);
                onMines += WindDebris.StoppedBy.Count(c => c != null && MineKind(c.GetComponentInParent<TriggerEvent>()) != null);
                TidyThorns();
                yield return UntilUp(local);
            }
            Info("two gusts of the Roots' wind with their own debris", $"sent {string.Join("/", WindDebris.Sent.Select((n, i) => n - sentBefore[i]))} (needles, sticks, branches, rocks), {onMines} of the last 256 pieces stopped each time stopped at a mushroom; "
                + $"loose items about {Item.ALL_ACTIVE_ITEMS.Count(i => i != null && zone.windZoneBounds.Contains(i.Center()))}; {Told(began)}");
            Info("touches in those gusts", string.Join("; ", MineWatch.Touches.GroupBy(t => t.who).Select(g => $"{g.Key} {g.Count()}")) + $"; item hits {MineWatch.Hits.Count}");

            // Each kind of debris straight at mushrooms near the scout, until each kind has met some.
            yield return UntilUp(local);
            local.photonView.RPC("WarpPlayerRPC", RpcTarget.All, stand.Value + Vector3.up * 1.2f, false);
            yield return new WaitForSeconds(1.5f);
            WindDebris.OnlySent = true;
            // The wind at a gust's start: it blows, but pushes nobody.
            zone.RPCA_ToggleWind(true, wind, 100000f);
            yield return new WaitForSeconds(0.3f);
            int burstsBefore = MineWatch.Bursts.Count;
            int[] met = new int[4], sent = new int[4];
            List<TriggerEvent> near = inStorm.Where(m => !m.hasTriggered && !m.hasActivated && Away(m) > 2.5f && Away(m) < 25f).OrderBy(Away).ToList();
            foreach (Kind kind in new[] { Kind.Needle, Kind.Stick, Kind.Branch, Kind.Rock })
            {
                WindDebris.StoppedBy.Clear();
                foreach (TriggerEvent mine in near)
                {
                    for (int i = 0; i < 2; i++)
                    {
                        sent[(int)kind] += WindDebris.Send(local, zone, kind, MineBody(mine).bounds.center) ? 1 : 0;
                    }
                }
                yield return new WaitForSeconds(4f);
                met[(int)kind] = WindDebris.StoppedBy.Count(c => c != null && MineKind(c.GetComponentInParent<TriggerEvent>()) != null);
            }
            Calm(zone, wind);
            Check("the wind's debris flying straight into mines and bombs sets none off (18)", met[1] + met[2] + met[3] >= 3 && MineWatch.Bursts.Count == burstsBefore,
                $"at {near.Count} mushrooms: needles {met[0]} of {sent[0]} met one, sticks {met[1]} of {sent[1]}, branches {met[2]} of {sent[2]}, rocks {met[3]} of {sent[3]}; bursts {MineWatch.Bursts.Count - burstsBefore}");
            yield return new WaitForSeconds(1f);

            // Places 3.5 m upwind of a mushroom, on ground at its level, open to the wind, nothing between them.
            List<(TriggerEvent mine, Vector3 from)> places = new List<(TriggerEvent, Vector3)>();
            foreach (TriggerEvent mine in inStorm.Where(m => m != null && !m.hasTriggered && !m.hasActivated).OrderBy(Away))
            {
                Collider body = MineBody(mine);
                Vector3 upwind = body.bounds.center - wind * 3.5f;
                if (!Physics.Raycast(upwind + Vector3.up * 2f, Vector3.down, out RaycastHit floor, 4f, HelperFunctions.terrainMapMask) || Mathf.Abs(floor.point.y - body.bounds.min.y) > 0.8f || floor.normal.y < 0.7f)
                {
                    continue;
                }
                Vector3 from = new Vector3(upwind.x, Mathf.Max(floor.point.y + 0.5f, body.bounds.center.y + 0.15f), upwind.z);
                if (Physics.CheckSphere(from, 0.35f, HelperFunctions.AllPhysicalExceptCharacter, QueryTriggerInteraction.Ignore)
                    || !Physics.SphereCast(from, 0.12f, (body.bounds.center - from).normalized, out RaycastHit first, 5f, HelperFunctions.AllPhysicalExceptCharacter, QueryTriggerInteraction.Ignore)
                    || first.collider.GetComponentInParent<TriggerEvent>() != mine
                    || WindChillZone.GetWindIntensityAtPoint(from, zone.lightVolumeSampleThreshold_lower, zone.lightVolumeSampleThreshold_margin) < 0.95f
                    || SnowstormShelter.Openness(from + Vector3.up * 0.3f, wind) < 0.95f || Physics.Raycast(from, -wind, zone.maxRaycastDistance, HelperFunctions.terrainMapMask, QueryTriggerInteraction.Ignore))
                {
                    continue;
                }
                places.Add((mine, from));
            }
            Info("mushrooms with open ground 3.5 m upwind", $"{places.Count}: {string.Join(", ", places.GroupBy(p => MineKind(p.mine)).Select(g => $"{g.Count()} x {g.Key}"))}; the nearest {(places.Count > 0 ? Away(places[0].mine) : -1f):0} m off");
            if (places.Count < 6)
            {
                Fail("enough mushrooms open to the wind to blow branches at", $"{places.Count}");
                yield break;
            }
            // Four are kept for what must still burst them; the rest are blown at.
            List<(TriggerEvent mine, Vector3 from)> kept = places.Take(4).ToList();
            List<(TriggerEvent mine, Vector3 from)> blownAt = places.Skip(4).Take(16).ToList();
            foreach (bool fix in new[] { true, false })
            {
                WindBlownItems.Off = !fix;
                MineWatch.Clear();
                int spared = WindBlownItems.Spared;
                float strength = SteadyWind(zone, wind, 1f);
                yield return new WaitForSeconds(0.5f);
                foreach ((TriggerEvent mine, Vector3 from) in blownAt)
                {
                    GameObject made = PhotonNetwork.InstantiateItemRoom(branch.gameObject.name, from, UnityEngine.Random.rotation);
                    if (made != null && made.TryGetComponent(out Item item))
                    {
                        loose.Add(item);
                    }
                }
                float letGo = Time.time;
                yield return new WaitForSeconds(6f);
                float push = zone.windForce * zone.windItemFactor * strength;
                float fastest = MineWatch.Hits.Select(h => h.speed).DefaultIfEmpty(0f).Max();
                List<MineWatch.ItemHit> hard = MineWatch.Hits.Where(h => h.speed > 5f && !float.IsInfinity(h.sincePush)).ToList();
                int mineCount = hard.Select(h => h.mine).Distinct().Count();
                int burst = MineWatch.Bursts.Count(b => MineWatch.Hits.Any(h => h.mine == b.mine && h.at <= b.at + 0.05f));
                string told = $"{loose.Count} branches let loose 3.5 m upwind in the full wind (it pushes {push:0} m/s²): {MineWatch.Hits.Count} hits on mushrooms, {hard.Count} of them over 5 m/s (up to {fastest:0.0}), on {mineCount}; {burst} burst"
                    + (fix ? $"; hard hits the fix took {WindBlownItems.Spared - spared}" : "") + $"; {Told(letGo)}";
                if (fix)
                {
                    Check("Spruce Branches the wind blows into mines and bombs set none off", mineCount >= 3 && burst == 0 && WindBlownItems.Spared > spared, told);
                }
                else
                {
                    Check("with the game's own rule (the fix off) the same branches in the same places do set them off", mineCount >= 3 && burst >= 3, told);
                }
                Calm(zone, wind);
                Clear();
                yield return new WaitForSeconds(1f);
            }
            WindBlownItems.Off = false;

            // Thrown by a scout in a light wind (a wall behind them, so it does not carry them off).
            bool thrownBurst = false;
            string thrownTold = "";
            List<(TriggerEvent mine, Vector3 stand)> throwAt = new List<(TriggerEvent, Vector3)>();
            foreach (TriggerEvent mine in inStorm.Where(m => m != null && !m.hasTriggered && !m.hasActivated && kept.Skip(1).All(k => k.mine != m)).OrderBy(Away))
            {
                Vector3 centre = MineBody(mine).bounds.center;
                Vector3? footing = Enumerable.Range(0, 8).SelectMany(i => new[] { 3f, 3.6f }.Select(far => GroundUnder(centre + Quaternion.Euler(0f, i * 45f, 0f) * wind * far)))
                    .Where(at => Mathf.Abs(at.y - centre.y) < 1.2f && Foothold(at)
                        && !Physics.CheckSphere(at + Vector3.up * 1.1f, 0.6f, HelperFunctions.AllPhysicalExceptCharacter, QueryTriggerInteraction.Ignore)
                        && Physics.Linecast(at + Vector3.up * 1.3f, centre, out RaycastHit first, HelperFunctions.AllPhysicalExceptCharacter, QueryTriggerInteraction.Ignore)
                        && first.collider.GetComponentInParent<TriggerEvent>() == mine
                        && inStorm.All(o => o == mine || o == null || o.hasTriggered || Vector3.Distance(o.transform.position, at) > 2.8f))
                    .Select(at => (Vector3?)at).FirstOrDefault();
                if (footing.HasValue)
                {
                    throwAt.Add((mine, footing.Value));
                    if (throwAt.Count == 3)
                    {
                        break;
                    }
                }
            }
            thrownTold += $"{throwAt.Count} places to throw from; ";
            foreach ((TriggerEvent mine, Vector3 footing) in throwAt)
            {
                Vector3 centre = MineBody(mine).bounds.center;
                if (mine.hasTriggered)
                {
                    continue;
                }
                Destroy(wall);
                wall = WindWall(footing, wind, shelters: false);
                local.photonView.RPC("WarpPlayerRPC", RpcTarget.All, footing + Vector3.up * 1.2f, false);
                yield return new WaitForSeconds(1.5f);
                yield return SpawnIntoHand(branch);
                if (held == null)
                {
                    thrownTold += "no branch in hand; ";
                    continue;
                }
                MineWatch.Clear();
                float strength = SteadyWind(zone, wind, 0.3f);
                yield return new WaitForSeconds(0.6f);
                Vector3 way = centre + Vector3.up * 0.15f - held.transform.position;
                local.data.lookValues = new Vector2(Quaternion.LookRotation(new Vector3(way.x, 0f, way.z)).eulerAngles.y, Mathf.Atan2(way.y, new Vector2(way.x, way.z).magnitude) * Mathf.Rad2Deg);
                yield return null;
                HashSet<Item> before = new HashSet<Item>(Item.ALL_ITEMS);
                float threw = Time.time;
                Step("throw a branch at a mine", () =>
                {
                    byte slot = local.refs.items.currentSelectedSlot.Value;
                    local.refs.items.photonView.RPC("DropItemRpc", RpcTarget.All, 1f, slot, held.transform.position, Vector3.zero, held.transform.rotation, local.player.GetItemSlot(slot).data, false);
                });
                yield return new WaitForSeconds(2f);
                loose.AddRange(Item.ALL_ITEMS.Where(i => i != null && !before.Contains(i) && i.itemID == branch.itemID));
                thrownBurst = MineWatch.Bursts.Any(b => b.mine == mine && MineWatch.Hits.Any(h => h.mine == mine && h.sinceThrow < 3f && !float.IsInfinity(h.sincePush)));
                thrownTold += $"{MineKind(mine)} {Vector3.Distance(local.Center, centre):0.0} m away, the wind at {strength:0.00}: {Told(threw)}, hits {MineWatch.Hits.Count(h => h.mine == mine)}; ";
                Calm(zone, wind);
                yield return new WaitForSeconds(1f);
                if (thrownBurst)
                {
                    break;
                }
            }
            Check("a branch a scout throws at one in the wind still sets it off", thrownBurst, thrownTold);
            Clear();

            // Flying fast already when the wind gets at it, as one blown up or shot from a cannon.
            (TriggerEvent mine, Vector3 from) fast = places.FirstOrDefault(p => !p.mine.hasTriggered && !p.mine.hasActivated && p.mine != kept[3].mine);
            if (fast.mine != null)
            {
                MineWatch.Clear();
                SteadyWind(zone, wind, 1f);
                yield return new WaitForSeconds(0.5f);
                GameObject made = PhotonNetwork.InstantiateItemRoom(branch.gameObject.name, fast.from, UnityEngine.Random.rotation);
                Item shot = made != null ? made.GetComponent<Item>() : null;
                float from = Time.time;
                if (shot != null)
                {
                    loose.Add(shot);
                    shot.rig.linearVelocity = (MineBody(fast.mine).bounds.center - fast.from).normalized * 14f + Vector3.up * 0.8f;
                }
                yield return new WaitForSeconds(2f);
                Check("a branch already flying fast when the wind gets at it still sets one off", MineWatch.Bursts.Any(b => b.mine == fast.mine), Told(from));
                Calm(zone, wind);
                Clear();
                yield return new WaitForSeconds(1f);
            }

            // In the calm: a branch falling on one; and a scout's touch, in the wind.
            bool OpenAbove(TriggerEvent mine)
            {
                Bounds body = MineBody(mine).bounds;
                Vector3 top = new Vector3(body.center.x, body.max.y + 0.6f, body.center.z);
                return !Physics.CheckSphere(top, 0.5f, HelperFunctions.AllPhysicalExceptCharacter, QueryTriggerInteraction.Ignore)
                    && !Physics.SphereCast(top, 0.5f, Vector3.up, out _, 6f, HelperFunctions.AllPhysicalExceptCharacter, QueryTriggerInteraction.Ignore)
                    && !Physics.CheckSphere(top + Vector3.up * 4f, 0.6f, HelperFunctions.AllPhysicalExceptCharacter, QueryTriggerInteraction.Ignore);
            }
            int fell = 0, fellOn = 0;
            string fellTold = "";
            foreach (TriggerEvent mine in inStorm.Where(m => m != null && !m.hasTriggered && !m.hasActivated && kept.Skip(1).All(k => k.mine != m)).OrderBy(Away).Where(OpenAbove).Take(3).ToList())
            {
                MineWatch.Clear();
                yield return new WaitForSeconds(1f);
                float from = Time.time, nearest = float.PositiveInfinity;
                Vector3 centre = MineBody(mine).bounds.center;
                GameObject made = PhotonNetwork.InstantiateItemRoom(branch.gameObject.name, centre + Vector3.up * 4.5f, Quaternion.identity);
                Item falling = made != null ? made.GetComponent<Item>() : null;
                if (falling == null)
                {
                    continue;
                }
                loose.Add(falling);
                fell++;
                while (Time.time - from < 2.5f && falling != null)
                {
                    nearest = Mathf.Min(nearest, Vector3.Distance(falling.Center(), centre));
                    yield return new WaitForFixedUpdate();
                }
                bool burst = MineWatch.Bursts.Any(b => b.mine == mine);
                fellOn += burst ? 1 : 0;
                fellTold += $"{MineKind(mine)} {Away(mine):0} m off: {(burst ? "burst" : "whole")}, hits {string.Join("/", MineWatch.Hits.Where(h => h.mine == mine).Select(h => $"{h.speed:0.0} m/s").DefaultIfEmpty("none"))}, the branch within {nearest:0.00} m of its middle; ";
                Clear();
            }
            Check("in the calm, a branch falling on one from 4.5 m up still sets it off", fellOn > 0, $"{fellOn} of {fell}: {fellTold}");
            // The same for those in the caves, which the game never let go off: a branch flying at one from what room there is.
            int shotAt = 0, wentOff = 0, metIt = 0;
            string shotTold = "";
            foreach (TriggerEvent mine in mines.Where(m => m != null && !m.hasTriggered && !m.hasActivated && CaveMushrooms.NumberOf(m.transform) < 0).OrderBy(Away))
            {
                Vector3 centre = MineBody(mine).bounds.center;
                Vector3? start = Enumerable.Range(0, 16).Select(i => centre + Quaternion.Euler(0f, i * 22.5f, 0f) * new Vector3(0f, 0.35f, 1f).normalized * 2.4f)
                    .Where(at => !Physics.CheckSphere(at, 0.35f, HelperFunctions.AllPhysicalExceptCharacter, QueryTriggerInteraction.Ignore)
                        && Physics.SphereCast(at, 0.12f, (centre - at).normalized, out RaycastHit first, 3f, HelperFunctions.AllPhysicalExceptCharacter, QueryTriggerInteraction.Ignore)
                        && first.collider.GetComponentInParent<TriggerEvent>() == mine).Select(at => (Vector3?)at).FirstOrDefault();
                if (start == null)
                {
                    continue;
                }
                MineWatch.Clear();
                GameObject made = PhotonNetwork.InstantiateItemRoom(branch.gameObject.name, start.Value, Quaternion.identity);
                if (made == null)
                {
                    continue;
                }
                Item flying = made.GetComponent<Item>();
                loose.Add(flying);
                flying.rig.linearVelocity = (centre - start.Value).normalized * 14f;
                shotAt++;
                yield return new WaitForSeconds(1f);
                bool burst = MineWatch.Bursts.Any(b => b.mine == mine);
                wentOff += burst ? 1 : 0;
                metIt += MineWatch.Hits.Any(h => h.mine == mine && h.speed > 5f) ? 1 : 0;
                shotTold += $"{MineKind(mine)} under '{mine.transform.parent.name}': {(burst ? "burst" : "whole")}, hits {string.Join("/", MineWatch.Hits.Where(h => h.mine == mine).Select(h => $"{h.speed:0.0} m/s").DefaultIfEmpty("none"))}; ";
                Clear();
                if (shotAt == 4)
                {
                    break;
                }
            }
            Check("a branch flying at one in a cave sets it off too", metIt > 0 && wentOff == metIt, $"{shotAt} sent, {metIt} hit one, {wentOff} went off: {shotTold}");
            TriggerEvent touched = kept.Select(k => k.mine).Concat(places.Select(p => p.mine)).FirstOrDefault(m => !m.hasTriggered && !m.hasActivated && MineKind(m) == "spore mine") ?? kept[3].mine;
            {
                MineWatch.Clear();
                SteadyWind(zone, wind, 0.1f);
                float from = Time.time;
                local.photonView.RPC("WarpPlayerRPC", RpcTarget.All, MineBody(touched).bounds.center + Vector3.up * 1f, false);
                yield return new WaitForSeconds(3f);
                Check("a scout touching one still sets it off", MineWatch.Bursts.Any(b => b.mine == touched), Told(from));
                Calm(zone, wind);
            }
        }
        finally
        {
            MineWatch.Listening = false;
            watch.UnpatchSelf();
            WindBlownItems.Off = false;
            WindDebris.OnlySent = false;
            Calm(zone, wind, 60f);
            Clear();
            if (wall != null)
            {
                Destroy(wall);
            }
        }
    }
}
