using System.Collections.Generic;
using HarmonyLib;
using UnityEngine;
using UnityEngine.Experimental.Rendering;
using UnityEngine.Rendering;
using UnityEngine.Rendering.RenderGraphModule;
using UnityEngine.Rendering.Universal;

namespace UltimateAscent.Features;

/// <summary>
/// "Smoother Game", the picture itself: steps of the drawing the game takes in every frame, though mostly they change nothing in it.
/// <list type="bullet">
/// <item>The shimmer of hot air and the Scoutmaster's noise each copy the whole finished picture and write it back, at a strength of
/// (next to) nothing too, where every dot goes back to where it was.</item>
/// <item>The shadows under the spiders that drop from the trees of the Roots (PEAK's only decals) are first drawn into three pictures of
/// their own: the depth of the whole view is copied for them, and all the things in view are gone through twice, whether there is such
/// a shadow in view or not. With none in view only the three empty pictures are made, for all that is drawn later looks into them.</item>
/// </list>
/// Each step stays in the engine's list with everything else it asks for, so nothing else about the picture changes.
/// (Tried and given up: leaving out dots hidden behind others by the depth drawn beforehand, 0.1-0.3 ms. A plant right before the camera is
/// thinned out dot by dot, and by another pattern in its depth than in its look: the mountain behind it had holes.)
/// </summary>
internal static class LeanPicture
{
    private enum Look
    {
        Other,
        Haze,
        Scary
    }

    /// <summary>
    /// A shimmer weaker than this moves nothing by as much as can be seen. (On the way out of the Mesa the game fades it out to some
    /// thousandths, and there it stays for the rest of the climb.)
    /// </summary>
    internal const float NoShimmer = 0.01f;

    private static readonly int HazeAmount = Shader.PropertyToID("_GlobalHazeAmount"), Strength = Shader.PropertyToID("_Strength");
    private static readonly Dictionary<Shader, Look> looks = new Dictionary<Shader, Look>();

    /// <summary>For the tests: all of it, or one part of it, as in the game.</summary>
    internal static bool Off, HazeOff, ScaryOff, DecalsOff;

    /// <summary>For the tests: how often a step was left out.</summary>
    internal static int HazeSkipped, ScarySkipped, DecalsSkipped;

    /// <summary>A shadow of a spider is in the camera's view in this frame.</summary>
    internal static bool DecalsInView { get; private set; }

    private static bool Works => !Off && Plugin.SmootherGame.Value;

    private static Look LookOf(Material material)
    {
        Shader shader = material != null ? material.shader : null;
        if (shader == null)
        {
            return Look.Other;
        }
        if (!looks.TryGetValue(shader, out Look look))
        {
            look = shader.name == "Shader Graphs/FogFeature" ? Look.Haze : shader.name == "Shader Graphs/Scary" ? Look.Scary : Look.Other;
            looks[shader] = look;
        }
        return look;
    }

    [HarmonyPatch(typeof(FullScreenPassRendererFeature.FullScreenRenderPass), nameof(FullScreenPassRendererFeature.FullScreenRenderPass.RecordRenderGraph))]
    private static class NothingToShow
    {
        private static bool Prefix(Material ___m_Material)
        {
            if (!Works)
            {
                return true;
            }
            switch (LookOf(___m_Material))
            {
                case Look.Haze when !HazeOff && Mathf.Abs(Shader.GetGlobalFloat(HazeAmount)) < NoShimmer:
                    HazeSkipped++;
                    return false;
                case Look.Scary when !ScaryOff && ___m_Material.GetFloat(Strength) == 0f:
                    ScarySkipped++;
                    return false;
                default:
                    return true;
            }
        }
    }

    [HarmonyPatch(typeof(DecalRendererFeature), nameof(DecalRendererFeature.AddRenderPasses))]
    private static class LookForDecals
    {
        private static void Postfix(DecalEntityManager ___m_DecalEntityManager) => DecalsInView = AnyInView(___m_DecalEntityManager);
    }

    private static bool AnyInView(DecalEntityManager decals)
    {
        for (int i = 0; decals != null && i < decals.chunkCount; i++)
        {
            if (decals.entityChunks[i].count != 0 && decals.culledChunks[i].visibleDecalCount != 0)
            {
                return true;
            }
        }
        return false;
    }

    private static bool NoDecals => Works && !DecalsOff && !DecalsInView;

    [HarmonyPatch(typeof(DBufferCopyDepthPass), nameof(DBufferCopyDepthPass.RecordRenderGraph))]
    private static class NoDepthForNoDecals
    {
        private static bool Prefix() => !NoDecals;
    }

    [HarmonyPatch(typeof(DecalForwardEmissivePass), nameof(DecalForwardEmissivePass.RecordRenderGraph))]
    private static class NoGlowOfNoDecals
    {
        private static bool Prefix() => !NoDecals;
    }

    [HarmonyPatch(typeof(DBufferRenderPass), nameof(DBufferRenderPass.RecordRenderGraph))]
    private static class NoDrawingOfNoDecals
    {
        private static bool Prefix(DBufferRenderPass __instance, RenderGraph renderGraph, ContextContainer frameData)
        {
            if (!NoDecals)
            {
                return true;
            }
            DecalsSkipped++;
            EmptyPictures(__instance, renderGraph, frameData);
            return false;
        }
    }

    private sealed class Pictures
    {
        internal DecalSurfaceData Kept;
        internal bool Layers;
    }

    /// <summary>
    /// The three pictures the decals go into, empty: the same ones, emptied to the same values, and the same switch for whatever is drawn
    /// later. (Without the switch the engine would have to make every look of the mountain ready anew: a stop of seconds.)
    /// </summary>
    private static void EmptyPictures(DBufferRenderPass pass, RenderGraph renderGraph, ContextContainer frameData)
    {
        UniversalResourceData resources = frameData.Get<UniversalResourceData>();
        RenderTextureDescriptor picture = frameData.Get<UniversalCameraData>().cameraTargetDescriptor;
        picture.depthStencilFormat = GraphicsFormat.None;
        picture.msaaSamples = 1;
        DecalSurfaceData kept = pass.m_Settings.surfaceData;
        int count = kept == DecalSurfaceData.AlbedoNormalMAOS ? 3 : kept == DecalSurfaceData.AlbedoNormal ? 2 : 1;
        pass.dbufferHandles ??= new TextureHandle[3];
        // (Nothing is drawn: they are emptied as they are made.)
        using (IUnsafeRenderGraphBuilder builder = renderGraph.AddUnsafePass("No decals", out Pictures data, pass.profilingSampler))
        {
            data.Kept = kept;
            data.Layers = pass.m_DecalLayers;
            for (int i = 0; i < count; i++)
            {
                picture.graphicsFormat = i == 0 && QualitySettings.activeColorSpace == ColorSpace.Linear ? GraphicsFormat.R8G8B8A8_SRGB : GraphicsFormat.R8G8B8A8_UNorm;
                pass.dbufferHandles[i] = UniversalRenderer.CreateRenderGraphTexture(renderGraph, in picture, DBufferRenderPass.s_DBufferNames[i], true, i == 1 ? new Color(0.5f, 0.5f, 0.5f, 1f) : new Color(0f, 0f, 0f, 1f));
                builder.UseTexture(in pass.dbufferHandles[i], AccessFlags.Write);
                builder.SetGlobalTextureAfterPass(in pass.dbufferHandles[i], Shader.PropertyToID(DBufferRenderPass.s_DBufferNames[i]));
            }
            builder.AllowGlobalStateModification(true);
            builder.SetRenderFunc(static (Pictures data, UnsafeGraphContext context) =>
            {
                context.cmd.SetKeyword(in ShaderGlobalKeywords.DBufferMRT1, data.Kept == DecalSurfaceData.Albedo);
                context.cmd.SetKeyword(in ShaderGlobalKeywords.DBufferMRT2, data.Kept == DecalSurfaceData.AlbedoNormal);
                context.cmd.SetKeyword(in ShaderGlobalKeywords.DBufferMRT3, data.Kept == DecalSurfaceData.AlbedoNormalMAOS);
                context.cmd.SetKeyword(in ShaderGlobalKeywords.DecalLayers, data.Layers);
            });
        }
        resources.dBuffer = pass.dbufferHandles;
    }
}
