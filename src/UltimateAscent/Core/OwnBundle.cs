using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using UnityEngine;

namespace UltimateAscent.Core;

/// <summary>
/// An asset bundle made here, in memory (Unity's own format, nothing packed): a table of contents, and with it descriptions of
/// sounds, if any. What the table names is one of these, or lies in one of the game's own files.
/// </summary>
internal static class OwnBundle
{
    private const string TableType = "UltimateAscent.AssetBundle_type.bin", SoundType = "UltimateAscent.AudioClip_type.bin";

    private const int HeadBytes = 48;

    /// <summary>A bundle that names one thing, which lies in this other file.</summary>
    internal static byte[] Pointing(string called, string entry, string file, long id) => Made(called, new[] { (entry, 1, id) }, Array.Empty<byte[]>(), file);

    /// <summary>A bundle with these descriptions of sounds in it, named by their place in the list.</summary>
    internal static byte[] Holding(string called, IReadOnlyList<byte[]> sounds) => Made(called, sounds.Select((_, i) => (i.ToString(), 0, i + 2L)).ToArray(), sounds, null);

    /// <param name="names">What the table of contents names: a name, the file (0: this one, 1: the other), and its number in there.</param>
    private static byte[] Made(string called, (string name, int file, long id)[] names, IReadOnlyList<byte[]> sounds, string otherFile)
    {
        string version = Application.unityVersion;
        // The table of contents, as the class described in the resource is laid out.
        List<byte[]> objects = new List<byte[]>
        {
            Written(o =>
            {
                Text(o, called);
                o.Write(names.Length);
                foreach ((string _, int file, long id) in names)
                {
                    Reference(o, file, id);
                }
                o.Write(names.Length);
                for (int i = 0; i < names.Length; i++)
                {
                    Text(o, names[i].name);
                    o.Write(i);
                    o.Write(1);
                    Reference(o, names[i].file, names[i].id);
                }
                // No main asset; the runtime's compatibility; its name again; no other bundles needed, no scenes, no layout of its own; found by every kind of name.
                o.Write(0);
                o.Write(0);
                Reference(o, 0, 0);
                o.Write(1);
                Text(o, called);
                o.Write(0);
                o.Write(0);
                o.Write(0);
                o.Write(7);
                o.Write(0);
            })
        };
        objects.AddRange(sounds);
        List<long> places = new List<long>();
        byte[] contents = Written(o =>
        {
            foreach (byte[] one in objects)
            {
                Align(o, 16);
                places.Add(o.BaseStream.Position);
                o.Write(one);
            }
        });
        byte[] table = Written(o =>
        {
            Name(o, version);
            // For Windows, with the described classes, their objects by number, no scripts; and the other file, if there is one: the game's.
            o.Write(19);
            o.Write((byte)1);
            o.Write(sounds.Count > 0 ? 2 : 1);
            o.Write(Resource(TableType));
            if (sounds.Count > 0)
            {
                o.Write(Resource(SoundType));
            }
            o.Write(objects.Count);
            for (int i = 0; i < objects.Count; i++)
            {
                Align(o, 4);
                o.Write(i + 1L);
                o.Write(places[i]);
                o.Write(objects[i].Length);
                o.Write(i == 0 ? 0 : 1);
            }
            o.Write(0);
            o.Write(otherFile != null ? 1 : 0);
            if (otherFile != null)
            {
                Name(o, "");
                o.Write(new byte[16]);
                o.Write(0);
                Name(o, otherFile);
            }
            o.Write(0);
            Name(o, "");
        });
        int data = (HeadBytes + table.Length + 15) / 16 * 16;
        byte[] inside = Written(o =>
        {
            o.Write(0L);
            Big(o, 22, 4);
            o.Write(0L);
            Big(o, table.Length, 4);
            Big(o, data + contents.Length, 8);
            Big(o, data, 8);
            o.Write(0L);
            o.Write(table);
            Align(o, 16);
            o.Write(contents);
        });
        byte[] index = Written(o =>
        {
            o.Write(new byte[16]);
            Big(o, 1, 4);
            Big(o, inside.Length, 4);
            Big(o, inside.Length, 4);
            Big(o, 0, 2);
            Big(o, 1, 4);
            Big(o, 0, 8);
            Big(o, inside.Length, 8);
            Big(o, 4, 4);
            Name(o, "CAB-" + called);
        });
        byte[] Whole(long size) => Written(o =>
        {
            Name(o, "UnityFS");
            Big(o, 8, 4);
            Name(o, "5.x.x");
            Name(o, version);
            Big(o, size, 8);
            Big(o, index.Length, 4);
            Big(o, index.Length, 4);
            Big(o, 0x40, 4);
            Align(o, 16);
            o.Write(index);
            o.Write(inside);
        });
        return Whole(Whole(0).Length);
    }

    private static byte[] Resource(string name)
    {
        using Stream stream = typeof(OwnBundle).Assembly.GetManifestResourceStream(name) ?? throw new InvalidOperationException("the description of a bundle is missing from the DLL");
        using MemoryStream all = new MemoryStream();
        stream.CopyTo(all);
        return all.ToArray();
    }

    private static byte[] Written(Action<BinaryWriter> write)
    {
        using MemoryStream all = new MemoryStream();
        using BinaryWriter writer = new BinaryWriter(all);
        write(writer);
        writer.Flush();
        return all.ToArray();
    }

    private static void Align(BinaryWriter o, int to)
    {
        o.Flush();
        while (o.BaseStream.Position % to != 0)
        {
            o.Write((byte)0);
        }
    }

    /// <summary>A text as an object holds it: its length, itself, up to a whole four bytes.</summary>
    private static void Text(BinaryWriter o, string text)
    {
        byte[] bytes = Encoding.UTF8.GetBytes(text);
        o.Write(bytes.Length);
        o.Write(bytes);
        Align(o, 4);
    }

    /// <summary>A text as the files' own tables hold it: itself and a zero.</summary>
    private static void Name(BinaryWriter o, string text)
    {
        o.Write(Encoding.UTF8.GetBytes(text));
        o.Write((byte)0);
    }

    /// <summary>A reference to an object: in this file (0) or the first other one (1), by its number.</summary>
    private static void Reference(BinaryWriter o, int file, long id)
    {
        o.Write(file);
        o.Write(id);
    }

    private static void Big(BinaryWriter o, long value, int bytes)
    {
        for (int i = bytes - 1; i >= 0; i--)
        {
            o.Write((byte)(value >> (i * 8)));
        }
    }
}
