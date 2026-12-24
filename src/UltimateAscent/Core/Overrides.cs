using System;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.CompilerServices;
using HarmonyLib;

namespace UltimateAscent.Core;

/// <summary>
/// Remembers the original value of every game field this mod overwrites, so the values can be
/// put back when the climb ends, and so multipliers are always applied to the original value
/// instead of compounding.
/// </summary>
internal static class Overrides
{
    private sealed class Change
    {
        internal WeakReference<object> owner;
        internal MemberInfo member;
        internal object original;
        internal object applied;

        /// <summary>The field itself, if it is a plain number (see <see cref="Set(object, string, float)"/>).</summary>
        internal AccessTools.FieldRef<object, float> number;
        internal float appliedNumber;

        internal object Read(object target)
        {
            return member is FieldInfo field ? field.GetValue(target) : ((PropertyInfo)member).GetValue(target, null);
        }

        internal void Write(object target, object value)
        {
            if (member is FieldInfo field)
            {
                field.SetValue(target, value);
            }
            else
            {
                ((PropertyInfo)member).SetValue(target, value, null);
            }
        }
    }

    private static readonly Dictionary<string, MemberInfo> members = new Dictionary<string, MemberInfo>();
    private static readonly Dictionary<MemberInfo, AccessTools.FieldRef<object, float>> numbers = new Dictionary<MemberInfo, AccessTools.FieldRef<object, float>>();
    private static readonly List<Change> changes = new List<Change>();
    private static ConditionalWeakTable<object, Dictionary<string, Change>> tracked = new ConditionalWeakTable<object, Dictionary<string, Change>>();
    private static ConditionalWeakTable<object, Dictionary<string, float>> baselines = new ConditionalWeakTable<object, Dictionary<string, float>>();

    /// <summary>Sets a field/property and records its original value the first time.</summary>
    internal static void Set(object owner, string name, object value)
    {
        if (owner == null)
        {
            return;
        }
        Change change = Of(owner, name);
        if (!Equals(change.Read(owner), value))
        {
            change.Write(owner, value);
        }
        change.applied = value;
    }

    /// <summary>A whole number (it would go for a decimal one otherwise).</summary>
    internal static void Set(object owner, string name, int value) => Set(owner, name, (object)value);

    /// <summary>
    /// The same for a plain number. Many rules set theirs every frame, on hundreds of objects at once: going through
    /// <see cref="object"/> made new memory each time, and the game stands still for 0.2 s whenever it cleans that up.
    /// </summary>
    internal static void Set(object owner, string name, float value)
    {
        if (owner == null)
        {
            return;
        }
        Change change = Of(owner, name);
        if (change.number == null)
        {
            Set(owner, name, (object)value);
            return;
        }
        ref float held = ref change.number(owner);
        if (held != value)
        {
            held = value;
        }
        change.applied = null;
        change.appliedNumber = value;
    }

    /// <summary>What is remembered of this field/property of the object; its original value is taken down the first time.</summary>
    private static Change Of(object owner, string name)
    {
        Dictionary<string, Change> perOwner = tracked.GetOrCreateValue(owner);
        if (!perOwner.TryGetValue(name, out Change change))
        {
            string key = owner.GetType().FullName + ":" + name;
            if (!members.TryGetValue(key, out MemberInfo member))
            {
                for (Type type = owner.GetType(); type != null && member == null; type = type.BaseType)
                {
                    const BindingFlags flags = BindingFlags.DeclaredOnly | BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
                    member = (MemberInfo)type.GetField(name, flags) ?? type.GetProperty(name, flags);
                }
                if (member == null)
                {
                    throw new MissingMemberException(key);
                }
                members[key] = member;
            }
            change = new Change { owner = new WeakReference<object>(owner), member = member };
            change.original = change.Read(owner);
            if (member is FieldInfo field && field.FieldType == typeof(float) && !field.IsStatic)
            {
                if (!numbers.TryGetValue(member, out change.number))
                {
                    numbers[member] = change.number = AccessTools.FieldRefAccess<object, float>(field);
                }
            }
            perOwner[name] = change;
            changes.Add(change);
        }
        return change;
    }

    /// <summary>Returns the first value seen for <paramref name="key"/> on this object.</summary>
    internal static float Original(object owner, string key, float current)
    {
        Dictionary<string, float> perOwner = baselines.GetOrCreateValue(owner);
        if (!perOwner.TryGetValue(key, out float value))
        {
            value = current;
            perOwner[key] = value;
        }
        return value;
    }

    /// <summary>Restores everything that still holds the value this mod wrote.</summary>
    internal static void RestoreAll()
    {
        foreach (Change change in changes)
        {
            if (!change.owner.TryGetTarget(out object target))
            {
                continue;
            }
            if (target is UnityEngine.Object unityObject && unityObject == null)
            {
                continue;
            }
            try
            {
                if (change.number != null && change.applied == null ? change.number(target) == change.appliedNumber : Equals(change.Read(target), change.applied))
                {
                    change.Write(target, change.original);
                }
            }
            catch (Exception ex)
            {
                Plugin.Log.LogWarning("Could not restore a game value: " + ex.Message);
            }
        }
        changes.Clear();
        tracked = new ConditionalWeakTable<object, Dictionary<string, Change>>();
        baselines = new ConditionalWeakTable<object, Dictionary<string, float>>();
    }
}
