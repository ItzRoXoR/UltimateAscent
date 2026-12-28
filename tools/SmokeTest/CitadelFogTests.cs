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
using Zorro.Core;

namespace UltimateAscent.SmokeTest;

/// <summary>
/// The Citadel's rising gloom is the Gloom's fog, and how far one sees in it goes by the lights that burn there too (the user,
/// 2026-12-28; the game stops looking after that once the last campfire is lit). As a player gets there: a bell tower lit in the
/// Gloom, the last campfire lit, on to the ring round the tower, the gloom coming by itself. How far one sees is read off the
/// picture (<see cref="ReadCards"/>), the game's way and the mod's.
/// </summary>
internal sealed partial class Runner
{
    private static readonly float[] GloomCards = { 3f, 4f, 5f, 6f, 8f, 10f, 12f, 15f, 20f };

    /// <summary>What the game's shaders leave of a thing this far off in that fog (as they have it, 2026-12-28).</summary>
    private static float LeftByTheGloom(float metres, float sight)
    {
        float x = Mathf.Clamp01(0.8f * (Mathf.Pow(metres, 0.2f) - 0.1f * sight - 0.75f));
        return 1f - x * x * (3f - 2f * x);
    }

    private IEnumerator CitadelFogCheck()
    {
        yield return ToTheGloom();
        FogSafeZoneManager keeper = FogSafeZoneManager.instance;
        Campfire last = Map.InGloom ? MapHandler.CurrentCampfire : null;
        if (keeper == null || last == null)
        {
            Fail("the Gloom and the last campfire, for the fog in the Citadel", $"{Map.CurrentPlace}, the game's keeper {keeper != null}, a campfire {last != null}");
            yield break;
        }
        Character local = Local;
        int ascent = Ascents._currentAscent;
        BepInEx.Configuration.ConfigEntry<bool> weather = UltimateAscent.Plugin.AscentSwitches[Lvl.ExtremeWeather];
        bool savedWeather = weather.Value;
        List<GameObject> made = new List<GameObject>();
        float Sight() => Shader.GetGlobalFloat("GloomVisibiltyOffset");
        float Amount() => Shader.GetGlobalFloat("HeightFogAmount");
        float Strength() => Shader.GetGlobalFloat("GloomSafeZoneAmount");
        Vector3 Middle() => Shader.GetGlobalVector("SafeZonePosition");
        float ByTheLights() => GloomSafeZone.GetZoneVisibility();
        LavaRising gloom = null;
        float heldAt = 0f;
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
        IEnumerator Until(float seconds, Func<bool> done)
        {
            for (float until = Time.time + seconds; Time.time < until && !done();)
            {
                yield return null;
            }
        }
        // The gloom stopped, its surface at a height.
        void Hold(float height)
        {
            gloom.enabled = false;
            Vector3 at = gloom.lava.transform.position;
            at.y = height;
            gloom.lava.position = at;
            gloom.lava.transform.position = at;
            Physics.SyncTransforms();
        }
        Harmony watch = WatchStoves("citadelfog");
        Action calm = null;
        try
        {
            Protect(true);
            // (No rain of arrows and no upper fog meanwhile.)
            weather.Value = false;
            HostOptions.Invalidate();
            GloomUpperFog.ForTests = false;
            StartCoroutine(Quiet());
            GloomLights.Off = true;

            // On the way through the Gloom: a bell tower lit, then the last campfire.
            GhostFire tower = FindObjectsByType<GhostFire>(FindObjectsSortMode.None).FirstOrDefault();
            tower?.LightFire();
            yield return WarpOnto(last.transform.position + Vector3.back * 1.6f + Vector3.up * 1.2f);
            yield return new WaitForSeconds(1.5f);
            float dark = Sight();
            Step("light the last campfire", () => last.Interact_CastFinished(local));
            yield return new WaitForSeconds(2f);
            float beside = Sight();
            float lit = Time.time;
            yield return Until(45f, () => Map.InCitadel && !keeper.isActiveAndEnabled);
            float slept = Time.time - lit + 2f;
            calm = CalmForMeasuring();
            gloom = LavaRising.ALL_LAVA.FirstOrDefault(r => r != null && r.risingFieldType == LavaRising.RisingFieldType.Gloom && r.lava != null);
            if (!Map.InCitadel || gloom == null || !ArrowRain.Tower(out Vector3 axis, out _))
            {
                Fail("the climb goes on to the Citadel", $"{Map.CurrentPlace}, {slept:0} s after the campfire was lit; its gloom {gloom != null}");
                yield break;
            }
            Check("lighting the last campfire puts the game's keeper of the sight to sleep, a scout beside it sees as by a light", !keeper.isActiveAndEnabled && dark < 0.1f && beside > 4.3f && Mathf.Abs(Sight() - 4.5f) < 0.1f,
                $"sight {dark:0.00} before it burned, {beside:0.00} 2 s later; asleep {slept:0.0} s after it was lit, sight {Sight():0.00}; a tower lit: strength {Strength():0.00}");

            // The ring round the tower, away from every light, not where a trap shoots.
            ArrowShooter[] traps = FindObjectsByType<ArrowShooter>(FindObjectsSortMode.None);
            bool Shot(Vector3 at) => traps.Any(t => t != null && Vector3.Dot(at + Vector3.up - t.pos, t.forward) is float ahead && ahead > 0f && ahead < 80f && Vector3.Distance(at + Vector3.up, t.pos + t.forward * ahead) < 2.5f);
            if (!GhostLane(new Vector3(axis.x, 807f, axis.z - 30f), 9f, out Vector3 start, out Vector3 way, out _, at => !Shot(at) && at.y > 800f))
            {
                Fail("open ground round the Citadel's tower");
                yield break;
            }
            Vector3 stand = start;
            yield return WarpOnto(stand + Vector3.up * 1.1f);
            // The way with the freest view.
            Vector3 eye = MainCamera.instance.transform.position;
            float Free(float yaw) => Enumerable.Range(0, 12).Sum(i =>
            {
                Vector3 ray = Quaternion.Euler(i / 6 == 0 ? -13f : -4f, yaw + (i % 6 - 2.5f) * 9f, 0f) * Vector3.forward;
                return Physics.Raycast(eye, ray, out RaycastHit hit, 21f, HelperFunctions.terrainMapMask) ? hit.distance : 21f;
            });
            float view = Enumerable.Range(0, 24).Select(i => i * 15f).OrderByDescending(Free).First();
            IEnumerator Stand(float turned = 0f)
            {
                yield return WarpOnto(GroundUnder(stand + Vector3.up) + Vector3.up * 1.1f);
                for (int i = 0; i < 20; i++)
                {
                    local.data.lookValues = new Vector2(view + turned, 0f);
                    yield return null;
                }
            }
            Dictionary<string, Dictionary<float, float>> looks = new Dictionary<string, Dictionary<float, float>>();
            Dictionary<string, float> sights = new Dictionary<string, float>();
            IEnumerator Look(string state, bool clear = false, bool pictures = true)
            {
                yield return Stand();
                yield return new WaitForSeconds(1.5f);
                yield return ReadCards(clear, null, GloomCards);
                looks[state] = new Dictionary<float, float>(cardsSeen);
                sights[state] = Sight();
                Info($"in the Citadel, {state}", $"sight {Sight():0.00} (as the lights are: {ByTheLights():0.00}), the gloom's amount {Amount():0.00}, its surface {Shader.GetGlobalFloat("HeightFogHeight") - eye.y:+0.0;-0.0} m from the eye; "
                    + $"left of the cards' difference, in % {(clear ? "of black to white" : "of what it is without the gloom")}: {CardsText()}"
                    + (clear ? "" : $"; by the shader's own formula {string.Join(", ", GloomCards.Select(m => $"{m:0} m {LeftByTheGloom(m, Sight()) * 100f:0}"))}"));
                for (int i = 0; i < 4 && pictures; i++)
                {
                    float turned = i * 90f;
                    for (int j = 0; j < 12; j++)
                    {
                        local.data.lookValues = new Vector2(view + turned, 0f);
                        yield return null;
                    }
                    yield return new WaitForSeconds(0.25f);
                    Screenshot($"citadelfog-{state.Replace(' ', '-')}-{i}");
                    yield return new WaitForSeconds(0.35f);
                }
            }
            // How far off the formula what was read is, on the average.
            float Off(string state, float sight) => looks[state].Where(c => !float.IsNaN(c.Value)).Select(c => Mathf.Abs(c.Value - LeftByTheGloom(c.Key, sight))).DefaultIfEmpty(1f).Average();
            float Left(string state, float metres) => looks[state].TryGetValue(metres, out float left) ? left : float.NaN;
            float away = Vector3.Distance(stand, last.transform.position);
            // (The place's name and the gloom's words stand across the screen for a while, and darken it.)
            IEnumerator WordsGone()
            {
                yield return Until(25f, () => !GUIManager.instance.heroCanvasObject.gameObject.activeSelf && !GUIManager.instance.gloomRises.activeSelf);
                yield return new WaitForSeconds(0.5f);
            }
            yield return WordsGone();
            yield return Look("before the gloom", clear: true, pictures: false);

            // It comes by itself, once a scout has climbed high enough and its waiting (cut short) is over, and is stopped over the scout.
            float height = gloom.heightMinimumTransform != null ? gloom.heightMinimumTransform.position.y : stand.y;
            float wait = gloom.initialWaitTime;
            GameObject stage = TestBlock("stage", new Vector3(stand.x, height + 2f, stand.z), new Vector3(3f, 0.5f, 3f), Vector3.forward);
            made.Add(stage);
            bool still = gloom.secondsWaitedToStart > 0f;
            yield return WarpOnto(new Vector3(stand.x, height + 3.4f, stand.z));
            yield return Until(5f, () => gloom.secondsWaitedToStart > 0f);
            bool counting = !still && gloom.secondsWaitedToStart > 0f;
            gloom.secondsWaitedToStart = Mathf.Max(gloom.secondsWaitedToStart, wait - 2f);
            yield return Until(8f, () => gloom.started);
            yield return new WaitForSeconds(2f);
            heldAt = gloom.lava.transform.position.y;
            Check("the gloom comes by itself, once a scout is high enough", counting && gloom.started && Amount() >= 1f,
                $"counting {still} below {height:0.0} m, {counting} above; it waits {wait:0} s, up in {gloom.travelTime:0} s; from {gloom.startHeight:0.0} to {gloom.topTransform.position.y:0.0}, now {heldAt:0.0}; amount {Amount():0.00}");
            Hold(stand.y + 14f);
            Destroy(stage);
            yield return WordsGone();

            // The game's way, and the mod's up to 1.7.2.
            yield return Look("the game's way");
            float stuck = Sight();
            Check("the bug, the game's way: in the rising gloom one sees as beside the campfire left far below",
                away > 30f && ByTheLights() < 0.01f && stuck > 4.3f && Left("the game's way", 10f) > 0.6f && Off("the game's way", 4.5f) < 0.12f,
                $"{away:0} m from it, no light near (sight by the lights {ByTheLights():0.00}); sight {stuck:0.00}, {Left("the game's way", 10f) * 100f:0}% of a thing 10 m off is left, {Off("the game's way", 4.5f) * 100f:0} points from the formula on the average");

            // Every frame as the rule sets in.
            List<(float at, float sight)> frames = new List<(float, float)>();
            IEnumerator Watch(float seconds)
            {
                frames.Clear();
                for (float began = Time.time; Time.time - began < seconds;)
                {
                    yield return new WaitForEndOfFrame();
                    frames.Add((Time.time - began, Sight()));
                }
            }
            float Step1() => Enumerable.Range(1, frames.Count - 1).Max(i => Mathf.Abs(frames[i].sight - frames[i - 1].sight));
            GloomLights.Off = false;
            yield return Watch(2.5f);
            float gone = frames.FirstOrDefault(f => f.sight < 0.1f).at;
            Check("with the mod's rule the sight goes by the lights there: down to nothing without one, evenly",
                frames.Last().sight < 0.02f && gone > 0.2f && gone < 1.6f && Step1() < 0.9f, $"{frames.First().sight:0.00} in the first frame, under 0.1 after {gone:0.00} s, {frames.Last().sight:0.000} at last; at most {Step1():0.00} a frame");
            yield return Look("now");
            Check("and one sees no farther in the Citadel's gloom than anywhere in the Gloom without a light", Left("now", 10f) < 0.4f && Left("now", 10f) > 0.12f && Off("now", 0f) < 0.12f,
                $"{Left("now", 10f) * 100f:0}% of a thing 10 m off is left ({Left("the game's way", 10f) * 100f:0}% before), {Off("now", 0f) * 100f:0} points from the formula on the average");
            GloomLights.Off = true;
            yield return null;
            yield return null;
            float back = Sight();
            GloomLights.Off = false;
            yield return new WaitForSeconds(2.5f);
            Check("switched off, the sight is as the game left it again", Mathf.Abs(back - stuck) < 0.001f && Sight() < 0.02f, $"{back:0.00} (left at {stuck:0.00}), then {Sight():0.00}");

            // A light in the hand.
            foreach (string name in new[] { "Lantern", "Lantern_Faerie", "Candle" })
            {
                Item lamp = ItemByName(name);
                yield return Stand();
                yield return SpawnIntoHand(lamp);
                if (held == null)
                {
                    Fail($"a {name} in the hand");
                    continue;
                }
                Burn(held, true);
                yield return Watch(2.5f);
                float with = Sight(), step = Step1();
                if (name == "Lantern")
                {
                    // (Its glare alone takes half of the cards' difference: compared with the same without the gloom.)
                    float amount = Amount();
                    Shader.SetGlobalFloat("HeightFogAmount", 0f);
                    yield return Look("a Lantern without the gloom", clear: true, pictures: false);
                    Shader.SetGlobalFloat("HeightFogAmount", amount);
                    yield return Look("now with a Lantern");
                    Check("with a burning Lantern in the hand one sees as beside any light in the Gloom", Left("now with a Lantern", 10f) > 0.6f && Off("now with a Lantern", 4.5f) < 0.12f,
                        $"{Left("now with a Lantern", 10f) * 100f:0}% of a thing 10 m off is left, {Off("now with a Lantern", 4.5f) * 100f:0} points from the formula on the average");
                }
                Burn(held, false);
                yield return Watch(2.5f);
                Check($"a {name} in the hand: far while it burns, as before once it is out", with > 4.4f && Sight() < 0.02f && step < 0.9f && Step1() < 0.9f, $"sight {with:0.00}, out {Sight():0.00}; at most {Mathf.Max(step, Step1()):0.00} a frame");
                yield return PutAway(lamp);
            }

            // A stove: the sight by how far off it is, the clear patch round it (a bell tower was lit on the way), and neither once it is out.
            yield return SetUpStove(ItemByName("PortableStovetopItem"), start + way * 4f, way, ascent);
            if (setUp != null)
            {
                Campfire fire = setUp;
                made.Add(fire.gameObject);
                fire.beenBurningFor = -60f;
                Vector3 at = fire.transform.position;
                List<string> places = new List<string>();
                bool right = true;
                foreach (float metres in new[] { 2f, 6f })
                {
                    yield return WarpOnto(GroundUnder(start + way * (6f - metres) + Vector3.up) + Vector3.up * 1.1f);
                    yield return new WaitForSeconds(2f);
                    right &= Mathf.Abs(Sight() - ByTheLights()) < 0.05f && Vector3.Distance(Middle(), fire.safeZone.transform.position) < 0.1f;
                    places.Add($"{Vector3.Distance(local.Center, at):0.0} m off: {Sight():0.00} (by the lights {ByTheLights():0.00})");
                }
                float strong = Strength(), farther = Sight();
                yield return BurnOut(fire);
                yield return Watch(2.5f);
                Check("beside a burning stove one sees far, less so farther off, and the clear patch lies round it, as in the Gloom", right && strong >= 1f && farther > 2f && farther < 4.4f, $"{string.Join("; ", places)}; the patch's strength {strong:0.00}");
                Check("once it is out neither is left", Sight() < 0.02f && Vector3.Distance(Middle(), at) > 1000f && Strength() >= 1f,
                    $"sight {Sight():0.00}, the patch {Vector3.Distance(Middle(), at):0} m away, its strength for the next one {Strength():0.00}");
            }

            // The mod's upper fog (18) over the gloom: under its surface one sees as without it, with and without a light.
            foreach (bool lamp in new[] { false, true })
            {
                Item lantern = ItemByName("Lantern");
                yield return Stand();
                if (lamp)
                {
                    yield return SpawnIntoHand(lantern);
                    if (held != null)
                    {
                        Burn(held, true);
                    }
                    yield return Stand();
                }
                yield return new WaitForSeconds(2f);
                yield return ReadCards(true, null, GloomCards);
                GloomUpperFog.ForTests = true;
                yield return new WaitForSeconds(GloomUpperFog.FadeSeconds + 0.7f);
                yield return ReadCards(false, null, GloomCards);
                Check($"the upper fog over it takes nothing of that away ({(lamp ? "with a Lantern" : "no light")})", GloomUpperFog.Drawn >= 1f && CardsBetween(3f, 8f, 0.85f, 1.15f, 4),
                    $"drawn {GloomUpperFog.Drawn:0.00}, sight {Sight():0.00}; left of the cards' difference, in % of what it is without the upper fog: {CardsText()}");
                Screenshot($"citadelfog-upper-{(lamp ? "lantern" : "dark")}");
                yield return new WaitForSeconds(0.4f);
                GloomUpperFog.ForTests = false;
                if (lamp && held != null)
                {
                    Burn(held, false);
                    yield return PutAway(lantern);
                }
                yield return new WaitForSeconds(GloomUpperFog.FadeSeconds);
            }

            // On the peak, with the gloom as high as it gets (the game does not draw it there), and into the Nadir.
            Hold(gloom.topTransform.position.y);
            Transform summit = PeakHill.Summit();
            if (summit == null || !Physics.Raycast(summit.position + Vector3.up * 80f, Vector3.down, out RaycastHit top, 200f, HelperFunctions.terrainMapMask))
            {
                Fail("the peak's summit");
                yield break;
            }
            yield return WarpOnto(top.point + Vector3.up * 1.2f);
            yield return new WaitForSeconds(2f);
            Check("on the peak, over the gloom at its highest, the sight goes by the lights too", Vector3.Distance(local.Center, summit.position) < 60f && Mathf.Abs(Sight() - ByTheLights()) < 0.05f,
                $"{Vector3.Distance(local.Center, summit.position):0} m from the summit, counted as the {Map.CurrentPlace}; the gloom's amount {Amount():0.00}, its surface {Shader.GetGlobalFloat("HeightFogHeight") - MainCamera.instance.transform.position.y:+0.0;-0.0} m from the eye; sight {Sight():0.00}, by the lights {ByTheLights():0.00}, left by the game {stuck:0.00}");
            MapHandler.JumpToSegment(Segment.Void);
            yield return new WaitForSeconds(9f);
            Check("in the Nadir it is as the game left it", Map.InNadir && Mathf.Abs(Sight() - stuck) < 0.001f, $"in the {Map.CurrentPlace}, sight {Sight():0.00} (left at {stuck:0.00}), the fog's amount {Amount():0.00}");
        }
        finally
        {
            quiet = false;
            GloomLights.Off = false;
            GloomUpperFog.ForTests = null;
            GloomSpirits.Wait = 60f;
            weather.Value = savedWeather;
            HostOptions.Invalidate();
            useButton = useButtonBefore = false;
            watch.UnpatchSelf();
            calm?.Invoke();
            Protect(true);
            foreach (GameObject thing in made.Where(t => t != null))
            {
                if (thing.GetComponent<PhotonView>() != null)
                {
                    PhotonNetwork.Destroy(thing);
                }
                else
                {
                    Destroy(thing);
                }
            }
        }
    }
}
