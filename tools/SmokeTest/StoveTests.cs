using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using Peak;
using Photon.Pun;
using UltimateAscent.Core;
using UnityEngine;
using Status = CharacterAfflictions.STATUSTYPE;

namespace UltimateAscent.SmokeTest;

/// <summary>
/// A burned-out Portable Stove warms nobody (stoveout; every ascent, so one of the game's own and 17): set up from the hand
/// as a player does, it takes cold off the scout beside it while it burns, and none once it is out; for a player who joins
/// later it is out as well. What the game's own code leaves on is noted before the fix has its turn, and put back for 3 s,
/// to see that the measuring notices it. In the Gloom (stovegloom; a map with it: -Biome MS) it keeps the sleepy fog and the
/// ghosts off the scout beside it while it burns, and no longer once it is out; the game has it the other way round.
/// </summary>
internal sealed partial class Runner
{
    private const float WarmthSeconds = 3f;

    /// <summary>Whether the game's own code left a fire's warmth on as it went out (null: none has gone out yet).</summary>
    private static bool? leftWarm;

    [HarmonyPatch(typeof(Campfire), nameof(Campfire.Extinguish_Rpc))]
    private static class LeftWarmByTheGame
    {
        [HarmonyPriority(Priority.First)]
        private static void Postfix(Campfire __instance)
        {
            leftWarm = __instance.enableWhenLit != null && __instance.enableWhenLit.activeSelf;
        }
    }

    /// <summary>What the game's own code made of a stove's Gloom safe zone as the stove was made, and as it went out (null: not yet).</summary>
    private static bool? zoneAtStart, zoneAtEnd;

    [HarmonyPatch(typeof(Campfire), nameof(Campfire.Awake))]
    private static class ZoneAsTheGameStartsIt
    {
        [HarmonyPriority(Priority.First)]
        private static void Postfix(Campfire __instance)
        {
            if (__instance.forceLit && __instance.safeZone != null)
            {
                zoneAtStart = __instance.safeZone.isLit;
            }
        }
    }

    [HarmonyPatch(typeof(Campfire), nameof(Campfire.Extinguish_Rpc))]
    private static class ZoneAsTheGameLeavesIt
    {
        [HarmonyPriority(Priority.First)]
        private static void Postfix(Campfire __instance)
        {
            if (__instance.safeZone != null)
            {
                zoneAtEnd = __instance.safeZone.isLit;
            }
        }
    }

    /// <summary>The use button (the left mouse button) held down by a check; whether it already was a frame ago.</summary>
    private static bool useButton, useButtonBefore;

    private static void UseInput(CharacterInput __instance)
    {
        Character local = Character.localCharacter;
        if (local == null || local.input != __instance)
        {
            return;
        }
        __instance.usePrimaryIsPressed = useButton;
        __instance.usePrimaryWasPressed = useButton && !useButtonBefore;
        __instance.usePrimaryWasReleased = !useButton && useButtonBefore;
        useButtonBefore = useButton;
    }

    /// <summary>Who broke off a use under way, and how far it had come.</summary>
    private static readonly List<string> brokenOff = new List<string>();

    private static void BrokenOff(Item __instance)
    {
        if (!__instance.isUsingPrimary)
        {
            return;
        }
        Constructable build = __instance.GetComponent<Constructable>();
        IEnumerable<string> callers = new System.Diagnostics.StackTrace(2, false).GetFrames().Take(4).Select(f => $"{f.GetMethod()?.DeclaringType?.Name}.{f.GetMethod()?.Name}");
        brokenOff.Add($"at {__instance.castProgress:0.00} by {string.Join(" < ", callers)}: a window open {GUIManager.instance.windowBlockingInput}, wheel {GUIManager.instance.wheelActive}"
            + (build != null ? $", room {build.valid}, {Vector3.Distance(MainCamera.instance.transform.position, build.currentConstructHit.point):0.0} m from the camera (at most {build.maxConstructDistance:0.#})" : ""));
    }

    /// <summary>Notes what the game's own code does to a stove, and lets a check hold the use button, until it is unpatched.</summary>
    private static Harmony WatchStoves(string id)
    {
        Harmony watch = new Harmony("UltimateAscent.SmokeTest." + id);
        foreach (Type patch in new[] { typeof(LeftWarmByTheGame), typeof(ZoneAsTheGameStartsIt), typeof(ZoneAsTheGameLeavesIt) })
        {
            watch.CreateClassProcessor(patch).Patch();
        }
        watch.Patch(AccessTools.Method(typeof(CharacterInput), "Sample"), postfix: new HarmonyMethod(typeof(Runner), nameof(UseInput)));
        watch.Patch(AccessTools.Method(typeof(Item), nameof(Item.CancelUsePrimary)), prefix: new HarmonyMethod(typeof(Runner), nameof(BrokenOff)));
        return watch;
    }

    /// <summary>The stove set up last (null: it came to nothing).</summary>
    private Campfire setUp;

    /// <summary>A Portable Stove set up 2 m ahead from the hand, as a player does: looked at, the use button held for its 2 s.</summary>
    private IEnumerator SetUpStove(Item stove, Vector3 start, Vector3 way, int ascent)
    {
        setUp = null;
        Character local = Local;
        yield return WarpOnto(start + Vector3.up * 1.1f);
        yield return SpawnIntoHand(stove);
        if (held == null)
        {
            Fail($"a Portable Stove in the hand ({ascent})");
            yield break;
        }
        Vector3 spot = GroundUnder(start + way * 2f);
        Constructable build = held.GetComponent<Constructable>();
        // (Looking into the void counts as room for the game, which then breaks off at once.)
        for (float until = Time.time + 4f; Time.time < until && !(build.valid && build.currentConstructHit.collider != null);)
        {
            LookAtPoint(local, spot);
            yield return null;
        }
        HashSet<Campfire> before = new HashSet<Campfire>(Campfire.ALL_CAMPFIRES);
        brokenOff.Clear();
        useButton = true;
        for (float until = Time.time + 6f; Time.time < until && setUp == null;)
        {
            yield return null;
            setUp = Campfire.ALL_CAMPFIRES.FirstOrDefault(c => c != null && !before.Contains(c));
        }
        useButton = false;
        yield return new WaitForSeconds(0.3f);
        if (setUp == null)
        {
            Fail($"a Portable Stove set up from the hand ({ascent})",
                $"none stands; room for it {build != null && build.valid}, passed out {local.data.passedOut}, broken off {brokenOff.Count} times: {string.Join(" | ", brokenOff.Take(3))}");
        }
    }

    /// <summary>A stove's last second, then out by itself.</summary>
    private static IEnumerator BurnOut(Campfire fire)
    {
        fire.beenBurningFor = fire.burnsFor - 1f;
        for (float until = Time.time + 5f; Time.time < until && fire.state != Campfire.FireState.Spent;)
        {
            yield return null;
        }
    }

    private IEnumerator StoveOutCheck()
    {
        Character local = Local;
        int climbed = Ascents._currentAscent;
        Item stove = ItemByName("PortableStovetopItem");
        if (stove == null || !GoatStage(local.Center, out Vector3 start, out Vector3 way))
        {
            Fail("a Portable Stove and level ground to set it up on", stove == null ? "no such item" : "no level ground near the scout");
            yield break;
        }
        string placedName = stove.GetComponent<Constructable>().constructedPrefab.name;
        List<GameObject> placed = new List<GameObject>();
        float lost = 0f;
        // The cold a scout loses in 3 s out in the cold: a scout warms themselves only once nothing has made them cold for 2 s.
        IEnumerator ColdLost()
        {
            Afflictions.SetStatus(Status.Hot, 0f);
            Afflictions.SetStatus(Status.Cold, 0.6f);
            float before = Afflictions.GetCurrentStatus(Status.Cold);
            for (float until = Time.time + WarmthSeconds; Time.time < until;)
            {
                local.data.sinceAddedCold = 0f;
                yield return null;
            }
            lost = (before - Afflictions.GetCurrentStatus(Status.Cold)) * 100f;
        }
        Harmony watch = WatchStoves("stoveout");
        Action calm = CalmForMeasuring();
        try
        {
            foreach (int ascent in new[] { 1, 17 })
            {
                Ascents._currentAscent = ascent;
                HostOptions.Invalidate();
                Protect(true);
                yield return SetUpStove(stove, start, way, ascent);
                Campfire fire = setUp;
                if (fire == null)
                {
                    yield break;
                }
                placed.Add(fire.gameObject);
                StatusEmitter warmth = fire.GetComponentsInChildren<StatusEmitter>(true).FirstOrDefault(e => e.statusType == Status.Cold && e.amount < 0f);
                if (warmth == null)
                {
                    Fail($"a Portable Stove set up from the hand ({ascent})", "it has no warmth");
                    yield break;
                }
                yield return WarpOnto(GroundUnder(fire.transform.position - way * 1.2f) + Vector3.up * 1.1f);
                LookAtPoint(local, fire.transform.position);
                string Off() => $"{Vector3.Distance(local.Center, warmth.transform.position):0.0} m from its warmth (reach {warmth.radius:0.#} m)";
                Protect(false);
                yield return ColdLost();
                float burning = lost;
                Screenshot($"stove-burning-{ascent}");
                Check($"a Portable Stove warms the scout beside it while it burns ({ascent})", fire.Lit && burning > 10f,
                    $"{burning:0.0} cold lost in {WarmthSeconds:0} s, {Off()}; it burns {fire.burnsFor:0} s");

                leftWarm = null;
                yield return BurnOut(fire);
                bool spent = fire.state == Campfire.FireState.Spent;
                yield return new WaitForSeconds(0.7f);
                yield return ColdLost();
                float after = lost;
                string where = Off();
                int on = fire.GetComponentsInChildren<StatusEmitter>().Length;
                bool gloom = fire.safeZone != null && fire.safeZone.isLit;
                Screenshot($"stove-out-{ascent}");
                yield return null;
                // As the game leaves it, for 3 s.
                fire.enableWhenLit.SetActive(true);
                yield return ColdLost();
                float asInTheGame = lost;
                fire.enableWhenLit.SetActive(false);
                Protect(true);
                Check($"burned out, it warms them no more ({ascent})", spent && !fire.Lit && Mathf.Abs(after) < 0.1f && on == 0,
                    $"out {spent}: {after:0.0} cold lost in {WarmthSeconds:0} s, {where}; {on} of its warmth and heat zones on; it keeps the Gloom's fog off: {gloom}");
                Check($"as the game leaves it, it would go on warming them ({ascent})", leftWarm == true && asInTheGame > 10f,
                    $"its warmth on after the game's own code: {leftWarm}; put back on: {asInTheGame:0.0} cold lost in {WarmthSeconds:0} s");

                // A player who joins later: their game makes the stove, lit, and puts it out at once.
                GameObject copy = PhotonNetwork.Instantiate(placedName, fire.transform.position + way * 3f, Quaternion.identity, 0);
                placed.Add(copy);
                Campfire late = copy.GetComponent<Campfire>();
                bool lit = late.Lit && copy.GetComponentsInChildren<StatusEmitter>().Length > 0;
                late.Extinguish_Rpc();
                Check($"for a player who joins after it burned out it is out too ({ascent})", lit && !late.Lit && copy.GetComponentsInChildren<StatusEmitter>().Length == 0,
                    $"lit as it is made {lit}, then lit {late.Lit}, {copy.GetComponentsInChildren<StatusEmitter>().Length} warmth and heat zones on");
                yield return new WaitForSeconds(0.3f);
            }
        }
        finally
        {
            useButton = useButtonBefore = false;
            watch.UnpatchSelf();
            Ascents._currentAscent = climbed;
            HostOptions.Invalidate();
            Afflictions.SetStatus(Status.Cold, 0f);
            calm();
            Protect(true);
            foreach (GameObject thing in placed.Where(t => t != null && t.GetComponent<PhotonView>() != null))
            {
                PhotonNetwork.Destroy(thing);
            }
        }
    }

    private const float FogSeconds = 4f;

    private IEnumerator StoveGloomCheck()
    {
        // The only other fire lit from the start is the crashed plane's: there the game puts the zone on itself, as each scout arrives.
        Campfire flame = Campfire.ALL_CAMPFIRES.FirstOrDefault(c => c != null && c.forceLit && c.safeZone != null);
        if (flame != null)
        {
            bool was = flame.safeZone.isLit;
            flame.safeZone.isLit = false;
            flame.CheckIfSyncNeeded(Local);
            yield return new WaitForSeconds(0.3f);
            Check("the crashed plane's flame, lit from the start too, has its safe zone from the game itself", was && flame.safeZone.isLit,
                $"on {was}; put off and a scout arriving: on {flame.safeZone.isLit}; it burns {flame.burnsFor:0} s");
        }
        yield return ToTheGloom();
        Peak.GhostBallSpawner spawner = Peak.GhostBallSpawner.Instance;
        if (!Map.InGloom || spawner == null)
        {
            Info("the stove's Gloom checks are skipped", $"no Gloom on this map (place {Map.CurrentPlace}); run with -Biome MS");
            yield break;
        }
        Character local = Local;
        int climbed = Ascents._currentAscent;
        Item stove = ItemByName("PortableStovetopItem");
        Peak.StatusFieldGloom[] fogs = FindObjectsByType<Peak.StatusFieldGloom>(FindObjectsSortMode.None);
        bool InFog(Vector3 at) => fogs.Any(f => f != null && f.isActiveAndEnabled && f.PointInField(at));
        // The scout arrives on a ledge far above the fog: down on the swamp's floor, from the middle of the fog outwards, or by the Hot Dogs that stand there.
        Vector3 start = Vector3.zero, way = Vector3.zero;
        IEnumerable<Vector3> floor = fogs.Where(f => f.isActiveAndEnabled).Select(f => f.transform.position)
            .Concat(FindObjectsByType<Item>(FindObjectsSortMode.None).Where(i => i.gameObject.name.StartsWith("Glizzy_CattailVariant")).Select(i => i.transform.position));
        if (stove == null || !floor.Any(near => GhostLane(near, 5f, out start, out way, out _, at => InFog(at + Vector3.up * 1.8f))))
        {
            Fail("a Portable Stove and flat open ground in the Gloom's fog", stove == null ? "no such item" : $"no such ground, the scout at {local.Center:F0}; fog fields: "
                + string.Join(", ", fogs.Select(f => $"{f.name} at {f.transform.position:F0}, active {f.isActiveAndEnabled}")));
            yield break;
        }
        Info("flat open ground in the Gloom's fog", $"at {start:F0}, {start.y - fogs.Where(f => f.isActiveAndEnabled).Max(f => f.transform.position.y):0.0} m from the fog's top");
        // As in a climb: the campfire the scouts came from has burned out, and no bell tower is lit yet.
        foreach (Campfire camp in Campfire.ALL_CAMPFIRES.Where(c => c != null && c.state == Campfire.FireState.Lit && c.view.IsMine && c != flame))
        {
            camp.beenBurningFor = camp.burnsFor + 1f;
        }
        List<Peak.GloomSafeZone> On() => Peak.GloomSafeZone.ALL_GLOOM_SAFE_ZONES.Where(z => z != null && z.isLit).ToList();
        for (float until = Time.time + 4f; Time.time < until && On().Count > 0;)
        {
            yield return null;
        }
        Info("safe zones on in the Gloom before the stove", $"{On().Count} ({string.Join(", ", On().Select(z => z.name))})");
        // How far the fog lets the scout see: 4.5 beside a safe zone, 0 away from them. (The game's "FogSafeZone" is no measure: no shader reads it.)
        float Open() => Shader.GetGlobalFloat("GloomVisibiltyOffset");
        string placedName = stove.GetComponent<Constructable>().constructedPrefab.name;
        List<GameObject> placed = new List<GameObject>();
        // How drowsy the fog makes the scout in 4 s, the ghosts kept away.
        float gained = 0f;
        IEnumerator Drowsier()
        {
            Protect(false);
            Afflictions.SetStatus(Status.Drowsy, 0f);
            Afflictions.currentIncrementalStatuses[(int)Status.Drowsy] = 0f;
            for (float until = Time.time + FogSeconds; Time.time < until;)
            {
                spawner.tick = 0f;
                yield return null;
            }
            gained = (Afflictions.GetCurrentStatus(Status.Drowsy) + Afflictions.GetIncrementalStatus(Status.Drowsy)) * 100f;
            Protect(true);
            Afflictions.SetStatus(Status.Drowsy, 0f);
        }
        // What the fog looks like round the scout, and the safe zones it goes by.
        string Look()
        {
            Peak.FogSafeZoneManager manager = Peak.FogSafeZoneManager.instance;
            List<Peak.GloomSafeZone> on = On();
            return $"sight {Open():0.00}; {on.Count} safe zones on ({string.Join(", ", on.Take(4).Select(z => $"{z.name} {Vector3.Distance(z.transform.position, local.Center):0} m off"))}), "
                + $"nearest {(manager != null && manager.closestZone != null ? manager.closestZone.name : "none")}";
        }
        // The game's ghost, risen already, brought in 12 m behind the scout, until it arms or for 8 s.
        bool pushed = false, armed = false;
        float closest = 0f;
        IEnumerator Ghost()
        {
            pushed = armed = false;
            closest = float.MaxValue;
            Vector3 at = local.Center - way * 12f;
            at.y = Mathf.Max(local.Center.y + 0.5f, spawner.chaseHeightTransform.position.y + 0.1f);
            Peak.GhostBall ghost = PhotonNetwork.Instantiate(spawner.ghostBallPrefab.name, at, Quaternion.identity, 0).GetComponent<Peak.GhostBall>();
            ghost.maxHeight = spawner.maxHeightTransform.position.y;
            ghost.chaseHeight = spawner.chaseHeightTransform.position.y;
            spawner.currentGhostBall = ghost;
            for (float until = Time.time + 8f; Time.time < until && ghost != null && !armed;)
            {
                yield return null;
                if (ghost != null)
                {
                    // Never burned to death: that would be an achievement.
                    ghost.burnHealth = 3f;
                    closest = Mathf.Min(closest, Vector3.Distance(ghost.transform.position, local.Center));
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
        Harmony watch = WatchStoves("stovegloom");
        Action calm = CalmForMeasuring();
        try
        {
            if (spawner.currentGhostBall != null)
            {
                PhotonNetwork.Destroy(spawner.currentGhostBall.gameObject);
            }
            foreach (int ascent in new[] { 1, 17 })
            {
                Ascents._currentAscent = ascent;
                HostOptions.Invalidate();
                Protect(true);
                yield return WarpOnto(start + Vector3.up * 1.1f);
                LookAtPoint(local, GroundUnder(start + way * 2f));
                yield return Drowsier();
                float bare = gained;
                Info($"the fog's look without a stove ({ascent})", Look());
                Screenshot($"stovegloom-none-{ascent}");
                yield return null;
                zoneAtStart = zoneAtEnd = null;
                yield return SetUpStove(stove, start, way, ascent);
                Campfire fire = setUp;
                if (fire == null)
                {
                    yield break;
                }
                placed.Add(fire.gameObject);
                Peak.GloomSafeZone zone = fire.safeZone;
                bool? gameBurning = zoneAtStart;
                yield return Drowsier();
                float burning = gained;
                string where = $"{Vector3.Distance(local.Center, fire.transform.position):0.0} m from it (it keeps {zone.statusProtectionRadius:0.#} m safe)";
                bool lit = fire.Lit;
                float openBurning = Open();
                Info($"the fog's look beside a burning stove ({ascent})", Look());
                Screenshot($"stovegloom-burning-{ascent}");
                yield return null;
                bool pushedLit = false, armedLit = false;
                float closestLit = 0f;
                if (ascent == 1)
                {
                    yield return Ghost();
                    (pushedLit, armedLit, closestLit) = (pushed, armed, closest);
                }
                // As the game has it for those who saw it set up.
                zone.isLit = false;
                yield return Drowsier();
                float gameBurningDrowsy = gained;
                zone.isLit = true;

                yield return BurnOut(fire);
                bool spent = fire.state == Campfire.FireState.Spent;
                bool? gameOut = zoneAtEnd;
                yield return Drowsier();
                float after = gained;
                int others = On().Count;
                float openOut = Open();
                Info($"the fog's look beside a burned-out stove ({ascent})", Look());
                Screenshot($"stovegloom-out-{ascent}");
                yield return null;
                Check($"the fog opens round a burning stove, and closes once it is out with no other fire lit ({ascent})", openBurning > 4f && openOut < 0.1f && others == 0,
                    $"sight {openBurning:0.00} beside it burning, {openOut:0.00} {FogSeconds:0} s after it went out; other safe zones on {others}");
                if (ascent == 1)
                {
                    yield return Ghost();
                }
                bool stillOut = !zone.isLit;
                // As the game leaves it.
                zone.isLit = true;
                yield return Drowsier();
                float gameOutDrowsy = gained;
                zone.isLit = false;

                Check($"in the Gloom's fog a Portable Stove keeps the drowsiness off the scout beside it while it burns ({ascent})", lit && bare > 2.5f && burning < 0.05f,
                    $"{burning:0.0} drowsier in {FogSeconds:0} s, {where}; without a stove {bare:0.0}");
                Check($"burned out, it keeps the fog off no longer ({ascent})", spent && stillOut && Mathf.Abs(after - bare) < 0.6f, $"out {spent}: {after:0.0} drowsier in {FogSeconds:0} s, without a stove {bare:0.0}");
                Check($"as the game has it, it is the other way round ({ascent})", gameBurning == false && gameOut == true && Mathf.Abs(gameBurningDrowsy - bare) < 0.6f && gameOutDrowsy < 0.05f,
                    $"its safe zone on after the game's own code: burning {gameBurning}, burned out {gameOut}; put that way: {gameBurningDrowsy:0.0} drowsier in {FogSeconds:0} s while it burns, {gameOutDrowsy:0.0} once it is out");
                if (ascent == 1)
                {
                    Check("a ghost is pushed back from the scout beside a burning stove and never arms; once the stove is out it comes and arms (1)", pushedLit && !armedLit && !pushed && armed,
                        $"burning: pushed {pushedLit}, armed {armedLit}, came within {closestLit:0.0} m; out: pushed {pushed}, armed {armed}, came within {closest:0.0} m");
                }

                // Who joins while it burns gets it lit, then put out; who joins later has it made and put out at once.
                bool Zone(bool joinsWhileItBurns, out bool litZone)
                {
                    GameObject copy = PhotonNetwork.Instantiate(placedName, fire.transform.position + way * 2f, Quaternion.identity, 0);
                    placed.Add(copy);
                    Campfire theirs = copy.GetComponent<Campfire>();
                    if (joinsWhileItBurns)
                    {
                        theirs.Light_Rpc(false, 10f);
                    }
                    litZone = theirs.safeZone.isLit;
                    theirs.Extinguish_Rpc();
                    return theirs.safeZone.isLit;
                }
                bool earlyOut = Zone(true, out bool earlyLit);
                bool lateOut = Zone(false, out _);
                Check($"for a player who joins it goes by its fire too ({ascent})", earlyLit && !earlyOut && !lateOut,
                    $"joined while it burns: safe {earlyLit}, once it is out {earlyOut}; joined after it burned out: {lateOut}");
                yield return new WaitForSeconds(0.3f);
            }
        }
        finally
        {
            useButton = useButtonBefore = false;
            watch.UnpatchSelf();
            Ascents._currentAscent = climbed;
            HostOptions.Invalidate();
            Afflictions.SetStatus(Status.Drowsy, 0f);
            calm();
            Protect(true);
            foreach (GameObject thing in placed.Where(t => t != null && t.GetComponent<PhotonView>() != null))
            {
                PhotonNetwork.Destroy(thing);
            }
        }
    }
}
