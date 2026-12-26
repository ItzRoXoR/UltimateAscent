using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using HarmonyLib;
using Photon.Pun;
using UltimateAscent.Core;
using UnityEngine;
using Zorro.Core;
using Object = UnityEngine.Object;

namespace UltimateAscent.Features;

/// <summary>
/// Much of what a climb needs is loaded or made only as it is first used, and the game stands still for it: a sound's data as
/// it is first heard (4-5 ms for each second of it: the bees' over their hives 180, the music of a new place 300-400, a place's
/// title 140-240), the first snake and goat, this mod's own code as it first runs. With "Smoother Game" on it is got ready
/// ahead, while there is nothing to be seen: the sounds of the items and the scouts, which stay, once a game as the airport
/// comes, the music while the level is being read from the disk, what belongs to the map while the screen stays closed for the
/// scout to settle, and what belongs to the Nadir behind the white screen on the way there.
/// What does not fit in is left to its first use, as before; only the mod's code goes on being got ready afterwards, hardly a
/// millisecond a frame. (With it: what the patching library keeps of every patched method for the text of an error is let go;
/// the memory's cleanup walked through all of it each time.)
/// </summary>
internal static class WarmUp
{
    /// <summary>
    /// So much of a frame (ms): while the level is being read, and while the screen waits closed for the scout to settle; as soon
    /// as the level is there, before the scout has come (the picture stands still for that anyway); as the screen opens (a
    /// sixtieth of a second a frame at most, however long that takes: long frames would keep it closed longer); while the
    /// scout's eyes are shut; and in the open.
    /// </summary>
    internal const double Reading = 45.0, AtOnce = 1500.0, Opening = 6.0, EyesShut = 25.0, Open = 1.0;

    /// <summary>The last of the time the screen is closed is left alone (s), for the memory to be cleaned up (see <see cref="QuietCleanup"/>).</summary>
    private const float LeftAlone = 0.45f;

    /// <summary>
    /// The sounds got ready for a climb take up this much memory at most (MB), and those that stay from climb to climb; most of it
    /// they would take up in the climb too, as they are heard. A computer with little memory gets half of it ready.
    /// </summary>
    private static readonly float SoundsAtMost = 192f * Share, LastingAtMost = 144f * Share;
    private static float Share => SystemInfo.systemMemorySize < 12000 ? 0.5f : 1f;

    /// <summary>A shorter effect (s) hardly holds anything up as it is first heard, unless many are heard at once.</summary>
    private const float LongEffect = 1f;

    /// <summary>A longer one (s) is music or a place's, not an effect.</summary>
    private const float LongestEffect = 60f;

    private enum Stage
    {
        None,

        /// <summary>The level is being read, behind the closed screen.</summary>
        Loading,

        /// <summary>It is there, its scout is still to come.</summary>
        NewScene,

        Arrived
    }

    private sealed class Job
    {
        internal string what;
        internal int order;
        internal IEnumerator work;

        /// <summary>Done as soon as the level is there, before its scout comes.</summary>
        internal bool atOnce;

        internal bool inTheOpen;
        internal double took;
    }

    /// <summary>A job waits for something: the others may go on meanwhile.</summary>
    private static readonly object Later = new object();

    private static readonly List<Job> jobs = new List<Job>();
    private static readonly Stopwatch frame = new Stopwatch();

    /// <summary>What was got ready and is kept from climb to climb, as long as the next one can use it.</summary>
    private static readonly HashSet<AudioClip> music = new HashSet<AudioClip>(), titles = new HashSet<AudioClip>();

    private static Stage stage;
    private static float closedFor = 3f, closedUntil, memory, lastingMemory;
    private static bool waitsForScout;
    private static bool bodiesMade, translated, broughtAlong;

    /// <summary>Those that stay, still to be got ready, in this order (null: not gathered yet).</summary>
    private static Queue<AudioClip> lasting;

    /// <summary>
    /// The places of the level that is being loaded ("STAV"), from its own file. (The game's own list of them is an older
    /// version's in PEAK 3.2, wrong for every map.)
    /// </summary>
    private static Task<string> places;

    /// <summary>How much of a frame the engine takes for the level by itself, while this mod has raised it (see <see cref="Evenly"/>).</summary>
    private static ThreadPriority? engines;

    /// <summary>For the tests: what was got ready for this scene, and how long it took.</summary>
    internal static readonly List<string> Said = new List<string>();
    internal static double Milliseconds { get; private set; }
    internal static bool Busy => jobs.Count > 0;

    /// <summary>The scout has come, and the loading screen stays closed for so much longer (s). 0 or less otherwise.</summary>
    internal static float ClosedFor => stage == Stage.Arrived && LoadingScreenHandler.loading ? closedUntil - Time.realtimeSinceStartup : 0f;

    /// <summary>When it opens, or has opened last.</summary>
    internal static float ClosedUntil => closedUntil;

    /// <summary>
    /// The scout has come, and for so much longer (s) nothing is to be seen of the climb: the loading screen stays closed, or
    /// the scout's eyes are shut. 0 or less otherwise.
    /// </summary>
    internal static float UnseenFor
    {
        get
        {
            Character me = Character.localCharacter;
            return stage != Stage.Arrived || me == null ? -1f : Mathf.Max(me.data.passedOutOnTheBeach, ClosedFor);
        }
    }

    /// <summary>What of a frame (ms) work like this may take while nothing is to be seen of the climb (see <see cref="UnseenFor"/>).</summary>
    internal static double UnseenShare => !LoadingScreenHandler.loading ? EyesShut : ClosedFor > 0f ? Reading : Opening;

    [HarmonyPatch(typeof(LoadingScreenHandler), nameof(LoadingScreenHandler.LoadSceneProcess))]
    private static class HowLongClosed
    {
        private static void Prefix(bool yieldForCharacterSpawn, float extraYieldTimeOnEnd)
        {
            waitsForScout = yieldForCharacterSpawn;
            closedFor = extraYieldTimeOnEnd;
            closedUntil = 0f;
        }
    }

    /// <summary>The way to the Nadir leads through a white screen, closed for three seconds and more from the moment it is there.</summary>
    [HarmonyPatch(typeof(Peak.VoidBiome), nameof(Peak.VoidBiome.Activate))]
    private static class IntoTheNadir
    {
        private static void Postfix()
        {
            if (stage == Stage.Arrived && LoadingScreenHandler.loading)
            {
                closedUntil = Time.realtimeSinceStartup + 2.6f;
                if (Plugin.SmootherGame.Value)
                {
                    Add("the Nadir's sounds", 0, Nadir());
                }
            }
        }
    }

    /// <summary>The screen has closed, and a level begins to load.</summary>
    [HarmonyPatch(typeof(LoadingScreenHandler), nameof(LoadingScreenHandler.EnsureBundleLoaded))]
    private static class LevelBegins
    {
        private static void Prefix(string sceneName)
        {
            stage = Stage.Loading;
            jobs.Clear();
            Said.Clear();
            Milliseconds = 0.0;
            memory = 0f;
            if (!Plugin.SmootherGame.Value)
            {
                return;
            }
            try
            {
                if (sceneName != null && sceneName.StartsWith(MapBaker.GeneratedLevelPrefix, StringComparison.Ordinal))
                {
                    string folder = Application.streamingAssetsPath + "/maps";
                    places = Task.Run(() => MapFiles.Biomes(folder, sceneName));
                    // (Before the level begins to be read: later each would wait for all of that.)
                    if (StrayEruptions.FetchAhead())
                    {
                        Add("the eruptions", 5, Eruptions(true));
                    }
                    foreach (string name in Swarming.Concat(Visiting).Append("Character"))
                    {
                        Prefab(name);
                    }
                    Add("the music", 3, Music(true));
                    Add("the visitors' sounds", 4, Visitors(true));
                    Add("the swarms' sounds", 5, Swarms());
                    AddLasting();
                    if (!broughtAlong)
                    {
                        Add("the mod's own things", 4, BroughtAlong());
                    }
                }
                else
                {
                    StrayEruptions.LookAhead();
                }
                Code();
                LetGo();
            }
            catch (Exception ex)
            {
                Plugin.Log.LogWarning($"Getting a climb ready ahead failed: {ex.Message}");
            }
        }
    }

    /// <summary>A new scene: its scout is still to come.</summary>
    internal static void Reset()
    {
        if (stage != Stage.Loading)
        {
            jobs.Clear();
            Said.Clear();
            Milliseconds = 0.0;
            memory = 0f;
        }
        stage = Stage.NewScene;
        Evenly(false);
        if (!Plugin.SmootherGame.Value || !LoadingScreenHandler.loading)
        {
            return;
        }
        if (Rules.InRun)
        {
            Add("the map", 0, LookThroughMap(), atOnce: true);
            Add("the titles' sounds", 1, Titles(), atOnce: true);
            Add("the map's sounds", 2, MapSounds(), atOnce: true);
            if (StrayEruptions.Expected)
            {
                Add("the eruptions, once more", 2, Eruptions(false), atOnce: true);
            }
            if (!bodiesMade)
            {
                Add("the snakes and goats", 2, Bodies(), atOnce: true);
            }
            // (Again: what is ready is passed over, and now the places are certain.)
            Add("the music, once more", 3, Music(false), atOnce: true);
            Add("the visitors' sounds, once more", 4, Visitors(false), atOnce: true);
            Add("the swarms' sounds, once more", 5, Swarms(), atOnce: true);
            Add("the chests", 4, Chests());
            Add("the map's empty places", 5, EmptyPlaces(), atOnce: true);
            Add("the map's effects", 6, Effects());
        }
        AddLasting();
        Code();
    }

    private static void Code()
    {
        if (!translated)
        {
            translated = true;
            Add("the mod's code", 6, Translate(), inTheOpen: true);
        }
    }

    private static void Add(string what, int order, IEnumerator work, bool atOnce = false, bool inTheOpen = false)
    {
        int at = jobs.FindIndex(job => job.order > order);
        jobs.Insert(at < 0 ? jobs.Count : at, new Job { what = what, order = order, work = work, atOnce = atOnce, inTheOpen = inTheOpen });
    }

    /// <summary>
    /// The engine puts the level together for 4 ms of each frame, however long the frame is: while this mod makes them long,
    /// the level would be there a second later. So the engine gets as much of them as it can use then.
    /// </summary>
    private static void Evenly(bool now)
    {
        if (now && engines == null && Application.backgroundLoadingPriority < ThreadPriority.High)
        {
            engines = Application.backgroundLoadingPriority;
            Application.backgroundLoadingPriority = ThreadPriority.High;
        }
        else if (!now && engines != null)
        {
            Application.backgroundLoadingPriority = engines.Value;
            engines = null;
        }
    }

    internal static void Tick()
    {
        // (With all there the game waits for, its last wait before the screen opens begins in this very frame, after this.)
        bool lastWait = closedUntil <= 0f && stage != Stage.Loading && (!waitsForScout || Character.localCharacter != null) && !(PhotonNetwork.LevelLoadingProgress > 0f && PhotonNetwork.LevelLoadingProgress < 1f);
        GoOn();
        if (lastWait)
        {
            closedUntil = Time.realtimeSinceStartup + closedFor;
        }
        Evenly(stage == Stage.Loading && jobs.Count > 0);
    }

    private static void GoOn()
    {
        if (stage == Stage.NewScene && Character.localCharacter != null)
        {
            stage = Stage.Arrived;
        }
        if (jobs.Count == 0)
        {
            return;
        }
        if (!Plugin.SmootherGame.Value)
        {
            jobs.Clear();
            return;
        }
        double share = stage == Stage.Loading ? Reading : stage == Stage.NewScene ? AtOnce : UnseenShare;
        if (stage == Stage.Arrived)
        {
            if (LoadingScreenHandler.loading && ClosedFor <= LeftAlone)
            {
                // (Not as it opens: a sound cannot be split, and a long frame then is seen, and keeps it closed for longer.)
                return;
            }
            if (UnseenFor <= 0.1f)
            {
                foreach (Job late in jobs.Where(job => !job.inTheOpen))
                {
                    Said.Add($"{late.what}: {late.work.Current ?? "nothing yet"}, not done in time ({late.took:0} ms)");
                }
                jobs.RemoveAll(job => !job.inTheOpen);
                share = Open;
            }
            else if (Piecemeal.Busy)
            {
                // (What is still to be placed on the map comes first.)
                return;
            }
        }
        frame.Restart();
        double before = 0.0;
        for (int at = 0; at < jobs.Count && before < share;)
        {
            Job job = jobs[at];
            if (stage == Stage.NewScene && !job.atOnce)
            {
                at++;
                continue;
            }
            bool more = false;
            try
            {
                more = job.work.MoveNext();
            }
            catch (Exception ex)
            {
                // (It is made or loaded as it is needed, then.)
                Plugin.Log.LogWarning($"Getting ready {job.what} failed: {ex.Message}");
            }
            double now = frame.Elapsed.TotalMilliseconds;
            job.took += now - before;
            before = now;
            if (!more)
            {
                jobs.RemoveAt(at);
                Said.Add($"{job.what}: {job.work.Current ?? "done"} ({job.took:0} ms)");
            }
            else if (ReferenceEquals(job.work.Current, Later))
            {
                at++;
            }
        }
        Milliseconds += before;
    }

    /// <summary>Everything of the map's the mod's rules look for, in one look through it.</summary>
    private static IEnumerator LookThroughMap()
    {
        WholeMap.LookForAll(typeof(GrassChunk), typeof(Lava), typeof(EruptionSpawner), typeof(Peak.Island.RavenPerch), typeof(Peak.VoidInvisWall), typeof(FogSphere), typeof(PlayerTrackParticles),
            typeof(Biome), typeof(PeakSequence), typeof(Peak.EndgameFlareSpawner), typeof(Peak.ScoutStatue), typeof(VenusFlyTrap), typeof(CollisionModifier), typeof(ClimbModifierSurface),
            typeof(Peak.ForceHeroTextTrigger), typeof(Spawner), typeof(Luggage), typeof(Peak.TrickLuggage),
            typeof(BerryBush), typeof(SingleItemSpawner), typeof(Condor), typeof(Peak.StatusFieldGloom), typeof(ArrowShooter), typeof(OrbThatMakesYouSleepy), typeof(TriggerEvent),
            typeof(AudioLoop), typeof(Peak.EnvironmentLoopHelper), typeof(Campfire), typeof(AntlionSandRumbleSFX));
        SilentLoops.OfTheMap();
        yield return null;
    }

    private static IEnumerator EmptyPlaces()
    {
        yield return OwnTrees.NoRoomToSpare();
    }

    /// <summary>What the mod reads from its own file, or makes, as the first of it is needed: models, pictures, sounds. Once a game.</summary>
    private static IEnumerator BroughtAlong()
    {
        broughtAlong = true;
        foreach (Action ready in new Action[]
        {
            ClimbingChalkModel.Prepare, ClimbingChalkItem.Prepare, ClimbingChalkHands.Prepare, LightweightParasolLook.Prepare, SnakeParalysis.Prepare, A22_Episodes.Prepare, () => StoneItem.BreakSound(),
        })
        {
            ready();
            yield return null;
        }
    }

    /// <summary>What the mod works out or looks up as the first chest of a kind is opened, or the first of its own sounds of the game's is played.</summary>
    private static IEnumerator Chests()
    {
        MapHandler map = MapHandler.Exists ? Singleton<MapHandler>.Instance : null;
        if (map != null && map.BiomeIsPresent(Biome.BiomeType.Swamp))
        {
            A17_Traps.Prepare();
            yield return null;
            if (Rules.Enabled(Lvl.ExtremeWeather))
            {
                ArrowRain.Fanfare();
                yield return null;
            }
        }
        if (map != null && map.BiomeIsPresent(Biome.BiomeType.Alpine))
        {
            AlpineLoot.Prepare();
            yield return null;
        }
        ZombieDagger.HitSfx();
        StickItem.SwingSound();
        GloomCrows.EatingSfx();
        A23_HotSun.BurnSounds();
    }

    private static IEnumerator Bodies()
    {
        bodiesMade = true;
        Snake.Prepare(Snakes.Kind.Ground);
        yield return null;
        Snake.Prepare(Snakes.Kind.Tree);
        yield return null;
        for (IEnumerator goats = Goats.Prepare(); goats.MoveNext();)
        {
            yield return null;
        }
    }

    /// <summary>
    /// A sound's data, if the game would wait for it as it is first heard: some come off the disk or are unpacked as they play
    /// (nothing to wait for), and some are ready.
    /// </summary>
    private static bool Load(AudioClip clip) => Load(clip, ref memory, SoundsAtMost);

    private static bool Load(AudioClip clip, ref float taken, float upTo)
    {
        if (!HoldsUp(clip))
        {
            return false;
        }
        float size = clip.samples * clip.channels * 2f / 1048576f;
        if (taken + size > upTo)
        {
            return false;
        }
        taken += size;
        return clip.LoadAudioData();
    }

    private static bool HoldsUp(AudioClip clip) => clip != null && clip.loadState == AudioDataLoadState.Unloaded && clip.loadType == AudioClipLoadType.DecompressOnLoad && !clip.loadInBackground;

    /// <summary>These, one after another; they are kept for the next climbs, and what is kept of the last ones and not among them is let go.</summary>
    private static IEnumerator Load(ICollection<AudioClip> wanted, HashSet<AudioClip> kept, string what)
    {
        foreach (AudioClip old in kept.Where(clip => clip == null || !wanted.Contains(clip)).ToList())
        {
            if (old != null)
            {
                old.UnloadAudioData();
            }
            kept.Remove(old);
        }
        int count = 0;
        foreach (AudioClip clip in wanted)
        {
            if (Load(clip))
            {
                kept.Add(clip);
                count++;
                yield return null;
            }
        }
        yield return $"{count} {what}";
    }

    /// <summary>
    /// What sounds in the parts of the map still to come as soon as they are there, the next part's first: a part's arrival
    /// waited for all of it at once. Only what is really on in them (much is not: the ending's, for one).
    /// </summary>
    private static IEnumerator MapSounds()
    {
        MapHandler map = MapHandler.Exists ? Singleton<MapHandler>.Instance : null;
        if (map == null || map.segments == null)
        {
            yield break;
        }
        List<Transform> parts = map.segments.SelectMany(segment => new[] { segment?.segmentParent, segment?.segmentCampfire }).Where(part => part != null).Select(part => part.transform).ToList();
        List<AudioClip> clips = Object.FindObjectsByType<AudioSource>(FindObjectsInactive.Include, FindObjectsSortMode.None)
            .Where(source => source.playOnAwake && source.enabled && source.clip != null)
            .Select(source => (source, part: parts.FindIndex(part => source.transform.IsChildOf(part))))
            .Where(found => found.part >= 0 && WakesWith(found.source.transform, parts[found.part]))
            .OrderBy(found => found.part).Select(found => found.source.clip).Distinct().ToList();
        // An eruption breaks out 20 s after it has shown itself, with two bursts at once (44 ms) that only then are switched on.
        EruptionSpawner eruptions = WholeMap.Any<EruptionSpawner>();
        HashSet<AudioClip> eruption = new HashSet<AudioClip>();
        TakeAll(eruptions != null ? eruptions.eruption : null, eruption);
        clips.AddRange(LongestFirst(eruption));
        // The Alps' sleepy berries pulse, and their geysers break out, as soon as anybody is near (48 and 30 ms).
        HashSet<AudioClip> alps = new HashSet<AudioClip>();
        OrbThatMakesYouSleepy berry = WholeMap.Any<OrbThatMakesYouSleepy>();
        TakeAll(berry != null ? berry.gameObject : null, alps);
        TriggerEvent geyser = WholeMap.All<TriggerEvent>().FirstOrDefault(each => each != null && each.name.StartsWith("Geyser", StringComparison.Ordinal));
        TakeAll(geyser != null ? geyser.gameObject : null, alps);
        clips.AddRange(LongestFirst(alps));
        // Four at once with the first shot of the Citadel's traps, and with the first wave of its rain of arrows (240 ms).
        ArrowShooter trap = WholeMap.Any<ArrowShooter>();
        clips.AddRange((trap != null && trap.shotSFX != null ? trap.shotSFX : Array.Empty<SFX_Instance>()).Where(shot => shot != null && shot.clips != null).SelectMany(shot => shot.clips));
        yield return null;
        int count = 0;
        foreach (AudioClip clip in clips)
        {
            if (Load(clip))
            {
                count++;
                yield return null;
            }
        }
        yield return $"{count} sounds";
    }

    /// <summary>Ascent 25's eruptions, and their sounds, on a map without a Caldera: they are fetched from the game's own files (see <see cref="StrayEruptions.Prefab"/>).</summary>
    private static IEnumerator Eruptions(bool ahead)
    {
        ICollection<Biome.BiomeType> here;
        while (!PlacesKnown(ahead, out here))
        {
            yield return Later;
        }
        if (here != null && here.Contains(Biome.BiomeType.Volcano))
        {
            yield return "the map's own";
            yield break;
        }
        GameObject Eruption() => ahead ? StrayEruptions.FromTheGame() : StrayEruptions.Prefab();
        for (int waited = 0; Eruption() == null && waited < 1200; waited++)
        {
            yield return Later;
        }
        HashSet<AudioClip> clips = new HashSet<AudioClip>();
        TakeAll(Eruption(), clips);
        int count = 0;
        foreach (AudioClip clip in LongestFirst(clips))
        {
            if (Load(clip))
            {
                count++;
                yield return null;
            }
        }
        yield return $"{count} sounds";
    }

    /// <summary>Nothing between the two is switched off by itself.</summary>
    private static bool WakesWith(Transform thing, Transform part)
    {
        while (thing != null && thing != part)
        {
            if (!thing.gameObject.activeSelf)
            {
                return false;
            }
            thing = thing.parent;
        }
        return thing != null;
    }

    /// <summary>What a prefab plays as soon as one is made.</summary>
    private static IEnumerable<AudioClip> SoundsOf(GameObject prefab) => prefab == null ? Enumerable.Empty<AudioClip>()
        : prefab.GetComponentsInChildren<AudioSource>(true).Where(source => source.playOnAwake && source.enabled && WakesWith(source.transform, prefab.transform)).Select(source => source.clip);

    /// <summary>All a thing can play by itself: with what is switched on in it later, and what its scripts play.</summary>
    private static void TakeAll(GameObject thing, HashSet<AudioClip> clips)
    {
        if (thing == null)
        {
            return;
        }
        foreach (AudioSource source in thing.GetComponentsInChildren<AudioSource>(true))
        {
            Take(source.clip, clips);
        }
        foreach (MonoBehaviour script in thing.GetComponentsInChildren<MonoBehaviour>(true))
        {
            if (script != null)
            {
                TakeSounds(script, clips);
            }
        }
    }

    /// <summary>The bees, the Scoutmaster and the mushroom zombies bring their sounds along; the zombies' burst (<see cref="ZombieBursts"/>) plays its own.</summary>
    private static readonly string[] Swarming = { "BeeSwarm", "Character_Scoutmaster", "MushroomZombie" };

    private static IEnumerator Swarms()
    {
        int count = 0;
        HashSet<AudioClip> burst = new HashSet<AudioClip>();
        TakeAll(Prefab(A14_Shroomberries.SporeBurst), burst);
        foreach (AudioClip clip in Swarming.SelectMany(name => SoundsOf(Prefab(name))).Concat(burst).ToList())
        {
            if (Load(clip))
            {
                count++;
                yield return null;
            }
        }
        yield return $"{count} sounds";
    }

    /// <summary>
    /// What comes along in the middle of a climb is made from the game's files only then, and the first of each held the game up:
    /// a tornado for 670 ms (the sound of its wind is two minutes long), the Gloom's big ghost for 120 and its burst for 40.
    /// </summary>
    private static readonly string[] Visiting = { "Tornado", "GhostBall", "RavenVoiceThief", "MushroomZombie_Player", "PetrifiedScout", A14_Shroomberries.SporeBurst };

    /// <summary>The sounds of the tornadoes and of the big ghost, if they come on this map.</summary>
    private static IEnumerator Visitors(bool fromTheFile)
    {
        ICollection<Biome.BiomeType> here;
        while (!PlacesKnown(fromTheFile, out here))
        {
            yield return Later;
        }
        HashSet<AudioClip> clips = new HashSet<AudioClip>();
        if (here != null && here.Contains(Biome.BiomeType.Mesa) || Rules.Enabled(Lvl.AllWeather))
        {
            clips.UnionWith(SoundsOf(Prefab("Tornado")));
        }
        if (here != null && here.Contains(Biome.BiomeType.Swamp))
        {
            GameObject ghost = Prefab("GhostBall");
            clips.UnionWith(SoundsOf(ghost));
            Peak.GhostBall bursts = ghost != null ? ghost.GetComponent<Peak.GhostBall>() : null;
            TakeAll(bursts != null ? bursts.explosionPrefab : null, clips);
        }
        int count = 0;
        foreach (AudioClip clip in LongestFirst(clips))
        {
            if (Load(clip))
            {
                count++;
                yield return null;
            }
        }
        yield return $"{count} sounds";
    }

    /// <summary>Which places there are on the map: those the level's file names (once it has been read: false), or the map's own. Null if nobody knows.</summary>
    private static bool PlacesKnown(bool fromTheFile, out ICollection<Biome.BiomeType> here)
    {
        here = null;
        if (fromTheFile)
        {
            if (!places.IsCompleted)
            {
                return false;
            }
            here = places.Status == TaskStatus.RanToCompletion ? PlacesOf(places.Result) : null;
        }
        else if (MapHandler.Exists)
        {
            here = Singleton<MapHandler>.Instance.biomes;
        }
        return true;
    }

    /// <summary>
    /// The music that begins at a place's border, and at its sunrise and sunset. Only what this map can play: it is up to a
    /// minute and a half each.
    /// </summary>
    private static IEnumerator Music(bool fromTheFile)
    {
        ICollection<Biome.BiomeType> here;
        while (!PlacesKnown(fromTheFile, out here))
        {
            yield return Later;
        }
        GameObject scout = Prefab("Character");
        AmbienceAudio of = scout != null ? scout.GetComponentInChildren<AmbienceAudio>(true) : null;
        if (of == null || here == null || here.Count == 0)
        {
            yield return "none known";
            yield break;
        }
        List<AudioClip> wanted = new List<AudioClip> { of.climbStingerBeach };
        void Take(Biome.BiomeType place, params AudioClip[] clips)
        {
            if (here.Contains(place))
            {
                wanted.AddRange(clips);
            }
        }

        Take(Biome.BiomeType.Tropics, of.climbStingerTropics, of.tropicsSunset, of.tropicsSunrise);
        Take(Biome.BiomeType.Roots, of.climbStingerRoots, of.rootsSunset, of.rootsSunrise);
        Take(Biome.BiomeType.Alpine, of.climbStingerAlpine, of.alpineSunset, of.alpineSunrise);
        Take(Biome.BiomeType.Mesa, of.climbStingerMesa, of.tombClimb, of.desertSunset, of.desertSunrise);
        Take(Biome.BiomeType.Volcano, of.climbStingerCaldera, of.climbStingerKiln);
        Take(Biome.BiomeType.Swamp, of.climbStingerGloom, of.climbStingerCitadel);
        wanted.Add(of.climbStingerPeak);
        wanted.AddRange((of.sunSetStinger ?? Array.Empty<AudioClip>()).Concat(of.nightStinger ?? Array.Empty<AudioClip>()).Concat(of.sunRiseStinger ?? Array.Empty<AudioClip>()));
        for (IEnumerator loading = Load(wanted, music, "pieces"); loading.MoveNext();)
        {
            yield return loading.Current;
        }
    }

    /// <summary>The places of a map by their letters, in climbing order (see <see cref="MapFiles.Biomes"/>); null if they could not be read.</summary>
    private static ICollection<Biome.BiomeType> PlacesOf(string letters) => letters == null || letters.Length != 4 ? null : new[]
    {
        Biome.BiomeType.Shore,
        letters[1] == 'R' ? Biome.BiomeType.Roots : Biome.BiomeType.Tropics,
        letters[2] == 'M' ? Biome.BiomeType.Mesa : Biome.BiomeType.Alpine,
        letters[3] == 'S' ? Biome.BiomeType.Swamp : Biome.BiomeType.Volcano,
    };

    /// <summary>What is heard as a place's title comes up: with the next part of the mountain and in the Mesa's tomb.</summary>
    private static IEnumerator Titles()
    {
        MapHandler map = MapHandler.Exists ? Singleton<MapHandler>.Instance : null;
        MountainProgressHandler progress = Singleton<MountainProgressHandler>.Instance;
        if (map == null || progress == null || progress.progressPoints == null)
        {
            yield break;
        }
        List<AudioClip> wanted = progress.progressPoints.Where(place => place != null && (place.biome == Biome.BiomeType.Peak || map.BiomeIsPresent(place.biome))).Select(place => place.clip).ToList();
        if (map.BiomeIsPresent(Biome.BiomeType.Mesa) && progress.tombProgressPoint != null)
        {
            wanted.Add(progress.tombProgressPoint.clip);
        }
        wanted.AddRange(WholeMap.All<Peak.ForceHeroTextTrigger>().Where(title => title != null && !OfTheNadir(title)).Select(title => title.clip));
        for (IEnumerator loading = Load(wanted, titles, "sounds"); loading.MoveNext();)
        {
            yield return loading.Current;
        }
    }

    private static bool OfTheNadir(Component thing) => Peak.VoidBiome.instance != null && thing.transform.IsChildOf(Peak.VoidBiome.instance.transform);

    /// <summary>What is heard only in the Nadir: the music at its border, its title, the soul's.</summary>
    private static IEnumerator Nadir()
    {
        int count = 0;
        GameObject scout = Prefab("Character");
        AmbienceAudio of = scout != null ? scout.GetComponentInChildren<AmbienceAudio>(true) : null;
        if (of != null && Load(of.climbStingerNadir))
        {
            music.Add(of.climbStingerNadir);
            count++;
            yield return null;
        }
        HashSet<AudioClip> clips = new HashSet<AudioClip>();
        if (Peak.VoidBiome.instance != null)
        {
            foreach (Peak.ScoutmasterSoulPillar soul in Peak.VoidBiome.instance.GetComponentsInChildren<Peak.ScoutmasterSoulPillar>(true))
            {
                Take(soul.stinger, clips);
            }
            foreach (Peak.ForceHeroTextTrigger title in Peak.VoidBiome.instance.GetComponentsInChildren<Peak.ForceHeroTextTrigger>(true))
            {
                Take(title.clip, clips);
            }
            foreach (AudioSource source in Peak.VoidBiome.instance.GetComponentsInChildren<AudioSource>(true))
            {
                Take(source.clip, clips);
            }
        }
        foreach (AudioClip clip in LongestFirst(clips))
        {
            if (Load(clip))
            {
                count++;
                yield return null;
            }
        }
        yield return $"{count} sounds";
    }

    /// <summary>
    /// What is heard on the map as something happens there: as a campfire is lit and the fog closes and opens again, which is
    /// sure to come, first; then what the things standing on the mountain play (a geyser breaks out, a bridge creaks); then every
    /// other effect. Of each the longest first, as far as the time and the memory for them go. Each level brings its own along.
    /// </summary>
    private static IEnumerator Effects()
    {
        HashSet<AudioClip> sure = new HashSet<AudioClip>(), there = new HashSet<AudioClip>(), clips = new HashSet<AudioClip>();
        MapHandler map = MapHandler.Exists ? Singleton<MapHandler>.Instance : null;
        // (Only what is on the mountain: the ending's scenes have a whole set of the scouts' own sounds.)
        List<Transform> parts = map == null || map.segments == null ? new List<Transform>()
            : map.segments.SelectMany(segment => new[] { segment?.segmentParent, segment?.segmentCampfire }).Where(part => part != null).Select(part => part.transform).Append(map.globalParent).ToList();
        foreach (Campfire fire in parts.Where(part => part != null).SelectMany(part => part.GetComponentsInChildren<Campfire>(true)))
        {
            TakeSounds(fire, sure);
        }
        foreach (FogSphere fog in WholeMap.All<FogSphere>().Where(fog => fog != null))
        {
            TakeSounds(fog, sure);
        }
        yield return null;
        foreach (Transform part in parts.Where(part => part != null))
        {
            foreach (SFX_PlayOneShot effect in part.GetComponentsInChildren<SFX_PlayOneShot>(true))
            {
                TakeSounds(effect, there);
            }
            foreach (AudioSource source in part.GetComponentsInChildren<AudioSource>(true))
            {
                Take(source.clip, there);
            }
        }
        yield return null;
        TakeEffects(clips);
        yield return null;
        there.ExceptWith(sure);
        clips.ExceptWith(sure);
        clips.ExceptWith(there);
        int count = 0, all = sure.Count + there.Count + clips.Count;
        foreach (AudioClip clip in LongestFirst(sure).Concat(LongestFirst(there)).Concat(LongestFirst(clips)))
        {
            if (Load(clip))
            {
                count++;
                yield return $"{count} of {all} ({sure.Count} sure to be heard, {there.Count} of things there); {memory:0} MB of this climb's sounds in all";
            }
        }
    }

    /// <summary>
    /// The sounds of the scouts (their steps, falls and splashes, heard in every climb), of the items, of the bees, the Scoutmaster
    /// and the zombies, and then all others; of each the longest first. They stay from climb to climb, so they are got ready once a
    /// game: the airport's screen stays closed for three seconds with nothing else to do. What does not fit in there goes on as the
    /// next level is loaded.
    /// </summary>
    private static IEnumerator Lasting()
    {
        if (lasting == null)
        {
            List<AudioClip> order = new List<AudioClip>();
            HashSet<AudioClip> known = new HashSet<AudioClip>();
            int looked = 0;
            foreach (List<GameObject> prefabs in new[]
            {
                new List<GameObject> { Prefab("Character") },
                SingletonAsset<ItemDatabase>.Instance.itemLookup.Values.Where(item => item != null).Select(item => item.gameObject).ToList(),
                Swarming.Select(Prefab).ToList(),
            })
            {
                HashSet<AudioClip> clips = new HashSet<AudioClip>();
                foreach (GameObject prefab in prefabs.Where(each => each != null))
                {
                    TakeAll(prefab, clips);
                    foreach (MonoBehaviour script in prefab.GetComponentsInChildren<MonoBehaviour>(true))
                    {
                        if (script != null)
                        {
                            TakeMade(script, clips);
                        }
                    }
                    if ((++looked & 15) == 0)
                    {
                        yield return null;
                    }
                }
                order.AddRange(LongestFirst(clips).Where(known.Add));
            }
            HashSet<AudioClip> others = new HashSet<AudioClip>();
            TakeEffects(others);
            order.AddRange(LongestFirst(others).Where(known.Add));
            lasting = new Queue<AudioClip>(order);
            yield return null;
        }
        int count = 0;
        while (lasting.Count > 0)
        {
            if (Load(lasting.Dequeue(), ref lastingMemory, LastingAtMost))
            {
                count++;
                yield return $"{count} ones; {lastingMemory:0} MB, {lasting.Count} left";
            }
        }
        yield return $"{count} ones; {lastingMemory:0} MB in all";
    }

    private static void AddLasting()
    {
        if (lasting == null || lasting.Count > 0)
        {
            Add("the sounds that stay", 8, Lasting());
        }
    }

    private static List<AudioClip> LongestFirst(HashSet<AudioClip> clips) => clips.OrderByDescending(clip => clip.length).ToList();

    private static void Take(AudioClip clip, HashSet<AudioClip> clips)
    {
        if (HoldsUp(clip) && clip.length >= LongEffect && clip.length <= LongestEffect)
        {
            clips.Add(clip);
        }
    }

    private static void Take(SFX_Instance effect, HashSet<AudioClip> clips)
    {
        if (effect != null && effect.clips != null)
        {
            foreach (AudioClip clip in effect.clips)
            {
                Take(clip, clips);
            }
        }
    }

    /// <summary>Every effect there is in the memory now.</summary>
    private static void TakeEffects(HashSet<AudioClip> clips)
    {
        foreach (SFX_Instance effect in Resources.FindObjectsOfTypeAll<SFX_Instance>())
        {
            Take(effect, clips);
        }
    }

    /// <summary>By a script's type: its fields with sounds in them (most have none).</summary>
    private static readonly Dictionary<Type, FieldInfo[]> soundFields = new Dictionary<Type, FieldInfo[]>();

    private static void TakeSounds(MonoBehaviour script, HashSet<AudioClip> clips)
    {
        Type type = script.GetType();
        if (!soundFields.TryGetValue(type, out FieldInfo[] fields))
        {
            List<FieldInfo> found = new List<FieldInfo>();
            // (The music has its own turn: only what the map can play of it.)
            for (Type of = type; of != null && of != typeof(MonoBehaviour) && type != typeof(AmbienceAudio); of = of.BaseType)
            {
                found.AddRange(of.GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly).Where(field =>
                    field.FieldType == typeof(AudioClip) || field.FieldType == typeof(AudioClip[]) || field.FieldType == typeof(SFX_Instance) || typeof(IEnumerable<SFX_Instance>).IsAssignableFrom(field.FieldType)));
            }
            soundFields[type] = fields = found.ToArray();
        }
        foreach (FieldInfo field in fields)
        {
            switch (field.GetValue(script))
            {
                case AudioClip clip:
                    Take(clip, clips);
                    break;
                case SFX_Instance effect:
                    Take(effect, clips);
                    break;
                case AudioClip[] several:
                    foreach (AudioClip clip in several)
                    {
                        Take(clip, clips);
                    }
                    break;
                case IEnumerable<SFX_Instance> effects:
                    foreach (SFX_Instance effect in effects)
                    {
                        Take(effect, clips);
                    }
                    break;
            }
        }
    }

    /// <summary>By a script's type: its fields that may hold something it makes.</summary>
    private static readonly Dictionary<Type, FieldInfo[]> madeFields = new Dictionary<Type, FieldInfo[]>();

    /// <summary>The sounds of what an item makes as it is used: the smoke of a lit fuse, an explosion (another prefab, no part of the item's own).</summary>
    private static void TakeMade(MonoBehaviour script, HashSet<AudioClip> clips)
    {
        Type type = script.GetType();
        if (!madeFields.TryGetValue(type, out FieldInfo[] fields))
        {
            List<FieldInfo> found = new List<FieldInfo>();
            for (Type of = type; of != null && of != typeof(MonoBehaviour); of = of.BaseType)
            {
                found.AddRange(of.GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly).Where(field =>
                    field.FieldType == typeof(GameObject) || typeof(Component).IsAssignableFrom(field.FieldType)));
            }
            madeFields[type] = fields = found.ToArray();
        }
        foreach (FieldInfo field in fields)
        {
            object holds = field.GetValue(script);
            GameObject made = holds is Component part && part != null ? part.gameObject : holds as GameObject;
            if (made != null && made.transform.root != script.transform.root)
            {
                foreach (AudioSource source in made.GetComponentsInChildren<AudioSource>(true))
                {
                    Take(source.clip, clips);
                }
            }
        }
    }

    /// <summary>One of the network library's prefabs, kept by it from now on, as it does itself with the first one made.</summary>
    private static GameObject Prefab(string name)
    {
        DefaultPool pool = ModItems.GamePool();
        if (pool == null)
        {
            return null;
        }
        if (!pool.ResourceCache.TryGetValue(name, out GameObject prefab) || prefab == null)
        {
            prefab = Resources.Load<GameObject>(name);
            if (prefab != null)
            {
                pool.ResourceCache[name] = prefab;
            }
        }
        return prefab;
    }

    /// <summary>
    /// The patching library keeps a whole copy of every method it has patched (some 70 KB each, of small pieces), for the text
    /// of an error in patching it. It makes a new one whenever it patches the method again.
    /// </summary>
    internal static int LetGo()
    {
        int count = 0;
        try
        {
            if (AccessTools.Field(typeof(HarmonyLib.Public.Patching.PatchManager), "MethodPatchers")?.GetValue(null) is IDictionary patchers
                && AccessTools.Field(typeof(HarmonyLib.Public.Patching.ManagedMethodPatcher), "hookBody") is FieldInfo copy)
            {
                lock (patchers)
                {
                    foreach (object patcher in patchers.Values)
                    {
                        if (patcher is HarmonyLib.Public.Patching.ManagedMethodPatcher && copy.GetValue(patcher) != null)
                        {
                            copy.SetValue(patcher, null);
                            count++;
                        }
                    }
                }
            }
            Said.Add($"the patching library's copies: {count} let go");
        }
        catch (Exception ex)
        {
            Plugin.Log.LogWarning($"Letting go of the patching library's copies failed: {ex.Message}");
        }
        return count;
    }

    /// <summary>The runtime translates each method as it first runs, a tenth of a millisecond to several each: a whole rule's at once make a stutter.</summary>
    private static IEnumerator Translate()
    {
        const BindingFlags all = BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly;
        int count = 0;
        foreach (Type type in AccessTools.GetTypesFromAssembly(typeof(Plugin).Assembly))
        {
            if (type.ContainsGenericParameters)
            {
                continue;
            }
            foreach (MethodBase method in type.GetMethods(all).Cast<MethodBase>().Concat(type.GetConstructors(all & ~BindingFlags.Static)))
            {
                if (method.IsAbstract || method.ContainsGenericParameters || (method.Attributes & MethodAttributes.PinvokeImpl) != 0
                    || (method.GetMethodImplementationFlags() & (MethodImplAttributes.InternalCall | MethodImplAttributes.Runtime)) != 0)
                {
                    continue;
                }
                try
                {
                    method.MethodHandle.GetFunctionPointer();
                    count++;
                }
                catch (Exception)
                {
                    // (Written against a mod that is not there: never run, then.)
                }
                yield return null;
            }
        }
        yield return $"{count} methods";
    }
}
