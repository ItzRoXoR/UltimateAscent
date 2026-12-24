using System.Collections;
using System.Collections.Generic;
using System.Linq;
using ExitGames.Client.Photon;
using HarmonyLib;
using Photon.Pun;
using UltimateAscent.Core;
using UltimateAscent.Features;
using UnityEngine;
using Zorro.Core;
using Kind = UltimateAscent.Features.WindDebris.Kind;

namespace UltimateAscent.SmokeTest;

/// <summary>The wind's debris as a ghost sees it round the scout they watch.</summary>
internal sealed partial class Runner
{
    /// <summary>The debris messages this game sends, with when.</summary>
    [HarmonyPatch(typeof(Net), nameof(Net.SendTo))]
    internal static class DebrisMessages
    {
        internal static bool Listening;
        internal static readonly List<(float at, string kind, object[] args)> Sent = new List<(float, string, object[])>();

        private static void Prefix(string kind, object[] args)
        {
            if (Listening && kind.StartsWith("winddebris"))
            {
                Sent.Add((Time.time, kind, args));
            }
        }
    }

    /// <summary>
    /// With one game only, in two halves. First the scout's game watches itself through the mod's own messages for a whole
    /// gust: each piece it makes must have its copy, at the same spot every frame, and go when it goes (hits on the scout
    /// included); with nobody watching nothing is sent. Then the scout is dead and, as a ghost, watches another figure
    /// standing in the same wind: their game is told so, no debris shows while that figure's game sends none (as it was
    /// before), and the first half's messages, sent again as from that figure's game, show round it and hurt nobody.
    /// </summary>
    private IEnumerator DebrisWatchCheck()
    {
        if (!Rules.Enabled(Lvl.ExtremeWeather))
        {
            Info("the watched debris checks are skipped", $"testing ascent {target}; the debris comes from ascent 18");
            yield break;
        }
        Character local = Local;
        if (Map.CurrentPlace != Place.Roots)
        {
            MapHandler.JumpToSegment(Segment.Tropics);
            yield return Until("the Roots", 20f, () => !local.warping && Map.CurrentPlace == Place.Roots && RootsWind.instance != null);
            yield return new WaitForSeconds(3f);
        }
        WindChillZone zone = RootsWind.instance != null ? RootsWind.instance.windZone : null;
        Scoutmaster scoutmaster = FindAnyObjectByType<Scoutmaster>(FindObjectsInactive.Include);
        Character figure = scoutmaster != null ? scoutmaster.GetComponent<Character>() : null;
        if (Map.CurrentPlace != Place.Roots || zone == null || figure == null)
        {
            Fail("the Roots, their wind, and a second figure to watch", $"{Map.CurrentPlace}, wind {zone != null}, figure {figure != null}; run with -Biome R");
            yield break;
        }
        Vector3 wind = Vector3.Lerp(Vector3.right, Vector3.forward, 0.2f).normalized;
        Bounds storm = zone.windZoneBounds;
        Vector3 edge = storm.ClosestPoint(local.Center);
        Vector3 inside = edge + Vector3.ProjectOnPlane(storm.center - edge, Vector3.up).normalized * 25f;
        inside.y = local.Center.y;
        Vector3? open = DebrisSpot(zone, inside, wind, true, out float openness, out _);
        if (open == null)
        {
            Fail("open ground in the Roots for the wind's debris", $"none near {inside:F0} (the most open {openness:0.00})");
            yield break;
        }
        const float Gust = 9f;
        GameObject wall = WindWall(open.Value, wind, shelters: false);
        List<(float at, float[] flying, int[] gone)> recorded = new List<(float, float[], int[])>();
        bool figureRan = scoutmaster.enabled;
        Vector3 figureWas = figure.Center;
        float tolerance = 0.05f;
        try
        {
            zone.RPCA_ToggleWind(false, wind, 100000f);
            local.photonView.RPC("WarpPlayerRPC", RpcTarget.All, open.Value + Vector3.up * 1.2f, false);
            yield return new WaitForSeconds(2f);

            // Nobody watches: a short gust, nothing sent.
            DebrisMessages.Sent.Clear();
            DebrisMessages.Listening = true;
            int sentBefore = WindDebris.Sent.Sum();
            zone.RPCA_ToggleWind(true, wind, 3f);
            yield return new WaitForSeconds(2.9f);
            zone.RPCA_ToggleWind(false, wind, 100000f);
            Check("while nobody watches the scout, their game sends nothing of the debris (18)", WindDebris.Sent.Sum() > sentBefore && DebrisMessages.Sent.Count == 0,
                $"{WindDebris.Sent.Sum() - sentBefore} pieces flew, {DebrisMessages.Sent.Count} messages");
            yield return new WaitForSeconds(5f);
            yield return UntilUp(local);
            local.photonView.RPC("WarpPlayerRPC", RpcTarget.All, open.Value + Vector3.up * 1.2f, false);
            yield return new WaitForSeconds(1.5f);

            // The scout's game watches itself for a gust, starting 3 s in (as one who turns to them in the middle of it).
            DebrisMessages.Sent.Clear();
            int[] hitsBefore = WindDebris.Hits.ToArray();
            Dictionary<int, float> first = new Dictionary<int, float>();
            HashSet<int> copied = new HashSet<int>();
            HashSet<int> late = new HashSet<int>();
            float worst = 0f, saidAt = -1f, watchingFrom = -1f, thornsAt = Time.time;
            int most = 0, strays = 0, compared = 0, inAirAtStart = 0, shownAtOnce = 0;
            Vector3 scoutAt = local.Center;
            zone.RPCA_ToggleWind(true, wind, Gust);
            float gustFrom = Time.time;
            while (Time.time - gustFrom < Gust + 3f)
            {
                yield return null;
                float since = Time.time - gustFrom;
                if (since >= Gust && zone.windActive)
                {
                    zone.RPCA_ToggleWind(false, wind, 100000f);
                }
                if (since > 3f && Time.time - saidAt >= WindDebris.WatchEvery)
                {
                    saidAt = Time.time;
                    bool afresh = watchingFrom < 0f;
                    if (afresh)
                    {
                        watchingFrom = Time.time;
                        inAirAtStart = WindDebris.All.Count(p => !p.seen && !p.landed);
                    }
                    Net.SendTo(null, "winddebriswatch", local.photonView.ViewID, afresh);
                    if (afresh)
                    {
                        shownAtOnce = WindDebris.All.Count(p => p.seen);
                    }
                }
                if (Time.time - thornsAt > 1.5f)
                {
                    thornsAt = Time.time;
                    TidyThorns();
                }
                if (watchingFrom < 0f)
                {
                    continue;
                }
                Dictionary<int, (Vector3 at, bool landed)> own = WindDebris.All.Where(p => !p.seen).ToDictionary(p => p.id, p => (p.at, p.landed));
                Dictionary<int, (Vector3 at, bool landed)> seen = WindDebris.All.Where(p => p.seen).ToDictionary(p => p.id, p => (p.at, p.landed));
                most = Mathf.Max(most, seen.Count);
                foreach (KeyValuePair<int, (Vector3 at, bool landed)> piece in own.Where(p => !p.Value.landed))
                {
                    if (!first.ContainsKey(piece.Key))
                    {
                        first[piece.Key] = Time.time;
                    }
                    if (seen.TryGetValue(piece.Key, out (Vector3 at, bool landed) copy))
                    {
                        copied.Add(piece.Key);
                        compared++;
                        worst = Mathf.Max(worst, Vector3.Distance(copy.at, piece.Value.at));
                    }
                    else if (Time.time - first[piece.Key] > 0.25f)
                    {
                        late.Add(piece.Key);
                    }
                }
                strays += seen.Count(p => !own.ContainsKey(p.Key));
            }
            int[] hits = WindDebris.Hits.Select((n, i) => n - hitsBefore[i]).ToArray();
            DebrisMessages.Listening = false;
            recorded = DebrisMessages.Sent.Where(m => m.kind == "winddebrispieces").Select(m => (m.at - gustFrom, (float[])m.args[1], (int[])m.args[2])).ToList();
            int floats = recorded.Sum(m => m.flying.Length), endings = recorded.Sum(m => m.gone.Length);
            Check("who turns to a scout in the middle of a gust sees at once what is in the air round them (18)", inAirAtStart > 5 && shownAtOnce == inAirAtStart, $"in the air {inAirAtStart}, shown {shownAtOnce}");
            Check("every piece round the watched scout shows on the watcher's game, where it is, till it ends (18)",
                copied.Count > 100 && late.Count == 0 && strays == 0 && worst < tolerance && hits.Sum() > 5 && endings > 0,
                $"{copied.Count} pieces copied (at most {most} at a time), {late.Count} not within 0.25 s, {compared} places compared, at most {worst:0.000} m apart, {strays} copies left without their piece; "
                + $"hits on the scout meanwhile: needles {hits[0]}, sticks {hits[1]}, branches {hits[2]}, rocks {hits[3]}; endings told {endings}");
            byte[] wire = null;
            bool same = false;
            (float at, float[] flying, int[] gone) sample = recorded.OrderByDescending(m => m.flying.Length).First();
            object[] content = { "winddebrispieces", local.photonView.ViewID, sample.flying, new int[0] };
#pragma warning disable CS0612 // the only way in without a connection
            wire = Protocol.Serialize(content);
            same = Protocol.Deserialize(wire) is object[] back && back.Length == 4 && back[2] is float[] f && f.SequenceEqual(sample.flying) && back[3] is int[] none && none.Length == 0;
#pragma warning restore CS0612
            Check("Photon carries the debris messages as they are (18)", same, $"the biggest, {sample.flying.Length / WindDebris.Fields} pieces, {wire.Length} bytes; "
                + $"the {Gust - 3f:0} s watched: {recorded.Count} messages, about {floats * 4 / 1024f / (Gust - 3f):0.0} KB/s to one watcher");

            // Nobody says they watch any more: 5 s later nothing is sent.
            yield return new WaitForSeconds(WindDebris.WatchLasts);
            yield return UntilUp(local);
            scoutAt = local.Center;

            // The ghost: the scout dead, another figure in the open in their place.
            // (The wall is out of the picture: the ghost's view is from behind it.)
            wall.GetComponent<Renderer>().enabled = false;
            scoutmaster.SetCurrentTarget(null);
            scoutmaster.enabled = false;
            figure.photonView.RPC("WarpPlayerRPC", RpcTarget.All, open.Value + Vector3.up * 1.2f, false);
            yield return new WaitForSeconds(1.5f);
            local.SetDead();
            AccessTools.PropertySetter(typeof(MainCameraMovement), "specCharacter").Invoke(null, new object[] { figure });
            yield return Until("the ghost watching the figure", 5f, () => local.IsGhost && local.Ghost.m_target == figure && Character.observedCharacter == figure && MainCameraMovement.IsSpectating);
            DebrisMessages.Sent.Clear();
            DebrisMessages.Listening = true;
            zone.RPCA_ToggleWind(true, wind, 100000f);
            int farBefore = WindDebris.FarSent;
            int[] hitsGhost = WindDebris.Hits.ToArray();
            float aloneFrom = Time.time;
            int alone = 0;
            while (Time.time - aloneFrom < 5f)
            {
                yield return null;
                alone = Mathf.Max(alone, WindDebris.All.Count());
            }
            List<(float at, string kind, object[] args)> told = DebrisMessages.Sent.Where(m => m.kind == "winddebriswatch").ToList();
            DebrisMessages.Listening = false;
            Check("a ghost's game tells the scout it watches, at once and then every 2 s while the wind blows there (18)",
                told.Count == 3 && told.All(m => (int)m.args[0] == figure.photonView.ViewID) && told.Select(m => (bool)m.args[1]).SequenceEqual(new[] { true, false, false }) && told[0].at - aloneFrom < 0.5f,
                $"told {told.Count} times in 5 s, at {string.Join(", ", told.Select(m => $"{m.at - aloneFrom:0.0}"))} s; afresh {string.Join(", ", told.Select(m => m.args[1]))}");
            Check("without word from the watched scout's game a ghost sees no debris, as before; the far needles fly round the watched scout (18)", alone == 0 && WindDebris.FarSent > farBefore,
                $"pieces at most {alone}, far needles {WindDebris.FarSent - farBefore}");

            // The first half's messages again, as from the figure's game.
            int[] byKind = new int[4];
            HashSet<int> shown = new HashSet<int>();
            int mostShown = 0, next = 0, shots = 0;
            float nearest = float.PositiveInfinity, begin = recorded[0].at, from = Time.time;
            while (Time.time - from < Gust + 3f - begin)
            {
                float now = Time.time - from + begin;
                for (; next < recorded.Count && recorded[next].at <= now; next++)
                {
                    Net.SendTo(null, "winddebrispieces", figure.photonView.ViewID, recorded[next].flying, recorded[next].gone);
                }
                LookAtPoint(local, figure.Center - wind * 10f + Vector3.up * 1.5f);
                yield return null;
                List<(int id, bool seen, Kind kind, Vector3 at, bool landed)> pieces = WindDebris.All.ToList();
                mostShown = Mathf.Max(mostShown, pieces.Count);
                foreach ((int id, bool seen, Kind kind, Vector3 at, bool landed) in pieces)
                {
                    nearest = Mathf.Min(nearest, Vector3.Distance(at, figure.Center));
                    if (shown.Add(id))
                    {
                        byKind[(int)kind]++;
                    }
                }
                if (shots < 6 && now > 4.5f + shots * 0.7f)
                {
                    Screenshot($"ghost-debris-{++shots}");
                }
            }
            int[] ghostHits = WindDebris.Hits.Select((n, i) => n - hitsGhost[i]).ToArray();
            Check("a ghost sees the debris round the scout it watches, and it hits nobody on the ghost's game (18)",
                byKind[0] > 50 && byKind.Skip(1).Sum() > 3 && mostShown > 10 && nearest < 2.5f && ghostHits.Sum() == 0 && local.data.dead,
                $"needles {byKind[0]}, sticks {byKind[1]}, branches {byKind[2]}, rocks {byKind[3]}, at most {mostShown} at a time, the nearest {nearest:0.0} m from the watched figure; hits counted here {ghostHits.Sum()}");
            zone.RPCA_ToggleWind(false, wind, 100000f);
            yield return Until("the ghost's debris gone after the gust", 10f, () => !WindDebris.All.Any());
        }
        finally
        {
            DebrisMessages.Listening = false;
            zone.RPCA_ToggleWind(false, wind, 100000f);
            if (local.data.dead)
            {
                local.photonView.RPC("RPCA_ReviveAtPosition", RpcTarget.All, open.Value + Vector3.up * 1.2f, false, -1);
            }
            figure.photonView.RPC("WarpPlayerRPC", RpcTarget.All, figureWas, false);
            scoutmaster.enabled = figureRan;
            Destroy(wall);
            Physics.SyncTransforms();
            TidyThorns();
        }
        yield return Until("the scout back among the living, their own view", 8f, () => !local.data.dead && Character.observedCharacter == local);
    }
}
