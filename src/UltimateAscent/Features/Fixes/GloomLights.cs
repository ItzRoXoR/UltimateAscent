using HarmonyLib;
using UltimateAscent.Core;
using UnityEngine;
using FogSafeZoneManager = global::Peak.FogSafeZoneManager;
using GloomSafeZone = global::Peak.GloomSafeZone;

namespace UltimateAscent.Features.Fixes;

/// <summary>
/// The Gloom's fog goes by the lights that burn, on every ascent. In the game each player sees farther in it beside a light
/// of any kind (all the way within 4 m of it, no farther than without one from 12 m on), and it leaves one clear patch, 7 m to
/// each side of the burning bell tower, stove or campfire nearest to the scout one plays. (Lanterns and Candles count as
/// candles and have none. There is a patch only once a bell tower has been lit since the game was started, in an earlier climb
/// too: that is what gives it its strength.) Three things went wrong with that:
/// <list type="bullet">
/// <item>Whether a light keeps the gloom and its ghosts off a scout was asked of the nearest one alone. A plain Lantern keeps
/// them off nobody: a lit one in the hand or on the back was always the nearest, and took away what a bell tower beside the
/// scout does for them. So did a Candle 8 m off: it guards within 7 m, a bell tower or a campfire within 11 m. Now whatever
/// light reaches a scout guards them. (Found on 2026-12-29, as the Candle in a teammate's hand was made a light for everyone,
/// see <see cref="ItemFixes"/>: it would have taken more scouts' bell towers away.)</item>
/// <item>The patch was only ever moved to another light that burns. With the last one out it stayed where that had been, for
/// good (the user's, 2026-12-28: a burned-out Portable Stove protected nobody any more, but the fog stayed away from it). Now
/// it closes within a second, as quickly as it opens round a bell tower. The next one that burns has it again, as ever.</item>
/// <item>What looks after both lies in the Gloom's own part of the map and goes to sleep with it, shortly after the last
/// campfire is lit. The Citadel's rising gloom is the same fog: all the way up one saw in it as beside that campfire, and in a
/// Mini Run from the last campfire on, where that part sleeps from the start, no farther beside a light than in the dark (the
/// user's, 2026-12-28). There its work goes on now.</item>
/// </list>
/// The Nadir's ghosts bring such a fog too: there all is as the game leaves it.
/// </summary>
internal static class GloomLights
{
    private const float CloseSeconds = 1f;

    /// <summary>How quickly the sight follows the lights, as the game has it in the Gloom.</summary>
    private const float SightPace = 4f;

    private static readonly int Sight = Shader.PropertyToID("GloomVisibiltyOffset");
    private static readonly int Middle = Shader.PropertyToID("SafeZonePosition");
    private static readonly int Strength = Shader.PropertyToID("GloomSafeZoneAmount");

    /// <summary>Where the patch lies while no light has it: far below the mountain.</summary>
    private static readonly Vector4 Nowhere = new Vector4(0f, -10000f, 0f, 0f);

    /// <summary>The last frame in which the game looked after it itself.</summary>
    private static int kept = -10;

    /// <summary>The sight as the game left it, while it is looked after here (null: it is not).</summary>
    private static float? asLeft;

    /// <summary>The light the patch lies round, if there is a patch.</summary>
    private static GloomSafeZone light;
    private static bool open;

    /// <summary>When that light went out (negative: it burns), and how strong the patch was then.</summary>
    private static float wentOut = -1f;
    private static float strength;

    /// <summary>For the tests: the game's way again (to compare).</summary>
    internal static bool Off;

    private static bool Asleep => Time.frameCount - kept > 1;

    /// <summary>Who asks for safety's sake gets the nearest light of those that reach the spot, or else, as in the game, the nearest of all.</summary>
    [HarmonyPatch(typeof(GloomSafeZone), nameof(GloomSafeZone.TryGetClosestSafeZone))]
    private static class WhateverReaches
    {
        private static void Postfix(Vector3 position, ref GloomSafeZone closestZone, ref float closestDistance, bool forSafety)
        {
            if (!forSafety || Off || closestZone == null || closestDistance <= closestZone.statusProtectionRadius)
            {
                return;
            }
            float nearest = float.MaxValue;
            foreach (GloomSafeZone each in GloomSafeZone.ALL_GLOOM_SAFE_ZONES)
            {
                if (each.PointInProtectionRadius(position) && Vector3.Distance(each.transform.position, position) < nearest)
                {
                    nearest = closestDistance = Vector3.Distance(each.transform.position, position);
                    closestZone = each;
                }
            }
        }
    }

    [HarmonyPatch(typeof(FogSafeZoneManager), nameof(FogSafeZoneManager.Update))]
    private static class InTheGloom
    {
        private static void Postfix(FogSafeZoneManager __instance)
        {
            kept = Time.frameCount;
            Has(__instance.closestZone);
        }
    }

    private static void Has(GloomSafeZone nearest)
    {
        if (nearest != null)
        {
            light = nearest;
            open = true;
        }
    }

    internal static void Tick()
    {
        bool on = !Off && Rules.InRun;
        if (on && Asleep && GloomUpperFog.AboveAnother && Character.localCharacterExists)
        {
            LookAfter();
        }
        else if (asLeft is float sight)
        {
            asLeft = null;
            if (Asleep)
            {
                Shader.SetGlobalFloat(Sight, sight);
            }
        }
        if (open)
        {
            Close(on);
        }
    }

    /// <summary>What the game does in the Gloom in every frame.</summary>
    private static void LookAfter()
    {
        float sight = Shader.GetGlobalFloat(Sight);
        asLeft = asLeft ?? sight;
        Shader.SetGlobalFloat(Sight, Mathf.Lerp(sight, GloomSafeZone.GetZoneVisibility(), Time.deltaTime * SightPace));
        if (GloomSafeZone.TryGetClosestSafeZone(Character.localCharacter.Center, out GloomSafeZone nearest, out _, forSafety: false))
        {
            Shader.SetGlobalVector(Middle, nearest.transform.position);
            Has(nearest);
        }
    }

    /// <summary>The patch goes with its light.</summary>
    private static void Close(bool on)
    {
        if (!on || light != null && light.isActiveAndEnabled && light.isLit)
        {
            if (wentOut >= 0f)
            {
                Shader.SetGlobalFloat(Strength, strength);
                wentOut = -1f;
            }
            return;
        }
        if (wentOut < 0f)
        {
            wentOut = Time.time;
            strength = Shader.GetGlobalFloat(Strength);
        }
        float left = 1f - (Time.time - wentOut) / CloseSeconds;
        if (left > 0f)
        {
            Shader.SetGlobalFloat(Strength, Mathf.SmoothStep(0f, strength, left));
            return;
        }
        Shader.SetGlobalVector(Middle, Nowhere);
        Shader.SetGlobalFloat(Strength, strength);
        light = null;
        open = false;
        wentOut = -1f;
    }
}
