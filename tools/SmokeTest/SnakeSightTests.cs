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

/// <summary>How near a snake goes for a scout: 10 m for a ground snake that sees them, 8 m for a tree snake (snakesight, 17).</summary>
internal sealed partial class Runner
{
    /// <summary>What a snake did while the scout stood somewhere: how long it left them be beyond its reach, and how near they were when it went for them.</summary>
    private sealed class Noticed
    {
        internal float at = -1f;
        internal float beyond;
        internal float nearestBeyond = float.MaxValue;
    }

    /// <summary>
    /// Snakes of the map, each alone against the scout: the scout stands just beyond its reach, in its view, then just
    /// within it. A tree snake's scout then gets further off than it keeps after while it hisses: it sleeps on.
    /// </summary>
    private IEnumerator SnakeSightCheck()
    {
        Character local = Local;
        if (Singleton<MapHandler>.Instance.currentSegment < (int)Segment.Tropics)
        {
            MapHandler.JumpToSegment(Segment.Tropics);
            yield return new WaitForSeconds(8f);
        }
        if (Map.CurrentPlace != Place.Tropics)
        {
            Info("the snakes' notice checks are skipped", $"no Tropics here ({Map.CurrentPlace})");
            yield break;
        }
        for (float until = Time.time + 10f; Time.time < until && (Piecemeal.Busy || Snakes.All.Count == 0);)
        {
            yield return null;
        }
        List<Snake> snakes = Snakes.All.Where(s => s != null).ToList();
        bool InView(Snake snake) => HelperFunctions.LineCheck(snake.Head + Vector3.up * 0.3f, local.Center, HelperFunctions.LayerType.TerrainMap).transform == null;
        IEnumerator StandAt(Vector3 place)
        {
            local.photonView.RPC("WarpPlayerRPC", RpcTarget.All, place + Vector3.up * 1.2f, false);
            yield return new WaitForSeconds(0.3f);
            for (float until = Time.time + 5f; Time.time < until && (local.warping || !local.data.isGrounded);)
            {
                yield return null;
            }
        }
        IEnumerator Watch(Snake snake, string calm, float reach, float seconds, Noticed seen)
        {
            for (float until = Time.time + seconds; Time.time < until && seen.at < 0f;)
            {
                float off = Vector3.Distance(snake.Head, local.Center);
                if (snake.Doing != calm)
                {
                    seen.at = off;
                }
                else if (off > reach && (snake.IsTree || InView(snake)))
                {
                    seen.beyond += Time.deltaTime;
                    seen.nearestBeyond = Mathf.Min(seen.nearestBeyond, off);
                }
                yield return null;
            }
        }
        Protect(true);
        Action undo = CalmForMeasuring();
        A17_BeeAmbush.HeldOff = true;
        try
        {
            foreach (bool tree in new[] { false, true })
            {
                float reach = tree ? Snakes.TreeWakeDistance : Snakes.GroundNoticeDistance;
                float before = tree ? 5f : 7f;
                string calm = tree ? "Sleeping" : "Wandering";
                string kind = tree ? "a tree snake" : "a ground snake";
                foreach (Snake snake in snakes)
                {
                    snake.Ignore();
                }
                // The nearest with room to stand both just beyond its reach and just within it.
                Snake subject = null;
                Vector3? outside = null, inside = null;
                foreach (Snake snake in snakes.Where(s => s.IsTree == tree && s.Doing == calm).OrderBy(s => Vector3.Distance(s.Head, local.Center)))
                {
                    outside = StandNear(snake.Head, reach + 0.5f, reach + 1.9f, seeIt: true) ?? (tree ? StandNear(snake.Head, reach + 0.5f, reach + 1.9f) : null);
                    inside = outside.HasValue ? StandNear(snake.Head, before + 0.8f, reach - 0.4f, seeIt: true) ?? (tree ? StandNear(snake.Head, before + 0.8f, reach - 0.4f) : null) : null;
                    if (inside.HasValue)
                    {
                        subject = snake;
                        break;
                    }
                }
                if (subject == null)
                {
                    Fail($"{kind} with room to stand {before + 0.8f:0.0}-{reach + 1.9f:0.0} m from it", $"{snakes.Count(s => s.IsTree == tree && s.Doing == calm)} {calm.ToLowerInvariant()}");
                    continue;
                }
                Noticed far = new Noticed();
                for (int attempt = 0; attempt < 3; attempt++)
                {
                    yield return StandAt(outside.Value);
                    far = new Noticed();
                    subject.Unaware = false;
                    yield return Watch(subject, calm, reach, 3f, far);
                    subject.Ignore();
                    for (float until = Time.time + 3f; Time.time < until && subject.Doing != calm;)
                    {
                        yield return null;
                    }
                    if (far.beyond >= 1.5f || far.at > reach + 0.1f)
                    {
                        break;
                    }
                    // A wandering snake had come up to within its reach by itself too soon: once more, from beyond it again.
                    outside = StandNear(subject.Head, reach + 0.5f, reach + 1.9f, seeIt: true) ?? outside;
                }
                // A wandering snake has moved on: the place within its reach is looked for again.
                Vector3 close = (tree ? inside : StandNear(subject.Head, before + 0.8f, reach - 0.4f, seeIt: true) ?? inside).Value;
                yield return StandAt(close);
                Noticed near = new Noticed();
                subject.Unaware = false;
                yield return Watch(subject, calm, reach, 4f, near);
                string then = subject.Doing;
                Check($"{kind} goes for a scout within {reach:0} m, not beyond (17)",
                    far.beyond >= 1.5f && (far.at < 0f || far.at <= reach + 0.1f) && near.at > before && near.at <= reach + 0.1f,
                    $"left a scout {(far.beyond > 0f ? far.nearestBeyond.ToString("0.0") : "?")} m off and further alone for {far.beyond:0.0} s{(far.at >= 0f ? $", then went for them at {far.at:0.0} m" : "")}; went for them at {near.at:0.0} m ({then}; before this change: {before:0} m)");
                if (tree && then == "Hissing")
                {
                    Vector3? away = StandNear(subject.Head, Snakes.TreeLosesDistance + 0.6f, Snakes.TreeLosesDistance + 3f);
                    if (away.HasValue)
                    {
                        local.photonView.RPC("WarpPlayerRPC", RpcTarget.All, away.Value + Vector3.up * 1.2f, false);
                        float gone = -1f;
                        bool struck = false;
                        for (float from = Time.time; Time.time - from < 3.5f;)
                        {
                            gone = gone < 0f && subject.Doing == "Sleeping" ? Time.time - from : gone;
                            struck |= subject.Doing == "Lunging" || subject.Doing == "Waking";
                            yield return null;
                        }
                        Check($"a tree snake sleeps on when the scout it hissed at gets further than {Snakes.TreeLosesDistance:0} m (17)", gone >= 0f && !struck && subject.Doing == "Sleeping",
                            $"the scout {Vector3.Distance(subject.Head, local.Center):0.0} m off; asleep again after {gone:0.0} s, uncoiled or struck {struck}, now {subject.Doing}");
                    }
                    else
                    {
                        Info("a tree snake's scout getting away is not checked", "no room to stand 10.6-13 m from it");
                    }
                }
                subject.Ignore();
            }
        }
        finally
        {
            foreach (Snake snake in snakes.Where(s => s != null))
            {
                snake.Unaware = false;
            }
            A17_BeeAmbush.HeldOff = false;
            undo();
            Protect(true);
        }
    }
}
