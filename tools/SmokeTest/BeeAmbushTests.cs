using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using Photon.Pun;
using UltimateAscent.Core;
using UltimateAscent.Features;
using UltimateAscent.Features.Fixes;
using UnityEngine;

namespace UltimateAscent.SmokeTest;

/// <summary>
/// An ambush swarm's first moments: it hovers and buzzes for 2 s, then sets off (beeambush, 17). Where it appears, when it loses its
/// scout, when it disperses (beereach, 17), and the bees' sound on a guest's game (beesound).
/// </summary>
internal sealed partial class Runner
{
    private static readonly MethodInfo setMine = AccessTools.PropertySetter(typeof(PhotonView), nameof(PhotonView.IsMine));

    /// <summary>
    /// An ambush from its first moment on: 5 m away it stays where it is and buzzes, after nobody, for 2 s; then it sets off, and from
    /// there on its times run. (The swarm is left out there for the checks after this one.)
    /// </summary>
    private IEnumerator BuzzesFirst(string where)
    {
        Character local = Local;
        ListenerRecorder ears = ListenerRecorder.Attach();
        Caption caption = Caption.Show();
        caption.Title = "Bee ambush";
        caption.Under = "2 seconds of buzzing in place, then the chase";
        BeeSwarm swarm = null;
        try
        {
            ears.Begin();
            yield return new WaitForSeconds(1.5f);
            ears.End(LoudnessFile("around-" + where));
            StartCoroutine(Hush(s => swarm != null && (s == swarm.beeIdleLoop || s == swarm.beeAngryLoop)));
            yield return null;
            HashSet<BeeSwarm> before = new HashSet<BeeSwarm>(FindObjectsByType<BeeSwarm>(FindObjectsSortMode.None));
            ears.Begin();
            A17_BeeAmbush.Spawn(local);
            float born = Time.time;
            swarm = FindObjectsByType<BeeSwarm>(FindObjectsSortMode.None).FirstOrDefault(b => !before.Contains(b) && A17_BeeAmbush.IsSent(b));
            if (swarm == null)
            {
                Fail("an ambush swarm");
                yield break;
            }
            Vector3 place = swarm.transform.position;
            float away = Vector3.Distance(new Vector3(place.x, 0f, place.z), new Vector3(local.Center.x, 0f, local.Center.z));
            Check("an ambush swarm appears 5 m from the scout (17)", Mathf.Abs(away - 5f) < 0.05f, $"{away:0.00} m away (level distance)");
            Info("the bees' sounds", $"hovering: {PlayedWith(swarm.beeIdleLoop)}, heard {swarm.beeIdleLoop.minDistance:0.#}-{swarm.beeIdleLoop.maxDistance:0} m, {swarm.beeIdleLoop.rolloffMode}; after somebody: {PlayedWith(swarm.beeAngryLoop)}, heard {swarm.beeAngryLoop.minDistance:0.#}-{swarm.beeAngryLoop.maxDistance:0} m, {swarm.beeAngryLoop.rolloffMode}");
            (float near, float far) asInTheGame = (swarm.beeAngryLoop.minDistance, swarm.beeAngryLoop.maxDistance);
            float strayed = 0f, softest = 1f, calm = 0f;
            bool angry = false, playing = true, shown = false;
            yield return null;
            while (Time.time - born < 8f && swarm != null && swarm.currentAggroCharacter == null)
            {
                strayed = Mathf.Max(strayed, Vector3.Distance(swarm.transform.position, place));
                softest = Mathf.Min(softest, swarm.beeAngryLoop.volume);
                calm = Mathf.Max(calm, swarm.beeIdleLoop.volume);
                playing &= swarm.beeAngryLoop.isPlaying;
                angry |= swarm.beesAngry;
                if (!shown && Time.time - born > 1.2f)
                {
                    shown = true;
                    Screenshot("bees-hover-" + where);
                }
                yield return null;
            }
            float setOff = Time.time - born;
            ears.End(LoudnessFile("bees-hover-" + where));
            if (swarm == null)
            {
                Fail("the ambush swarm sets off", $"gone after {setOff:0.0} s");
                yield break;
            }
            A17_BeeAmbush.chases.TryGetValue(swarm, out A17_BeeAmbush.Chase chase);
            Check("for its first 2 s an ambush swarm stays where it appeared, after nobody (17)", swarm.currentAggroCharacter == local && setOff > 1.95f && setOff < 2.15f && strayed < 0.5f && !angry,
                $"it set off after {setOff:0.00} s, for {(swarm.currentAggroCharacter == local ? "the scout" : "nobody")}; until then {strayed:0.00} m from its place at most, angry {angry}");
            Check("and buzzes loudly all the while, from its first moment on (17)", softest > 0.7f && playing && calm < 0.05f, $"its angry sound turned up to {softest:0.00} at least (the game: 0.75), playing {playing}; that of calm bees at most {calm:0.00}");
            Check("its times run from the moment it sets off: 12 s in which it cannot be shaken off, 50 s of anger (17)", chase != null && Mathf.Abs(chase.until - Time.time - 12f) < 0.1f && swarm.beehiveDangerTick > 49.8f && swarm.beeDispersalTick < 0.05f,
                $"{(chase != null ? chase.until - Time.time : -1f):0.00} s, {swarm.beehiveDangerTick:0.00} s, without anybody so far {swarm.beeDispersalTick:0.00} s");
            ears.Begin();
            float began = Time.time, reached = -1f;
            List<string> way = new List<string>();
            for (float tell = 0f; Time.time - began < 3f && swarm != null;)
            {
                float off = Vector3.Distance(swarm.transform.position, local.Center);
                reached = reached < 0f && off < 2f ? Time.time - began : reached;
                if (Time.time - began >= tell)
                {
                    tell += 0.5f;
                    way.Add($"{Time.time - began:0.0}s {off:0.0} m");
                }
                yield return null;
            }
            ears.End(LoudnessFile("bees-come-" + where));
            yield return new WaitForSeconds(0.8f);
            Check("and from then on it is heard from as far as the game's bees (17)", swarm != null && Mathf.Approximately(swarm.beeAngryLoop.minDistance, asInTheGame.near) && Mathf.Approximately(swarm.beeAngryLoop.maxDistance, asInTheGame.far),
                swarm == null ? "the swarm is gone" : $"{swarm.beeAngryLoop.minDistance:0.##}-{swarm.beeAngryLoop.maxDistance:0.#} m, as it appeared {asInTheGame.near:0.##}-{asInTheGame.far:0.#} m");
            Check("then it comes for the scout, angry (17)", swarm != null && swarm.beesAngry && reached >= 0f, $"at them {reached:0.0} s after it set off: {string.Join(", ", way)}; its sounds now: hovering {(swarm != null ? swarm.beeIdleLoop.volume : 0f):0.00}, after somebody {(swarm != null ? swarm.beeAngryLoop.volume : 0f):0.00}");
            Heard around = Heard.Of(LoudnessFile("around-" + where)), hover = Heard.Of(LoudnessFile("bees-hover-" + where)), come = Heard.Of(LoudnessFile("bees-come-" + where));
            Check($"in the {where} the bees' hum stands out from everything else there while they hover (17)", hover.Hum > around.Hum + 6f && hover.Whole > around.Whole,
                $"{hover.Hum:0.0} dB against {around.Hum:0.0} dB where bees hum; hovering {hover}; coming {come}; everything else there before {around}");
        }
        finally
        {
            hush = false;
            caption.Over();
        }
    }

    private IEnumerator BeeReachCheck()
    {
        Character local = Local;
        if (!Rules.Enabled(Lvl.Hazards))
        {
            Info("the ambush swarm checks are skipped", $"testing ascent {target} (they come from 17)");
            yield break;
        }
        A17_BeeAmbush.HeldOff = true;
        Protect(true);
        yield return UntilUp(local);
        List<GameObject> walls = new List<GameObject>();
        List<BeeSwarm> made = new List<BeeSwarm>();
        Harmony mod = new Harmony(Plugin.Guid);
        bool silent = false;
        BeeSwarm Send()
        {
            HashSet<BeeSwarm> before = new HashSet<BeeSwarm>(FindObjectsByType<BeeSwarm>(FindObjectsSortMode.None));
            A17_BeeAmbush.Spawn(local);
            BeeSwarm swarm = FindObjectsByType<BeeSwarm>(FindObjectsSortMode.None).FirstOrDefault(b => !before.Contains(b));
            made.Add(swarm);
            return swarm;
        }
        void Remove(BeeSwarm swarm)
        {
            made.Remove(swarm);
            if (swarm != null)
            {
                setMine.Invoke(swarm.photonView, new object[] { true });
                PhotonNetwork.Destroy(swarm.gameObject);
            }
        }
        void Move(BeeSwarm swarm, Vector3 at)
        {
            swarm.transform.position = at;
            swarm.rb.position = at;
            swarm.rb.linearVelocity = Vector3.zero;
        }
        float Level(Vector3 a, Vector3 b) => Vector3.Distance(new Vector3(a.x, 0f, a.z), new Vector3(b.x, 0f, b.z));
        try
        {
            // In the open, and shut in between four walls under a low roof.
            List<Vector3> open = Enumerable.Range(0, 40).Select(_ => A17_BeeAmbush.SpawnPoint(local)).ToList();
            Check("in the open an ambush swarm appears 5 m away, in any direction (17)", open.All(p => Mathf.Abs(Level(p, local.Center) - 5f) < 0.05f),
                $"40 places: {open.Min(p => Level(p, local.Center)):0.00}-{open.Max(p => Level(p, local.Center)):0.00} m away (level), {open.Min(p => p.y - local.Center.y):0.0}-{open.Max(p => p.y - local.Center.y):0.0} m above the scout's middle");
            void Wall(Vector3 at, Vector3 size)
            {
                GameObject wall = GameObject.CreatePrimitive(PrimitiveType.Cube);
                wall.name = "UltimateAscentTestWall";
                wall.layer = LayerMask.NameToLayer("Map");
                wall.transform.position = at;
                wall.transform.localScale = size;
                walls.Add(wall);
            }
            foreach (Vector3 side in new[] { Vector3.forward, Vector3.back, Vector3.left, Vector3.right })
            {
                Wall(local.Center + side * 2.5f, side.x == 0f ? new Vector3(6f, 8f, 0.4f) : new Vector3(0.4f, 8f, 6f));
            }
            Physics.SyncTransforms();
            yield return null;
            Vector3 head = local.Head;
            List<Vector3> tight = Enumerable.Range(0, 20).Select(_ => A17_BeeAmbush.SpawnPoint(local)).ToList();
            Check("in a tight spot an ambush swarm appears 4 m above the scout's head (17)", tight.All(p => Vector3.Distance(p, head + Vector3.up * 4f) < 0.05f),
                $"between four walls, 20 places: {tight.Min(p => p.y - head.y):0.00}-{tight.Max(p => p.y - head.y):0.00} m above the head, {tight.Max(p => Level(p, head)):0.00} m aside");
            Wall(local.Head + Vector3.up * 2f, new Vector3(6f, 0.4f, 6f));
            Physics.SyncTransforms();
            yield return null;
            head = local.Head;
            BeeSwarm shut = Send();
            float under = shut.transform.position.y - head.y;
            Collider[] solid = shut.GetComponentsInChildren<Collider>(true).Where(c => !c.isTrigger).ToArray();
            float from = Time.time;
            while (Time.time - from < 12f && Vector3.Distance(shut.transform.position, local.Center) > 1.5f)
            {
                yield return null;
            }
            float reached = Vector3.Distance(shut.transform.position, local.Center);
            Check("under a roof 2 m above their head it appears below that roof, and gets at them (17)", under > 0.5f && under < 1.8f && reached <= 1.5f,
                $"{under:0.00} m above the head; {reached:0.0} m from the scout after {Time.time - from:0.0} s; solid parts of the swarm: {(solid.Length == 0 ? "none" : string.Join(", ", solid.Select(c => $"{c.name} {c.GetType().Name} {c.bounds.extents.x:0.00} m")))}");
            Remove(shut);
            foreach (GameObject wall in walls)
            {
                Destroy(wall);
            }
            walls.Clear();

            // When it loses its scout: how far they are from the bees, and from where the swarm appeared.
            BeeSwarm swarm = Send();
            yield return null;
            A17_BeeAmbush.chases.Remove(swarm);
            foreach ((bool angry, float gap, float away, bool keeps) in new[]
            {
                (true, 11f, 105f, true), (true, 13f, 105f, false), (true, 13f, 95f, true), (true, 60f, 95f, true),
                (false, 7f, 105f, true), (false, 9f, 105f, false), (false, 9f, 95f, true), (false, 60f, 95f, true),
            })
            {
                swarm.beehiveDangerTick = angry ? 50f : 0f;
                for (int frame = 0; frame < 30 && swarm.beesAngry != angry; frame++)
                {
                    yield return null;
                }
                Move(swarm, local.Center + Vector3.up * gap);
                swarm.lastSawBeehivePosition = local.Center + Vector3.right * away;
                swarm.currentAggroCharacter = local;
                yield return null;
                yield return null;
                yield return null;
                bool kept = swarm.currentAggroCharacter == local;
                Check($"{(angry ? "angry" : "calm")} ambush bees {gap:0} m from a scout {away:0} m from where they appeared {(keeps ? "stay after" : "lose")} them (17)",
                    kept == keeps && swarm.beesAngry == angry, $"after them {kept}, angry {swarm.beesAngry}, {Vector3.Distance(swarm.transform.position, local.Center):0.0} m");
            }
            // Left far behind, but not far from where it appeared: it comes.
            swarm.beehiveDangerTick = 50f;
            Move(swarm, local.Center + Vector3.up * 60f);
            swarm.lastSawBeehivePosition = swarm.transform.position;
            swarm.currentAggroCharacter = local;
            from = Time.time;
            while (Time.time - from < 20f && Vector3.Distance(swarm.transform.position, local.Center) > 3f)
            {
                yield return null;
            }
            float came = Vector3.Distance(swarm.transform.position, local.Center);
            Check("60 m behind its scout an ambush swarm still catches up with them standing (17)", came <= 3f && swarm.currentAggroCharacter == local, $"{came:0.0} m away after {Time.time - from:0.0} s");

            // Nobody to go for: how long it lasts, while the sound is looked at on two others.
            swarm.beehiveDangerTick = 0f;
            swarm.beeDispersalTick = 0f;
            Move(swarm, local.Center + Vector3.up * 60f);
            swarm.lastSawBeehivePosition = swarm.transform.position;
            swarm.currentAggroCharacter = null;
            float left = Time.time;
            float ended = -1f;
            IEnumerator Wait(float seconds, Action each)
            {
                for (float until = Time.time + seconds; Time.time < until;)
                {
                    each?.Invoke();
                    if (ended < 0f && (swarm == null || swarm.dispersing))
                    {
                        ended = Time.time - left;
                    }
                    yield return null;
                }
            }

            // As on a guest's game: swarms another player's game runs. One sent after the scout, one like a hive's, calm.
            MethodInfo behave = AccessTools.Method(typeof(BeeSwarm), nameof(BeeSwarm.UpdateBeehavior));
            // (Only that fix: what else the mod does there stays.)
            mod.Unpatch(behave, AccessTools.Method(typeof(BeeFixes.HeardByEveryone), "Postfix"));
            silent = true;
            BeeSwarm ambush = Send();
            BeeSwarm hive = PhotonNetwork.Instantiate(A17_BeeAmbush.PrefabName(), local.Center + Vector3.up * 4f, Quaternion.identity, 0).GetComponent<BeeSwarm>();
            made.Add(hive);
            hive.beehiveID = -1;
            setMine.Invoke(ambush.photonView, new object[] { false });
            setMine.Invoke(hive.photonView, new object[] { false });
            ambush.SetBeesAngryRPC(true);
            // (An ambush is heard at once; here as the game has them, silent at first.)
            yield return null;
            ambush.beeAngryLoop.volume = 0f;
            float gapNow = 4f;
            void Hold()
            {
                Move(ambush, local.Center + Vector3.up * gapNow);
                Move(hive, local.Center + Vector3.up * gapNow + Vector3.right * 0.5f);
            }
            string Says(BeeSwarm s) => $"after somebody {s.beeAngryLoop.volume:0.00}, hovering {s.beeIdleLoop.volume:0.00} (playing {s.beeAngryLoop.isPlaying}/{s.beeIdleLoop.isPlaying})";
            bool Chase(BeeSwarm s) => s.beeAngryLoop.volume > 0.6f && s.beeIdleLoop.volume < 0.1f && s.beeAngryLoop.isPlaying;
            bool Hover(BeeSwarm s) => s.beeIdleLoop.volume > 0.6f && s.beeAngryLoop.volume < 0.1f && s.beeIdleLoop.isPlaying;
            yield return Wait(3f, Hold);
            Check("without the fix a guest hears no bees", ambush.beeAngryLoop.volume < 0.05f && ambush.beeIdleLoop.volume < 0.05f && hive.beeAngryLoop.volume < 0.05f && hive.beeIdleLoop.volume < 0.05f,
                $"ambush: {Says(ambush)}; hive's: {Says(hive)}");
            mod.CreateClassProcessor(typeof(BeeFixes.HeardByEveryone)).Patch();
            silent = false;
            yield return Wait(3f, Hold);
            Check("a guest hears bees that are after a scout", Chase(ambush) && Chase(hive), $"ambush: {Says(ambush)}; a hive's: {Says(hive)}");
            // Beyond the hive bees' reach the ambush swarm is still after them; then that one loses them too.
            gapNow = 20f;
            yield return Wait(3f, Hold);
            Check("a guest hears hive bees only hover once they lost the scout, an ambush swarm still come", Chase(ambush) && Hover(hive), $"20 m away: ambush: {Says(ambush)}; a hive's: {Says(hive)}");
            ambush.lastSawBeehivePosition = local.Center + Vector3.right * 105f;
            yield return Wait(3f, Hold);
            Check("a guest hears an ambush swarm hover once it lost the scout", Hover(ambush), $"20 m away, 105 m from where it appeared: {Says(ambush)}");
            Remove(ambush);
            Remove(hive);
            // An ambush from its first moment on: a guest hears it buzz as the host does, and then come.
            BeeSwarm fresh = Send();
            setMine.Invoke(fresh.photonView, new object[] { false });
            yield return null;
            float softest = 1f, calm = 0f;
            yield return Wait(1.9f, () =>
            {
                softest = Mathf.Min(softest, fresh.beeAngryLoop.volume);
                calm = Mathf.Max(calm, fresh.beeIdleLoop.volume);
            });
            fresh.SetBeesAngryRPC(true);
            yield return Wait(1f, () => Move(fresh, local.Center + Vector3.up * 5f));
            Check("a guest hears a new ambush swarm buzz loudly from its first moment on, and then come (17)", softest > 0.7f && calm < 0.05f && Chase(fresh), $"in the first 2 s its angry sound {softest:0.00} at least, that of calm bees {calm:0.00} at most; then {Says(fresh)}");
            Remove(fresh);
            while (ended < 0f && Time.time - left < 40f)
            {
                yield return Wait(0.2f, null);
            }
            Check("without anyone to chase an ambush swarm disperses after 30 s (17)", ended > 29.3f && ended < 31f, ended < 0f ? "still there after 40 s" : $"after {ended:0.0} s");
        }
        finally
        {
            if (silent)
            {
                mod.CreateClassProcessor(typeof(BeeFixes.HeardByEveryone)).Patch();
            }
            foreach (GameObject wall in walls)
            {
                Destroy(wall);
            }
            foreach (BeeSwarm swarm in made.ToList())
            {
                Remove(swarm);
            }
            A17_BeeAmbush.HeldOff = false;
        }
    }
}
