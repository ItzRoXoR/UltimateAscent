using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using BepInEx;
using HarmonyLib;
using Photon.Pun;
using UltimateAscent.Core;
using UltimateAscent.Features;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using Zorro.Core;
using Status = CharacterAfflictions.STATUSTYPE;

namespace UltimateAscent.SmokeTest;

/// <summary>
/// "-Only shadesurvey" (any ascent; maps 142 and 143): how much of the shade a player sees on the ground keeps the sun off a scout, and what casts the shade that
/// doesn't. By the suitcases of each part of the mountain, where scouts go, at three hours of the day: the ground round them, a point each 0.8 m, once as the
/// graphics card draws its shadows (<see cref="DrawnShade"/>) and once as the game's line of sight to a scout standing there sees them. (The user, 2027-01-01:
/// "not all shadows shown on the maps currently provide protection from the sun".) In the pictures: red = shade that does not protect, green = shade that does,
/// blue = in the light and yet nothing is felt of the sun, yellow = in the sun; first as the game's line of sight has it, then as the mod does.
/// </summary>
internal sealed partial class Runner
{
    /// <summary>Dots of a colour on what the camera sees.</summary>
    private sealed class DotsOnView : MonoBehaviour
    {
        internal readonly List<(Vector3 at, Color colour)> Dots = new List<(Vector3, Color)>();
        internal float Size = 5f;

        private void OnGUI()
        {
            Camera eye = MainCamera.instance != null ? MainCamera.instance.cam : null;
            if (Event.current.type != EventType.Repaint || eye == null)
            {
                return;
            }
            foreach ((Vector3 at, Color colour) in Dots)
            {
                Vector3 seen = eye.WorldToScreenPoint(at);
                if (seen.z > 0.5f)
                {
                    GUI.color = Color.black;
                    GUI.DrawTexture(new Rect(seen.x - Size / 2f - 1f, UnityEngine.Screen.height - seen.y - Size / 2f - 1f, Size + 2f, Size + 2f), Texture2D.whiteTexture);
                    GUI.color = colour;
                    GUI.DrawTexture(new Rect(seen.x - Size / 2f, UnityEngine.Screen.height - seen.y - Size / 2f, Size, Size), Texture2D.whiteTexture);
                }
            }
            GUI.color = Color.white;
        }
    }

    /// <summary>What was found at one hour round one place.</summary>
    private sealed class ShadeCount
    {
        internal int Points, Shade, ShadeFelt, ShadeOnlyBelow, ShadeOfNothingSolid, LightFelt;

        /// <summary>The same by the mod's rule: how much of the shade protects, how much of the light does, and how much light does by the ground alone.</summary>
        internal int NowShade, NowLight, NowLightByGround;
        internal readonly Dictionary<string, int> Casters = new Dictionary<string, int>();

        /// <summary>What keeps the sun off a scout without a shadow.</summary>
        internal readonly Dictionary<string, int> Unseen = new Dictionary<string, int>();

        internal void Add(ShadeCount other)
        {
            Points += other.Points;
            Shade += other.Shade;
            ShadeFelt += other.ShadeFelt;
            ShadeOnlyBelow += other.ShadeOnlyBelow;
            ShadeOfNothingSolid += other.ShadeOfNothingSolid;
            LightFelt += other.LightFelt;
            NowShade += other.NowShade;
            NowLight += other.NowLight;
            NowLightByGround += other.NowLightByGround;
            foreach (KeyValuePair<string, int> caster in other.Casters)
            {
                One(Casters, caster.Key, caster.Value);
            }
            foreach (KeyValuePair<string, int> thing in other.Unseen)
            {
                One(Unseen, thing.Key, thing.Value);
            }
        }

        internal static void One(Dictionary<string, int> of, string name, int more = 1) => of[name] = of.TryGetValue(name, out int so) ? so + more : more;

        private static string Most(Dictionary<string, int> of, int many) => string.Join(", ", of.OrderByDescending(c => c.Value).Take(many).Select(c => $"{c.Key} {c.Value}"));

        private static string Share(int part, int of) => of == 0 ? "-" : $"{100f * part / of:0} %";

        internal string Told(int many = 10) => $"{Points} points, {Shade} in the shade ({Share(Shade, Points)}). Of the shade the line of sight protects in {Share(ShadeFelt, Shade)} (not: "
            + $"{Share(ShadeOfNothingSolid, Shade)} cast by nothing solid, {Share(ShadeOnlyBelow, Shade)} only as high as the feet), the mod in {Share(NowShade, Shade)}. Of the light the line of sight protects in {Share(LightFelt, Points - Shade)}, "
            + $"the mod in {Share(NowLight, Points - Shade)} ({Share(NowLightByGround, Points - Shade)} by the ground alone). Nothing solid: {Most(Casters, many)}. Protects unseen: {Most(Unseen, many)}";
    }

    /// <summary>The next frame's sun picture, all of it.</summary>
    private static IEnumerator WholeShade(Action<DrawnShade.Picture> then)
    {
        DrawnShade.Picture picture = DrawnShade.Whole();
        for (float until = Time.realtimeSinceStartup + 5f; !picture.Ready && Time.realtimeSinceStartup < until;)
        {
            yield return null;
        }
        then(picture.Ready ? picture : null);
    }

    /// <summary>A place with a light of its own (the Mesa's tomb, the Nadir) leaves the sun switched off when a scout is warped out of it: on again, as after the game's loading screen.</summary>
    private static void SunOnAgain()
    {
        DayNightManager.instance.specialDaySunBlend = DayNightManager.instance.specialDaySkyBlend = 0f;
    }

    /// <summary>The Nadir's things are far above the map.</summary>
    private static bool InTheVoid(Transform thing)
    {
        for (Transform at = thing; at != null; at = at.parent)
        {
            if (at.name == "VOID")
            {
                return true;
            }
        }
        return false;
    }

    /// <summary>Ground a scout can stand on, near a height, straight over or under a point (with room for them above it).</summary>
    private static bool StandingRoom(Vector3 near, float up, float down, out RaycastHit floor)
    {
        floor = default;
        float best = float.MaxValue;
        foreach (RaycastHit hit in Physics.RaycastAll(near + Vector3.up * up, Vector3.down, up + down, HelperFunctions.terrainMapMask, QueryTriggerInteraction.Ignore))
        {
            float off = Mathf.Abs(hit.point.y - near.y);
            if (off < best && hit.normal.y > 0.64f && !Physics.CheckCapsule(hit.point + Vector3.up * 0.6f, hit.point + Vector3.up * 1.7f, 0.25f, HelperFunctions.terrainMapMask, QueryTriggerInteraction.Ignore))
            {
                best = off;
                floor = hit;
            }
        }
        return best < float.MaxValue;
    }

    private IEnumerator ShadeSurvey()
    {
        MapHandler map = Singleton<MapHandler>.Instance;
        for (float until = Time.time + 25f; Time.time < until && (Local.data.passedOutOnTheBeach > 0f || Local.Center.y - Local.data.groundPos.y < 0.75f);)
        {
            yield return null;
        }
        UniversalRenderPipelineAsset drawn = UniversalRenderPipeline.asset;
        Light sun = DayNightManager.instance.sun;
        Info("shade: how shadows are drawn", $"{drawn.shadowDistance:0} m far, {drawn.shadowCascadeCount} rounds (split {drawn.cascade2Split:0.00}), {drawn.mainLightShadowmapResolution} dots, bias {drawn.shadowDepthBias:0.00}/{drawn.shadowNormalBias:0.00}, "
            + $"soft {drawn.supportsSoftShadows}; the sun: shadows {sun.shadows}, strength {sun.shadowStrength:0.00}, bias {sun.shadowBias:0.00}/{sun.shadowNormalBias:0.00}, cookie {(sun.cookie != null ? sun.cookie.name : "none")}, "
            + $"reads back {SystemInfo.supportsAsyncGPUReadback}, {SystemInfo.graphicsDeviceType}, reversed {SystemInfo.usesReversedZBuffer}; the scout's middle is {Local.Center.y - Local.data.groundPos.y:0.00} m over the ground, the head {Local.Head.y - Local.data.groundPos.y:0.00} m");
        float middle = Mathf.Clamp(Local.Center.y - Local.data.groundPos.y, 0.8f, 1.6f);
        HeldWeather.Hold(true);
        costEye = gameObject.AddComponent<FixedEye>();
        costEye.enabled = false;
        DotsOnView dots = gameObject.AddComponent<DotsOnView>();
        float hour = DayNightManager.instance.timeOfDay;
        Coroutine care = StartCoroutine(NoNeedlesLeft());
        try
        {
            foreach (int part in Enumerable.Range(0, 7).Any(p => AskedFor("part" + p)) ? PartsAsked() : new[] { 0, 1, 2 })
            {
                if (map.currentSegment != part)
                {
                    MapHandler.JumpToSegment((Segment)part);
                    yield return new WaitForSeconds(9f);
                    for (float until = Time.time + 40f; Time.time < until && Piecemeal.Busy;)
                    {
                        yield return new WaitForSeconds(0.25f);
                    }
                }
                Place place = Map.CurrentPlace;
                // (Alphabetical is as good as any order; every so many, so that they lie all over the part.)
                List<Vector3> cases = Luggage.ALL_LUGGAGE.Where(l => l != null && l.gameObject.activeInHierarchy && !InTheVoid(l.transform)).Select(l => l.transform.position)
                    .Where(p => StandingRoom(p, 3f, 3f, out _)).OrderBy(p => p.y).ToList();
                List<Vector3> spots = new List<Vector3>();
                for (int i = 0; i < 6 && cases.Count > 0; i++)
                {
                    Vector3 at = cases[Mathf.Min(cases.Count - 1, (int)((i + 0.5f) * cases.Count / 6f))];
                    if (!spots.Any(s => Vector3.Distance(s, at) < 12f))
                    {
                        spots.Add(at);
                    }
                }
                ShadeCount inAll = new ShadeCount();
                Info($"shade: {place}", $"{cases.Count} suitcases, looked at {spots.Count}");
                for (int s = 0; s < spots.Count; s++)
                {
                    LandFlight();
                    Vector3 spot = spots[s];
                    Local.photonView.RPC("WarpPlayerRPC", RpcTarget.All, spot + Vector3.up * 14f, false);
                    yield return new WaitForSeconds(0.5f);
                    SunOnAgain();
                    yield return new WaitForSeconds(0.5f);
                    Info($"shade: {place} {s + 1}", $"at {spot:F0}, its own light here {DayNightManager.instance.specialDaySunBlend:0.0}");
                    wings = Local.gameObject.AddComponent<Wings>();
                    wings.Scout = Local;
                    wings.Take(new List<Vector3> { spot + Vector3.up * 14f }, 5f);
                    // The camera where most of the ground round the place is in view.
                    Vector3 from = spot + Vector3.up * 12f;
                    int most = -1;
                    for (int k = 0; k < 16; k++)
                    {
                        Vector3 eye = spot + Quaternion.Euler(0f, k * 45f, 0f) * Vector3.forward * (k < 8 ? 11f : 6f) + Vector3.up * (k < 8 ? 8f : 12f);
                        if (Physics.CheckSphere(eye, 0.6f, HelperFunctions.terrainMapMask))
                        {
                            continue;
                        }
                        int free = 0;
                        for (int j = 0; j < 24; j++)
                        {
                            Vector3 to = spot + Quaternion.Euler(0f, j * 45f, 0f) * Vector3.forward * (1.5f + j / 8 * 3f) + Vector3.up * 0.7f;
                            free += Physics.Linecast(eye, to, HelperFunctions.terrainMapMask, QueryTriggerInteraction.Ignore) ? 0 : 1;
                        }
                        if (free > most)
                        {
                            most = free;
                            from = eye;
                        }
                    }
                    costEye.At = from;
                    costEye.To = spot + Vector3.up * 0.5f;
                    costEye.enabled = true;
                    List<RaycastHit> floors = new List<RaycastHit>();
                    List<(Vector3, Color)> after = new List<(Vector3, Color)>();
                    for (float x = -20f; x <= 20f; x += 0.8f)
                    {
                        for (float z = -20f; z <= 20f; z += 0.8f)
                        {
                            if (x * x + z * z <= 400f && StandingRoom(spot + new Vector3(x, 0f, z), 12f, 14f, out RaycastHit floor) && !GroundItems.InWater(floor.point))
                            {
                                floors.Add(floor);
                            }
                        }
                    }
                    Renderer[] near = FindObjectsByType<Renderer>(FindObjectsSortMode.None).Where(r => r.enabled && r.shadowCastingMode != ShadowCastingMode.Off && r.bounds.SqrDistance(spot) < 90f * 90f).ToArray();
                    foreach (float at in new[] { 8f, 12.5f, 18f })
                    {
                        DayNightManager.instance.timeOfDay = at;
                        yield return new WaitForSeconds(0.5f);
                        DayNightManager.instance.timeOfDay = at;
                        DrawnShade.Picture picture = null;
                        yield return WholeShade(p => picture = p);
                        if (picture == null || picture.Rounds == 0)
                        {
                            Info($"shade: {place} {s + 1} at {at:0.0}", $"no picture of the sun ({(picture == null ? "never came" : "no shadows drawn")}), sun on {sun.enabled}, {sun.intensity:0.00}");
                            continue;
                        }
                        ShadeCount count = new ShadeCount();
                        dots.Dots.Clear();
                        dots.enabled = false;
                        after.Clear();
                        foreach (RaycastHit floor in floors)
                        {
                            Vector3 foot = floor.point + floor.normal * 0.06f;
                            float gap = picture.Gap(foot);
                            if (float.IsNaN(gap))
                            {
                                continue;
                            }
                            Vector3 body = floor.point + Vector3.up * middle;
                            RaycastHit line = Compat.Tfa.SunLineCheck(body + picture.ToSun * 1000f, body, HelperFunctions.LayerType.AllPhysical);
                            bool felt = line.transform != null;
                            bool shade = gap > 0.35f;
                            DrawnShade.FindSpots(floor.point, Vector3.up);
                            bool ground = DrawnShade.Share(picture) >= DrawnShade.Enough || DrawnShade.SolidShare(picture.ToSun) >= DrawnShade.Enough;
                            bool now = felt || ground;
                            count.Points++;
                            if (shade)
                            {
                                count.NowShade += now ? 1 : 0;
                            }
                            else
                            {
                                count.NowLight += now ? 1 : 0;
                                count.NowLightByGround += ground && !felt ? 1 : 0;
                            }
                            if (shade)
                            {
                                count.Shade++;
                                if (felt)
                                {
                                    count.ShadeFelt++;
                                }
                                else if (Compat.Tfa.SunLineCheck(foot + picture.ToSun * 1000f, foot, HelperFunctions.LayerType.AllPhysical).transform != null)
                                {
                                    count.ShadeOnlyBelow++;
                                }
                                else
                                {
                                    count.ShadeOfNothingSolid++;
                                    Vector3 thing = foot + picture.ToSun * gap;
                                    Renderer who = null;
                                    float size = float.MaxValue;
                                    foreach (Renderer r in near)
                                    {
                                        if (r != null)
                                        {
                                            Bounds round = r.bounds;
                                            round.Expand(0.4f);
                                            float so = round.size.x * round.size.y * round.size.z;
                                            if (so < size && round.Contains(thing))
                                            {
                                                size = so;
                                                who = r;
                                            }
                                        }
                                    }
                                    ShadeCount.One(count.Casters, who == null ? "(no renderer there)" : $"{who.name.Split('(')[0].Trim()} [{who.gameObject.layer switch { 0 => "Default", _ => LayerMask.LayerToName(who.gameObject.layer) }}{(who.GetComponentInParent<Collider>() != null ? ", has a collider" : "")}]");
                                }
                            }
                            else if (felt)
                            {
                                count.LightFelt++;
                                Renderer looks = line.transform.GetComponentInChildren<Renderer>();
                                ShadeCount.One(count.Unseen, $"{line.transform.name.Split('(')[0].Trim()} [{(line.collider.gameObject.layer == 0 ? "Default" : LayerMask.LayerToName(line.collider.gameObject.layer))}, {line.collider.GetType().Name}, "
                                    + $"{(looks == null ? "nothing to see" : !looks.enabled || !looks.gameObject.activeInHierarchy ? "its look is off" : looks.shadowCastingMode == ShadowCastingMode.Off ? "casts no shadow" : "casts a shadow")}, "
                                    + $"{Mathf.Round(Vector3.Distance(line.point, body) / 10f) * 10f:0} m off]");
                            }
                            if (!Physics.Linecast(from, foot + Vector3.up * 0.15f, HelperFunctions.terrainMapMask, QueryTriggerInteraction.Ignore))
                            {
                                Color Shown(bool safe) => shade ? safe ? Color.green : Color.red : safe ? new Color(0.2f, 0.5f, 1f) : Color.yellow;
                                dots.Dots.Add((foot, Shown(felt)));
                                after.Add((foot, Shown(now)));
                            }
                        }
                        inAll.Add(count);
                        Info($"shade: {place} {s + 1} at {at:0.0}", count.Told());
                        Screenshot($"shade-{place}-{s + 1}-{at:0}");
                        yield return null;
                        yield return null;
                        dots.enabled = true;
                        yield return null;
                        Screenshot($"shade-{place}-{s + 1}-{at:0}-before");
                        yield return null;
                        yield return null;
                        dots.Dots.Clear();
                        dots.Dots.AddRange(after);
                        yield return null;
                        Screenshot($"shade-{place}-{s + 1}-{at:0}-now");
                        yield return null;
                        yield return null;
                        dots.enabled = false;
                    }
                }
                Info($"shade: {place}, in all", inAll.Told(40));
            }
        }
        finally
        {
            StopCoroutine(care);
            DayNightManager.instance.timeOfDay = hour;
            costEye.enabled = false;
            Destroy(costEye);
            Destroy(dots);
            HeldWeather.Hold(false);
            LandFlight();
        }
    }

    /// <summary>
    /// "-Only shadesettings" (23, map 143): the shade of a palm and the sun beside it, on the beach at half past twelve, under each of the game's Shadow Distance
    /// settings (in memory). With "Off" no shadows are drawn, and the line of sight is left. Then what Hot Mode's sun does to the scout in both at ascent 10.
    /// </summary>
    private IEnumerator ShadeSettings()
    {
        ShadeTimes times = new ShadeTimes();
        for (float until = Time.time + 25f; Time.time < until && (Local.data.passedOutOnTheBeach > 0f || Local.Center.y - Local.data.groundPos.y < 0.75f);)
        {
            yield return null;
        }
        if (Singleton<MapHandler>.Instance.currentSegment != 0)
        {
            // (The game switches a part off once the next one is reached: the palm would not be there.)
            MapHandler.JumpToSegment(Segment.Beach);
            yield return new WaitForSeconds(8f);
        }
        UniversalRenderPipelineAsset drawn = UniversalRenderPipeline.asset;
        float far = drawn.shadowDistance;
        int rounds = drawn.shadowCascadeCount;
        HeldWeather.Hold(true);
        bool holding = true;
        IEnumerator Holding()
        {
            while (holding)
            {
                DayNightManager.instance.timeOfDay = 12.5f;
                yield return null;
            }
        }
        StartCoroutine(Holding());
        try
        {
            foreach ((string name, float distance, int count) in new[] { ("High", 200f, 2), ("Medium", 150f, 2), ("Low", 75f, 1), ("Off", 0f, 1), ("Medium again", 150f, 2) })
            {
                drawn.shadowDistance = distance;
                drawn.shadowCascadeCount = count;
                foreach ((string what, Vector3 spot, bool shade) in new[] { ("the shade of a palm", new Vector3(8.6f, 1f, -380.8f), true), ("the sun", new Vector3(2.1f, 0.7f, -381.3f), false) })
                {
                    Local.photonView.RPC("WarpPlayerRPC", RpcTarget.All, spot + Vector3.up * 1.1f, false);
                    yield return new WaitForSeconds(1.3f);
                    for (float until = Time.time + 0.5f; Time.time < until;)
                    {
                        // (The first picture takes a moment; in a climb it is asked for all the while.)
                        DrawnShade.Covers(Local);
                        yield return null;
                    }
                    int yes = 0, asked = 0;
                    for (float until = Time.time + 1.2f; Time.time < until;)
                    {
                        asked++;
                        yes += DrawnShade.Covers(Local) ? 1 : 0;
                        yield return null;
                    }
                    bool its = DrawnShade.shown.Wide == SunsEye.Dots;
                    Check($"Shadow Distance {name}: {what} at half past twelve {(shade ? "keeps the sun off" : "does not")}", (shade ? yes == asked : yes == 0) && its == (distance <= 0f),
                        $"{100f * yes / asked:0} % of the time, {DrawnShade.Seen}, {DrawnShade.shown.Rounds} rounds of {(its ? "the mod's own picture" : "the game's picture")}, {Vector3.Distance(Local.data.groundPos, spot):0.0} m from the place");
                    Screenshot($"shadesettings-{name.Replace(' ', '-')}-{(shade ? "shade" : "sun")}");
                    yield return null;
                }
            }
            Check("the shadows could be read all the while", !DrawnShade.broken && !SunsEye.Broken, SystemInfo.graphicsDeviceType.ToString());
            Info("shade: what the mod's own picture costs", times.Told());
            int climbed = Ascents._currentAscent;
            bool hot = ChallengeModes.Hot;
            try
            {
                Ascents._currentAscent = 10;
                ChallengeModes.Hot = true;
                HostOptions.Invalidate();
                foreach ((string what, Vector3 spot, bool shade) in new[] { ("the shade of a palm", new Vector3(8.6f, 1f, -380.8f), true), ("the sun", new Vector3(2.1f, 0.7f, -381.3f), false) })
                {
                    Local.photonView.RPC("WarpPlayerRPC", RpcTarget.All, spot + Vector3.up * 1.1f, false);
                    yield return new WaitForSeconds(1.8f);
                    float[] heat = new float[2];
                    yield return HeatBothWays(heat);
                    Check($"Hot Mode on ascent {Rules.Level}: {what}", ChallengeModes.HotRoasts && (shade ? heat[1] < 0.02f : Mathf.Abs(heat[1] - ChallengeModes.HotModeHeatPerSecond * 100f) < 0.06f),
                        $"by the line of sight {heat[0]:0.00} heat a second, now {heat[1]:0.00}");
                }
            }
            finally
            {
                Ascents._currentAscent = climbed;
                ChallengeModes.Hot = hot;
                HostOptions.Invalidate();
            }
        }
        finally
        {
            drawn.shadowDistance = far;
            drawn.shadowCascadeCount = rounds;
            holding = false;
            HeldWeather.Hold(false);
            times.Stop();
        }
    }

    /// <summary>How long the mod's own picture keeps the game's main thread, each time.</summary>
    private sealed class ShadeTimes
    {
        internal static readonly List<double> each = new List<double>();
        private static readonly System.Diagnostics.Stopwatch watch = new System.Diagnostics.Stopwatch();
        private readonly Harmony patches = new Harmony("UltimateAscent.SmokeTest.shadetimes");

        internal ShadeTimes()
        {
            each.Clear();
            patches.Patch(AccessTools.Method(typeof(SunsEye), nameof(SunsEye.Draw)), new HarmonyMethod(typeof(ShadeTimes), nameof(Before)), new HarmonyMethod(typeof(ShadeTimes), nameof(After)));
        }

        private static void Before() => watch.Restart();

        private static void After() => each.Add(watch.Elapsed.TotalMilliseconds);

        internal string Told()
        {
            List<double> sorted = each.OrderBy(t => t).ToList();
            return sorted.Count == 0 ? "never drawn" : $"{sorted.Count} times, {sorted.Average():0.000} ms each on the main thread (half of them under {sorted[sorted.Count / 2]:0.000}, 19 of 20 under {sorted[(int)(sorted.Count * 0.95)]:0.000}, the longest {sorted[sorted.Count - 1]:0.000})";
        }

        internal void Stop() => patches.UnpatchSelf();
    }

    /// <summary>
    /// "-Only shadeeye" (any ascent; map 143): the picture the mod draws for whoever plays without shadows, of one place, frame after frame: the same shade in every one of
    /// them, and the one the game draws there. Where palms, rocks and plants throw it, by suitcases from the beach up. (At first rocks and plants were missing in every third.)
    /// </summary>
    private IEnumerator ShadeEye()
    {
        for (float until = Time.time + 25f; Time.time < until && (Local.data.passedOutOnTheBeach > 0f || Local.Center.y - Local.data.groundPos.y < 0.75f);)
        {
            yield return null;
        }
        HeldWeather.Hold(true);
        costEye = gameObject.AddComponent<FixedEye>();
        costEye.enabled = false;
        bool holding = true;
        IEnumerator Holding()
        {
            while (holding)
            {
                DayNightManager.instance.timeOfDay = 12.5f;
                yield return null;
            }
        }
        StartCoroutine(Holding());
        DrawnShade.Picture next = null;
        Vector3 about = Vector3.zero;
        void Next(ScriptableRenderContext context, Camera camera)
        {
            if (next != null && MainCamera.instance != null && camera == MainCamera.instance.cam)
            {
                SunsEye.Draw(context, camera, about, next);
                next = null;
            }
        }
        RenderPipelineManager.beginCameraRendering += Next;
        ShadeTimes times = new ShadeTimes();
        try
        {
            List<Vector3> cases = Luggage.ALL_LUGGAGE.Where(l => l != null && l.gameObject.activeInHierarchy && !InTheVoid(l.transform)).Select(l => l.transform.position)
                .Where(p => StandingRoom(p, 3f, 3f, out _)).OrderBy(p => p.y).ToList();
            foreach (Vector3 spot in new[] { new Vector3(8.6f, 1f, -380.8f) }.Concat(Enumerable.Range(0, 5).Select(s => cases[Mathf.Min(cases.Count - 1, (int)((s + 0.5f) * cases.Count / 5f))])))
            {
                LandFlight();
                Local.photonView.RPC("WarpPlayerRPC", RpcTarget.All, spot + Vector3.up * 16f, false);
                yield return new WaitForSeconds(0.6f);
                wings = Local.gameObject.AddComponent<Wings>();
                wings.Scout = Local;
                wings.Take(new List<Vector3> { spot + Vector3.up * 16f }, 5f);
                costEye.At = spot + new Vector3(3f, 15f, 3f);
                costEye.To = spot;
                costEye.enabled = true;
                yield return new WaitForSeconds(0.8f);
                DrawnShade.Picture whole = null;
                yield return WholeShade(p => whole = p);
                // The bit of ground round there with about as much shade as light.
                List<RaycastHit> floors = new List<RaycastHit>();
                for (float x = -12f; x <= 12f; x += 0.4f)
                {
                    for (float z = -12f; z <= 12f; z += 0.4f)
                    {
                        if (StandingRoom(spot + new Vector3(x, 0f, z), 12f, 14f, out RaycastHit floor))
                        {
                            floors.Add(floor);
                        }
                    }
                }
                List<RaycastHit> here = floors.GroupBy(f => (Mathf.FloorToInt((f.point.x - spot.x) / 6f), Mathf.FloorToInt((f.point.z - spot.z) / 6f)))
                    .OrderBy(c => Mathf.Abs(c.Count(f => whole.Gap(f.point + f.normal * 0.06f) > 0.35f) - 110)).First().ToList();
                about = here.Aggregate(Vector3.zero, (sum, f) => sum + f.point) / here.Count + Vector3.up;
                ShadeTimes.each.Clear();
                List<DrawnShade.Picture> taken = new List<DrawnShade.Picture>();
                for (int frame = 0; frame < 130; frame++)
                {
                    taken.Add(next = new DrawnShade.Picture());
                    yield return null;
                }
                yield return new WaitForSeconds(0.3f);
                int right = 0, shade = 0, light = 0;
                SortedDictionary<(int found, int only), int> kinds = new SortedDictionary<(int, int), int>();
                foreach (DrawnShade.Picture picture in taken)
                {
                    if (!picture.Ready || picture.Rounds == 0)
                    {
                        kinds.TryGetValue((-1, 0), out int without);
                        kinds[(-1, 0)] = without + 1;
                        continue;
                    }
                    int found = 0, only = 0;
                    shade = light = 0;
                    foreach (RaycastHit floor in here)
                    {
                        Vector3 foot = floor.point + floor.normal * 0.06f;
                        float first = whole.Gap(foot), second = picture.Gap(foot);
                        if (float.IsNaN(first) || float.IsNaN(second))
                        {
                            continue;
                        }
                        shade += first > 0.35f ? 1 : 0;
                        light += first > 0.35f ? 0 : 1;
                        found += first > 0.35f && second > 0.35f ? 1 : 0;
                        only += first <= 0.35f && second > 0.35f ? 1 : 0;
                    }
                    right += found >= 0.93f * shade - 1f && only <= 0.07f * light + 1f ? 1 : 0;
                    kinds.TryGetValue((found, only), out int soMany);
                    kinds[(found, only)] = soMany + 1;
                }
                Check($"at {about:F0} the mod's own picture shows the game's shade, in every frame", right == taken.Count && shade + light > 60,
                    $"{right} of {taken.Count}; {shade} bits of ground in the shade and {light} in the light; found, and shade where the game has light: {string.Join("; ", kinds.Select(k => $"{k.Key.found} and {k.Key.only} in {k.Value}"))}; {times.Told()}");
            }
        }
        finally
        {
            RenderPipelineManager.beginCameraRendering -= Next;
            times.Stop();
            holding = false;
            costEye.enabled = false;
            Destroy(costEye);
            LandFlight();
            HeldWeather.Hold(false);
        }
    }

    /// <summary>
    /// "-Only shadescreen" (any ascent): what is on the screen stays as it is, dot by dot, while the mod draws its own picture of the shade in every single frame, with the
    /// game's shadows and without them; in the first part of the mountain that is asked for.
    /// </summary>
    private IEnumerator ShadeScreen()
    {
        for (float until = Time.time + 25f; Time.time < until && (Local.data.passedOutOnTheBeach > 0f || Local.Center.y - Local.data.groundPos.y < 0.75f);)
        {
            yield return null;
        }
        int part = PartsAsked().First();
        if (Singleton<MapHandler>.Instance.currentSegment != part)
        {
            MapHandler.JumpToSegment((Segment)part);
            yield return new WaitForSeconds(9f);
        }
        HeldWeather.Hold(true);
        DayNightManager.instance.timeOfDay = 12.5f;
        yield return new WaitForSeconds(1f);
        bool drawing = false;
        int times = 0;
        DrawnShade.Picture last = null;
        void Next(ScriptableRenderContext context, Camera camera)
        {
            if (drawing && MainCamera.instance != null && camera == MainCamera.instance.cam)
            {
                SunsEye.Draw(context, camera, Local.Center, last = new DrawnShade.Picture());
                times++;
            }
        }
        RenderPipelineManager.beginCameraRendering += Next;
        UniversalRenderPipelineAsset drawn = UniversalRenderPipeline.asset;
        float far = drawn.shadowDistance;
        try
        {
            foreach ((string name, float distance) in new[] { ("with shadows", far), ("without shadows", 0f) })
            {
                drawn.shadowDistance = distance;
                times = 0;
                yield return Frozen($"{Map.CurrentPlace} {name}", new (string, Action)[] { ("the mod's own picture of the shade drawn in every frame", () => drawing = true) }, () => drawing = false, "shadescreen", true);
                Check($"{Map.CurrentPlace} {name}: that picture was drawn", times >= 6 && last.Ready && last.Rounds == 1 && !SunsEye.Broken, $"{times} times, {last?.Rounds} rounds");
            }
        }
        finally
        {
            RenderPipelineManager.beginCameraRendering -= Next;
            drawn.shadowDistance = far;
            HeldWeather.Hold(false);
        }
    }

    /// <summary>
    /// "-Only shadeowneye" (any ascent; maps 142 and 143): the picture the mod draws for whoever plays without shadows against the one the game draws its shadows from, of
    /// the same places at the same moment: by some suitcases of each part, at three hours of the day, on each bit of ground within sight.
    /// </summary>
    private IEnumerator ShadeOwnEye()
    {
        for (float until = Time.time + 25f; Time.time < until && (Local.data.passedOutOnTheBeach > 0f || Local.Center.y - Local.data.groundPos.y < 0.75f);)
        {
            yield return null;
        }
        MapHandler map = Singleton<MapHandler>.Instance;
        HeldWeather.Hold(true);
        costEye = gameObject.AddComponent<FixedEye>();
        costEye.enabled = false;
        ShadeTimes times = new ShadeTimes();
        float hour = DayNightManager.instance.timeOfDay, held = 12.5f;
        bool holding = true;
        IEnumerator Holding()
        {
            while (holding)
            {
                DayNightManager.instance.timeOfDay = held;
                yield return null;
            }
        }
        StartCoroutine(Holding());
        Queue<(Vector3 place, DrawnShade.Picture picture)> asked = new Queue<(Vector3, DrawnShade.Picture)>();
        void Next(ScriptableRenderContext context, Camera camera)
        {
            if (asked.Count > 0 && MainCamera.instance != null && camera == MainCamera.instance.cam)
            {
                (Vector3 place, DrawnShade.Picture picture) = asked.Dequeue();
                SunsEye.Draw(context, camera, place, picture);
            }
        }
        RenderPipelineManager.beginCameraRendering += Next;
        Coroutine care = StartCoroutine(NoNeedlesLeft());
        try
        {
            foreach (int part in Enumerable.Range(0, 7).Any(p => AskedFor("part" + p)) ? PartsAsked() : new[] { 0, 1, 2 })
            {
                if (map.currentSegment != part)
                {
                    MapHandler.JumpToSegment((Segment)part);
                    yield return new WaitForSeconds(9f);
                    for (float until = Time.time + 40f; Time.time < until && Piecemeal.Busy;)
                    {
                        yield return new WaitForSeconds(0.25f);
                    }
                }
                Place at = Map.CurrentPlace;
                List<Vector3> cases = Luggage.ALL_LUGGAGE.Where(l => l != null && l.gameObject.activeInHierarchy && !InTheVoid(l.transform)).Select(l => l.transform.position)
                    .Where(p => StandingRoom(p, 3f, 3f, out _)).OrderBy(p => p.y).ToList();
                // Of each bit of ground: in the shade in both pictures, in neither, only in the game's, only in the mod's; and then what a scout there is told.
                int both = 0, neither = 0, games = 0, mods = 0, shade = 0, safeByGames = 0, safeByMods = 0, light = 0, wrongByGames = 0, wrongByMods = 0, unread = 0, bare = 0, taken = 0;
                Dictionary<string, int> onlyGames = new Dictionary<string, int>(), onlyMods = new Dictionary<string, int>();
                for (int s = 0; s < 4 && cases.Count > 0; s++)
                {
                    LandFlight();
                    Vector3 spot = cases[Mathf.Min(cases.Count - 1, (int)((s + 0.5f) * cases.Count / 4f))];
                    Local.photonView.RPC("WarpPlayerRPC", RpcTarget.All, spot + Vector3.up * 16f, false);
                    yield return new WaitForSeconds(0.6f);
                    SunOnAgain();
                    wings = Local.gameObject.AddComponent<Wings>();
                    wings.Scout = Local;
                    wings.Take(new List<Vector3> { spot + Vector3.up * 16f }, 5f);
                    costEye.At = spot + new Vector3(3f, 15f, 3f);
                    costEye.To = spot;
                    costEye.enabled = true;
                    List<RaycastHit> floors = new List<RaycastHit>();
                    for (float x = -12f; x <= 12f; x += 0.8f)
                    {
                        for (float z = -12f; z <= 12f; z += 0.8f)
                        {
                            if (StandingRoom(spot + new Vector3(x, 0f, z), 12f, 14f, out RaycastHit floor) && !GroundItems.InWater(floor.point))
                            {
                                floors.Add(floor);
                            }
                        }
                    }
                    Renderer[] near = FindObjectsByType<Renderer>(FindObjectsSortMode.None).Where(r => r.enabled && r.shadowCastingMode != ShadowCastingMode.Off && r.bounds.SqrDistance(spot) < 90f * 90f).ToArray();
                    string Caster(Vector3 thing)
                    {
                        Renderer who = null;
                        float size = float.MaxValue;
                        foreach (Renderer r in near)
                        {
                            if (r != null)
                            {
                                Bounds round = r.bounds;
                                round.Expand(0.4f);
                                float so = round.size.x * round.size.y * round.size.z;
                                if (so < size && round.Contains(thing))
                                {
                                    (size, who) = (so, r);
                                }
                            }
                        }
                        return who == null ? "(no renderer there)" : who.name.Split('(')[0].Trim();
                    }
                    foreach (float clock in new[] { 8f, 12.5f, 18f })
                    {
                        held = clock;
                        yield return new WaitForSeconds(0.7f);
                        DrawnShade.Picture whole = null;
                        yield return WholeShade(p => whole = p);
                        if (whole == null || whole.Rounds == 0)
                        {
                            continue;
                        }
                        List<(List<RaycastHit> floors, DrawnShade.Picture picture)> own = new List<(List<RaycastHit>, DrawnShade.Picture)>();
                        foreach (IGrouping<(int, int), RaycastHit> cell in floors.GroupBy(f => (Mathf.FloorToInt((f.point.x - spot.x) / 4f), Mathf.FloorToInt((f.point.z - spot.z) / 4f))))
                        {
                            List<RaycastHit> here = cell.ToList();
                            Vector3 middle = here.Aggregate(Vector3.zero, (sum, f) => sum + f.point) / here.Count + Vector3.up;
                            DrawnShade.Picture picture = new DrawnShade.Picture();
                            own.Add((here.Where(f => Vector3.Distance(f.point, middle) < 2.9f).ToList(), picture));
                            asked.Enqueue((middle, picture));
                        }
                        for (float until = Time.realtimeSinceStartup + 20f; Time.realtimeSinceStartup < until && own.Any(o => !o.picture.Ready);)
                        {
                            yield return null;
                        }
                        foreach ((List<RaycastHit> here, DrawnShade.Picture picture) in own)
                        {
                            taken++;
                            bare += picture.Bare ? 1 : 0;
                            if (!picture.Ready || picture.Rounds == 0)
                            {
                                unread++;
                                continue;
                            }
                            foreach (RaycastHit floor in here)
                            {
                                Vector3 foot = floor.point + floor.normal * 0.06f;
                                float first = whole.Gap(foot), second = picture.Gap(foot);
                                if (float.IsNaN(first) || float.IsNaN(second))
                                {
                                    unread += float.IsNaN(second) ? 1 : 0;
                                    continue;
                                }
                                bool inGames = first > 0.35f, inMods = second > 0.35f;
                                both += inGames && inMods ? 1 : 0;
                                neither += !inGames && !inMods ? 1 : 0;
                                if (inGames && !inMods)
                                {
                                    games++;
                                    ShadeCount.One(onlyGames, Caster(foot + whole.ToSun * first));
                                }
                                if (inMods && !inGames)
                                {
                                    mods++;
                                    ShadeCount.One(onlyMods, Caster(foot + picture.ToSun * second));
                                }
                                DrawnShade.FindSpots(floor.point, Vector3.up);
                                float byGames = DrawnShade.Share(whole), byMods = DrawnShade.Share(picture);
                                if (byGames < 0f || byMods < 0f)
                                {
                                    continue;
                                }
                                if (inGames)
                                {
                                    shade++;
                                    safeByGames += byGames >= DrawnShade.Enough ? 1 : 0;
                                    safeByMods += byMods >= DrawnShade.Enough ? 1 : 0;
                                }
                                else
                                {
                                    light++;
                                    wrongByGames += byGames >= DrawnShade.Enough ? 1 : 0;
                                    wrongByMods += byMods >= DrawnShade.Enough ? 1 : 0;
                                }
                            }
                        }
                    }
                }
                costEye.enabled = false;
                LandFlight();
                int all = Mathf.Max(1, both + neither + games + mods);
                string Most(Dictionary<string, int> of) => string.Join(", ", of.OrderByDescending(c => c.Value).Take(6).Select(c => $"{c.Key} {c.Value}"));
                Check($"{at}: the mod's own picture shows the shade the game draws", all > 1000 && both + neither > 0.96f * all,
                    $"{all} bits of ground, {taken} pictures ({bare} with nothing in them): the same in {100f * (both + neither) / all:0.0} % (in the shade {both}, in the light {neither}; only in the game's {games}: {Most(onlyGames)}; only in the mod's {mods}: {Most(onlyMods)}); not read {unread}");
                Check($"{at}: and a scout there is told the same", shade > 0 && Mathf.Abs(safeByMods - safeByGames) < 0.03f * Mathf.Max(1, shade) + 3f && wrongByMods < wrongByGames + 0.03f * Mathf.Max(1, light) + 3f,
                    $"of {shade} bits in the shade the game's picture protects on {100f * safeByGames / Mathf.Max(1, shade):0} %, the mod's on {100f * safeByMods / Mathf.Max(1, shade):0} %; of {light} in the light {100f * wrongByGames / Mathf.Max(1, light):0.0} % and {100f * wrongByMods / Mathf.Max(1, light):0.0} %");
            }
            Info("shade: what the mod's own picture costs", times.Told());
            Check("the mod's own picture could be drawn all the while", !SunsEye.Broken, SystemInfo.graphicsDeviceType.ToString());
        }
        finally
        {
            RenderPipelineManager.beginCameraRendering -= Next;
            times.Stop();
            holding = false;
            DayNightManager.instance.timeOfDay = hour;
            StopCoroutine(care);
            costEye.enabled = false;
            Destroy(costEye);
            LandFlight();
            HeldWeather.Hold(false);
        }
    }

    /// <summary>
    /// "-Only shadecost" (23): what looking for the drawn shade costs in a frame against the line of sight alone, with the scout in the sun on the beach; and the same with
    /// the game's shadows switched off, where the mod draws its own picture.
    /// </summary>
    private IEnumerator ShadeCost()
    {
        for (float until = Time.time + 25f; Time.time < until && (Local.data.passedOutOnTheBeach > 0f || Local.Center.y - Local.data.groundPos.y < 0.75f);)
        {
            yield return null;
        }
        yield return BeginBook();
        HeldWeather.Hold(true);
        bool on = true;
        IEnumerator Asking()
        {
            while (on)
            {
                DayNightManager.instance.timeOfDay = 12.5f;
                DrawnShade.Covers(Local);
                yield return null;
            }
        }
        StartCoroutine(Asking());
        ShadeTimes times = new ShadeTimes();
        UniversalRenderPipelineAsset drawn = UniversalRenderPipeline.asset;
        float far = drawn.shadowDistance;
        int rounds = drawn.shadowCascadeCount;
        try
        {
            yield return new WaitForSeconds(4f);
            System.Diagnostics.Stopwatch watch = System.Diagnostics.Stopwatch.StartNew();
            for (int i = 0; i < 200; i++)
            {
                DrawnShade.Look(Local);
            }
            Info("shade: what one look costs", $"{watch.Elapsed.TotalMilliseconds / 200.0:0.000} ms ({DrawnShade.Seen}), ten a second while a sun burns");
            yield return InTurns("the sun on the beach", new List<(string, Action, Action)>
            {
                ("the line of sight alone", () => DrawnShade.Off = true, () => DrawnShade.Off = false),
                ("the drawn shade", () => DrawnShade.Off = false, null),
            }, 14, 0.4f, 1.6f);
            drawn.shadowDistance = 0f;
            drawn.shadowCascadeCount = 1;
            yield return new WaitForSeconds(3f);
            yield return InTurns("the sun on the beach, without shadows", new List<(string, Action, Action)>
            {
                ("the line of sight alone", () => DrawnShade.Off = true, () => DrawnShade.Off = false),
                ("the mod's own picture", () => DrawnShade.Off = false, null),
            }, 14, 0.4f, 1.6f);
            Info("shade: what the mod's own picture costs", times.Told());
        }
        finally
        {
            on = false;
            times.Stop();
            drawn.shadowDistance = far;
            drawn.shadowCascadeCount = rounds;
            DrawnShade.Off = false;
            HeldWeather.Hold(false);
            EndBook("shadecost.");
        }
    }

    /// <summary>
    /// "-Only shadeproof" (23, a map with palms on its beach): the scout stands in the sun, in the shade of leaves, in one that reaches only their feet and in one of
    /// something solid, on the beach and in the next part: what the sun does to them there by the game's line of sight and by the mod's rule; and the mod's answer is
    /// the same whichever way they look. Their own shadow is no shade. Then the same on a wall they hold on to. With "part2" on a map with a Mesa: in there, at the
    /// ascent chosen and at 10 (the game's own sun). With "noshadows": the places are found by the game's shadows, then those are switched off.
    /// </summary>
    private IEnumerator ShadeProof()
    {
        for (float until = Time.time + 25f; Time.time < until && (Local.data.passedOutOnTheBeach > 0f || Local.Center.y - Local.data.groundPos.y < 0.75f);)
        {
            yield return null;
        }
        MapHandler map = Singleton<MapHandler>.Instance;
        DayNightManager clock = DayNightManager.instance;
        HeldWeather.Hold(true);
        costEye = gameObject.AddComponent<FixedEye>();
        costEye.enabled = false;
        float hour = clock.timeOfDay, held = 12.5f;
        bool holding = true;
        IEnumerator Holding()
        {
            while (holding)
            {
                clock.timeOfDay = held;
                yield return null;
            }
        }
        StartCoroutine(Holding());
        Coroutine care = StartCoroutine(NoNeedlesLeft());
        int climbed = Ascents._currentAscent;
        UniversalRenderPipelineAsset drawn = UniversalRenderPipeline.asset;
        float far = drawn.shadowDistance;
        int rounds = drawn.shadowCascadeCount;
        Harmony keys = new Harmony("UltimateAscent.SmokeTest.shadekeys");
        keys.Patch(AccessTools.Method(typeof(CharacterInput), "Sample"), postfix: new HarmonyMethod(typeof(Runner), nameof(ClimbInput)));
        keys.Patch(AccessTools.Method(typeof(CharacterInput), "Sample"), postfix: new HarmonyMethod(typeof(Runner), nameof(StillMouse)));
        try
        {
            foreach (int part in Enumerable.Range(0, 7).Any(p => AskedFor("part" + p)) ? PartsAsked() : new[] { 0, 1 })
            {
                if (map.currentSegment != part)
                {
                    MapHandler.JumpToSegment((Segment)part);
                    yield return new WaitForSeconds(9f);
                }
                Place place = Map.CurrentPlace;
                List<Vector3> cases = Luggage.ALL_LUGGAGE.Where(l => l != null && l.gameObject.activeInHierarchy && !InTheVoid(l.transform)).Select(l => l.transform.position).Where(p => StandingRoom(p, 3f, 3f, out _)).OrderBy(p => p.y).ToList();
                foreach (float at in part == 0 ? new[] { 12.5f, 17f } : new[] { 12.5f })
                {
                    held = at;
                    Dictionary<string, List<RaycastHit>> walls = new Dictionary<string, List<RaycastHit>> { ["a wall in the sun"] = new List<RaycastHit>(), ["a wall in the shade of leaves"] = new List<RaycastHit>(), ["a wall in solid shade"] = new List<RaycastHit>() };
                    Dictionary<string, List<Vector3>> found = new Dictionary<string, List<Vector3>> { ["the sun"] = new List<Vector3>(), ["the shade of leaves"] = new List<Vector3>(), ["shade only at the feet"] = new List<Vector3>(), ["solid shade"] = new List<Vector3>() };
                    for (int c = 0; c < cases.Count && c < 8 && (found.Values.Any(f => f.Count < 2) || walls.Values.Any(f => f.Count < 1)); c++)
                    {
                        Vector3 spot = cases[c * Mathf.Max(1, cases.Count / 8)];
                        LandFlight();
                        Local.photonView.RPC("WarpPlayerRPC", RpcTarget.All, spot + Vector3.up * 16f, false);
                        yield return new WaitForSeconds(0.6f);
                        SunOnAgain();
                        wings = Local.gameObject.AddComponent<Wings>();
                        wings.Scout = Local;
                        wings.Take(new List<Vector3> { spot + Vector3.up * 16f }, 5f);
                        costEye.At = spot + new Vector3(3f, 15f, 3f);
                        costEye.To = spot;
                        costEye.enabled = true;
                        yield return new WaitForSeconds(0.8f);
                        DrawnShade.Picture picture = null;
                        yield return WholeShade(p => picture = p);
                        if (picture == null || picture.Rounds == 0)
                        {
                            continue;
                        }
                        for (float x = -14f; x <= 14f; x += 0.9f)
                        {
                            for (float z = -14f; z <= 14f; z += 0.9f)
                            {
                                if (!StandingRoom(spot + new Vector3(x, 0f, z), 8f, 8f, out RaycastHit floor) || floor.normal.y < 0.9f || GroundItems.InWater(floor.point) || GroundItems.InWater(floor.point + Vector3.down * 0.4f))
                                {
                                    continue;
                                }
                                Vector3 body = floor.point + Vector3.up * 1.05f;
                                bool line = Compat.Tfa.SunLineCheck(body + picture.ToSun * 1000f, body, HelperFunctions.LayerType.AllPhysical).transform != null;
                                DrawnShade.FindSpots(floor.point, Vector3.up);
                                float share = DrawnShade.Share(picture), solid = DrawnShade.SolidShare(picture.ToSun);
                                string kind = line ? share > 0.95f ? "solid shade" : null : share < 0.03f && solid == 0f ? "the sun" : share > 0.9f ? solid == 0f ? "the shade of leaves" : solid > 0.9f ? "shade only at the feet" : null : null;
                                if (kind != null && found[kind].Count < 2 && !found.Values.Any(f => f.Any(o => Vector3.Distance(o, floor.point) < 3f)))
                                {
                                    found[kind].Add(floor.point);
                                }
                            }
                        }
                        for (int ray = 0; ray < 96; ray++)
                        {
                            Vector3 way = Quaternion.Euler(0f, ray * 15f, 0f) * Vector3.forward;
                            if (!Physics.Raycast(spot + Vector3.up * (1.6f + ray / 24 * 1.5f), way, out RaycastHit wall, 16f, HelperFunctions.terrainMapMask, QueryTriggerInteraction.Ignore) || Mathf.Abs(wall.normal.y) > 0.3f
                                || Physics.CheckCapsule(wall.point + wall.normal * 0.7f + Vector3.up * 0.8f, wall.point + wall.normal * 0.7f + Vector3.down * 0.5f, 0.3f, HelperFunctions.terrainMapMask, QueryTriggerInteraction.Ignore)
                                || !new[] { 0.7f, -0.7f }.All(off => Physics.Raycast(wall.point + wall.normal * 0.8f + Vector3.up * off, -wall.normal, 1.3f, HelperFunctions.terrainMapMask, QueryTriggerInteraction.Ignore)))
                            {
                                continue;
                            }
                            Vector3 chest = wall.point + wall.normal * 0.5f;
                            bool line = Compat.Tfa.SunLineCheck(chest + picture.ToSun * 1000f, chest, HelperFunctions.LayerType.AllPhysical).transform != null;
                            DrawnShade.FindSpots(wall.point, wall.normal);
                            float share = DrawnShade.Share(picture), solid = DrawnShade.SolidShare(picture.ToSun);
                            string kind = line ? share > 0.95f ? "a wall in solid shade" : null : share >= 0f && share < 0.03f && solid == 0f ? "a wall in the sun" : share > 0.9f && solid < 0.3f ? "a wall in the shade of leaves" : null;
                            if (kind == "a wall in the shade of leaves")
                            {
                                // (The hands take hold up to half a metre beside it: its shade has to reach as far.)
                                Vector3 aside = Vector3.Cross(Vector3.up, wall.normal).normalized;
                                foreach (Vector3 off in new[] { Vector3.up, Vector3.down, aside, -aside })
                                {
                                    if (!Physics.Raycast(wall.point + wall.normal * 0.8f + off * 0.6f, -wall.normal, out RaycastHit beside, 1.6f, HelperFunctions.terrainMapMask, QueryTriggerInteraction.Ignore))
                                    {
                                        kind = null;
                                        break;
                                    }
                                    DrawnShade.FindSpots(beside.point, beside.normal);
                                    if (DrawnShade.Share(picture) < 0.8f)
                                    {
                                        kind = null;
                                        break;
                                    }
                                }
                            }
                            if (kind != null && walls[kind].Count < 2 && !walls[kind].Any(o => Vector3.Distance(o.point, wall.point) < 3f))
                            {
                                walls[kind].Add(wall);
                            }
                        }
                    }
                    costEye.enabled = false;
                    LandFlight();
                    Info($"shade: places in the {place} at {at:0.0}", string.Join("; ", found.Select(f => $"{f.Key} {f.Value.Count}")));
                    Info($"shade: walls in the {place} at {at:0.0}", string.Join("; ", walls.Select(f => $"{f.Key} {f.Value.Count}")));
                    if (AskedFor("noshadows"))
                    {
                        drawn.shadowDistance = 0f;
                        drawn.shadowCascadeCount = 1;
                    }
                    foreach (int level in place == Place.Mesa ? new[] { climbed, 10 } : new[] { climbed })
                    {
                        Ascents._currentAscent = level;
                        HostOptions.Invalidate();
                        foreach (KeyValuePair<string, List<Vector3>> kind in found)
                        {
                            for (int n = 0; n < kind.Value.Count; n++)
                            {
                                yield return StandInShade($"{place} at {at:0.0}, {kind.Key} {n + 1} ({level})", $"{place}-{at:0}-{kind.Key.Replace(' ', '-')}-{n + 1}", kind.Value[n], kind.Key != "the sun", kind.Key == "solid shade", n == 0 && level == climbed);
                            }
                        }
                        foreach (KeyValuePair<string, List<RaycastHit>> kind in walls)
                        {
                            for (int n = 0; n < kind.Value.Count; n++)
                            {
                                yield return HangInShade($"{place} at {at:0.0}, {kind.Key} {n + 1} ({level})", $"{place}-{at:0}-{kind.Key.Replace(' ', '-')}-{n + 1}", kind.Value[n].point, kind.Value[n].normal, kind.Key != "a wall in the sun");
                            }
                        }
                    }
                    drawn.shadowDistance = far;
                    drawn.shadowCascadeCount = rounds;
                }
            }
        }
        finally
        {
            drawn.shadowDistance = far;
            drawn.shadowCascadeCount = rounds;
            Ascents._currentAscent = climbed;
            HostOptions.Invalidate();
            keys.UnpatchSelf();
            climbKeys = holdUp = holdGrab = false;
            holding = false;
            StopCoroutine(care);
            clock.timeOfDay = hour;
            costEye.enabled = false;
            Destroy(costEye);
            HeldWeather.Hold(false);
            LandFlight();
            DrawnShade.Off = false;
            Protect(true);
        }
    }

    /// <summary>
    /// What the sun meets first on its way to each part of the scout's body, where that counts as shade: where it is, how far from the nearest of their own parts, and
    /// whose look reaches there; and how big the scout's own looks are.
    /// </summary>
    private static string WhatShades(Character local)
    {
        DrawnShade.Picture picture = DrawnShade.shown;
        if (!picture.Ready || picture.Rounds == 0)
        {
            return "no picture";
        }
        List<string> told = new List<string>();
        Vector3 across = Vector3.Cross(picture.ToSun, Vector3.up).normalized * 0.15f;
        Vector3[] middles = { local.Head, local.Center, local.GetBodypart(BodypartType.Hip).transform.position };
        string[] names = { "head", "chest", "hip" };
        Renderer[] looks = FindObjectsByType<Renderer>(FindObjectsSortMode.None).Where(r => r.enabled && r.shadowCastingMode != UnityEngine.Rendering.ShadowCastingMode.Off && (r.bounds.ClosestPoint(local.Center) - local.Center).sqrMagnitude < 100f).ToArray();
        for (int i = 0; i < 9; i++)
        {
            Vector3 place = middles[i / 3] + across * (i % 3 - 1);
            if (DrawnShade.Shaded(picture, place) != 1)
            {
                continue;
            }
            float gap = picture.Gap(place);
            Vector3 thing = place + picture.ToSun * gap, from = thing - local.Center;
            Bodypart near = local.refs.ragdoll.partList.OrderBy(p => (p.transform.position - thing).sqrMagnitude).First();
            told.Add($"{names[i / 3]} {i % 3 - 1}: {gap:0.00} m towards the sun, {from.y:0.00} over the chest, {Vector3.ProjectOnPlane(from, Vector3.up).magnitude:0.00} aside, {Vector3.Distance(near.transform.position, thing):0.00} m from the {near.partType}, {Vector3.Distance(local.Head, thing):0.00} from the head; there: "
                + string.Join(", ", looks.Where(r => (r.bounds.ClosestPoint(thing) - thing).sqrMagnitude < 0.01f).Select(r => $"{r.name} of {r.transform.root.name}").Distinct().Take(5)));
        }
        told.Add("their own looks: " + string.Join(", ", local.GetComponentsInChildren<Renderer>().Where(r => r.enabled && r.shadowCastingMode != UnityEngine.Rendering.ShadowCastingMode.Off)
            .Select(r => $"{r.name} {r.bounds.size:0.0} at {r.bounds.center - local.Center:0.0}")));
        return string.Join(" | ", told);
    }

    /// <summary>The heat a second, by the line of sight alone and by the mod's rule.</summary>
    private IEnumerator HeatBothWays(float[] heat)
    {
        for (int way = 0; way < 2; way++)
        {
            DrawnShade.Off = way == 0;
            Protect(false, sky: true);
            Afflictions.SetStatus(Status.Hot, 0f);
            Afflictions.SetStatus(Status.Cold, 0f);
            yield return new WaitForSeconds(0.4f);
            Afflictions.SetStatus(Status.Hot, 0f);
            Meter meter = new Meter(Status.Hot);
            yield return new WaitForSeconds(2.2f);
            meter.Stop();
            Protect(true);
            heat[way] = meter.Total * 100f / meter.Seconds;
        }
        DrawnShade.Off = false;
    }

    /// <summary>The same as <see cref="StandInShade"/> on a wall: the scout holds on to it, still, with full stamina, and looks at it, aside, up and down.</summary>
    private IEnumerator HangInShade(string where, string file, Vector3 face, Vector3 normal, bool shade)
    {
        Character local = Local;
        climbKeys = true;
        yield return OnTheFace(face, normal);
        if (!local.data.isClimbing || Vector3.Distance(local.data.climbPos, face) > 0.7f)
        {
            Info($"{where}: left out", $"on the wall {local.data.isClimbing}, {Vector3.Distance(local.data.climbPos, face):0.0} m from the place");
        }
        else
        {
            bool hangs = true;
            Vector3 look = -normal;
            IEnumerator Hanging()
            {
                while (hangs)
                {
                    local.data.currentStamina = 1f;
                    local.data.extraStamina = 0f;
                    local.data.lookValues = HelperFunctions.DirectionToLook(look);
                    yield return null;
                }
            }
            StartCoroutine(Hanging());
            Vector3 aside = Vector3.Cross(Vector3.up, normal).normalized;
            costEye.At = face + normal * 3.5f + aside * 2f + Vector3.up * 0.8f;
            costEye.To = face;
            costEye.enabled = true;
            yield return new WaitForSeconds(0.4f);
            Screenshot($"shadeproof-{file}");
            yield return null;
            yield return null;
            costEye.enabled = false;
            yield return new WaitForSeconds(0.4f);
            float[] heat = new float[2];
            yield return HeatBothWays(heat);
            List<string> views = new List<string>();
            int same = 0;
            foreach ((string name, Vector3 way) in new[] { ("at the wall", -normal), ("left", (aside - normal * 0.5f).normalized), ("right", (-aside - normal * 0.5f).normalized), ("up", (Vector3.up - normal * 0.4f).normalized), ("down", (Vector3.down - normal * 0.4f).normalized) })
            {
                look = way;
                yield return new WaitForSeconds(0.6f);
                bool covered = DrawnShade.Covers(local);
                same += covered == shade ? 1 : 0;
                views.Add($"{name} {covered} ({DrawnShade.Seen})");
            }
            bool held = local.data.isClimbing;
            bool right = shade ? heat[1] < 0.05f : heat[1] > A23_HotSun.HeatPerSecond * 75f;
            Check($"{where}: climbing, the sun as it is shown", right, $"by the line of sight {heat[0]:0.00} heat a second, now {heat[1]:0.00}; still on the wall {held}; {face:F1}");
            Check($"{where}: climbing, the same whichever way the scout looks", same >= 4, string.Join(", ", views));
            if (!right || same < 4)
            {
                Info($"{where}: what shades the scout", WhatShades(local));
            }
            hangs = false;
        }
        climbKeys = holdUp = holdGrab = false;
        local.refs.climbing.StopAnyClimbing();
        yield return null;
    }

    /// <summary>What the sun does to the scout at one place, first the game's way, then the mod's; and whether the mod sees the same whichever way they look.</summary>
    private IEnumerator StandInShade(string where, string file, Vector3 spot, bool shade, bool solid, bool lookRound)
    {
        Character local = Local;
        local.photonView.RPC("WarpPlayerRPC", RpcTarget.All, spot + Vector3.up * 1.1f, false);
        yield return new WaitForSeconds(1.6f);
        float off = Vector3.Distance(Vector3.ProjectOnPlane(local.data.groundPos - spot, Vector3.up), Vector3.zero);
        if (off > 0.6f || !local.data.isGrounded)
        {
            Info($"{where}: left out", $"the scout slid {off:0.0} m, on the ground {local.data.isGrounded}");
            yield break;
        }
        LookAtPoint(local, local.data.groundPos + Quaternion.Euler(0f, 30f, 0f) * -Vector3.ProjectOnPlane(DayNightManager.instance.sun.transform.forward, Vector3.up).normalized * -2.2f);
        yield return new WaitForSeconds(0.5f);
        Screenshot($"shadeproof-{file}");
        float[] heat = new float[2];
        yield return HeatBothWays(heat);
        bool right = shade ? heat[1] < 0.05f : heat[1] > A23_HotSun.HeatPerSecond * 75f;
        Check($"{where}: the sun as it is shown", right, $"by the line of sight {heat[0]:0.00} heat a second, now {heat[1]:0.00}{(!solid && shade && heat[0] < 0.5f ? " (this one's chest was in the shade, too)" : "")}; {DrawnShade.Seen}; {local.data.groundPos:F1}");
        if (!right)
        {
            Info($"{where}: what shades the scout", WhatShades(local));
        }
        if (!lookRound)
        {
            yield break;
        }
        List<string> views = new List<string>();
        int same = 0, all = 0;
        for (int turn = 0; turn < 12; turn++)
        {
            // (A scout who slid meanwhile stands somewhere else.)
            if (Vector3.ProjectOnPlane(local.data.groundPos - spot, Vector3.up).magnitude > 0.6f)
            {
                local.photonView.RPC("WarpPlayerRPC", RpcTarget.All, spot + Vector3.up * 1.1f, false);
                yield return new WaitForSeconds(1.2f);
            }
            // Round about, then up and down.
            float yaw = turn < 8 ? turn * 45f : (turn - 8) * 90f, pitch = turn < 8 ? 0f : turn % 2 == 0 ? 65f : -65f;
            local.data.lookValues = new Vector2(yaw, pitch);
            yield return new WaitForSeconds(0.45f);
            int yes = 0, asked = 0;
            for (float until = Time.time + 0.35f; Time.time < until;)
            {
                asked++;
                yes += DrawnShade.Covers(local) ? 1 : 0;
                yield return null;
            }
            all++;
            bool here = yes * 2 > asked;
            same += here == shade ? 1 : 0;
            views.Add($"{yaw:0}/{pitch:0}: {100f * yes / asked:0} % ({DrawnShade.Seen}{(local.data.isGrounded ? "" : ", in the air")}{(Vector3.ProjectOnPlane(local.data.groundPos - spot, Vector3.up).magnitude is float slid && slid > 0.3f ? $", slid {slid:0.0} m" : "")})");
            if (here != shade)
            {
                Info($"{where}, looking {yaw:0}/{pitch:0}: what shades the scout", WhatShades(local));
            }
        }
        // Through binoculars the view is so narrow that the sun's picture does not reach back to the scout.
        string before = DrawnShade.Seen;
        bool wasCovered = DrawnShade.Covers(local);
        costEye.At = MainCamera.instance.transform.position;
        costEye.To = costEye.At + MainCamera.instance.transform.forward * 10f;
        costEye.High = 12f;
        costEye.enabled = true;
        yield return new WaitForSeconds(1.6f);
        int still = 0, looked = 0;
        for (float until = Time.time + 1f; Time.time < until;)
        {
            looked++;
            still += DrawnShade.Covers(local) == wasCovered ? 1 : 0;
            yield return null;
        }
        costEye.enabled = false;
        costEye.High = 0f;
        Check($"{where}: the same through binoculars", still == looked, $"{wasCovered} ({before}), then {100f * still / looked:0} % the same ({DrawnShade.Seen})");
        yield return new WaitForSeconds(0.6f);
        Check($"{where}: the same whichever way the scout looks", same >= all - 1, $"{same} of {all}; {string.Join(", ", views)}");
    }
}
