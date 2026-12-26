using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using BepInEx;
using HarmonyLib;
using UltimateAscent.Core;
using UltimateAscent.Features;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.RenderGraphModule;
using UnityEngine.Rendering.Universal;
using Zorro.Core;
using Object = UnityEngine.Object;

namespace UltimateAscent.SmokeTest;

/// <summary>The steps a picture is made in, as the engine has them in its list, of one frame.</summary>
[HarmonyPatch]
internal static class GraphSteps
{
    /// <summary>Empty: the next frame's go in here.</summary>
    internal static List<string> Wanted;

    private static MethodBase TargetMethod() => AccessTools.Method(typeof(RenderGraph), "EndRecordingAndExecute");

    private static void Prefix(RenderGraph __instance)
    {
        if (Wanted == null || Wanted.Count > 0)
        {
            return;
        }
        foreach (object step in (IEnumerable)AccessTools.Field(typeof(RenderGraph), "m_RenderPasses").GetValue(__instance))
        {
            Wanted.Add((string)AccessTools.Property(step.GetType(), "name").GetValue(step));
        }
    }
}

/// <summary>The steps of the drawing that are left out for changing nothing: that they change nothing, dot by dot, and what they took.</summary>
internal sealed partial class Runner
{
    private int shotWide, shotHigh;

    private IEnumerator Shoot(Action<Color32[]> into)
    {
        yield return new WaitForEndOfFrame();
        Texture2D picture = ScreenCapture.CaptureScreenshotAsTexture();
        shotWide = picture.width;
        shotHigh = picture.height;
        into(picture.GetPixels32());
        Destroy(picture);
    }

    private static (int dots, int plain, int most, double mean) Differ(Color32[] one, Color32[] other)
    {
        int dots = 0, plain = 0, most = 0;
        long sum = 0;
        for (int i = 0; i < one.Length; i++)
        {
            int r = Math.Abs(one[i].r - other[i].r), g = Math.Abs(one[i].g - other[i].g), b = Math.Abs(one[i].b - other[i].b), off = Math.Max(r, Math.Max(g, b));
            dots += off > 0 ? 1 : 0;
            plain += off > 2 ? 1 : 0;
            most = Math.Max(most, off);
            sum += r + g + b;
        }
        return (dots, plain, most, sum / (3.0 * one.Length));
    }

    /// <summary>
    /// The same but for the rounding: what is drawn with others of its kind is worked out by another program of the same look, and here and
    /// there a dot on an edge falls to the other side of it. One dot in two thousand may be another one by more than 2 of 255.
    /// </summary>
    private bool SameButForRounding((int dots, int plain, int most, double mean) off) => off.plain <= shotWide * shotHigh / 2000 && off.mean < 0.01;

    private static string Told((int dots, int plain, int most, double mean) off) => $"{off.dots} dots differ, {off.plain} by more than 2 of 255, at most by {off.most}, {off.mean:0.00000} on average";

    private void SavePicture(string name, Color32[] dots)
    {
        Texture2D picture = new Texture2D(shotWide, shotHigh, TextureFormat.RGBA32, false);
        for (int i = 0; i < dots.Length; i++)
        {
            dots[i].a = 255;
        }
        picture.SetPixels32(dots);
        picture.Apply();
        File.WriteAllBytes(Path.Combine(Paths.BepInExRootPath, "UltimateAscent.SmokeTest." + name + ".png"), picture.EncodeToPNG());
        Destroy(picture);
        Info("screenshot", "UltimateAscent.SmokeTest." + name + ".png");
    }

    private static Color32[] Apart(Color32[] one, Color32[] other)
    {
        Color32[] apart = new Color32[one.Length];
        byte Off(byte a, byte b) => (byte)Mathf.Clamp(128 + (a - b) * 16, 0, 255);
        for (int i = 0; i < one.Length; i++)
        {
            apart[i] = new Color32(Off(one[i].r, other[i].r), Off(one[i].g, other[i].g), Off(one[i].b, other[i].b), 255);
        }
        return apart;
    }

    /// <summary>Everything about the picture as in the game, or these parts of it only.</summary>
    private static void LeanAs(bool off, bool haze = false, bool scary = false, bool decals = false)
    {
        LeanPicture.Off = off;
        LeanPicture.HazeOff = haze;
        LeanPicture.ScaryOff = scary;
        LeanPicture.DecalsOff = decals;
    }

    /// <summary>Each part alone left out (everything else as in the game), and all of it.</summary>
    private static readonly (string name, Action begin)[] LeanParts =
    {
        ("all of it left out", () => LeanAs(false)),
        ("the haze left out", () => LeanAs(false, scary: true, decals: true)),
        ("the noise left out", () => LeanAs(false, haze: true, decals: true)),
        ("the decals left out", () => LeanAs(false, haze: true, scary: true)),
    };

    private static IEnumerator FramesPass(int count)
    {
        for (int i = 0; i < count; i++)
        {
            yield return null;
        }
    }

    /// <summary>
    /// With the world standing still and every picture made by itself (no smoothing over time), at full size: as in the game, with one
    /// part left out, as in the game again. Whatever differs with the part and not between the two others is its doing.
    /// </summary>
    private IEnumerator SamePicture(string where) => Frozen(where, LeanParts, () => LeanAs(true), "lean", true);

    private IEnumerator Frozen(string where, (string name, Action begin)[] parts, Action asTheGame, string files, bool mustBeSame, int settle = 6, bool rounding = false)
    {
        UniversalRenderPipelineAsset asset = Pipeline;
        UniversalAdditionalCameraData extra = MainCamera.instance.cam.GetUniversalAdditionalCameraData();
        AntialiasingMode smoothing = extra.antialiasing;
        UpscalingFilterSelection filter = asset.upscalingFilter;
        float scale = asset.renderScale, pace = Time.timeScale;
        bool dither = extra.dithering;
        Time.timeScale = 0f;
        extra.antialiasing = AntialiasingMode.None;
        extra.dithering = false;
        asset.upscalingFilter = UpscalingFilterSelection.Linear;
        asset.renderScale = 1f;
        try
        {
            asTheGame();
            yield return FramesPass(20);
            Color32[] before = null, with = null, after = null;
            yield return Shoot(s => before = s);
            foreach ((string name, Action begin) in parts)
            {
                begin();
                yield return FramesPass(settle);
                yield return Shoot(s => with = s);
                asTheGame();
                yield return FramesPass(settle);
                yield return Shoot(s => after = s);
                var own = Differ(before, after);
                var off = Differ(before, with);
                var offAfter = Differ(after, with);
                (int dots, int plain, int most, double mean) least = off.mean <= offAfter.mean ? off : offAfter;
                bool same = least.dots <= Mathf.Max(20, own.dots * 2) && least.most <= Mathf.Max(1, own.most) || rounding && SameButForRounding(least);
                string told = $"{Told(least)}; the game's own from picture to picture: {Told(own)}; {shotWide} x {shotHigh} dots";
                if (mustBeSame)
                {
                    Check($"{where}: the picture is the same with {name}", same, told);
                }
                else
                {
                    Info($"{where}: the picture with {name}", (same ? "the same: " : "another: ") + told);
                }
                if (name == parts[0].name || !same)
                {
                    string file = $"{files}-{where.Replace(' ', '-')}-{Array.FindIndex(parts, p => p.name == name)}";
                    SavePicture(file + "-is", after);
                    SavePicture(file + "-left-out", with);
                    SavePicture(file + "-apart", Apart(after, with));
                }
                before = after;
            }
        }
        finally
        {
            asTheGame();
            LeanAs(false);
            asset.renderScale = scale;
            asset.upscalingFilter = filter;
            extra.dithering = dither;
            extra.antialiasing = smoothing;
            Time.timeScale = pace;
        }
        yield return new WaitForSecondsRealtime(1f);
    }

    /// <summary>What the steps go by here, what is in the engine's list, and whatever could be drawn differently without the surfaces' directions.</summary>
    private IEnumerator WhatTheStepsDo(string where)
    {
        DayNightManager sky = DayNightManager.instance;
        string Profile(DayNightProfile of) => of == null ? "none" : of.name;
        List<Material> full = new List<Material>();
        foreach (ScriptableRendererFeature feature in DrawFeatures())
        {
            if (feature is FullScreenPassRendererFeature step && step.isActive && step.passMaterial != null)
            {
                full.Add(step.passMaterial);
            }
        }
        DecalProjector[] decals = FindObjectsByType<DecalProjector>(FindObjectsSortMode.None);
        Info($"lean: {where}: goes by", $"haze {Shader.GetGlobalFloat("_GlobalHazeAmount")}, {string.Join(", ", full.Select(m => $"'{m.name}' ({m.shader.name}) strength {(m.HasFloat("_Strength") ? m.GetFloat("_Strength").ToString() : "-")}"))}; "
            + $"{decals.Length} decals on, in view {LeanPicture.DecalsInView}; time of day {sky.timeOfDay:0.0}, sky '{Profile(sky.currentProfile)}' to '{Profile(sky.newProfile)}'");
        foreach ((string name, Action begin) in new (string, Action)[] { ("as in the game", () => LeanAs(true)), ("left out", () => LeanAs(false)) })
        {
            begin();
            yield return FramesPass(3);
            GraphSteps.Wanted = new List<string>();
            yield return FramesPass(2);
            Info($"lean: {where}: the steps, {name}", $"{GraphSteps.Wanted.Count}: {string.Join(" | ", GraphSteps.Wanted)}");
            GraphSteps.Wanted = null;
        }
        LeanAs(false);
        ShaderTagId mode = new ShaderTagId("LightMode");
        Dictionary<Shader, HashSet<string>> passes = new Dictionary<Shader, HashSet<string>>();
        HashSet<string> Passes(Shader shader)
        {
            if (!passes.TryGetValue(shader, out HashSet<string> known))
            {
                passes[shader] = known = new HashSet<string>();
                for (int s = 0; s < shader.subshaderCount; s++)
                {
                    for (int p = 0; p < shader.GetPassCountInSubshader(s); p++)
                    {
                        known.Add(shader.FindPassTagValue(s, p, mode).name);
                    }
                }
            }
            return known;
        }

        bool Has(Material look, params string[] names) => names.Any(n => Passes(look.shader).Contains(n) && look.GetShaderPassEnabled(n));
        Dictionary<string, int> odd = new Dictionary<string, int>(), layers = new Dictionary<string, int>(), decalMeshes = new Dictionary<string, int>();
        void Count(Dictionary<string, int> into, string key)
        {
            into.TryGetValue(key, out int before);
            into[key] = before + 1;
        }

        int things = 0;
        foreach (Renderer renderer in FindObjectsByType<Renderer>(FindObjectsInactive.Include, FindObjectsSortMode.None))
        {
            things++;
            if (renderer.gameObject.layer is 14 or 16)
            {
                Count(layers, $"{renderer.gameObject.layer} '{LayerMask.LayerToName(renderer.gameObject.layer)}': {MoveWatch.Owner(renderer.transform)}");
            }
            foreach (Material look in renderer.sharedMaterials)
            {
                if (look == null || look.shader == null)
                {
                    continue;
                }
                if (Has(look, "DBufferMesh", "DecalMeshForwardEmissive"))
                {
                    Count(decalMeshes, $"'{look.name}' of {MoveWatch.Owner(renderer.transform)}");
                }
                bool depth = Has(look, "DepthOnly"), directions = Has(look, "DepthNormals", "DepthNormalsOnly");
                if (look.renderQueue <= 2500 && depth != directions)
                {
                    Count(odd, $"'{look.name}' ({look.shader.name}), {(depth ? "only depth" : "only with directions")}, of {MoveWatch.Owner(renderer.transform)}");
                }
            }
        }
        string Most(Dictionary<string, int> of) => of.Count == 0 ? "none" : string.Join("; ", of.OrderByDescending(o => o.Value).Take(14).Select(o => $"{o.Value}x {o.Key}"));
        Check($"{where}: every solid look is drawn for its depth with and without its directions, and no mesh is a decal", odd.Count == 0 && decalMeshes.Count == 0, $"{things} things; {Most(odd)}; decals: {Most(decalMeshes)}");
        Info($"lean: {where}: on the layers 14 and 16", Most(layers));
    }

    private static List<(string name, Action begin, Action end)> LeanWays() => new List<(string, Action, Action)>
    {
        ("as it is", null, null),
        ("all of it as in the game", () => LeanAs(true), () => LeanAs(false)),
    };

    /// <summary>
    /// "-Only spottrials,&lt;words&gt;" (maps 142 and 143): at the dearest spot of three parts of the mountain, whichever is asked for with it:
    /// <list type="bullet">
    /// <item>leanpicture: the picture dot by dot with each step of the drawing left out that should change nothing, and what each takes, as
    /// played and at full size;</item>
    /// <item>drawnews: what the engine's drawer has to take in anew in every frame and who has it do so, what the picture takes on the main
    /// thread, which looks are copies of others, what is drawn though the mountain hides it, and what each kind of moving thing takes;</item>
    /// <item>samebefore: what it takes to tell the engine anew what is as it was;</item>
    /// <item>stepnews: what a step of the physics and the sounds go on;</item>
    /// <item>picturetakes: what the picture takes on the main thread, step by step;</item>
    /// <item>behindrock: what the picture takes without all that stands right behind something solid;</item>
    /// <item>bigtrees: what moves in the mountain's one big tree of objects, and what it takes;</item>
    /// <item>whodraws: which things the engine's drawer took over to draw many at once, and what keeps the others out of it;</item>
    /// <item>manyatonce: the rocks and plants drawn by their kinds: the picture dot by dot, standing and on the way, and what it brings;</item>
    /// <item>lookround: the leaner picture dot by dot from many places;</item>
    /// <item>othercameras: what the game's other cameras draw, the plain way and as in the game;</item>
    /// <item>part1, part2, part3: only there.</item>
    /// </list>
    /// </summary>
    private IEnumerator SpotTrials()
    {
        MapHandler map = Singleton<MapHandler>.Instance;
        Harmony watch = new Harmony("ultimateascent.smoketest.spottrials");
        watch.CreateClassProcessor(typeof(GraphSteps)).Patch();
        if (AskedFor("drawnews"))
        {
            foreach (Type patch in new[] { typeof(WhoMoves), typeof(DrawerNews), typeof(DrawerMoves), typeof(DrawerClock), typeof(WhoChanges), typeof(PictureClock), typeof(CullClock) })
            {
                watch.CreateClassProcessor(patch).Patch();
            }
        }
        else if (AskedFor("picturetakes"))
        {
            watch.CreateClassProcessor(typeof(PictureClock)).Patch();
            watch.CreateClassProcessor(typeof(CullClock)).Patch();
        }
        if (AskedFor("samebefore"))
        {
            watch.CreateClassProcessor(typeof(Stings)).Patch();
        }
        if (AskedFor("graphicswait"))
        {
            watch.CreateClassProcessor(typeof(PlainSteps)).Patch();
        }
        yield return BeginBook();
        HeldWeather.Hold(true);
        costEye = gameObject.AddComponent<FixedEye>();
        costEye.enabled = false;
        turnCounters = true;
        if (AskedFor("leanpicture"))
        {
            HazeOfTheSkies();
        }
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
                if (!DearSpots.TryGetValue(place, out (Vector3 at, Vector3 along)[] spots) || AskedFor("arrival"))
                {
                    // (The beach, the Kiln, the Citadel, the summit, or another map than the two: a little above where the scout got there.)
                    spots = new[] { (Local.Center + Vector3.up * 5f, Vector3.forward) };
                }
                if (AskedFor("bigtrees"))
                {
                    OwnTreesFollow($"as the scout gets to {place}");
                }
                string where = $"{place} 1";
                yield return HangAt(spots[0].at, spots[0].along);
                yield return new WaitForSeconds(3f);
                if (AskedFor("leanpicture"))
                {
                    yield return WhatTheStepsDo(where);
                    yield return SamePicture(where);
                    if (place != Place.Mesa)
                    {
                        yield return NoShimmer(where);
                    }
                    yield return InTurns($"{where}, the picture's steps", LeanWays(), 10, 0.3f, 0.6f);
                    yield return AtFullSize(() => InTurns($"{where}, the picture's steps at full size", LeanWays(), 8, 0.3f, 0.6f));
                }
                if (AskedFor("drawnews"))
                {
                    WhoMoves.Told.Clear();
                    yield return WhatIsNew(where);
                    yield return WhoDoesThat(where);
                    yield return WhatThePictureTakes(where);
                    WhatIsShared(where);
                    yield return InTurns($"{where}, behind rock", WithoutTheHidden(WhatIsHidden(where)), 8, 0.6f, 0.8f);
                    yield return InTurns($"{where}, drawn together", TogetherWays(), 8, 0.6f, 0.6f);
                    yield return InTurns($"{where}, kinds of things", KindsNotDrawn(), 6, 0.3f, 0.6f);
                    yield return InTurns($"{where}, scripts", ScriptWays(), 8, 0.3f, 0.6f);
                }
                if (AskedFor("samebefore"))
                {
                    yield return InTurns($"{where}, told anew", SameWays(), 10, 0.3f, 0.6f);
                    SameAs(false);
                    yield return new WaitForSeconds(0.5f);
                    if (part == 1 && place != Place.Roots)
                    {
                        yield return PlantsSting(where);
                        yield return HangAt(spots[0].at, spots[0].along);
                    }
                }
                if (AskedFor("stepnews"))
                {
                    yield return InTurns($"{where}, physics and sounds", StepWays(where), 8, 0.3f, 0.6f);
                    if (!AskedFor("drawnews"))
                    {
                        yield return SolidsThatMove(where);
                    }
                    yield return InTurns($"{where}, physics, the big parts", BigPartsOfAStep(), 6, 0.5f, 0.6f);
                }
                if (AskedFor("picturetakes") && !AskedFor("drawnews"))
                {
                    yield return WhatThePictureTakes(where);
                }
                if (AskedFor("wholegain"))
                {
                    RealCalm(true);
                    yield return new WaitForSeconds(2f);
                    CloudBytes(where);
                    yield return InTurns($"{where}, the savings", WholeWays(), 8, 0.6f, 0.6f);
                    yield return InTurns($"{where}, what lies about", RestWays(), 8, 1.8f, 0.6f);
                    yield return WorkedOutInTurns(where);
                    RealCalm(false);
                }
                if (AskedFor("silentloops"))
                {
                    yield return EveryLoopHeard(where, For(5f));
                }
                if (AskedFor("behindrock"))
                {
                    yield return InTurns($"{where}, behind rock", WithoutTheHidden(WhatIsHidden(where)), 8, 0.6f, 0.8f);
                }
                if (AskedFor("bigtrees"))
                {
                    yield return BigTrees(where);
                }
                if (AskedFor("cloudkinds"))
                {
                    yield return CloudsByKinds(where);
                }
                if (AskedFor("steamcost"))
                {
                    yield return GeysersAtRest(where);
                }
                if (AskedFor("ribbons"))
                {
                    yield return RibbonsLook(where);
                }
                if (AskedFor("graphicswait"))
                {
                    yield return GraphicsWait(where);
                }
                if (AskedFor("owntrees"))
                {
                    yield return SameFrom(where, ThingsToLookAt(spots[0].at), game => OwnTrees.Off = FewLists.Off = game,
                        "the picture with what moves hanging by itself and every step drawn the plain way", 5, true);
                    yield return HangAt(spots[0].at, spots[0].along);
                }
                if (AskedFor("soundcost"))
                {
                    SoundsThatPlay(where);
                    yield return InTurns($"{where}, the sounds", SoundWays(_ => true), 8, 0.5f, 0.8f);
                }
                if (AskedFor("othercameras"))
                {
                    if (MirageManager.instance != null)
                    {
                        MirageManager.instance.sampleCamera();
                    }
                    SameInEachCamera(where);
                    yield return SameOnTheScreen(where);
                }
                if (AskedFor("holdstill"))
                {
                    RealCalm(true);
                    yield return new WaitForSeconds(2f);
                    yield return HoldStill(where);
                    RealCalm(false);
                }
                if (AskedFor("atrest"))
                {
                    yield return RestIsHarmless(where, spots[0].at, spots[0].along);
                }
                if (AskedFor("whodraws"))
                {
                    WhoIsDrawnTogether(where);
                    yield return WhyAlone(where);
                    yield return HangAt(spots[0].at, spots[0].along);
                }
                if (AskedFor("manyatonce"))
                {
                    yield return ManyDrawnAtOnce(where, spots[0].at, spots[0].along);
                    yield return HangAt(spots[0].at, spots[0].along);
                }
                if (AskedFor("lookround"))
                {
                    yield return SameFrom(where, ThingsToLookAt(spots[0].at));
                }
            }
        }
        finally
        {
            turnCounters = false;
            LeanAs(false);
            SameAs(false);
            DrawerNews.On = false;
            watch.UnpatchSelf();
            costEye.enabled = false;
            Destroy(costEye);
            HeldWeather.Hold(false);
            LandFlight();
            EndBook("spots.");
        }
    }

    /// <summary>Where and when the game's skies have the air shimmer.</summary>
    private void HazeOfTheSkies()
    {
        foreach (DayNightProfile profile in Resources.FindObjectsOfTypeAll<DayNightProfile>())
        {
            string held = string.Join(", ", (profile.globalShaderFloats ?? new ShaderParameters[0]).Where(f => f.parameter == DayNightManager.ShaderParams.AirDistortion).Select(f => f.paramValue.ToString()));
            string turning = string.Join(", ", (profile.animatedGlobalShaderFloats ?? new AnimatedShaderParameters[0]).Where(f => f.parameter == DayNightManager.ShaderParams.AirDistortion)
                .Select(f => string.Join("/", Enumerable.Range(0, 9).Select(i => f.paramValue.Evaluate(i / 8f).ToString("0.##")))));
            if (held.Length + turning.Length > 0)
            {
                Info($"lean: haze in the sky '{profile.name}'", $"always {(held.Length > 0 ? held : "-")}, through the day {(turning.Length > 0 ? turning : "-")}");
            }
        }
    }

    /// <summary>
    /// The shimmer isn't drawn any more below a hundredth of its strength: what that would have moved in the picture. (Not in the Mesa, whose
    /// sky sets it in every frame.)
    /// </summary>
    private IEnumerator NoShimmer(string where)
    {
        float usual = Shader.GetGlobalFloat("_GlobalHazeAmount");
        foreach (float strength in new[] { LeanPicture.NoShimmer * 0.99f, LeanPicture.NoShimmer * 0.4f, 1f })
        {
            Shader.SetGlobalFloat("_GlobalHazeAmount", strength);
            yield return Frozen(where, new (string, Action)[] { ($"a shimmer of {strength:0.0000} left out", () => Shader.SetGlobalFloat("_GlobalHazeAmount", 0f)) }, () =>
            {
                LeanAs(true);
                Shader.SetGlobalFloat("_GlobalHazeAmount", strength);
            }, $"shimmer-{strength:0.####}".Replace(',', '-').Replace('.', '-'), false);
        }
        Shader.SetGlobalFloat("_GlobalHazeAmount", usual);
        LeanAs(false);
    }

    /// <summary>With as many dots worked out as the screen has.</summary>
    private IEnumerator AtFullSize(Func<IEnumerator> act)
    {
        UniversalRenderPipelineAsset asset = Pipeline;
        float scale = asset.renderScale;
        UpscalingFilterSelection filter = asset.upscalingFilter;
        asset.renderScale = 1f;
        yield return new WaitForSeconds(2f);
        try
        {
            yield return act();
        }
        finally
        {
            asset.renderScale = scale;
            asset.upscalingFilter = filter;
        }
    }

    /// <summary>What a step of the physics goes on here, each kind of thing that moves left out in turn, and the sounds.</summary>
    private List<(string name, Action begin, Action end)> StepWays(string where)
    {
        HashSet<Rigidbody> own = new HashSet<Rigidbody>(Local.refs.ragdoll.partList.Select(p => p.Rig));
        Rigidbody[] bodies = FindObjectsByType<Rigidbody>(FindObjectsSortMode.None);
        // (Somebody's body only as a whole: with one part of it held the rest tears at it, and flies through the mountain afterwards.)
        List<IGrouping<string, Rigidbody>> awake = bodies.Where(b => !b.IsSleeping() && !own.Contains(b))
            .GroupBy(b => b.GetComponentInParent<Character>() is Character whose && whose != null ? $"parts of '{whose.name}'" : $"{MoveWatch.Owner(b.transform)}{(b.isKinematic ? ", moved by scripts" : "")}").OrderByDescending(g => g.Count()).ToList();
        AudioSource[] sounds = FindObjectsByType<AudioSource>(FindObjectsSortMode.None);
        AudioListener ear = FindFirstObjectByType<AudioListener>();
        AudioSource[] unheard = ear == null ? new AudioSource[0] : sounds.Where(s => s.isPlaying && s.spatialBlend >= 1f && Vector3.Distance(s.transform.position, ear.transform.position) > s.maxDistance).ToArray();
        AudioSource[] silent = sounds.Where(s => s.isPlaying && s.volume <= 0f).ToArray();
        Info($"steps: {where}", $"{bodies.Length} bodies, {awake.Sum(g => g.Count())} awake besides the scout's: {string.Join("; ", awake.Take(12).Select(g => $"{g.Count()}x {g.Key}"))}; "
            + $"{sounds.Length} sources, {sounds.Count(s => s.isPlaying)} playing, {unheard.Length} of them beyond their reach, {silent.Length} at no volume: "
            + string.Join("; ", sounds.Where(s => s.isPlaying).GroupBy(s => $"{(s.clip != null ? s.clip.name : "none")}{(unheard.Contains(s) ? " (beyond)" : silent.Contains(s) ? " (silent)" : "")}").OrderByDescending(g => g.Count()).Take(20).Select(g => $"{g.Count()}x {g.Key}")));
        (string, Action, Action) Without(string name, Rigidbody[] of)
        {
            Dictionary<Rigidbody, bool> kinematic = of.ToDictionary(b => b, b => b.isKinematic);
            return ($"without {of.Length}x {name}", () =>
            {
                foreach (Rigidbody body in of.Where(b => b != null))
                {
                    body.isKinematic = true;
                    body.detectCollisions = false;
                }
            }, () =>
            {
                foreach (Rigidbody body in of.Where(b => b != null))
                {
                    body.detectCollisions = true;
                    body.isKinematic = kinematic[body];
                }
            });
        }

        List<(string name, Action begin, Action end)> ways = new List<(string, Action, Action)>
        {
            ("as it is", null, null),
            ("no physics at all", () => Physics.simulationMode = SimulationMode.Script, () => Physics.simulationMode = SimulationMode.FixedUpdate),
            Without("the scout's own body", own.ToArray()),
            ("no sound at all", () => AudioListener.pause = true, () => AudioListener.pause = false),
            ($"{unheard.Length} sounds beyond their reach held", () => unheard.Where(s => s != null).ToList().ForEach(s => s.Pause()), () => unheard.Where(s => s != null).ToList().ForEach(s => s.UnPause())),
        };
        ways.AddRange(awake.Take(2).Select(g => Without(g.Key, g.ToArray())));
        if (awake.Count > 2)
        {
            ways.Add(Without("all that is awake", awake.SelectMany(g => g).ToArray()));
        }
        return ways;
    }

    /// <summary>The kinds of things a step of the physics may go on, each out of it for a moment. (After `SolidsThatMove`.)</summary>
    private List<(string name, Action begin, Action end)> BigPartsOfAStep()
    {
        HashSet<Rigidbody> own = new HashSet<Rigidbody>(Local.refs.ragdoll.partList.Select(p => p.Rig));
        Collider[] all = FindObjectsByType<Collider>(FindObjectsSortMode.None).Where(c => c.enabled && (c.attachedRigidbody == null || !own.Contains(c.attachedRigidbody))).ToArray();
        Rigidbody[] bodies = FindObjectsByType<Rigidbody>(FindObjectsSortMode.None).Where(b => !own.Contains(b)).ToArray();
        (string, Action, Action) Colliders(string name, IEnumerable<Collider> of)
        {
            Collider[] these = of.ToArray();
            return ($"without {these.Length} {name}", () =>
            {
                foreach (Collider one in these.Where(c => c != null))
                {
                    one.enabled = false;
                }
            }, () =>
            {
                foreach (Collider one in these.Where(c => c != null))
                {
                    one.enabled = true;
                }
            });
        }

        (string, Action, Action) Bodies(string name, IEnumerable<Rigidbody> of)
        {
            Rigidbody[] these = of.Where(b => b.detectCollisions).ToArray();
            return ($"without {these.Length} {name}", () =>
            {
                foreach (Rigidbody one in these.Where(b => b != null))
                {
                    one.detectCollisions = false;
                }
            }, () =>
            {
                foreach (Rigidbody one in these.Where(b => b != null))
                {
                    one.detectCollisions = true;
                }
            });
        }

        (string, Action, Action) Still(string name, IEnumerable<Rigidbody> of)
        {
            Rigidbody[] these = of.ToArray();
            return ($"with {these.Length} {name} held", () => these.Where(b => b != null).ToList().ForEach(b => b.isKinematic = true), () => these.Where(b => b != null).ToList().ForEach(b => b.isKinematic = false));
        }

        int Count(string type) => AccessTools.TypeByName(type) is Type of ? FindObjectsByType(of, FindObjectsSortMode.None).Length : -1;
        Info("steps: the big parts", $"{all.Length} colliders, {all.Count(c => c.attachedRigidbody == null)} without a body; {bodies.Length} bodies, {bodies.Count(b => b.isKinematic)} moved by scripts; joints {FindObjectsByType<Joint>(FindObjectsSortMode.None).Length}, cloths {Count("UnityEngine.Cloth")}, wheels {Count("UnityEngine.WheelCollider")}");
        return new List<(string, Action, Action)>
        {
            ("as it is", null, null),
            Colliders("things without a body that move", all.Where(c => movingSolids.Contains(c))),
            Colliders("triggers without a body", all.Where(c => c.attachedRigidbody == null && c.isTrigger)),
            Bodies("bodies moved by scripts", bodies.Where(b => b.isKinematic)),
            Still("bodies of their own", bodies.Where(b => !b.isKinematic)),
        };
    }

    private static Animator[] books = new Animator[0];

    /// <summary>All of it told anew as in the game, or one kind of it.</summary>
    private static void SameAs(bool pane, bool light = false, bool book = false, bool plants = false, bool mouse = false)
    {
        SmallSavings.MouseOff = mouse;
        ManyAtOnce.ListOff = pane;
        SameAsBefore.LightOff = light;
        SmallSavings.PlantsOff = plants;
        foreach (Animator pages in books.Where(b => b != null))
        {
            pages.enabled = book;
        }
    }

    private List<(string name, Action begin, Action end)> SameWays()
    {
        books = FindObjectsByType<Guidebook>(FindObjectsSortMode.None).Where(b => b.anim != null).Select(b => b.anim).ToArray();
        Info("same: the guidebooks' animations", string.Join("; ", books.Select(b => $"'{b.name}' {(b.enabled ? "on" : "off")}, {b.runtimeAnimatorController.name}{Playing(b)}"))
            + $"; the engine's list was left as it was {ManyAtOnce.ListKept} times, the light was left {SameAsBefore.LightSame} times; ambient mode {RenderSettings.ambientMode}, light {RenderSettings.ambientLight}, time {DayNightManager.instance.timeOfDay:0.0}");
        return new List<(string, Action, Action)>
        {
            ("as it is", null, null),
            ("all of it as in the game", () => SameAs(true, true, true, true, true), () => SameAs(false)),
            ("the list made anew for the fog's pane as in the game", () => SameAs(true), () => SameAs(false)),
            ("the light as in the game", () => SameAs(false, light: true), () => SameAs(false)),
            ("the guidebook as in the game", () => SameAs(false, book: true), () => SameAs(false)),
            ($"the {SmallSavings.PlantsAtRest} plants that sting as in the game", () => SameAs(false, plants: true), () => SameAs(false)),
            ($"the ray for the mouse as in the game ({(SmallSavings.NoRay ? "left out" : "still there")})", () => SameAs(false, mouse: true), () => SameAs(false)),
        };
    }

    /// <summary>What moves or bends, kind by kind, not drawn for a moment.</summary>
    private List<(string name, Action begin, Action end)> KindsNotDrawn()
    {
        Renderer[] all = FindObjectsByType<Renderer>(FindObjectsSortMode.None).Where(r => r.enabled && !r.forceRenderingOff).ToArray();
        HashSet<Renderer> taken = new HashSet<Renderer>();
        List<(string, Action, Action)> ways = new List<(string, Action, Action)> { ("as it is", null, null) };
        void Without(string name, Func<Renderer, bool> which)
        {
            Renderer[] these = all.Where(r => !taken.Contains(r) && which(r)).ToArray();
            taken.UnionWith(these);
            void Drawn(bool on)
            {
                foreach (Renderer one in these.Where(r => r != null))
                {
                    one.forceRenderingOff = !on;
                }
            }

            if (these.Length > 0)
            {
                ways.Add(($"without {these.Length} parts of {name}, {these.Count(r => r.isVisible)} in view", () => Drawn(false), () => Drawn(true)));
            }
        }

        bool Of<T>(Renderer r) where T : Component => r.GetComponentInParent<T>(true) != null;
        Without("vines", Of<JungleVine>);
        Without("Lookers", Of<Looker>);
        Without("chests", Of<Luggage>);
        Without("creatures", Of<Mob>);
        Without("scouts", Of<Character>);
        Without("items", Of<Item>);
        Without("pitons", Of<ShittyPiton>);
        Without("other things that bend", r => r is SkinnedMeshRenderer);
        Without("clouds of particles", r => r is ParticleSystemRenderer);
        Without("lines, trails and writings", r => r is not MeshRenderer || r.GetComponent<TMPro.TMP_Text>() != null);

        // (And of all the others the models that are the most triangles in view.)
        Mesh ModelOf(Renderer r) => r is MeshRenderer && r.TryGetComponent(out MeshFilter filter) ? filter.sharedMesh : null;
        foreach (var model in all.Where(r => !taken.Contains(r) && r.isVisible && ModelOf(r) != null).GroupBy(ModelOf).Select(g => (mesh: g.Key, many: g.Sum(r => TrianglesOf(r, g.Key)))).OrderByDescending(m => m.many).Take(4).ToList())
        {
            Without($"the model '{model.mesh.name}' ({model.many / 1000} thousand triangles seen)", r => ModelOf(r) == model.mesh);
        }
        return ways;
    }
}
