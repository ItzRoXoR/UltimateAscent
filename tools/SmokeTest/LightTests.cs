using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using UltimateAscent.Features;
using Unity.Collections;
using Unity.Collections.LowLevel.Unsafe;
using UnityEngine;

namespace UltimateAscent.SmokeTest;

/// <summary>The mountain's light, unpacked by the mod and by the game: the same, and how long each takes.</summary>
internal sealed unsafe partial class Runner
{
    /// <summary>
    /// "-Only quicklight": made-up pictures with every way a block can be packed, then the map's own light: the mod's unpacking
    /// must be the same as the game's (Unity's), bit by bit.
    /// </summary>
    private IEnumerator QuickLightChecks()
    {
        string[] way = { "two-bit 0", "two-bit 1", "2", "6", "10", "14", "18", "22", "26", "30", "3", "7", "11", "15", "19 (none)", "23 (none)", "27 (none)", "31 (none)" };
        int[] mode = { 0, 1, 2, 6, 10, 14, 18, 22, 26, 30, 3, 7, 11, 15, 19, 23, 27, 31 };
        const int Size = 256;
        System.Random random = new System.Random(142);
        ushort[] halves = QuickLight.Halves();
        long points = 0, wrong = 0;
        List<string> examples = new List<string>();
        for (int m = 0; m < mode.Length; m++)
        {
            byte[] colours = new byte[Size * Size], shades = new byte[Size * Size / 2];
            random.NextBytes(colours);
            random.NextBytes(shades);
            for (int i = 0; i < colours.Length; i += 16)
            {
                colours[i] = m < 2 ? (byte)(colours[i] & ~3 | mode[m]) : (byte)(colours[i] & ~31 | mode[m]);
                if (i % 64 == 0)
                {
                    // The ends of the scale, too: all of the colours' bits on or off.
                    for (int k = 1; k < 10; k++)
                    {
                        colours[i + k] = (byte)(i % 128 == 0 ? 0 : 255);
                    }
                }
            }
            (ulong[] theirs, ulong[] ours) = BothWays(colours, shades, Size, halves);
            int bad = 0;
            for (int i = 0; i < theirs.Length; i++)
            {
                if (theirs[i] == ours[i])
                {
                    continue;
                }
                bad++;
                if (examples.Count < 12 && bad <= 2)
                {
                    int block = i / Size / 4 * (Size / 4) + i % Size / 4;
                    examples.Add($"{way[m]}: point {i % 4},{i / Size % 4}, Unity {theirs[i]:X16}, ours {ours[i]:X16}, block {BitConverter.ToUInt64(colours, block * 16):X16} {BitConverter.ToUInt64(colours, block * 16 + 8):X16}, brightness {BitConverter.ToUInt64(shades, block * 8):X16}");
                }
            }
            points += theirs.Length;
            wrong += bad;
            if (bad > 0)
            {
                Info($"light: blocks packed the way \"{way[m]}\"", $"{bad} of {theirs.Length} points differ");
            }
            yield return null;
        }
        Check("light: every way of packing a block unpacks to what Unity makes of it", wrong == 0, $"{points} points in 18 ways, {wrong} differ{string.Concat(examples.Select(e => "\n    " + e))}");

        LightVolume volume = LightVolume.Instance();
        if (volume == null || !volume.lightMapData.HasCompressedData)
        {
            Fail("light: the map has some", "none found");
            yield break;
        }
        int before = QuickLight.Unpacked;
        Stopwatch watch = Stopwatch.StartNew();
        volume.LoadLightMapData();
        double quick = watch.Elapsed.TotalMilliseconds;
        Texture3D map = volume.lightMapData.Uncompressed;
        Check("light: the map's is unpacked by the mod", QuickLight.Unpacked == before + 1, $"{map.width}x{map.height}x{map.depth} points in {quick:0} ms ({QuickLight.LastMilliseconds:0} ms without the putting in place)");
        yield return null;
        NativeArray<ulong> kept = new NativeArray<ulong>(map.GetPixelData<ulong>(0), Allocator.Persistent);
        yield return null;
        QuickLight.Off = true;
        double slow;
        try
        {
            watch.Restart();
            volume.LoadLightMapData();
            slow = watch.Elapsed.TotalMilliseconds;
        }
        finally
        {
            QuickLight.Off = false;
        }
        yield return null;
        map = volume.lightMapData.Uncompressed;
        NativeArray<ulong> game = map.GetPixelData<ulong>(0);
        examples.Clear();
        long differ = Differences(game, kept, map.width, map.height, examples);
        Check("light: the map's is the same as the game's own", game.Length == kept.Length && differ == 0 && QuickLight.Unpacked == before + 1,
            $"{kept.Length} points, {differ} differ; the game took {slow:0} ms, the mod {quick:0}{string.Concat(examples.Select(e => "\n    " + e))}");
        Check("light: the shaders have the finished one", Shader.GetGlobalTexture("_LightMap") == map, $"{Shader.GetGlobalTexture("_LightMap")}");
        kept.Dispose();
        // Once more by the mod, so that the climb goes on with it.
        volume.LoadLightMapData();
        Info("light: once more", $"{QuickLight.LastMilliseconds:0} ms");
    }

    /// <summary>
    /// "-Only lightlook": the scout stands at the first campfires, as in the flight, and looks about; the same picture with the
    /// light as the mod unpacks it and as the game does. And where the mod's is far too bright, if it is anywhere.
    /// </summary>
    private IEnumerator LightLook()
    {
        LightVolume volume = LightVolume.Instance();
        MapHandler map = Zorro.Core.Singleton<MapHandler>.Instance;
        Protect(true);
        float hour = DayNightManager.instance.timeOfDay;
        NativeArray<ulong> kept = default;
        List<Vector3> fires = map.segments.Where(s => s != null && s.segmentCampfire != null).Select(s => s.segmentCampfire.GetComponentInChildren<Campfire>(true)).Where(f => f != null).Select(f => f.transform.position).ToList();
        try
        {
            foreach (bool game in new[] { false, true })
            {
                QuickLight.Off = game;
                volume.LoadLightMapData();
                yield return null;
                if (!game)
                {
                    kept = new NativeArray<ulong>(volume.lightMapData.Uncompressed.GetPixelData<ulong>(0), Allocator.Persistent);
                }
                else
                {
                    TooBright(volume, kept, fires);
                }
                // (The first one: nothing has to be lit for it, and the next part of the map stays away.)
                yield return WarpOnto(fires[0] + Vector3.back * 1.6f + Vector3.up * 1.2f);
                for (int turn = 0; turn < 4; turn++)
                {
                    for (float until = Time.time + 1.2f; Time.time < until;)
                    {
                        DayNightManager.instance.timeOfDay = hour;
                        Local.data.lookValues = new Vector2(turn * 90f, 4f);
                        yield return null;
                    }
                    Screenshot($"light-{(game ? "game" : "mod")}-{turn + 1}");
                    yield return null;
                }
            }
        }
        finally
        {
            QuickLight.Off = false;
            if (kept.IsCreated)
            {
                kept.Dispose();
            }
        }
        volume.LoadLightMapData();
        Protect(false);
    }

    /// <summary>Points the mod has made much brighter than the game does: how many, how much, and how far from the nearest campfire.</summary>
    private void TooBright(LightVolume volume, NativeArray<ulong> ours, List<Vector3> fires)
    {
        Texture3D map = volume.lightMapData.Uncompressed;
        NativeArray<ulong> game = map.GetPixelData<ulong>(0);
        int[] within = new int[4], all = new int[4];
        float worst = 0f, theirs = 0f;
        Vector3 worstAt = Vector3.zero;
        long different = 0;
        float Brightest(ulong point) => Mathf.Max(Mathf.HalfToFloat((ushort)point), Mathf.HalfToFloat((ushort)(point >> 16)), Mathf.HalfToFloat((ushort)(point >> 32)));
        for (int i = 0; i < game.Length; i++)
        {
            if (game[i] == ours[i])
            {
                continue;
            }
            different++;
            float is_ = Brightest(ours[i]), should = Brightest(game[i]);
            if (is_ < should + 0.5f)
            {
                continue;
            }
            Vector3 at = volume.gridOffset + (new Vector3(i % map.width, i / map.width % map.height, i / map.width / map.height) - Vector3.zero) * volume.raySpacing;
            float off = fires.Min(f => Vector3.Distance(f, at));
            within[off < 15f ? 0 : off < 40f ? 1 : off < 100f ? 2 : 3]++;
            if (is_ - should > worst - theirs)
            {
                worst = is_;
                theirs = should;
                worstAt = at;
            }
        }
        for (int i = 0; i < game.Length; i += 97)
        {
            Vector3 at = volume.gridOffset + new Vector3(i % map.width, i / map.width % map.height, i / map.width / map.height) * volume.raySpacing;
            float off = fires.Min(f => Vector3.Distance(f, at));
            all[off < 15f ? 0 : off < 40f ? 1 : off < 100f ? 2 : 3]++;
        }
        string Of(int k) => $"{within[k]} of {all[k] * 97L} points ({within[k] * 100.0 / Math.Max(1L, all[k] * 97L):0.000}%)";
        Info("light: far too bright (by more than 0.5)", $"within 15 m of a campfire {Of(0)}, to 40 m {Of(1)}, to 100 m {Of(2)}, farther {Of(3)}; the worst {worst:0.0} instead of {theirs:0.00}, at {worstAt:F0}, {fires.Min(f => Vector3.Distance(f, worstAt)):0} m from a campfire; {different} points differ at all");
        Check("light: nowhere brighter than the game makes it", within.Sum() == 0, $"{within.Sum()} points are");
    }

    private static long Differences(NativeArray<ulong> game, NativeArray<ulong> ours, int width, int height, List<string> examples)
    {
        long differ = 0;
        ulong* a = (ulong*)game.GetUnsafeReadOnlyPtr(), b = (ulong*)ours.GetUnsafeReadOnlyPtr();
        for (int i = 0, all = Math.Min(game.Length, ours.Length); i < all; i++)
        {
            if (a[i] != b[i] && differ++ < 6)
            {
                examples.Add($"point {i % width},{i / width % height},{i / width / height}: the game {a[i]:X16}, ours {b[i]:X16}");
            }
        }
        return differ;
    }

    private static (ulong[] theirs, ulong[] ours) BothWays(byte[] colours, byte[] shades, int size, ushort[] halves)
    {
        Texture2D colour = new Texture2D(size, size, TextureFormat.BC6H, false, true), shade = new Texture2D(size, size, TextureFormat.BC4, false, true);
        Texture3D map = new Texture3D(size, size, 1, TextureFormat.RGBAHalf, false);
        try
        {
            colour.LoadRawTextureData(colours);
            colour.Apply(false, false);
            shade.LoadRawTextureData(shades);
            shade.Apply(false, false);
            Color[] pixels = colour.GetPixels(), dark = shade.GetPixels();
            for (int i = 0; i < pixels.Length; i++)
            {
                pixels[i].a = dark[i].r;
            }
            map.SetPixels(pixels);
            ulong[] theirs = map.GetPixelData<ulong>(0).ToArray(), ours = new ulong[size * size];
            fixed (byte* c = colours, s = shades)
            fixed (ulong* to = ours)
            {
                QuickLight.Layer(c, s, to, size, size, halves);
            }
            return (theirs, ours);
        }
        finally
        {
            UnityEngine.Object.Destroy(colour);
            UnityEngine.Object.Destroy(shade);
            UnityEngine.Object.Destroy(map);
        }
    }
}
