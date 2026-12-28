using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using UltimateAscent.Compat;
using UltimateAscent.Core;
using UltimateAscent.Features;
using UnityEngine;
using Zorro.Core;
using Status = CharacterAfflictions.STATUSTYPE;

namespace UltimateAscent.SmokeTest;

/// <summary>
/// How the Kiln's ash looks (18). It is drawn with the game's rising fog, of which every map has two: the real one, a sheet before the
/// camera, and a leftover ball on the beach. Until 1.7.2 the ash took whichever came first (the user's picture of 2026-12-28).
/// </summary>
internal sealed partial class Runner
{
    /// <summary>Near ones to the sides, far ones in the middle, where the shaft is open.</summary>
    private static readonly float[] AshCardsAt = { 3f, 15f, 40f, 60f, 20f, 6f, 10f, 30f };

    private static readonly AccessTools.FieldRef<FogSphere> AshDrawnWith = AccessTools.StaticFieldRefAccess<FogSphere>(AccessTools.Field(typeof(KilnAsh), "sphere"));

    /// <summary>The scout on a ledge high in the Kiln, out of the way, and its lava rising; nothing if there is no such Kiln here.</summary>
    private IEnumerator InTheRisingKiln(Action<LavaRising> there)
    {
        if (Map.CurrentPlace != Place.Kiln)
        {
            MapHandler.JumpToSegment(Segment.TheKiln);
            yield return new WaitForSeconds(6f);
        }
        LavaRising rising = LavaRising.ALL_LAVA.FirstOrDefault(l => l != null && l.requiredSegment == Segment.TheKiln && l.risingFieldType == LavaRising.RisingFieldType.Lava);
        if (!Map.InVolcanoKiln || rising == null || !(KilnLedge(rising) is Vector3 ledge))
        {
            Fail("a ledge high in the Kiln to stand on", $"{Map.CurrentPlace}, lava {rising != null}");
            yield break;
        }
        yield return WarpOnto(ledge);
        for (float until = Time.time + 60f; Time.time < until && !rising.started;)
        {
            yield return null;
        }
        if (!rising.started)
        {
            Fail("the Kiln's lava starts to rise", "not within 60 s");
            yield break;
        }
        there(rising);
    }

    /// <summary>
    /// "-Only ashlook" (18, a map with the Kiln): from near the bottom of the Kiln, looking over its lava toward the beach, as in the user's
    /// picture: how far one sees while the ash comes, burns and clears (cards held up before the eye), that nothing else shows and no
    /// sound of the rising fog plays; then once more with the leftover ball, as it was until 1.7.2.
    /// </summary>
    private IEnumerator KilnAshLook()
    {
        if (!Rules.Enabled(Lvl.ExtremeWeather))
        {
            Info("the ash's look is skipped", $"ascent {Rules.Level}");
            yield break;
        }
        Protect(true);
        LavaRising rising = null;
        yield return InTheRisingKiln(r => rising = r);
        if (rising == null)
        {
            yield break;
        }
        Character local = Local;
        FogSphere fog = Singleton<OrbFogHandler>.Instance.sphere;
        FogSphere ball = WholeMap.All<FogSphere>().FirstOrDefault(s => s != null && s != fog);
        foreach (FogSphere one in new[] { fog, ball }.Where(s => s != null))
        {
            Material drawn = one.GetComponent<Renderer>().sharedMaterial;
            Info("the game's fog '" + one.name + "'", $"{drawn.name} ({drawn.shader.name}) at {one.transform.position:F0}, before the camera {one.GetComponent<CameraQuad>() != null}, on {one.gameObject.activeSelf}, enabled {one.ENABLE:0.00}, size {one.currentSize:0}, open {one.REVEAL_AMOUNT:0.00}, "
                + $"sounds {one.fogStart?.Length}/{one.fogReveal?.Length}, strength {(drawn.HasProperty("_Enabled") ? drawn.GetFloat("_Enabled").ToString("0.00") : "none")}");
        }
        if (ball == null)
        {
            Fail("the leftover ball on the beach", "none on this map");
            yield break;
        }

        // The eye 6 m over the lava, which rises on meanwhile, by the wall away from the beach, where most of the cards can be seen.
        int mask = HelperFunctions.terrainMapMask;
        Renderer plane = rising.lava.GetComponentsInChildren<Renderer>(true).FirstOrDefault();
        Vector3 pool = plane != null ? plane.bounds.center : rising.lava.position;
        float over = (plane != null ? plane.bounds.max.y - rising.lava.position.y : 0f) + 6f;
        float LavaAt(float seconds) => Mathf.Lerp(rising.startHeight, rising.topTransform.position.y, seconds / rising.travelTime);
        Vector3 ahead = Vector3.ProjectOnPlane(ball.transform.position - pool, Vector3.up).normalized, place = pool;
        int most = -1;
        for (int turn = -75; turn <= 75; turn += 15)
        {
            Vector3 back = Quaternion.Euler(0f, turn, 0f) * -ahead;
            float room = 70f;
            foreach (float seconds in new[] { 41f, 52f, 63f })
            {
                Vector3 middle = new Vector3(pool.x, LavaAt(seconds) + over, pool.z);
                room = Physics.CheckSphere(middle, 1f, mask) ? 0f : Physics.Raycast(middle, back, out RaycastHit wall, room, mask) ? wall.distance : room;
            }
            if (room < 8f)
            {
                continue;
            }
            Vector3 beside = pool + back * (room - 4f);
            int free = new[] { 41f, 52f, 63f }.Min(seconds =>
            {
                Vector3 at = new Vector3(beside.x, LavaAt(seconds) + over, beside.z);
                return Enumerable.Range(0, AshCardsAt.Length).Count(i =>
                    !Physics.Linecast(at, at + Quaternion.LookRotation(ahead) * (Quaternion.Euler(-((1 - i / 6) * 9f + 4f), (i % 6 - 2.5f) * 9f, 0f) * Vector3.forward) * AshCardsAt[i], mask));
            });
            if (free > most)
            {
                most = free;
                place = beside;
            }
        }
        GameObject eye = new GameObject("UltimateAscentFixedEye");
        FixedEye look = eye.AddComponent<FixedEye>();
        Vector3 Eye() => new Vector3(place.x, rising.lava.position.y + over, place.z);
        // As in the user's picture: the ball 52 degrees to the left of the middle of the view, 2 degrees over it, the view 101 degrees high.
        // (Right ahead it lies beyond the 1500 m the game draws.)
        Vector3 AsTheUser(Vector3 from)
        {
            Vector3 to = (ball.transform.position - from).normalized, seen = new Vector3(-1.275f, 0.036f, 1f).normalized;
            float level = Mathf.Sqrt(1f - to.y * to.y), beside = Mathf.Asin(Mathf.Clamp(-seen.x / level, -1f, 1f)), deep = level * Mathf.Cos(beside);
            float down = Mathf.Atan2(-to.y, deep) + Mathf.Asin(Mathf.Clamp(seen.y / Mathf.Sqrt(to.y * to.y + deep * deep), -1f, 1f));
            return Quaternion.Euler(down * Mathf.Rad2Deg, (Mathf.Atan2(to.x, to.z) + beside) * Mathf.Rad2Deg, 0f) * Vector3.forward;
        }
        Vector3 ledge = local.refs.head.transform.position + Vector3.up * 0.4f;
        int view = 0;
        bool following = true;
        IEnumerator Follow()
        {
            while (following)
            {
                look.At = view == 2 ? ledge : Eye();
                look.To = look.At + 10f * (view == 0 ? ahead : view == 1 ? AsTheUser(look.At) : Quaternion.AngleAxis(12f, Vector3.Cross(Vector3.up, pool - ledge)) * Vector3.ProjectOnPlane(pool - ledge, Vector3.up).normalized);
                look.High = view == 1 ? 101f : 0f;
                yield return null;
            }
        }
        IEnumerator Look(int at)
        {
            view = at;
            yield return null;
            yield return null;
            yield return null;
        }
        Info("the eye", $"{Eye():F0}, {over:0.0} m over the lava's body ({rising.lava.position.y:0.0}), {most} of {AshCardsAt.Length} cards free; the lava '{(plane != null ? plane.name : "-")}' {(plane != null ? plane.bounds.size : Vector3.zero):F0}; the ball {Vector3.Distance(Eye(), ball.transform.position):0} m away; "
            + $"the game draws {MainCamera.instance.cam.farClipPlane:0} m far, its view {MainCamera.instance.cam.fieldOfView:0} degrees high");
        float saw = 0f;
        IEnumerator At(float phase)
        {
            for (float until = Time.time + 40f; Time.time < until
                && (KilnAsh.Phase < phase && (phase < KilnAsh.Period || KilnAsh.Phase > 30f) || phase >= KilnAsh.Period && KilnAsh.Phase < phase - KilnAsh.Period);)
            {
                yield return null;
            }
        }
        void Smoke(bool shown)
        {
            foreach (ParticleSystem one in new[] { KilnAsh.smoke, KilnAsh.flakes }.Where(p => p != null))
            {
                one.GetComponent<ParticleSystemRenderer>().enabled = shown;
            }
        }
        // (The haze by itself: the smoke would drift before the cards.)
        IEnumerator Read(string when)
        {
            Smoke(false);
            yield return ReadCards(false, null, AshCardsAt);
            Smoke(true);
            saw = KilnAsh.Drawn;
            Info("one sees in the ash, " + when, $"{KilnAsh.Phase:0.0} s into the minute, ash at {saw * 100f:0} of 100: {CardsText()}");
        }
        float Seen(float at) => cardsSeen.TryGetValue(at, out float share) ? share : float.NaN;
        // What is left of the difference between the cards from 20 m on: the middle one of those that can be seen (the lava's own glow drifts over one or the other).
        float Far()
        {
            float[] left = new[] { 20f, 30f, 40f, 60f }.Select(Seen).Where(v => !float.IsNaN(v)).OrderBy(v => v).ToArray();
            return left.Length > 0 ? left[(left.Length - 1) / 2] : float.NaN;
        }
        ball.gameObject.SetActive(false);
        (float, float, Vector3) Own() => (fog.ENABLE, fog.REVEAL_AMOUNT, fog.fogPoint);
        StartCoroutine(Follow());
        try
        {
            // (Its clock put on, so that it comes now and the lava is still low.)
            rising.timeTraveled = 40f;
            yield return new WaitForSeconds(1.5f);
            cardsClear = null;
            yield return ReadCards(true, null, AshCardsAt);
            Info("one sees in clear air", $"{KilnAsh.Phase:0.0} s into the minute: {CardsText()}");
            Screenshot("ashlook-0-across-before");
            yield return new WaitForSeconds(0.3f);
            yield return Look(1);
            Screenshot("ashlook-1-before");
            yield return new WaitForSeconds(0.3f);
            yield return Look(0);
            (float, float, Vector3) before = Own();
            bool kept = true, ballOff = true, ownFog = true;
            SoundsPlayed.Heard.Clear();
            SoundsPlayed.Listening = true;
            bool watching = true;
            IEnumerator Watch()
            {
                while (watching)
                {
                    if (KilnAsh.Drawn > 0f)
                    {
                        kept &= Own().Equals(before);
                        ballOff &= !ball.gameObject.activeInHierarchy;
                        ownFog &= KilnAsh.DrawnWith == fog && fog.gameObject.activeInHierarchy;
                    }
                    yield return null;
                }
            }
            StartCoroutine(Watch());
            yield return At(46f);
            yield return Read("as it comes");
            float early = Far(), earlyDrawn = saw;
            yield return At(48.3f);
            yield return Read("a little later");
            float later = Far(), laterDrawn = saw;
            yield return Look(1);
            Screenshot("ashlook-2-coming");
            yield return new WaitForSeconds(0.3f);
            yield return Look(0);
            yield return At(52f);
            yield return Read("as it burns");
            float full = Far(), close = Seen(3f), closer = Seen(6f);
            string burns = CardsText();
            yield return At(54f);
            Screenshot("ashlook-3-across");
            yield return new WaitForSeconds(0.3f);
            yield return Look(1);
            (int count, RectInt box) now = default, was = default;
            yield return WhiteShape(s => now = s);
            Screenshot("ashlook-4-now");
            yield return new WaitForSeconds(0.3f);
            yield return Look(0);
            yield return At(60.8f);
            yield return Read("as it clears");
            float clearing = Far(), clearingDrawn = saw;
            yield return At(63f);
            yield return Read("after it");
            float after = Far();
            watching = SoundsPlayed.Listening = false;
            Check("the ash thickens around the eye bit by bit over its 5 s, hides what is far, leaves what is close and thins out again in 2 s (18)",
                full < 0.15f && close > 0.45f && closer > 0.35f && early > later + 0.1f && later > full + 0.3f && clearing > full + 0.3f && after > clearing + 0.1f && after > 0.85f,
                $"from 20 m on one sees {early * 100f:0} with the ash at {earlyDrawn * 100f:0} of 100, {later * 100f:0} at {laterDrawn * 100f:0}, {full * 100f:0} as it burns (all: {burns}), {clearing * 100f:0} at {clearingDrawn * 100f:0} as it clears, {after * 100f:0} after");
            Check("it is drawn with the game's rising fog, which stays as the game left it, and the leftover ball on the beach stays off (18)", ownFog && kept && ballOff && !fog.gameObject.activeSelf && Shader.GetGlobalFloat("FogEnabled") <= 0f,
                $"with the rising fog {ownFog}, its own values kept {kept}, the ball off {ballOff}; afterwards the rising fog on {fog.gameObject.activeSelf}, the shaders' fog {Shader.GetGlobalFloat("FogEnabled"):0.00}");
            HashSet<SFX_Instance> fogs = new HashSet<SFX_Instance>((fog.fogStart ?? Array.Empty<SFX_Instance>()).Concat(fog.fogReveal ?? Array.Empty<SFX_Instance>()));
            Check("none of the rising fog's own sounds play with the ash (18)", fogs.Count > 0 && !SoundsPlayed.Heard.Any(fogs.Contains),
                $"its sounds: {string.Join(", ", fogs.Select(s => s != null ? s.name : "-"))}; heard: {string.Join(", ", SoundsPlayed.Heard.GroupBy(s => s.name).Select(g => $"{g.Key} x{g.Count()}"))}");

            // As it was until 1.7.2 on a map where the ball came first. (Its size and strength stayed set all the while then.)
            rising.timeTraveled = 41f;
            yield return new WaitForSeconds(0.5f);
            (float enable, float size, float open, Vector3 point) had = (ball.ENABLE, ball.currentSize, ball.REVEAL_AMOUNT, ball.fogPoint);
            AshDrawnWith() = ball;
            ball.currentSize = KilnAsh.ClearAir;
            ball.ENABLE = 0.999f;
            ball.REVEAL_AMOUNT = 0f;
            yield return At(52f);
            yield return Read("as it was with the ball");
            yield return At(54f);
            yield return Look(1);
            yield return WhiteShape(s => was = s);
            Screenshot("ashlook-5-ball");
            yield return new WaitForSeconds(0.3f);
            yield return Look(0);
            Info("with the ball", $"from 20 m on one sees {Far() * 100f:0} of what one sees without; the ball on {ball.gameObject.activeInHierarchy}, {ball.transform.lossyScale.x:0} m wide, the rising fog on {fog.gameObject.activeInHierarchy}");
            Check("seen as in the user's picture, the white shape is there with the ball, and no longer without it (18)", was.count > 20000 && now.count < 200,
                $"white points with the ball {was.count}, x {was.box.xMin}-{was.box.xMax}, y {was.box.yMin}-{was.box.yMax} (the user's picture: 54,800, x 149-516, y 412-634), now {now.count}");
            yield return At(63f);
            (ball.ENABLE, ball.currentSize, ball.REVEAL_AMOUNT, ball.fogPoint) = had;
            ball.gameObject.SetActive(false);
            AshDrawnWith() = null;

            // From a ledge high in the Kiln, before and in the ash.
            rising.timeTraveled = 41f;
            yield return Look(2);
            yield return new WaitForSeconds(1.5f);
            Screenshot("ashlook-6-ledge-before");
            yield return At(55f);
            Screenshot("ashlook-7-ledge-ash");
            yield return new WaitForSeconds(0.5f);
        }
        finally
        {
            SoundsPlayed.Listening = following = false;
            Smoke(true);
            Destroy(eye);
            Protect(true);
        }
    }

    /// <summary>How many points at the left middle of the picture (none of the game's own signs there) are whitish grey, and from where to where, from the top left.</summary>
    private static IEnumerator WhiteShape(Action<(int count, RectInt box)> done)
    {
        yield return new WaitForEndOfFrame();
        Texture2D shot = ScreenCapture.CaptureScreenshotAsTexture();
        Color32[] points = shot.GetPixels32();
        int wide = shot.width, high = shot.height, count = 0, left = int.MaxValue, right = -1, top = int.MaxValue, bottom = -1;
        Destroy(shot);
        for (int y = (int)(high * 0.25f); y < high * 0.7f; y++)
        {
            for (int x = (int)(wide * 0.02f); x < wide * 0.42f; x++)
            {
                Color32 c = points[(high - 1 - y) * wide + x];
                int least = Mathf.Min(c.r, Mathf.Min(c.g, c.b));
                if (least > 150 && Mathf.Max(c.r, Mathf.Max(c.g, c.b)) - least < 40)
                {
                    count++;
                    (left, right, top, bottom) = (Mathf.Min(left, x), Mathf.Max(right, x), Mathf.Min(top, y), Mathf.Max(bottom, y));
                }
            }
        }
        done((count, count > 0 ? new RectInt(left, top, right - left, bottom - top) : default));
    }

    /// <summary>
    /// "-Only ashstone" (18, a map with the Kiln): how near a petrifying stone the ash neither shows nor burns: a scout standing 3.3-3.7 m
    /// from one gets none of it, one 4.4-5 m away all of it. (Measured from the scout's body, lower foot to head, to the stone.)
    /// </summary>
    private IEnumerator KilnAshByStones()
    {
        if (!Rules.Enabled(Lvl.ExtremeWeather))
        {
            Info("the ash by the stones is skipped", $"ascent {Rules.Level}");
            yield break;
        }
        Protect(true);
        LavaRising rising = null;
        yield return InTheRisingKiln(r => rising = r);
        if (rising == null)
        {
            yield break;
        }
        Character local = Local;
        HashSet<Collider> stones = new HashSet<Collider>(KilnAsh.Stones);
        bool Within(Vector3 ground, float reach) =>
            Physics.OverlapCapsule(ground + Vector3.up * 0.15f, ground + Vector3.up * 1.7f, reach, ~0, QueryTriggerInteraction.Ignore).Any(stones.Contains);
        float top = rising.topTransform != null ? rising.topTransform.position.y : float.MaxValue;
        // Level ground so far from the nearest stone, above where the lava is held, below the top. (What else heats there does not count: only the ash's own heat is taken.)
        IEnumerator Spots(float from, float to, int wanted, List<Vector3> into)
        {
            System.Diagnostics.Stopwatch slice = System.Diagnostics.Stopwatch.StartNew();
            foreach (Collider stone in stones.Where(s => s != null && s.bounds.center.y > rising.lava.position.y + 45f && s.bounds.max.y < top - 10f).OrderBy(s => s.bounds.center.y))
            {
                Bounds box = stone.bounds;
                for (int turn = 0; turn < 360 && into.Count < wanted; turn += 15)
                {
                    // (Beyond the box round it, or inside: the stone does not fill it.)
                    Vector3 way = Quaternion.Euler(0f, turn, 0f) * Vector3.forward;
                    float edge = Mathf.Min(box.extents.x / Mathf.Max(0.01f, Mathf.Abs(way.x)), box.extents.z / Mathf.Max(0.01f, Mathf.Abs(way.z)));
                    for (float away = -2f; away <= to && into.Count < wanted; away += 0.25f)
                    {
                        foreach (float height in new[] { box.max.y + 4f, box.center.y + 2f, box.min.y })
                        {
                            if (slice.ElapsedMilliseconds > 12)
                            {
                                yield return null;
                                slice.Restart();
                            }
                            Vector3 over = new Vector3(box.center.x, height, box.center.z) + way * Mathf.Max(0f, edge + away);
                            RaycastHit hit = HelperFunctions.LineCheck(over, over + Vector3.down * 8f, HelperFunctions.LayerType.TerrainMap);
                            if (hit.transform != null && !stones.Contains(hit.collider) && hit.normal.y > 0.85f && KilnAsh.InKiln(hit.point) && Within(hit.point, to) && !Within(hit.point, from)
                                && !Physics.CheckCapsule(hit.point + Vector3.up * 0.7f, hit.point + Vector3.up * 1.8f, 0.4f, HelperFunctions.terrainMapMask, QueryTriggerInteraction.Ignore)
                                && into.All(had => Vector3.Distance(had, hit.point) > 6f))
                            {
                                into.Add(hit.point);
                                break;
                            }
                        }
                    }
                }
                if (into.Count >= wanted)
                {
                    yield break;
                }
            }
        }
        // How far the scout is from the nearest stone, by the mod's own way of measuring.
        float Away()
        {
            float near = 0f, far = 12f;
            for (int i = 0; i < 12; i++)
            {
                float middle = (near + far) / 2f;
                if (KilnAsh.NearStone(local, middle))
                {
                    far = middle;
                }
                else
                {
                    near = middle;
                }
            }
            return far;
        }
        List<Vector3> safe = new List<Vector3>(), burnt = new List<Vector3>();
        yield return Spots(3.3f, 3.7f, 2, safe);
        yield return Spots(4.4f, 5f, 2, burnt);
        if (safe.Count == 0 || burnt.Count == 0)
        {
            Fail("spots by the petrifying stones", $"{safe.Count} at 3.3-3.7 m, {burnt.Count} at 4.4-5 m; {stones.Count} stones");
            yield break;
        }
        bool holding = true;
        IEnumerator Hold()
        {
            // (The ash burns on: its clock stands.)
            while (holding)
            {
                rising.timeTraveled = Mathf.Min(rising.timeTraveled, 54f);
                yield return null;
            }
        }
        List<string> told = new List<string>();
        bool right = true;
        rising.timeTraveled = 48f;
        StartCoroutine(Hold());
        try
        {
            foreach ((Vector3 spot, bool shelters) in safe.Select(s => (s, true)).Concat(burnt.Select(s => (s, false))))
            {
                yield return WarpOnto(spot + Vector3.up * 1.2f);
                Shield(true);
                yield return new WaitForSeconds(1f);
                HeatSources.Clear();
                HeatSources.On = true;
                float nearest = float.MaxValue, farthest = 0f, drawn = 0f, least = 1f, from = Time.time;
                bool always = true;
                while (Time.time - from < 3f)
                {
                    float away = Away();
                    nearest = Mathf.Min(nearest, away);
                    farthest = Mathf.Max(farthest, away);
                    drawn = Mathf.Max(drawn, KilnAsh.Drawn);
                    least = Mathf.Min(least, KilnAsh.Drawn);
                    always &= KilnAsh.Sheltered == shelters && KilnAsh.Burning;
                    yield return null;
                }
                HeatSources.On = false;
                float heat = HeatSources.Totals.TryGetValue("KilnAsh.Tick", out float got) ? got * 100f : 0f, seconds = Time.time - from;
                Protect(true);
                // (Heat lands in the game's steps of 2.5: one more or less in so short a time.)
                bool asMeant = always && (shelters ? drawn <= 0f && heat == 0f && nearest > 3f && farthest <= 4f : least >= 1f && Mathf.Abs(heat - 3f * seconds) < 2.7f && nearest > 4f);
                right &= asMeant;
                told.Add($"{nearest:0.00}-{farthest:0.00} m from a stone: {(shelters ? $"ash drawn at most {drawn * 100f:0} of 100" : $"ash drawn at least {least * 100f:0} of 100")}, {heat:0.0} heat in {seconds:0.0} s{(asMeant ? "" : " (!)")}");
                Screenshot($"ashstone-{(shelters ? "safe" : "burnt")}-{told.Count}");
                yield return new WaitForSeconds(0.3f);
            }
        }
        finally
        {
            holding = false;
            HeatSources.On = false;
            Protect(true);
        }
        Check("within 4 m of a petrifying stone the ash neither shows nor burns, farther off it does both (18)", right && KilnAsh.StoneShelter == 4f, string.Join("; ", told));
    }

    /// <summary>
    /// "-Only tfaicefog" (18, with -Apocalypse, a map with the Kiln): True Final Ascent's Ice Fog comes while the ash burns, and goes again.
    /// Both are drawn with the game's one rising fog: while TFA's is on the ash leaves it alone, then it is the ash's again, then off.
    /// </summary>
    private IEnumerator TfaIceFogAndAsh()
    {
        TfaByHand tfa = new TfaByHand();
        if (!tfa.Works || !Rules.Enabled(Lvl.ExtremeWeather))
        {
            Info("TFA's Ice Fog with the ash is skipped", $"{tfa.Why}; ascent {Rules.Level}");
            yield break;
        }
        Protect(true);
        LavaRising rising = null;
        yield return InTheRisingKiln(r => rising = r);
        if (rising == null)
        {
            yield break;
        }
        FogSphere fog = Singleton<OrbFogHandler>.Instance.sphere;
        MaterialPropertyBlock block = new MaterialPropertyBlock();
        int tint = Shader.PropertyToID("_FogtintColor"), strength = Shader.PropertyToID("_Enabled");
        (bool ash, string told) Now()
        {
            fog.rend.GetPropertyBlock(block);
            Color colour = block.HasColor(tint) ? block.GetColor(tint) : Color.clear;
            float strong = block.HasFloat(strength) ? block.GetFloat(strength) : -1f;
            Vector4 off = (Vector4)(colour - KilnAsh.AshColour);
            return (fog.gameObject.activeInHierarchy && ((Vector3)off).magnitude < 0.02f && strong > 0.99f, $"on {fog.gameObject.activeInHierarchy}, colour {colour}, strength {strong:0.00}, radius {Shader.GetGlobalFloat("_FogSphereSize"):0}");
        }
        bool holding = true;
        IEnumerator Hold()
        {
            // (The ash burns on: its clock stands.)
            while (holding)
            {
                rising.timeTraveled = Mathf.Min(rising.timeTraveled, 54f);
                yield return null;
            }
        }
        tfa.Manual(true);
        try
        {
            yield return tfa.Off();
            rising.timeTraveled = 43f;
            StartCoroutine(Hold());
            for (float until = Time.time + 15f; Time.time < until && KilnAsh.Phase < 52f;)
            {
                yield return null;
            }
            (bool ash, string told) first = Now();
            Screenshot("icefog-1-ash");
            yield return tfa.On("icefog", 120f, false);
            for (float until = Time.time + 12f; Time.time < until && !Tfa.IceFogDrawing;)
            {
                yield return null;
            }
            yield return null;
            yield return null;
            bool came = Tfa.IceFogDrawing;
            int off = 0, ours = 0, frames = 0;
            for (float until = Time.time + 10f; Time.time < until;)
            {
                frames++;
                off += fog.gameObject.activeInHierarchy ? 0 : 1;
                ours += Now().ash ? 1 : 0;
                yield return null;
            }
            string ice = Now().told;
            Screenshot("icefog-2-ice");
            Check("while True Final Ascent's Ice Fog draws with the rising fog the ash leaves it alone (18)", first.ash && came && Tfa.IceFogDrawing && off == 0 && ours == 0 && KilnAsh.Drawn >= 1f,
                $"before it: {first.told}; the Ice Fog drawing {came}, 10 s later {Tfa.IceFogDrawing}: {ice}; of {frames} frames the fog off in {off}, the ash's in {ours}; the ash at {KilnAsh.Drawn * 100f:0} of 100");
            tfa.Stop();
            for (float until = Time.time + 20f; Time.time < until && Tfa.IceFogDrawing;)
            {
                yield return null;
            }
            bool gone = !Tfa.IceFogDrawing;
            yield return new WaitForSeconds(0.3f);
            (bool ash, string told) again = Now();
            Screenshot("icefog-3-ash-again");
            Check("once the Ice Fog is gone the ash is drawn again (18)", gone && again.ash, $"gone {gone}; {again.told}");
            holding = false;
            for (float until = Time.time + 20f; Time.time < until && (KilnAsh.Phase > 30f || KilnAsh.Phase < 2.5f);)
            {
                yield return null;
            }
            Check("and when the ash has cleared the rising fog is as the game has it here (18)", KilnAsh.Drawn <= 0f && fog.gameObject.activeSelf == !FogSphereRules.SwitchedOff,
                $"{KilnAsh.Phase:0.0} s into the minute, drawn {KilnAsh.Drawn:0.00}; {Now().told}; switched off by the game {FogSphereRules.SwitchedOff}");
        }
        finally
        {
            holding = false;
            tfa.Stop();
            tfa.Manual(false);
            Protect(true);
        }
        yield return tfa.Off();
    }
}
