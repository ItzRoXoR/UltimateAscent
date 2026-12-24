using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using Photon.Pun;
using UltimateAscent.Core;
using UltimateAscent.Features;
using UnityEngine;
using Zorro.Core;
using Status = CharacterAfflictions.STATUSTYPE;

namespace UltimateAscent.SmokeTest;

/// <summary>A backpack that burns burns everything in it, whatever burned it (see <see cref="BurnedItems"/>; bagfire).</summary>
internal sealed partial class Runner
{
    /// <summary>What blew up by being cooked, and where it was then.</summary>
    [HarmonyPatch(typeof(ItemCooking), nameof(ItemCooking.CookingExplodeImpl))]
    internal static class CookedBlasts
    {
        internal static readonly List<string> Seen = new List<string>();

        [HarmonyPriority(Priority.First)]
        private static void Prefix(ItemCooking __instance)
        {
            Seen.Add($"{__instance.item.gameObject.name.Replace("(Clone)", "")} {(__instance.item.itemState == ItemState.InBackpack ? "in a backpack" : __instance.item.itemState == ItemState.Held ? "in the hands" : "on the ground")}");
        }
    }

    /// <summary>How often the Cursed Skull's clear reached the scout itself (it spares its holder, who dies instead).</summary>
    [HarmonyPatch(typeof(Action_ApplyMassAffliction), nameof(Action_ApplyMassAffliction.TryAddAfflictionToLocalCharacter))]
    internal static class SkullClears
    {
        internal static int Asked, Reached;
        private static int inside;

        private static void Prefix()
        {
            Asked++;
            inside++;
        }

        private static Exception Finalizer(Exception __exception)
        {
            inside--;
            return __exception;
        }

        [HarmonyPatch(typeof(CharacterAfflictions), nameof(CharacterAfflictions.ClearAllStatus))]
        internal static class Clear
        {
            private static void Prefix(CharacterAfflictions __instance)
            {
                if (inside > 0 && __instance.character.IsLocal)
                {
                    Reached++;
                }
            }
        }
    }

    /// <summary>
    /// A backpack's contents sent to the others: with more than one client, each sends its own copy, and the host shows
    /// (and blows up) again whatever an outdated one still has in it.
    /// </summary>
    [HarmonyPatch(typeof(PhotonView), nameof(PhotonView.RPC), typeof(string), typeof(RpcTarget), typeof(object[]))]
    internal static class ContentsSent
    {
        internal static bool Listening;
        internal static readonly List<string> Seen = new List<string>();

        private static void Prefix(string methodName, RpcTarget target, object[] parameters)
        {
            if (Listening && target == RpcTarget.Others && (methodName == "SetItemInstanceDataRPC" || methodName == "SyncInventoryRPC"))
            {
                Seen.Add($"{methodName} ({(parameters[0] is ItemInstanceData data ? InsideOf(data) : "everything on the scout")})");
            }
        }
    }

    private static string InsideOf(ItemInstanceData pack)
    {
        if (pack == null || !pack.TryGetDataEntry(DataEntryKey.BackpackData, out BackpackData data))
        {
            return "nothing";
        }
        return string.Join(", ", data.itemSlots.Select(s => s == null || s.IsEmpty() ? "-"
            : $"{s.prefab.gameObject.name} {BurnedItems.CookedLevel(s.data)}{(s.prefab is Backpack ? $" [{InsideOf(s.data)}]" : "")}"));
    }

    private static void Pack(ItemInstanceData pack, params string[] kinds)
    {
        if (!pack.TryGetDataEntry(DataEntryKey.BackpackData, out BackpackData data))
        {
            data = pack.RegisterNewEntry<BackpackData>(DataEntryKey.BackpackData);
        }
        for (byte i = 0; i < kinds.Length; i++)
        {
            data.AddItem(ItemByName(kinds[i]), null, i);
        }
    }

    private static ItemInstanceData DataOf(ItemInstanceData pack, string kind)
    {
        return pack.TryGetDataEntry(DataEntryKey.BackpackData, out BackpackData data)
            ? data.itemSlots.FirstOrDefault(s => s != null && !s.IsEmpty() && s.prefab.gameObject.name == kind)?.data : null;
    }

    private IEnumerator BackpackFireCheck(bool smokeOnly = false)
    {
        Character local = Local;
        CharacterItems hands = local.refs.items;
        DayNightManager clock = DayNightManager.instance;
        int climbed = Ascents._currentAscent;
        bool hotBox = ChallengeModes.Hot;
        float time = clock.timeOfDay;
        Vector3 start = local.Center;
        Backpack bag = null;

        IEnumerator Until(float most, Func<bool> done)
        {
            for (float until = Time.time + most; Time.time < until && !done();)
            {
                yield return null;
            }
        }
        void On(int ascent, bool hot)
        {
            Ascents._currentAscent = ascent;
            ChallengeModes.Hot = hot;
            HostOptions.Invalidate();
        }
        // A backpack on the ground, its slots filled (anything goes in: players get everything in there).
        IEnumerator PutDown(float distance, params string[] kinds)
        {
            bag = SpawnInFront(ItemByName("Backpack"), distance).GetComponent<Backpack>();
            yield return new WaitForSeconds(0.6f);
            Pack(bag.data ?? NewData(bag), kinds);
            bag.GetComponent<BackpackVisuals>().RefreshVisuals();
            yield return new WaitForSeconds(0.5f);
        }
        // Put on, then taken in the hands, as a player does it.
        IEnumerator TakeInHands()
        {
            hands.lastEquippedSlotTime = 0f;
            bag.Wear(local);
            yield return Until(4f, () => !local.player.backpackSlot.IsEmpty());
            yield return new WaitForSeconds(0.4f);
            hands.lastEquippedSlotTime = 0f;
            hands.EquipSlot(Optionable<byte>.Some(3));
            yield return Until(4f, () => local.data.currentItem is Backpack);
            yield return new WaitForSeconds(0.5f);
            bag = local.data.currentItem as Backpack;
        }
        void EmptyHands()
        {
            hands.lastEquippedSlotTime = 0f;
            hands.EquipSlot(Optionable<byte>.None);
            for (byte slot = 0; slot < local.player.itemSlots.Length; slot++)
            {
                local.player.EmptySlot(Optionable<byte>.Some(slot));
            }
            local.player.EmptySlot(Optionable<byte>.Some((byte)250));
            local.player.EmptySlot(Optionable<byte>.Some((byte)3));
        }
        // The things seen in a backpack: each as burned as its data says, and dark.
        string Looks(Backpack seen, out bool black)
        {
            black = true;
            List<string> looks = new List<string>();
            BackpackVisuals visuals = seen != null ? seen.GetComponent<BackpackVisuals>() : null;
            BackpackData data = seen != null ? seen.GetData<BackpackData>(DataEntryKey.BackpackData) : null;
            foreach (ItemSlot slot in data != null ? data.itemSlots.Where(s => s != null && !s.IsEmpty()) : Enumerable.Empty<ItemSlot>())
            {
                if (visuals == null || !visuals.TryGetSpawnedItem(slot.itemSlotID, out Item shown))
                {
                    looks.Add($"{slot.prefab.gameObject.name} not shown");
                    black = false;
                    continue;
                }
                Color tint = shown.mainRenderer != null && shown.mainRenderer.material.HasProperty("_Tint") ? shown.mainRenderer.material.GetColor("_Tint") : Color.white;
                black &= shown.cooking.timesCookedLocal == BurnedItems.CookedLevel(slot.data) && tint.maxColorComponent < 0.2f;
                looks.Add($"{shown.gameObject.name.Replace("(Clone)", "")} cooked {shown.cooking.timesCookedLocal}, tint {tint.maxColorComponent:0.00}");
            }
            return string.Join("; ", looks);
        }

        // ---- the sun
        float sunTime = 0f;
        Vector2 pose = default;
        bool shaded = false;
        bool Shades()
        {
            Item item = local.data.currentItem;
            RaycastHit hit = HelperFunctions.LineCheck(local.Center + clock.sun.transform.forward * -1000f, local.Center, HelperFunctions.LayerType.AllPhysical);
            return item != null && hit.transform != null && hit.transform.GetComponentInParent<Item>() == item;
        }
        // The scout turned to a low sun, the backpack held up against it, as a player shades themself with one.
        IEnumerator AgainstTheSun(params float[] hours)
        {
            shaded = false;
            List<string> tried = new List<string>();
            foreach (float hour in hours.Length > 0 ? hours : new[] { 8f, 9f, 10f, 7f, 16f, 17f, 15f, 18f, 11f })
            {
                clock.timeOfDay = hour;
                yield return new WaitForSeconds(0.3f);
                float height = Mathf.Asin(Mathf.Clamp(-clock.sun.transform.forward.y, -1f, 1f)) * Mathf.Rad2Deg;
                if (!clock.sun.enabled || clock.sun.intensity <= 1.2f || height < 8f)
                {
                    tried.Add($"{hour:0}h sun {height:0}° strength {clock.sun.intensity:0.0}");
                    continue;
                }
                if (!Shades())
                {
                    yield return IntoSunlight(60f);
                }
                Vector3 to = -clock.sun.transform.forward;
                float yaw = Quaternion.LookRotation(new Vector3(to.x, 0f, to.z)).eulerAngles.y;
                int hits = 0;
                foreach (float up in new[] { 0f, -15f, 15f, -30f, 30f, -45f })
                {
                    pose = new Vector2(yaw, Mathf.Clamp(height + up, -70f, 70f));
                    local.data.lookValues = pose;
                    yield return new WaitForSeconds(0.5f);
                    int shades = 0;
                    for (int i = 0; i < 10; i++)
                    {
                        shades += Shades() ? 1 : 0;
                        yield return null;
                    }
                    hits += shades;
                    if (shades == 10)
                    {
                        sunTime = hour;
                        shaded = true;
                        Info("the backpack held up against the sun", $"{hour:0.#} o'clock, the sun {height:0}° up (strength {clock.sun.intensity:0.0}), looking {pose.y:0}° up");
                        yield break;
                    }
                }
                tried.Add($"{hour:0}h sun {height:0}° strength {clock.sun.intensity:0.0}, in sunlight {InSunlight(local)}, shaded in {hits} of 60 frames");
            }
            Fail("the backpack held up against the sun", string.Join("; ", tried));
        }
        IEnumerator Hold(float most, Func<bool> done, Action each = null)
        {
            for (float until = Time.time + most; Time.time < until && !done();)
            {
                clock.timeOfDay = sunTime;
                local.data.lookValues = pose;
                each?.Invoke();
                yield return null;
            }
        }

        // What the scout sees of a held backpack's smoke: the same moment with it and without it (the pictures are compared afterwards).
        IEnumerator SmokeSeen(Backpack smoking)
        {
            Transform found = smoking.transform.Find(A23_HotSun.SunSmokeName);
            ParticleSystem smoke = found != null ? found.GetComponent<ParticleSystem>() : null;
            if (smoke == null)
            {
                Fail("the smoke of the held backpack", "none");
                yield break;
            }
            Vector3 seenAt = Camera.main.WorldToViewportPoint(smoke.transform.position);
            ParticleSystemRenderer[] drawn = smoke.GetComponentsInChildren<ParticleSystemRenderer>();
            Info("the smoke of the held backpack", $"emitting {smoke.isEmitting}, {smoke.emission.rateOverTimeMultiplier:0}/s, {smoke.particleCount} particles, size {smoke.main.startSizeMultiplier:0.00}, life {smoke.main.startLifetimeMultiplier:0.0} s, {smoke.main.simulationSpace}, drawn {drawn.Count(r => r.isVisible)} of {drawn.Length}; its source at {seenAt.x:0.00}, {seenAt.y:0.00} of the screen, {seenAt.z:0.00} m ahead, {smoke.transform.position.y - smoking.transform.position.y:0.00} m over the backpack's middle");
            float pace = Time.timeScale;
            Time.timeScale = 0f;
            yield return null;
            yield return null;
            Screenshot("bagfire-smoke-with");
            yield return null;
            yield return null;
            foreach (ParticleSystemRenderer each in drawn)
            {
                each.enabled = false;
            }
            yield return null;
            Screenshot("bagfire-smoke-without");
            yield return null;
            yield return null;
            foreach (ParticleSystemRenderer each in drawn)
            {
                each.enabled = true;
            }
            Time.timeScale = pace;
        }

        // ---- the campfire
        Campfire fire = null;
        IEnumerator ToTheFire()
        {
            fire = Campfire.ALL_CAMPFIRES.Where(c => c != null && c.Lit).OrderBy(c => Vector3.Distance(c.transform.position, local.Center)).FirstOrDefault();
            if (fire == null)
            {
                yield break;
            }
            Vector3 toCamp = MapHandler.CurrentBaseCampSpawnPoint != null ? MapHandler.CurrentBaseCampSpawnPoint.position - fire.transform.position : local.Center - fire.transform.position;
            toCamp.y = 0f;
            local.photonView.RPC("WarpPlayerRPC", RpcTarget.All, fire.transform.position + (toCamp.sqrMagnitude > 0.01f ? toCamp.normalized : Vector3.forward) * 1.6f + Vector3.up, false);
            yield return Until(3f, () => Vector3.Distance(local.Center, fire.transform.position) < 3f);
            yield return new WaitForSeconds(0.8f);
        }
        // One cooking cycle: what the campfire does when the cast is done (its cast itself would also count a Steam stat).
        void Cook()
        {
            Item cooked = local.data.currentItem;
            fire.Interact(local);
            cooked.cooking.FinishCooking();
            fire.CancelCast(local);
        }

        Action calm = CalmForMeasuring();
        Protect(true);
        EmptyHands();
        try
        {
            yield return new WaitForSeconds(0.5f);
            // ==== ascent 23's sun, the things put in by the game's own stash, all in real time
            string[] sunKinds = { "Granola Bar", "RopeSpool", "BingBong", "Amulet_Healing", "Compass", "ClimbingChalk" };
            yield return PutDown(1.3f);
            for (byte i = 0; i < sunKinds.Length; i++)
            {
                yield return SpawnIntoHand(ItemByName(sunKinds[i]));
                byte slot = i;
                Step($"put {sunKinds[i]} in the backpack", () => bag.Stash(local, slot));
                yield return Until(2f, () => local.data.currentItem == null);
            }
            yield return new WaitForSeconds(0.4f);
            string packed = InsideOf(bag.data);
            yield return TakeInHands();
            if (bag == null)
            {
                Fail("the backpack in the hands");
                yield break;
            }
            yield return AgainstTheSun();
            if (shaded)
            {
                A23_HotSun.exposures.Remove(bag);
                ItemInstanceData pack = bag.data;
                Backpack seen = bag;
                string whileSmoking = "", raw = InsideOf(pack);
                float from = Time.time, smokes = -1f;
                void Watch()
                {
                    if (A23_HotSun.exposures.TryGetValue(seen, out A23_HotSun.Exposure exposure) && exposure.smoking)
                    {
                        smokes = smokes < 0f ? Time.time - from : smokes;
                        whileSmoking = InsideOf(pack);
                    }
                }
                yield return Hold(40f, () => BurnedItems.IsBurned(pack) || (smokes >= 0f && Time.time - from > smokes + 8f), Watch);
                if (smokeOnly)
                {
                    void Facing()
                    {
                        clock.timeOfDay = sunTime;
                        local.data.lookValues = pose;
                        if (A23_HotSun.exposures.TryGetValue(seen, out A23_HotSun.Exposure warm))
                        {
                            warm.progress = 0.5f;
                        }
                    }
                    yield return SmokeSeenByHolder(seen, "a backpack", "low sun", "bagsmoke-low", Facing, true);
                    yield return SmokeSeenWalking(seen, "a backpack", "bagsmoke", pose.x, Facing);
                    yield return AgainstTheSun(12f, 13f, 11f, 14f);
                    yield return Hold(9f, () => A23_HotSun.exposures.TryGetValue(seen, out A23_HotSun.Exposure high) && high.smoking);
                    yield return SmokeSeenByHolder(seen, "a backpack", "high sun", "bagsmoke-high", Facing, false);
                    EmptyHands();
                    yield break;
                }
                yield return SmokeSeen(seen);
                yield return Hold(40f, () => BurnedItems.IsBurned(pack), Watch);
                float burnedAfter = Time.time - from;
                string burned = InsideOf(pack);
                bool hot = BurnedItems.IsHot(DataOf(pack, "Compass"));
                Check("the sun burns the backpack held up against it after 20 s, and at that moment everything in it: food, gear, Bing Bong, a gem (23)",
                    BurnedItems.CookedLevel(pack) == 3 && raw == packed && whileSmoking == packed && burned == "Granola Bar 3, RopeSpool 5, BingBong 3, Amulet_Healing 3, Compass 3, ClimbingChalk 3" && hot,
                    $"smoke after {smokes:0.0} s, burned after {burnedAfter:0.0} s (level {BurnedItems.CookedLevel(pack)}); in it before: {packed}; while it smokes: {whileSmoking}; after: {burned}; fresh from the fire {hot}");
                Check("Bing Bong burned in the backpack no longer counts (20)", BurnedItems.IsBurned(DataOf(pack, "BingBong")));
                int crumbled = A23_HotSun.Crumbled;
                float burnedAt = Time.time;
                yield return Hold(0.6f, () => false);
                string looks = Looks(seen, out bool black);
                Check("what is seen in the burned backpack is burned too", black, looks);
                Screenshot("bagfire-sun-burned");
                int Lying() => FindObjectsByType<Item>(FindObjectsSortMode.None).Count(i => i.itemState == ItemState.Ground && sunKinds.Contains(i.gameObject.name.Replace("(Clone)", "")) && Vector3.Distance(i.transform.position, local.Center) < 8f);
                int lay = Lying();
                yield return Hold(9f, () => A23_HotSun.Crumbled > crumbled);
                float ashAfter = Time.time - burnedAt;
                yield return new WaitForSeconds(0.6f);
                Check("5 s later it turns to ash with everything in it", A23_HotSun.Crumbled == crumbled + 1 && Mathf.Abs(ashAfter - 5f) < 1f && local.player.backpackSlot.IsEmpty() && !(local.data.currentItem is Backpack) && Lying() == lay,
                    $"after {ashAfter:0.0} s; on the back {(local.player.backpackSlot.IsEmpty() ? "nothing" : "a backpack")}, its things lying around {Lying() - lay}");
            }
            EmptyHands();
            yield return new WaitForSeconds(0.5f);

            // ==== Hot Mode's sun on ascent 5 (both in memory): the last moments of the roasting
            On(5, true);
            yield return PutDown(1.3f, "Granola Bar", "RopeSpool");
            yield return TakeInHands();
            if (bag != null && shaded)
            {
                ItemInstanceData pack = bag.data;
                Backpack seen = bag;
                yield return Hold(1f, () => false);
                if (!Shades())
                {
                    yield return AgainstTheSun();
                }
                yield return Hold(4f, () => A23_HotSun.exposures.ContainsKey(seen));
                bool roasting = A23_HotSun.exposures.TryGetValue(seen, out A23_HotSun.Exposure exposure);
                if (roasting)
                {
                    exposure.progress = Mathf.Max(exposure.progress, 0.95f);
                }
                yield return Hold(6f, () => BurnedItems.IsBurned(pack));
                Check("Hot Mode's sun burns a backpack's things with it below ascent 17 too (ascent 5)", !Rules.Enabled(Lvl.Hazards) && InsideOf(pack) == "Granola Bar 3, RopeSpool 5, -, -, -, -",
                    $"ascent {Ascents._currentAscent}, Hot Mode {ChallengeModes.Hot}, roasting {roasting}; the backpack {BurnedItems.CookedLevel(pack)}, in it: {InsideOf(pack)}");
            }
            On(climbed, hotBox);
            EmptyHands();
            yield return new WaitForSeconds(0.5f);

            // ==== an explosion next to one on the ground (17), a backpack with things in it among its things
            // (First the game's own way, thing by thing as lava cooks them: each blast sends the contents around, the first with the second thing still in them.)
            yield return PutDown(4.5f, "Lantern", "Heat Pack");
            ContentsSent.Seen.Clear();
            ContentsSent.Listening = true;
            foreach (Item each in bag.GetComponent<BackpackVisuals>().spawnedVisualItems.Values.Where(i => i != null).ToList())
            {
                each.cooking.FinishCooking();
            }
            ContentsSent.Listening = false;
            Check("cooked one by one, as in the game, what blows up in a backpack sends its contents around each time, first with the next one still in it (what the mod's way must not do)",
                ContentsSent.Seen.Count == 2 && ContentsSent.Seen[0].Contains("Heat Pack") != ContentsSent.Seen[0].Contains("Lantern"), string.Join("; ", ContentsSent.Seen));
            PhotonNetwork.Destroy(bag.gameObject);
            yield return UntilUp(local);

            yield return PutDown(2.5f, "Granola Bar", "BingBong", "Backpack", "Scorpion", "Lantern");
            DataOf(bag.data, "Lantern").TryGetDataEntry(DataEntryKey.Fuel, out FloatItemData burnedOut);
            burnedOut.Value = 0f;
            Pack(DataOf(bag.data, "Backpack"), "RopeSpool", "Flare", "Compass");
            bag.GetComponent<BackpackVisuals>().TryGetSpawnedItem(2, out Item innerSeen);
            innerSeen?.GetComponent<BackpackVisuals>().RefreshVisuals();
            yield return new WaitForSeconds(0.6f);
            {
                ItemInstanceData pack = bag.data;
                string before = InsideOf(pack);
                CookedBlasts.Seen.Clear();
                Vector3 side = Vector3.Cross(Vector3.up, bag.transform.position - local.Center).normalized;
                GameObject stick = PhotonNetwork.InstantiateItemRoom("Dynamite", bag.transform.position + side * 1.5f + Vector3.up * 0.4f, Quaternion.identity);
                Dynamite dynamite = stick.GetComponent<Dynamite>();
                yield return new WaitForSeconds(0.5f);
                dynamite.LightFlare();
                yield return null;
                dynamite.GetData<FloatItemData>(DataEntryKey.Fuel).Value = 0.6f;
                yield return Until(5f, () => BurnedItems.IsBurned(pack));
                yield return new WaitForSeconds(0.5f);
                string after = InsideOf(pack);
                Check("an explosion that burns a backpack on the ground burns everything in it, and in the backpack in it; a Lantern with no fuel left only burns (17)",
                    BurnedItems.CookedLevel(pack) == 5 && after.StartsWith("Granola Bar 5, BingBong 5, Backpack 5 [RopeSpool 5, -, Compass 5") && after.Contains("], Scorpion 5, Lantern 5")
                        && CookedBlasts.Seen.Count(s => s == "Flare in a backpack") == 1,
                    $"the backpack {BurnedItems.CookedLevel(pack)}; before: {before}; after: {after}; blown up: {string.Join(", ", CookedBlasts.Seen)}");
                Check("what is seen in it is burned too", bag != null && Looks(bag, out bool black).Length > 0 && black, bag != null ? Looks(bag, out _) : "the backpack is gone");
            }
            if (bag != null)
            {
                PhotonNetwork.Destroy(bag.gameObject);
            }
            yield return UntilUp(local);

            // ==== a campfire: below 17 the game's own way (nothing in it burns), then as from 17, with what only the exploit packs
            if (!Campfire.ALL_CAMPFIRES.Any(c => c != null && c.Lit))
            {
                MapHandler.JumpToSegment(Segment.Tropics);
                yield return new WaitForSeconds(6f);
            }
            yield return ToTheFire();
            if (fire == null)
            {
                Fail("a lit campfire");
                yield break;
            }
            On(5, false);
            yield return PutDown(1.2f, "Granola Bar", "RopeSpool", "Lantern");
            yield return TakeInHands();
            yield return ToTheFire();
            {
                ItemInstanceData pack = bag.data;
                CookedBlasts.Seen.Clear();
                for (int i = 0; i < 3; i++)
                {
                    Step("cook the backpack", Cook);
                    yield return new WaitForSeconds(0.4f);
                }
                Check("below ascent 17 a backpack cooked black at a campfire keeps its things as they are, as in the game (ascent 5)",
                    BurnedItems.CookedLevel(pack) == 3 && InsideOf(pack).StartsWith("Granola Bar 0, RopeSpool 0, Lantern 0") && CookedBlasts.Seen.Count == 0,
                    $"the backpack {BurnedItems.CookedLevel(pack)}, in it: {InsideOf(pack)}; blown up: {string.Join(", ", CookedBlasts.Seen)}");
            }
            On(climbed, hotBox);
            EmptyHands();
            yield return new WaitForSeconds(0.5f);

            bool charring = UltimateAscent.Plugin.HotCampfires.Value;
            UltimateAscent.Plugin.HotCampfires.Value = false;
            HostOptions.Invalidate();
            yield return PutDown(1.2f, "Granola Bar", "RopeSpool", "Lantern");
            yield return TakeInHands();
            yield return ToTheFire();
            {
                ItemInstanceData pack = bag.data;
                CookedBlasts.Seen.Clear();
                for (int i = 0; i < 3; i++)
                {
                    Step("cook the backpack", Cook);
                    yield return new WaitForSeconds(0.4f);
                }
                Check("with Hot Campfires off cooking stays the game's from ascent 17 too: the backpack is burnt after three times, its things are not",
                    BurnedItems.CookedLevel(pack) == 3 && InsideOf(pack).StartsWith("Granola Bar 0, RopeSpool 0, Lantern 0") && CookedBlasts.Seen.Count == 0,
                    $"the backpack {BurnedItems.CookedLevel(pack)}, in it: {InsideOf(pack)}; blown up: {string.Join(", ", CookedBlasts.Seen)}");
            }
            UltimateAscent.Plugin.HotCampfires.Value = charring;
            HostOptions.Invalidate();
            EmptyHands();
            yield return new WaitForSeconds(0.5f);

            yield return PutDown(1.2f, "RopeSpool", "Frog", "Beehive", "Lantern", "Heat Pack", "Dynamite");
            yield return TakeInHands();
            yield return ToTheFire();
            {
                ItemInstanceData pack = bag.data;
                string before = InsideOf(pack);
                CookedBlasts.Seen.Clear();
                Shield(true);
                Meter injury = new Meter(Status.Injury);
                float weightBefore = Afflictions.GetCurrentStatus(Status.Weight);
                ContentsSent.Seen.Clear();
                ContentsSent.Listening = true;
                Step("cook the backpack", Cook);
                ContentsSent.Listening = false;
                string atOnce = InsideOf(pack);
                float weightAfter = Afflictions.GetCurrentStatus(Status.Weight);
                Afflictions.UpdateWeight();
                float weightRight = Afflictions.GetCurrentStatus(Status.Weight);
                yield return new WaitForSeconds(1f);
                injury.Stop();
                Protect(true);
                Check("cooked at a campfire from ascent 17, everything in the backpack is ruined with it; a Lantern, a Heat Pack and dynamite blow up in it, once each; a frog is burned frog legs",
                    BurnedItems.CookedLevel(pack) == 5 && atOnce == "RopeSpool 5, FrogLegs 5, Beehive 5, -, -, -" && InsideOf(pack) == atOnce && injury.Total > 0.2f
                        && CookedBlasts.Seen.Count == 3 && new[] { "Lantern", "Heat Pack", "Dynamite" }.All(k => CookedBlasts.Seen.Contains(k + " in a backpack")),
                    $"the backpack {BurnedItems.CookedLevel(pack)}; before: {before}; after: {atOnce}, a second later: {InsideOf(pack)}; blown up: {string.Join(", ", CookedBlasts.Seen)}; the scout got {injury.Total * 100f:0.#} injury in {injury.Count} hits");
                Check("while they burn and blow up nobody sends the contents around (an outdated copy would bring back what blew up)", ContentsSent.Seen.Count == 0, string.Join("; ", ContentsSent.Seen));
                Check("what blew up no longer weighs on the scout", Mathf.Abs(weightAfter - weightRight) < 0.001f && weightRight < weightBefore,
                    $"weight {weightBefore * 100f:0.#} before, {weightAfter * 100f:0.#} after, {weightRight * 100f:0.#} counted again");
                yield return UntilUp(local);
                yield return new WaitForSeconds(0.5f);
                yield return ToTheFire();
                if (!local.player.backpackSlot.IsEmpty())
                {
                    hands.photonView.RPC("DropItemFromSlotRPC", RpcTarget.All, (byte)Player.BACKPACKSLOTINDEX, local.Center + local.data.lookDirection_Flat.normalized * 1.3f + Vector3.up * 0.2f);
                    yield return new WaitForSeconds(1.2f);
                }
                Backpack lying = FindObjectsByType<Backpack>(FindObjectsSortMode.None).FirstOrDefault(b => b.itemState == ItemState.Ground && b.data == pack);
                if (lying == null)
                {
                    Fail("the burned backpack on the ground", InsideOf(pack));
                }
                else
                {
                    LookAtPoint(local, lying.Center());
                    yield return new WaitForSeconds(0.5f);
                    Check("on the ground its things are seen burned", Looks(lying, out bool black).Length > 0 && black, Looks(lying, out _));
                    Screenshot("bagfire-ground");
                    yield return new WaitForSeconds(0.3f);
                    List<string> names = new List<string>();
                    bool ropeWorks = true, legsShown = false;
                    foreach (string kind in new[] { "RopeSpool", "FrogLegs" })
                    {
                        byte slot = (byte)(kind == "RopeSpool" ? 0 : 1);
                        hands.lastEquippedSlotTime = 0f;
                        if (lying.GetComponent<BackpackVisuals>().TryGetSpawnedItem(slot, out Item inside))
                        {
                            inside.Interact(local);
                        }
                        yield return Until(3f, () => local.data.currentItem != null && local.data.currentItem.gameObject.name.StartsWith(kind));
                        yield return new WaitForSeconds(0.4f);
                        Item taken = local.data.currentItem;
                        names.Add(taken != null ? $"{taken.GetItemName()} (cooked {BurnedItems.CookedLevel(taken)}, usable {taken.CanUsePrimary()})" : "nothing");
                        ropeWorks &= kind != "RopeSpool" || (taken != null && taken.CanUsePrimary());
                        legsShown |= kind == "FrogLegs" && taken != null && taken.gameObject.name.StartsWith("FrogLegs") && BurntFoodLook(taken);
                    }
                    Check("taken out, the rope is ruined and the frog legs are burnt food", !ropeWorks && legsShown, $"{string.Join(", ", names)}; left in it: {InsideOf(pack)}");
                    if (lying != null)
                    {
                        PhotonNetwork.Destroy(lying.gameObject);
                    }
                }
            }
            EmptyHands();
            yield return new WaitForSeconds(0.5f);

            yield return SpawnIntoHand(ItemByName("Bugle"));
            yield return ToTheFire();
            Step("cook the Bugle", Cook);
            yield return new WaitForSeconds(0.4f);
            string State() => local.data.currentItem is Item now ? $"{now.GetItemName()}, cooked {BurnedItems.CookedLevel(now)}, usable {now.CanUsePrimary()}" : "nothing";
            string charred = State();
            ItemSlot its = local.player.itemSlots.FirstOrDefault(s => !s.IsEmpty());
            hands.lastEquippedSlotTime = 0f;
            hands.EquipSlot(Optionable<byte>.None);
            yield return new WaitForSeconds(0.6f);
            hands.lastEquippedSlotTime = 0f;
            hands.EquipSlot(Optionable<byte>.Some(its != null ? its.itemSlotID : (byte)0));
            yield return new WaitForSeconds(0.6f);
            Check("a thing charred in the hands stays ruined when it is put away and taken out again", charred.EndsWith("usable False") && State() == charred, $"{charred}; put away and taken out again: {State()}");
            EmptyHands();
            yield return new WaitForSeconds(0.5f);

            // ==== a Cursed Skull in the backpack a scout holds: burned, it takes that scout, as it does burned in the hand
            yield return PutDown(1.2f, "Cursed Skull", "Compass");
            yield return TakeInHands();
            yield return ToTheFire();
            // (Another scout there, or the climb would end with this one's death.)
            DeathWatch watch = new DeathWatch(local);
            try
            {
                expectingDeath = true;
                yield return MakeStandIn(watch.Other, watch.Place);
                yield return watch.Wait(0.5f);
                CookedBlasts.Seen.Clear();
                SkullClears.Asked = SkullClears.Reached = 0;
                ItemInstanceData pack = bag.data;
                Protect(false);
                ClearStatuses(Afflictions);
                Afflictions.SetStatus(Status.Injury, 0.3f);
                Step("cook the backpack", Cook);
                yield return watch.Wait(3f, () => local.data.dead);
                Check("a Cursed Skull burned in the backpack kills the scout holding it, as one burned in the hand does, and does not heal them (17)",
                    local.data.dead && SkullClears.Asked >= 1 && SkullClears.Reached == 0 && CookedBlasts.Seen.Count(s => s.StartsWith("Cursed Skull")) == 1,
                    $"dead {local.data.dead}; the skull's clear sent {SkullClears.Asked}, reached this scout {SkullClears.Reached}; blown up: {string.Join(", ", CookedBlasts.Seen)}; in it: {InsideOf(pack)}");
                yield return watch.Wait(2f);
                if (local.data.dead)
                {
                    yield return watch.Revive();
                }
            }
            finally
            {
                watch.End();
                expectingDeath = false;
                Protect(true);
            }
            yield return new WaitForSeconds(1.5f);
            EmptyHands();

            // ==== lava, which burns what is in a backpack by itself: both together
            MapHandler.JumpToSegment(Segment.Caldera);
            yield return new WaitForSeconds(5f);
            Lava lava = FindObjectsByType<Lava>(FindObjectsSortMode.None).Where(l => l.isActiveAndEnabled).OrderBy(l => Vector3.Distance(l.transform.position, local.Center)).FirstOrDefault();
            if (lava == null)
            {
                Info("the lava check is skipped", $"no lava here ({Map.CurrentPlace})");
                yield break;
            }
            yield return PutDown(1.3f, "RopeSpool", "Lantern", "Granola Bar", "Frog");
            {
                ItemInstanceData pack = bag.data;
                Backpack thrown = bag;
                CookedBlasts.Seen.Clear();
                Bounds area = AccessTools.FieldRefAccess<Lava, Bounds>("bounds")(lava);
                Vector3 into = new Vector3(area.center.x, lava.transform.position.y + 0.1f, area.center.z);
                float from = Time.time, burnedAfter = -1f;
                string atBurn = "";
                for (float until = Time.time + 12f; Time.time < until && (burnedAfter < 0f || Time.time < from + burnedAfter + 3f);)
                {
                    if (thrown != null)
                    {
                        thrown.rig.isKinematic = true;
                        thrown.rig.position = into;
                        thrown.transform.position = into;
                    }
                    if (burnedAfter < 0f && BurnedItems.IsBurned(pack))
                    {
                        burnedAfter = Time.time - from;
                        atBurn = InsideOf(pack);
                    }
                    yield return null;
                }
                string after = InsideOf(pack);
                Check("in lava the backpack and everything in it burn, a Lantern blows up once",
                    burnedAfter >= 0f && !after.Contains("Frog 0") && !after.Contains("Lantern") && after.StartsWith("RopeSpool 5") && !after.Contains("Granola Bar 0") && CookedBlasts.Seen.Count(s => s.StartsWith("Lantern")) == 1,
                    $"in {lava.name} ({Map.CurrentPlace}), burned after {burnedAfter:0.0} s (level {BurnedItems.CookedLevel(pack)}), in it then: {atBurn}; 3 s later: {after}; blown up: {string.Join(", ", CookedBlasts.Seen)}");
                if (thrown != null)
                {
                    PhotonNetwork.Destroy(thrown.gameObject);
                }
            }
        }
        finally
        {
            On(climbed, hotBox);
            clock.timeOfDay = time;
            calm();
            Protect(true);
            EmptyHands();
            Info("where the check began", $"{start}");
        }
    }

    private static ItemInstanceData NewData(Item item)
    {
        item.GetData<IntItemData>(DataEntryKey.CookedAmount);
        return item.data;
    }
}
