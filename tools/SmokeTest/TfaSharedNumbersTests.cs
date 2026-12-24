using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using BepInEx;
using HarmonyLib;
using Photon.Pun;
using UltimateAscent.Core;
using UltimateAscent.Features;
using UnityEngine;
using Zorro.Core;
using Status = CharacterAfflictions.STATUSTYPE;
using Tfa = UltimateAscent.Compat.Tfa;

namespace UltimateAscent.SmokeTest;

/// <summary>
/// The game's numbers that this mod and True Final Ascent both change for the length of one of its methods: both changes
/// must reach the game, and the number must be the game's own again afterwards. Harmony takes changes back in the order it
/// made them, so two mods that each put back "what was there before" leave the first one's change behind for good.
/// </summary>
internal sealed partial class Runner
{
    /// <summary>True Final Ascent's weather menu: its weathers started and ended by hand, none coming by themselves.</summary>
    private sealed class TfaSky
    {
        private readonly MethodInfo start;
        private readonly MethodInfo stop;
        private readonly MethodInfo manual;

        internal TfaSky()
        {
            Type weather = Tfa.Present ? TfaType("FinalAscentWeather") : null, level = Tfa.Present ? TfaType("FinalAscentApoLevel") : null;
            start = weather != null ? AccessTools.Method(weather, "Start", new[] { typeof(string), typeof(float), typeof(bool) }) : null;
            stop = weather != null ? AccessTools.Method(weather, "Stop") : null;
            manual = level != null ? AccessTools.Method(level, "RestoreManual") : null;
        }

        internal bool Ready => Tfa.ApocalypseActive && start != null && stop != null && manual != null;

        internal void ByHand(bool on)
        {
            manual.Invoke(null, new object[] { on });
            PhotonNetwork.CurrentRoom.SetCustomProperties(new ExitGames.Client.Photon.Hashtable { { "APOM", on } });
        }

        internal IEnumerator Off()
        {
            for (float until = Time.time + 12f; Time.time < until && Tfa.WeatherRunning;)
            {
                stop.Invoke(null, null);
                yield return new WaitForSeconds(0.5f);
            }
            yield return new WaitForSeconds(1.5f);
        }

        internal IEnumerator On(string key, bool extreme)
        {
            yield return Off();
            start.Invoke(null, new object[] { key, 120f, extreme });
            for (float until = Time.time + 10f; Time.time < until && (Tfa.Weather != key || Tfa.WeatherExtreme != extreme);)
            {
                yield return null;
            }
        }
    }

    // What the game's methods found, read after every mod's changes to them.
    private static Func<float> sharedSand, sharedPull;
    private static readonly List<(float seen, float theirs)> sharedClimb = new List<(float, float)>();
    private static readonly List<(float seen, float pull)> sharedBalloon = new List<(float, float)>();
    private static readonly List<float> sharedTouch = new List<float>();
    private static CollisionModifier sharedSpikes;
    private static float sharedHeat, sharedGlider;
    private static Vector2 sharedReach;

    private static void SharedClimb(CharacterClimbing __instance)
    {
        if (__instance.character == Character.localCharacter)
        {
            sharedClimb.Add((__instance.climbSpeedMod, sharedSand != null ? sharedSand() : 1f));
        }
    }

    private static void SharedHeat(CharacterAfflictions __instance)
    {
        if (__instance.character == Character.localCharacter)
        {
            sharedHeat = __instance.hotReductionPerSecond;
        }
    }

    private static void SharedReach(RescueHook __instance) => sharedReach = new Vector2(__instance.range, __instance.rangeDownward);

    private static void SharedGlider(Glider __instance) => sharedGlider = __instance.stamUse;

    private static void SharedTouch(CollisionModifier __instance, Character character)
    {
        if (__instance == sharedSpikes && character == Character.localCharacter)
        {
            sharedTouch.Add(__instance.damage);
        }
    }

    private static void SharedBalloon(TiedBalloon __instance) => sharedBalloon.Add((__instance.floatForce, sharedPull != null ? sharedPull() : 0f));

    /// <summary>
    /// "-Only tfashared", with -Apocalypse: a scout climbs a test wall before, in and after TFA's extreme Sandstorm; heals
    /// heat in its extreme Hot Sun; as one of its small scouts touches a sea urchin, aims a Rescue Claw, holds a Glider and
    /// throws a heavy fungus, then the same at full size; has a balloon tied on in its reversed gravity; and is rolled up
    /// into its Cactus Ball with an Auto-Parachute on.
    /// </summary>
    private IEnumerator TfaSharedNumbers()
    {
        SharedPatches();
        TfaSky sky = new TfaSky();
        MethodInfo sand = AccessTools.Method(TfaType("FinalAscentHaboob"), "ClimbFactor");
        MethodInfo blows = AccessTools.PropertyGetter(TfaType("FinalAscentWindStorm"), "SandStrength");
        MethodInfo pull = AccessTools.Method(TfaType("FinalAscentAntigrav"), "Pull");
        MethodInfo resize = AccessTools.Method(TfaType("FinalAscentSize"), "Set");
        MethodInfo shrunk = AccessTools.Method(TfaType("FinalAscentSizeBody"), "Shrunk");
        MethodInfo reach = AccessTools.Method(TfaType("FinalAscentSizeRange"), "Reach");
        if (!sky.Ready || new object[] { sand, blows, pull, resize, shrunk, reach }.Any(m => m == null))
        {
            Info("the numbers shared with TFA are skipped", $"Apocalypse {Tfa.ApocalypseActive}, its weather menu {sky.Ready}; sand {sand != null} {blows != null}, gravity {pull != null}, "
                + $"sizes {resize != null} {shrunk != null} {reach != null}");
            yield break;
        }
        Character local = Local;
        CharacterClimbing climbing = local.refs.climbing;
        float Shrunk() => (float)shrunk.Invoke(null, new object[] { local });
        IEnumerator Size(int mode)
        {
            resize.Invoke(null, new object[] { Enum.ToObject(resize.GetParameters()[0].ParameterType, mode), mode == 0 ? 0f : 300f });
            for (float until = Time.time + 8f; Time.time < until && (mode == 1 ? Shrunk() < 0.99f : Shrunk() > 0.01f);)
            {
                yield return null;
            }
            yield return new WaitForSeconds(0.5f);
        }
        sharedClimb.Clear();
        sharedBalloon.Clear();
        sharedTouch.Clear();
        sharedSand = () => (float)sand.Invoke(null, new object[] { Character.localCharacter });
        sharedPull = () => (float)pull.Invoke(null, null);
        Harmony spies = new Harmony("ultimateascent.smoketest.tfashared");
        void Spy(MethodInfo method, string with) => spies.Patch(method, prefix: new HarmonyMethod(typeof(Runner), with) { priority = Priority.Last });
        Spy(AccessTools.Method(typeof(CharacterClimbing), "GetRequestedPostition"), nameof(SharedClimb));
        Spy(AccessTools.Method(typeof(CharacterAfflictions), "UpdateNormalStatuses"), nameof(SharedHeat));
        Spy(AccessTools.Method(typeof(RescueHook), "GetHit"), nameof(SharedReach));
        Spy(AccessTools.Method(typeof(Glider), "FixedUpdate"), nameof(SharedGlider));
        Spy(AccessTools.Method(typeof(CollisionModifier), "Collide"), nameof(SharedTouch));
        Spy(AccessTools.Method(typeof(TiedBalloon), "FixedUpdate"), nameof(SharedBalloon));
        spies.Patch(AccessTools.Method(typeof(CharacterInput), "Sample"), postfix: new HarmonyMethod(typeof(Runner), nameof(ForceInput)));
        sky.ByHand(true);
        Protect(true);
        GameObject wall = null;
        Item claw = ItemByName("RescueHook"), glider = ItemByName("Glider"), fungus = ItemByName("ShelfShroom");
        try
        {
            yield return sky.Off();
            yield return UntilUp(local);

            // A wall to climb, 4 m off in the open.
            Vector3 way = Vector3.ProjectOnPlane(OpenWay(local), Vector3.up).normalized;
            RaycastHit ground = HelperFunctions.LineCheck(local.Center + Vector3.up, local.Center + Vector3.down * 6f, HelperFunctions.LayerType.TerrainMap);
            Vector3 floor = ground.transform != null ? ground.point : local.Center + Vector3.down;
            wall = TestBlock("Climbing Wall", floor + way * 4.5f + Vector3.up * 9f, new Vector3(5f, 22f, 1f), way);
            Vector3 foot = floor + way * 3.2f + Vector3.up * 1.1f;
            float metres = 0f;
            IEnumerator Climb(float seconds)
            {
                metres = -1f;
                climbing.StopAnyClimbing();
                yield return WarpOnto(foot);
                for (float until = Time.time + 4f; Time.time < until && !local.data.isClimbing;)
                {
                    local.data.lookValues = HelperFunctions.DirectionToLook(way);
                    climbing.TryToStartWallClimb(forceAttempt: true, way);
                    yield return null;
                }
                if (!local.data.isClimbing)
                {
                    yield break;
                }
                forcedMove = new Vector2(0f, 1f);
                forcedSprint = false;
                forcingInput = true;
                yield return new WaitForSeconds(0.5f);
                sharedClimb.Clear();
                float from = Time.time, low = local.Center.y;
                while (Time.time - from < seconds && local.data.isClimbing)
                {
                    local.data.currentStamina = local.GetMaxStamina();
                    yield return null;
                }
                metres = (local.Center.y - low) / Mathf.Max(0.1f, Time.time - from);
                forcingInput = false;
            }
            float ours() => 1f - local.refs.afflictions.GetCurrentStatus(Status.Cold) * 0.35f;
            yield return Climb(2f);
            float before = metres;
            yield return sky.On("sand", true);
            for (float until = Time.time + 60f; Time.time < until && (float)blows.Invoke(null, null) < 0.5f;)
            {
                yield return null;
            }
            float strength = (float)blows.Invoke(null, null);
            yield return Climb(2f);
            float inStorm = metres, worst = sharedClimb.Count > 0 ? sharedClimb.Max(s => Mathf.Abs(s.seen - s.theirs * ours())) : -1f;
            string told = sharedClimb.Count == 0 ? "no step seen" : $"{sharedClimb.Count} steps, at {sharedClimb.First().seen:0.000} first and {sharedClimb.Last().seen:0.000} last (TFA's share {sharedClimb.Last().theirs:0.000})";
            Check("in TFA's extreme Sandstorm a scout climbs as slowly as TFA means, not slower with every step (22)",
                sharedClimb.Count > 20 && strength >= 0.5f && worst < 0.03f && sharedClimb.Last().theirs < 0.99f,
                $"{told}, {worst:0.000} off at most; {inStorm:0.00} m/s, {before:0.00} before the storm; the storm at {strength:0.00}, the speed left at {climbing.climbSpeedMod:0.000}");
            yield return sky.Off();
            for (float until = Time.time + 20f; Time.time < until && (float)blows.Invoke(null, null) > 0.01f;)
            {
                yield return null;
            }
            yield return Climb(2f);
            Check("after the storm they climb as fast as before it", before > 0.2f && metres > before * 0.9f && metres < before * 1.1f && Mathf.Abs(climbing.climbSpeedMod - 1f) < 0.001f,
                $"{metres:0.00} m/s, {before:0.00} before it; the climbing speed is at {climbing.climbSpeedMod:0.000}");
            climbing.StopAnyClimbing();
            yield return WarpOnto(floor + Vector3.up * 1.1f);

            // Heat in the extreme Hot Sun: TFA halves how fast it goes.
            yield return new WaitForSeconds(1f);
            float healed = sharedHeat, own = local.refs.afflictions.hotReductionPerSecond;
            yield return sky.On("sun", true);
            yield return new WaitForSeconds(3f);
            float sunny = sharedHeat, rate = local.refs.afflictions.hotReductionPerSecond;
            Check("in TFA's extreme Hot Sun heat heals half as fast, as TFA means it to, by the ascent's own rate",
                Tfa.WeatherExtreme && own > 0f && Mathf.Abs(healed - own) < 0.0001f && Mathf.Abs(sunny - rate * 0.5f) < 0.0001f && Mathf.Abs(rate - own) < 0.0001f,
                $"{healed * 100f:0.00} heat a second before it, {sunny * 100f:0.00} in it; the scout's own rate {own * 100f:0.00} and {rate * 100f:0.00}");
            yield return sky.Off();

            // A sea urchin, touched by a small scout first, then at full size.
            sharedSpikes = FindObjectsByType<CollisionModifier>(FindObjectsSortMode.None).Where(IsUrchin).Where(m => m.GetComponent<Collider>() != null)
                .OrderByDescending(m => m.transform.position.y > 0.3f).ThenBy(m => Vector3.Distance(m.transform.position, local.Center)).FirstOrDefault();
            float poison = 0f;
            IEnumerator Touch()
            {
                sharedTouch.Clear();
                poison = 0f;
                Protect(false);
                ClearStatuses(Afflictions);
                Bounds spikes = sharedSpikes.GetComponent<Collider>().bounds;
                for (int go = 0; go < 6 && sharedTouch.Count == 0; go++)
                {
                    Vector3 aside = Quaternion.Euler(0f, go * 60f, 0f) * Vector3.forward * (go == 0 ? 0f : 0.15f);
                    local.photonView.RPC("WarpPlayerRPC", RpcTarget.All, new Vector3(spikes.center.x, spikes.max.y + 1.3f, spikes.center.z) + aside, false);
                    for (float until = Time.time + 2.5f; Time.time < until && sharedTouch.Count == 0;)
                    {
                        yield return null;
                    }
                }
                yield return new WaitForSeconds(0.2f);
                poison = local.refs.afflictions.GetCurrentStatus(Status.Poison);
                Protect(true);
                ClearStatuses(Afflictions);
                TidyThorns();
                yield return UntilUp(local);
            }
            yield return Size(1);
            Info("the scout is one of TFA's small ones", $"shrunk {Shrunk():0.00}, reach {(float)reach.Invoke(null, new object[] { local }):0.00}");
            bool small = Shrunk() > 0.9f;
            if (sharedSpikes != null)
            {
                yield return Touch();
                Check("a sea urchin gives one of TFA's small scouts no poison, as TFA means it (17)", small && sharedTouch.Count > 0 && sharedTouch.All(d => d == 0f) && poison < 0.03f,
                    $"touched {sharedTouch.Count} times for {string.Join(", ", sharedTouch.Take(4).Select(d => (d * 100f).ToString("0.#")))}; {poison * 100f:0.#} poison on the bar; the urchin's own number now {sharedSpikes.damage:0.000}");
            }
            else
            {
                Info("no sea urchin about", "the touch is not tried");
            }
            yield return WarpOnto(floor + Vector3.up * 1.1f);

            // The Rescue Claw's reach and the Glider's stamina, scaled by both.
            yield return SpawnIntoHand(claw);
            yield return new WaitForSeconds(0.6f);
            float share = (float)reach.Invoke(null, new object[] { local });
            Vector2 smallReach = sharedReach;
            RescueHook hook = held != null ? held.GetComponent<RescueHook>() : null;
            Check("a small scout's Rescue Claw reaches TFA's share of the ascent's 20 and 30 m (15)", hook != null && small && share < 0.9f
                    && Mathf.Abs(smallReach.x - A14_WorseItems.RescueClawReach * share) < 0.1f && Mathf.Abs(smallReach.y - A14_WorseItems.RescueClawReachDown * share) < 0.1f,
                $"{smallReach.x:0.0} m level, {smallReach.y:0.0} m down, at {share:0.00} of a scout's reach; the claw's own numbers {(hook != null ? $"{hook.range:0} and {hook.rangeDownward:0}" : "-")}");
            // The claw at full size (TFA puts the one in the hand there anew).
            yield return Size(0);
            yield return new WaitForSeconds(0.6f);
            Check("...and 20 and 30 m again once they have grown", Mathf.Abs(sharedReach.x - A14_WorseItems.RescueClawReach) < 0.1f
                    && Mathf.Abs(sharedReach.y - A14_WorseItems.RescueClawReachDown) < 0.1f, $"{sharedReach.x:0.0} m level, {sharedReach.y:0.0} m down");
            yield return PutAway(claw);
            if (sharedSpikes != null)
            {
                yield return Touch();
                Check("...and the same sea urchin 40 poison (17)", sharedTouch.Count > 0 && Mathf.Abs(poison - 0.4f) < 0.03f,
                    $"touched {sharedTouch.Count} times for {string.Join(", ", sharedTouch.Take(4).Select(d => (d * 100f).ToString("0.#")))}; {poison * 100f:0.#} poison on the bar");
                yield return WarpOnto(floor + Vector3.up * 1.1f);
            }
            yield return Size(1);
            yield return SpawnIntoHand(glider);
            yield return new WaitForSeconds(0.6f);
            Glider wing = held != null ? held.GetComponent<Glider>() : null;
            float games = glider.GetComponent<Glider>().stamUse, smallGlider = sharedGlider, left = wing != null ? wing.stamUse : -1f, expected = games * 1.5f * Mathf.Lerp(1f, 0.2f, Shrunk());
            Check("a Glider in a small scout's hands takes TFA's share of the ascent's stamina, and keeps its own number (15)",
                wing != null && Mathf.Abs(smallGlider - expected) < expected * 0.03f && Mathf.Abs(left - games) < 0.0001f,
                $"{smallGlider:0.0000} (expected {expected:0.0000}); the Glider's own number {left:0.0000}, the game's {games:0.0000}");
            yield return PutAway(glider);

            // A heavy fungus thrown by a small scout.
            CharacterItems hands = local.refs.items;
            Vector2 force = new Vector2(hands.minThrowForce, hands.maxThrowForce);
            yield return SpawnIntoHand(fungus);
            if (held != null && hands.currentSelectedSlot.IsSome)
            {
                byte slot = hands.currentSelectedSlot.Value;
                hands.photonView.RPC("DropItemRpc", RpcTarget.All, 1f, slot, held.transform.position, Vector3.zero, held.transform.rotation, local.player.GetItemSlot(slot).data, false);
                yield return new WaitForSeconds(0.5f);
                Check("a small scout's throw of a heavy fungus leaves their throwing strength as it was (15)",
                    Mathf.Abs(hands.minThrowForce - force.x) < 0.001f && Mathf.Abs(hands.maxThrowForce - force.y) < 0.001f,
                    $"{hands.minThrowForce:0.0}-{hands.maxThrowForce:0.0}, {force.x:0.0}-{force.y:0.0} before");
            }
            yield return Size(0);

            // A balloon in the reversed gravity pulls the other way (its strength from ascent 15; the game's is 10).
            const float Lift = 5f;
            yield return sky.On("antigrav", false);
            for (float until = Time.time + 40f; Time.time < until && sharedPull() < 0.5f;)
            {
                yield return null;
            }
            local.refs.balloons.TieNewBalloon(0);
            yield return new WaitForSeconds(1.5f);
            List<(float seen, float pull)> turned = sharedBalloon.Where(b => b.pull > 0.5f).ToList();
            Screenshot("balloon-in-reversed-gravity");
            float lastTurned = turned.Count > 0 ? turned.Last().seen : 0f;
            yield return sky.Off();
            for (float until = Time.time + 20f; Time.time < until && (sharedPull() > 0.001f || !local.data.isGrounded);)
            {
                yield return null;
            }
            local.refs.balloons.TieNewBalloon(1);
            sharedBalloon.Clear();
            yield return new WaitForSeconds(1f);
            List<(float seen, float pull)> righted = sharedBalloon.ToList();
            Check("a balloon tied on in TFA's reversed gravity pulls down, and up again after it, by the ascent's strength (15)",
                turned.Count > 10 && Mathf.Approximately(lastTurned, -Lift) && righted.Count > 10 && righted.All(b => Mathf.Approximately(b.seen, Lift)),
                $"in it {lastTurned:0.0} ({turned.Count} steps), after it {(righted.Count > 0 ? righted.Last().seen : 0f):0.0} ({righted.Count} steps)");
            foreach (TiedBalloon balloon in local.refs.balloons.tiedBalloons.ToList())
            {
                balloon.Pop();
            }
            yield return UntilUp(local);
            yield return WarpOnto(floor + Vector3.up * 1.1f);

            yield return BallWithParachute(sky);
        }
        finally
        {
            forcingInput = false;
            sharedSand = sharedPull = null;
            sharedSpikes = null;
            AutoParachute.ShowOwnBackModel = false;
            spies.UnpatchSelf();
            climbing.StopAnyClimbing();
            Destroy(wall);
            resize.Invoke(null, new object[] { Enum.ToObject(resize.GetParameters()[0].ParameterType, 0), 0f });
        }
    }

    /// <summary>
    /// Every method both mods patch, as Harmony holds them in this game (so with those patched while it runs), into a file:
    /// who, in which order, what may keep the game's own method from running, and what each patch asks for.
    /// </summary>
    private void SharedPatches()
    {
        bool Theirs(Patch p) => p.owner.StartsWith("com.CptPICHU", StringComparison.Ordinal) || p.owner.StartsWith("tfa.", StringComparison.Ordinal);
        bool Ours(Patch p) => p.owner == UltimateAscent.Plugin.Guid;
        StringBuilder text = new StringBuilder();
        int shared = 0, ours = 0, theirs = 0;
        foreach (MethodBase method in Harmony.GetAllPatchedMethods().OrderBy(m => $"{m.DeclaringType?.Name}.{m.Name}", StringComparer.Ordinal))
        {
            HarmonyLib.Patches made = Harmony.GetPatchInfo(method);
            if (made == null)
            {
                continue;
            }
            List<(string kind, Patch patch)> all = made.Prefixes.Select(p => ("prefix", p)).Concat(made.Postfixes.Select(p => ("postfix", p)))
                .Concat(made.Transpilers.Select(p => ("transpiler", p))).Concat(made.Finalizers.Select(p => ("finalizer", p))).ToList();
            bool our = all.Any(p => Ours(p.patch)), their = all.Any(p => Theirs(p.patch));
            ours += our ? 1 : 0;
            theirs += their ? 1 : 0;
            if (!our || !their)
            {
                continue;
            }
            shared++;
            text.AppendLine($"{method.DeclaringType?.Name}.{method.Name}({string.Join(", ", method.GetParameters().Select(p => p.ParameterType.Name))})");
            foreach ((string kind, Patch patch) in all.OrderBy(p => p.kind, StringComparer.Ordinal).ThenByDescending(p => p.patch.priority).ThenBy(p => p.patch.index))
            {
                MethodInfo with = patch.PatchMethod;
                text.AppendLine($"    {(Ours(patch) ? "OURS " : Theirs(patch) ? "tfa  " : "other")} {kind}{(kind == "prefix" && with.ReturnType == typeof(bool) ? "?" : "")} {patch.priority} {with.DeclaringType?.FullName}.{with.Name}"
                    + $"({string.Join(", ", with.GetParameters().Select(p => (p.ParameterType.IsByRef ? "ref " : "") + p.Name))})");
            }
        }
        File.WriteAllText(Path.Combine(Paths.BepInExRootPath, "UltimateAscent.SmokeTest.shared-patches.txt"), text.ToString());
        Info("the methods both mods patch", $"{shared} (this mod patches {ours}, TFA {theirs}), listed in UltimateAscent.SmokeTest.shared-patches.txt");
    }

    private static bool IsUrchin(CollisionModifier modifier)
    {
        if (modifier.statusType != Status.Poison)
        {
            return false;
        }
        for (Transform up = modifier.transform.parent; up != null; up = up.parent)
        {
            if (up.name == "Urch" || up.name.StartsWith("Urch (", StringComparison.Ordinal))
            {
                return true;
            }
        }
        return false;
    }

    /// <summary>The Auto-Parachute's pack on the back of a scout rolled up into TFA's Cactus Ball: hidden, as TFA hides the game's packs.</summary>
    private IEnumerator BallWithParachute(TfaSky sky)
    {
        Character local = Local;
        FieldInfo on = AccessTools.Field(TfaType("FinalAscentBallBody"), "_on");
        Backpack parachute = SpawnInFront(AutoParachute.Template, 1.4f)?.GetComponent<Backpack>();
        yield return new WaitForSeconds(0.6f);
        if (parachute != null)
        {
            local.refs.items.lastEquippedSlotTime = 0f;
            parachute.Wear(local);
        }
        for (float until = Time.time + 4f; Time.time < until && !AutoParachute.Wears(local);)
        {
            yield return null;
        }
        if (on == null || !AutoParachute.Wears(local))
        {
            Info("the Cactus Ball with an Auto-Parachute is skipped", $"ball {on != null}, parachute on {AutoParachute.Wears(local)}");
            yield break;
        }
        AutoParachute.ShowOwnBackModel = true;
        bool Shown() => local.GetComponentsInChildren<BackpackOnBackVisuals>(true).Any(v => v.backpackType == AutoParachute.Type && v.view != null && v.view.activeInHierarchy);
        yield return new WaitForSeconds(0.5f);
        bool worn = Shown();
        yield return sky.On("cactusrain", false);
        yield return new WaitForSeconds(3f);
        yield return sky.Off();
        Component Ball() => local.GetComponent(TfaType("FinalAscentBallBody"));
        bool Rolls() => Ball() != null && (bool)on.GetValue(Ball());
        for (float until = Time.time + 15f; Time.time < until && !Rolls();)
        {
            yield return null;
        }
        yield return new WaitForSeconds(1f);
        bool rolls = Rolls(), shown = Shown();
        Check("the Auto-Parachute's pack shows on a scout's back, but not on one rolled up into TFA's Cactus Ball (TFA hides the game's packs there)", worn && rolls && !shown,
            $"on the back {worn}; a ball {rolls}, the pack shown then {shown}");
        AutoParachute.ShowOwnBackModel = false;
    }
}
