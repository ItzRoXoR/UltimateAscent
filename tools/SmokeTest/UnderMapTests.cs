using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using UltimateAscent.Core;
using UltimateAscent.Features;
using UnityEngine;
using Zorro.Core;
using Random = UnityEngine.Random;

namespace UltimateAscent.SmokeTest;

/// <summary>Whether the mobs' spots up the mountains are in the open, and not in the hollow behind the rocks of the cliffs.</summary>
internal sealed partial class Runner
{
    /// <summary>Places in the hollow behind the cliff, seen in pictures (Level_161's Alps): goats walked about in there.</summary>
    private static readonly Vector3[] Hollow = { new Vector3(6.9f, 785.4f, 1177.9f), new Vector3(12.8f, 787.2f, 1175.2f), new Vector3(21.3f, 798.8f, 1165.3f), new Vector3(10.3f, 782.3f, 1178.4f), new Vector3(7f, 786.4f, 1175.7f) };

    /// <summary>
    /// What NewMobs.InTheOpen says where the answer is known: on the first surface from the sky (in the open), 1.5 m beneath
    /// it where it is the map's own level ground with nothing open between (not), and in a hollow seen in pictures (not).
    /// </summary>
    private IEnumerator UnderMapProbe(Segment part)
    {
        MapHandler maps = Singleton<MapHandler>.Instance;
        if (maps.currentSegment < (int)part)
        {
            MapHandler.JumpToSegment(part);
            yield return new WaitForSeconds(8f);
        }
        Transform segment = maps.segments[(int)part].segmentParent.transform;
        if (maps.currentSegment != (int)part || !Map.WayThrough(segment, (int)part, out Vector3 a, out Vector3 b))
        {
            Info("what spots are in the open is not measured here", $"{part}, at {Map.CurrentPlace}");
            yield break;
        }
        Vector3 across = Vector3.Cross(Vector3.up, Vector3.ProjectOnPlane(b - a, Vector3.up).normalized);
        float top = Mathf.Max(a.y, b.y) + 200f;
        int open = 0, openSaid = 0, below = 0, belowSaid = 0;
        for (int i = 0; i < 6000; i++)
        {
            if (i % 100 == 99)
            {
                yield return null;
            }
            Vector3 probe = Vector3.Lerp(a, b, Random.value) + across * Random.Range(-70f, 70f);
            if (!Physics.Raycast(new Vector3(probe.x, top, probe.z), Vector3.down, out RaycastHit hit, 800f, HelperFunctions.terrainMapMask, QueryTriggerInteraction.Ignore) || hit.normal.y < 0.5f)
            {
                continue;
            }
            open++;
            openSaid += NewMobs.InTheOpen(hit.point) ? 1 : 0;
            Vector3 beneath = hit.point + Vector3.down * 1.5f;
            if (hit.normal.y < 0.8f || !NewMobs.IsTerrain(hit.collider)
                || Physics.Raycast(beneath, Vector3.up, 1.6f, HelperFunctions.terrainMapMask, QueryTriggerInteraction.Ignore)
                || Physics.Raycast(hit.point + Vector3.down * 0.05f, Vector3.down, 1.6f, HelperFunctions.terrainMapMask, QueryTriggerInteraction.Ignore))
            {
                // Steep, or something else on the line under it (a thin ledge with air beneath it, other ground): no telling.
                continue;
            }
            below++;
            belowSaid += NewMobs.InTheOpen(beneath) ? 1 : 0;
        }
        bool known = part == Segment.Alpine && UnityEngine.SceneManagement.SceneManager.GetActiveScene().name == "Level_161";
        int hollow = known ? Hollow.Count(NewMobs.InTheOpen) : 0;
        Check($"spots on open ground are in the open, those under the ground or behind the cliff are not ({Map.CurrentPlace}) (17)", open > 200 && openSaid >= open * 0.95f && belowSaid == 0 && hollow == 0,
            $"{openSaid} of {open} places on open ground are in the open by the rule, {belowSaid} of {below} 1.5 m under the ground{(known ? $", {hollow} of {Hollow.Length} in the hollow behind the cliff" : "")}");
    }

    /// <summary>What the looks up from a point meet first: how many the sky, how many the map from behind, and all of them in words.</summary>
    private static (int sky, int behind, string words) Looks(Vector3 from)
    {
        bool backfaces = Physics.queriesHitBackfaces;
        Physics.queriesHitBackfaces = true;
        int sky = 0, behind = 0;
        List<string> words = new List<string>();
        foreach (Vector3 look in NewMobs.SkyLooks)
        {
            if (!Physics.Raycast(from, look, out RaycastHit hit, 400f, HelperFunctions.terrainMapMask, QueryTriggerInteraction.Ignore))
            {
                sky++;
                words.Add("sky");
                continue;
            }
            bool back = Vector3.Dot(hit.normal, look) > 0f;
            behind += back && NewMobs.IsTerrain(hit.collider) ? 1 : 0;
            words.Add($"{hit.collider.name} {hit.distance:0} m{(back ? " from behind" : "")}");
        }
        Physics.queriesHitBackfaces = backfaces;
        return (sky, behind, string.Join(", ", words));
    }

    /// <summary>Five draws with spots taken that have no sky over them, as before: how many of the mobs up the mountain had next to none.</summary>
    private static string NoSky(Func<List<Vector3>> draw)
    {
        NewMobs.OpenOnly = false;
        try
        {
            List<Vector3> spots = Enumerable.Range(0, 5).SelectMany(_ => draw()).ToList();
            List<int> sky = spots.Select(s => Looks(s + Vector3.up * 0.3f).sky).ToList();
            return $"{sky.Count(n => n < 3)} of {spots.Count} up the mountain in five draws (none at all over {sky.Count(n => n == 0)}); by how many of the 13 looks see it: {string.Join(", ", sky.GroupBy(n => n).OrderBy(g => g.Key).Select(g => $"{g.Key}: {g.Count()}"))}";
        }
        finally
        {
            NewMobs.OpenOnly = true;
        }
    }

    /// <summary>
    /// Pictures of a mob at spots of a new draw up the mountain (nothing spawned), those with rock over them first: each from
    /// 10 m off the way the spot is freest to, at eye level or from above.
    /// </summary>
    private IEnumerator MobPlacesView(Segment part)
    {
        if (Singleton<MapHandler>.Instance.currentSegment < (int)part)
        {
            MapHandler.JumpToSegment(part);
            yield return new WaitForSeconds(8f);
        }
        bool ofGoats = part == Segment.Alpine;
        for (float until = Time.time + 10f; Time.time < until && (Piecemeal.Busy || (ofGoats ? Goats.All.Count : Snakes.All.Count) == 0);)
        {
            yield return null;
        }
        Goat goat = ofGoats ? Goats.All.FirstOrDefault(g => g != null) : null;
        Snake snake = ofGoats ? null : Snakes.All.FirstOrDefault(s => s != null && !s.IsTree);
        Transform segment = Singleton<MapHandler>.Instance.segments[(int)part].segmentParent.transform;
        if (Singleton<MapHandler>.Instance.currentSegment != (int)part || (goat == null && snake == null))
        {
            Info("the mobs at their spots are not pictured", $"none here ({part}, at {Map.CurrentPlace})");
            yield break;
        }
        Vector3 own = goat != null ? goat.Home : snake.Home;
        List<Vector3> spots = (ofGoats ? GoatSpots(segment).Where(Goats.OnTheMountain) : SnakeSpots(segment).Where(Snakes.OnTheMountain))
            .OrderBy(s => Physics.Raycast(s + Vector3.up * 0.5f, Vector3.up, 300f, HelperFunctions.terrainMapMask, QueryTriggerInteraction.Ignore) ? 0 : 1).Take(8).ToList();
        Protect(true);
        Action calm = CalmForMeasuring();
        try
        {
            if (goat != null)
            {
                goat.Unaware = goat.Puppet = true;
            }
            else
            {
                snake.Unaware = snake.Puppet = true;
            }
            for (int p = 0; p < spots.Count; p++)
            {
                Vector3 at = spots[p];
                (int sky, int behind, string words) = Looks(at + Vector3.up * 0.3f);
                Vector3 look = at + Vector3.up * (ofGoats ? 0.6f : 0.2f);
                // The ways the spot is open to (nothing between, seen from either side).
                List<(Vector3 way, float free)> ways = new List<(Vector3, float)>();
                bool backfaces = Physics.queriesHitBackfaces;
                Physics.queriesHitBackfaces = true;
                foreach (float up in new[] { 10f, 30f, 50f })
                {
                    for (int turn = 0; turn < 24; turn++)
                    {
                        Vector3 way = Quaternion.Euler(-up, turn * 15f, 0f) * Vector3.forward;
                        ways.Add((way, Physics.SphereCast(look, 0.15f, way, out RaycastHit hit, 60f, HelperFunctions.terrainMapMask, QueryTriggerInteraction.Ignore) ? hit.distance : 60f));
                    }
                }
                Physics.queriesHitBackfaces = backfaces;
                (Vector3 freest, float free) = ways.OrderByDescending(w => w.free).First();
                Vector3 side = Vector3.Cross(Vector3.up, freest);
                if (goat != null)
                {
                    goat.PlaceAt(at, at + side);
                }
                else
                {
                    snake.PlaceAt(at + Vector3.up * snake.radius, at + side);
                }
                yield return new WaitForSeconds(0.7f);
                Info($"{(ofGoats ? "goat" : "snake")} picture {p + 1}, {at:F1}", $"{sky} looks up see the sky, {behind} the map from behind; {ways.Count(w => w.free >= 59f)} of {ways.Count} ways free for 60 m; {words}");
                GameObject eye = ViewCamera(look + freest * Mathf.Min(ofGoats ? 10f : 5f, free - 0.5f), look);
                yield return null;
                RenderView(eye, $"{(ofGoats ? "goat" : "snake")}-place-{p + 1}");
                UnityEngine.Object.Destroy(eye);
                yield return new WaitForSeconds(0.2f);
            }
        }
        finally
        {
            if (goat != null)
            {
                goat.PlaceAt(own, own + Vector3.right);
                goat.Unaware = goat.Puppet = false;
            }
            else if (snake != null)
            {
                snake.PlaceAt(own, own + Vector3.right);
                snake.Unaware = snake.Puppet = false;
            }
            calm();
            Protect(false);
        }
    }
}
