using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using Peak;
using Photon.Pun;
using UltimateAscent.Core;
using UltimateAscent.Features;
using UltimateAscent.Features.Fixes;
using UnityEngine;

namespace UltimateAscent.SmokeTest;

/// <summary>
/// A light that has gone out keeps the Gloom's fog clear no longer (the user, 2026-12-28: a burned-out Portable Stove
/// protected nobody any more, but the fog stayed away from it). As the user had it: a bell tower lit in an earlier climb, and
/// a stove the only light. How clear the fog is there is read off the picture (<see cref="ReadCards"/>), the game's way and
/// the mod's.
/// </summary>
internal sealed partial class Runner
{
    private static readonly float[] PatchCards = { 2f, 3f, 4f, 5f, 6f };

    private IEnumerator StoveFogCheck()
    {
        yield return ToTheGloom();
        FogSafeZoneManager manager = FogSafeZoneManager.instance;
        if (!Map.InGloom || manager == null)
        {
            Fail("the Gloom, for the fog round a stove", $"{Map.CurrentPlace}, the game's keeper of the patch {manager != null}");
            yield break;
        }
        Character local = Local;
        int ascent = Ascents._currentAscent;
        float surface = GloomUpperFog.SleepyFogTop;
        List<GameObject> made = new List<GameObject>();
        List<GloomSafeZone> Burning() => GloomSafeZone.ALL_GLOOM_SAFE_ZONES.Where(z => z != null && z.isLit).ToList();
        float Strength() => Shader.GetGlobalFloat("GloomSafeZoneAmount");
        Vector3 Middle() => Shader.GetGlobalVector("SafeZonePosition");
        float Sight() => Shader.GetGlobalFloat("GloomVisibiltyOffset");
        float Smooth(float x) => Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(x));
        // As the game's shaders have it: how much of the fog the patch takes away at a point (0.8 at most) for the eye where it is.
        float Cleared(Vector3 at) => 0.8f * Mathf.Clamp01(Strength()) * (1f - Smooth(Vector3.Distance(at, Middle()) - 7f))
            * (1f - Smooth((Vector3.Distance(MainCamera.instance.transform.position, Middle()) - 10f) / 20f));
        bool Drowsy(Vector3 at) => FindObjectsByType<StatusFieldGloom>(FindObjectsSortMode.None).Any(f => f.isActiveAndEnabled && f.PointInField(at));
        bool quiet = true;
        IEnumerator Quiet()
        {
            while (quiet)
            {
                GloomSpirits.Wait = 600f;
                if (GhostBallSpawner.Instance != null)
                {
                    GhostBallSpawner.Instance.tick = 0f;
                    if (GhostBallSpawner.Instance.currentGhostBall != null)
                    {
                        PhotonNetwork.Destroy(GhostBallSpawner.Instance.currentGhostBall.gameObject);
                    }
                }
                yield return null;
            }
        }
        Harmony watch = WatchStoves("stovefog");
        Action calm = CalmForMeasuring();
        try
        {
            Protect(true);
            GloomUpperFog.ForTests = false;
            StartCoroutine(Quiet());
            foreach (Campfire camp in Campfire.ALL_CAMPFIRES.Where(c => c != null && c.state == Campfire.FireState.Lit && c.view.IsMine))
            {
                camp.beenBurningFor = camp.burnsFor + 1f;
            }
            for (float until = Time.time + 4f; Time.time < until && Burning().Count > 0;)
            {
                yield return null;
            }
            Vector3 start = Vector3.zero, way = Vector3.forward;
            IEnumerable<Vector3> spots = FindObjectsByType<StatusFieldGloom>(FindObjectsSortMode.None).Where(f => f.isActiveAndEnabled).Select(f => f.transform.position)
                .Concat(FindObjectsByType<Item>(FindObjectsSortMode.None).Where(i => i.gameObject.name.StartsWith("Glizzy_CattailVariant")).Select(i => i.transform.position));
            if (!spots.Any(near => GhostLane(near, 9f, out start, out way, out _, at => at.y + 3f < surface)))
            {
                Fail("open ground in the sleepy fog");
                yield break;
            }

            // An earlier climb: a bell tower is lit. In the next one it is out again, but how strong the patch is stays with the game's shaders.
            GhostFire[] towers = FindObjectsByType<GhostFire>(FindObjectsSortMode.None);
            GhostFire tower = towers.OrderByDescending(t => Vector3.Distance(t.transform.position, start)).First();
            float before = Strength();
            tower.LightFire();
            yield return new WaitForSeconds(1.6f);
            float lit = Strength();
            bool there = Vector3.Distance(Middle(), tower.transform.position) < 0.1f;
            tower.isLit = false;
            yield return new WaitForSeconds(1.4f);
            Check("the patch in the Gloom's fog is as strong as the first bell tower lit made it, for good",
                lit >= 1f && there && Strength() == lit && Burning().Count == 0,
                $"{before:0.00} before any; one of {towers.Length} lit: {lit:0.00}, round it {there}; out again, as in the next climb: {Strength():0.00}, {Burning().Count} lights burning, the patch at {Middle():0}");

            // The scout 5 m from the stove, looking at it.
            Vector3 stand = start + way, fireAt = GroundUnder(start + way * 6f);
            IEnumerator Back()
            {
                yield return WarpOnto(GroundUnder(stand) + Vector3.up * 1.1f);
                for (int i = 0; i < 20; i++)
                {
                    LookAtPoint(local, fireAt + Vector3.up * 0.6f);
                    yield return null;
                }
            }
            Dictionary<string, Dictionary<float, float>> looks = new Dictionary<string, Dictionary<float, float>>();
            IEnumerator Look(string state, bool first = false)
            {
                yield return Back();
                yield return new WaitForSeconds(2.5f);
                Screenshot("stovefog-" + state);
                yield return new WaitForSeconds(0.3f);
                yield return ReadCards(first, null, PatchCards);
                looks[state] = new Dictionary<float, float>(cardsSeen);
                Info($"the fog by the stove: {state}", $"the patch takes {Cleared(fireAt) * 100f:0}% of it away (strength {Strength():0.00}, {Vector3.Distance(Middle(), fireAt):0.0} m from the stove's place), sight {Sight():0.00}, "
                    + $"drowsy beside it {Drowsy(fireAt + Vector3.up)}, {Burning().Count} lights burning; left of the cards' difference, in % {(first ? "of black to white" : "of what it is without a stove")}: {CardsText()}");
            }
            float Seen(string state) => looks[state].Where(c => c.Key >= 4f).Select(c => c.Value).DefaultIfEmpty(float.NaN).Average();
            Item stove = ItemByName("PortableStovetopItem");
            yield return Look("none", true);

            // The game's way, and the mod's up to 1.7.2.
            GloomLights.Off = true;
            yield return SetUpStove(stove, start + way * 4f, way, ascent);
            if (setUp == null)
            {
                yield break;
            }
            Campfire fire = setUp;
            made.Add(fire.gameObject);
            fireAt = fire.transform.position;
            // (It lasts as long as the looking takes.)
            fire.beenBurningFor = -60f;
            yield return Look("burning");
            bool safe = fire.safeZone.isLit && !Drowsy(fireAt + Vector3.up);
            float burning = Cleared(fireAt);
            yield return BurnOut(fire);
            yield return Look("out-before");
            float stuck = Cleared(fireAt);
            bool unsafeNow = !fire.safeZone.isLit && Drowsy(fireAt + Vector3.up);
            Check("the user's bug, the game's way: the stove is out and protects nobody, but the fog stays away from it",
                safe && unsafeNow && burning > 0.79f && stuck > 0.79f && Seen("burning") > 1.5f && Seen("out-before") > 1.5f,
                $"burning: {burning * 100f:0}% of the fog gone, one sees {Seen("burning"):0.0} times as well at 4-6 m; out: {stuck * 100f:0}% gone, {Seen("out-before"):0.0} times; it protects {safe}, then {!unsafeNow}");

            // Every frame from now on: how strong the patch is where the light was.
            List<(float at, float strength, float cleared)> frames = new List<(float, float, float)>();
            IEnumerator Watch(float seconds, Func<Vector3> place)
            {
                frames.Clear();
                float began = Time.time;
                while (Time.time - began < seconds)
                {
                    yield return new WaitForEndOfFrame();
                    frames.Add((Time.time - began, Strength(), Cleared(place())));
                }
            }
            // Even, down to nothing within the second, and the strength itself is back for the next light.
            bool Closes(out string how)
            {
                float from = frames.First().cleared, step = 0f;
                bool down = true;
                for (int i = 1; i < frames.Count; i++)
                {
                    step = Mathf.Max(step, frames[i - 1].cleared - frames[i].cleared);
                    down &= frames[i].cleared <= frames[i - 1].cleared + 0.001f;
                }
                float shut = frames.FirstOrDefault(f => f.cleared < 0.001f).at;
                how = $"{from * 100f:0}% of the fog gone at first, {frames.Last().cleared * 100f:0}% at last; shut after {shut:0.00} s, never opening again {down}, at most {step * 100f:0.0} points a frame; strength {frames.Last().strength:0.00} afterwards";
                return down && frames.Last().cleared < 0.001f && shut > 0f && shut < 1.3f && step < 0.25f && Mathf.Abs(frames.Last().strength - lit) < 0.001f;
            }
            GloomLights.Off = false;
            yield return Watch(2f, () => fireAt);
            bool closed = Closes(out string closing);
            Check("with the mod's rule the patch closes, evenly and within a second", closed, closing);
            yield return Look("out-after");
            Check("and the fog by the burned-out stove is as thick as without one", Cleared(fireAt) < 0.001f && Mathf.Abs(Seen("out-after") - 1f) < 0.15f,
                $"{Cleared(fireAt) * 100f:0}% of it gone, one sees {Seen("out-after"):0.00} times as well as without a stove");
            PhotonNetwork.Destroy(fire.gameObject);
            yield return new WaitForSeconds(0.3f);

            // As a player has it from now on: the next stove opens it again, and as it burns out the patch goes with it.
            yield return SetUpStove(stove, start + way * 4f, way, ascent);
            if (setUp == null)
            {
                yield break;
            }
            fire = setUp;
            made.Add(fire.gameObject);
            fireAt = fire.transform.position;
            fire.beenBurningFor = -60f;
            yield return Look("burning-again");
            float again = Cleared(fireAt);
            fire.beenBurningFor = fire.burnsFor - 1f;
            for (float until = Time.time + 5f; Time.time < until && fire.state != Campfire.FireState.Spent;)
            {
                yield return null;
            }
            yield return Watch(2f, () => fireAt);
            closed = Closes(out closing);
            yield return Look("out-again");
            Check("the next stove clears the fog as ever, and no longer once it has burned out", again > 0.79f && Seen("burning-again") > 1.5f && closed && Mathf.Abs(Seen("out-again") - 1f) < 0.15f,
                $"burning: {again * 100f:0}% gone, {Seen("burning-again"):0.0} times as well; out: {closing}; {Seen("out-again"):0.00} times");

            // The lamps, which the game counts as candles, have no patch of their own and do not keep a stove's either.
            GloomSafeZone zone = fire.safeZone;
            foreach (string name in new[] { "Lantern", "Lantern_Faerie", "Candle" })
            {
                Item lamp = ItemByName(name);
                yield return SpawnIntoHand(lamp);
                if (held == null)
                {
                    Fail($"a {name} in the hand");
                    continue;
                }
                Burn(held, true);
                yield return new WaitForSeconds(0.5f);
                float alone = Cleared(local.Center);
                zone.isLit = true;
                yield return new WaitForSeconds(0.3f);
                float with = Cleared(fireAt);
                zone.isLit = false;
                yield return Watch(1.4f, () => fireAt);
                closed = Closes(out closing);
                Check($"a burning {name} in the hand has no patch, and a stove's closes all the same", alone == 0f && with > 0.79f && closed && held.GetComponent<GloomSafeZone>().isLit,
                    $"the {name} alone {alone * 100f:0}% (counted as a candle {held.GetComponent<GloomSafeZone>().isCandle}); a stove too {with * 100f:0}%; the stove out: {closing}");
                Burn(held, false);
                yield return PutAway(lamp);
            }

            // Another light lit while it closes, and one that burns already as the stove goes out.
            zone.isLit = true;
            yield return new WaitForSeconds(0.3f);
            zone.isLit = false;
            yield return Watch(0.45f, () => fireAt);
            float half = frames.Last().cleared, weak = frames.Last().strength;
            tower.isLit = true;
            yield return null;
            yield return null;
            yield return new WaitForEndOfFrame();
            Check("another light lit while it closes has it at once, at its full strength", half < 0.7f && half > 0.05f && Mathf.Abs(Strength() - lit) < 0.001f && Vector3.Distance(Middle(), tower.transform.position) < 0.1f,
                $"0.45 s after the stove went out {half * 100f:0}% (strength {weak:0.00}); two frames after the tower was lit: strength {Strength():0.00}, {Vector3.Distance(Middle(), tower.transform.position):0.0} m from it");
            zone.isLit = true;
            yield return new WaitForSeconds(0.3f);
            bool mine = Vector3.Distance(Middle(), fireAt) < 0.1f;
            zone.isLit = false;
            yield return Watch(1.4f, () => fireAt);
            float least = frames.Min(f => f.strength), gone = frames.FirstOrDefault(f => f.cleared < 0.001f).at;
            Check("with another light burning somewhere the patch is that one's at once, as in the game", mine && Vector3.Distance(Middle(), tower.transform.position) < 0.1f && least > lit - 0.02f && gone < 0.1f,
                $"round the stove first {mine}; away from it {gone:0.00} s after it went out, {Vector3.Distance(Middle(), tower.transform.position):0.0} m from the tower; its strength never under {least:0.00}");
            tower.isLit = false;
            yield return new WaitForSeconds(1.3f);

            // The Gloom's part of the map goes to sleep with the last campfire, and the patch's keeper with it; the sleepy fog does not. The mod goes on.
            PhotonNetwork.Destroy(fire.gameObject);
            yield return SetUpStove(stove, start + way * 4f, way, ascent);
            if (setUp == null)
            {
                yield break;
            }
            fire = setUp;
            made.Add(fire.gameObject);
            fireAt = fire.transform.position;
            fire.beenBurningFor = -60f;
            yield return new WaitForSeconds(1f);
            float sightThere = Sight();
            MapHandler.JumpToSegment(Segment.TheKiln);
            for (float until = Time.time + 12f; Time.time < until && Map.InGloom;)
            {
                yield return null;
            }
            yield return new WaitForSeconds(2f);
            bool asleep = !manager.isActiveAndEnabled;
            Campfire last = Campfire.ALL_CAMPFIRES.Where(c => c != null && c != fire && c.state == Campfire.FireState.Lit).OrderBy(c => Vector3.Distance(c.transform.position, local.Center)).FirstOrDefault();
            if (last == null)
            {
                Fail("the last campfire burns after the jump past it");
                yield break;
            }
            bool nearest = Vector3.Distance(Middle(), last.safeZone.transform.position) < 0.1f;
            float byTheFire = Sight();
            yield return WarpOnto(new Vector3(7f, 806.4f, 2030f));
            yield return new WaitForSeconds(2f);
            float off = Vector3.Distance(local.Center, last.transform.position), farther = Sight();
            // (A campfire burns out only once nobody is near it.)
            yield return BurnOut(last);
            yield return new WaitForSeconds(0.3f);
            bool left = last.state == Campfire.FireState.Spent && Vector3.Distance(Middle(), fireAt) < 0.1f;
            float strongBefore = Strength();
            bool fog = Drowsy(fireAt + Vector3.up * 1f + way * 8f);
            yield return BurnOut(fire);
            yield return new WaitForSeconds(1.4f);
            Check("in the Citadel, its keeper asleep, the patch still goes to the nearest light that burns, and closes when the last one is out",
                asleep && nearest && left && strongBefore >= 1f && Vector3.Distance(Middle(), fireAt) > 1000f && Strength() == lit,
                $"in the {Map.CurrentPlace}: its keeper asleep {asleep}; round the last campfire {nearest}; that one out: round the stove in the Gloom {left}, the sleepy fog still there {fog}; the stove out: the patch {Vector3.Distance(Middle(), fireAt):0} m away, strength {Strength():0.00}");
            Check("and so does the sight", sightThere > 4.3f && byTheFire > 4.3f && farther < 0.05f && Sight() < 0.05f,
                $"beside the stove {sightThere:0.00}; by the last campfire {byTheFire:0.00}, {off:0} m from it {farther:0.00}; {Burning().Count} lights burning at last, {Sight():0.00}");
            Info("the lights the patch goes by", string.Join(", ", Resources.FindObjectsOfTypeAll<GloomSafeZone>().GroupBy(z => $"{z.name}: {(z.isCandle ? "a candle" : "yes")}").Select(g => $"{g.Key} ({g.Count()})")));
        }
        finally
        {
            quiet = false;
            GloomLights.Off = false;
            GloomUpperFog.ForTests = null;
            GloomSpirits.Wait = 60f;
            useButton = useButtonBefore = false;
            watch.UnpatchSelf();
            calm();
            Protect(true);
            foreach (GameObject thing in made.Where(t => t != null && t.GetComponent<PhotonView>() != null))
            {
                PhotonNetwork.Destroy(thing);
            }
        }
    }
}
