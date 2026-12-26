using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using BepInEx;

namespace UltimateAscent.SmokeTest;

/// <summary>
/// Names for the look at a test game from outside (a program that writes down where the main thread is, a thousand times a second): it asks
/// with a file of addresses, and is told which script's method stands at each, from where to where, and how its frame on the stack is taken back.
/// </summary>
internal static class ScriptNames
{
    [DllImport("mono-2.0-bdwgc.dll")] private static extern IntPtr mono_pmip(IntPtr at);

    [DllImport("ntdll.dll")] private static extern IntPtr RtlLookupFunctionEntry(ulong at, out ulong image, IntPtr history);

    /// <summary>Answers if somebody asked (null: nobody did).</summary>
    internal static string Answer()
    {
        string asked = Path.Combine(Paths.BepInExRootPath, "UltimateAscent.SmokeTest.addresses.txt"), answer = Path.Combine(Paths.BepInExRootPath, "UltimateAscent.SmokeTest.names.txt");
        if (!File.Exists(asked))
        {
            return null;
        }
        string[] lines = File.ReadAllLines(asked);
        File.Delete(asked);
        List<string> told = new List<string>(lines.Length);
        int named = 0, framed = 0;
        foreach (string line in lines)
        {
            ulong at = Convert.ToUInt64(line, 16), begin = 0, end = 0;
            string bytes = "", name = "";
            IntPtr entry = RtlLookupFunctionEntry(at, out ulong image, IntPtr.Zero);
            if (entry != IntPtr.Zero)
            {
                begin = image + (uint)Marshal.ReadInt32(entry);
                end = image + (uint)Marshal.ReadInt32(entry, 4);
                IntPtr info = (IntPtr)(long)(image + (uint)Marshal.ReadInt32(entry, 8));
                byte[] held = new byte[4 + ((Marshal.ReadByte(info, 2) + 1) & ~1) * 2];
                Marshal.Copy(info, held, 0, held.Length);
                bytes = BitConverter.ToString(held).Replace("-", "");
                framed++;
            }
            IntPtr text = mono_pmip((IntPtr)(long)(at - 1));
            if (text != IntPtr.Zero)
            {
                name = Marshal.PtrToStringAnsi(text).Replace('\t', ' ').Replace('\n', ' ');
                named++;
            }
            told.Add($"{line}\t{begin:x}\t{end:x}\t{bytes}\t{name}");
        }
        File.WriteAllLines(answer + ".new", told);
        File.Delete(answer);
        File.Move(answer + ".new", answer);
        return $"{named} of {lines.Length} addresses have a name, {framed} a frame";
    }
}
