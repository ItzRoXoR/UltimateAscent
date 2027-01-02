using System;
using Unity.Collections;
using UnityEngine;
using UnityEngine.Experimental.Rendering;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace UltimateAscent.Features;

/// <summary>
/// The sun's picture (see <see cref="DrawnShade"/>) when the game draws none, as with its shadows switched off (its setting Shadow Distance), or when the game's own does
/// not reach back to the scout, as through binoculars: a small one, of whatever lies between the sun and the few metres round them, drawn for this alone. Nothing of it
/// shows on the screen.
/// </summary>
internal static class SunsEye
{
    private const int Dots = 128;

    /// <summary>
    /// What is wanted is the ball round the place, as far as <see cref="DrawnShade.Reach"/>. The engine is asked about the box round that ball and draws the ball round the
    /// box; the picture is taken this much closer, for finer dots.
    /// </summary>
    private const float Half = DrawnShade.Reach, Closer = 1.6f;

    /// <summary>
    /// The sunlight goes through that box from corner to corner. (What draws the rocks and plants sorts its sides into those the sun shines on and those it doesn't. Were some
    /// of them along the light, as they are for a camera that looks where the sun does, the rounding would decide, and here and there a rock would be left out of a picture.)
    /// </summary>
    private static readonly Quaternion Slant = Quaternion.FromToRotation(Vector3.one.normalized, Vector3.forward);

    private static Camera eye;
    private static RTHandle shadows;
    private static RenderTexture numbers;

    /// <summary>It can't be done here: the line of sight is left.</summary>
    internal static bool Broken;

    /// <summary>To be called before the frame of that camera is drawn. The picture is there once it is <see cref="DrawnShade.Picture.Ready"/>.</summary>
    internal static void Draw(ScriptableRenderContext context, Camera screen, Vector3 place, DrawnShade.Picture picture)
    {
        picture.Rounds = 0;
        picture.Bare = false;
        picture.At = Time.time;
        try
        {
            if (!Look(context, screen, place, picture))
            {
                picture.Ready = true;
            }
        }
        catch (Exception e)
        {
            Broken = picture.Ready = true;
            Plugin.Log.LogWarning($"The shade can't be looked for without the game's shadows, the sun goes by the line of sight alone: {e}");
        }
    }

    /// <summary>False: there is no picture to wait for.</summary>
    private static bool Look(ScriptableRenderContext context, Camera screen, Vector3 place, DrawnShade.Picture picture)
    {
        Light sun = DayNightManager.instance != null ? DayNightManager.instance.sun : null;
        if (sun == null || !sun.isActiveAndEnabled || sun.shadows == LightShadows.None)
        {
            return false;
        }
        if (eye == null)
        {
            eye = new GameObject("UltimateAscent Sun's Eye") { hideFlags = HideFlags.HideAndDontSave }.AddComponent<Camera>();
            eye.enabled = false;
            eye.orthographic = true;
            eye.aspect = 1f;
            eye.orthographicSize = Half;
            eye.nearClipPlane = 0f;
            eye.farClipPlane = 2f * Half;
            eye.useOcclusionCulling = false;
        }
        eye.cullingMask = screen.cullingMask;
        Quaternion slanted = sun.transform.rotation * Slant;
        eye.transform.SetPositionAndRotation(place - slanted * Vector3.forward * Half, slanted);
        if (!eye.TryGetCullingParameters(out ScriptableCullingParameters box) || !screen.TryGetCullingParameters(out ScriptableCullingParameters view))
        {
            return false;
        }
        // (Of things with finer and coarser shapes the one that is on the screen.)
        box.lodParameters = view.lodParameters;
        box.cullingOptions = CullingOptions.NeedsLighting | CullingOptions.ShadowCasters | CullingOptions.ForceEvenIfCameraIsNotActive;
        box.shadowDistance = 4f * Half;
        box.conservativeEnclosingSphere = true;
        box.numIterationsEnclosingSphere = 64;
        CullingResults there = context.Cull(ref box);
        NativeArray<VisibleLight> lights = there.visibleLights;
        int which = lights.Length - 1;
        while (which >= 0 && lights[which].light != sun)
        {
            which--;
        }
        if (which < 0)
        {
            return false;
        }
        picture.Rounds = 1;
        picture.ToSun = -sun.transform.forward;
        if (!there.GetShadowCasterBounds(which, out _)
            || !there.ComputeDirectionalShadowMatricesAndCullingPrimitives(which, 0, 1, Vector3.right, Dots, sun.shadowNearPlane, out Matrix4x4 towards, out Matrix4x4 flat, out ShadowSplitData part))
        {
            // Nothing at all is between there and the sun.
            picture.Bare = true;
            return false;
        }
        flat.SetRow(0, flat.GetRow(0) * Closer);
        flat.SetRow(1, flat.GetRow(1) * Closer);
        part.shadowCascadeBlendCullingFactor = 1f;
        NativeArray<ShadowSplitData> parts = new NativeArray<ShadowSplitData>(1, Allocator.Temp) { [0] = part };
        NativeArray<LightShadowCasterCullingInfo> byLight = new NativeArray<LightShadowCasterCullingInfo>(lights.Length, Allocator.Temp)
        {
            [which] = new LightShadowCasterCullingInfo { splitRange = new RangeInt(0, 1), projectionType = BatchCullingProjectionType.Orthographic },
        };
        context.CullShadowCasters(there, new ShadowCastersCullingInfos { splitBuffer = parts, perLightInfos = byLight });
        ShadowDrawingSettings casters = new ShadowDrawingSettings(there, which) { useRenderingLayerMaskTest = UniversalRenderPipeline.asset.useRenderingLayers };
        RendererList drawn = context.CreateShadowRendererList(ref casters);

        picture.Into[0] = ShadowUtils.GetShadowTransform(flat, towards);
        picture.Ball[0] = part.cullingSphere;
        picture.Metres[0] = 2f / Mathf.Abs(flat.m22);
        picture.Field[0] = picture.Part = new Rect(0f, 0f, 1f, 1f);
        picture.Wide = picture.High = Dots;

        ShadowUtils.ShadowRTReAllocateIfNeeded(ref shadows, Dots, Dots, 16, name: "UltimateAscent Sun's Eye");
        if (numbers == null)
        {
            numbers = new RenderTexture(Dots, Dots, 0, GraphicsFormat.R32_SFloat) { name = "UltimateAscent Sun's Eye Numbers", filterMode = FilterMode.Point, hideFlags = HideFlags.HideAndDontSave };
        }
        VisibleLight shining = lights[which];
        CommandBuffer commands = CommandBufferPool.Get("UltimateAscent Sun's Eye");
        CoreUtils.SetRenderTarget(commands, shadows, ClearFlag.Depth);
        // (Exactly where things are: the small gap that keeps a surface from shading itself is left to whoever reads it.)
        ShadowUtils.SetupShadowCasterConstantBuffer(commands, ref shining, Vector4.zero);
        commands.SetGlobalVector(ShaderPropertyId.worldSpaceCameraPos, screen.transform.position);
        commands.SetKeyword(in ShaderGlobalKeywords.CastingPunctualLightShadow, false);
        commands.SetGlobalDepthBias(0f, 0f);
        commands.SetViewProjectionMatrices(towards, flat);
        commands.DrawRendererList(drawn);
        commands.SetRenderTarget(numbers, RenderBufferLoadAction.DontCare, RenderBufferStoreAction.Store);
        Blitter.BlitTexture(commands, shadows, new Vector4(1f, 1f, 0f, 0f), 0f, false);
        commands.RequestAsyncReadback(numbers, picture.Took);
        context.ExecuteCommandBuffer(commands);
        CommandBufferPool.Release(commands);
        if (!DrawnShade.NoShadows(screen))
        {
            // (The engine looks for what throws the sun's shadows for one picture at a time: were this one still open, the screen would be without shadows in this frame.)
            context.Submit();
        }
        return true;
    }
}
