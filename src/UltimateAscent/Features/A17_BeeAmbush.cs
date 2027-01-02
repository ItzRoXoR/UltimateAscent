using System.Collections;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using Photon.Pun;
using UltimateAscent.Core;
using UnityEngine;
using Zorro.Core;

namespace UltimateAscent.Features;

/// <summary>
/// Ascent 17: bee ambushes in the Tropics. Twice per in-game day, as the day begins and as the night
/// begins, every scout has a 50% chance to be ambushed by an angry swarm (no beehive needed) at a moment
/// of their own picked at random within that day or night (at least 30 s from anyone else's, so two
/// scouts are not set upon at once); a scout who is not in the Tropics when their moment comes is left
/// alone. A scout the bees set upon after the day's first roll gets no second roll that day: nobody is
/// ambushed more than once a day (a day and the night after it). Once the Tropics' campfire is lit (the climb counts as
/// the next place from then on) the bees leave everyone alone, also those still on Tropics ground by that campfire, and the
/// swarms still out disperse. The swarm appears 5 m from its scout, hovers there for 2 s, buzzing loudly, and only then sets
/// off after them; all its times run from there on.
/// It loses its scout only once they are both more than 50 m from where it appeared and more than 12 m from the bees
/// (8 m when it has calmed down), or pass out. It stays angry for 50 s; after 30 s in all without a scout to go for it
/// disperses. Bees only ambush in the Tropics:
/// a scout standing anywhere else (also one lagging behind on the shore) is left alone.
/// </summary>
internal static class A17_BeeAmbush
{
    internal const string Marker = "UltimateAscent.bees";

    private const float ChancePerMoment = 0.5f;
    internal const float AngrySeconds = A17_Hazards.BeeAngerSeconds;

    /// <summary>An ambush swarm never loses a scout who is within this distance of where it appeared.</summary>
    internal const float ChaseDistance = 50f;

    /// <summary>Beyond it the scout gets away by being this far from the bees: angry ones, and calmed down ones.</summary>
    internal const float LoseAngry = 12f;
    internal const float LoseCalm = 8f;

    /// <summary>How long in all an ambush swarm goes without a scout before it disperses.</summary>
    internal const float AloneSeconds = 30f;

    private const string FallbackPrefab = "BeeSwarm";
    internal const float SpawnDistance = 5f;

    /// <summary>In a tight spot it appears this far above the scout's head.</summary>
    internal const float SpawnAboveHead = 4f;

    /// <summary>The room a swarm's body needs (it is solid to the land: put above a low ceiling it would stay there).</summary>
    private const float BodyRadius = 0.5f;

    /// <summary>An ambush swarm hovers where it appeared for this long, buzzing, before it goes for its scout (the user, 2026-12-26).</summary>
    internal const float BuzzSeconds = 2f;

    /// <summary>
    /// Meanwhile it is heard as from so many times nearer: from 5 m its buzz can be lost in the Tropics' own sounds. That goes
    /// again within this long as it sets off, while it really comes nearer.
    /// </summary>
    internal const float SoundsNearer = 2.5f;
    internal const float NearerGoes = 1.5f;

    /// <summary>An ambush swarm chases its scout at least this long, wherever they get to (warped away, say).</summary>
    internal const float MinChaseSeconds = 12f;

    /// <summary>An ambush on the host's game: for whom, when it sets off, whether it has, and until when it cannot be shaken off then.</summary>
    private sealed class Chase
    {
        internal Character scout;
        internal float from;
        internal bool on;
        internal float until;
    }

    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<BeeSwarm, Chase> chases = new System.Runtime.CompilerServices.ConditionalWeakTable<BeeSwarm, Chase>();

    /// <summary>For the tests: an ambush swarm still in its sure chase.</summary>
    internal static bool StillChasing(BeeSwarm swarm) => swarm != null && chases.TryGetValue(swarm, out Chase chase) && chase.on && Time.time < chase.until;

    /// <summary>Two scouts' ambush moments are at least this far apart (real seconds of the clock's run).</summary>
    internal const float ApartSeconds = 30f;

    /// <summary>The time of day (hours) seen last frame; -1 before the first look.</summary>
    private static float lastTime = -1f;
    private static float lastCheckAt = -1000f;
    private static string prefabName;
    private static BeeSwarm template;

    /// <summary>The day or the night now running (from the last check): whether it is the day, when it began and when it ends (hours).</summary>
    private static bool stretchIsDay;
    private static float stretchFrom;
    private static float stretchTo;

    /// <summary>
    /// Each scout's ambush moment (the hour) in the day or night now running, by their view: NaN when their roll brought
    /// no ambush, infinity once it came. A scout without one gets their roll (one who joins later, for what is left).
    /// </summary>
    private static readonly Dictionary<int, float> moments = new Dictionary<int, float>();

    /// <summary>For the tests: no ambushes while a check needs the scout's statuses to itself.</summary>
    internal static bool HeldOff;

    /// <summary>For the tests: the chance of a scout's ambush at each check.</summary>
    internal static float Chance = ChancePerMoment;

    /// <summary>For the tests: the checks made, and the moments that came (an ambush or a scout not in the Tropics left alone).</summary>
    internal static int ChecksMade;
    internal static int MomentsCome;

    /// <summary>For the tests: rolls not made because the bees had already set upon the scout that day.</summary>
    internal static int RollsSkipped;

    /// <summary>For the tests: ambush moments passed over because the Tropics' campfire was lit, and swarms called off then.</summary>
    internal static int MomentsAfterFire;
    internal static int CalledOff;

    /// <summary>The ambush swarms this game sent (the host's), until the Tropics' campfire calls them off.</summary>
    private static readonly List<BeeSwarm> sent = new List<BeeSwarm>();

    /// <summary>The bees' day: one more as each day begins (a day and the night after it, as the game counts its days).</summary>
    private static int beeDay;

    /// <summary>The bees' day on which each scout (by their view) was last set upon.</summary>
    private static readonly Dictionary<int, int> ambushedOn = new Dictionary<int, int>();

    /// <summary>The bees set upon this scout: no more rolls for them until the next day begins.</summary>
    internal static void Ambushed(Character scout) => ambushedOn[scout.photonView.ViewID] = beeDay;

    internal static void Reset()
    {
        lastTime = -1f;
        lastCheckAt = -1000f;
        moments.Clear();
        beeDay = 0;
        ambushedOn.Clear();
        sent.Clear();
        fireSeen = false;
    }

    /// <summary>
    /// The Tropics' campfire is lit: the climb has gone on to a place past the Shore and the Tropics (lighting the
    /// campfire takes it there, while the scouts still sit by the fire on Tropics ground).
    /// </summary>
    internal static bool TropicsFireLit
    {
        get
        {
            Place place = Map.CurrentPlace;
            return place != Place.Shore && place != Place.Tropics && place != Place.Unknown;
        }
    }

    /// <summary>The climb was past the Tropics' campfire last frame (the call-off is made once, as it is lit).</summary>
    private static bool fireSeen;

    /// <summary>The Tropics' campfire is lit: the ambush swarms still out disperse (once, as it is lit).</summary>
    private static void CallOff()
    {
        if (fireSeen)
        {
            return;
        }
        fireSeen = true;
        if (sent.Count == 0)
        {
            return;
        }
        foreach (BeeSwarm swarm in sent)
        {
            if (swarm != null && swarm.photonView != null && swarm.photonView.IsMine && !swarm.dispersing)
            {
                swarm.Disperse();
                CalledOff++;
            }
        }
        sent.Clear();
        Plugin.Debug("Ascent 17: the Tropics' campfire is lit; the ambush swarms still out disperse.");
    }

    /// <summary>The checks: as the day begins and as the night begins, in hours.</summary>
    internal static void Checks(DayNightManager clock, out float dayBegins, out float nightBegins)
    {
        dayBegins = clock.dayStart;
        nightBegins = clock.dayEnd;
    }

    /// <summary>For the tests: a scout's ambush moment in the day or night now running (NaN: none; infinity: it came).</summary>
    internal static bool MomentOf(Character scout, out float moment) => moments.TryGetValue(scout.photonView.ViewID, out moment);

    /// <summary>For the tests: the day or night now running.</summary>
    internal static (bool day, float from, float to) Stretch => (stretchIsDay, stretchFrom, stretchTo);

    /// <summary>The clock went past <paramref name="moment"/> between the two times (it wraps at 24).</summary>
    private static bool Passed(float from, float to, float moment)
    {
        if (from <= to)
        {
            return from < moment && moment <= to;
        }
        // A short step back is the clock being set back, not midnight going by.
        if (from - to < 12f)
        {
            return false;
        }
        return moment > from || moment <= to;
    }

    /// <summary>A swarm sent after a scout here, not one of the waiting ones.</summary>
    internal static bool IsSent(BeeSwarm swarm)
    {
        object[] data = swarm.photonView != null ? swarm.photonView.InstantiationData : null;
        return data != null && data.Length > 0 && data[0] as string == Marker;
    }

    /// <summary>The scout an ambush swarm was sent after (every player's game knows it from the swarm's making), or null.</summary>
    internal static Character SentAfter(BeeSwarm swarm)
    {
        object[] data = IsSent(swarm) ? swarm.photonView.InstantiationData : null;
        return data != null && data.Length > 1 && data[1] is int view && Character.GetCharacterWithPhotonID(view, out Character scout) ? scout : null;
    }

    /// <summary>The scout got away from an ambush swarm: far from where it appeared, and far enough from the bees there.</summary>
    internal static bool Lost(BeeSwarm swarm, Character scout) =>
        Vector3.Distance(scout.Center, swarm.lastSawBeehivePosition) > ChaseDistance
        && Vector3.Distance(scout.Center, swarm.transform.position) > (swarm.beesAngry ? LoseAngry : LoseCalm);

    /// <summary>An ambush swarm, or one of the swarms waiting around the map (<see cref="ScatteredBees"/>): no hive.</summary>
    internal static bool IsAmbush(BeeSwarm swarm)
    {
        object[] data = swarm.photonView != null ? swarm.photonView.InstantiationData : null;
        return data != null && data.Length > 0 && (data[0] as string == Marker || data[0] as string == ScatteredBees.Marker);
    }

    /// <summary>Host only; called every frame.</summary>
    internal static void Tick()
    {
        if (!Rules.Enabled(Lvl.Hazards) || !Rules.Hazard(RunSettings.SETTINGTYPE.Hazard_Bees) || !Rules.IsHost || !PhotonNetwork.InRoom || DayNightManager.instance == null || LoadingScreenHandler.loading || !MapHandler.ExistsAndInitialized)
        {
            return;
        }
        DayNightManager clock = DayNightManager.instance;
        float now = clock.timeOfDay % 24f;
        float before = lastTime;
        lastTime = now;
        if (TropicsFireLit)
        {
            // After the Tropics' campfire no more ambushes, also for those still by it on Tropics ground.
            CallOff();
            foreach (Character scout in Scouts())
            {
                if (moments.TryGetValue(scout.photonView.ViewID, out float moment) && !float.IsNaN(moment) && !float.IsInfinity(moment))
                {
                    moments[scout.photonView.ViewID] = float.NaN;
                    MomentsAfterFire++;
                }
            }
            return;
        }
        fireSeen = false;
        if (HeldOff)
        {
            // Held off for a test: moments going by meanwhile are passed over, not all brought at once afterwards.
            return;
        }
        if (before < 0f)
        {
            // The first look of the climb: the rolls are for what is left of this day or night.
            Check(clock, now, false);
            return;
        }
        Checks(clock, out float dayBegins, out float nightBegins);
        // The host corrects the clock now and then; one check never counts twice.
        if ((Passed(before, now, dayBegins) || Passed(before, now, nightBegins)) && Time.time - lastCheckAt >= 30f)
        {
            lastCheckAt = Time.time;
            Check(clock, now, true);
        }
        foreach (Character scout in Scouts())
        {
            if (!moments.ContainsKey(scout.photonView.ViewID))
            {
                Roll(clock, scout, now);
            }
        }
        foreach (Character scout in Scouts())
        {
            if (moments.TryGetValue(scout.photonView.ViewID, out float moment) && !float.IsNaN(moment) && !float.IsInfinity(moment) && Passed(before, now, moment))
            {
                moments[scout.photonView.ViewID] = float.PositiveInfinity;
                MomentsCome++;
                if (scout.data.fullyConscious && InTropics(scout) && !FastForward.On)
                {
                    if (Spawn(scout))
                    {
                        Ambushed(scout);
                    }
                }
                else
                {
                    Plugin.Debug($"Ascent 17: {scout.characterName}'s bee moment came; not in the Tropics, not up or held at a campfire, left alone.");
                }
            }
        }
    }

    /// <summary>A check: the day or the night now begun (or running, at the first look), with a fresh roll for every scout.</summary>
    private static void Check(DayNightManager clock, float now, bool begun)
    {
        stretchIsDay = now >= clock.dayStart && now < clock.dayEnd;
        stretchFrom = stretchIsDay ? clock.dayStart : clock.dayEnd;
        stretchTo = stretchIsDay ? clock.dayEnd : clock.dayStart;
        if (begun && stretchIsDay)
        {
            beeDay++;
        }
        moments.Clear();
        ChecksMade++;
        foreach (Character scout in Scouts())
        {
            Roll(clock, scout, now);
        }
        int coming = moments.Values.Count(m => !float.IsNaN(m));
        Plugin.Debug($"Ascent 17: the bees' check {(begun ? "as the" : "in the")} {(stretchIsDay ? "day" : "night")} {(begun ? "begins" : "running")}: {coming} of {moments.Count} scout(s) to be ambushed, at "
            + string.Join(", ", moments.Values.Where(m => !float.IsNaN(m)).OrderBy(Since).Select(clock.FloatToTimeString)) + ".");
    }

    /// <summary>A scout's roll: an ambush at a moment of their own in what is left of the day or night, apart from everyone else's.</summary>
    private static void Roll(DayNightManager clock, Character scout, float now)
    {
        if (ambushedOn.TryGetValue(scout.photonView.ViewID, out int day) && day == beeDay)
        {
            // Set upon already today: the bees leave them alone until the next day begins.
            moments[scout.photonView.ViewID] = float.NaN;
            RollsSkipped++;
            return;
        }
        if (Random.value >= Chance)
        {
            moments[scout.photonView.ViewID] = float.NaN;
            return;
        }
        float apart = ApartSeconds / (Mathf.Max(clock.dayLengthInMinutes, 0.01f) * 60f) * 24f;
        List<float> others = moments.Values.Where(m => !float.IsNaN(m) && !float.IsInfinity(m)).Select(Since).ToList();
        float at = PickMoment(Since(now) + 0.01f, Mathf.Repeat(stretchTo - stretchFrom, 24f), others, apart);
        moments[scout.photonView.ViewID] = Mathf.Repeat(stretchFrom + at, 24f);
    }

    /// <summary>How long after the day or night now running began an hour is.</summary>
    private static float Since(float hour) => Mathf.Repeat(hour - stretchFrom, 24f);

    /// <summary>
    /// A moment between two times (hours into the day or night) at random among those at least this far from the others;
    /// where none is left that far from them all (more scouts than the day or night has room for), the one furthest from
    /// the nearest of them.
    /// </summary>
    internal static float PickMoment(float from, float to, List<float> others, float apart)
    {
        if (to <= from)
        {
            return from;
        }
        // The times still free: the whole stretch, less a span round each other moment.
        List<(float a, float b)> free = new List<(float, float)> { (from, to) };
        foreach (float other in others)
        {
            List<(float a, float b)> left = new List<(float, float)>();
            foreach ((float a, float b) in free)
            {
                if (other - apart > a)
                {
                    left.Add((a, Mathf.Min(b, other - apart)));
                }
                if (other + apart < b)
                {
                    left.Add((Mathf.Max(a, other + apart), b));
                }
            }
            free = left.Where(f => f.b > f.a).ToList();
        }
        float room = free.Sum(f => f.b - f.a);
        if (room > 1e-5f)
        {
            float pick = Random.Range(0f, room);
            foreach ((float a, float b) in free)
            {
                if (pick <= b - a)
                {
                    return a + pick;
                }
                pick -= b - a;
            }
            return free[free.Count - 1].b;
        }
        // No room: the furthest from the nearest other, among the ends and the middles between them.
        List<float> marks = others.Where(o => o > from && o < to).OrderBy(o => o).Prepend(from).Append(to).ToList();
        List<float> candidates = new List<float> { from, to };
        for (int i = 0; i + 1 < marks.Count; i++)
        {
            candidates.Add((marks[i] + marks[i + 1]) / 2f);
        }
        return candidates.OrderByDescending(c => others.Count == 0 ? float.PositiveInfinity : others.Min(o => Mathf.Abs(o - c))).First();
    }

    /// <summary>The scouts the bees may come for (anywhere: whether they are in the Tropics counts when their moment comes).</summary>
    private static List<Character> Scouts()
    {
        List<Character> scouts = new List<Character>();
        foreach (Character character in Character.AllCharacters)
        {
            if (character != null && !character.isBot && !character.isScoutmaster && character.data != null && !character.data.dead && character.photonView != null)
            {
                scouts.Add(character);
            }
        }
        return scouts;
    }

    /// <summary>The ground below the scout belongs to the Tropics (where it belongs to no biome, the climb's segment decides).</summary>
    internal static bool InTropics(Character character)
    {
        if (Map.TryGetGroundBiome(character.Center, out Biome.BiomeType biome))
        {
            return biome == Biome.BiomeType.Tropics;
        }
        return Map.CurrentPlace == Place.Tropics;
    }

    /// <summary>An ambush swarm for the scout; false when none could be made.</summary>
    private static bool Spawn(Character target)
    {
        string prefab = PrefabName();
        GameObject spawned = PhotonNetwork.Instantiate(prefab, SpawnPoint(target), Quaternion.identity, 0, new object[] { Marker, target.photonView.ViewID });
        BeeSwarm swarm = spawned != null ? spawned.GetComponent<BeeSwarm>() : null;
        if (swarm == null)
        {
            return false;
        }
        swarm.beehiveID = -1;
        swarm.maxHiveDistance = ChaseDistance;
        swarm.beesDispersalTime = AloneSeconds;
        chases.AddOrUpdate(swarm, new Chase { scout = target, from = Time.time + BuzzSeconds });
        sent.RemoveAll(s => s == null);
        sent.Add(swarm);
        Plugin.Log.LogInfo($"Ascent 17: a bee swarm ambushes {target.characterName}.");
        return true;
    }

    /// <summary>Whether it only hovers yet; when that is over, it sets off after its scout: its times begin then.</summary>
    private static bool Hovers(BeeSwarm swarm)
    {
        if (!chases.TryGetValue(swarm, out Chase chase) || chase.on)
        {
            return false;
        }
        if (Time.time < chase.from)
        {
            return true;
        }
        chase.on = true;
        chase.until = Time.time + MinChaseSeconds;
        swarm.beeDispersalTick = 0f;
        swarm.currentAggroCharacter = chase.scout;
        swarm.GetAngry(AngrySeconds);
        return false;
    }

    /// <summary>
    /// 5 m from the scout (level distance), or as far as a burning Torch in their hands holds bees off
    /// (<see cref="TorchBees"/>), in open air; where there is no room for that, 4 m above their head, or right under a
    /// ceiling lower than that. It chases them from there (<see cref="KeepsItsScout"/>).
    /// </summary>
    private static Vector3 SpawnPoint(Character target)
    {
        Vector3 center = target.Center;
        float away = TorchBees.HeldBy(target) ? TorchBees.Middle : SpawnDistance;
        for (int attempt = 0; attempt < 8; attempt++)
        {
            Vector2 flat = Random.insideUnitCircle.normalized;
            Vector3 candidate = center + new Vector3(flat.x, 0f, flat.y) * away + Vector3.up;
            if (HelperFunctions.LineCheck(center, candidate, HelperFunctions.LayerType.TerrainMap).transform == null)
            {
                return candidate;
            }
        }
        Vector3 head = target.Head;
        RaycastHit ceiling = HelperFunctions.LineCheck(head, head + Vector3.up * SpawnAboveHead, HelperFunctions.LayerType.TerrainMap, BodyRadius);
        return head + Vector3.up * (ceiling.transform != null ? ceiling.distance : SpawnAboveHead);
    }

    /// <summary>The swarm prefab the game's beehives use.</summary>
    internal static string PrefabName()
    {
        if (prefabName != null)
        {
            return prefabName;
        }
        foreach (Beehive hive in Beehive.ALL_BEEHIVES)
        {
            if (hive != null && hive.beeSwarmPrefab != null)
            {
                template = hive.beeSwarmPrefab;
                return prefabName = template.gameObject.name;
            }
        }
        foreach (Item item in SingletonAsset<ItemDatabase>.Instance.itemLookup.Values)
        {
            Beehive hive = item != null ? item.GetComponent<Beehive>() : null;
            if (hive != null && hive.beeSwarmPrefab != null)
            {
                template = hive.beeSwarmPrefab;
                return prefabName = template.gameObject.name;
            }
        }
        return FallbackPrefab;
    }

    /// <summary>An ambush swarm belongs to no beehive (the game would otherwise hand it hive number 0).</summary>
    [HarmonyPatch(typeof(BeeSwarm), nameof(BeeSwarm.TryGetBeehive))]
    private static class NoHive
    {
        private static bool Prefix(BeeSwarm __instance)
        {
            if (!IsAmbush(__instance))
            {
                return true;
            }
            __instance.beehiveID = -1;
            return false;
        }
    }

    /// <summary>
    /// An ambush is heard from its first moment on, buzzing as it does when it comes: the game turns a swarm's sound up little
    /// by little, and its buzz while it only hovers can hardly be heard from 5 m.
    /// </summary>
    [HarmonyPatch(typeof(BeeSwarm), nameof(BeeSwarm.Start))]
    private static class HeardAtOnce
    {
        private static void Postfix(BeeSwarm __instance)
        {
            if (IsSent(__instance))
            {
                __instance.beeAngryLoop.volume = Fixes.BeeFixes.Loud;
                __instance.StartCoroutine(AsFromNearer(__instance.beeAngryLoop));
            }
        }

        private static IEnumerator AsFromNearer(AudioSource buzz)
        {
            yield return null;
            float near = buzz.minDistance, far = buzz.maxDistance;
            for (float from = Time.time, age = 0f; age < BuzzSeconds + NearerGoes; age = Time.time - from)
            {
                float times = Mathf.Lerp(SoundsNearer, 1f, (age - BuzzSeconds) / NearerGoes);
                buzz.maxDistance = far * times;
                buzz.minDistance = near * times;
                yield return null;
            }
            buzz.minDistance = near;
            buzz.maxDistance = far;
        }
    }

    /// <summary>So it goes on as long as it hovers (on the host's game; the others take it to be after its scout already: <see cref="Fixes.BeeFixes"/>).</summary>
    [HarmonyPatch(typeof(BeeSwarm), nameof(BeeSwarm.UpdateBeehavior))]
    private static class BuzzesLoudly
    {
        private static void Postfix(BeeSwarm __instance)
        {
            if (chases.TryGetValue(__instance, out Chase chase) && !chase.on && !__instance.dispersing && __instance.photonView.IsMine)
            {
                __instance.beeAngryLoop.volume = Fixes.BeeFixes.Loud;
                __instance.beeIdleLoop.volume = 0f;
            }
        }
    }

    /// <summary>
    /// An ambush swarm keeps after its scout until they got away (<see cref="Lost"/>; not in the first 12 s after it set off)
    /// or pass out (the game drops a target beyond its aggro range or leash).
    /// </summary>
    [HarmonyPatch(typeof(BeeSwarm), nameof(BeeSwarm.TryDeAggro))]
    private static class KeepsItsScout
    {
        private static bool Prefix(BeeSwarm __instance)
        {
            if (!IsSent(__instance))
            {
                return true;
            }
            Character target = __instance.currentAggroCharacter;
            if (target != null && (!target.data.fullyConscious || (!StillChasing(__instance) && Lost(__instance, target))))
            {
                __instance.currentAggroCharacter = null;
            }
            return false;
        }
    }

    /// <summary>
    /// An ambush swarm goes for nobody as long as it hovers. Like hive bees, one that lost its target near the edge of
    /// its range does not pick a new one there; it drifts back to where it appeared and disperses.
    /// </summary>
    [HarmonyPatch(typeof(BeeSwarm), nameof(BeeSwarm.UpdateAggro))]
    private static class StayLeashed
    {
        private static bool Prefix(BeeSwarm __instance)
        {
            if (!IsAmbush(__instance) || !__instance.photonView.IsMine)
            {
                return true;
            }
            bool sent = IsSent(__instance);
            if (sent && Hovers(__instance))
            {
                return false;
            }
            __instance.maxHiveDistance = sent ? ChaseDistance : A17_Hazards.BeeChaseDistance;
            if (sent)
            {
                __instance.beesDispersalTime = AloneSeconds;
            }
            __instance.TryDeAggro();
            return __instance.currentAggroCharacter != null || __instance.currentLastSawHiveDistance <= __instance.maxHiveDistance - __instance.hiveAggroDistance;
        }
    }
}
