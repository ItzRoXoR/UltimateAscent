using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using Photon.Pun;
using UltimateAscent.Core;
using UltimateAscent.Features;
using UnityEngine;
using Zorro.Core;

namespace UltimateAscent.SmokeTest;

/// <summary>Whether opening chests, and the Gloom's spirits coming and going, make the game stutter.</summary>
internal sealed partial class Runner
{
    private readonly List<(string what, string kind, float at, float lasts)> lagEvents = new List<(string, string, float, float)>();

    /// <summary>Something has happened that may cost a frame; what comes within so many seconds of it counts as its.</summary>
    private void LagEvent(string what, string kind, float lasts) => lagEvents.Add((what, kind, FrameBook.Now, lasts));

    /// <summary>The frames from here to there: how many a second, and the longest.</summary>
    private static (float mean, float middle, float longest, int over20, int over33) LagWithin(float from, float to)
    {
        List<float> ms = FrameBook.Frames.Where(f => f.at > from && f.at <= to).Select(f => f.ms).OrderBy(m => m).ToList();
        return ms.Count == 0 ? (0f, 0f, 0f, 0, 0) : (ms.Average(), ms[ms.Count / 2], ms[ms.Count - 1], ms.Count(m => m > 20f), ms.Count(m => m > 33.4f));
    }

    private void LagSaid()
    {
        foreach ((string what, string kind, float at, float lasts) in lagEvents)
        {
            (float mean, float middle, float longest, int over20, int over33) = LagWithin(at, at + lasts);
            (_, float before, float longestBefore, _, _) = LagWithin(at - 1f, at);
            string causes = string.Join(" | ", FrameBook.LongOnes.Where(l => FrameBook.Frames[l.frame].at > at && FrameBook.Frames[l.frame].at <= at + lasts).OrderByDescending(l => FrameBook.Frames[l.frame].ms).Take(3)
                .Select(l => $"{FrameBook.Frames[l.frame].ms:0} ms after {FrameBook.Frames[l.frame].at - at:0.00} s{(FrameBook.Frames[l.frame].cleaned ? " (memory cleaned up)" : "")}: {l.stages}{(l.methods != "" ? $"; {l.methods}" : "")}"));
            Info($"lag: {what}", $"longest frame {longest:0.0} ms, the usual one {middle:0.0}; in the second before {before:0.0} (longest {longestBefore:0.0}); over 20 ms: {over20}, over 33: {over33}{(causes != "" ? "; " + causes : "")}");
        }
        foreach (IGrouping<string, (string what, string kind, float at, float lasts)> same in lagEvents.GroupBy(e => e.kind))
        {
            List<float> longest = same.Select(e => LagWithin(e.at, e.at + e.lasts).longest).ToList();
            float before = same.Average(e => LagWithin(e.at - 1f, e.at).middle), during = same.Average(e => LagWithin(e.at, e.at + e.lasts).middle);
            Info($"lag, all of a kind: {same.Key}", $"{longest.Count}x; the longest frame each time: {string.Join(", ", longest.Select(m => m.ToString("0")))} ms; the usual frame {during:0.0} ms, before it {before:0.0}");
        }
    }

    /// <summary>
    /// "-Only chestlag": in every part of the map up to three chests of each kind are opened with the scout right before them;
    /// every frame is timed. With "spiritlag" the Gloom's spirits come for the scout as well (with only that, no chests).
    /// </summary>
    private IEnumerator ChestLag()
    {
        MapHandler map = Singleton<MapHandler>.Instance;
        bool chests = AskedFor("chestlag"), spirits = AskedFor("spiritlag");
        lagEvents.Clear();
        FirstHeard.Begin();
        yield return BeginBook();
        HeldWeather.Hold(true);
        try
        {
            for (int part = 0; part < map.segments.Length; part++)
            {
                for (float until = Time.time + 40f; Time.time < until && Piecemeal.Busy;)
                {
                    yield return new WaitForSeconds(0.25f);
                }
                string place = $"{Map.CurrentPlace}";
                Vector3 back = Local.Center;
                if (Map.CurrentPlace == Place.Caldera)
                {
                    // (Its campfire was lit as in a real climb, not jumped to.)
                    Info("lag: the Caldera's last stretch", $"{CalderaPathEruptions.Ground.Count} spots to erupt on");
                }
                if (chests)
                {
                    List<Luggage> here = map.segments[part].segmentParent.GetComponentsInChildren<Luggage>().Where(c => !(c is RespawnChest) && c.state == Luggage.LuggageState.Closed).ToList();
                    FrameBook.Enter($"chests, {place}");
                    foreach (IGrouping<string, Luggage> kind in here.GroupBy(c => c.name.Split('(')[0].Trim()).OrderBy(k => k.Key))
                    {
                        int number = 0;
                        foreach (Luggage chest in kind.OrderBy(c => Vector3.Distance(c.transform.position, back)).Take(3))
                        {
                            yield return BeforeChest(chest);
                            int items = Item.ALL_ITEMS.Count;
                            LagEvent($"{kind.Key} {++number}, {place}", kind.Key, 2.5f);
                            chest.Interact_CastFinished(Local);
                            yield return new WaitForSeconds(2.6f);
                            Info($"lag: {kind.Key} {number}, {place}, opened", $"{chest.state}, {Item.ALL_ITEMS.Count - items} more items; the scout {Vector3.Distance(Local.Center, chest.transform.position):0.0} m from it");
                        }
                    }
                    FrameBook.Leave();
                    yield return WarpOnto(back);
                }
                if (spirits && Map.CurrentPlace == Place.Gloom)
                {
                    yield return SpiritLag();
                    yield return WarpOnto(back);
                    if (!chests)
                    {
                        break;
                    }
                }
                Campfire fire = map.segments[part].segmentCampfire != null ? map.segments[part].segmentCampfire.GetComponentInChildren<Campfire>(true) : null;
                if (fire == null)
                {
                    break;
                }
                yield return WarpOnto(fire.transform.position + Vector3.back * 1.6f + Vector3.up * 1.2f);
                fire.Interact_CastFinished(Local);
                yield return new WaitForSeconds(15f);
            }
            Check("lag: the frames round every chest and spirit are timed", lagEvents.Count > 0, $"{lagEvents.Count}; the scout dead: {Local.data.dead}");
        }
        finally
        {
            HeldWeather.Hold(false);
            LagSaid();
            Info("lag: sounds first unpacked as they were heard", FirstHeard.Told(40));
            FirstHeard.End();
            EndBook("lag.");
            if (AskedFor("flytimers"))
            {
                MethodClock.End();
            }
        }
    }

    /// <summary>The scout stands (or hangs in the air for a moment) right before a chest and looks at it.</summary>
    private IEnumerator BeforeChest(Luggage chest)
    {
        Vector3 at = chest.transform.position;
        Vector3 from = at + chest.transform.forward * 2.2f;
        foreach (Vector3 way in new[] { chest.transform.forward, chest.transform.right, -chest.transform.right, -chest.transform.forward })
        {
            Vector3 flat = Vector3.ProjectOnPlane(way, Vector3.up).normalized;
            if (flat != Vector3.zero && Physics.Raycast(at + flat * 2.2f + Vector3.up * 2f, Vector3.down, out RaycastHit ground, 5f, HelperFunctions.terrainMapMask) && !Physics.Linecast(at + Vector3.up * 1.2f, ground.point + Vector3.up * 1.2f, HelperFunctions.terrainMapMask))
            {
                from = ground.point;
                break;
            }
        }
        Local.photonView.RPC("WarpPlayerRPC", RpcTarget.All, from + Vector3.up * 1.1f, false);
        for (float until = Time.time + 2.2f; Time.time < until;)
        {
            Vector3 to = at + Vector3.up * 0.4f - Local.Head;
            Local.data.lookValues = new Vector2(Mathf.Atan2(to.x, to.z) * Mathf.Rad2Deg, Mathf.Atan2(to.y, new Vector2(to.x, to.z).magnitude) * Mathf.Rad2Deg);
            yield return null;
        }
    }

    /// <summary>Six spirits, one after another: each comes, circles its scout and flings them about, goes, and leaves them in the white fog.</summary>
    private IEnumerator SpiritLag()
    {
        float surface = Shader.GetGlobalFloat("HeightFogHeight");
        Vector3 floor = Vector3.zero;
        if (!FindObjectsByType<Item>(FindObjectsSortMode.None).Where(i => i.gameObject.name.StartsWith("Glizzy_CattailVariant")).Select(i => i.transform.position)
            .Any(near => GhostLane(near, 4f, out floor, out _, out _, at => at.y + 3f < surface)))
        {
            Fail("lag: open ground in the Gloom's sleepy fog");
            yield break;
        }
        yield return WarpOnto(floor + Vector3.up * 1.1f);
        IEnumerator WithoutTheGhost(float seconds, Func<bool> until = null)
        {
            for (float end = Time.time + seconds; Time.time < end && (until == null || !until());)
            {
                GloomSpirits.Wait = 60f;
                global::Peak.GhostBallSpawner.Instance.tick = 0f;
                if (global::Peak.GhostBallSpawner.Instance.currentGhostBall != null)
                {
                    PhotonNetwork.Destroy(global::Peak.GhostBallSpawner.Instance.currentGhostBall.gameObject);
                }
                yield return null;
            }
        }
        yield return WithoutTheGhost(3f);
        FrameBook.Enter("spirits, Gloom");
        for (int number = 1; number <= 6; number++)
        {
            yield return WithoutTheGhost(2f);
            LagEvent($"spirit {number} comes", "a spirit comes", 0.6f);
            GloomSpirits.Call(Local);
            yield return WithoutTheGhost(0.6f);
            float began = FrameBook.Now;
            yield return WithoutTheGhost(6f, () => GloomSpirits.Around.Count == 0);
            lagEvents.Add(($"spirit {number} circles", "a spirit circles its scout", began, FrameBook.Now - began - 0.05f));
            lagEvents.Add(($"spirit {number} goes", "a spirit goes", FrameBook.Now - 0.05f, 0.6f));
            yield return WithoutTheGhost(0.6f);
            began = FrameBook.Now;
            yield return WithoutTheGhost(9f, () => GloomSpirits.Blind <= 0f);
            lagEvents.Add(($"the white fog after spirit {number}", "the white fog it leaves", began, FrameBook.Now - began));
        }
        FrameBook.Leave();
        Info("lag: the spirits", $"the scout at {Local.Center:F0}, in the fog {Local.Center.y < surface}; {GloomSpirits.Around.Count} still about");
    }
}
