using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using HarmonyLib;
using UnityEngine;

namespace UltimateAscent.SmokeTest;

/// <summary>
/// What the game's own memory is full of: every object that can be reached from the static fields and the scene's behaviours,
/// counted by its type and by who holds it (the first one it is found from). Cleaning up means walking past all of these, so
/// the time it takes goes with their number. Walks by reflection for some seconds; only for looking, never while measuring.
/// </summary>
internal static class HeapCensus
{
    private sealed class SameObject : IEqualityComparer<object>
    {
        bool IEqualityComparer<object>.Equals(object a, object b) => ReferenceEquals(a, b);

        int IEqualityComparer<object>.GetHashCode(object o) => RuntimeHelpers.GetHashCode(o);
    }

    /// <summary>What a type looks like from here: its size, and the fields that lead on.</summary>
    private sealed class Shape
    {
        internal int size;
        internal FieldInfo[] links;
        internal bool leads;
    }

    private sealed class Count
    {
        internal long objects, bytes, walked;
    }

    private static readonly Dictionary<Type, Shape> shapes = new Dictionary<Type, Shape>();
    private static HashSet<object> seen;
    private static Dictionary<string, Count> byType, byOwner;

    private const BindingFlags Own = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly;

    private static int SizeOf(Type type)
    {
        if (!type.IsValueType)
        {
            return IntPtr.Size;
        }
        if (type.IsEnum)
        {
            return SizeOf(Enum.GetUnderlyingType(type));
        }
        if (type.IsPrimitive)
        {
            return type == typeof(byte) || type == typeof(sbyte) || type == typeof(bool) ? 1
                : type == typeof(short) || type == typeof(ushort) || type == typeof(char) ? 2
                : type == typeof(int) || type == typeof(uint) || type == typeof(float) ? 4 : 8;
        }
        return Math.Max(1, ShapeOf(type).size);
    }

    private static Shape ShapeOf(Type type)
    {
        if (shapes.TryGetValue(type, out Shape shape))
        {
            return shape;
        }
        shapes[type] = shape = new Shape { links = Array.Empty<FieldInfo>() };
        List<FieldInfo> links = new List<FieldInfo>();
        int size = type.IsValueType ? 0 : 16;
        for (Type at = type; at != null && at != typeof(object) && at != typeof(ValueType); at = at.BaseType)
        {
            foreach (FieldInfo field in at.GetFields(Own))
            {
                Type kind = field.FieldType;
                if (kind.IsPointer || kind.IsByRef)
                {
                    size += 8;
                    continue;
                }
                size += SizeOf(kind);
                if (Leads(kind))
                {
                    links.Add(field);
                }
            }
        }
        shape.size = size;
        shape.links = links.ToArray();
        shape.leads = links.Count > 0;
        return shape;
    }

    /// <summary>A field of this type can lead to another object.</summary>
    private static bool Leads(Type type) => !type.IsPointer && !type.IsPrimitive && !type.IsEnum && (!type.IsValueType || ShapeOf(type).leads);

    private static Count Of(Dictionary<string, Count> counts, string name)
    {
        if (!counts.TryGetValue(name, out Count count))
        {
            counts[name] = count = new Count();
        }
        return count;
    }

    private static string NameOf(Type type)
    {
        if (type.IsArray)
        {
            return NameOf(type.GetElementType()) + "[]";
        }
        return type.IsGenericType ? $"{type.Name.Split('`')[0]}<{string.Join(",", type.GetGenericArguments().Select(NameOf))}>" : type.FullName ?? type.Name;
    }

    private static void Walk(object root, string owner)
    {
        if (root == null || !seen.Add(root))
        {
            return;
        }
        Count holder = Of(byOwner, owner);
        Stack<object> open = new Stack<object>();
        open.Push(root);
        while (open.Count > 0)
        {
            object at = open.Pop();
            Type type = at.GetType();
            if (type == null || type.IsPointer || type.IsCOMObject)
            {
                continue;
            }
            long bytes;
            bool leads = false;
            if (at is string text)
            {
                bytes = 20 + 2L * text.Length;
            }
            else if (at is Array array)
            {
                Type element = type.GetElementType();
                bytes = 32 + (long)array.Length * SizeOf(element);
                leads = Leads(element);
                if (leads)
                {
                    foreach (object one in array)
                    {
                        Reach(one, element, open);
                    }
                }
            }
            else
            {
                Shape shape;
                try
                {
                    shape = ShapeOf(type);
                }
                catch (Exception)
                {
                    // (Something that is no plain object.)
                    continue;
                }
                bytes = shape.size;
                leads = shape.leads;
                Follow(at, shape, open);
            }
            bytes = (bytes + 15) & ~15L;
            holder.objects++;
            holder.bytes += bytes;
            Count kind = Of(byType, NameOf(type));
            kind.objects++;
            kind.bytes += bytes;
            if (leads)
            {
                holder.walked += bytes;
                kind.walked += bytes;
            }
        }
    }

    private static void Follow(object at, Shape shape, Stack<object> open)
    {
        foreach (FieldInfo field in shape.links)
        {
            object value;
            try
            {
                value = field.GetValue(at);
            }
            catch (Exception)
            {
                continue;
            }
            Reach(value, field.FieldType, open);
        }
    }

    private static void Reach(object value, Type declared, Stack<object> open)
    {
        if (value == null)
        {
            return;
        }
        if (declared.IsValueType)
        {
            Follow(value, ShapeOf(declared), open);
        }
        else if (seen.Add(value))
        {
            open.Push(value);
        }
    }

    /// <summary>The library's copies of the patched methods, which it keeps for an error message only: how many there are, and (if asked) let go of.</summary>
    internal static int PatchedBodies(bool letGo)
    {
        FieldInfo patchers = AccessTools.Field(typeof(HarmonyLib.Public.Patching.PatchManager), "MethodPatchers");
        FieldInfo body = AccessTools.Field(typeof(HarmonyLib.Public.Patching.ManagedMethodPatcher), "hookBody");
        int held = 0;
        foreach (object patcher in ((IDictionary)patchers.GetValue(null)).Values)
        {
            if (patcher is HarmonyLib.Public.Patching.ManagedMethodPatcher && body.GetValue(patcher) != null)
            {
                held++;
                if (letGo)
                {
                    body.SetValue(patcher, null);
                }
            }
        }
        return held;
    }

    internal static void Take(Action<string, string> say, string when)
    {
        Stopwatch clock = Stopwatch.StartNew();
        seen = new HashSet<object>(new SameObject());
        byType = new Dictionary<string, Count>();
        byOwner = new Dictionary<string, Count>();
        List<(Type type, FieldInfo field)> statics = new List<(Type, FieldInfo)>();
        foreach (Assembly assembly in AppDomain.CurrentDomain.GetAssemblies())
        {
            string name = assembly.GetName().Name;
            if (assembly.IsDynamic || name.StartsWith("Unity.Burst") || name.StartsWith("Unity.Collections"))
            {
                continue;
            }
            foreach (Type type in AccessTools.GetTypesFromAssembly(assembly))
            {
                if (type.ContainsGenericParameters || type == typeof(HeapCensus))
                {
                    continue;
                }
                try
                {
                    foreach (FieldInfo field in type.GetFields(BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly))
                    {
                        if (!field.IsLiteral && Leads(field.FieldType))
                        {
                            statics.Add((type, field));
                        }
                    }
                }
                catch (Exception)
                {
                    // A type with a part that isn't there.
                }
            }
        }
        // The patching libraries first, then the scene, then all the rest: who is found from two sides counts for the first.
        bool Library(Type type) => type.Assembly.GetName().Name is string n && (n.StartsWith("0Harmony") || n.StartsWith("MonoMod") || n.StartsWith("Mono.Cecil") || n.StartsWith("BepInEx") || n.StartsWith("HarmonyX"));
        void Roots(IEnumerable<(Type type, FieldInfo field)> fields)
        {
            foreach ((Type type, FieldInfo field) in fields)
            {
                object value;
                try
                {
                    value = field.GetValue(null);
                }
                catch (Exception)
                {
                    continue;
                }
                if (value == null)
                {
                    continue;
                }
                string owner = $"static {type.Assembly.GetName().Name}: {NameOf(type)}.{field.Name}";
                if (field.FieldType.IsValueType)
                {
                    Stack<object> open = new Stack<object>();
                    Follow(value, ShapeOf(field.FieldType), open);
                    foreach (object one in open)
                    {
                        seen.Remove(one);
                        Walk(one, owner);
                    }
                }
                else
                {
                    Walk(value, owner);
                }
            }
        }
        Roots(statics.Where(s => Library(s.type)));
        foreach (MonoBehaviour one in Resources.FindObjectsOfTypeAll<MonoBehaviour>())
        {
            Walk(one, "behaviour " + NameOf(one.GetType()));
        }
        foreach (ScriptableObject one in Resources.FindObjectsOfTypeAll<ScriptableObject>())
        {
            Walk(one, "asset " + NameOf(one.GetType()));
        }
        Roots(statics.Where(s => !Library(s.type)));
        long objects = byType.Values.Sum(c => c.objects), bytes = byType.Values.Sum(c => c.bytes), walked = byType.Values.Sum(c => c.walked);
        say("memory", $"{when}: {objects / 1000} thousand objects found with {bytes / 1048576.0:F1} MB, {walked / 1048576.0:F1} MB of them have to be walked through; {GC.GetTotalMemory(false) / 1048576.0:F0} MB in use with this count's own; looked for {clock.Elapsed.TotalSeconds:F1} s");
        foreach (KeyValuePair<string, Count> one in byOwner.OrderByDescending(p => p.Value.objects).Take(45))
        {
            say("memory", $"{when}, held by {one.Key}: {one.Value.objects} objects, {one.Value.bytes / 1048576.0:F2} MB ({one.Value.walked / 1048576.0:F2} walked)");
        }
        foreach (KeyValuePair<string, Count> one in byType.OrderByDescending(p => p.Value.objects).Take(45))
        {
            say("memory", $"{when}, of the kind {one.Key}: {one.Value.objects} objects, {one.Value.bytes / 1048576.0:F2} MB");
        }
        seen = null;
        byType = byOwner = null;
        shapes.Clear();
    }
}
