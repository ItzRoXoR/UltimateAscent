using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace UltimateAscent.Features;

/// <summary>
/// "Smoother Game", what the graphics card is told of each point of the ribbons that particles draw behind them. The engine keeps a megabyte of the card's memory ready for all the ribbons
/// in view together (and another for all the clouds of particles: see <see cref="FarGeysers"/> and <see cref="AlpineSnowfall"/>). Once they need more, a new piece is made for them in every
/// frame and let go of again, which holds the game up for 0.7 ms. So it was in a gust of wind in the Tropics, whose streaks need 0.6 MB, with the light over an amulet's statue and the tails
/// of the fireflies in view. Those two only glow: nothing in their looks asks which way they face, a third of all that is told of them. (The light is also drawn through fewer points, see
/// <see cref="SmallSavings"/>.)
/// </summary>
internal static class LeanPoints
{
    /// <summary>The looks that make no use of which way a ribbon faces. (Taken apart.)</summary>
    private static readonly HashSet<string> glows = new HashSet<string> { "FuckassAdditive", "Particles/Standard Unlit" };

    private static readonly List<ParticleSystemVertexStream> everything = new List<ParticleSystemVertexStream>
    {
        ParticleSystemVertexStream.Position, ParticleSystemVertexStream.Normal, ParticleSystemVertexStream.Color, ParticleSystemVertexStream.UV,
    };

    private static readonly List<ParticleSystemVertexStream> enough = everything.Where(told => told != ParticleSystemVertexStream.Normal).ToList();

    private static readonly HashSet<ParticleSystemRenderer> ribbons = new HashSet<ParticleSystemRenderer>();
    private static bool lean;

    /// <summary>For the tests: everything told, as in the game; and how many there are.</summary>
    internal static bool Off;
    internal static int Count => ribbons.Count;

    /// <summary>All of a new scene's, those that sleep too.</summary>
    internal static void Listen() => SceneManager.sceneLoaded += (scene, _) =>
    {
        try
        {
            ribbons.RemoveWhere(r => r == null);
            List<ParticleSystemVertexStream> told = new List<ParticleSystemVertexStream>();
            foreach (ParticleSystemRenderer cloud in UnityEngine.Object.FindObjectsByType<ParticleSystemRenderer>(FindObjectsInactive.Include, FindObjectsSortMode.None))
            {
                Material look = cloud.trailMaterial;
                if (look == null || look.shader == null || !glows.Contains(look.shader.name))
                {
                    continue;
                }
                cloud.GetActiveTrailVertexStreams(told);
                if (told.SequenceEqual(everything) && ribbons.Add(cloud))
                {
                    lean = false;
                }
            }
        }
        catch (Exception ex)
        {
            // (Others listen to the engine's word here too.)
            Plugin.Log.LogError($"Looking through '{scene.name}' for ribbons that only glow failed: {ex}");
        }
    };

    /// <summary>Every frame: the option may be switched in the middle of a climb.</summary>
    internal static void Tick()
    {
        if (ribbons.Count == 0 || lean == (Plugin.SmootherGame.Value && !Off))
        {
            return;
        }
        lean = !lean;
        foreach (ParticleSystemRenderer cloud in ribbons)
        {
            if (cloud != null)
            {
                cloud.SetActiveTrailVertexStreams(lean ? enough : everything);
            }
        }
    }
}
