using System;
using System.Collections.Generic;
using System.Reflection;

namespace UltimateAscent.Compat;

/// <summary>
/// The types of other mods, by their full names. The patching library's own search goes through every type there is, twice, for
/// a name that is not where it looks first: a fifth of a second for each with a few mods installed, and the game waited for some
/// thirty of them as it started. An assembly has its types by name; asking each for one takes no time.
/// </summary>
internal static class OtherMods
{
    private static readonly Dictionary<string, Type> known = new Dictionary<string, Type>(StringComparer.Ordinal);

    /// <summary>The type with this full name (a nested one's with a + in it), or null if nothing that is loaded has it.</summary>
    internal static Type Find(string name)
    {
        if (known.TryGetValue(name, out Type found))
        {
            return found;
        }
        foreach (Assembly assembly in AppDomain.CurrentDomain.GetAssemblies())
        {
            if (assembly.IsDynamic)
            {
                continue;
            }
            try
            {
                found = assembly.GetType(name, throwOnError: false);
            }
            catch (Exception)
            {
                // (One that needs something that is not there.)
                continue;
            }
            if (found != null)
            {
                return known[name] = found;
            }
        }
        return null;
    }
}
