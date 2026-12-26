using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using HarmonyLib;
using Photon.Pun;
using UltimateAscent.Core;
using UltimateAscent.Features;
using UnityEngine;

namespace UltimateAscent.SmokeTest;

/// <summary>What comes up by its name in the middle of a climb: read from the disk, made, and heard, all in one frame.</summary>
internal sealed partial class Runner
{
    /// <summary>
    /// "-Only visitors": how long the first and the second of each hold the game up, and which sounds are unpacked for it. (The Gloom's big ghost,
    /// the Mesa's tornado, the raven that steals voices; and what is made of a scout that dies.)
    /// </summary>
    private IEnumerator Visitors()
    {
        FirstHeard.Begin();
        yield return BeginBook();
        HeldWeather.Hold(true);
        Peak.Island.RavenPerch perch = Resources.FindObjectsOfTypeAll<Peak.Island.RavenPerch>().FirstOrDefault(p => p != null && p.gameObject.scene.IsValid());
        object thief = perch != null ? AccessTools.Field(typeof(Peak.Island.RavenPerch), "voiceThiefPrefab").GetValue(perch) : null;
        string raven = thief is Component one && one != null ? one.name : null;
        try
        {
            yield return new WaitForSeconds(3f);
            foreach (string name in new[] { "GhostBall", "Tornado", raven, "MushroomZombie_Player", "PetrifiedScout", "PlayerGhost" }.Where(n => n != null))
            {
                Stopwatch clock = Stopwatch.StartNew();
                GameObject prefab = Resources.Load<GameObject>(name);
                double load = clock.Elapsed.TotalMilliseconds;
                if (prefab == null)
                {
                    Info($"visitor: {name}", "no such thing");
                    continue;
                }
                string sounds = string.Join(", ", prefab.GetComponentsInChildren<AudioSource>(true).Where(s => s.clip != null)
                    .Select(s => $"'{s.clip.name}' {s.clip.length:0.0} s{(s.playOnAwake ? " at once" : "")} ({s.clip.loadType}, {s.clip.loadState})").Distinct());
                Info($"visitor: {name}", $"read in {load:0.0} ms; {prefab.GetComponentsInChildren<Transform>(true).Length} objects, {prefab.GetComponentsInChildren<Renderer>(true).Length} drawn; its sounds: {sounds}");
                yield return new WaitForSeconds(1f);
                if (name != "GhostBall" && name != "Tornado" && name != raven)
                {
                    continue;
                }
                for (int time = 1; time <= 2; time++)
                {
                    int heard = FirstHeard.Heard.Count;
                    Vector3 spot = Local.Center + Vector3.forward * 45f + Vector3.up * 5f;
                    FrameBook.Enter($"visitor {name}, number {time}");
                    clock.Restart();
                    GameObject made = PhotonNetwork.Instantiate(name, spot, Quaternion.identity, 0, name == "Tornado" ? new object[] { ExtraTornadoes.Marker } : null);
                    double took = clock.Elapsed.TotalMilliseconds;
                    if (name == "Tornado")
                    {
                        PhotonView view = made.GetComponent<PhotonView>();
                        view.RPC("RPCA_InitTornado", RpcTarget.All, view.ViewID);
                    }
                    yield return new WaitForSeconds(4f);
                    if (made != null)
                    {
                        PhotonNetwork.Destroy(made);
                    }
                    yield return new WaitForSeconds(1f);
                    FrameBook.Leave();
                    Info($"visitor: {name}, number {time}", $"made in {took:0.0} ms; unpacked: {string.Join(", ", FirstHeard.Heard.Skip(heard).Select(h => $"{h.name} {h.seconds:0.0} s (frame {h.ms:0} ms)"))}");
                }
            }

            // The big ghost's burst, as it comes in the game.
            GameObject ghost = Resources.Load<GameObject>("GhostBall");
            GameObject burst = ghost != null ? ghost.GetComponent<Peak.GhostBall>().explosionPrefab : null;
            for (int time = 1; time <= 2 && burst != null; time++)
            {
                int heard = FirstHeard.Heard.Count;
                FrameBook.Enter($"visitor: the ghost's burst, number {time}");
                GameObject made = Instantiate(burst, Local.Center + Vector3.forward * 60f + Vector3.up * 5f, Quaternion.identity);
                yield return new WaitForSeconds(5f);
                FrameBook.Leave();
                if (made != null)
                {
                    Destroy(made);
                }
                Info($"visitor: the ghost's burst, number {time}", $"unpacked: {string.Join(", ", FirstHeard.Heard.Skip(heard).Select(h => $"{h.name} {h.seconds:0.0} s (frame {h.ms:0} ms)"))}");
            }
        }
        finally
        {
            HeldWeather.Hold(false);
            EndBook("visitors.");
            FirstHeard.End();
        }
    }
}
