using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

namespace UltimateAscent.Core;

/// <summary>
/// A file with maps as the engine is to read it: byte for byte the game's own, but for a mark on each of the maps' long sounds.
/// As a map wakes up, its surf, wind, trees and music are unpacked, ten to twenty minutes of sound, by the one thread everything
/// waits for: 4 seconds and more in a single frame. The engine has a thread of its own for that, but uses it only for a sound
/// that is marked so, and the mark has to be there as the sound is read. So the engine gets the file through this, which hands
/// out the marks along with the rest. The file itself stays as it is.
/// </summary>
internal sealed class MapStream : Stream
{
    /// <summary>A sound this long (s) is worth it; the shorter ones are unpacked in no time, and are there at once as something happens.</summary>
    internal const float LongSound = 5f;

    /// <summary>A part of what is handed out: where it begins in there, and what it is: a part of the file (from there on), or bytes of its own.</summary>
    private struct Piece
    {
        internal long begins;
        internal long length;
        internal long inFile;
        internal byte[] own;
    }

    /// <summary>What a file is to be handed out as.</summary>
    internal sealed class Plan
    {
        private readonly List<Piece> pieces = new List<Piece>();

        internal long Length { get; private set; }
        internal int Sounds { get; private set; }
        internal int Marked { get; private set; }

        /// <summary>Worked out from the file's index and the few of its blocks that hold what the sounds are (not the sounds themselves).</summary>
        internal Plan(string path)
        {
            lock (MapFiles.OneAtATime)
            {
                using MapFiles.Bundle bundle = new MapFiles.Bundle(path);
                SortedDictionary<int, byte[]> changed = new SortedDictionary<int, byte[]>();
                foreach (long mark in Marks(bundle))
                {
                    byte[] block = bundle.BlockWith(mark, out int number, out long from);
                    if (!changed.ContainsKey(number))
                    {
                        changed.Add(number, block);
                    }
                    changed[number][mark - from] = 1;
                    Marked++;
                }
                Lay(bundle, changed);
            }
        }

        private void Lay(MapFiles.Bundle bundle, SortedDictionary<int, byte[]> changed)
        {
            // The changed blocks are handed out unpacked; the index says so, and is not packed either.
            byte[] index = (byte[])bundle.Index.Clone();
            foreach (KeyValuePair<int, byte[]> block in changed)
            {
                int entry = MapFiles.Bundle.BlocksAt + block.Key * MapFiles.Bundle.BlockEntry;
                Put(index, entry + 4, block.Value.Length, 4);
                index[entry + 9] = (byte)(index[entry + 9] & ~0x3F);
            }
            long begins = bundle.IndexAtTheEnd ? bundle.IndexAt : bundle.IndexAt + index.Length;
            byte[] top = new byte[bundle.BlocksAligned ? MapFiles.Align(begins, 16) : begins];
            Buffer.BlockCopy(bundle.Head, 0, top, 0, bundle.HeadEnd);
            if (!bundle.IndexAtTheEnd)
            {
                Buffer.BlockCopy(index, 0, top, (int)bundle.IndexAt, index.Length);
            }
            Add(new Piece { length = top.Length, own = top });
            int next = 0;
            foreach (KeyValuePair<int, byte[]> block in changed)
            {
                AddBlocks(bundle, next, block.Key);
                Add(new Piece { length = block.Value.Length, own = block.Value });
                next = block.Key + 1;
            }
            AddBlocks(bundle, next, bundle.Blocks);
            if (bundle.IndexAtTheEnd)
            {
                Add(new Piece { length = index.Length, own = index });
            }
            else
            {
                Add(new Piece { length = bundle.Size - bundle.PackedAt(bundle.Blocks), inFile = bundle.PackedAt(bundle.Blocks) });
            }
            Put(top, bundle.SizesAt, Length, 8);
            Put(top, bundle.SizesAt + 8, index.Length, 4);
            Put(top, bundle.SizesAt + 12, index.Length, 4);
            Put(top, bundle.SizesAt + 16, bundle.Flags & ~0x3F, 4);
        }

        private void AddBlocks(MapFiles.Bundle bundle, int from, int to)
            => Add(new Piece { length = bundle.PackedAt(to) - bundle.PackedAt(from), inFile = bundle.PackedAt(from) });

        private void Add(Piece piece)
        {
            if (piece.length > 0)
            {
                piece.begins = Length;
                pieces.Add(piece);
                Length += piece.length;
            }
        }

        internal MapStream Open(string path) => new MapStream(path, pieces.ToArray(), Length);

        /// <summary>Where the marks of the long sounds lie in what the bundle holds.</summary>
        private IEnumerable<long> Marks(MapFiles.Bundle bundle)
        {
            foreach ((long start, long _) in bundle.Files.Where(file => file.Key.EndsWith(".sharedAssets", StringComparison.OrdinalIgnoreCase)).Select(file => file.Value))
            {
                foreach (MapFiles.Objects.Entry entry in new MapFiles.Objects(bundle, start).Of(GameFile.AudioClipClass, SoundDescription.Layout))
                {
                    Sounds++;
                    SoundDescription sound = SoundDescription.Read(bundle.Read(entry.at, entry.size));
                    if (sound != null && sound.HoldsUp && sound.Length >= LongSound && sound.Source.StartsWith("archive:/", StringComparison.Ordinal))
                    {
                        yield return entry.at + sound.Mark;
                    }
                }
            }
        }

        private static void Put(byte[] data, int at, long value, int bytes)
        {
            for (int i = 0; i < bytes; i++)
            {
                data[at + i] = (byte)(value >> (8 * (bytes - 1 - i)));
            }
        }
    }

    private readonly FileStream file;
    private readonly Piece[] pieces;
    private long position;

    /// <summary>The piece read from last.</summary>
    private int current;

    private MapStream(string path, Piece[] pieces, long length)
    {
        this.pieces = pieces;
        Length = length;
        file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 1, FileOptions.RandomAccess);
    }

    /// <summary>(The engine asks from several threads, but only ever one of them at a time.)</summary>
    public override int Read(byte[] buffer, int offset, int count)
    {
        int done = 0;
        while (done < count && position < Length)
        {
            Piece piece = pieces[current];
            if (position < piece.begins || position >= piece.begins + piece.length)
            {
                piece = pieces[current = PieceWith(position)];
            }
            long within = position - piece.begins;
            int part = (int)Math.Min(count - done, piece.length - within);
            if (piece.own != null)
            {
                Buffer.BlockCopy(piece.own, (int)within, buffer, offset + done, part);
            }
            else
            {
                if (file.Position != piece.inFile + within)
                {
                    file.Position = piece.inFile + within;
                }
                part = file.Read(buffer, offset + done, part);
                if (part <= 0)
                {
                    break;
                }
            }
            done += part;
            position += part;
        }
        return done;
    }

    private int PieceWith(long at)
    {
        int low = 0, high = pieces.Length - 1;
        while (low < high)
        {
            int middle = (low + high + 1) / 2;
            if (pieces[middle].begins <= at)
            {
                low = middle;
            }
            else
            {
                high = middle - 1;
            }
        }
        return low;
    }

    public override long Seek(long offset, SeekOrigin origin)
        => position = origin == SeekOrigin.Begin ? offset : origin == SeekOrigin.Current ? position + offset : Length + offset;

    public override long Position { get => position; set => position = value; }
    public override long Length { get; }
    public override bool CanRead => true;
    public override bool CanSeek => true;
    public override bool CanWrite => false;

    public override void Flush()
    {
    }

    public override void SetLength(long value) => throw new NotSupportedException();
    public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            file.Dispose();
        }
        base.Dispose(disposing);
    }
}
