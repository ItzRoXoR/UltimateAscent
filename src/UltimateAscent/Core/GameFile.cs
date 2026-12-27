using System;
using System.IO;

namespace UltimateAscent.Core;

/// <summary>One of the game's own files (PEAK_Data's sharedassets files and its resources): the table of its objects, and any part of it. Plain file reading, safe on any thread.</summary>
internal sealed class GameFile : IDisposable
{
    internal const int GameObjectClass = 1, MaterialClass = 21, TextureClass = 28, AudioClipClass = 83, MonoBehaviourClass = 114;

    private const int HeadBytes = 48;
    private const int EntryBytes = 24;

    private readonly FileStream file;
    private readonly byte[] table;
    private readonly long data;
    private readonly int entries;
    private readonly int[] classes;

    /// <summary>By class: where in the table the sign lies by which the engine knows how such an object is laid out.</summary>
    private readonly int[] layouts;

    internal int Count { get; }

    internal GameFile(string path)
    {
        file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 1 << 16, FileOptions.RandomAccess);
        try
        {
            byte[] head = Read(0, HeadBytes);
            if (Big(head, 8, 4) < 22 || head[16] != 0)
            {
                throw new InvalidDataException(Path.GetFileName(path) + " is of another kind: " + Big(head, 8, 4));
            }
            table = Read(HeadBytes, (int)Big(head, 20, 4));
            data = Big(head, 32, 8);
            int at = 0;
            while (table[at++] != 0)
            {
            }
            at += 4;
            bool described = table[at++] != 0;
            classes = new int[Int(ref at)];
            layouts = new int[classes.Length];
            for (int i = 0; i < classes.Length; i++)
            {
                classes[i] = Int(ref at);
                at += 3 + (classes[i] == MonoBehaviourClass ? 32 : 16);
                layouts[i] = at - 16;
                if (described)
                {
                    int nodes = Int(ref at), text = Int(ref at);
                    at += nodes * 32 + text;
                    at += Int(ref at) * 4;
                }
            }
            Count = Int(ref at);
            entries = (at + 3) / 4 * 4;
        }
        catch
        {
            file.Dispose();
            throw;
        }
    }

    public void Dispose() => file.Dispose();

    /// <summary>An object's number, where it begins, its size and its class.</summary>
    internal long Id(int i) => BitConverter.ToInt64(table, entries + i * EntryBytes);
    internal long Start(int i) => data + BitConverter.ToInt64(table, entries + i * EntryBytes + 8);
    internal int Size(int i) => BitConverter.ToInt32(table, entries + i * EntryBytes + 16);
    internal int Class(int i) => classes[BitConverter.ToInt32(table, entries + i * EntryBytes + 20)];

    /// <summary>The objects of this class are laid out as this sign says.</summary>
    internal bool LaidOut(int kind, byte[] sign)
    {
        int type = Array.IndexOf(classes, kind);
        return type >= 0 && table.AsSpan(layouts[type], sign.Length).SequenceEqual(sign);
    }

    internal byte[] Read(long at, int count)
    {
        byte[] bytes = new byte[count];
        file.Position = at;
        for (int done = 0; done < count;)
        {
            int got = file.Read(bytes, done, count - done);
            if (got <= 0)
            {
                throw new EndOfStreamException();
            }
            done += got;
        }
        return bytes;
    }

    private int Int(ref int at)
    {
        at += 4;
        return BitConverter.ToInt32(table, at - 4);
    }

    private static long Big(byte[] bytes, int at, int count)
    {
        long value = 0;
        for (int i = 0; i < count; i++)
        {
            value = (value << 8) | bytes[at + i];
        }
        return value;
    }
}
