using System;
using System.Diagnostics;
using System.Linq;
using System.Threading.Tasks;
using HarmonyLib;
using Peak;
using Unity.Collections;
using Unity.Collections.LowLevel.Unsafe;
using UnityEngine;

namespace UltimateAscent.Features;

/// <summary>
/// How light it is at each of some 32 million points of the mountain is worked out when a map is made, and comes packed into
/// 600 pictures of one layer each. As a level begins, the game unpacks them point by point in the slowest of ways: 4-5 seconds,
/// a quarter of the whole loading, and 1.5 GB of memory asked for on the way, which is thrown away and cleaned up after. With
/// "Smoother Game" on the pictures are unpacked straight into the finished one, by all of the processor's cores at once: a
/// fraction of a second, and no memory but the finished picture's own. What comes out is the same to the last bit.
/// </summary>
internal static unsafe class QuickLight
{
    /// <summary>For the tests: the game's own way, whatever the option says; how many maps were unpacked, and how long the last one took.</summary>
    internal static bool Off;
    internal static int Unpacked { get; private set; }
    internal static double LastMilliseconds { get; private set; }

    [HarmonyPatch(typeof(CompressableLightMap), nameof(CompressableLightMap.Decompress))]
    private static class Unpacks
    {
        [HarmonyPriority(Priority.Last)]
        private static bool Prefix(ref CompressableLightMap __instance, bool __runOriginal)
        {
            if (!__runOriginal || Off || !Plugin.SmootherGame.Value)
            {
                return __runOriginal;
            }
            try
            {
                return !Unpack(ref __instance);
            }
            catch (Exception ex)
            {
                Plugin.Log.LogWarning($"The mountain's light is unpacked the game's own way: {ex.Message}");
                return true;
            }
        }
    }

    /// <summary>What the game does, quicker; false if the pictures are of another kind than expected (nothing has been changed then).</summary>
    private static bool Unpack(ref CompressableLightMap light)
    {
        int width = light.gridRes.x, height = light.gridRes.y, depth = light.gridRes.z;
        if (width % 4 != 0 || height % 4 != 0 || !Fit(light.rgbMapSlices, TextureFormat.BC6H, width, height, depth) || !Fit(light.alphaChannelSlices, TextureFormat.BC4, width, height, depth))
        {
            return false;
        }
        Stopwatch watch = Stopwatch.StartNew();
        int points = width * height;
        IntPtr[] colours = new IntPtr[depth], shades = new IntPtr[depth];
        for (int z = 0; z < depth; z++)
        {
            NativeArray<byte> colour = light.rgbMapSlices[z].GetRawTextureData<byte>(), shade = light.alphaChannelSlices[z].GetRawTextureData<byte>();
            if (colour.Length != points || shade.Length != points / 2)
            {
                return false;
            }
            colours[z] = (IntPtr)colour.GetUnsafeReadOnlyPtr();
            shades[z] = (IntPtr)shade.GetUnsafeReadOnlyPtr();
        }
        light.DestroyLastLightMap();
        // (The game makes it just so, but has all its 250 MB filled with zeros first.)
        Texture3D map = new Texture3D(width, height, depth, TextureFormat.RGBAHalf, 1, IntPtr.Zero, createUninitialized: true)
        {
            name = "LightVolumeBakeTexture",
            wrapMode = TextureWrapMode.Clamp,
            filterMode = FilterMode.Bilinear,
        };
        NativeArray<ulong> all = map.GetPixelData<ulong>(0);
        if (all.Length != points * depth)
        {
            UnityEngine.Object.DestroyImmediate(map);
            return false;
        }
        IntPtr to = (IntPtr)all.GetUnsafePtr();
        ushort[] halves = Halves();
        Parallel.For(0, depth, z => Layer((byte*)colours[z], (byte*)shades[z], (ulong*)to + (long)z * points, width, height, halves));
        map.Apply();
        light.Uncompressed = map;
        Unpacked++;
        LastMilliseconds = watch.Elapsed.TotalMilliseconds;
        Plugin.Debug($"The mountain's light unpacked: {width}x{height}x{depth} points in {LastMilliseconds:F0} ms.");
        return true;
    }

    private static bool Fit(Texture2D[] layers, TextureFormat format, int width, int height, int depth) => layers != null && layers.Length == depth
        && layers.All(layer => layer != null && layer.format == format && layer.width == width && layer.height == height && layer.mipmapCount == 1 && layer.isReadable);

    /// <summary>The 256 steps from dark to light as the finished picture holds them.</summary>
    internal static ushort[] Halves() => Enumerable.Range(0, 256).Select(step => Mathf.FloatToHalf(step / 255f)).ToArray();

    /// <summary>One layer, four points by four at a time: their colour out of 16 bytes, their brightness out of 8.</summary>
    internal static void Layer(byte* colours, byte* shades, ulong* to, int width, int height, ushort[] halves)
    {
        ulong* points = stackalloc ulong[16];
        ulong* steps = stackalloc ulong[8];
        byte* weights = stackalloc byte[16];
        for (int i = 0; i < 16; i++)
        {
            weights[i] = Weights[i];
        }
        fixed (ushort* half = halves)
        {
            for (int y = 0; y < height; y += 4, to += 3 * width)
            {
                for (int x = 0; x < width; x += 4, to += 4, colours += 16, shades += 8)
                {
                    Colours(*(ulong*)colours, *(ulong*)(colours + 8), points, weights);
                    ulong shade = *(ulong*)shades;
                    Steps((int)(shade & 255), (int)(shade >> 8 & 255), steps, half);
                    shade >>= 16;
                    ulong* row = to;
                    for (int i = 0; i < 16; i += 4, row += width)
                    {
                        row[0] = points[i] | steps[shade & 7];
                        row[1] = points[i + 1] | steps[shade >> 3 & 7];
                        row[2] = points[i + 2] | steps[shade >> 6 & 7];
                        row[3] = points[i + 3] | steps[shade >> 9 & 7];
                        shade >>= 12;
                    }
                }
            }
        }
    }

    /// <summary>The eight brightnesses of a block (BC4): its two, and those between them; or fewer between, and dark and light.</summary>
    private static void Steps(int first, int second, ulong* to, ushort* half)
    {
        to[0] = (ulong)half[first] << 48;
        to[1] = (ulong)half[second] << 48;
        if (first > second)
        {
            for (int i = 1; i < 7; i++)
            {
                to[i + 1] = (ulong)half[((7 - i) * first + i * second + 3) / 7] << 48;
            }
            return;
        }
        for (int i = 1; i < 5; i++)
        {
            to[i + 1] = (ulong)half[((5 - i) * first + i * second + 2) / 5] << 48;
        }
        to[6] = (ulong)half[0] << 48;
        to[7] = (ulong)half[255] << 48;
    }

    /// <summary>How far each step is from a block's one colour to its other, in 64ths: of eight steps (a byte each), and of sixteen.</summary>
    private const ulong EightWeights = 0x40372E251B120900UL;

    private static readonly byte[] Weights = { 0, 4, 9, 13, 17, 21, 26, 30, 34, 38, 43, 47, 51, 55, 60, 64 };

    /// <summary>Which points of a block go by its second pair of colours, a bit each, by the block's shape; and the one of them whose first bit is left out, being 0.</summary>
    private static readonly ushort[] Second =
    {
        0xCCCC, 0x8888, 0xEEEE, 0xECC8, 0xC880, 0xFEEC, 0xFEC8, 0xEC80, 0xC800, 0xFFEC, 0xFE80, 0xE800, 0xFFE8, 0xFF00, 0xFFF0, 0xF000,
        0xF710, 0x008E, 0x7100, 0x08CE, 0x008C, 0x7310, 0x3100, 0x8CCE, 0x088C, 0x3110, 0x6666, 0x366C, 0x17E8, 0x0FF0, 0x718E, 0x399C,
    };

    private static readonly byte[] Fixed = { 15, 15, 15, 15, 15, 15, 15, 15, 15, 15, 15, 15, 15, 15, 15, 15, 15, 2, 8, 2, 2, 8, 8, 15, 2, 8, 2, 2, 8, 8, 2, 2 };

    /// <summary>
    /// The sixteen colours of a block (BC6H, unsigned): one or two pairs of colours (w and x, y and z), packed in one of fourteen
    /// ways, most of them as differences from the first; and how far from the one to the other each point is.
    /// </summary>
    private static void Colours(ulong low, ulong high, ulong* to, byte* weights)
    {
        // (Bits 40 to 103, for what lies across the middle.)
        ulong mid = low >> 40 | high << 24;
        int rw, gw, bw, rx, gx, bx, ry = 0, gy = 0, by = 0, rz = 0, gz = 0, bz = 0, shape = -1, bits, red = 0, green = 0, blue = 0;
        switch ((low & 2) == 0 ? (int)(low & 1) : (int)(low & 31))
        {
            case 0:
                rw = (int)(low >> 5) & 0x3FF;
                gw = (int)(low >> 15) & 0x3FF;
                bw = (int)(low >> 25) & 0x3FF;
                rx = (int)(low >> 35) & 0x1F;
                gx = (int)(low >> 45) & 0x1F;
                bx = (int)(low >> 55) & 0x1F;
                ry = (int)(mid >> 25) & 0x1F;
                gy = (int)(low >> 41) & 0xF | (int)(low << 2) & 0x10;
                by = (int)(mid >> 21) & 0xF | (int)(low << 1) & 0x10;
                rz = (int)(mid >> 31) & 0x1F;
                gz = (int)(low >> 51) & 0xF | (int)(low >> 36) & 0x10;
                bz = (int)(low >> 50) & 0x1 | (int)(low >> 59) & 0x2 | (int)(mid >> 28) & 0x4 | (int)(mid >> 33) & 0x8 | (int)low & 0x10;
                shape = (int)(mid >> 37) & 0x1F;
                bits = 10;
                red = 27;
                green = 27;
                blue = 27;
                break;
            case 1:
                rw = (int)(low >> 5) & 0x7F;
                gw = (int)(low >> 15) & 0x7F;
                bw = (int)(low >> 25) & 0x7F;
                rx = (int)(low >> 35) & 0x3F;
                gx = (int)(low >> 45) & 0x3F;
                bx = (int)(low >> 55) & 0x3F;
                ry = (int)(mid >> 25) & 0x3F;
                gy = (int)(low >> 41) & 0xF | (int)(low >> 20) & 0x10 | (int)(low << 3) & 0x20;
                by = (int)(mid >> 21) & 0xF | (int)(low >> 10) & 0x10 | (int)(low >> 17) & 0x20;
                rz = (int)(mid >> 31) & 0x3F;
                gz = (int)(low >> 51) & 0xF | (int)(low << 1) & 0x10 | (int)(low << 1) & 0x20;
                bz = (int)(low >> 12) & 0x1 | (int)(low >> 12) & 0x2 | (int)(low >> 21) & 0x4 | (int)(low >> 29) & 0x8 | (int)(low >> 30) & 0x10 | (int)(low >> 28) & 0x20;
                shape = (int)(mid >> 37) & 0x1F;
                bits = 7;
                red = 26;
                green = 26;
                blue = 26;
                break;
            case 2:
                rw = (int)(low >> 5) & 0x3FF | (int)(low >> 30) & 0x400;
                gw = (int)(low >> 15) & 0x3FF | (int)(low >> 39) & 0x400;
                bw = (int)(low >> 25) & 0x3FF | (int)(low >> 49) & 0x400;
                rx = (int)(low >> 35) & 0x1F;
                gx = (int)(low >> 45) & 0xF;
                bx = (int)(low >> 55) & 0xF;
                ry = (int)(mid >> 25) & 0x1F;
                gy = (int)(low >> 41) & 0xF;
                by = (int)(mid >> 21) & 0xF;
                rz = (int)(mid >> 31) & 0x1F;
                gz = (int)(low >> 51) & 0xF;
                bz = (int)(low >> 50) & 0x1 | (int)(low >> 59) & 0x2 | (int)(mid >> 28) & 0x4 | (int)(mid >> 33) & 0x8;
                shape = (int)(mid >> 37) & 0x1F;
                bits = 11;
                red = 27;
                green = 28;
                blue = 28;
                break;
            case 6:
                rw = (int)(low >> 5) & 0x3FF | (int)(low >> 29) & 0x400;
                gw = (int)(low >> 15) & 0x3FF | (int)(low >> 40) & 0x400;
                bw = (int)(low >> 25) & 0x3FF | (int)(low >> 49) & 0x400;
                rx = (int)(low >> 35) & 0xF;
                gx = (int)(low >> 45) & 0x1F;
                bx = (int)(low >> 55) & 0xF;
                ry = (int)(mid >> 25) & 0xF;
                gy = (int)(low >> 41) & 0xF | (int)(mid >> 31) & 0x10;
                by = (int)(mid >> 21) & 0xF;
                rz = (int)(mid >> 31) & 0xF;
                gz = (int)(low >> 51) & 0xF | (int)(low >> 36) & 0x10;
                bz = (int)(mid >> 29) & 0x1 | (int)(low >> 59) & 0x2 | (int)(mid >> 28) & 0x4 | (int)(mid >> 33) & 0x8;
                shape = (int)(mid >> 37) & 0x1F;
                bits = 11;
                red = 28;
                green = 27;
                blue = 28;
                break;
            case 10:
                rw = (int)(low >> 5) & 0x3FF | (int)(low >> 29) & 0x400;
                gw = (int)(low >> 15) & 0x3FF | (int)(low >> 39) & 0x400;
                bw = (int)(low >> 25) & 0x3FF | (int)(low >> 50) & 0x400;
                rx = (int)(low >> 35) & 0xF;
                gx = (int)(low >> 45) & 0xF;
                bx = (int)(low >> 55) & 0x1F;
                ry = (int)(mid >> 25) & 0xF;
                gy = (int)(low >> 41) & 0xF;
                by = (int)(mid >> 21) & 0xF | (int)(low >> 36) & 0x10;
                rz = (int)(mid >> 31) & 0xF;
                gz = (int)(low >> 51) & 0xF;
                bz = (int)(low >> 50) & 0x1 | (int)(mid >> 28) & 0x2 | (int)(mid >> 28) & 0x4 | (int)(mid >> 33) & 0x8 | (int)(mid >> 31) & 0x10;
                shape = (int)(mid >> 37) & 0x1F;
                bits = 11;
                red = 28;
                green = 28;
                blue = 27;
                break;
            case 14:
                rw = (int)(low >> 5) & 0x1FF;
                gw = (int)(low >> 15) & 0x1FF;
                bw = (int)(low >> 25) & 0x1FF;
                rx = (int)(low >> 35) & 0x1F;
                gx = (int)(low >> 45) & 0x1F;
                bx = (int)(low >> 55) & 0x1F;
                ry = (int)(mid >> 25) & 0x1F;
                gy = (int)(low >> 41) & 0xF | (int)(low >> 20) & 0x10;
                by = (int)(mid >> 21) & 0xF | (int)(low >> 10) & 0x10;
                rz = (int)(mid >> 31) & 0x1F;
                gz = (int)(low >> 51) & 0xF | (int)(low >> 36) & 0x10;
                bz = (int)(low >> 50) & 0x1 | (int)(low >> 59) & 0x2 | (int)(mid >> 28) & 0x4 | (int)(mid >> 33) & 0x8 | (int)(low >> 30) & 0x10;
                shape = (int)(mid >> 37) & 0x1F;
                bits = 9;
                red = 27;
                green = 27;
                blue = 27;
                break;
            case 18:
                rw = (int)(low >> 5) & 0xFF;
                gw = (int)(low >> 15) & 0xFF;
                bw = (int)(low >> 25) & 0xFF;
                rx = (int)(low >> 35) & 0x3F;
                gx = (int)(low >> 45) & 0x1F;
                bx = (int)(low >> 55) & 0x1F;
                ry = (int)(mid >> 25) & 0x3F;
                gy = (int)(low >> 41) & 0xF | (int)(low >> 20) & 0x10;
                by = (int)(mid >> 21) & 0xF | (int)(low >> 10) & 0x10;
                rz = (int)(mid >> 31) & 0x3F;
                gz = (int)(low >> 51) & 0xF | (int)(low >> 9) & 0x10;
                bz = (int)(low >> 50) & 0x1 | (int)(low >> 59) & 0x2 | (int)(low >> 21) & 0x4 | (int)(low >> 30) & 0x8 | (int)(low >> 30) & 0x10;
                shape = (int)(mid >> 37) & 0x1F;
                bits = 8;
                red = 26;
                green = 27;
                blue = 27;
                break;
            case 22:
                rw = (int)(low >> 5) & 0xFF;
                gw = (int)(low >> 15) & 0xFF;
                bw = (int)(low >> 25) & 0xFF;
                rx = (int)(low >> 35) & 0x1F;
                gx = (int)(low >> 45) & 0x3F;
                bx = (int)(low >> 55) & 0x1F;
                ry = (int)(mid >> 25) & 0x1F;
                gy = (int)(low >> 41) & 0xF | (int)(low >> 20) & 0x10 | (int)(low >> 18) & 0x20;
                by = (int)(mid >> 21) & 0xF | (int)(low >> 10) & 0x10;
                rz = (int)(mid >> 31) & 0x1F;
                gz = (int)(low >> 51) & 0xF | (int)(low >> 36) & 0x10 | (int)(low >> 28) & 0x20;
                bz = (int)(low >> 13) & 0x1 | (int)(low >> 59) & 0x2 | (int)(mid >> 28) & 0x4 | (int)(mid >> 33) & 0x8 | (int)(low >> 30) & 0x10;
                shape = (int)(mid >> 37) & 0x1F;
                bits = 8;
                red = 27;
                green = 26;
                blue = 27;
                break;
            case 26:
                rw = (int)(low >> 5) & 0xFF;
                gw = (int)(low >> 15) & 0xFF;
                bw = (int)(low >> 25) & 0xFF;
                rx = (int)(low >> 35) & 0x1F;
                gx = (int)(low >> 45) & 0x1F;
                bx = (int)(low >> 55) & 0x3F;
                ry = (int)(mid >> 25) & 0x1F;
                gy = (int)(low >> 41) & 0xF | (int)(low >> 20) & 0x10;
                by = (int)(mid >> 21) & 0xF | (int)(low >> 10) & 0x10 | (int)(low >> 18) & 0x20;
                rz = (int)(mid >> 31) & 0x1F;
                gz = (int)(low >> 51) & 0xF | (int)(low >> 36) & 0x10;
                bz = (int)(low >> 50) & 0x1 | (int)(low >> 12) & 0x2 | (int)(mid >> 28) & 0x4 | (int)(mid >> 33) & 0x8 | (int)(low >> 30) & 0x10 | (int)(low >> 28) & 0x20;
                shape = (int)(mid >> 37) & 0x1F;
                bits = 8;
                red = 27;
                green = 27;
                blue = 26;
                break;
            case 30:
                rw = (int)(low >> 5) & 0x3F;
                gw = (int)(low >> 15) & 0x3F;
                bw = (int)(low >> 25) & 0x3F;
                rx = (int)(low >> 35) & 0x3F;
                gx = (int)(low >> 45) & 0x3F;
                bx = (int)(low >> 55) & 0x3F;
                ry = (int)(mid >> 25) & 0x3F;
                gy = (int)(low >> 41) & 0xF | (int)(low >> 20) & 0x10 | (int)(low >> 16) & 0x20;
                by = (int)(mid >> 21) & 0xF | (int)(low >> 10) & 0x10 | (int)(low >> 17) & 0x20;
                rz = (int)(mid >> 31) & 0x3F;
                gz = (int)(low >> 51) & 0xF | (int)(low >> 7) & 0x10 | (int)(low >> 26) & 0x20;
                bz = (int)(low >> 12) & 0x1 | (int)(low >> 12) & 0x2 | (int)(low >> 21) & 0x4 | (int)(low >> 29) & 0x8 | (int)(low >> 30) & 0x10 | (int)(low >> 28) & 0x20;
                shape = (int)(mid >> 37) & 0x1F;
                bits = 6;
                break;
            case 3:
                rw = (int)(low >> 5) & 0x3FF;
                gw = (int)(low >> 15) & 0x3FF;
                bw = (int)(low >> 25) & 0x3FF;
                rx = (int)(low >> 35) & 0x3FF;
                gx = (int)(low >> 45) & 0x3FF;
                bx = (int)(mid >> 15) & 0x3FF;
                bits = 10;
                break;
            case 7:
                rw = (int)(low >> 5) & 0x3FF | (int)(low >> 34) & 0x400;
                gw = (int)(low >> 15) & 0x3FF | (int)(low >> 44) & 0x400;
                bw = (int)(low >> 25) & 0x3FF | (int)(mid >> 14) & 0x400;
                rx = (int)(low >> 35) & 0x1FF;
                gx = (int)(low >> 45) & 0x1FF;
                bx = (int)(low >> 55) & 0x1FF;
                bits = 11;
                red = 23;
                green = 23;
                blue = 23;
                break;
            case 11:
                rw = (int)(low >> 5) & 0x3FF | (int)(low >> 34) & 0x400 | (int)(low >> 32) & 0x800;
                gw = (int)(low >> 15) & 0x3FF | (int)(low >> 44) & 0x400 | (int)(low >> 42) & 0x800;
                bw = (int)(low >> 25) & 0x3FF | (int)(mid >> 14) & 0x400 | (int)(low >> 52) & 0x800;
                rx = (int)(low >> 35) & 0xFF;
                gx = (int)(low >> 45) & 0xFF;
                bx = (int)(low >> 55) & 0xFF;
                bits = 12;
                red = 24;
                green = 24;
                blue = 24;
                break;
            case 15:
                rw = (int)(low >> 5) & 0x3FF | (int)(low >> 34) & 0x400 | (int)(low >> 32) & 0x800 | (int)(low >> 30) & 0x1000 | (int)(low >> 28) & 0x2000 | (int)(low >> 26) & 0x4000 | (int)(low >> 24) & 0x8000;
                gw = (int)(low >> 15) & 0x3FF | (int)(low >> 44) & 0x400 | (int)(low >> 42) & 0x800 | (int)(low >> 40) & 0x1000 | (int)(low >> 38) & 0x2000 | (int)(low >> 36) & 0x4000 | (int)(low >> 34) & 0x8000;
                bw = (int)(low >> 25) & 0x3FF | (int)(mid >> 14) & 0x400 | (int)(low >> 52) & 0x800 | (int)(low >> 50) & 0x1000 | (int)(low >> 48) & 0x2000 | (int)(low >> 46) & 0x4000 | (int)(low >> 44) & 0x8000;
                rx = (int)(low >> 35) & 0xF;
                gx = (int)(low >> 45) & 0xF;
                bx = (int)(low >> 55) & 0xF;
                bits = 16;
                red = 28;
                green = 28;
                blue = 28;
                break;
            default:
                for (int i = 0; i < 16; i++)
                {
                    to[i] = 0UL;
                }
                return;
        }
        int most = (1 << bits) - 1;
        if (red != 0)
        {
            rx = rw + (rx << red >> red) & most;
            gx = gw + (gx << green >> green) & most;
            bx = bw + (bx << blue >> blue) & most;
            ry = rw + (ry << red >> red) & most;
            gy = gw + (gy << green >> green) & most;
            by = bw + (by << blue >> blue) & most;
            rz = rw + (rz << red >> red) & most;
            gz = gw + (gz << green >> green) & most;
            bz = bw + (bz << blue >> blue) & most;
        }
        rw = Whole(rw, bits, most);
        gw = Whole(gw, bits, most);
        bw = Whole(bw, bits, most);
        rx = Whole(rx, bits, most);
        gx = Whole(gx, bits, most);
        bx = Whole(bx, bits, most);
        if (shape < 0)
        {
            ulong picks = high >> 1;
            picks = picks & 7UL | (picks & ~7UL) << 1;
            for (int i = 0; i < 16; i++, picks >>= 4)
            {
                int far = weights[picks & 15], near = 64 - far;
                to[i] = Mixed(rw * near + rx * far) | Mixed(gw * near + gx * far) << 16 | Mixed(bw * near + bx * far) << 32;
            }
            return;
        }
        ry = Whole(ry, bits, most);
        gy = Whole(gy, bits, most);
        by = Whole(by, bits, most);
        rz = Whole(rz, bits, most);
        gz = Whole(gz, bits, most);
        bz = Whole(bz, bits, most);
        ulong pick = high >> 18;
        pick = pick & 3UL | (pick & ~3UL) << 1;
        ulong before = (4UL << 3 * Fixed[shape]) - 1UL;
        pick = pick & before | (pick & ~before) << 1;
        for (int i = 0, second = Second[shape]; i < 16; i++, pick >>= 3, second >>= 1)
        {
            int far = (int)(EightWeights >> (int)(pick & 7UL) * 8) & 127, near = 64 - far;
            to[i] = (second & 1) == 0 ? Mixed(rw * near + rx * far) | Mixed(gw * near + gx * far) << 16 | Mixed(bw * near + bx * far) << 32
                : Mixed(ry * near + rz * far) | Mixed(gy * near + gz * far) << 16 | Mixed(by * near + bz * far) << 32;
        }
    }

    /// <summary>A colour's part in all of its 16 bits.</summary>
    private static int Whole(int part, int bits, int most) => bits >= 15 || part == 0 ? part : part == most ? 0xFFFF : (part << 16) + 0x8000 >> bits;

    /// <summary>What is between two of them, in 64ths, as a half-precision number's bits.</summary>
    private static ulong Mixed(int sum) => (ulong)((sum + 32 >> 6) * 31 >> 6);
}
