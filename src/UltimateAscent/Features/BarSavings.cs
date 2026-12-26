using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using UnityEngine;

namespace UltimateAscent.Features;

/// <summary>
/// "Smoother Game", the stamina bar. It moves to its new length ever more slowly, for seconds, in steps that in the end are thousandths of a dot,
/// and with each of them, that is in nearly every frame of a climb, the whole bar is laid out and drawn anew. It is where the game has it, but it
/// is only told so once that makes a quarter of a dot, or once it has come to rest.
/// </summary>
internal static class BarSavings
{
    private const float Step = 0.25f;

    /// <summary>For the tests: every step as in the game; and how many steps were shown, and how many not.</summary>
    internal static bool Off;
    internal static long Shown, Kept;

    private static bool On => Plugin.SmootherGame.Value && !Off;

    /// <summary>A part of the bar: how wide it is, and how wide it was last told to be.</summary>
    private sealed class Part
    {
        internal RectTransform of;
        internal float width;
        internal float told;
    }

    /// <summary>(A dozen of them, the statuses' too: gone through quicker than looked up.)</summary>
    private static readonly List<Part> parts = new List<Part>();

    internal static void Reset() => parts.RemoveAll(part => part.of == null);

    private static Part Of(RectTransform of)
    {
        foreach (Part part in parts)
        {
            if (ReferenceEquals(part.of, of))
            {
                return part;
            }
        }
        return null;
    }

    private static Part New(RectTransform of)
    {
        Reset();
        Part part = new Part { of = of, width = float.NaN, told = float.NaN };
        parts.Add(part);
        return part;
    }

    /// <summary>How wide a part is by now (another mod may have set it since).</summary>
    private static float Width(Part part, Vector2 shown) => part != null && part.told == shown.x ? part.width : shown.x;

    private static Vector2 Size(RectTransform of)
    {
        Vector2 shown = of.sizeDelta;
        return On ? new Vector2(Width(Of(of), shown), shown.y) : shown;
    }

    private static void SetSize(RectTransform of, Vector2 size)
    {
        if (!On)
        {
            of.sizeDelta = size;
            return;
        }
        Part part = Of(of) ?? New(of);
        Vector2 shown = of.sizeDelta;
        Tell(part, shown, Width(part, shown), size);
    }

    private static void Tell(Part part, Vector2 shown, float was, Vector2 size)
    {
        part.width = size.x;
        if (size.y == shown.y && size.x != was && Mathf.Abs(size.x - shown.x) < Step)
        {
            part.told = shown.x;
            Kept++;
            return;
        }
        part.told = size.x;
        if (size != shown || size.x != shown.x)
        {
            part.of.sizeDelta = size;
            Shown++;
        }
    }

    /// <summary>The bar itself.</summary>
    [HarmonyPatch(typeof(StaminaBar), nameof(StaminaBar.Update))]
    private static class Bar
    {
        private static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> code)
        {
            MethodInfo get = AccessTools.PropertyGetter(typeof(RectTransform), nameof(RectTransform.sizeDelta)), set = AccessTools.PropertySetter(typeof(RectTransform), nameof(RectTransform.sizeDelta));
            foreach (CodeInstruction step in code)
            {
                if (step.Calls(get) || step.Calls(set))
                {
                    step.opcode = OpCodes.Call;
                    step.operand = AccessTools.Method(typeof(BarSavings), step.Calls(get) ? nameof(Size) : nameof(SetSize));
                }
                yield return step;
            }
        }
    }

    /// <summary>The statuses on it: as the game reckons them, but from where each really is.</summary>
    [HarmonyPatch(typeof(BarAffliction), nameof(BarAffliction.UpdateAffliction))]
    private static class Statuses
    {
        private static bool Prefix(BarAffliction __instance, bool __runOriginal)
        {
            if (!__runOriginal || !On || __instance.rtf == null)
            {
                return true;
            }
            Part part = Of(__instance.rtf) ?? New(__instance.rtf);
            Vector2 shown = __instance.rtf.sizeDelta;
            float size = __instance.size, was = Width(part, shown);
            float width = size == 0f ? 0f : Mathf.Approximately(was, size) ? size : Mathf.Lerp(was, size, Mathf.Min(Time.deltaTime * 10f, 0.1f));
            Tell(part, shown, was, new Vector2(width, shown.y));
            return false;
        }
    }
}
