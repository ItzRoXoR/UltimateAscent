using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Experimental.Rendering;
using UnityEngine.Rendering;
using UnityEngine.Rendering.RenderGraphModule;
using UnityEngine.Rendering.Universal;
using UnityEngine.Rendering.Universal.Internal;

namespace UltimateAscent.Features;

/// <summary>
/// The shade a player sees keeps the sun off their scout, on every ascent and under every sun (the game's own over the Mesa, ascent 18's and 23's,
/// Hot Mode's). The game asks one line of sight, from the sun to the scout's chest: it meets only what is solid, though leaves, vines and cloth cast
/// shadows as well, and it knows nothing of a shadow that reaches a scout's feet and not the chest.
/// <para>The graphics card draws the shadows from a picture of the world as the sun sees it: for each dot, how near the sun the first thing is that it
/// meets there. The part of it round the scout is read back here some times a second (the card takes a few frames to send it), and what is farther from
/// the sun than that is in the shade. That line of sight still counts as well: whoever is safe in the game stays so.</para>
/// <para>Where the game draws no such picture, its shadows being switched off, or none that reaches back to the scout, the mod draws a small one: <see cref="SunsEye"/>.</para>
/// </summary>
internal static class DrawnShade
{
    /// <summary>What was read of the sun's picture.</summary>
    internal sealed class Picture
    {
        /// <summary>For each dot, line by line, how near the sun the first thing is (0 to 1).</summary>
        internal float[] Near = Array.Empty<float>();
        internal int Wide, High;

        /// <summary>Which part of the whole picture it is (0 to 1).</summary>
        internal Rect Part;

        /// <summary>The whole picture shows the world two times, near the camera finely and farther off coarsely: how many there are, and of each</summary>
        internal int Rounds;

        /// <summary>where a place in the world is in it, and how near the sun,</summary>
        internal readonly Matrix4x4[] Into = new Matrix4x4[4];

        /// <summary>the ball round which it is drawn,</summary>
        internal readonly Vector4[] Ball = new Vector4[4];

        /// <summary>its part of the whole picture,</summary>
        internal readonly Rect[] Field = new Rect[4];

        /// <summary>and how many metres "how near the sun" reaches over.</summary>
        internal readonly float[] Metres = new float[4];

        internal Vector3 ToSun;
        internal float At;
        internal bool Ready;

        /// <summary>There was nothing to draw: the sun shines on all of it.</summary>
        internal bool Bare;

        internal readonly Action<AsyncGPUReadbackRequest> Took;

        internal Picture()
        {
            Took = Take;
        }

        private void Take(AsyncGPUReadbackRequest sent)
        {
            if (sent.hasError)
            {
                Rounds = 0;
            }
            else
            {
                if (Near.Length != Wide * High)
                {
                    Near = new float[Wide * High];
                }
                sent.GetData<float>().CopyTo(Near);
            }
            Ready = true;
        }

        /// <summary>
        /// How far from a place towards the sun the thing is that keeps the sun off it, in metres (0 or less: nothing does, the sun shines on it;
        /// not a number: that place is not in what was read).
        /// </summary>
        internal float Gap(Vector3 place)
        {
            if (Bare)
            {
                return -1f;
            }
            for (int i = 0; i < Rounds; i++)
            {
                if (Rounds == 1 || (place - (Vector3)Ball[i]).sqrMagnitude < Ball[i].w * Ball[i].w)
                {
                    return Gap(place, i);
                }
            }
            return float.NaN;
        }

        internal float Gap(Vector3 place, int round)
        {
            Vector3 at = Into[round].MultiplyPoint3x4(place);
            float x = (at.x - Part.x) / Part.width * Wide;
            float y = (at.y - Part.y) / Part.height * High;
            if (!(x >= 0f && y >= 0f && x < Wide && y < High) || !Field[round].Contains(new Vector2(at.x, at.y)))
            {
                return float.NaN;
            }
            float near = Near[(int)y * Wide + (int)x];
            return (SystemInfo.usesReversedZBuffer ? near - at.z : at.z - near) * Metres[round];
        }
    }

    /// <summary>One more step in the drawing of a frame, right after the shadows: the part asked for goes into a small picture, and that is sent back.</summary>
    private sealed class Step : ScriptableRenderPass
    {
        private sealed class Work
        {
            internal TextureHandle shadows;
            internal RenderTexture into;
            internal Vector4 part;
            internal Action<AsyncGPUReadbackRequest> then;
        }

        /// <summary>What the next frame is to read, and about which place (none: the whole picture).</summary>
        internal Picture Wanted;
        internal Vector3? About;

        private RenderTexture small;
        private RTHandle handle;

        internal Step()
        {
            renderPassEvent = RenderPassEvent.AfterRenderingShadows;
        }

        public override void RecordRenderGraph(RenderGraph graph, ContextContainer frame)
        {
            Picture picture = Wanted;
            Wanted = null;
            if (picture == null)
            {
                return;
            }
            bool read = false;
            try
            {
                read = Read(graph, frame, picture);
            }
            catch (Exception e)
            {
                // (An update of the game drew its shadows another way.)
                broken = true;
                Plugin.Log.LogWarning($"The drawn shadows can't be read, the mod draws its own: {e}");
            }
            if (!read && About.HasValue && !SunsEye.Broken)
            {
                // The next frame draws it.
                Wanted = picture;
                ownUntil = Time.time + OwnFor;
            }
            else if (!read)
            {
                picture.Rounds = 0;
                picture.Ready = true;
            }
        }

        /// <summary>False: no shadows are drawn in this frame (switched off, or nothing casts one), or none as far back as the place asked about.</summary>
        private bool Read(RenderGraph graph, ContextContainer frame, Picture picture)
        {
            UniversalResourceData made = frame.Get<UniversalResourceData>();
            MainLightShadowCasterPass sun = (frame.Get<UniversalCameraData>().renderer as UniversalRenderer)?.m_MainLightShadowCasterPass;
            picture.Rounds = 0;
            picture.Bare = false;
            picture.At = Time.time;
            if (sun == null || sun.m_CreateEmptyShadowmap || !made.mainShadowsTexture.IsValid() || DayNightManager.instance == null || DayNightManager.instance.sun == null)
            {
                return false;
            }
            picture.Rounds = sun.m_ShadowCasterCascadesCount;
            picture.ToSun = -DayNightManager.instance.sun.transform.forward;
            for (int i = 0; i < picture.Rounds; i++)
            {
                ShadowSliceData slice = sun.m_CascadeSlices[i];
                picture.Into[i] = slice.shadowTransform;
                picture.Ball[i] = sun.m_CascadeSplitDistances[i];
                picture.Metres[i] = 2f / Mathf.Abs(slice.projectionMatrix.m22);
                picture.Field[i] = new Rect((float)slice.offsetX / sun.m_RenderTargetWidth, (float)slice.offsetY / sun.m_RenderTargetHeight,
                    (float)slice.resolution / sun.m_RenderTargetWidth, (float)slice.resolution / sun.m_RenderTargetHeight);
            }
            if (About.HasValue)
            {
                Vector4 last = picture.Ball[picture.Rounds - 1];
                if ((About.Value - (Vector3)last).magnitude > last.w - Close)
                {
                    return false;
                }
                picture.Part = PartRound(picture, About.Value);
                picture.Wide = picture.High = Dots;
            }
            else
            {
                picture.Part = new Rect(0f, 0f, 1f, 1f);
                picture.Wide = sun.m_RenderTargetWidth;
                picture.High = sun.m_RenderTargetHeight;
            }
            if (small == null || small.width != picture.Wide || small.height != picture.High)
            {
                handle?.Release();
                if (small != null)
                {
                    small.Release();
                    UnityEngine.Object.Destroy(small);
                }
                small = new RenderTexture(picture.Wide, picture.High, 0, GraphicsFormat.R32_SFloat) { name = "UltimateAscent Drawn Shade", filterMode = FilterMode.Point };
                handle = RTHandles.Alloc(small);
            }
            using IUnsafeRenderGraphBuilder step = graph.AddUnsafePass("UltimateAscent Drawn Shade", out Work work);
            work.shadows = made.mainShadowsTexture;
            work.into = small;
            work.part = new Vector4(picture.Part.width, picture.Part.height, picture.Part.x, picture.Part.y);
            work.then = picture.Took;
            step.UseTexture(work.shadows);
            step.UseTexture(graph.ImportTexture(handle), AccessFlags.WriteAll);
            step.AllowPassCulling(false);
            step.SetRenderFunc(static (Work what, UnsafeGraphContext context) =>
            {
                CommandBuffer commands = CommandBufferHelpers.GetNativeCommandBuffer(context.cmd);
                commands.SetRenderTarget(what.into, RenderBufferLoadAction.DontCare, RenderBufferStoreAction.Store);
                Blitter.BlitTexture(commands, what.shadows, what.part, 0f, false);
                commands.RequestAsyncReadback(what.into, what.then);
            });
            return true;
        }
    }

    /// <summary>How many dots of the picture are read each way, and how far round the scout they reach (m): a sprinting one is still in it when it comes.</summary>
    private const int Dots = 96;
    internal const float Reach = 3.5f;

    /// <summary>The game's picture has to reach this much farther back than the scout (m); where it does not, the mod draws its own for so long (s).</summary>
    private const float Close = 1f, OwnFor = 2f;
    private static float ownUntil = float.NegativeInfinity;

    /// <summary>How often it is read, how long it holds, and how often the scout is looked for in it (s).</summary>
    private const float ReadEvery = 0.12f, HoldsFor = 1f, LookEvery = 0.1f;

    /// <summary>This share of the ground round the feet, or of the body, in the shade is enough.</summary>
    internal const float Enough = 0.45f;

    /// <summary>The ground is looked at in two rings round the feet (m), and a little over it: a pebble or a blade of grass is no shade.</summary>
    private const float Inner = 0.4f, Outer = 0.75f, Lift = 0.15f;

    /// <summary>From how high over it the ground of a ring is looked for, and how far below the feet; and how far below the chest the ground of a jump may be (m).</summary>
    private const float Waist = 0.9f, Below = 0.7f, Hop = 3f;

    /// <summary>The spots of ground (or wall) that are looked at; next to a wall, or in a crack, fewer.</summary>
    private static readonly Vector3[] spots = new Vector3[16];
    private static int spotsFound;

    /// <summary>Whatever is nearer than this before a place is taken for the place itself (m).</summary>
    private const float Skin = 0.12f;

    /// <summary>For the tests: the line of sight alone, as in the game.</summary>
    internal static bool Off;

    /// <summary>For the tests: what was found last (how much of the ground is in the shade, how much of it in that of solid things, and how much of the body).</summary>
    internal static string Seen => $"{lastGround:0.00}/{lastSolid:0.00}/{lastBody:0.00}";
    private static float lastGround, lastSolid, lastBody;

    private static readonly Step step = new Step();
    private static bool listening, broken;

    /// <summary>What came last, and what is on its way.</summary>
    private static Picture shown = new Picture(), coming = new Picture();
    private static bool onItsWay;
    private static float askedAt, lookedAt = float.NegativeInfinity;
    private static bool covers;

    /// <summary>The scout's own body: where each part is, and how far round it that reaches;</summary>
    private static readonly List<Vector4> own = new List<Vector4>();

    /// <summary>and what they wear or hold (a Jester Hat's points reach almost a metre from the head): a box round each thing, as it is turned.</summary>
    private static readonly List<(Matrix4x4 into, Bounds box)> ownThings = new List<(Matrix4x4, Bounds)>();

    /// <summary>The part of the whole picture round a place.</summary>
    private static Rect PartRound(Picture picture, Vector3 place)
    {
        int round = 0;
        while (round < picture.Rounds - 1 && (place - (Vector3)picture.Ball[round]).sqrMagnitude >= picture.Ball[round].w * picture.Ball[round].w)
        {
            round++;
        }
        Matrix4x4 into = picture.Into[round];
        Vector3 at = into.MultiplyPoint3x4(place);
        float wide = Reach * new Vector3(into.m00, into.m01, into.m02).magnitude;
        float high = Reach * new Vector3(into.m10, into.m11, into.m12).magnitude;
        return new Rect(at.x - wide, at.y - high, 2f * wide, 2f * high);
    }

    internal static void Reset()
    {
        shown.Ready = covers = false;
        lookedAt = ownUntil = float.NegativeInfinity;
    }

    /// <summary>
    /// The local scout is in the shade as it is drawn: the ground (or the wall) round them or their body is. Neither their own shadow counts nor
    /// that of what they hold up to the sun (which takes it instead, see <see cref="A23_HotSun"/>). To be asked for as long as a sun burns.
    /// </summary>
    internal static bool Covers(Character local)
    {
        if (Off)
        {
            return false;
        }
        if (Time.time - lookedAt < LookEvery && Time.time >= lookedAt)
        {
            return covers;
        }
        lookedAt = Time.time;
        Ask(local);
        return covers = Look(local);
    }

    private static void Ask(Character local)
    {
        if (onItsWay && coming.Ready)
        {
            (shown, coming) = (coming, shown);
            onItsWay = false;
        }
        // (One that never came, as with no camera about, is given up; a test's whole picture goes first.)
        if (broken && SunsEye.Broken || step.Wanted != null && !onItsWay || !SystemInfo.supportsAsyncGPUReadback || Time.time - askedAt < ReadEvery && Time.time >= askedAt || onItsWay && Time.time - askedAt < 1f && Time.time >= askedAt)
        {
            return;
        }
        if (onItsWay)
        {
            coming = new Picture();
        }
        Listen();
        coming.Ready = false;
        step.About = local.Center;
        step.Wanted = coming;
        onItsWay = true;
        askedAt = Time.time;
    }

    private static bool Look(Character local)
    {
        Learn(local);
        Vector3 toSun = -DayNightManager.instance.sun.transform.forward;
        bool drawn = shown.Ready && shown.Rounds > 0 && Time.time - shown.At <= HoldsFor;
        lastGround = -1f;
        lastSolid = 0f;
        bool climbs = local.data.isClimbing, stands = local.data.isGrounded;
        Vector3 at = climbs ? local.data.climbPos : local.data.groundPos;
        if (!climbs && !stands && Physics.Raycast(local.Center, Vector3.down, out RaycastHit under, Hop, HelperFunctions.AllPhysicalExceptCharacter, QueryTriggerInteraction.Ignore))
        {
            // (A jump within a shadow does not lead out of it.)
            (at, stands) = (under.point, true);
        }
        if (climbs || stands)
        {
            FindSpots(at, climbs ? local.data.climbNormal : Vector3.up);
            lastGround = drawn ? Share(shown) : -1f;
        }
        lastBody = drawn ? BodyShare(shown, local, toSun) : -1f;
        bool shade = Mathf.Max(lastGround, lastBody) >= Enough;
        if (!shade && (climbs || stands))
        {
            lastSolid = SolidShare(toSun);
        }
        return shade || lastSolid >= Enough;
    }

    /// <summary>Where the scout's own body is, and what they wear and hold.</summary>
    private static void Learn(Character local)
    {
        own.Clear();
        ownThings.Clear();
        LearnBody(local);
        // (Whom they carry on their back, or who carries them, is no shade either.)
        LearnBody(local.data.carriedPlayer);
        LearnBody(local.data.carrier);
        if (local.data.currentItem != null)
        {
            LearnThings(local.data.currentItem, 0.15f, float.MaxValue);
        }
    }

    private static void LearnBody(Character scout)
    {
        if (scout == null)
        {
            return;
        }
        foreach (Bodypart part in scout.refs.ragdoll.partList)
        {
            float reach = part.partType switch { BodypartType.Head => 0.7f, BodypartType.Torso => 0.6f, _ => 0.4f };
            Vector3 at = part.transform.position;
            own.Add(new Vector4(at.x, at.y, at.z, reach * reach));
        }
        // (The body's own skin reaches as wide as its arms do, stretched out: its parts stand for it.)
        LearnThings(scout, 0.08f, 1.3f);
    }

    private static void LearnThings(Component of, float margin, float widestSkin)
    {
        of.GetComponentsInChildren(renderers);
        foreach (Renderer drawn in renderers)
        {
            if (!drawn.enabled || drawn.shadowCastingMode == ShadowCastingMode.Off)
            {
                continue;
            }
            if (drawn is MeshRenderer)
            {
                Bounds box = drawn.localBounds;
                Vector3 size = drawn.transform.lossyScale;
                box.Expand(new Vector3(2f * margin / Mathf.Max(0.001f, Mathf.Abs(size.x)), 2f * margin / Mathf.Max(0.001f, Mathf.Abs(size.y)), 2f * margin / Mathf.Max(0.001f, Mathf.Abs(size.z))));
                ownThings.Add((drawn.transform.worldToLocalMatrix, box));
            }
            else if (drawn is SkinnedMeshRenderer)
            {
                Bounds box = drawn.bounds;
                if (Mathf.Max(box.size.x, box.size.y, box.size.z) <= widestSkin)
                {
                    box.Expand(2f * margin);
                    ownThings.Add((Matrix4x4.identity, box));
                }
            }
        }
    }

    private static readonly List<Renderer> renderers = new List<Renderer>();

    private static bool Own(Vector3 thing)
    {
        foreach (Vector4 part in own)
        {
            if ((thing - (Vector3)part).sqrMagnitude < part.w)
            {
                return true;
            }
        }
        foreach ((Matrix4x4 into, Bounds box) in ownThings)
        {
            if (box.Contains(into.MultiplyPoint3x4(thing)))
            {
                return true;
            }
        }
        return false;
    }

    /// <summary>What is between a place and the sun: 1 something else's shade, 0 none (or the scout's own), nothing where the picture does not reach.</summary>
    private static int? Shaded(Picture picture, Vector3 place)
    {
        float gap = picture.Gap(place);
        return float.IsNaN(gap) ? null : gap > Skin && !Own(place + picture.ToSun * gap) ? 1 : 0;
    }

    /// <summary>Two rings of spots on the ground (or the wall) round a place: from the scout's waist outward as far as nothing solid is in the way, then down.</summary>
    internal static void FindSpots(Vector3 at, Vector3 up)
    {
        Vector3 side = Vector3.Cross(up, Mathf.Abs(up.y) < 0.9f ? Vector3.up : Vector3.forward).normalized, along = Vector3.Cross(up, side);
        Vector3 waist = at + up * Waist;
        spotsFound = 0;
        for (int i = 0; i < spots.Length; i++)
        {
            // (By turns one of the inner ring and one of the outer ring, which stands half a step further round.)
            float turn = (i / 2 + (i % 2 == 0 ? 0f : 0.5f)) * Mathf.PI / 4f, far = i % 2 == 0 ? Inner : Outer;
            Vector3 outward = waist + (side * Mathf.Cos(turn) + along * Mathf.Sin(turn)) * far;
            if (Physics.Linecast(waist, outward, HelperFunctions.AllPhysicalExceptCharacter, QueryTriggerInteraction.Ignore))
            {
                continue;
            }
            bool ground = Physics.Raycast(outward, -up, out RaycastHit floor, Waist + Below, HelperFunctions.AllPhysicalExceptCharacter, QueryTriggerInteraction.Ignore);
            spots[spotsFound++] = (ground ? floor.point : outward - up * Waist) + up * Lift;
        }
    }

    /// <summary>How much of that ground is in the shade (less than 0: the picture does not reach there).</summary>
    internal static float Share(Picture picture)
    {
        int seen = 0, dark = 0;
        for (int i = 0; i < spotsFound; i++)
        {
            if (Shaded(picture, spots[i]) is int so)
            {
                seen++;
                dark += so;
            }
        }
        return seen < 5 ? -1f : (float)dark / seen;
    }

    /// <summary>The same for what is solid (a small thing out of the player's sight may be left out of the sun's picture).</summary>
    internal static float SolidShare(Vector3 toSun)
    {
        int seen = 0, dark = 0;
        for (int i = 0; i < spotsFound; i += 3)
        {
            RaycastHit hit = Compat.Tfa.SunLineCheck(spots[i] + toSun * 1000f, spots[i], HelperFunctions.LayerType.AllPhysical);
            seen++;
            dark += hit.transform != null && !Own(hit.point) ? 1 : 0;
        }
        return seen < 2 ? 0f : (float)dark / seen;
    }

    private static float BodyShare(Picture picture, Character local, Vector3 toSun)
    {
        Vector3 across = Vector3.Cross(toSun, Vector3.up).normalized * 0.15f;
        Vector3 head = local.Head, chest = local.Center, hip = local.GetBodypart(BodypartType.Hip).transform.position;
        int seen = 0, dark = 0;
        for (int i = 0; i < 9; i++)
        {
            if (Shaded(picture, (i / 3 == 0 ? head : i / 3 == 1 ? chest : hip) + across * (i % 3 - 1)) is int so)
            {
                seen++;
                dark += so;
            }
        }
        return seen < 5 ? -1f : (float)dark / seen;
    }

    private static void Listen()
    {
        if (listening)
        {
            return;
        }
        listening = true;
        RenderPipelineManager.beginCameraRendering += static (context, camera) =>
        {
            if (step.Wanted is not Picture picture || MainCamera.instance == null || camera != MainCamera.instance.cam)
            {
                return;
            }
            if (step.About is Vector3 place && !SunsEye.Broken && (broken || Time.time < ownUntil || NoShadows(camera)))
            {
                step.Wanted = null;
                SunsEye.Draw(context, camera, place, picture);
            }
            else
            {
                camera.GetUniversalAdditionalCameraData().scriptableRenderer.EnqueuePass(step);
            }
        };
    }

    /// <summary>The game draws no shadows (its setting Shadow Distance, which ends at "Off").</summary>
    internal static bool NoShadows(Camera camera)
    {
        UniversalRenderPipelineAsset drawing = UniversalRenderPipeline.asset;
        return !drawing.supportsMainLightShadows || drawing.shadowDistance < camera.nearClipPlane || !camera.GetUniversalAdditionalCameraData().renderShadows;
    }

    /// <summary>For the tests: the whole picture, of the next frame. It is there once it is <see cref="Picture.Ready"/>.</summary>
    internal static Picture Whole()
    {
        Listen();
        Picture picture = new Picture();
        onItsWay = false;
        step.About = null;
        step.Wanted = picture;
        return picture;
    }
}
