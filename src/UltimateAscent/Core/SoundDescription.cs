using System;
using System.Text;

namespace UltimateAscent.Core;

/// <summary>
/// What one of the engine's files says of a sound: all but the sound itself, which lies in another file. (Its name; how it is
/// loaded, channels, frequency, bits, length; tracker, ambisonic; number; loaded along with what uses it, in the background, an
/// old kind; the file it lies in, where and how long; how it is packed.)
/// </summary>
internal sealed class SoundDescription
{
    /// <summary>The engine's sign for how a sound is laid out in its files, in the version these lines were written for.</summary>
    internal static readonly byte[] Layout = { 0x57, 0xA6, 0x37, 0x0A, 0x00, 0x1D, 0x54, 0x49, 0xAB, 0xD3, 0x7C, 0x21, 0x84, 0xEC, 0x51, 0x38 };

    internal byte[] Bytes { get; }
    internal string Name { get; }
    internal string Source { get; }
    internal int Channels { get; }
    internal int Frequency { get; }
    internal float Length { get; }

    /// <summary>It is unpacked as a whole before it is heard, by the thread everything waits for.</summary>
    internal bool HoldsUp { get; }

    /// <summary>Where the mark lies that has it unpacked in the background instead.</summary>
    internal int Mark { get; }

    private SoundDescription(byte[] bytes, string name, string source, int fields)
    {
        Bytes = bytes;
        Name = name;
        Source = source;
        Channels = BitConverter.ToInt32(bytes, fields + 4);
        Frequency = BitConverter.ToInt32(bytes, fields + 8);
        Length = BitConverter.ToSingle(bytes, fields + 16);
        Mark = fields + 29;
        HoldsUp = BitConverter.ToInt32(bytes, fields) == 0 && bytes[Mark] == 0;
    }

    /// <summary>Null if these bytes make no sense as one, down to the last of them.</summary>
    internal static SoundDescription Read(byte[] bytes)
    {
        int at = 0;
        string name = Text(bytes, ref at);
        int fields = at;
        if (name == null || at + 36 > bytes.Length)
        {
            return null;
        }
        at = fields + 32;
        string source = Text(bytes, ref at);
        if (source == null || at + 20 != bytes.Length || bytes[fields + 28] > 1 || bytes[fields + 29] > 1 || bytes[fields + 30] > 1 || bytes[fields + 31] != 0)
        {
            return null;
        }
        SoundDescription sound = new SoundDescription(bytes, name, source, fields);
        return sound.Channels is >= 1 and <= 8 && sound.Frequency is >= 4000 and <= 192000 && sound.Length is > 0f and < 7200f ? sound : null;
    }

    /// <summary>A text and what fills it up to four bytes; null if there is none like that here.</summary>
    private static string Text(byte[] bytes, ref int at)
    {
        if (at + 4 > bytes.Length)
        {
            return null;
        }
        int length = BitConverter.ToInt32(bytes, at), begins = at + 4;
        if (length <= 0 || length > bytes.Length - begins)
        {
            return null;
        }
        at = (begins + length + 3) / 4 * 4;
        return Encoding.UTF8.GetString(bytes, begins, length);
    }
}
