using System.Reflection;
using HarmonyLib;
using UltimateAscent.Features;

namespace UltimateAscent.Compat;

/// <summary>
/// True Final Ascent's water (its lagoon's, its flood's) puts out a Candle that is in it for 3 s, for good, as an open flame.
/// It does not know the Torch, which burned on under water: it counts as one there too.
/// </summary>
[HarmonyPatch]
internal static class TfaTorch
{
    private static MethodBase candle;

    private static bool Prepare() => candle != null || (Tfa.Present && (candle = Find()) != null);

    private static MethodBase TargetMethod() => candle;

    private static MethodBase Find()
    {
        System.Type flood = AccessTools.TypeByName("TrueFinalAscent.FinalAscentFlood");
        MethodInfo found = flood != null ? AccessTools.Method(flood, "Candle", new[] { typeof(Item) }) : null;
        return found != null && found.IsStatic && found.ReturnType == typeof(bool) ? found : null;
    }

    private static void Postfix(Item __0, ref bool __result)
    {
        __result |= TorchItem.IsTorch(__0);
    }
}
