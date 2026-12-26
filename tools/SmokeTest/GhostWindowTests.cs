using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using BepInEx.Configuration;
using HarmonyLib;
using Photon.Pun;
using UltimateAscent.Core;
using UltimateAscent.Features;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;

namespace UltimateAscent.SmokeTest;

/// <summary>
/// How long the Gloom ghost can be stopped by getting away from it (ghostwindow, 17): for 0.9 s after it arms, in the game
/// for 1.5 s; and how far its burst reaches (ghostreach): 9 m, below ascent 17 only 8 m (the game: 10 m). The game's own ghost comes for
/// the scout and arms by itself each time.
/// </summary>
internal sealed partial class Runner
{
    /// <summary>The ghosts' bursts as they go off: how far they reach, and how far the scout stands from them.</summary>
    [HarmonyPatch(typeof(AOE), nameof(AOE.Explode))]
    internal static class GhostBursts
    {
        internal static readonly List<(float reach, float apart)> Seen = new List<(float, float)>();

        [HarmonyPriority(Priority.Last)]
        private static void Prefix(AOE __instance)
        {
            if (__instance.name.StartsWith("VFX_ExplosionGhost", StringComparison.Ordinal) && Character.localCharacter != null)
            {
                Seen.Add((__instance.range, Vector3.Distance(Character.localCharacter.Center, __instance.transform.position)));
            }
        }
    }

    /// <summary>The ghost's burst, as it lies in the scene.</summary>
    private const string GhostBurst = "VFX_ExplosionGhost(Clone)";

    /// <summary>How one ghost's countdown went. Times are the ghost's own count since it armed; -1: it never came to that.</summary>
    private sealed class GhostCount
    {
        public float ArmedFrom;
        public float GhostSpeed;
        public float Window;
        public float Full;
        public float Reach;
        public float OutAt = -1f;
        public float StoppedAt = -1f;
        public float OffAt = -1f;
        public float ApartAtBurst = -1f;
        public float CountAfter = -1f;
        public bool Sprinted;
        public int Pushes;
        public float Down;

        /// <summary>How far the scout and the ghost have come along the lane, by the time since it armed.</summary>
        public readonly List<(float at, float scout, float ghost)> Way = new List<(float, float, float)>();

        public string Told => $"armed {ArmedFrom:0.00} m away rolling at {GhostSpeed:0.0} m/s; the scout was over {Reach:0.0} m away "
            + (OutAt < 0f ? "never" : $"after {OutAt:0.00} s") + "; "
            + (StoppedAt >= 0f ? $"it stopped at {StoppedAt:0.00} s, its count then {CountAfter:0.00}" : OffAt >= 0f ? $"it went off after {OffAt:0.00} s" : "it neither stopped nor went off")
            + (ApartAtBurst >= 0f ? $", {ApartAtBurst:0.0} m from the scout, who was {(Pushes > 0 ? "hit" : "not hit")}" : "")
            + $" (it can be stopped for {Window:0.00} s of its {Full:0.00} s)";
    }

    private IEnumerator GhostWindowCheck()
    {
        yield return ToTheGloom();
        Peak.GhostBallSpawner spawner = Peak.GhostBallSpawner.Instance;
        if (!Map.InGloom || spawner == null)
        {
            Info("the ghost's countdown is skipped", $"no Gloom on this map (place {Map.CurrentPlace})");
            yield break;
        }
        Character local = Local;
        if (!GhostLane(local.Center, 10f, out Vector3 spot, out Vector3 along, out Vector3 far))
        {
            Fail("flat open ground in the Gloom to run along");
            yield break;
        }
        ConfigEntry<bool> rule = UltimateAscent.Plugin.AscentSwitches[Lvl.Hazards];
        bool was = rule.Value;
        ConfigFile file = UltimateAscent.Plugin.Instance.Config;
        bool saves = file.SaveOnConfigSet;
        file.SaveOnConfigSet = false;
        InputSettings.BackgroundBehavior background = InputSystem.settings.backgroundBehavior;
        InputSystem.settings.backgroundBehavior = InputSettings.BackgroundBehavior.IgnoreFocus;
        Vector2 look = local.data.lookValues;
        Protect(true);
        try
        {
            // Put far away in time, too late (until now 1.07 s was in time), and below 17 with the game's own ghost.
            GhostCount early = new GhostCount(), late = new GhostCount(), game = new GhostCount();
            yield return CountGhost(spawner, spot, along, 12f, 0.74f, far, early);
            Check("getting away from the Gloom ghost before 0.9 s stops it, and its countdown starts over (17)",
                early.OutAt > 0.5f && early.OutAt < 0.9f && early.StoppedAt >= 0f && early.StoppedAt < 0.92f && early.CountAfter == 0f && early.OffAt < 0f, early.Told);
            yield return CountGhost(spawner, spot, along, 12f, 0.92f, far, late);
            Check("getting away after 0.9 s no longer stops it: it goes off 1.5 s after it armed (17)",
                late.OutAt > 0.9f && late.OutAt < 1.07f && late.StoppedAt < 0f && late.OffAt >= 1.5f && late.OffAt < 1.55f && late.Pushes == 0, late.Told);
            rule.Value = false;
            HostOptions.Invalidate();
            yield return CountGhost(spawner, spot, along, 12f, 1.3f, far, game);
            Check("below 17 it is the game's own ghost: getting away after 1.3 s still stops it",
                Mathf.Abs(game.Window - 1.5f) < 0.001f && Mathf.Abs(game.Full - 2.1f) < 0.001f && game.OutAt > 1.07f && game.OutAt < 1.5f && game.StoppedAt >= 0f && game.OffAt < 0f, game.Told);
            rule.Value = true;
            HostOptions.Invalidate();

            // On foot, from standing: at once, then as late as a quick player reacts.
            GhostCount atOnce = new GhostCount(), reacting = new GhostCount();
            yield return CountGhost(spawner, spot, along, 30f, 0f, null, atOnce);
            Info("on foot: the scout sprints away the moment it arms", $"sprinting {atOnce.Sprinted}; {atOnce.Told}");
            string Latest(float window) => $"{LatestStart(atOnce, window):0.00} s after it arms for a window of {window:0.00} s";
            Info("on foot: the latest a standing scout can start sprinting to stop it", $"{Latest(0.9f)}, {Latest(1.0714f)}, {Latest(1.5f)}; the scout's way "
                + string.Join(", ", new[] { 0.25f, 0.5f, 0.75f, 0.9f, 1.25f, 1.5f }.Select(t => $"{WayAt(atOnce, t, w => w.scout):0.0} m in {t:0.00} s")) + $"; the ghost rolled on {WayAt(atOnce, 0.9f, w => w.ghost):0.0} m in 0.9 s");
            yield return CountGhost(spawner, spot, along, 30f, 0.25f, null, reacting);
            Info("on foot: the scout sprints away 0.25 s after it arms and keeps running", $"sprinting {reacting.Sprinted}; {reacting.Told}");
        }
        finally
        {
            InputSystem.QueueStateEvent(Keyboard.current, new KeyboardState());
            InputSystem.settings.backgroundBehavior = background;
            PushRecorder.Of = null;
            rule.Value = was;
            HostOptions.Invalidate();
            file.SaveOnConfigSet = saves;
            local.data.lookValues = look;
            local.refs.afflictions.RemoveAllThorns();
        }
    }

    /// <summary>
    /// The ghost's burst reaches 8 m, and 9 m from ascent 17 (ghostreach): the ghost goes off with the scout standing just
    /// outside that and just inside it, on ascents 17 and 3 and in a custom run. Then the scout starts running from it half a
    /// second after it arms.
    /// </summary>
    private IEnumerator GhostReachCheck()
    {
        yield return ToTheGloom();
        Peak.GhostBallSpawner spawner = Peak.GhostBallSpawner.Instance;
        if (!Map.InGloom || spawner == null)
        {
            Info("the ghost's burst is skipped", $"no Gloom on this map (place {Map.CurrentPlace})");
            yield break;
        }
        Character local = Local;
        if (!GhostLane(local.Center, 10f, out Vector3 spot, out Vector3 along, out _))
        {
            Fail("flat open ground in the Gloom to run along");
            yield break;
        }
        float games = spawner.ghostBallPrefab.explosionPrefab.GetComponentInChildren<AOE>(true).range;
        int climbed = Ascents._currentAscent;
        bool wasCustom = RunSettings._isCustomRun;
        int savedPick = RunSettings.GetValue(CustomRunAscent.Setting, forceGetCustomValue: true);
        InputSettings.BackgroundBehavior background = InputSystem.settings.backgroundBehavior;
        InputSystem.settings.backgroundBehavior = InputSettings.BackgroundBehavior.IgnoreFocus;
        Vector2 look = local.data.lookValues;
        // The ascent of the climb, or a custom run (without one of this mod's ascents picked), in memory only.
        void Climb(int ascent, bool custom)
        {
            RunSettings._isCustomRun = custom || wasCustom;
            if (custom)
            {
                RunSettings.SetValue(CustomRunAscent.Setting, 0);
            }
            Ascents._currentAscent = ascent;
            HostOptions.Invalidate();
        }
        Protect(true);
        try
        {
            foreach ((string where, int ascent, bool custom, float reach, float stand, bool hits) in new[]
            {
                ("on ascent 17", 17, false, 9f, 9.5f, false),
                ("on ascent 17", 17, false, 9f, 8.5f, true),
                ("on ascent 3", 3, false, 8f, 8.5f, false),
                ("on ascent 3", 3, false, 8f, 7.5f, true),
                ("in a custom run", climbed, true, 8f, 8.5f, false),
            })
            {
                Climb(ascent, custom);
                int level = Rules.Level;
                GhostCount seen = new GhostCount();
                GhostBursts.Seen.Clear();
                yield return CountGhost(spawner, spot, along, 12f, 0f, null, seen, stand);
                Climb(climbed, false);
                RunSettings.SetValue(CustomRunAscent.Setting, savedPick);
                (float reach, float apart) burst = GhostBursts.Seen.Count == 1 ? GhostBursts.Seen[0] : (-1f, -1f);
                Check($"{where} the ghost's burst reaches {reach:0} m: a scout {(hits ? "just inside that is hit" : reach < 10f ? "just outside that is not hit, where the game's 10 m would have" : "just outside that is not hit")}",
                    Mathf.Abs(burst.reach - reach) < 0.001f && games == 10f
                        && (hits ? burst.apart > reach - 1.5f && burst.apart < reach && seen.Pushes > 0 && seen.Down > 0f : burst.apart > reach && burst.apart < (reach < 10f ? 9.8f : reach + 1.8f) && seen.Pushes == 0 && seen.Down <= 0f),
                    $"the scout {burst.apart:0.00} m from it, {(seen.Pushes > 0 ? $"thrown, down for {seen.Down:0.#} s" : "not touched")}; reach {burst.reach:0.##} m (the game's {games:0.##}), "
                    + $"the mod's rules at {level}, it went off after {seen.OffAt:0.00} s, {GhostBursts.Seen.Count} burst(s)");
            }
            GhostCount late = new GhostCount();
            GhostBursts.Seen.Clear();
            yield return CountGhost(spawner, spot, along, 30f, 0.5f, null, late);
            // From how the scout got going: the least time that takes them out of the burst, before it goes off.
            float went = late.OffAt + 0.03f;
            float need = 9f - late.ArmedFrom + WayAt(late, went, w => w.ghost);
            float took = 0f;
            while (took < went - 0.5f && WayAt(late, 0.5f + took, w => w.scout) - WayAt(late, 0.5f, w => w.scout) < need)
            {
                took += 0.01f;
            }
            Info("on foot: the scout starts sprinting from the ghost 0.5 s after it arms (17)", $"sprinting {late.Sprinted}; {(late.Pushes > 0 ? "hit" : "not hit")}, "
                + $"{(GhostBursts.Seen.Count > 0 ? GhostBursts.Seen[0].apart : -1f):0.00} m from the burst; out of its 9 m {took:0.00} s after starting, so starting {went - took:0.00} s after it armed would still do; {late.Told}");
        }
        finally
        {
            InputSystem.QueueStateEvent(Keyboard.current, new KeyboardState());
            InputSystem.settings.backgroundBehavior = background;
            PushRecorder.Of = null;
            RunSettings.SetValue(CustomRunAscent.Setting, savedPick);
            RunSettings._isCustomRun = wasCustom;
            Ascents._currentAscent = climbed;
            HostOptions.Invalidate();
            local.data.lookValues = look;
            local.refs.afflictions.RemoveAllThorns();
        }
    }

    /// <summary>The spot on the lane so far from a point, for a scout standing there.</summary>
    private static Vector3 OnLane(Vector3 spot, Vector3 along, Vector3 from, float apart)
    {
        Vector3 best = spot + Vector3.up;
        float off = float.MaxValue;
        float ground = spot.y;
        for (float d = 0f; d <= 10f; d += 0.05f)
        {
            Vector3 at = spot + along * d;
            if (Physics.Raycast(new Vector3(at.x, ground + 1.2f, at.z), Vector3.down, out RaycastHit floor, 2.4f, HelperFunctions.terrainMapMask))
            {
                ground = floor.point.y;
            }
            at.y = ground + 1f;
            float miss = Mathf.Abs(Vector3.Distance(at, from) - apart);
            if (miss < off)
            {
                off = miss;
                best = at;
            }
        }
        return best;
    }

    /// <summary>
    /// The game's ghost, brought in behind the scout, comes for them and arms. So many seconds later the scout is off: put
    /// far away, or on foot along the lane with W and Shift held down until it is over. Or, shortly before it goes off, the
    /// scout is put on the lane so far from where it will.
    /// </summary>
    private IEnumerator CountGhost(Peak.GhostBallSpawner spawner, Vector3 spot, Vector3 along, float from, float goAt, Vector3? far, GhostCount seen, float standOff = 0f)
    {
        Character local = Local;
        if (spawner.currentGhostBall != null)
        {
            PhotonNetwork.Destroy(spawner.currentGhostBall.gameObject);
            yield return null;
        }
        local.photonView.RPC("WarpPlayerRPC", RpcTarget.All, spot + Vector3.up * 1.1f, false);
        local.data.lookValues = HelperFunctions.DirectionToLook(along);
        yield return new WaitForSeconds(1.5f);
        local.data.currentStamina = local.GetMaxStamina();
        // As the game brings it (GhostBallSpawner.SpawnBall), risen already.
        Vector3 at = local.Center - along * from;
        at.y = Mathf.Max(local.Center.y + 0.5f, spawner.chaseHeightTransform.position.y + 0.1f);
        Peak.GhostBall ghost = PhotonNetwork.Instantiate(spawner.ghostBallPrefab.name, at, Quaternion.identity, 0).GetComponent<Peak.GhostBall>();
        ghost.maxHeight = spawner.maxHeightTransform.position.y;
        ghost.chaseHeight = spawner.chaseHeightTransform.position.y;
        spawner.currentGhostBall = ghost;
        seen.Reach = ghost.escapeExplosionRadius * ghost.transform.lossyScale.x;
        Keyboard keyboard = Keyboard.current ?? InputSystem.AddDevice<Keyboard>();
        bool gone = false, armed = false;
        float armedAt = 0f, over = 0f, count = 0f, speed = 0f;
        Vector3 scoutFrom = Vector3.zero, ghostFrom = Vector3.zero;
        PushRecorder.Seen.Clear();
        PushRecorder.Of = local;
        for (float until = Time.time + 35f; Time.time < until && ghost != null; )
        {
            yield return null;
            if (ghost == null)
            {
                break;
            }
            float apart = Vector3.Distance(local.Center, ghost.transform.position);
            if (!armed)
            {
                if (!ghost.readyToExplode)
                {
                    speed = ghost.rig.linearVelocity.magnitude;
                    continue;
                }
                armed = true;
                armedAt = Time.time - ghost.explosionTick;
                scoutFrom = local.Center;
                ghostFrom = ghost.transform.position;
                seen.ArmedFrom = apart;
                seen.GhostSpeed = speed;
                seen.Window = ghost.timeBeforeNoGoingBackImGonnaExplode;
                seen.Full = ghost.timeBeforeExplosion;
            }
            float since = Time.time - armedAt;
            seen.Way.Add((since, Vector3.Dot(local.Center - scoutFrom, along), Vector3.Dot(ghost.transform.position - ghostFrom, along)));
            seen.Sprinted |= local.data.isSprinting;
            if (seen.OutAt < 0f && apart > seen.Reach)
            {
                seen.OutAt = since;
            }
            if (seen.StoppedAt < 0f && seen.OffAt < 0f)
            {
                if (!ghost.readyToExplode)
                {
                    seen.StoppedAt = since;
                    seen.CountAfter = ghost.explosionTick;
                    over = Time.time + (far.HasValue ? 1f : Mathf.Max(0.3f, 1.6f - since));
                }
                else if (ghost.exploding)
                {
                    seen.OffAt = count + Time.deltaTime;
                    over = Time.time + 1f;
                }
                else
                {
                    count = ghost.explosionTick;
                }
            }
            if (seen.OffAt >= 0f && seen.ApartAtBurst < 0f && GameObject.Find(GhostBurst) != null)
            {
                seen.ApartAtBurst = apart;
            }
            if (!gone && since >= (standOff > 0f ? seen.Full - 0.45f : goAt))
            {
                gone = true;
                if (far.HasValue)
                {
                    local.photonView.RPC("WarpPlayerRPC", RpcTarget.All, far.Value + Vector3.up * 1.1f, false);
                }
                else if (standOff > 0f)
                {
                    // It rolls on a little, slowed by its drag alone.
                    Vector3 then = ghost.transform.position + ghost.rig.linearVelocity * (1f - Mathf.Exp(since - seen.Full - 0.03f));
                    local.photonView.RPC("WarpPlayerRPC", RpcTarget.All, OnLane(spot, along, then, standOff), false);
                }
            }
            if (seen.OffAt >= 0f)
            {
                seen.Down = Mathf.Max(seen.Down, local.data.fallSeconds);
            }
            if (gone && !far.HasValue && standOff <= 0f)
            {
                InputSystem.QueueStateEvent(keyboard, new KeyboardState(Key.W, Key.LeftShift));
            }
            if (over > 0f && Time.time >= over)
            {
                break;
            }
        }
        InputSystem.QueueStateEvent(keyboard, new KeyboardState());
        PushRecorder.Of = null;
        seen.Pushes = seen.OffAt >= 0f ? PushRecorder.Seen.Count : 0;
        if (ghost != null)
        {
            PhotonNetwork.Destroy(ghost.gameObject);
        }
        spawner.tick = 0f;
        // Caught by the burst: blindness cured, and up again before the next.
        while (local.refs.afflictions.HasAfflictionType(Peak.Afflictions.Affliction.AfflictionType.Blind, out Peak.Afflictions.Affliction blindness))
        {
            local.refs.afflictions.RemoveAffliction(blindness);
        }
        for (float until = Time.time + 16f; Time.time < until && local.data.fallSeconds > 0f;)
        {
            yield return null;
        }
        yield return new WaitForSeconds(0.5f);
    }

    /// <summary>How far one of them had come so long after the ghost armed.</summary>
    private static float WayAt(GhostCount run, float at, Func<(float at, float scout, float ghost), float> of)
    {
        for (int i = 1; i < run.Way.Count; i++)
        {
            if (run.Way[i].at >= at)
            {
                return Mathf.Lerp(of(run.Way[i - 1]), of(run.Way[i]), Mathf.InverseLerp(run.Way[i - 1].at, run.Way[i].at, at));
            }
        }
        return run.Way.Count > 0 ? of(run.Way[run.Way.Count - 1]) : 0f;
    }

    /// <summary>From a run that started the moment it armed: how much later the scout could have started and still have stopped it (-1: not at all).</summary>
    private static float LatestStart(GhostCount run, float window)
    {
        float need = run.Reach - run.ArmedFrom + WayAt(run, window, w => w.ghost);
        float latest = -1f;
        for (float late = 0f; late <= window && WayAt(run, window - late, w => w.scout) > need; late += 0.01f)
        {
            latest = late;
        }
        return latest;
    }

    /// <summary>
    /// Flat, dry, open ground to run along near a point, out of reach of lit bell towers (they push the ghost back), and
    /// open ground far from it; all of it as asked for, if anything more is.
    /// </summary>
    private static bool GhostLane(Vector3 near, float length, out Vector3 spot, out Vector3 along, out Vector3 far, Func<Vector3, bool> fits = null)
    {
        WaterZone[] waters = FindObjectsByType<WaterZone>(FindObjectsSortMode.None);
        bool Clear(Vector3 at) => (fits == null || fits(at)) && !waters.Any(w => w.zoneBounds.Contains(at + Vector3.up * 0.2f))
            && !Peak.GloomSafeZone.ALL_GLOOM_SAFE_ZONES.Any(z => z != null && z.isLit && Vector3.Distance(z.transform.position, at) < z.statusProtectionRadius * 1.6f + 15f);
        List<Vector3> open = new List<Vector3>();
        spot = along = far = Vector3.zero;
        for (float off = 0f; off <= 110f; off += 6f)
        {
            int around = Mathf.Max(1, Mathf.CeilToInt(off * 2f * Mathf.PI / 8f));
            for (int i = 0; i < around; i++)
            {
                Vector3 at = near + Quaternion.Euler(0f, 360f * i / around, 0f) * Vector3.forward * off;
                if (!Physics.Raycast(at + Vector3.up * 12f, Vector3.down, out RaycastHit hit, 40f, HelperFunctions.terrainMapMask) || hit.normal.y < 0.9f || !(FlatOpen(hit.point) is Vector3 ground) || !Clear(ground))
                {
                    continue;
                }
                open.Add(ground);
                for (int angle = 0; angle < 360 && along == Vector3.zero; angle += 15)
                {
                    Vector3 way = Quaternion.Euler(0f, angle, 0f) * Vector3.forward;
                    Vector3 last = ground;
                    bool flat = true;
                    for (float d = 1f; d <= length && flat; d += 1f)
                    {
                        Vector3 p = new Vector3(ground.x, last.y, ground.z) + way * d;
                        flat = Physics.Raycast(p + Vector3.up * 1.2f, Vector3.down, out RaycastHit floor, 2.4f, HelperFunctions.terrainMapMask) && floor.normal.y >= 0.9f
                            && Mathf.Abs(floor.point.y - last.y) < 0.3f && Clear(floor.point)
                            && !Physics.CheckCapsule(floor.point + Vector3.up * 0.6f, floor.point + Vector3.up * 1.6f, 0.4f, HelperFunctions.terrainMapMask) && !Hazard(floor.point + Vector3.up, 1.5f);
                        last = flat ? floor.point : last;
                    }
                    if (flat)
                    {
                        spot = ground;
                        along = way;
                    }
                }
                if (along != Vector3.zero)
                {
                    foreach (Vector3 other in open)
                    {
                        // Far from where the ghost is then (some 7 m behind the spot).
                        if (Vector3.Distance(other, spot) > 24f && Vector3.Distance(other, spot - along * 7f) > 24f)
                        {
                            far = other;
                            return true;
                        }
                    }
                }
            }
        }
        return false;
    }
}
