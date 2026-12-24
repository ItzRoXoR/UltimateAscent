using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

namespace UltimateAscent.Core;

/// <summary>
/// Which biomes a map has, read from the game's own map files (StreamingAssets/maps, Unity asset bundles with 16 to 32
/// maps each). The game's list of them cannot be relied on: PEAK 3.2 came with new maps and the old list. Only the few
/// parts of the file that say it are read: the map's object table, and its active biomes under its MapHandler, as the game
/// finds them once the map is loaded (<c>MapHandler.DetectBiomes</c>). Plain file reading, safe on any thread, through a few
/// buffers that are used again: new ones for every map would have the game stop to clear memory.
/// </summary>
internal static class MapFiles
{
    private const int MonoBehaviourClass = 114;

    /// <summary>A Biome component's size in the file: its object, enabled, script, empty name, MapHandler, biome type.</summary>
    private const int BiomeBytes = 48;

    /// <summary>The map's biomes in climbing order by the first letters of the game's names for them ("STAV"), or null if they cannot be read.</summary>
    internal static string Biomes(string folder, string scene)
    {
        int cut = scene.LastIndexOf('_');
        if (cut < 0 || !int.TryParse(scene.Substring(cut + 1), out int level))
        {
            return null;
        }
        foreach (string path in Directory.GetFiles(folder, "levels*.assetbundle"))
        {
            string[] range = Path.GetFileNameWithoutExtension(path).Substring("levels".Length).Split('-');
            if (range.Length == 2 && int.TryParse(range[0], out int first) && int.TryParse(range[1], out int last) && level >= first && level <= last)
            {
                lock (OneAtATime)
                {
                    using Bundle bundle = new Bundle(path);
                    return new Scene(bundle, scene).Biomes();
                }
            }
        }
        return null;
    }

    private static readonly object OneAtATime = new object();

    private static char Letter(int biome) => biome switch
    {
        0 => 'S', // Shore
        1 => 'T', // Tropics
        2 => 'A', // Alpine
        3 => 'V', // Volcano
        6 => 'M', // Mesa
        7 => 'R', // Roots
        8 => 'S', // Swamp
        _ => '?',
    };

    /// <summary>A Unity asset bundle: files inside, packed in blocks that can be read one by one.</summary>
    private sealed class Bundle : IDisposable
    {
        private readonly FileStream file;
        private readonly long[] packedAt;
        private readonly long[] plainAt;
        private readonly int[] packed;
        private readonly int[] plain;
        private readonly int[] packing;

        /// <summary>The blocks unpacked last, in buffers kept from map to map.</summary>
        private static readonly byte[][] Buffers = new byte[16][];
        private static byte[] packedBuffer = new byte[0];
        private readonly int[] held = Enumerable.Repeat(-1, Buffers.Length).ToArray();
        private readonly int[] lastUsed = new int[Buffers.Length];
        private int uses;

        /// <summary>The block read from last, and where it starts and ends.</summary>
        private byte[] block;
        private long blockFrom;
        private long blockTo;

        internal readonly Dictionary<string, (long at, long size)> Files = new Dictionary<string, (long, long)>();

        internal Bundle(string path)
        {
            file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 1 << 16, FileOptions.RandomAccess);
            byte[] head = From(0, 128);
            int at = 0;
            if (Text(head, ref at) != "UnityFS")
            {
                throw new InvalidDataException("not an asset bundle");
            }
            long version = Big(head, ref at, 4);
            Text(head, ref at);
            Text(head, ref at);
            long size = Big(head, ref at, 8);
            int indexPacked = (int)Big(head, ref at, 4);
            int indexPlain = (int)Big(head, ref at, 4);
            int flags = (int)Big(head, ref at, 4);
            long next = version >= 7 ? Align(at, 16) : at;
            bool atTheEnd = (flags & 0x80) != 0;
            byte[] index = new byte[indexPlain];
            Unpack(From(atTheEnd ? size - indexPacked : next, indexPacked), indexPacked, index, indexPlain, flags & 0x3F);
            next = atTheEnd ? next : next + indexPacked;
            if ((flags & 0x200) != 0)
            {
                next = Align(next, 16);
            }
            at = 16;
            int blocks = (int)Big(index, ref at, 4);
            packedAt = new long[blocks];
            plainAt = new long[blocks];
            packed = new int[blocks];
            plain = new int[blocks];
            packing = new int[blocks];
            long unpacked = 0;
            for (int i = 0; i < blocks; i++)
            {
                plain[i] = (int)Big(index, ref at, 4);
                packed[i] = (int)Big(index, ref at, 4);
                packing[i] = (int)Big(index, ref at, 2) & 0x3F;
                packedAt[i] = next;
                plainAt[i] = unpacked;
                next += packed[i];
                unpacked += plain[i];
            }
            int files = (int)Big(index, ref at, 4);
            for (int i = 0; i < files; i++)
            {
                long start = Big(index, ref at, 8);
                long length = Big(index, ref at, 8);
                at += 4;
                Files[Text(index, ref at)] = (start, length);
            }
        }

        public void Dispose() => file.Dispose();

        /// <summary>These bytes of what the bundle holds, unpacked.</summary>
        internal byte[] Read(long at, int count)
        {
            byte[] result = new byte[count];
            for (int done = 0; done < count;)
            {
                Open(at + done);
                int part = (int)Math.Min(count - done, blockTo - at - done);
                Buffer.BlockCopy(block, (int)(at + done - blockFrom), result, done, part);
                done += part;
            }
            return result;
        }

        internal byte Byte(ref long at)
        {
            Open(at);
            return block[at++ - blockFrom];
        }

        internal int Int(ref long at)
        {
            Open(at);
            if (at + 4 <= blockTo)
            {
                at += 4;
                return BitConverter.ToInt32(block, (int)(at - 4 - blockFrom));
            }
            return Byte(ref at) | (Byte(ref at) << 8) | (Byte(ref at) << 16) | (Byte(ref at) << 24);
        }

        internal long Long(ref long at) => (uint)Int(ref at) | ((long)Int(ref at) << 32);

        /// <summary>Has the block with this byte at hand: one of those kept, or the one unused for longest makes room for it.</summary>
        private void Open(long at)
        {
            if (at >= blockFrom && at < blockTo)
            {
                return;
            }
            int wanted = Array.BinarySearch(plainAt, at);
            wanted = wanted >= 0 ? wanted : ~wanted - 1;
            int slot = Array.IndexOf(held, wanted);
            if (slot < 0)
            {
                slot = Array.IndexOf(lastUsed, lastUsed.Min());
                held[slot] = -1;
                if (Buffers[slot] == null || Buffers[slot].Length < plain[wanted])
                {
                    Buffers[slot] = new byte[plain[wanted]];
                }
                if (packedBuffer.Length < packed[wanted])
                {
                    packedBuffer = new byte[Math.Max(packed[wanted], plain[wanted])];
                }
                Fill(packedAt[wanted], packedBuffer, packed[wanted]);
                Unpack(packedBuffer, packed[wanted], Buffers[slot], plain[wanted], packing[wanted]);
                held[slot] = wanted;
            }
            lastUsed[slot] = ++uses;
            block = Buffers[slot];
            blockFrom = plainAt[wanted];
            blockTo = blockFrom + plain[wanted];
        }

        private byte[] From(long at, int count)
        {
            byte[] data = new byte[count];
            Fill(at, data, count);
            return data;
        }

        private void Fill(long at, byte[] data, int count)
        {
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
        }

        private static void Unpack(byte[] data, int packedSize, byte[] result, int size, int how)
        {
            switch (how)
            {
                case 0:
                    Buffer.BlockCopy(data, 0, result, 0, size);
                    break;
                case 2:
                case 3:
                    UnpackLz4(data, packedSize, result, size);
                    break;
                default:
                    throw new InvalidDataException("packed in a way not known here: " + how);
            }
        }

        private static void UnpackLz4(byte[] data, int packedSize, byte[] result, int size)
        {
            int from = 0;
            int to = 0;
            while (from < packedSize)
            {
                int token = data[from++];
                int literals = token >> 4;
                if (literals == 15)
                {
                    for (int more = 255; more == 255; literals += more)
                    {
                        more = data[from++];
                    }
                }
                Buffer.BlockCopy(data, from, result, to, literals);
                from += literals;
                to += literals;
                if (from >= packedSize)
                {
                    break;
                }
                int back = data[from] | (data[from + 1] << 8);
                from += 2;
                int length = token & 15;
                if (length == 15)
                {
                    for (int more = 255; more == 255; length += more)
                    {
                        more = data[from++];
                    }
                }
                for (length += 4; length > 0; length--, to++)
                {
                    result[to] = result[to - back];
                }
            }
            if (to != size)
            {
                throw new InvalidDataException("a block did not unpack to its size");
            }
        }
    }

    /// <summary>A map's scene file in its bundle: the table of its objects, and those of them that are asked for.</summary>
    private sealed class Scene
    {
        private struct Entry
        {
            internal long at;
            internal int size;
            internal int type;
        }

        private readonly Bundle bundle;
        private readonly List<int> classes = new List<int>();

        internal Scene(Bundle bundle, string scene)
        {
            this.bundle = bundle;
            (long start, long size) = bundle.Files.First(f => f.Key == "BuildPlayer-" + scene).Value;
            byte[] head = bundle.Read(start, 48);
            int at = 8;
            long version = Big(head, ref at, 4);
            if (version < 22 || head[16] != 0)
            {
                throw new InvalidDataException("a scene file of another kind: " + version);
            }
            at = 20;
            int table = (int)Big(head, ref at, 4);
            Big(head, ref at, 8);
            data = start + Big(head, ref at, 8);
            long meta = start + 48;
            long end = meta + table;
            while (bundle.Byte(ref meta) != 0)
            {
            }
            meta += 4;
            bool described = bundle.Byte(ref meta) != 0;
            int types = bundle.Int(ref meta);
            for (int i = 0; i < types; i++)
            {
                int kind = bundle.Int(ref meta);
                meta += 3;
                meta += kind == MonoBehaviourClass ? 32 : 16;
                if (described)
                {
                    long nodes = bundle.Int(ref meta);
                    long text = bundle.Int(ref meta);
                    meta += nodes * 32 + text;
                    long uses = bundle.Int(ref meta);
                    meta += uses * 4;
                }
                classes.Add(kind);
            }
            count = bundle.Int(ref meta);
            entries = start + Align(meta - start, 4);
            if (count < 0 || entries + (long)count * EntryBytes > end)
            {
                throw new InvalidDataException("the object table does not fit");
            }
        }

        /// <summary>The object table: an entry (id, place, size, type) for each of a map's some hundred thousand objects, by id.</summary>
        private readonly long entries;
        private readonly int count;
        private readonly long data;

        private const int EntryBytes = 24;

        /// <summary>The id of the first entry of every so many: where to look for one without going through the whole table.</summary>
        private long[] steps;
        private const int StepEntries = 4096;

        private long IdAt(int index)
        {
            long at = entries + (long)index * EntryBytes;
            return bundle.Long(ref at);
        }

        private Entry EntryAt(int index)
        {
            long at = entries + (long)index * EntryBytes + 8;
            return new Entry { at = data + bundle.Long(ref at), size = bundle.Int(ref at), type = bundle.Int(ref at) };
        }

        private bool Find(long id, out Entry entry)
        {
            int step = Array.BinarySearch(steps, id);
            step = step >= 0 ? step : ~step - 1;
            int low = Math.Max(0, step) * StepEntries;
            int high = Math.Min(count, low + StepEntries) - 1;
            while (low <= high)
            {
                int middle = (low + high) >> 1;
                long here = IdAt(middle);
                if (here == id)
                {
                    entry = EntryAt(middle);
                    return true;
                }
                if (here < id)
                {
                    low = middle + 1;
                }
                else
                {
                    high = middle - 1;
                }
            }
            entry = default;
            return false;
        }

        private byte[] Data(long id) => Find(id, out Entry entry) ? bundle.Read(entry.at, entry.size) : throw new InvalidDataException("an object is missing");

        /// <summary>The id an object reference at this place holds (0 for one in another file).</summary>
        private static long Reference(byte[] data, ref int at)
        {
            int file = Int(data, ref at);
            long id = Long(data, ref at);
            return file == 0 ? id : 0;
        }

        private sealed class Place
        {
            internal bool active;
            internal long parent;
            internal readonly List<long> children = new List<long>();
        }

        private readonly Dictionary<long, Place> places = new Dictionary<long, Place>();

        /// <summary>An object's transform: the first of its components.</summary>
        private long TransformOf(long gameObject)
        {
            int at = 4;
            return Reference(Data(gameObject), ref at);
        }

        private Place At(long transform)
        {
            if (places.TryGetValue(transform, out Place place))
            {
                return place;
            }
            place = new Place();
            byte[] data = Data(transform);
            int at = 0;
            byte[] owner = Data(Reference(data, ref at));
            at += 16 + 12 + 12;
            for (int left = Int(data, ref at); left > 0; left--)
            {
                place.children.Add(Reference(data, ref at));
            }
            place.parent = Reference(data, ref at);
            // The object itself: its components, layer, name, tag, and whether it is switched on.
            at = 0;
            int components = Int(owner, ref at);
            at += components * 12 + 4;
            int name = Int(owner, ref at);
            at = (int)Align(at + name, 4);
            place.active = owner[at + 2] != 0;
            return places[transform] = place;
        }

        private bool Active(long transform)
        {
            for (; transform != 0; transform = At(transform).parent)
            {
                if (!At(transform).active)
                {
                    return false;
                }
            }
            return true;
        }

        internal string Biomes()
        {
            // What has a Biome's size and form: no name, its MapHandler in this file, a biome type. The MapHandler most of
            // them name is the map's.
            List<(long transform, long handler, int biome, int type)> found = new List<(long, long, int, int)>();
            List<Entry> likely = new List<Entry>();
            steps = new long[(count + StepEntries - 1) / StepEntries];
            for (int i = 0; i < count; i++)
            {
                if (i % StepEntries == 0)
                {
                    steps[i / StepEntries] = IdAt(i);
                }
                long size = entries + (long)i * EntryBytes + 16;
                if (bundle.Int(ref size) == BiomeBytes && classes[bundle.Int(ref size)] == MonoBehaviourClass)
                {
                    likely.Add(EntryAt(i));
                }
            }
            foreach (Entry entry in likely)
            {
                byte[] data = bundle.Read(entry.at, entry.size);
                int at = 0;
                long gameObject = Reference(data, ref at);
                at = 28;
                int name = Int(data, ref at);
                long handler = Reference(data, ref at);
                int biome = Int(data, ref at);
                if (name == 0 && biome >= 0 && biome < 32 && Find(handler, out Entry named) && classes[named.type] == MonoBehaviourClass && Find(gameObject, out _))
                {
                    found.Add((gameObject, handler, biome, entry.type));
                }
            }
            string best = null;
            foreach (IGrouping<(long handler, int type), (long gameObject, long handler, int biome, int type)> group in found
                .Select(f => (gameObject: f.transform, f.handler, f.biome, f.type)).GroupBy(f => (f.handler, f.type)))
            {
                int at = 0;
                long root = TransformOf(Reference(Data(group.Key.handler), ref at));
                List<(int part, int place, int biome)> parts = new List<(int, int, int)>();
                foreach ((long gameObject, long _, int biome, int _) in group)
                {
                    long transform = TransformOf(gameObject);
                    long parent = At(transform).parent;
                    if (parent != 0 && At(parent).parent == root && Active(transform))
                    {
                        parts.Add((At(root).children.IndexOf(parent), At(parent).children.IndexOf(transform), biome));
                    }
                }
                string code = new string(parts.OrderBy(p => p.part).ThenBy(p => p.place).Select(p => Letter(p.biome)).ToArray());
                if (code.Length == 4 && code.IndexOf('?') < 0)
                {
                    if (best != null && best != code)
                    {
                        throw new InvalidDataException("two answers: " + best + ", " + code);
                    }
                    best = code;
                }
            }
            return best;
        }
    }

    private static long Align(long at, int to) => (at + to - 1) / to * to;

    private static long Big(byte[] data, ref int at, int bytes)
    {
        long value = 0;
        for (int i = 0; i < bytes; i++)
        {
            value = (value << 8) | data[at++];
        }
        return value;
    }

    private static int Int(byte[] data, ref int at)
    {
        int value = BitConverter.ToInt32(data, at);
        at += 4;
        return value;
    }

    private static long Long(byte[] data, ref int at)
    {
        long value = BitConverter.ToInt64(data, at);
        at += 8;
        return value;
    }

    private static string Text(byte[] data, ref int at)
    {
        int end = Array.IndexOf(data, (byte)0, at);
        string text = Encoding.UTF8.GetString(data, at, end - at);
        at = end + 1;
        return text;
    }
}
