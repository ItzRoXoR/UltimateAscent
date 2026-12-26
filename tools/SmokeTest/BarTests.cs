using System.Collections;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using UltimateAscent.Features;
using UnityEngine;

namespace UltimateAscent.SmokeTest;

/// <summary>For the tests: the stamina goes down as on a climb and comes back, whatever the scout does.</summary>
[HarmonyPatch(typeof(StaminaBar), nameof(StaminaBar.Update))]
internal static class StaminaMoves
{
    internal static bool On;

    /// <summary>What share of the bar goes in a second (a climb's: 3 to 6 %).</summary>
    internal static float Rate = 0.05f;

    private static void Prefix()
    {
        if (On && Character.observedCharacter != null)
        {
            Character.observedCharacter.data.currentStamina = 0.1f + Mathf.PingPong(Time.time * Rate, 0.6f);
        }
    }
}

internal sealed partial class Runner
{
    private static readonly Harmony bar = new Harmony("ultimateascent.smoketest.bar");

    /// <summary>The bar, and the search through the mountain for its shapes, as in the game.</summary>
    private static void BarAsBefore(bool on) => BarSavings.Off = ManyAtOnce.SearchOff = on;

    private static void Stamina(bool moves)
    {
        if (moves && !StaminaMoves.On)
        {
            bar.CreateClassProcessor(typeof(StaminaMoves)).Patch();
        }
        else if (!moves && StaminaMoves.On)
        {
            bar.UnpatchSelf();
        }
        StaminaMoves.On = moves;
    }

    /// <summary>The bar is where the game would have it to within a quarter of a dot, all the way, and exactly there in the end.</summary>
    private IEnumerator BarKeepsUp(string where)
    {
        StaminaBar bar = GUIManager.instance.bar;
        Character scout = Character.observedCharacter;
        float worst = 0f, game = bar.staminaBar.sizeDelta.x;
        long shown = BarSavings.Shown, kept = BarSavings.Kept;
        Stamina(true);
        for (float until = Time.time + 6f; Time.time < until;)
        {
            yield return new WaitForEndOfFrame();
            // The game's own reckoning, step by step.
            game = Mathf.Lerp(game, Mathf.Max(0f, scout.data.currentStamina * bar.fullBar.sizeDelta.x + bar.staminaBarOffset), Time.deltaTime * 10f);
            worst = Mathf.Max(worst, Mathf.Abs(game - bar.staminaBar.sizeDelta.x));
        }
        shown = BarSavings.Shown - shown;
        kept = BarSavings.Kept - kept;
        Stamina(false);
        yield return new WaitForSeconds(5f);
        float rest = Mathf.Abs(Mathf.Max(0f, scout.data.currentStamina * bar.fullBar.sizeDelta.x + bar.staminaBarOffset) - bar.staminaBar.sizeDelta.x);
        Check($"{where}: the stamina bar is where the game has it, to within a quarter of a dot, and exactly there at rest", worst < 0.26f && rest < 0.01f && kept > shown / 4,
            $"at most {worst:0.000} off, {rest:0.0000} at rest; of {shown + kept} steps {shown} shown");
    }

    /// <summary>Whose bodies the physics works on just now.</summary>
    private void AwakeBodies(string when)
    {
        Rigidbody[] bodies = FindObjectsByType<Rigidbody>(FindObjectsSortMode.None);
        Info($"bodies: {when}", $"{bodies.Length}, awake {bodies.Count(b => !b.IsSleeping() && !b.isKinematic)}, moved by hand and awake {bodies.Count(b => b.isKinematic && !b.IsSleeping())}: "
            + string.Join("; ", bodies.Where(b => !b.IsSleeping()).GroupBy(b => $"{(b.isKinematic ? "by hand " : "")}{MoveWatch.Owner(b.transform)}").OrderByDescending(g => g.Count()).Take(20).Select(g => $"{g.Count()}x {g.Key}")));
    }
}
