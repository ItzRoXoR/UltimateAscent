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
    private const string BundleName = "ultimate-ascent-signpost";
    private const string Entry = "assets/ultimateascent/signpost.prefab";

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
        => typeof(T) == typeof(GameObject) ? GameFile.GameObjectClass : typeof(T) == typeof(Material) ? GameFile.MaterialClass : typeof(T) == typeof(Texture2D) ? GameFile.TextureClass : throw new NotSupportedException(typeof(T).Name);

    /// <summary>Where the prefab with this name lies is looked up, in the background, for when it is asked for.</summary>
    internal static void LookFor(string name) => Asked(GameFile.GameObjectClass, name);

    private static Fetched Asked(int kind, string name)
    {
        if (!fetched.TryGetValue((kind, name), out Fetched one))
        {
            fetched[(kind, name)] = one = new Fetched { looking = Find(kind, name) };
        }
        return one;
    }

    /// <summary>Where the prefab lies has been looked up: asked for now, it is on its way at once.</summary>
    internal static bool Known(string name) => fetched.TryGetValue((GameFile.GameObjectClass, name), out Fetched one) && one.looking.IsCompleted;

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
                one.signpost = AssetBundle.LoadFromMemory(OwnBundle.Pointing(BundleName + "-" + ++signposts, Entry, place.file, place.id));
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
            if (kind != GameFile.GameObjectClass)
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
        using GameFile file = new GameFile(path);
        if (kind != GameFile.GameObjectClass)
        {
            // Any other asset begins with its name.
            for (int i = 0; i < file.Count; i++)
            {
                if (file.Class(i) != kind || file.Size(i) < 4 + name.Length)
                {
                    continue;
                }
                byte[] begins = file.Read(file.Start(i), 4 + name.Length);
                if (BitConverter.ToInt32(begins, 0) == name.Length && begins.AsSpan(4).SequenceEqual(name))
                {
                    return file.Id(i);
                }
            }
            return 0;
        }
        // All of the file's objects by name lie together, and are small.
        long from = long.MaxValue, to = 0;
        for (int i = 0; i < file.Count; i++)
        {
            if (file.Class(i) == GameFile.GameObjectClass)
            {
                from = Math.Min(from, file.Start(i));
                to = Math.Max(to, file.Start(i) + file.Size(i));
            }
        }
        if (to <= from || to - from > 1 << 26)
        {
            return 0;
        }
        byte[] objects = file.Read(from, (int)(to - from));
        for (int i = 0; i < file.Count; i++)
        {
            if (file.Class(i) != GameFile.GameObjectClass)
            {
                continue;
            }
            int start = (int)(file.Start(i) - from);
            int parts = BitConverter.ToInt32(objects, start);
            int called = start + 4 + parts * 12 + 4;
            if (parts < 1 || BitConverter.ToInt32(objects, called) != name.Length || !objects.AsSpan(called + 4, name.Length).SequenceEqual(name))
            {
                continue;
            }
            // Its first part is its place in the tree: with nothing above it, it is a prefab's (or a scene's) own top.
            long place = BitConverter.ToInt64(objects, start + 8);
            for (int k = 0; k < file.Count; k++)
            {
                if (file.Id(k) == place)
                {
                    byte[] transform = file.Read(file.Start(k), file.Size(k));
                    int children = BitConverter.ToInt32(transform, 52);
                    if (BitConverter.ToInt64(transform, 56 + children * 12 + 4) == 0)
                    {
                        return file.Id(i);
                    }
                    break;
                }
            }
        }
        return 0;
    }
}
