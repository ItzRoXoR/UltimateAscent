using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using UltimateAscent.Core;
using UltimateAscent.Features;
using UnityEngine;
using UnityEngine.Rendering.Universal;
using Zorro.Core;

namespace UltimateAscent.SmokeTest;

/// <summary>That the leaner picture is the game's own, dot by dot, wherever one looks: at chests, items, creatures, climbers' things, and a spider's shadow.</summary>
internal sealed partial class Runner
{
    /// <summary>A place to look at something from: in the open, nothing solid between.</summary>
    private static bool PlaceToLookFrom(Vector3 target, System.Random dice, out Vector3 eye)
    {
        int solid = HelperFunctions.GetMask(HelperFunctions.LayerType.TerrainMap);
        float first = (float)dice.NextDouble() * 360f;
        foreach (float away in new[] { 3f, 6f, 11f })
        {
            for (int side = 0; side < 8; side++)
            {
                eye = target + Quaternion.Euler(0f, first + side * 45f, 0f) * Vector3.forward * away + Vector3.up * (0.8f + away * 0.25f);
                if (!Physics.CheckSphere(eye, 0.4f, solid, QueryTriggerInteraction.Ignore) && !Physics.Linecast(eye, target + Vector3.up * 0.5f, solid, QueryTriggerInteraction.Ignore))
                {
                    return true;
                }
            }
        }
        eye = default;
        return false;
    }

    /// <summary>Things of all kinds within 300 m, some of each, and from where to look at them.</summary>
    private List<(string what, Vector3 at, Vector3 to)> ThingsToLookAt(Vector3 middle)
    {
        System.Random dice = new System.Random(1702);
        List<(string, Vector3, Vector3)> found = new List<(string, Vector3, Vector3)>();
        void Some<T>(string kind, int most) where T : Component
        {
            int had = 0;
            foreach (IGrouping<string, T> same in FindObjectsByType<T>(FindObjectsSortMode.InstanceID).Where(t => t.gameObject.activeInHierarchy && Vector3.Distance(t.transform.position, middle) < 300f).OrderBy(_ => dice.Next()).GroupBy(t => t.name))
            {
                foreach (T one in same.Take(4))
                {
                    if (PlaceToLookFrom(one.transform.position, dice, out Vector3 eye))
                    {
                        found.Add(($"{kind} '{one.name}'", eye, one.transform.position + Vector3.up * 0.4f));
                        had++;
                        break;
                    }
                }
                if (had >= most)
                {
                    return;
                }
            }
        }

        Some<Luggage>("chest", 3);
        Some<Item>("item", 6);
        Some<Mob>("creature", 4);
        Some<Looker>("Looker", 1);
        Some<ShittyPiton>("piton", 1);
        Some<Campfire>("campfire", 1);
        Some<ParticleSystem>("cloud", 4);
        Some<StatusTrigger>("plant", 3);
        Some<RopeAnchor>("rope", 1);
        Some<JungleVine>("vine", 1);
        Some<TriggerEvent>("trigger", 2);
        Some<Animator>("animated", 4);
        return found;
    }

    /// <summary>
    /// From each of these places, the world standing still and every picture made by itself: as in the game, with all that is left out, and as
    /// in the game again. Whatever differs is told, with its pictures.
    /// </summary>
    private IEnumerator SameFrom(string where, List<(string what, Vector3 at, Vector3 to)> places, Action<bool> asTheGame = null, string picture = "the leaner picture", int settle = 5, bool rounding = false, int most = 0,
        List<(string name, Action<bool> asBefore)> each = null)
    {
        asTheGame ??= off => LeanAs(off);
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
        List<string> same = new List<string>(), other = new List<string>();
        try
        {
            foreach ((string what, Vector3 at, Vector3 to) in places)
            {
                costEye.At = at;
                costEye.To = to;
                Time.timeScale = pace;
                yield return new WaitForSecondsRealtime(2f);
                asTheGame(true);
                yield return new WaitForSecondsRealtime(0.3f);
                Time.timeScale = 0f;
                yield return FramesPass(settle + 3);
                Color32[] before = null, with = null, after = null;
                yield return Shoot(s => before = s);
                asTheGame(false);
                yield return FramesPass(settle);
                yield return Shoot(s => with = s);
                asTheGame(true);
                yield return FramesPass(settle);
                yield return Shoot(s => after = s);
                var own = Differ(before, after);
                var off = Differ(before, with);
                var offAfter = Differ(after, with);
                (int dots, int plain, int most, double mean) least = off.mean <= offAfter.mean ? off : offAfter;
                if (least.dots <= Mathf.Max(20, own.dots * 2) && least.most <= Mathf.Max(1, own.most) || rounding && SameButForRounding(least) || least.most <= most && least.mean < 0.25)
                {
                    same.Add(what + (rounding ? $" ({least.dots}/{least.plain}/{least.most})" : own.dots > 0 ? $" ({least.dots} dots, its own {own.dots})" : ""));
                }
                else
                {
                    string file = $"{picture.Split(' ').Last()}-{where.Replace(' ', '-')}-{other.Count}";
                    other.Add($"{what} at {at}: {Told(least)}; the game's own {Told(own)} ({file})");
                    SavePicture(file + "-is", after);
                    SavePicture(file + "-left-out", with);
                    SavePicture(file + "-apart", Apart(after, with));
                    if (each != null)
                    {
                        // (One of them after another as it was, all the others as they are.)
                        asTheGame(false);
                        yield return FramesPass(settle);
                        Color32[] all = null, one = null;
                        yield return Shoot(s => all = s);
                        List<string> by = new List<string>();
                        foreach ((string name, Action<bool> asBefore) in each)
                        {
                            asBefore(true);
                            yield return FramesPass(settle);
                            yield return Shoot(s => one = s);
                            asBefore(false);
                            var apart = Differ(all, one);
                            if (apart.plain > 0)
                            {
                                by.Add($"{name} ({apart.dots}/{apart.plain}/{apart.most})");
                            }
                        }
                        yield return FramesPass(settle);
                        yield return Shoot(s => one = s);
                        Info($"{where}: {what}: what makes {picture} another", $"{(by.Count > 0 ? string.Join(", ", by) : "none of them by itself")}; twice the same way: {Told(Differ(all, one))}");
                    }
                }
            }
        }
        finally
        {
            asTheGame(false);
            asset.renderScale = scale;
            asset.upscalingFilter = filter;
            extra.dithering = dither;
            extra.antialiasing = smoothing;
            Time.timeScale = pace;
        }
        Check($"{where}: {picture} is the same from everywhere", other.Count == 0 && same.Count > 0, $"{(rounding ? "(dots that differ/by more than 2 of 255/at most by) " : "")}the same from {same.Count} of {places.Count} places: {string.Join(", ", same)}; another: {(other.Count == 0 ? "none" : string.Join("; ", other))}");
        yield return new WaitForSecondsRealtime(1f);
    }

    /// <summary>Every one of the savings by itself, to be told which of them changes a picture (all of them: <see cref="Savings"/>).</summary>
    private static List<(string name, Action<bool> asBefore)> EachSaving() => new List<(string, Action<bool>)>
    {
        ("zombies' bodies", was => ZombieBodies.Off = ZombieBodies.MasterOff = was),
        ("far-off animations", was => FarAnimations.Off = was),
        ("Lookers", was => A17_Looker.EveryFrame = was),
        ("snakes and goats", was => Snake.EveryFrame = Goat.EveryFrame = was),
        ("effects", was => SmallSavings.EffectsOff = was),
        ("contacts", was => SmallSavings.ContactsOff = was),
        ("plants", was => SmallSavings.PlantsOff = was),
        ("spiders' threads", was => SmallSavings.ThreadsOff = was),
        ("things looked at by turns", was => SmallSavings.TurnsOff = was),
        ("the scout's own face", was => SmallSavings.FaceOff = was),
        ("the mouse", was => SmallSavings.MouseOff = was),
        ("what lies about", was => AtRest.Off = was),
        ("the leaner picture", was => LeanPicture.Off = was),
        ("drawing in groups", was => ManyAtOnce.Off = was),
        ("the groups' list", was => ManyAtOnce.ListOff = was),
        ("the groups' search", was => ManyAtOnce.SearchOff = was),
        ("movers out of the mountain's tree", was => OwnTrees.Off = was),
        ("the light told once", was => SameAsBefore.LightOff = was),
        ("the steps in one pass", was => FewLists.Off = was),
        ("walls looked at", was => GameFixes.LookAtWalls = was),
        ("storms", was => StormSavings.Off = was),
        ("the dense fog out of the list", was => DenseFog.InTheList = was),
        ("the wind's debris", was => WindDebris.EveryFrame = was),
        ("the stamina bar", was => BarSavings.Off = was),
        ("the snowfall told less of", was => SnowPoints(was)),
        ("ribbons told less of", was => LeanPoints.Off = was),
        ("the geysers", was => FarGeysers.Off = was),
    };

    /// <summary>
    /// The picture with all of 1.7.1's savings against the one with none of them, dot by dot, from the place itself and about ten more around it; and a pair of pictures
    /// as they look in play, for somebody to look at.
    /// </summary>
    private IEnumerator WithAndWithout(string where, Vector3 at, Vector3 along)
    {
        costEye.enabled = true;
        Vector3 eye = at + Vector3.up * 0.6f;
        List<(string what, Vector3 at, Vector3 to)> places = ThingsToLookAt(at).Take(11).ToList();
        places.Insert(0, ("the way up", eye, eye + along.normalized * 10f));
        yield return SameFrom(where, places, game => Savings(!game), "the picture with all of the savings", 12, true, 0, EachSaving());
        costEye.At = eye;
        costEye.To = eye + along.normalized * 10f;
        float pace = Time.timeScale;
        string file = $"look-{where.Replace(' ', '-')}";
        try
        {
            Savings(false);
            yield return new WaitForSecondsRealtime(2.5f);
            Time.timeScale = 0f;
            yield return FramesPass(60);
            yield return Shoot(s => SavePicture(file + "-without", s));
            Savings(true);
            yield return FramesPass(60);
            yield return Shoot(s => SavePicture(file + "-with", s));
        }
        finally
        {
            Savings(true);
            Time.timeScale = pace;
        }
        yield return new WaitForSecondsRealtime(1f);
    }

    /// <summary>The threads of the spiders in wait that nobody sees are left as they are: and are as the game would lay them.</summary>
    private IEnumerator ThreadsNobodySees()
    {
        Vector3[] Points(Spider of)
        {
            Vector3[] points = new Vector3[of.line.positionCount];
            of.line.GetPositions(points);
            return points;
        }

        List<Spider> waiting = FindObjectsByType<Spider>(FindObjectsSortMode.None).Where(s => s.isActiveAndEnabled && s.line.enabled && s.spiderState == Spider.SpiderState.Idle).ToList();
        int before = SmallSavings.ThreadsLeft, unseen = waiting.Count(s => !s.line.isVisible);
        yield return null;
        yield return null;
        int left = SmallSavings.ThreadsLeft - before;
        List<(Spider spider, Vector3[] points)> threads = waiting.Select(s => (s, Points(s))).ToList();
        SmallSavings.ThreadsOff = true;
        yield return null;
        yield return null;
        float most = 0f;
        foreach ((Spider spider, Vector3[] points) in threads.Where(t => t.spider != null))
        {
            most = Mathf.Max(most, Points(spider).Zip(points, Vector3.Distance).Max());
        }
        SmallSavings.ThreadsOff = false;
        Check("the threads nobody sees are left, and lie as the game would lay them", unseen == 0 || (left > 0 && most < 0.25f), $"{waiting.Count} spiders in wait, the threads of {unseen} out of view; {left} left alone in two frames; at most {most * 100f:0.0} cm off");
    }

    /// <summary>
    /// "-Only spidershadow" (map 142): in the Roots, near spiders that hang in wait: the shadow each throws below it (the only decal of the
    /// game's) is there, and looks as in the game.
    /// </summary>
    private IEnumerator SpiderShadowCheck()
    {
        MapHandler map = Singleton<MapHandler>.Instance;
        if (map.currentSegment != 1)
        {
            MapHandler.JumpToSegment((Segment)1);
        }
        yield return new WaitForSeconds(9f);
        if (Map.CurrentPlace != Place.Roots)
        {
            Info("the check of the spiders' shadows is skipped", $"in {Map.CurrentPlace}");
            yield break;
        }
        costEye = gameObject.AddComponent<FixedEye>();
        costEye.enabled = false;
        int solid = HelperFunctions.GetMask(HelperFunctions.LayerType.TerrainMap), looked = 0;
        System.Random dice = new System.Random(77);
        try
        {
            foreach (Spider spider in FindObjectsByType<Spider>(FindObjectsInactive.Include, FindObjectsSortMode.InstanceID).OrderBy(_ => dice.Next()))
            {
                DecalProjector shadow = spider.shadow != null ? spider.shadow.GetComponentInChildren<DecalProjector>(true) : null;
                if (shadow == null || !Physics.SphereCast(spider.startPoint.position, spider.castRadius, Vector3.down, out RaycastHit below, spider.castDistance, solid, QueryTriggerInteraction.Ignore) || below.distance < spider.minRaycastDistance)
                {
                    continue;
                }
                // The eye 4 m beside it; the scout farther off, so that the spider stays where it is, but near enough for it to be there.
                Vector3 to = new Vector3(shadow.transform.position.x, below.point.y, shadow.transform.position.z), eye = default, hang = default;
                bool free = false;
                for (int side = 0; side < 12 && !free; side++)
                {
                    Vector3 way = Quaternion.Euler(0f, side * 30f, 0f) * Vector3.forward;
                    eye = to + way * 4f + Vector3.up * 3f;
                    hang = to + way * 13f + Vector3.up * 6f;
                    free = !Physics.CheckSphere(eye, 0.4f, solid) && !Physics.CheckSphere(hang, 1.5f, solid) && !Physics.Linecast(eye, to + Vector3.up * 0.3f, solid);
                }
                if (!free)
                {
                    continue;
                }
                yield return HangAt(hang, to - hang);
                costEye.At = eye;
                costEye.To = to;
                yield return new WaitForSeconds(2f);
                bool inView = LeanPicture.DecalsInView;
                string where = $"spider {looked + 1}";
                Info($"shadow: {where}", $"at {to}, {below.distance:0} m below it; spider there {spider.gameObject.activeInHierarchy}, {spider.spiderState}; its shadow put on the ground {spider.setShadow}, on {shadow.isActiveAndEnabled}, at {shadow.transform.position}; in view {inView}");
                if (!inView)
                {
                    continue;
                }
                looked++;
                yield return Frozen(where, new (string, Action)[] { ("the shadow taken away", () => shadow.enabled = false) }, () =>
                {
                    LeanAs(true);
                    shadow.enabled = true;
                }, "spider-none", false);
                yield return Frozen(where, new (string, Action)[] { ("all of it left out, the shadow in view", () => LeanAs(false)) }, () => LeanAs(true), "spider", true);
                if (looked >= 3)
                {
                    break;
                }
            }
            Check("a spider's shadow was looked at", looked > 0, $"{looked}");
            yield return ThreadsNobodySees();
        }
        finally
        {
            LeanAs(false);
            costEye.enabled = false;
            Destroy(costEye);
            LandFlight();
        }
    }
}
