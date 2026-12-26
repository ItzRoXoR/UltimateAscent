using HarmonyLib;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.RenderGraphModule;
using UnityEngine.Rendering.Universal;
using UnityEngine.Rendering.Universal.Internal;

namespace UltimateAscent.Features;

/// <summary>
/// "Smoother Game", how a picture is handed to the graphics card. The engine draws each step of it in a "render pass" of the card's own, and hands
/// each of those over in several lists of commands, some 55 for a picture. Where such a pass ends it looks how many lists are under way, and with
/// more than 50 it stands still until the card has finished all of them: once in every picture the processor waited for the card, 5 ms long, and then
/// the card for the processor, instead of both working side by side. Drawn the plain way (the engine sets what a step draws into, and draws) the same
/// steps take some 30 lists, and nothing is waited for. What they draw is the same, dot by dot.
/// <para>Only with Direct3D 12 and its drawing shared out to the processor's cores, which is how PEAK starts: elsewhere there is no such stop.</para>
/// </summary>
internal static class FewLists
{
    /// <summary>For the tests: every step as in the game.</summary>
    internal static bool Off;

    /// <summary>For the tests: how many steps went the plain way.</summary>
    internal static int Taken;

    /// <summary>(Neither can change while the game runs.)</summary>
    private static bool? shared;
    private static bool Shared => shared ??= SystemInfo.graphicsDeviceType == GraphicsDeviceType.Direct3D12
        && SystemInfo.renderingThreadingMode is RenderingThreadingMode.NativeGraphicsJobs or RenderingThreadingMode.NativeGraphicsJobsWithoutRenderThread or RenderingThreadingMode.NativeGraphicsJobsSplitThreading;

    /// <summary>(With several samples a dot, which PEAK never uses, a render pass puts them together as it ends.)</summary>
    private static bool Works => !Off && Plugin.SmootherGame.Value && Shared && (UniversalRenderPipeline.asset == null || UniversalRenderPipeline.asset.msaaSampleCount <= 1);

    [HarmonyPatch(typeof(RenderGraph), nameof(RenderGraph.EndRecordingAndExecute))]
    private static class PlainSteps
    {
        private static void Prefix(RenderGraph __instance)
        {
            if (!Works)
            {
                return;
            }
            foreach (RenderGraphPass step in __instance.m_RenderPasses)
            {
                // (Not one that goes on with the dots of the step before it, or draws into several pictures without a depth: only the card's own passes can.)
                if (step.type == RenderGraphPassType.Raster && step.HasRenderAttachments() && step.fragmentInputMaxIndex < 0 && !step.hasShadingRateImage
                    && (step.colorBufferMaxIndex <= 0 || step.depthAccess.textureHandle.IsValid()))
                {
                    step.type = RenderGraphPassType.Unsafe;
                    Taken++;
                }
            }
        }
    }

    /// <summary>
    /// The copy of the picture that water and glass are seen through: the engine makes it as only a pass of the card's own can, and has a plain way for it
    /// where that can't be done. This one takes that way.
    /// </summary>
    [HarmonyPatch(typeof(CopyColorPass), nameof(CopyColorPass.RenderInternal))]
    private static class PlainCopy
    {
        private static bool Prefix(CopyColorPass __instance, RenderGraph renderGraph, in TextureHandle destination, in TextureHandle source, bool useProceduralBlit)
        {
            if (!Works)
            {
                return true;
            }
            __instance.AddDownsampleAndCopyColorRenderPass(renderGraph, in destination, in source, useProceduralBlit, CopyColorPass.k_CopyColorPassName);
            return false;
        }
    }
}
