using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using UnityEngine;

namespace UltimateAscent.Core;

/// <summary>
/// A prefab, a material or a texture out of the game's own files (PEAK_Data's sharedassets files, and its resources) that the map
/// does not bring along: only maps with a Caldera hold an eruption, for one, while the game's own files have it on every computer.
/// The game never asks for such a one by name, and Unity has no way to; but it follows a reference into any of the game's files. So
/// a bundle with nothing in it but that one reference is made here, in memory, and Unity is asked for what it points at. Nothing of
/// the game's is copied.
/// </summary>
internal static class GamePrefabs
{
    private const string TypeResource = "UltimateAscent.AssetBundle_type.bin";
    private const string BundleName = "ultimate-ascent-signpost";
    private const string Entry = "assets/ultimateascent/signpost.prefab";

    private const int HeadBytes = 48;
    private const int EntryBytes = 24;
    private const int GameObjectClass = 1;
    private const int MaterialClass = 21;
    private const int TextureClass = 28;
    private const int MonoBehaviourClass = 114;

    /// <summary>Where one lies: the file, and its number in there.</summary>
    private sealed class Place
    {
        internal string file;
        internal long id;
    }

    /// <summary>One that was asked for: on its way, there (from then on, for the whole session), or not to be had.</summary>
    private sealed class Fetched
    {
        internal Task<Place> looking;
        internal AssetBundle signpost;
        internal AssetBundleRequest coming;
        internal UnityEngine.Object thing;
        internal bool failed;
    }

    private static readonly Dictionary<(int kind, string name), Fetched> fetched = new Dictionary<(int kind, string name), Fetched>();

    /// <summary>How many signposts there have been: two at a time may not have the same name.</summary>
    private static int signposts;

    private static int Kind<T>() where T : UnityEngine.Object
        => typeof(T) == typeof(GameObject) ? GameObjectClass : typeof(T) == typeof(Material) ? MaterialClass : typeof(T) == typeof(Texture2D) ? TextureClass : throw new NotSupportedException(typeof(T).Name);

    /// <summary>Where the prefab with this name lies is looked up, in the background, for when it is asked for.</summary>
    internal static void LookFor(string name) => Asked(GameObjectClass, name);

    private static Fetched Asked(int kind, string name)
    {
        if (!fetched.TryGetValue((kind, name), out Fetched one))
        {
            fetched[(kind, name)] = one = new Fetched { looking = Find(kind, name) };
        }
        return one;
    }

    /// <summary>Where the prefab lies has been looked up: asked for now, it is on its way at once.</summary>
    internal static bool Known(string name) => fetched.TryGetValue((GameObjectClass, name), out Fetched one) && one.looking.IsCompleted;

    /// <summary>
    /// The prefab, material or texture with this name, once it is there: the first time it is asked for it is looked for and read in the
    /// background (asked every frame until then); null meanwhile, and if there is none, or none like this.
    /// </summary>
    internal static T Get<T>(string name, Func<T, bool> like) where T : UnityEngine.Object
    {
        Fetched one = Asked(Kind<T>(), name);
        if (one.thing != null || one.failed)
        {
            return one.thing as T;
        }
        try
        {
            if (one.signpost == null)
            {
                if (!one.looking.IsCompleted)
                {
                    return null;
                }
                Place place = one.looking.GetAwaiter().GetResult() ?? throw new FileNotFoundException("none of the game's files has it");
                one.signpost = AssetBundle.LoadFromMemory(Signpost(place, BundleName + "-" + ++signposts));
                if (one.signpost == null)
                {
                    throw new InvalidDataException("Unity did not take the signpost to " + place.file);
                }
                one.coming = one.signpost.LoadAssetAsync<T>(Entry);
            }
            if (!one.coming.isDone)
            {
                return null;
            }
            T found = one.coming.asset as T;
            one.signpost.UnloadAsync(unloadAllLoadedObjects: false);
            if (found == null || found.name != name || !like(found))
            {
                throw new InvalidDataException(found == null ? "nothing came" : "it is another one: " + found.name);
            }
            one.thing = found;
            Plugin.Debug($"The game's {typeof(T).Name} {name} was fetched from its own files.");
        }
        catch (Exception ex)
        {
            one.failed = true;
            Plugin.Log.LogWarning($"The game's {typeof(T).Name} {name} could not be fetched from its own files: {ex.GetBaseException().Message}");
        }
        return one.thing as T;
    }

    /// <summary>Looks for one of this kind with this name, in the background (a few hundredths of a second); null if there is none.</summary>
    private static Task<Place> Find(int kind, string name)
    {
        string folder = Application.dataPath;
        return Task.Run(() =>
        {
            // (Those of the last scenes first: that is where the game's old islands are.)
            List<string> files = new List<string>(Directory.GetFiles(folder, "sharedassets*.assets"));
            files.RemoveAll(path => !Regex.IsMatch(Path.GetFileName(path), "^sharedassets[0-9]+\\.assets$"));
            files.Sort((a, b) => Number(b).CompareTo(Number(a)));
            if (kind != GameObjectClass)
            {
                files.Add(Path.Combine(folder, "resources.assets"));
            }
            foreach (string path in files)
            {
                long id = Look(path, kind, Encoding.UTF8.GetBytes(name));
                if (id != 0)
                {
                    return new Place { file = Path.GetFileName(path), id = id };
                }
            }
            return null;
        });
    }

    private static int Number(string path) => int.Parse(Regex.Match(Path.GetFileName(path), "[0-9]+").Value);

    /// <summary>The number of the object of this kind with this name (a prefab: at the top of its own tree), in one of the game's files; 0 if it has none.</summary>
    private static long Look(string path, int kind, byte[] name)
    {
        using FileStream file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 1 << 16, FileOptions.RandomAccess);
        byte[] head = Read(file, 0, HeadBytes);
        if (Big(head, 8, 4) < 22 || head[16] != 0)
        {
            throw new InvalidDataException(Path.GetFileName(path) + " is of another kind: " + Big(head, 8, 4));
        }
        byte[] table = Read(file, HeadBytes, (int)Big(head, 20, 4));
        long data = Big(head, 32, 8);
        int at = 0;
        while (table[at++] != 0)
        {
        }
        at += 4;
        bool described = table[at++] != 0;
        int[] classes = new int[Int(table, ref at)];
        for (int i = 0; i < classes.Length; i++)
        {
            classes[i] = Int(table, ref at);
            at += 3 + (classes[i] == MonoBehaviourClass ? 32 : 16);
            if (described)
            {
                int nodes = Int(table, ref at), text = Int(table, ref at);
                at += nodes * 32 + text;
                at += Int(table, ref at) * 4;
            }
        }
        int count = Int(table, ref at);
        int entries = (at + 3) / 4 * 4;
        long Id(int i) => BitConverter.ToInt64(table, entries + i * EntryBytes);
        long Start(int i) => BitConverter.ToInt64(table, entries + i * EntryBytes + 8);
        int Size(int i) => BitConverter.ToInt32(table, entries + i * EntryBytes + 16);
        int Class(int i) => classes[BitConverter.ToInt32(table, entries + i * EntryBytes + 20)];
        if (kind != GameObjectClass)
        {
            // Any other asset begins with its name.
            for (int i = 0; i < count; i++)
            {
                if (Class(i) != kind || Size(i) < 4 + name.Length)
                {
                    continue;
                }
                byte[] begins = Read(file, data + Start(i), 4 + name.Length);
                if (BitConverter.ToInt32(begins, 0) == name.Length && begins.AsSpan(4).SequenceEqual(name))
                {
                    return Id(i);
                }
            }
            return 0;
        }
        // All of the file's objects by name lie together, and are small.
        long from = long.MaxValue, to = 0;
        for (int i = 0; i < count; i++)
        {
            if (Class(i) == GameObjectClass)
            {
                from = Math.Min(from, Start(i));
                to = Math.Max(to, Start(i) + Size(i));
            }
        }
        if (to <= from || to - from > 1 << 26)
        {
            return 0;
        }
        byte[] objects = Read(file, data + from, (int)(to - from));
        for (int i = 0; i < count; i++)
        {
            if (Class(i) != GameObjectClass)
            {
                continue;
            }
            int start = (int)(Start(i) - from);
            int parts = BitConverter.ToInt32(objects, start);
            int called = start + 4 + parts * 12 + 4;
            if (parts < 1 || BitConverter.ToInt32(objects, called) != name.Length || !objects.AsSpan(called + 4, name.Length).SequenceEqual(name))
            {
                continue;
            }
            // Its first part is its place in the tree: with nothing above it, it is a prefab's (or a scene's) own top.
            long place = BitConverter.ToInt64(objects, start + 8);
            for (int k = 0; k < count; k++)
            {
                if (Id(k) == place)
                {
                    byte[] transform = Read(file, data + Start(k), Size(k));
                    int children = BitConverter.ToInt32(transform, 52);
                    if (BitConverter.ToInt64(transform, 56 + children * 12 + 4) == 0)
                    {
                        return Id(i);
                    }
                    break;
                }
            }
        }
        return 0;
    }

    /// <summary>A bundle (Unity's own format, nothing packed) whose table of contents names one thing, which lies in another file.</summary>
    private static byte[] Signpost(Place place, string called)
    {
        string version = Application.unityVersion;
        // Its one object: the table of contents, as the class described in the resource is laid out.
        byte[] contents = Written(o =>
        {
            Text(o, called);
            o.Write(1);
            Reference(o, 1, place.id);
            o.Write(1);
            Text(o, Entry);
            o.Write(0);
            o.Write(1);
            Reference(o, 1, place.id);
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
        });
        byte[] type = Resource();
        byte[] table = Written(o =>
        {
            Name(o, version);
            // For Windows, with one described class and one object of it, no scripts; and one other file: the game's.
            o.Write(19);
            o.Write((byte)1);
            o.Write(1);
            o.Write(type);
            o.Write(1);
            Align(o, 4);
            o.Write(1L);
            o.Write(0L);
            o.Write(contents.Length);
            o.Write(0);
            o.Write(0);
            o.Write(1);
            Name(o, "");
            o.Write(new byte[16]);
            o.Write(0);
            Name(o, place.file);
            o.Write(0);
            Name(o, "");
        });
        int data = (HeadBytes + table.Length + 15) / 16 * 16;
        byte[] file = Written(o =>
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
            Big(o, file.Length, 4);
            Big(o, file.Length, 4);
            Big(o, 0, 2);
            Big(o, 1, 4);
            Big(o, 0, 8);
            Big(o, file.Length, 8);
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
            o.Write(file);
        });
        return Whole(Whole(0).Length);
    }

    private static byte[] Resource()
    {
        using Stream stream = typeof(GamePrefabs).Assembly.GetManifestResourceStream(TypeResource) ?? throw new InvalidOperationException("the description of a bundle is missing from the DLL");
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

    private static long Big(byte[] data, int at, int bytes)
    {
        long value = 0;
        for (int i = 0; i < bytes; i++)
        {
            value = (value << 8) | data[at + i];
        }
        return value;
    }

    private static int Int(byte[] data, ref int at)
    {
        at += 4;
        return BitConverter.ToInt32(data, at - 4);
    }

    private static byte[] Read(FileStream file, long at, int count)
    {
        byte[] data = new byte[count];
        file.Position = at;
        for (int done = 0; done < count;)
        {
            int got = file.Read(data, done, count - done);
            if (got <= 0)
            {
                throw new EndOfStreamException();
            }
            done += got;
        }
        return data;
    }
}
