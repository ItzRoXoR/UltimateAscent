using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Reflection;
using Photon.Pun;
using UnityEngine;
using Zorro.Core;

namespace UltimateAscent.SmokeTest;

/// <summary>What the arrival of the next part of the map is made of.</summary>
internal sealed partial class Runner
{
    /// <summary>
    /// "-Only arrivalparts": every part of the map after the first: how long its sounds take to load, then it is switched on: what
    /// has no scripts (scenery) in slices, what has scripts one by one, each timed; then its spawners, by their kind. Before that
    /// how many sounds there are at all, and what looking through the whole map for a kind of thing takes.
    /// </summary>
    private IEnumerator ArrivalParts()
    {
        MapHandler map = Singleton<MapHandler>.Instance;
        Protect(true);
        yield return ArrivalSounds(map);
        ArrivalLookups();
        yield return null;
        for (int part = 1; part < map.segments.Length; part++)
        {
            GameObject ground = map.segments[part].segmentParent;
            if (ground == null || ground.activeSelf)
            {
                Info($"arrival: part {part}", $"nothing to look at ({(ground == null ? "no ground" : "it is on already")})");
                continue;
            }
            // Its sounds: what plays as soon as it is there is loaded as it wakes.
            AudioSource[] sources = ground.GetComponentsInChildren<AudioSource>(true);
            List<AudioClip> clips = sources.Where(s => s.playOnAwake && s.clip != null && s.clip.loadState == AudioDataLoadState.Unloaded).Select(s => s.clip).Distinct().ToList();
            double loading = 0.0;
            foreach (AudioClip clip in clips)
            {
                Stopwatch load = Stopwatch.StartNew();
                clip.LoadAudioData();
                loading += load.Elapsed.TotalMilliseconds;
                yield return null;
            }
            Info($"arrival: part {part}, its sounds", $"{sources.Length} sources, {sources.Count(s => s.playOnAwake)} play as they wake, {clips.Count} of their sounds still to be loaded: {clips.Sum(c => c.length):0} s of sound in {loading:0} ms");

            Stopwatch planning = Stopwatch.StartNew();
            List<(GameObject piece, int things)> quiet = new List<(GameObject, int)>();
            List<GameObject> loud = new List<GameObject>();
            Dictionary<Transform, (int things, bool loud)> known = new Dictionary<Transform, (int, bool)>();
            Dictionary<string, int> scripts = new Dictionary<string, int>();
            Look(ground.transform, known, scripts);
            Split(ground.transform, known, quiet, loud);
            double plan = planning.Elapsed.TotalMilliseconds;
            planning.Restart();
            foreach (GameObject piece in quiet.Select(q => q.piece).Concat(loud))
            {
                piece.SetActive(false);
            }
            double off = planning.Elapsed.TotalMilliseconds;
            yield return null;
            yield return null;
            Info($"arrival: part {part}, {ground.name}", $"{known.Count} things that are on; {quiet.Count} pieces of scenery without scripts ({quiet.Sum(q => q.things)} things), {loud.Count} things with scripts ({known.Count - quiet.Sum(q => q.things)} things in and over them); looked through in {plan:0} ms, all switched off (asleep) in {off:0} ms; "
                + $"scripts that wake: {string.Join(", ", scripts.OrderByDescending(s => s.Value).Take(24).Select(s => $"{s.Key} {s.Value}"))}");

            PhotonNetwork.IsMessageQueueRunning = false;
            Stopwatch watch = Stopwatch.StartNew();
            ground.SetActive(true);
            double frameItself = watch.Elapsed.TotalMilliseconds;
            yield return null;
            // The scenery, 3 ms a frame.
            double sum = 0.0, longestFrame = 0.0, dearest = 0.0;
            string which = "";
            int frames = 0, next = 0;
            while (next < quiet.Count)
            {
                Stopwatch slice = Stopwatch.StartNew();
                while (next < quiet.Count && slice.Elapsed.TotalMilliseconds < 3.0)
                {
                    double before = slice.Elapsed.TotalMilliseconds;
                    quiet[next].piece.SetActive(true);
                    double took = slice.Elapsed.TotalMilliseconds - before;
                    if (took > dearest)
                    {
                        dearest = took;
                        which = $"{quiet[next].piece.name} ({quiet[next].things} things)";
                    }
                    next++;
                }
                sum += slice.Elapsed.TotalMilliseconds;
                yield return null;
                frames++;
                longestFrame = Math.Max(longestFrame, Time.unscaledDeltaTime * 1000.0);
            }
            Info($"arrival: part {part}, its scenery", $"itself {frameItself:0.0} ms; the scenery {sum:0} ms in {frames} frames, the longest frame {longestFrame:0} ms, the dearest piece {which} {dearest:0.0} ms");
            // What has scripts, one by one.
            List<(string what, double ms, string kinds)> times = new List<(string, double, string)>();
            Stopwatch all = Stopwatch.StartNew();
            double inOne = 0.0;
            foreach (GameObject piece in loud)
            {
                watch.Restart();
                piece.SetActive(true);
                double ms = watch.Elapsed.TotalMilliseconds;
                inOne += ms;
                if (ms > 0.7)
                {
                    times.Add((piece.name, ms, string.Join("+", piece.GetComponentsInChildren<Component>().Where(c => c is MonoBehaviour || c is AudioSource || c is ParticleSystem || c is Animator).GroupBy(c => c.GetType().Name).OrderByDescending(g => g.Count()).Take(4).Select(g => $"{g.Key} x{g.Count()}"))));
                }
            }
            double wall = all.Elapsed.TotalMilliseconds;
            yield return null;
            yield return null;
            float after = Time.unscaledDeltaTime * 1000f;
            PhotonNetwork.IsMessageQueueRunning = true;
            Info($"arrival: part {part}, what has scripts", $"{inOne:0} ms in one frame ({wall:0} with the notes), the frame after it {after:0} ms; the dearest: {string.Join("; ", times.OrderByDescending(t => t.ms).Take(16).Select(t => $"{t.what} {t.ms:0.0} ms ({t.kinds})"))}");
            yield return new WaitForSeconds(1f);

            List<(string kind, double ms, int made)> spawners = new List<(string, double, int)>();
            Stopwatch find = Stopwatch.StartNew();
            ISpawner[] every = ground.GetComponentsInChildren<ISpawner>();
            double finding = find.Elapsed.TotalMilliseconds;
            double frame = 0.0, longestAfter = 0.0;
            foreach (ISpawner spawner in every)
            {
                Component component = spawner as Component;
                string kind = component != null ? $"{component.GetType().Name} {component.name.Split('(')[0].Trim()}" : "?";
                watch.Restart();
                int made = 0;
                try
                {
                    made = spawner.TrySpawnItems()?.Count ?? 0;
                }
                catch (Exception ex)
                {
                    Info($"arrival: part {part}, a spawner failed", $"{kind}: {ex.GetType().Name} {ex.Message}");
                }
                double ms = watch.Elapsed.TotalMilliseconds;
                spawners.Add((kind, ms, made));
                frame += ms;
                if (frame > 8.0)
                {
                    frame = 0.0;
                    yield return null;
                    longestAfter = Math.Max(longestAfter, Time.unscaledDeltaTime * 1000.0);
                }
            }
            for (int i = 0; i < 20; i++)
            {
                yield return null;
                longestAfter = Math.Max(longestAfter, Time.unscaledDeltaTime * 1000.0);
            }
            Info($"arrival: part {part}, its spawners", $"{every.Length} found in {finding:0.0} ms; {spawners.Sum(s => s.ms):0} ms in all for {spawners.Sum(s => s.made)} things (8 ms a frame, the longest frame {longestAfter:0} ms); by kind: "
                + string.Join("; ", spawners.GroupBy(s => s.kind).OrderByDescending(g => g.Sum(s => s.ms)).Take(14).Select(g => $"{g.Key} x{g.Count()}: {g.Sum(s => s.ms):0.0} ms, {g.Sum(s => s.made)} things, at most {g.Max(s => s.ms):0.0}")));
            yield return new WaitForSeconds(2f);
        }
        // The first part off and on again (asleep scouts fall nowhere in one frame).
        GameObject shore = map.segments[0].segmentParent;
        Stopwatch turn = Stopwatch.StartNew();
        shore.SetActive(false);
        double offTook = turn.Elapsed.TotalMilliseconds;
        turn.Restart();
        shore.SetActive(true);
        Info("arrival: the first part off and on again", $"{shore.GetComponentsInChildren<Transform>().Length} things: off {offTook:0} ms, on {turn.Elapsed.TotalMilliseconds:0} ms");
        yield return new WaitForSeconds(1f);
        Check("arrival: looked at every part", true, $"{map.segments.Length - 1} parts");
    }

    /// <summary>How many sounds there are, whose they are, how long and how big, and how many are still to be loaded.</summary>
    private IEnumerator ArrivalSounds(MapHandler map)
    {
        Stopwatch watch = Stopwatch.StartNew();
        AudioClip[] all = Resources.FindObjectsOfTypeAll<AudioClip>();
        double clipsTook = watch.Elapsed.TotalMilliseconds;
        watch.Restart();
        HashSet<AudioClip> effects = new HashSet<AudioClip>(Resources.FindObjectsOfTypeAll<SFX_Instance>().Where(s => s != null && s.clips != null).SelectMany(s => s.clips).Where(c => c != null));
        double effectsTook = watch.Elapsed.TotalMilliseconds;
        watch.Restart();
        AudioSource[] sources = UnityEngine.Object.FindObjectsByType<AudioSource>(FindObjectsInactive.Include, FindObjectsSortMode.None);
        double sourcesTook = watch.Elapsed.TotalMilliseconds;
        HashSet<AudioClip> inMap = new HashSet<AudioClip>(sources.Where(s => s.clip != null && s.playOnAwake).Select(s => s.clip));
        HashSet<AudioClip> later = new HashSet<AudioClip>(sources.Where(s => s.clip != null && !s.playOnAwake).Select(s => s.clip));
        AmbienceAudio ambience = UnityEngine.Object.FindAnyObjectByType<AmbienceAudio>(FindObjectsInactive.Include);
        HashSet<AudioClip> music = new HashSet<AudioClip>(ambience == null ? new AudioClip[0] : typeof(AmbienceAudio).GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)
            .SelectMany(f => f.GetValue(ambience) is AudioClip one ? new[] { one } : f.GetValue(ambience) as AudioClip[] ?? new AudioClip[0]).Where(c => c != null));
        string Whose(AudioClip c) => inMap.Contains(c) ? "of the map's sources that play as they wake" : later.Contains(c) ? "of the map's other sources" : music.Contains(c) ? "of the music" : effects.Contains(c) ? "effects" : "others (items' and creatures', the mods')";
        Info("arrival: the sounds there are", $"{all.Length} in {clipsTook:0} ms, {effects.Count} of effects ({effectsTook:0} ms), {sources.Length} sources ({sourcesTook:0} ms): "
            + string.Join("; ", all.GroupBy(Whose).Select(g => $"{g.Key}: {g.Count()}, {g.Sum(c => c.length):0} s, {g.Sum(Megabytes):0} MB; still to be loaded {g.Count(c => c.loadState == AudioDataLoadState.Unloaded)}, {g.Where(c => c.loadState == AudioDataLoadState.Unloaded).Sum(c => c.length):0} s, {g.Where(c => c.loadState == AudioDataLoadState.Unloaded).Sum(Megabytes):0} MB (streamed or kept packed: {g.Count(c => c.loadType != AudioClipLoadType.DecompressOnLoad)}, loaded in the background: {g.Count(c => c.loadInBackground)}); by length under 0.5 s {g.Count(c => c.length < 0.5f)}, to 1 s {g.Count(c => c.length >= 0.5f && c.length < 1f)}, to 2 s {g.Count(c => c.length >= 1f && c.length < 2f)}, to 5 s {g.Count(c => c.length >= 2f && c.length < 5f)}, longer {g.Count(c => c.length >= 5f)}")));
        yield return null;
        // What the swarms and the eruptions bring along.
        foreach (string prefab in new[] { "BeeSwarm", "MushroomZombie", "Character_Scoutmaster" })
        {
            watch.Restart();
            GameObject loaded = Resources.Load<GameObject>(prefab);
            double took = watch.Elapsed.TotalMilliseconds;
            yield return null;
            yield return PrefabSounds(prefab, loaded, took);
        }
        EruptionSpawner eruptions = UnityEngine.Object.FindAnyObjectByType<EruptionSpawner>(FindObjectsInactive.Include);
        if (eruptions != null)
        {
            yield return PrefabSounds("the eruption", eruptions.eruption, 0.0);
        }
    }

    private static float Megabytes(AudioClip clip) => clip.samples * clip.channels * 2f / 1048576f;

    private IEnumerator PrefabSounds(string name, GameObject prefab, double loading)
    {
        if (prefab == null)
        {
            Info($"arrival: {name}", "no such prefab");
            yield break;
        }
        List<string> said = new List<string>();
        foreach (AudioSource source in prefab.GetComponentsInChildren<AudioSource>(true).Where(s => s.clip != null))
        {
            AudioDataLoadState state = source.clip.loadState;
            Stopwatch watch = Stopwatch.StartNew();
            if (state == AudioDataLoadState.Unloaded)
            {
                source.clip.LoadAudioData();
            }
            said.Add($"{source.clip.name} {source.clip.length:0.0} s, {(source.playOnAwake ? "plays as it wakes" : "waits")}, {state}, loaded in {watch.Elapsed.TotalMilliseconds:0.0} ms");
            yield return null;
        }
        List<string> particles = prefab.GetComponentsInChildren<ParticleSystem>(true).Where(p => p.main.prewarm).Select(p => $"{p.name} run ahead {p.main.duration:0.0} s, at most {p.main.maxParticles}").ToList();
        Stopwatch make = Stopwatch.StartNew();
        GameObject made = UnityEngine.Object.Instantiate(prefab, Local.Center + Vector3.up * 300f, Quaternion.identity);
        double took = make.Elapsed.TotalMilliseconds;
        yield return null;
        float frame = Time.unscaledDeltaTime * 1000f;
        UnityEngine.Object.Destroy(made);
        Info($"arrival: {name}", $"its prefab loaded in {loading:0.0} ms; sounds: {string.Join(", ", said)}; particles run ahead: {(particles.Count > 0 ? string.Join(", ", particles) : "none")}; then one made in {took:0.0} ms, that frame {frame:0} ms");
    }

    /// <summary>What it takes to look through the whole map for a kind of thing (the second time: without what is only once).</summary>
    private void ArrivalLookups()
    {
        List<string> said = new List<string>();
        void Time<T>() where T : Component
        {
            UnityEngine.Object.FindObjectsByType<T>(FindObjectsInactive.Include, FindObjectsSortMode.None);
            Stopwatch watch = Stopwatch.StartNew();
            int count = UnityEngine.Object.FindObjectsByType<T>(FindObjectsInactive.Include, FindObjectsSortMode.None).Length;
            double all = watch.Elapsed.TotalMilliseconds;
            watch.Restart();
            int awake = UnityEngine.Object.FindObjectsByType<T>(FindObjectsSortMode.None).Length;
            said.Add($"{typeof(T).Name}: {count} in {all:0.0} ms ({awake} awake in {watch.Elapsed.TotalMilliseconds:0.0})");
        }
        Time<AudioSource>();
        Time<Lava>();
        Time<Rope>();
        Time<JungleVine>();
        Time<RespawnChest>();
        Time<Peak.Island.RavenPerch>();
        Time<EruptionSpawner>();
        Time<RopeAnchorWithRope>();
        Time<RemoveAfterSeconds>();
        Time<GrassChunk>();
        Time<CollisionModifier>();
        Time<ClimbModifierSurface>();
        Time<Spawner>();
        Time<Biome>();
        Info("arrival: looking through the whole map", string.Join(", ", said));
    }

    private static readonly Dictionary<Type, bool> wakesQuietly = new Dictionary<Type, bool>();

    /// <summary>A script none of whose own methods the engine calls does nothing as it wakes.</summary>
    private static bool QuietScript(Type type)
    {
        if (!wakesQuietly.TryGetValue(type, out bool quiet))
        {
            quiet = true;
            for (Type t = type; t != null && t != typeof(MonoBehaviour); t = t.BaseType)
            {
                foreach (string name in new[] { "Awake", "OnEnable", "Start", "Update", "FixedUpdate", "LateUpdate" })
                {
                    quiet &= t.GetMethod(name, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly, null, Type.EmptyTypes, null) == null;
                }
            }
            wakesQuietly[type] = quiet;
        }
        return quiet;
    }

    private static bool Quiet(Component component) => component == null || component is Transform || component is MeshFilter || component is Collider || component is LODGroup || component is Light
        || (component is Renderer && !(component is ParticleSystemRenderer)) || (component is MonoBehaviour && QuietScript(component.GetType()));

    /// <summary>For each thing that is on, how many things are in it, and whether any of them has a script that does something as it wakes.</summary>
    private static (int things, bool loud) Look(Transform thing, Dictionary<Transform, (int things, bool loud)> known, Dictionary<string, int> scripts)
    {
        bool loud = false;
        foreach (Component component in thing.GetComponents<Component>())
        {
            if (!Quiet(component))
            {
                loud = true;
                scripts.TryGetValue(component.GetType().Name, out int count);
                scripts[component.GetType().Name] = count + 1;
            }
        }
        int things = 1;
        for (int i = 0; i < thing.childCount; i++)
        {
            Transform child = thing.GetChild(i);
            if (child.gameObject.activeSelf)
            {
                (int inIt, bool loudToo) = Look(child, known, scripts);
                things += inIt;
                loud |= loudToo;
            }
        }
        known[thing] = (things, loud);
        return (things, loud);
    }

    /// <summary>Into pieces of scenery and things with scripts (each whole); what only holds both together wakes with the ground.</summary>
    private static void Split(Transform holder, Dictionary<Transform, (int things, bool loud)> known, List<(GameObject, int)> quiet, List<GameObject> loud)
    {
        for (int i = 0; i < holder.childCount; i++)
        {
            Transform child = holder.GetChild(i);
            if (!child.gameObject.activeSelf)
            {
                continue;
            }
            (int things, bool anyLoud) = known[child];
            if (!anyLoud && (things <= 200 || child.childCount == 0))
            {
                quiet.Add((child.gameObject, things));
            }
            else if (child.GetComponents<Component>().Any(c => !Quiet(c)))
            {
                loud.Add(child.gameObject);
            }
            else
            {
                Split(child, known, quiet, loud);
            }
        }
    }
}
