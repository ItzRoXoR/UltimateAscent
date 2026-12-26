using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using UltimateAscent.Features;
using UnityEngine;
using UnityEngine.Rendering.Universal;

namespace UltimateAscent.SmokeTest;

/// <summary>
/// The rocks, trees and bushes drawn by their kinds, all of a kind at once: that the engine takes them, that nothing else about the picture
/// changes by it, standing or on the way, and what it brings.
/// </summary>
internal sealed partial class Runner
{
    private static List<(string name, Action begin, Action end)> ManyWays() => new List<(string, Action, Action)>
    {
        ("as it is", null, null),
        ("each rock and plant drawn by itself, as in the game", () => ManyAtOnce.Off = true, () => ManyAtOnce.Off = false),
        ("the list made anew for everything, as in the game", () => ManyAtOnce.ListOff = true, () => ManyAtOnce.ListOff = false),
        ("both as in the game", () => ManyAtOnce.Off = ManyAtOnce.ListOff = true, () => ManyAtOnce.Off = ManyAtOnce.ListOff = false),
    };

    /// <summary>
    /// Of the rocks, trees and bushes in view: how many the engine draws at once with others, and how many by themselves. (Not the signposts:
    /// their writing knows how to fade, and still does. Nor what came later than the map, like a fly trap that was put there.)
    /// </summary>
    private (int together, int alone, string who) RocksInView()
    {
        Dictionary<LODGroup, bool> known = new Dictionary<LODGroup, bool>();
        bool Counts(LODGroup of)
        {
            if (of == null)
            {
                return false;
            }
            if (!known.TryGetValue(of, out bool counts))
            {
                known[of] = counts = of.GetComponentInParent<Photon.Pun.PhotonView>() == null
                    && !of.GetLODs().SelectMany(l => l.renderers).Where(r => r != null).SelectMany(r => r.sharedMaterials).Any(m => m != null && m.shader.keywordSpace.FindKeyword("LOD_FADE_CROSSFADE").isValid);
            }
            return counts;
        }

        List<MeshRenderer> rocks = DrawnFromHere(out Vector3 _, out float _).OfType<MeshRenderer>().Where(r => ShapeOf(r) != null && Counts(r.GetComponentInParent<LODGroup>())).ToList();
        List<MeshRenderer> alone = rocks.Where(r => !DrawnTogether(r)).ToList();
        return (rocks.Count - alone.Count, alone.Count, string.Join(", ", alone.GroupBy(r => $"'{ShapeOf(r).name}' of {MoveWatch.Owner(r.transform)}{(r.HasPropertyBlock() ? " with settings of its own" : "")}").OrderByDescending(g => g.Count()).Take(6).Select(g => $"{g.Count()}x {g.Key}")));
    }

    private IEnumerator ManyDrawnAtOnce(string where, Vector3 spot, Vector3 along)
    {
        LODGroup[] all = FindObjectsByType<LODGroup>(FindObjectsInactive.Include, FindObjectsSortMode.None);
        Info($"many at once: {where}", $"{ManyAtOnce.Groups} groups of models don't fade any more, it took {ManyAtOnce.Took:0} ms to look for them; {all.Length} groups there are, {all.Count(g => g.enabled && g.gameObject.activeInHierarchy)} of them on; "
            + $"fading over time still {all.Count(g => g.animateCrossFading && g.fadeMode != LODFadeMode.None)}: {string.Join(", ", all.Where(g => g.animateCrossFading && g.fadeMode != LODFadeMode.None).GroupBy(g => g.name).OrderByDescending(g => g.Count()).Take(6).Select(g => $"{g.Count()}x '{g.Key}'"))}; "
            + $"the engine's list was left as it was {ManyAtOnce.ListKept} times");
        WhoIsDrawnTogether(where);
        (int together, int alone, string who) before = RocksInView();
        ManyAtOnce.Off = true;
        yield return FramesPass(10);
        (int together, int alone, string who) game = RocksInView();
        ManyAtOnce.Off = false;
        yield return FramesPass(10);
        (int together, int alone, string who) after = RocksInView();
        string Told((int together, int alone, string who) of) => $"{of.together} at once, {of.alone} by themselves ({of.who})";
        Check($"{where}: the rocks and plants in view are drawn by their kinds", before.together > 0 && before.alone <= before.together / 50, Told(before));
        Check($"{where}: ...the option off and on again on the way: as in the game, and at once again", game.alone > game.together && after.together > 0 && after.alone <= after.together / 50, $"off: {Told(game)}; on: {Told(after)}");

        yield return Frozen(where, new (string, Action)[]
        {
            ("the rocks drawn at once", () => ManyAtOnce.Off = false),
            ("the engine's list left as it was", () => ManyAtOnce.ListOff = false),
        }, () => ManyAtOnce.Off = ManyAtOnce.ListOff = true, "many", true, 30, true);
        ManyAtOnce.Off = ManyAtOnce.ListOff = false;
        yield return new WaitForSeconds(1f);
        yield return InTurns($"{where}, many at once", ManyWays(), 10, 0.8f, 0.6f);
        yield return new WaitForSeconds(1f);
        yield return SameFrom(where, ThingsToLookAt(spot), game => ManyAtOnce.Off = game, "the picture with the rocks drawn at once", 12, true);
        ManyAtOnce.Off = false;
        yield return HangAt(spot, along);
        yield return OnTheWay(where, spot, along);
    }

    /// <summary>
    /// Two metres on at a time, the world standing still: a picture as soon as the scout is there, and another once nothing changes any
    /// more. (As the world stands still, in the game too no old model stays on in the middle of the new one.)
    /// </summary>
    private IEnumerator OnTheWay(string where, Vector3 spot, Vector3 along)
    {
        const int places = 10;
        const float apart = 2f;
        UniversalRenderPipelineAsset asset = Pipeline;
        UniversalAdditionalCameraData extra = MainCamera.instance.cam.GetUniversalAdditionalCameraData();
        AntialiasingMode smoothing = extra.antialiasing;
        UpscalingFilterSelection filter = asset.upscalingFilter;
        float scale = asset.renderScale, pace = Time.timeScale;
        bool dither = extra.dithering;
        extra.antialiasing = AntialiasingMode.None;
        extra.dithering = false;
        asset.upscalingFilter = UpscalingFilterSelection.Linear;
        asset.renderScale = 1f;
        Vector3 from = spot + Vector3.up * 0.6f, way = along.normalized;
        List<Color32[]> game = new List<Color32[]>();
        List<string> soon = new List<string>(), late = new List<string>(), ours = new List<string>();
        int other = 0;
        try
        {
            Time.timeScale = 0f;
            foreach (bool asTheGame in new[] { true, false })
            {
                ManyAtOnce.Off = asTheGame;
                costEye.At = from - way * apart;
                costEye.To = costEye.At + way * 10f;
                yield return new WaitForSecondsRealtime(2f);
                for (int i = 0; i < places; i++)
                {
                    costEye.At = from + way * (apart * i);
                    costEye.To = costEye.At + way * 10f;
                    yield return FramesPass(2);
                    Color32[] now = null, then = null;
                    yield return Shoot(s => now = s);
                    yield return new WaitForSecondsRealtime(0.8f);
                    yield return Shoot(s => then = s);
                    var off = Differ(now, then);
                    if (asTheGame)
                    {
                        game.Add(then);
                        soon.Add($"{off.dots}/{off.plain}/{off.most}");
                    }
                    else
                    {
                        late.Add($"{off.dots}/{off.plain}/{off.most}");
                        var against = Differ(now, game[i]);
                        ours.Add($"{against.dots}/{against.plain}/{against.most}");
                        if (!SameButForRounding(against))
                        {
                            other++;
                            if (other == 1)
                            {
                                string file = $"way-{where.Replace(' ', '-')}-{i}";
                                SavePicture(file + "-game", game[i]);
                                SavePicture(file + "-at-once", now);
                                SavePicture(file + "-apart", Apart(game[i], now));
                            }
                        }
                    }
                }
            }
        }
        finally
        {
            ManyAtOnce.Off = false;
            asset.renderScale = scale;
            asset.upscalingFilter = filter;
            extra.dithering = dither;
            extra.antialiasing = smoothing;
            Time.timeScale = pace;
        }
        Check($"{where}: on the way each picture is at once as the game's is half a second later", other == 0,
            $"{places} places {apart} m apart; dots that differ/by more than 2 of 255/at most by: the game's as the scout gets there against its own later: {string.Join(" ", soon)}; ours as the scout gets there against the game's later: {string.Join(" ", ours)}; ours against its own later: {string.Join(" ", late)}");
        yield return new WaitForSecondsRealtime(1f);
    }
}
