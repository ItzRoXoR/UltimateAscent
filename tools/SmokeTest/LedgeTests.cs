using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using HarmonyLib;
using UltimateAscent.Core;
using UltimateAscent.Features;
using UltimateAscent.Features.Fixes;
using UnityEngine;
using UnityEngine.Rendering;
using Zorro.Core;

namespace UltimateAscent.SmokeTest;

/// <summary>What a scout sees of the rocks while they climb up a wall and over its edge: which model each of them has, and how often it changes.</summary>
internal sealed partial class Runner
{
    /// <summary>A group of models with something solid to it, as the engine chooses among them.</summary>
    private sealed class Rock
    {
        internal LODGroup Group;
        internal Vector3 Middle;
        internal float Size;
        internal float[] Heights;
        internal Bounds Bounds;

        internal static Rock Of(LODGroup group)
        {
            LOD[] models = group.GetLODs();
            Vector3 scale = group.transform.lossyScale;
            Rock rock = new Rock
            {
                Group = group,
                Middle = group.transform.TransformPoint(group.localReferencePoint),
                Size = group.size * Mathf.Max(Mathf.Abs(scale.x), Mathf.Abs(scale.y), Mathf.Abs(scale.z)),
                Heights = models.Select(m => m.screenRelativeTransitionHeight).ToArray(),
                Bounds = new Bounds(group.transform.position, Vector3.zero),
            };
            bool first = true;
            foreach (Renderer part in models.Take(1).SelectMany(m => m.renderers).Where(r => r != null))
            {
                if (first)
                {
                    rock.Bounds = part.bounds;
                    first = false;
                }
                else
                {
                    rock.Bounds.Encapsulate(part.bounds);
                }
            }
            return rock;
        }

        /// <summary>The model the engine gives it: 0 the finest; as many as there are: none at all.</summary>
        internal int Model(Vector3 eye, float view, float bias)
        {
            float share = Size * bias / (2f * Mathf.Max(0.01f, Vector3.Distance(eye, Middle)) * Mathf.Tan(view * Mathf.Deg2Rad / 2f));
            for (int i = 0; i < Heights.Length; i++)
            {
                if (share >= Heights[i])
                {
                    return i;
                }
            }
            return Heights.Length;
        }
    }

    private sealed class Ledge
    {
        /// <summary>Where the climb begins: five metres down the wall, and up to ten.</summary>
        internal Vector3 Edge, Start, Far, Back;
        internal Rock Own;
    }

    private sealed class Moment
    {
        internal float At, View;
        internal Vector3 Eye;
        internal Quaternion Look;
        internal bool Climbing;
    }

    /// <summary>What the camera has seen, frame by frame, while it is not null.</summary>
    private List<Moment> moments;

    private void TakeMoment(ScriptableRenderContext _, Camera camera)
    {
        if (moments != null && MainCamera.instance != null && camera == MainCamera.instance.cam)
        {
            Transform eye = MainCamera.instance.transform;
            moments.Add(new Moment { At = Time.time, View = camera.fieldOfView, Eye = eye.position, Look = eye.rotation, Climbing = Local != null && Local.data.isClimbing });
        }
    }

    /// <summary>The camera at a recorded moment, whatever else wants to move it.</summary>
    [DefaultExecutionOrder(32000)]
    private sealed class PathEye : MonoBehaviour
    {
        internal Moment Now;

        private void OnEnable() => RenderPipelineManager.beginCameraRendering += Before;

        private void OnDisable() => RenderPipelineManager.beginCameraRendering -= Before;

        private void LateUpdate() => Set();

        private void Before(ScriptableRenderContext _, Camera camera)
        {
            if (MainCamera.instance != null && camera == MainCamera.instance.cam)
            {
                Set();
            }
        }

        private void Set()
        {
            if (Now != null && MainCamera.instance != null)
            {
                MainCamera.instance.transform.SetPositionAndRotation(Now.Eye, Now.Look);
                MainCamera.instance.cam.fieldOfView = Now.View;
            }
        }
    }

    private static List<Rock> RocksAround(Vector3 at, float reach) =>
        Physics.OverlapSphere(at, reach, HelperFunctions.terrainMapMask, QueryTriggerInteraction.Ignore).SelectMany(SteadyRocks.ModelsOf).Where(g => g != null).Distinct().Select(Rock.Of).ToList();

    /// <summary>
    /// "-Only ledges" ("part1" and so on for the parts of the mountain, "ledgelooks" for the pictures): the rocks' models and from when on the engine takes a coarser one; ledges of
    /// the mountain, and which model of their rock a scout sees who hangs below; real climbs over some of them, and how often the rocks change
    /// their models on the way: in the game, with PeakOptimizer, with the mod. The same views again, picture by picture, against the finest models.
    /// </summary>
    private IEnumerator Ledges()
    {
        MapHandler map = Singleton<MapHandler>.Instance;
        Harmony keys = new Harmony("UltimateAscent.SmokeTest.ledges");
        keys.Patch(AccessTools.Method(typeof(CharacterInput), "Sample"), postfix: new HarmonyMethod(typeof(Runner), nameof(ClimbInput)));
        float bias = QualitySettings.lodBias, wide = GameHandler.Instance.SettingsHandler.GetSetting<ExtraFovSetting>().Value;
        Info("ledges: the view", $"{SteadyRocks.WalkingView:0} degrees walking, {wide:0} more climbing; World Quality {GameHandler.Instance.SettingsHandler.GetSetting<LodQuality>().Value}, the engine's factor {bias:0.00}, "
            + $"PeakOptimizer {(Compat.PeakOptimizer.Present ? $"there, {Compat.PeakOptimizer.Started} parts started" : "not there")}; screen {UnityEngine.Screen.width}x{UnityEngine.Screen.height}");
        Coroutine care = StartCoroutine(NoNeedlesLeft());
        costEye = gameObject.AddComponent<FixedEye>();
        costEye.enabled = false;
        float hour = DayNightManager.instance.timeOfDay;
        bool noon = true;
        IEnumerator HoldNoon()
        {
            while (noon)
            {
                DayNightManager.instance.timeOfDay = 12f;
                yield return null;
            }
        }
        StartCoroutine(HoldNoon());
        RenderPipelineManager.beginCameraRendering += TakeMoment;
        try
        {
            foreach (int part in PartsAsked())
            {
                if (map.currentSegment != part)
                {
                    MapHandler.JumpToSegment((Segment)part);
                }
                yield return new WaitForSeconds(9f);
                for (float until = Time.time + 40f; Time.time < until && Piecemeal.Busy;)
                {
                    yield return new WaitForSeconds(0.25f);
                }
                Protect(true);
                RealCalm(true);
                Info($"{Map.CurrentPlace} rocks", LooksTake());
                yield return LedgesOf($"{Map.CurrentPlace}", bias, wide);
            }
        }
        finally
        {
            RenderPipelineManager.beginCameraRendering -= TakeMoment;
            noon = false;
            DayNightManager.instance.timeOfDay = hour;
            Occlusion(theirOcclusion);
            StopCoroutine(care);
            Destroy(costEye);
            moments = null;
            climbKeys = holdUp = holdDown = holdGrab = false;
            keys.UnpatchSelf();
            SteadyRocks.Off = ManyAtOnce.Off = false;
            QualitySettings.lodBias = bias;
            Time.captureDeltaTime = 0f;
            RealCalm(false);
            HeldWeather.Hold(false);
            Protect(false);
        }
    }

    /// <summary>What one look around for near rocks takes: here, and on and on 3 m higher up, as on the way up a wall.</summary>
    private static string LooksTake()
    {
        System.Reflection.MethodInfo look = AccessTools.Method(typeof(SteadyRocks), "LookAround");
        Vector3 eye = MainCamera.instance.transform.position;
        List<double> took = new List<double>();
        for (int i = 0; i < 12; i++)
        {
            object[] from = { eye + Vector3.up * (3f * i) };
            long began = System.Diagnostics.Stopwatch.GetTimestamp();
            look.Invoke(null, from);
            took.Add((System.Diagnostics.Stopwatch.GetTimestamp() - began) * 1000.0 / System.Diagnostics.Stopwatch.Frequency);
        }
        int solids = Physics.OverlapSphere(eye, 43f, HelperFunctions.terrainMapMask, QueryTriggerInteraction.Ignore).Length;
        look.Invoke(null, new object[] { eye });
        return $"a look around for near ones, each 3 m higher up than the last: {string.Join(" ", took.Select(t => $"{t:0.00}"))} ms; {solids} solid things around the first, {SteadyRocks.Fine} rocks with models";
    }

    /// <summary>
    /// "-Only rockcost" (maps 142 and 143, where the dearest spots are known): what a frame costs with the near rocks at their finest model and the models
    /// chosen by the walking view, against the game's way; hanging in the air at the dearest spot, and climbing a wall.
    /// </summary>
    private IEnumerator RockCost()
    {
        MapHandler map = Singleton<MapHandler>.Instance;
        yield return BeginBook();
        Harmony keys = new Harmony("UltimateAscent.SmokeTest.rockcost");
        keys.Patch(AccessTools.Method(typeof(CharacterInput), "Sample"), postfix: new HarmonyMethod(typeof(Runner), nameof(ClimbInput)));
        Coroutine care = StartCoroutine(NoNeedlesLeft());
        costEye = gameObject.AddComponent<FixedEye>();
        costEye.enabled = false;
        float bias = QualitySettings.lodBias;
        (string, Action, Action) Way(string name, float by, bool near, bool view) => (name,
            () => { QualitySettings.lodBias = by; SteadyRocks.NearOff = near; SteadyRocks.ViewOff = view; },
            () => { QualitySettings.lodBias = bias; SteadyRocks.NearOff = SteadyRocks.ViewOff = false; });
        List<(string, Action, Action)> Ways(bool halves) => new[]
        {
            (false, Way("PeakOptimizer's 0.6, with the fix", 0.6f, false, false)),
            (false, Way("PeakOptimizer's 0.6, without it", 0.6f, true, true)),
            (true, Way("PeakOptimizer's 0.6, only the near rocks", 0.6f, false, true)),
            (true, Way("PeakOptimizer's 0.6, only the walking view", 0.6f, true, false)),
            (true, Way("World Quality High, with the fix", 1f, false, false)),
            (true, Way("World Quality High, as in the game", 1f, true, true)),
        }.Where(w => halves || !w.Item1).Select(w => w.Item2).ToList();
        try
        {
            foreach (int part in PartsAsked())
            {
                if (map.currentSegment != part)
                {
                    MapHandler.JumpToSegment((Segment)part);
                }
                yield return new WaitForSeconds(9f);
                for (float until = Time.time + 40f; Time.time < until && Piecemeal.Busy;)
                {
                    yield return new WaitForSeconds(0.25f);
                }
                Place place = Map.CurrentPlace;
                Protect(true);
                RealCalm(true);
                if (DearSpots.TryGetValue(place, out (Vector3 at, Vector3 along)[] spots))
                {
                    yield return HangAt(spots[0].at, spots[0].along);
                    Info($"{place} rocks", $"{SteadyRocks.Fine} have their finest model within {SteadyRocks.Near:0} m of the spot");
                    yield return InTurns($"{place} rocks, hanging in the air", Ways(false), 6, 0.6f, 1.4f);
                    costEye.enabled = false;
                    LandFlight();
                    yield return new WaitForSeconds(1f);
                }
                if (WallNear(Local.Center, out Vector3 face, out Vector3 normal))
                {
                    climbKeys = true;
                    holdUp = holdDown = holdGrab = heldGrab = pressJump = false;
                    yield return OnTheFace(face, normal);
                    Coroutine climbing = StartCoroutine(UpAndDown(face, normal));
                    yield return new WaitForSeconds(3f);
                    // What a climber sees, from the wall, held still: the same picture in every way but for the rocks' models.
                    PathEye eye = gameObject.AddComponent<PathEye>();
                    Transform cam = MainCamera.instance.transform;
                    eye.Now = new Moment { Eye = cam.position, Look = cam.rotation, View = MainCamera.instance.cam.fieldOfView };
                    turnCounters = true;
                    yield return InTurns($"{place} rocks, on the wall at {cam.position:0} with a view of {eye.Now.View:0}", Ways(true), 7, 0.5f, 1.3f);
                    turnCounters = false;
                    Destroy(eye);
                    wallMoves = true;
                    yield return new WaitForSeconds(2f);
                    yield return InTurns($"{place} rocks, climbing", Ways(false), 7, 0.8f, 3.2f);
                    wallMoves = false;
                    StopCoroutine(climbing);
                    climbKeys = false;
                    Local.refs.climbing.StopAnyClimbing();
                }
                RealCalm(false);
            }
        }
        finally
        {
            StopCoroutine(care);
            Destroy(costEye);
            foreach (PathEye left in GetComponents<PathEye>())
            {
                Destroy(left);
            }
            climbKeys = holdUp = holdDown = holdGrab = wallMoves = turnCounters = false;
            keys.UnpatchSelf();
            QualitySettings.lodBias = bias;
            SteadyRocks.NearOff = SteadyRocks.ViewOff = false;
            RealCalm(false);
            HeldWeather.Hold(false);
            Protect(false);
            EndBook("rocks");
        }
    }

    /// <summary>
    /// "-Only glare" (where the scout is, and then in part 4): whether the sun's glare goes on and off by itself where the sun just shows past an edge, with
    /// the camera still: with everything the mod saves, without the plain steps, and as in the game. How bright the middle of the picture is, frame by frame.
    /// </summary>
    private IEnumerator Glare()
    {
        MapHandler map = Singleton<MapHandler>.Instance;
        costEye = gameObject.AddComponent<FixedEye>();
        costEye.enabled = false;
        Coroutine care = StartCoroutine(NoNeedlesLeft());
        DayNightManager sky = DayNightManager.instance;
        float hour = sky.timeOfDay;
        bool noon = true;
        IEnumerator HoldNoon()
        {
            while (noon)
            {
                sky.timeOfDay = 12f;
                yield return null;
            }
        }
        StartCoroutine(HoldNoon());
        const int Side = 240;
        RenderTexture seen = new RenderTexture(UnityEngine.Screen.width, UnityEngine.Screen.height, 0, RenderTextureFormat.ARGB32);
        Texture2D middle = new Texture2D(Side, Side, TextureFormat.RGBA32, false);
        LensFlareComponentSRP flare = sky.lensFlare;
        Info("glare: the sun's", $"strength {flare.intensity:0.00}, size {flare.scale:0.00}, hidden by what is before it {flare.useOcclusion}: within {flare.occlusionRadius:0.000}, {flare.sampleCount} looks, {flare.occlusionOffset:0.000} before it, also off the screen {flare.allowOffScreen}; "
            + $"by clouds {flare.environmentOcclusion}");
        (string name, Action begin, Action end)[] ways =
        {
            ("as it is", () => { }, () => { }),
            ("without the plain steps", () => FewLists.Off = true, () => FewLists.Off = false),
            ("without any of the mod's savings", () => Savings(false), () => Savings(true)),
        };
        try
        {
            foreach (int part in new[] { map.currentSegment, 3 }.Distinct())
            {
                if (map.currentSegment != part)
                {
                    MapHandler.JumpToSegment((Segment)part);
                    yield return new WaitForSeconds(9f);
                }
                for (float until = Time.time + 40f; Time.time < until && Piecemeal.Busy;)
                {
                    yield return new WaitForSeconds(0.25f);
                }
                Protect(true);
                RealCalm(true);
                yield return new WaitForSeconds(1f);
                Vector3 toSun = -sky.sun.transform.forward;
                // (Map 142's ledge in the Gloom where the glare was seen to go on and off.)
                List<(Vector3 lit, Vector3 dark, float far)> edges = EdgesBeforeTheSun(part == 3 ? new Vector3(108f, 755f, 1901f) : Local.Center, toSun, 2);
                Info($"{Map.CurrentPlace} glare: edges the sun is just behind", $"{edges.Count}, {string.Join(", ", edges.Select(e => $"{e.far:0} m off"))}; the sun {Mathf.Asin(toSun.y) * Mathf.Rad2Deg:0} degrees up");
                foreach ((Vector3 lit, Vector3 dark, float far) in edges)
                {
                    // The camera going across the edge, 2 degrees each way, in 80 pictures: the glare should come up once.
                    yield return HangAt(lit - Vector3.up * 0.6f, toSun);
                    costEye.enabled = false;
                    PathEye eye = gameObject.AddComponent<PathEye>();
                    float reach = far * Mathf.Tan(2f * Mathf.Deg2Rad);
                    for (int round = 0; round < 2; round++)
                    {
                        foreach ((string name, Action begin, Action end) in ways)
                        {
                            begin();
                            double[] bright = new double[80];
                            for (int i = -30; i < bright.Length; i++)
                            {
                                float across = Mathf.Lerp(-reach, reach, Mathf.Clamp01(i / (bright.Length - 1f)));
                                eye.Now = new Moment { Eye = lit + (lit - dark).normalized * across, Look = Quaternion.LookRotation(toSun), View = 100f };
                                yield return new WaitForEndOfFrame();
                                if (i >= 0)
                                {
                                    bright[i] = HowBright(seen, middle);
                                }
                            }
                            end();
                            int alone = Enumerable.Range(1, bright.Length - 2).Count(i => Math.Abs(bright[i] - (bright[i - 1] + bright[i + 1]) / 2.0) > 5.0);
                            Info($"{Map.CurrentPlace} glare, going past an edge {far:0} m off, {name}, round {round + 1}", $"brightness from {bright.Min():0.0} to {bright.Max():0.0}; {alone} pictures stick out by more than 5 of 255 from those before and after: "
                                + string.Join(" ", bright.Select(b => $"{b:0}")));
                        }
                    }
                    Destroy(eye);
                    foreach (float beside in AskedFor("glarestill") ? new[] { 0f, 0.5f, 1.5f } : new float[0])
                    {
                        Vector3 at = lit + (lit - dark).normalized * (far * Mathf.Tan(beside * Mathf.Deg2Rad)) - Vector3.up * 0.6f;
                        yield return HangAt(at, toSun);
                        foreach ((string name, Action begin, Action end) in ways)
                        {
                            begin();
                            yield return new WaitForSecondsRealtime(0.4f);
                            double[] bright = new double[60];
                            for (int i = 0; i < bright.Length; i++)
                            {
                                yield return new WaitForEndOfFrame();
                                bright[i] = HowBright(seen, middle);
                            }
                            end();
                            int jumps = Enumerable.Range(1, bright.Length - 1).Count(i => Math.Abs(bright[i] - bright[i - 1]) > 5.0);
                            Info($"{Map.CurrentPlace} glare, the sun {beside:0.0} degrees past an edge {far:0} m off, {name}", $"brightness {bright.Average():0.0}, from {bright.Min():0.0} to {bright.Max():0.0}; it jumps by more than 5 of 255 {jumps} times in {bright.Length} pictures: "
                                + string.Join(" ", bright.Take(24).Select(b => $"{b:0}")));
                        }
                        costEye.enabled = false;
                        LandFlight();
                    }
                    LandFlight();
                }
            }
        }
        finally
        {
            foreach (PathEye left in GetComponents<PathEye>())
            {
                Destroy(left);
            }
            noon = false;
            sky.timeOfDay = hour;
            FewLists.Off = false;
            StopCoroutine(care);
            LandFlight();
            Destroy(costEye);
            Destroy(seen);
            Destroy(middle);
            RealCalm(false);
            HeldWeather.Hold(false);
            Protect(false);
        }
    }

    /// <summary>How bright the middle of the picture is (0 to 255).</summary>
    private static double HowBright(RenderTexture seen, Texture2D middle)
    {
        ScreenCapture.CaptureScreenshotIntoRenderTexture(seen);
        RenderTexture.active = seen;
        middle.ReadPixels(new Rect((seen.width - middle.width) / 2, (seen.height - middle.height) / 2, middle.width, middle.height), 0, 0, false);
        RenderTexture.active = null;
        long all = 0;
        foreach (Color32 dot in middle.GetRawTextureData<Color32>())
        {
            all += dot.r + dot.g + dot.b;
        }
        return all / 3.0 / (middle.width * middle.height);
    }

    /// <summary>Pairs of points a few centimetres apart: from the one the sun is seen, from the other something solid is before it.</summary>
    private static List<(Vector3 lit, Vector3 dark, float far)> EdgesBeforeTheSun(Vector3 around, Vector3 toSun, int most)
    {
        int solid = HelperFunctions.terrainMapMask;
        System.Random dice = new System.Random(77);
        float Any(float from, float to) => from + (float)dice.NextDouble() * (to - from);
        List<(Vector3, Vector3, float)> found = new List<(Vector3, Vector3, float)>();
        for (int i = 0; i < 6000 && found.Count < most; i++)
        {
            Vector3 dark = around + new Vector3(Any(-40f, 40f), Any(0f, 14f), Any(-40f, 40f));
            Vector3 lit = dark + Quaternion.Euler(0f, Any(0f, 360f), 0f) * Vector3.forward * 1.5f;
            if (Physics.CheckSphere(dark, 1f, solid) || Physics.CheckSphere(lit, 1f, solid) || Physics.Linecast(dark, lit, solid) || !Physics.Raycast(dark, toSun, out RaycastHit hit, 400f, solid) || hit.distance < 12f
                || Physics.Raycast(lit, toSun, 400f, solid))
            {
                continue;
            }
            for (int step = 0; step < 7; step++)
            {
                Vector3 between = (dark + lit) / 2f;
                if (Physics.Raycast(between, toSun, 400f, solid))
                {
                    dark = between;
                }
                else
                {
                    lit = between;
                }
            }
            if (found.All(f => Vector3.Distance(f.Item1, lit) > 8f))
            {
                found.Add((lit, dark, hit.distance));
            }
        }
        return found;
    }

    private IEnumerator LedgesOf(string where, float bias, float wide)
    {
        Dictionary<LODGroup, Mesh> shapes = new Dictionary<LODGroup, Mesh>();
        foreach (Collider solid in FindObjectsByType<Collider>(FindObjectsSortMode.None).Where(c => !c.isTrigger && (HelperFunctions.terrainMapMask & 1 << c.gameObject.layer) != 0))
        {
            foreach (LODGroup models in SteadyRocks.ModelsOf(solid).Where(g => g != null && g.enabled))
            {
                shapes[models] = solid is MeshCollider mesh ? mesh.sharedMesh : null;
            }
        }
        List<Rock> rocks = shapes.Keys.Select(Rock.Of).ToList();
        KindsOfRocks(where, rocks, shapes);
        yield return null;
        System.Random dice = new System.Random(20261227);
        List<Ledge> ledges = LedgesAmong(rocks, 150, dice);
        float walk = SteadyRocks.WalkingView;
        string Shown(float view, float by)
        {
            int[] models = ledges.Select(l => l.Own.Model(l.Edge + Vector3.down * 1.2f + l.Back * 0.8f, view, by)).ToArray();
            return $"{models.Count(m => m == 0) * 100 / Mathf.Max(1, models.Length)}% the finest, {models.Count(m => m == 1) * 100 / Mathf.Max(1, models.Length)}% the second, {models.Count(m => m > 1) * 100 / Mathf.Max(1, models.Length)}% a coarser one";
        }

        Info($"{where}: the rock at a scout's hands, 1.2 m below its edge ({ledges.Count} ledges)", $"standing at {walk:0} degrees: {Shown(walk, 1f)}; climbing at {walk + wide:0}: {Shown(walk + wide, 1f)}; with PeakOptimizer's 0.6, standing: {Shown(walk, 0.6f)}; climbing: {Shown(walk + wide, 0.6f)}; "
            + $"at the game's usual 70 and 110 degrees, World Quality Medium: standing {Shown(70f, 0.85f)}; climbing {Shown(110f, 0.85f)}");

        // Real climbs, the likeliest first: where the wider view takes the finest model away. Once holding on all the way, once with a new grip five times a second.
        int done = 0;
        foreach (Ledge ledge in ledges.OrderByDescending(l => l.Own.Model(l.Edge, walk + wide, 0.6f)).ThenByDescending(l => l.Own.Size).Take(12))
        {
            List<Moment> climb = new List<Moment>(), fast = new List<Moment>();
            bool over = false, overFast = false;
            yield return ClimbOver(ledge, fast, true, got => overFast = got);
            if (overFast && fast.Count >= 60)
            {
                yield return ClimbOver(ledge, climb, false, got => over = got);
            }
            if (!over || climb.Count < 60)
            {
                Info($"{where}: a ledge given up", $"at ({ledge.Edge.x:0},{ledge.Edge.y:0},{ledge.Edge.z:0}), {(overFast ? "holding on" : "with new grips")}, {fast.Count} and {climb.Count} frames");
                continue;
            }
            done++;
            string name = $"{where} ledge {done}";
            ChangesOnTheWay(name + ", holding on", ledge, climb, bias, walk);
            ChangesOnTheWay(name + ", with new grips", ledge, fast, bias, walk);
            if (AskedFor("ledgelooks") && done == 1)
            {
                yield return SameClimbInPictures(name.Replace(' ', '-').ToLowerInvariant(), name, ledge, fast, true);
            }
            if (done == 2)
            {
                break;
            }
        }
        Check($"{where}: a scout has climbed over two ledges", done == 2, $"{done} of {ledges.Count} found");
    }

    private void KindsOfRocks(string where, List<Rock> rocks, Dictionary<LODGroup, Mesh> shapes)
    {
        string Kind(Rock r) => Regex.Replace(r.Group.name, @"[\s_]*(\(.*\)|\d+)\s*$", "");
        string Shapes(Rock r)
        {
            LOD[] models = r.Group.GetLODs();
            long Of(Mesh s) => Enumerable.Range(0, s.subMeshCount).Sum(k => (long)s.GetIndexCount(k)) / 3;
            long Triangles(LOD m) => m.renderers.Where(p => p != null).Select(ShapeOf).Where(s => s != null).Sum(Of);
            Mesh solid = shapes[r.Group];
            int same = Array.FindIndex(models, m => m.renderers.Any(p => p != null && solid != null && ShapeOf(p) == solid));
            return $"models from {string.Join("/", r.Heights.Select(h => $"{h * 100:0}%"))}, {string.Join("/", models.Select(m => Triangles(m)))} triangles, one stands on {(solid == null ? "a plain shape" : same < 0 ? $"a shape of its own ('{solid.name}', {Of(solid)})" : $"model {same + 1}")}";
        }

        Info($"{where}: solid things with several models", $"{rocks.Count}: " + string.Join("; ", rocks.GroupBy(Kind).OrderByDescending(g => g.Count()).Take(24)
            .Select(g => $"{g.Count()}x {g.Key} {g.Min(r => r.Size):0.0}-{g.Max(r => r.Size):0.0} m, {Shapes(g.First())}")));
    }

    /// <summary>
    /// Walls with an edge one can stand on above them, some metres of even wall below it and air before it. Looked for all over the part: from the open
    /// air beside its rocks.
    /// </summary>
    private static List<Ledge> LedgesAmong(List<Rock> rocks, int most, System.Random dice)
    {
        int solid = HelperFunctions.terrainMapMask;
        float Any(float from, float to) => from + (float)dice.NextDouble() * (to - from);
        List<Ledge> found = new List<Ledge>();
        List<Rock> big = rocks.Where(r => r.Size > 5f).ToList();
        for (int i = 0; big.Count > 0 && i < 30000 && found.Count < most; i++)
        {
            Rock rock = big[dice.Next(big.Count)];
            Vector3 out_ = Quaternion.Euler(0f, Any(0f, 360f), 0f) * Vector3.forward;
            Vector3 from = rock.Middle + out_ * (rock.Size / 2f + 3f) + Vector3.up * Any(-0.3f, 0.3f) * rock.Size;
            if (Physics.CheckSphere(from, 1f, solid) || !Physics.Raycast(from, -out_, out RaycastHit wall, rock.Size, solid) || Mathf.Abs(wall.normal.y) > 0.35f || Vector3.Dot(wall.normal, out_) < 0.6f || wall.collider.attachedRigidbody != null)
            {
                continue;
            }
            Vector3 back = Vector3.ProjectOnPlane(wall.normal, Vector3.up).normalized;
            Vector3 last = wall.point;
            bool edge = false;
            for (int step = 0; step < 40; step++)
            {
                Vector3 before = last + back * 0.9f + Vector3.up * 0.25f;
                if (Physics.CheckSphere(before, 0.25f, solid))
                {
                    break;
                }
                if (!Physics.Raycast(before, -back, out RaycastHit next, 1.8f, solid) || next.normal.y > 0.65f)
                {
                    edge = true;
                    break;
                }
                last = next.point;
            }
            Vector3 above = last - back * 0.7f + Vector3.up * 2.2f;
            if (!edge || Physics.CheckSphere(above, 0.4f, solid) || Physics.CheckSphere(last + back * 0.8f + Vector3.up * 1.6f, 0.4f, solid)
                || !Physics.Raycast(above, Vector3.down, out RaycastHit top, 3.2f, solid) || top.normal.y < 0.8f)
            {
                continue;
            }
            // Five metres down the same wall, and as far as ten.
            Vector3 low = last, five = last;
            int down = 0;
            for (; down < 20; down++)
            {
                Vector3 before = low + back * 0.9f + Vector3.down * 0.5f;
                if (Physics.CheckSphere(before, 0.3f, solid) || !Physics.Raycast(before, -back, out RaycastHit next, 1.7f, solid) || Mathf.Abs(next.normal.y) > 0.5f)
                {
                    break;
                }
                low = next.point;
                five = down == 9 ? low : five;
            }
            LODGroup own = Physics.Raycast(last + back * 0.9f + Vector3.down * 0.3f, -back, out RaycastHit held, 2f, solid) ? SteadyRocks.ModelsOf(held.collider).FirstOrDefault() : null;
            if (down < 10 || own == null || found.Any(l => Vector3.Distance(l.Edge, last) < 3f))
            {
                continue;
            }
            found.Add(new Ledge { Edge = new Vector3(last.x, top.point.y, last.z), Start = five, Far = low, Back = back, Own = Rock.Of(own) });
        }
        return found;
    }

    /// <summary>
    /// With the keys a player holds: up and the grabbing hand, looking at the edge, until the scout stands on top of it. Or the fast way: looking 30 degrees up, the
    /// hand let go 0.2 s after each grab and pressed again at once, which takes hold again higher up.
    /// </summary>
    private IEnumerator ClimbOver(Ledge ledge, List<Moment> into, bool fast, Action<bool> done)
    {
        Character local = Local;
        climbKeys = true;
        holdUp = holdDown = holdGrab = heldGrab = pressJump = false;
        yield return OnTheFace(fast ? ledge.Far : ledge.Start, ledge.Back);
        moments = into;
        int letGo = -1;
        float stood = 0f;
        bool over = false;
        for (float until = Time.time + 14f; Time.time < until;)
        {
            holdUp = true;
            bool above = local.Center.y > ledge.Edge.y + 0.3f;
            local.data.lookValues = HelperFunctions.DirectionToLook((-ledge.Back + Vector3.up * (above ? 0f : fast ? 0.577f : 0.45f)).normalized);
            if (!fast)
            {
                holdGrab = true;
            }
            else if (local.data.isClimbing && holdGrab && local.data.sinceStartClimb >= 0.2f)
            {
                holdGrab = false;
                letGo = Time.frameCount;
            }
            else if (!local.data.isClimbing && !holdGrab && Time.frameCount > letGo)
            {
                holdGrab = true;
            }
            if (local.data.currentStamina < 0.3f)
            {
                local.data.currentStamina = 0.9f;
            }
            if (above && local.data.isGrounded && !local.data.isClimbing)
            {
                stood += Time.deltaTime;
                if (stood > 0.7f)
                {
                    over = true;
                    break;
                }
            }
            yield return null;
        }
        moments = null;
        climbKeys = holdUp = holdGrab = false;
        local.refs.climbing.StopAnyClimbing();
        done(over);
    }

    /// <summary>The models of the rocks within 40 m of the ledge as the engine chooses them in every frame of the climb: in the game, with PeakOptimizer, with the mod.</summary>
    private void ChangesOnTheWay(string name, Ledge ledge, List<Moment> climb, float bias, float walk)
    {
        List<Rock> near = RocksAround(ledge.Edge, 40f);
        Plane[] planes = new Plane[6];
        float half = MainCamera.instance.cam.aspect;
        bool[][] inView = climb.Select(m =>
        {
            Matrix4x4 seen = Matrix4x4.Perspective(m.View, half, 0.05f, 500f) * Matrix4x4.Scale(new Vector3(1f, 1f, -1f)) * Matrix4x4.TRS(m.Eye, m.Look, Vector3.one).inverse;
            GeometryUtility.CalculateFrustumPlanes(seen, planes);
            return near.Select(r => GeometryUtility.TestPlanesAABB(planes, r.Bounds)).ToArray();
        }).ToArray();
        string Along(Func<Moment, float> view, float by, bool nearFine)
        {
            int changes = 0, most = 0, ownChanges = 0, ownFine = 0;
            List<(string who, int times)> often = new List<(string, int)>();
            for (int r = 0; r < near.Count; r++)
            {
                bool own = near[r].Group == ledge.Own.Group;
                int last = -1, times = 0;
                for (int i = 0; i < climb.Count; i++)
                {
                    int model = nearFine && Vector3.Distance(near[r].Bounds.ClosestPoint(climb[i].Eye), climb[i].Eye) <= SteadyRocks.Near ? 0 : near[r].Model(climb[i].Eye, view(climb[i]), by);
                    ownFine += own && model == 0 ? 1 : 0;
                    times += last >= 0 && model != last && inView[i][r] ? 1 : 0;
                    last = model;
                }
                changes += times;
                most = Mathf.Max(most, times);
                ownChanges = own ? times : ownChanges;
            }
            return $"{changes} changes in view ({changes / Mathf.Max(0.1f, climb[climb.Count - 1].At - climb[0].At):0.0} a second), at most {most} of one rock; the one held on to: {ownChanges} changes, its finest model {ownFine * 100 / climb.Count}% of the time";
        }

        // (How the view goes, a word for every fifth of a second.)
        List<string> views = new List<string>();
        for (float at = climb[0].At; at < climb[climb.Count - 1].At; at += 0.2f)
        {
            Moment m = climb.First(c => c.At >= at);
            views.Add($"{m.View:0}{(m.Climbing ? "" : "-")}");
        }
        int grabs = Enumerable.Range(1, climb.Count - 1).Count(i => climb[i].Climbing && !climb[i - 1].Climbing), lets = Enumerable.Range(1, climb.Count - 1).Count(i => !climb[i].Climbing && climb[i - 1].Climbing);
        Info($"{name}: the climb", $"up to ({ledge.Edge.x:0},{ledge.Edge.y:0},{ledge.Edge.z:0}) on '{ledge.Own.Group.name}' ({ledge.Own.Size:0} m, models from {string.Join("/", ledge.Own.Heights.Select(h => $"{h * 100:0}%"))}), {climb[climb.Count - 1].At - climb[0].At:0.0} s, {climb.Count} frames; "
            + $"let go {lets} times, grabbed again {grabs} times; the view every 0.2 s (- not holding on): {string.Join(" ", views)}");
        Info($"{name}: the {near.Count} rocks within 40 m", $"in the game, World Quality High: {Along(m => m.View, 1f, false)} || with PeakOptimizer: {Along(m => m.View, 0.6f, false)} || by the walking view alone: {Along(m => Mathf.Min(m.View, walk), 0.6f, false)} || with the mod: {Along(m => Mathf.Min(m.View, walk), 0.6f, true)}");
    }

    private static readonly string[] OcclusionParts = { "AoMaxDistance", "AoDistanceFalloff", "Resolution", "Quality" };

    /// <summary>The ambient occlusion's settings as the game ships them, noted before PeakOptimizer puts its own in; and what is there now.</summary>
    private static object[] gamesOcclusion, theirOcclusion;

    private static VolumeComponent OcclusionOf(PostHandler post) =>
        post.volume == null || post.volume.sharedProfile == null ? null : post.volume.sharedProfile.components.FirstOrDefault(c => c != null && c.GetType().Name == "HBAO");

    private static object[] OcclusionNow(VolumeComponent ao) => OcclusionParts.Select(n => AccessTools.Method(ao.GetType(), "Get" + n).Invoke(ao, null)).ToArray();

    private static void NoteOcclusion(PostHandler __instance)
    {
        if (gamesOcclusion == null && OcclusionOf(__instance) is VolumeComponent ao)
        {
            gamesOcclusion = OcclusionNow(ao);
        }
    }

    private static void Occlusion(object[] by)
    {
        foreach (VolumeComponent ao in FindObjectsByType<PostHandler>(FindObjectsSortMode.None).Select(OcclusionOf).Where(ao => ao != null && by != null))
        {
            for (int i = 0; i < OcclusionParts.Length; i++)
            {
                AccessTools.Method(ao.GetType(), "Set" + OcclusionParts[i]).Invoke(ao, new[] { by[i] });
            }
        }
    }

    private const int SeenWide = 960, SeenHigh = 540, SeenFrames = 100;
    private const float SeenStep = 1f / 40f;

    /// <summary>
    /// The end of the climb once more, the camera where it was and as wide as it was, 40 pictures for each second of the game: with everything at its finest
    /// model, twice, and then as in the game and with the mod. How much of the middle of the picture is another than with the finest models, and how
    /// often that jumps from one picture to the next.
    /// </summary>
    private IEnumerator SameClimbInPictures(string file, string name, Ledge ledge, List<Moment> climb, bool save)
    {
        // The last moments: the last grips, over the edge, and on top.
        float from = Mathf.Max(climb[climb.Count - 1].At - SeenFrames * SeenStep, climb[0].At);
        Moment[] path = Enumerable.Range(0, SeenFrames).Select(i => climb.LastOrDefault(m => m.At <= from + i * SeenStep) ?? climb[0]).ToArray();
        yield return HangAt(climb[0].Eye + ledge.Back * 9f, -ledge.Back);
        costEye.enabled = false;
        PathEye eye = gameObject.AddComponent<PathEye>();
        RenderTexture seen = new RenderTexture(UnityEngine.Screen.width, UnityEngine.Screen.height, 0, RenderTextureFormat.ARGB32);
        Texture2D middle = new Texture2D(SeenWide, SeenHigh, TextureFormat.RGBA32, false);
        Color32[][] finest = Enumerable.Range(0, SeenFrames).Select(_ => new Color32[SeenWide * SeenHigh]).ToArray();
        Color32[] now = new Color32[SeenWide * SeenHigh];
        float bias = QualitySettings.lodBias;

        IEnumerator Play(Action<int> got, int first = 0, int last = SeenFrames - 1)
        {
            eye.Now = path[Mathf.Max(0, first - 20)];
            Time.captureDeltaTime = 0f;
            yield return new WaitForSecondsRealtime(0.8f);
            Time.captureDeltaTime = SeenStep;
            for (int i = Mathf.Max(0, first - 20); i <= last; i++)
            {
                eye.Now = path[i];
                yield return new WaitForEndOfFrame();
                if (i >= first)
                {
                    ScreenCapture.CaptureScreenshotIntoRenderTexture(seen);
                    RenderTexture.active = seen;
                    middle.ReadPixels(new Rect((seen.width - SeenWide) / 2, (seen.height - SeenHigh) / 2, SeenWide, SeenHigh), 0, 0, false);
                    RenderTexture.active = null;
                    middle.GetRawTextureData<Color32>().CopyTo(now);
                    got(i);
                }
            }
            Time.captureDeltaTime = 0f;
        }

        void As(float by, bool blended, bool off, bool nearOff, object[] occlusion)
        {
            QualitySettings.lodBias = by;
            ManyAtOnce.Off = blended;
            SteadyRocks.Off = off;
            SteadyRocks.NearOff = nearOff;
            Occlusion(occlusion);
        }
        PostHandler shown = FindObjectsByType<PostHandler>(FindObjectsSortMode.None).FirstOrDefault(p => OcclusionOf(p) != null);
        if (theirOcclusion == null && shown != null)
        {
            theirOcclusion = OcclusionNow(OcclusionOf(shown));
            Info("ledges: the ambient occlusion", $"{string.Join(", ", OcclusionParts)}: the game's {(gamesOcclusion == null ? "unknown" : string.Join(", ", gamesOcclusion))}; now {string.Join(", ", theirOcclusion)}");
        }
        object[] own = gamesOcclusion ?? theirOcclusion;
        (string name, string file, Action begin)[] ways =
        {
            ("the finest models again", null, () => As(1000f, false, true, false, own)),
            ("the finest models, PeakOptimizer's ambient occlusion", "shade", () => As(1000f, false, true, false, theirOcclusion)),
            ("in the game, World Quality High", "game", () => As(1f, true, true, false, own)),
            ("with PeakOptimizer, as in 1.7.0", "170", () => As(0.6f, true, true, false, theirOcclusion)),
            ("with PeakOptimizer, as in 1.7.1", "171", () => As(0.6f, false, true, false, theirOcclusion)),
            ("with PeakOptimizer and only the walking view", null, () => As(0.6f, false, false, true, theirOcclusion)),
            ("with PeakOptimizer and the mod", "mod", () => As(0.6f, false, false, false, theirOcclusion)),
            ("without PeakOptimizer, with the mod", null, () => As(1f, false, false, false, own)),
        };
        try
        {
            ways[0].begin();
            yield return new WaitForSecondsRealtime(2f);
            yield return Play(i => now.CopyTo(finest[i], 0));
            int worst = -1;
            foreach ((string way, string short_, Action begin) in ways)
            {
                begin();
                yield return new WaitForSecondsRealtime(1f);
                double[] other = new double[SeenFrames], steps = new double[SeenFrames];
                Color32[] before = new Color32[now.Length];
                yield return Play(i =>
                {
                    other[i] = Other(now, finest[i]);
                    steps[i] = i == 0 ? 0.0 : Step(now, before);
                    now.CopyTo(before, 0);
                });
                double[] jumps = Enumerable.Range(1, SeenFrames - 1).Select(i => Math.Abs(other[i] - other[i - 1])).ToArray();
                Info($"{name}: {way}", $"other than with the finest models: {other.Average():0.0}% of the picture, at most {other.Max():0.0}%; it jumps by more than 1% {jumps.Count(j => j > 1.0)} times, all changes together {jumps.Sum():0}%; from one picture to the next each dot changes by {steps.Skip(1).Average():0.000} of 255, at most {steps.Max():0.00}; every fourth picture: {string.Join(" ", other.Where((_, i) => i % 4 == 0).Select(o => $"{o:0.0}"))}");
                if (short_ == "170")
                {
                    worst = Array.IndexOf(jumps, jumps.Max()) + 1;
                }
            }
            if (save)
            {
                int first = Mathf.Clamp(worst - 2, 0, SeenFrames - 6);
                for (int i = first; i < first + 6; i++)
                {
                    SaveMiddle($"{file}-finest-{i:00}", finest[i]);
                }
                foreach ((string way, string short_, Action begin) in ways.Where(w => w.file != null))
                {
                    begin();
                    yield return new WaitForSecondsRealtime(1f);
                    yield return Play(i => SaveMiddle($"{file}-{short_}-{i:00}", now), first, first + 5);
                }
            }
        }
        finally
        {
            Time.captureDeltaTime = 0f;
            QualitySettings.lodBias = bias;
            SteadyRocks.Off = SteadyRocks.NearOff = ManyAtOnce.Off = false;
            Occlusion(theirOcclusion);
            Destroy(eye);
            Destroy(seen);
            Destroy(middle);
            LandFlight();
        }
        yield return new WaitForSecondsRealtime(1f);
    }

    /// <summary>By how much (of 255) a dot differs from the one in the other picture, all of them together.</summary>
    private static double Step(Color32[] one, Color32[] other)
    {
        long all = 0;
        for (int i = 0; i < one.Length; i++)
        {
            all += Math.Abs(one[i].r - other[i].r) + Math.Abs(one[i].g - other[i].g) + Math.Abs(one[i].b - other[i].b);
        }
        return all / 3.0 / one.Length;
    }

    /// <summary>How much of a picture (%) is plainly another than in the other one.</summary>
    private static double Other(Color32[] one, Color32[] other)
    {
        int plain = 0;
        for (int i = 0; i < one.Length; i++)
        {
            if (Math.Abs(one[i].r - other[i].r) > 16 || Math.Abs(one[i].g - other[i].g) > 16 || Math.Abs(one[i].b - other[i].b) > 16)
            {
                plain++;
            }
        }
        return plain * 100.0 / one.Length;
    }

    private void SaveMiddle(string name, Color32[] dots)
    {
        int wide = shotWide, high = shotHigh;
        (shotWide, shotHigh) = (SeenWide, SeenHigh);
        // (A picture fetched this way stands on its head.)
        Color32[] upright = new Color32[dots.Length];
        for (int y = 0; y < SeenHigh; y++)
        {
            Array.Copy(dots, y * SeenWide, upright, (SystemInfo.graphicsUVStartsAtTop ? SeenHigh - 1 - y : y) * SeenWide, SeenWide);
        }
        SavePicture(name, upright);
        (shotWide, shotHigh) = (wide, high);
    }
}
