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

/// <summary>Where an ambush swarm appears, when it loses its scout, when it disperses (beereach, 17), and the bees' sound on a guest's game (beesound).</summary>
internal sealed partial class Runner
{
    private static readonly MethodInfo setMine = AccessTools.PropertySetter(typeof(PhotonView), nameof(PhotonView.IsMine));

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
                (true, 11f, 160f, true), (true, 13f, 160f, false), (true, 13f, 140f, true), (true, 60f, 140f, true),
                (false, 7f, 160f, true), (false, 9f, 160f, false), (false, 9f, 140f, true), (false, 60f, 140f, true),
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
            mod.Unpatch(behave, HarmonyPatchType.Postfix, Plugin.Guid);
            silent = true;
            BeeSwarm ambush = Send();
            BeeSwarm hive = PhotonNetwork.Instantiate(A17_BeeAmbush.PrefabName(), local.Center + Vector3.up * 4f, Quaternion.identity, 0).GetComponent<BeeSwarm>();
            made.Add(hive);
            hive.beehiveID = -1;
            setMine.Invoke(ambush.photonView, new object[] { false });
            setMine.Invoke(hive.photonView, new object[] { false });
            ambush.SetBeesAngryRPC(true);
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
            ambush.lastSawBeehivePosition = local.Center + Vector3.right * 160f;
            yield return Wait(3f, Hold);
            Check("a guest hears an ambush swarm hover once it lost the scout", Hover(ambush), $"20 m away, 160 m from where it appeared: {Says(ambush)}");
            Remove(ambush);
            Remove(hive);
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
