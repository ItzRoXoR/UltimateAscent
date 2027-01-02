using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using ExitGames.Client.Photon;
using HarmonyLib;
using Peak;
using Photon.Pun;
using UltimateAscent.Core;
using UltimateAscent.Features;
using UnityEngine;
using Status = CharacterAfflictions.STATUSTYPE;

namespace UltimateAscent.SmokeTest;

/// <summary>The Gloom's small spirits, which come for the scouts in its sleepy fog from ascent 17 on.</summary>
internal sealed partial class Runner
{
    /// <summary>The game's ghostly sounds written out as files, to choose from ("-Only spiritsounds").</summary>
    private IEnumerator SpiritSounds()
    {
        yield return ToTheGloom();
        foreach (AudioClip clip in Resources.FindObjectsOfTypeAll<AudioClip>().Where(c => new[] { "ghost", "soul" }.Any(w => c.name.IndexOf(w, StringComparison.OrdinalIgnoreCase) >= 0)))
        {
            clip.LoadAudioData();
            yield return new WaitForSeconds(0.5f);
            float[] samples = new float[clip.samples * clip.channels];
            bool read = clip.GetData(samples, 0) && samples.Any(s => s != 0f);
            if (read)
            {
                WriteFloatWav(System.IO.Path.Combine(BepInEx.Paths.BepInExRootPath, "UltimateAscent.SmokeTest.clip-" + clip.name.Replace(' ', '_') + ".wav"), samples, clip.channels, clip.frequency);
            }
            Info("sound " + clip.name, $"{clip.length:0.00} s, {clip.frequency} Hz, {clip.channels} ch, {clip.loadType}; written {read}");
        }
    }

    /// <summary>A spirit's message as it comes in for a scout, with everything chosen.</summary>
    private static void SpiritFor(Character scout, int colour, int voice, float lead, float spin, float seconds, float from, float[] way = null)
    {
        Net.SendTo(null, "spirit", scout.photonView.ViewID, colour, voice, lead, spin, seconds, from, way ?? new float[0]);
    }

    /// <summary>The player at the computer may move the mouse while a test runs; it does not turn the scout meanwhile.</summary>
    private static void StillMouse(CharacterInput __instance)
    {
        if (Character.localCharacter != null && Character.localCharacter.input == __instance)
        {
            __instance.lookInput = Vector2.zero;
        }
    }

    /// <summary>Awake, on their feet, and the camera no longer swaying with a body that lay about.</summary>
    private static IEnumerator Steady(Character scout)
    {
        for (float until = Time.time + 20f; Time.time < until && (!scout.data.fullyConscious || scout.data.fallSeconds > 0f || !scout.data.isGrounded || Zorro.Core.Singleton<MainCameraMovement>.Instance.ragdollCam > 0.05f);)
        {
            yield return null;
        }
        Zorro.Core.Singleton<MainCameraMovement>.Instance.ragdollCam = 0f;
    }

    /// <summary>The angle to start from so that it is at this place around the scout after so many seconds (not spinning them).</summary>
    private static float SpiritFrom(Vector3 way, float lead, float seconds, float after) => Mathf.Atan2(way.z, way.x) * Mathf.Rad2Deg - lead / seconds * after;

    /// <summary>
    /// Takes a picture of the newest spirit at this age, then one without it, and notes how much they differ where its head
    /// was (the average over a square of 30 cm, in levels of 255).
    /// </summary>
    private IEnumerator SpiritShows(float age, string picture, List<float> into)
    {
        yield return null;
        while (GloomSpirits.Around.LastOrDefault() is GloomSpirits.Spirit young && young.Age < age)
        {
            yield return null;
        }
        yield return new WaitForEndOfFrame();
        GloomSpirits.Spirit spirit = GloomSpirits.Around.LastOrDefault();
        if (spirit == null)
        {
            yield break;
        }
        Camera camera = MainCamera.instance.cam;
        Vector3 on = camera.WorldToViewportPoint(spirit.Head), side = camera.WorldToViewportPoint(spirit.Head + camera.transform.right * 0.15f);
        Texture2D with = ScreenCapture.CaptureScreenshotAsTexture();
        System.IO.File.WriteAllBytes(System.IO.Path.Combine(BepInEx.Paths.BepInExRootPath, "UltimateAscent.SmokeTest." + picture + ".png"), with.EncodeToPNG());
        SpiritsGone();
        yield return new WaitForSeconds(0.3f);
        yield return new WaitForEndOfFrame();
        Texture2D without = ScreenCapture.CaptureScreenshotAsTexture();
        int x = Mathf.RoundToInt(on.x * with.width), y = Mathf.RoundToInt(on.y * with.height), half = Mathf.Max(3, Mathf.RoundToInt((side.x - on.x) * with.width)), count = 0;
        float sum = 0f;
        for (int dx = -half; dx <= half; dx += 2)
        {
            for (int dy = -half; dy <= half; dy += 2)
            {
                if (x + dx >= 0 && y + dy >= 0 && x + dx < with.width && y + dy < with.height)
                {
                    Color a = with.GetPixel(x + dx, y + dy), b = without.GetPixel(x + dx, y + dy);
                    sum += 255f * Mathf.Max(Mathf.Abs(a.r - b.r), Mathf.Abs(a.g - b.g), Mathf.Abs(a.b - b.b));
                    count++;
                }
            }
        }
        into.Add(count > 0 ? sum / count : 0f);
        Destroy(with);
        Destroy(without);
    }

    /// <summary>How low the spirits' own band reaches: their wails lie between it and about 1 kHz, the Gloom's hum below it.</summary>
    private const float VoiceBand = 150f;

    /// <summary>
    /// A recording's loudest 50 ms in the spirits' band (above <see cref="VoiceBand"/>) after its first 0.3 s, and what the
    /// fog itself is at within them: the middle of their 50 ms, so that one chance sound there does not pass for the fog.
    /// Both ears together (dBFS).
    /// </summary>
    private static (float before, float after, string text) HighLevels(string path)
    {
        byte[] wav = System.IO.File.ReadAllBytes(path);
        int channels = BitConverter.ToInt16(wav, 22), rate = BitConverter.ToInt32(wav, 24), frames = (wav.Length - 44) / 2 / channels, window = rate / 20;
        float[] power = new float[frames];
        for (int c = 0; c < channels; c++)
        {
            float[] ear = Enumerable.Range(0, frames).Select(i => BitConverter.ToInt16(wav, 44 + 2 * (i * channels + c)) / 32768f).ToArray();
            GloomSpirits.LowCut(ear, VoiceBand / rate);
            GloomSpirits.LowCut(ear, VoiceBand / rate);
            for (int i = 0; i < frames; i++)
            {
                power[i] += ear[i] * ear[i] / channels;
            }
        }
        List<float> fog = new List<float>();
        float after = 0f;
        // (The filter needs a moment to settle.)
        for (int at = rate / 20; at + window <= frames; at += window)
        {
            float level = 0f;
            for (int i = at; i < at + window; i++)
            {
                level += power[i] / window;
            }
            if (at + window <= rate * 3 / 10)
            {
                fog.Add(level);
            }
            else
            {
                after = Mathf.Max(after, level);
            }
        }
        fog.Sort();
        float before = fog.Count > 0 ? fog[fog.Count / 2] : 0f;
        float Db(float v) => v > 1e-12f ? 10f * Mathf.Log10(v) : -120f;
        return (Db(before), Db(after), $"above {VoiceBand:0} Hz the loudest 50 ms at {Db(after):0.0} dBFS, the fog before it {Db(before):0.0}");
    }

    private static void SpiritsGone()
    {
        foreach (GloomSpirits.Spirit spirit in GloomSpirits.Around.ToArray())
        {
            DestroyImmediate(spirit.gameObject);
        }
    }

    /// <summary>A Gloom block of a Builder chain: its first spirit comes below its own sleepy fog's surface, wherever TFA has put it, and not over it.</summary>
    private IEnumerator BlockSpirits(string name)
    {
        if (!Rules.Enabled(Lvl.Hazards))
        {
            yield break;
        }
        Character local = Local;
        float surface = Shader.GetGlobalFloat("HeightFogHeight");
        GloomSpirits.Wait = 17f;
        yield return new WaitForSeconds(0.5f);
        bool above = local.Center.y > surface, runsAbove = GloomSpirits.Wait < 16.9f;
        Vector3 floor = Vector3.zero, back = local.Center;
        IEnumerable<Vector3> spots = FindObjectsByType<StatusFieldGloom>(FindObjectsSortMode.None).Where(f => f.isActiveAndEnabled).Select(f => f.transform.position)
            .Concat(FindObjectsByType<Item>(FindObjectsSortMode.None).Where(i => i.gameObject.name.StartsWith("Glizzy_CattailVariant")).Select(i => i.transform.position));
        if (!spots.Any(near => GhostLane(near, 4f, out floor, out _, out _, at => at.y + 3f < surface)))
        {
            Fail($"{name}: open ground in its sleepy fog");
            yield break;
        }
        yield return WarpOnto(floor + Vector3.up * 1.1f);
        for (float until = Time.time + 1.5f; Time.time < until;)
        {
            GhostBallSpawner.Instance.tick = 0f;
            if (GhostBallSpawner.Instance.currentGhostBall != null)
            {
                PhotonNetwork.Destroy(GhostBallSpawner.Instance.currentGhostBall.gameObject);
            }
            yield return null;
        }
        GloomSpirits.Sure = true;
        GloomSpirits.Wait = 0.2f;
        for (float until = Time.time + 1f; Time.time < until && GloomSpirits.Around.Count == 0;)
        {
            yield return null;
        }
        GloomSpirits.Sure = false;
        (int low, int covered, string bare) = LowGround(surface);
        Info($"{name}: the ground lower than its fog's surface", $"in the game's own fog on {covered} of {low} places; {bare}");
        Check($"{name}: its first spirit comes in its own sleepy fog, not over it (17)", above && !runsAbove && GloomSpirits.Around.Count == 1 && GloomSpirits.Around[0].Scout == local,
            $"the surface at {surface:0.0}; the scout first at {back.y:0.0} (time runs {runsAbove}), then at {local.Center.y:0.0}: {GloomSpirits.Around.Count} came");
        // And flings them about here too, wherever TFA has turned the block.
        FlightLog log = new FlightLog();
        SpiritFlight flight = GloomSpirits.Around.LastOrDefault()?.Flight;
        yield return Follow(log, picture: "spirits-" + name.Replace(", ", "-").Replace(" ", ""));
        Check($"{name}: they fling the scout about and set them down somewhere else, unhurt (17)", log.Took && flight != null && log.Highest > 0.7f && log.Farthest < SpiritFlight.Within + 0.5f && Flat(log.Ends - flight.End).magnitude < 1f && log.Grounded >= 0f && log.Injured <= 0f, log.Text);
        GloomSpirits.BlindUntil = 0f;
        yield return new WaitForSeconds(1f);
        yield return WarpOnto(back);
    }

    /// <summary>"-Only spiritswitch": the climb is a custom Mini Run that starts in the fourth part (a Gloom), with the small spirits switched off.</summary>
    private const string SpiritSwitch = "spiritswitch";

    /// <summary>
    /// The small spirits' switch in a custom run: off, none comes for a scout who waits in the sleepy fog, though every
    /// check would bring one, and their countdown stands still; on, they come. The big ghost has its own switch, and is
    /// there either way.
    /// </summary>
    private IEnumerator SpiritSwitchCheck()
    {
        Character local = Local;
        Action calm = CalmForMeasuring();
        Protect(true);
        try
        {
            yield return UntilUp(local);
            if (!Map.InGloom || !RunSettings.IsCustomRun)
            {
                Fail("the custom Mini Run starts in a Gloom", $"custom {RunSettings.IsCustomRun}, {Map.CurrentPlace}");
                yield break;
            }
            float surface = Shader.GetGlobalFloat("HeightFogHeight");
            Vector3 floor = Vector3.zero;
            IEnumerable<Vector3> spots = FindObjectsByType<StatusFieldGloom>(FindObjectsSortMode.None).Where(f => f.isActiveAndEnabled).Select(f => f.transform.position)
                .Concat(FindObjectsByType<Item>(FindObjectsSortMode.None).Where(i => i.gameObject.name.StartsWith("Glizzy_CattailVariant")).Select(i => i.transform.position));
            if (!spots.Any(near => GhostLane(near, 6f, out floor, out _, out _, at => at.y + 3f < surface)))
            {
                Fail("open ground in the sleepy fog");
                yield break;
            }
            yield return WarpOnto(floor + Vector3.up * 1.1f);
            yield return new WaitForSeconds(0.5f);
            bool inFog = local.Center.y < surface;
            IEnumerator Waits(float seconds, Func<bool> done)
            {
                for (float until = Time.time + seconds; Time.time < until && !done();)
                {
                    GhostBallSpawner.Instance.tick = 0f;
                    if (GhostBallSpawner.Instance.currentGhostBall != null)
                    {
                        PhotonNetwork.Destroy(GhostBallSpawner.Instance.currentGhostBall.gameObject);
                    }
                    yield return null;
                }
            }
            int asSet = RunSettings.GetValue(UltimateAscent.Features.CustomRunThreats.Spirits);
            GloomSpirits.Sure = true;
            GloomSpirits.Wait = 0.5f;
            int came = 0;
            yield return Waits(25f, () => (came = Mathf.Max(came, GloomSpirits.Around.Count)) > 0);
            bool stood = GloomSpirits.Wait == 0.5f;
            RunSettings.SetValue(UltimateAscent.Features.CustomRunThreats.Spirits, 1);
            float from = Time.time;
            yield return Waits(5f, () => GloomSpirits.Around.Count > 0);
            float after = Time.time - from;
            int then = GloomSpirits.Around.Count;
            Check("a custom run with the small spirits switched off: none comes in the sleepy fog; switched on they come (17)", asSet == 0 && inFog && came == 0 && stood && then == 1 && after < 1.5f,
                $"the switch as the run was started {asSet}; ascent {CustomRunAscent.Chosen}, {Map.CurrentPlace}, in the fog {inFog}; off: {came} came in 25 s, the countdown stood still {stood}; on: {then} came after {after:0.0} s");
        }
        finally
        {
            RunSettings.SetValue(UltimateAscent.Features.CustomRunThreats.Spirits, 0);
            GloomSpirits.Sure = false;
            GloomSpirits.BlindUntil = 0f;
            SpiritsGone();
            calm();
        }
    }

    private IEnumerator SpiritCheck()
    {
        Character local = Local;
        float[] usual = (float[])CardsAt.Clone();
        int climbed = Ascents._currentAscent;
        List<GameObject> made = new List<GameObject>();
        StandIn other = null;
        Action calm = CalmForMeasuring();
        Protect(true);
        bool running = true, ghosts = false, held = false;
        Harmony mouse = new Harmony("UltimateAscent.SmokeTest.stillmouse");
        mouse.Patch(AccessTools.Method(typeof(CharacterInput), "Sample"), postfix: new HarmonyMethod(typeof(Runner), nameof(StillMouse)));
        IEnumerator NoGhosts()
        {
            while (running)
            {
                if (GhostBallSpawner.Instance != null && !ghosts)
                {
                    GhostBallSpawner.Instance.tick = 0f;
                    if (GhostBallSpawner.Instance.currentGhostBall != null)
                    {
                        PhotonNetwork.Destroy(GhostBallSpawner.Instance.currentGhostBall.gameObject);
                    }
                }
                if (other?.Scout != null)
                {
                    other.Stay();
                }
                GloomSpirits.Wait = held ? 60f : GloomSpirits.Wait;
                yield return null;
            }
        }
        // The white fog as a spirit leaves it behind, whole at once.
        IEnumerator White(float seconds)
        {
            GloomSpirits.BlindCloses = 0.3f;
            GloomSpirits.BlindUntil = Time.time + seconds;
            yield return new WaitForSeconds(0.8f);
        }
        void On(int ascent)
        {
            Ascents._currentAscent = ascent;
            HostOptions.Invalidate();
        }
        // Whether the countdown runs, over half a second (17 s left before it).
        bool runs = false;
        IEnumerator Runs()
        {
            GloomSpirits.Wait = 17f;
            yield return new WaitForSeconds(0.5f);
            runs = GloomSpirits.Wait < 16.9f;
        }
        try
        {
            On(17);
            // (Every check brings one, but where the chance itself is counted.)
            GloomSpirits.Sure = true;
            yield return UntilUp(local);
            if (!Map.InGloom)
            {
                yield return Runs();
                Check("no spirits outside the Gloom (17)", !runs, $"{Map.CurrentPlace}, {GloomSpirits.Wait:0.0} s left as before");
            }
            yield return NewToTheGloom();
            if (!Map.InGloom)
            {
                Info("the spirits' checks are skipped", $"no Gloom on this map ({Map.CurrentPlace}); run with -Biome MS");
                yield break;
            }
            StartCoroutine(NoGhosts());
            float surface = Shader.GetGlobalFloat("HeightFogHeight");
            yield return Runs();
            Check("no spirits before the scouts have been in the sleepy fog (17)", !runs, $"{local.Center.y - surface:0} m over its surface");
            Vector3 floor = Vector3.zero, way = Vector3.zero;
            IEnumerable<Vector3> spots = FindObjectsByType<StatusFieldGloom>(FindObjectsSortMode.None).Where(f => f.isActiveAndEnabled).Select(f => f.transform.position)
                .Concat(FindObjectsByType<Item>(FindObjectsSortMode.None).Where(i => i.gameObject.name.StartsWith("Glizzy_CattailVariant")).Select(i => i.transform.position));
            if (!spots.Any(near => GhostLane(near, 6f, out floor, out way, out _, at => at.y + 3f < surface)))
            {
                Fail("open ground in the sleepy fog");
                yield break;
            }
            yield return WarpOnto(floor + Vector3.up * 1.1f);
            LookAtPoint(local, floor + way * 6f + Vector3.up * 1.5f);
            yield return new WaitForSeconds(0.5f);

            // When they come: the first one, and the ones after it, drawn many times over.
            List<float> first = new List<float>(), next = new List<float>(), leads = new List<float>(), lasts = new List<float>(), spins = new List<float>();
            int[] colours = new int[GloomSpirits.Colours.Length];
            for (int i = 0; i < 400; i++)
            {
                GloomSpirits.Wait = null;
                GloomSpirits.Tick();
                first.Add(GloomSpirits.Wait ?? -1f);
                SpiritsGone();
            }
            for (int i = 0; i < 300; i++)
            {
                GloomSpirits.Wait = 0f;
                GloomSpirits.Tick();
                next.Add(GloomSpirits.Wait ?? -1f);
                GloomSpirits.Spirit made1 = GloomSpirits.Around.LastOrDefault();
                if (made1 != null)
                {
                    leads.Add(made1.Lead);
                    lasts.Add(made1.Seconds);
                    spins.Add(made1.Spin);
                    colours[made1.Colour]++;
                }
                SpiritsGone();
            }
            GloomSpirits.Sure = false;
            int brought = 0;
            for (int i = 0; i < 1000; i++)
            {
                GloomSpirits.Wait = 0f;
                GloomSpirits.Tick();
                brought += GloomSpirits.Around.Count;
                SpiritsGone();
            }
            GloomSpirits.Sure = true;
            Check("each check brings one in 65 of 100 cases (17)", brought > 590 && brought < 710, $"{brought} of 1000 did");
            string Spread(List<float> of) => $"{of.Min():0.0}-{of.Max():0.0}, {of.Average():0.0} on average";
            // (A first one due at once comes at once, and the next is 25-30 s off: still within the 30 s.)
            Check("the first check comes at any moment of the first 30 s in the fog (17)", first.All(f => f >= -0.1f && f <= 30f) && first.Min() < 1.5f && first.Max() > 28.5f && Mathf.Abs(first.Average() - 15f) < 2f, $"400 drawn: {Spread(first)} s");
            Check("the next one 25-30 s after it (17)", next.All(n => n >= 25f && n <= 30f) && next.Min() < 25.3f && next.Max() > 29.7f, $"300 drawn: {Spread(next)} s");
            if (!AskedFor("spirits"))
            {
                // ("-Only spiritodds": how often and when they come, nothing else; a minute with the start.)
                yield break;
            }
            List<float> turns = leads.Zip(spins, (a, b) => a + b).ToList();
            List<float> Pace(List<float> of) => of.Zip(lasts, (d, s) => Mathf.Abs(d) / s).ToList();
            Check("each circles for 3-4 s, one and a third to two times round a second, either way, in one of five colours (17)",
                turns.Count == 300 && lasts.All(s => s >= 3f && s <= 4f) && Pace(turns).All(p => p > 479f && p < 721f) && turns.Count(t => t > 0f) > 110 && turns.Count(t => t < 0f) > 110 && colours.All(c => c > 30),
                $"{turns.Count} of 300 came; {Spread(lasts)} s, {Spread(Pace(turns))} degrees a second, {Spread(turns.Select(Mathf.Abs).ToList())} in all, {turns.Count(t => t > 0f)} counterclockwise and {turns.Count(t => t < 0f)} clockwise; colours {string.Join("/", colours)}");
            int[] facing = new int[8];
            foreach (float spin in spins)
            {
                facing[(int)(Mathf.Repeat(spin, 360f) / 45f) % 8]++;
            }
            Check("each spins the scout by 275-415 degrees a second, the way it flies, and stays ahead of them; they may end up facing anywhere (17)",
                spins.Count == 300 && Pace(spins).All(p => p > 274f && p < 416f) && Pace(leads).All(p => p > 204f && p < 306f) && leads.Zip(spins, (a, b) => a > 0f == b > 0f).All(same => same) && facing.All(f => f > 15),
                $"{Spread(Pace(spins))} degrees a second, {Spread(spins.Select(Mathf.Abs).ToList())} in all; {Spread(Pace(leads))} a second more by itself; ending up turned by 0-45, 45-90, ... degrees: {string.Join("/", facing)} times");
            local.data.lookValues.x += 1800f;
            GloomSpirits.Call(local);
            float unwinds = GloomSpirits.Around.LastOrDefault()?.Spin ?? 0f;
            SpiritsGone();
            local.data.lookValues.x -= 3600f;
            GloomSpirits.Call(local);
            float unwindsBack = GloomSpirits.Around.LastOrDefault()?.Spin ?? 0f;
            SpiritsGone();
            local.data.lookValues.x += 1800f;
            Check("a scout turned far round one way is spun back the other way (17)", unwinds > 0f && unwindsBack < 0f, $"1800 degrees to the right: {unwinds:0} (counterclockwise above 0); 1800 to the left: {unwindsBack:0}");

            // One after another, followed all the way, with the cold they bring, the spin and the white fog after them.
            Protect(false);
            for (int i = 0; i < 3; i++)
            {
                yield return Steady(local);
                ClearStatuses(Afflictions);
                ExactStatus.Reset();
                yield return null;
                GloomSpirits.Wait = 0f;
                yield return null;
                GloomSpirits.Spirit spirit = GloomSpirits.Around.LastOrDefault();
                if (spirit == null)
                {
                    Fail("a spirit comes when it is due");
                    break;
                }
                // What its own player sees: it circles their eyes, passing before them evenly and always the same way.
                Transform view = MainCamera.instance.transform;
                SeenBy watch = spirit.gameObject.AddComponent<SeenBy>();
                watch.Of = spirit;
                float seconds = spirit.Seconds, lead = spirit.Lead, spin = spirit.Spin, turned = 0f, nearest = 99f, farthest = 0f, low = 99f, high = -99f, ended = 0f, cold = Afflictions.GetCurrentStatus(Status.Cold), whitens = -1f;
                bool flies = spirit.Flight != null;
                Vector3 stood = local.Center;
                Vector3 before = spirit.Face - view.position;
                List<float> chills = new List<float>(), paces = new List<float>();
                float looked = local.data.lookValues.x, spun = 0f, body = 0f, fell = 0f, blindAtEnd = -1f, injury = Afflictions.GetCurrentStatus(Status.Injury), seen = float.NaN, age = 0f, slowest = 0f;
                Vector3 hips = local.GetBodypart(BodypartType.Hip).transform.forward;
                float began = Time.time - spirit.Age, pictured = -1f, stands = -1f, whole = 0f, clear = -1f;
                // After the circling: when the scout stands again, until when the fog is whole, and when it is gone.
                void After(bool carried)
                {
                    float past = Time.time - began - seconds;
                    if (past > 0f)
                    {
                        stands = stands < 0f && !carried && local.data.isGrounded ? past : stands;
                        whole = GloomSpirits.Blind >= 1f && GloomSpirits.White.WallShown ? past : whole;
                        clear = clear < 0f && GloomSpirits.Blind <= 0f ? past : clear;
                    }
                }
                while (spirit != null)
                {
                    Vector3 now = spirit.Face - view.position, hipsNow = local.GetBodypart(BodypartType.Hip).transform.forward;
                    body += Vector3.SignedAngle(Flat(hips), Flat(hipsNow), Vector3.up);
                    hips = hipsNow;
                    fell = Mathf.Max(fell, local.data.fallSeconds);
                    slowest = Mathf.Max(slowest, Time.deltaTime);
                    After(spirit.Flight != null);
                    if (spirit.Age <= seconds)
                    {
                        spun = local.data.lookValues.x - looked;
                        blindAtEnd = GloomSpirits.Blind;
                        whitens = whitens < 0f && GloomSpirits.Blind > 0f ? spirit.Age : whitens;
                        turned += -Vector3.SignedAngle(Flat(before), Flat(now), Vector3.up);
                        ended = spirit.Age;
                        if (!float.IsNaN(seen) && watch.Age > age + 0.0001f && Time.time > pictured + 0.3f)
                        {
                            paces.Add(-Mathf.DeltaAngle(seen, watch.Seen) / (watch.Age - age));
                        }
                        seen = watch.Seen;
                        age = watch.Age;
                        if (spirit.Age > 0.5f)
                        {
                            float off = Flat(now).magnitude;
                            nearest = Mathf.Min(nearest, off);
                            farthest = Mathf.Max(farthest, off);
                            low = Mathf.Min(low, now.y);
                            high = Mathf.Max(high, now.y);
                        }
                        if (i == 2 && spirit.Age > 1.5f && pictured < 0f)
                        {
                            // (A picture holds the game up for a moment.)
                            pictured = Time.time;
                            Screenshot("spirits-own-spinning");
                        }
                    }
                    before = now;
                    float has = Afflictions.GetCurrentStatus(Status.Cold);
                    if (has > cold + 0.001f)
                    {
                        chills.Add(Time.time - began);
                    }
                    cold = has;
                    yield return null;
                }
                float asked = seconds;
                // (The fourth second of one that stays just about four may or may not be full.)
                int steps = Mathf.Clamp(chills.Count, Mathf.FloorToInt(asked - 0.02f), Mathf.FloorToInt(asked + 0.02f));
                Check($"spirit {i + 1} circles the scout the whole time, close by, and chills them by 2.5 for every second (17)",
                    ended > asked - 0.1f && Mathf.Abs(turned - lead - spin) < 40f && nearest > 1.3f && farthest < 1.4f && low > -0.35f && high < 0.15f && chills.Count == steps && Enumerable.Range(0, steps).All(s => Mathf.Abs(chills[s] - (s + 1)) < 0.12f + slowest) && Mathf.Abs(cold - steps * 0.025f) < 0.001f,
                    $"{turned:0} of {lead + spin:0} degrees in {ended:0.00} of its {asked:0.00} s, {nearest:0.00}-{farthest:0.00} m from the scout's eyes, {low:+0.00;-0.00} to {high:+0.00;-0.00} m high; cold {cold * 100f:0.0}, landed after {string.Join(", ", chills.Select(c => c.ToString("0.00")))} s; longest frame {slowest * 1000f:0} ms");
                float even = lead / seconds;
                Check($"spirit {i + 1} passes before its player's eyes evenly and always the same way round, however fast it spins them (17)", paces.Count > 60 && paces.All(p => p / even > 0.5f && p / even < 1.5f) && paces.Count(p => Mathf.Abs(p / even - 1f) < 0.1f) > paces.Count * 0.9f,
                    $"{even:0} degrees a second asked, {paces.Min():0} to {paces.Max():0} over {paces.Count} frames, {paces.Count(p => Mathf.Abs(p / even - 1f) >= 0.1f)} of them more than a tenth off");
                for (float until = Time.time + 3f; Time.time < until && clear < 0f;)
                {
                    After(false);
                    yield return null;
                }
                // (It is drawn after everything else in the frame.)
                yield return null;
                Check($"spirit {i + 1} spins the scout round, look and body, without a fall or an injury (17)", Mathf.Abs(spun + spin) < 20f && Mathf.Abs(body + spin) < 90f && fell <= 0f && Afflictions.GetCurrentStatus(Status.Injury) <= injury,
                    $"by {-spin:0} degrees to the right: the look {spun:0}, the body {body:0}; knocked down {fell:0.0} s, injury {(Afflictions.GetCurrentStatus(Status.Injury) - injury) * 100f:0.0}");
                Check($"the white fog of spirit {i + 1} closes in from halfway through its circles to their end, and is gone 1.5 s after the scout is back on their feet (17)",
                    Mathf.Abs(whitens - seconds / 2f) < 0.12f && blindAtEnd > 0.9f && stands >= 0f && stands < 0.4f && Mathf.Abs(whole - stands - 1f) < 0.05f + slowest && clear - stands > 1.45f && clear - stands < 1.55f + slowest && !GloomSpirits.White.WallShown && !GloomSpirits.White.LayersShown,
                    $"first seen after {whitens:0.00} of {seconds:0.00} s, {blindAtEnd:0.00} of it at the end of the circling; on their feet {stands:0.00} s later, the fog whole until {whole:0.00} s and gone after {clear:0.00} s: {clear - stands:0.00} s after they stood, {seconds - whitens + clear:0.0} s of it in all");
                Info($"spirit {i + 1} took the scout along", $"{flies}; put down {Flat(local.Center - stood).magnitude:0.0} m from where they were");
            }
            yield return White(60f);
            float blindAwake = GloomSpirits.Blind;
            local.photonView.RPC("RPCA_PassOut", RpcTarget.All);
            yield return new WaitForSeconds(1.2f);
            Check("a scout who passes out is not left in the white fog (17)", blindAwake >= 1f && local.data.passedOut && GloomSpirits.Blind <= 0f, $"awake {blindAwake:0.00}, 1.2 s after passing out {GloomSpirits.Blind:0.00} (out {local.data.passedOut})");
            GloomSpirits.BlindUntil = 0f;
            Protect(true);
            ClearStatuses(Afflictions);
            if (!local.data.fullyConscious)
            {
                local.photonView.RPC("RPCA_UnPassOut", RpcTarget.All);
            }
            yield return WarpOnto(floor + Vector3.up * 1.1f);
            yield return Steady(local);

            // Not while the big ghost is about, nor on 16, nor where something keeps the fog off.
            ghosts = true;
            SpiritsGone();
            GhostBall ghost = PhotonNetwork.Instantiate(GhostBallSpawner.Instance.ghostBallPrefab.name, floor + way * 30f + Vector3.up * 2f, Quaternion.identity, 0).GetComponent<GhostBall>();
            yield return null;
            GloomSpirits.Wait = 0f;
            yield return null;
            yield return null;
            Check("while the big ghost is about none comes, and the next check is 25-30 s off (17)", GloomSpirits.Around.Count == 0 && GloomSpirits.Wait > 24.5f && GloomSpirits.Wait <= 30f, $"{GloomSpirits.Around.Count} came, {GloomSpirits.Wait:0.0} s left");
            PhotonNetwork.Destroy(ghost.gameObject);
            ghosts = false;
            yield return null;
            // Nor in the first 10 s after it has gone, though a check falls into every frame of them here, and every one could bring one.
            float went = Time.time, firstAfter = -1f;
            int checks = 0;
            while (Time.time - went < 14f && firstAfter < 0f)
            {
                GloomSpirits.Wait = 0f;
                checks++;
                yield return null;
                firstAfter = GloomSpirits.Around.Count > 0 ? Time.time - went : -1f;
            }
            SpiritsGone();
            GloomSpirits.BlindUntil = 0f;
            Check("nor does one in the first 10 s after it has gone, but from then on (17)", firstAfter > 9.8f && firstAfter < 10.3f, $"{checks} checks in a row, the first spirit {firstAfter:0.00} s after the ghost was gone");
            yield return WarpOnto(floor + Vector3.up * 1.1f);
            yield return Steady(local);
            yield return Runs();
            bool inFog = runs;
            GameObject tower = new GameObject("UltimateAscent Test Tower");
            made.Add(tower);
            tower.transform.position = local.Center + Vector3.right * 3f;
            GloomSafeZone zone = tower.AddComponent<GloomSafeZone>();
            zone.statusProtectionRadius = 11f;
            zone.isLit = true;
            yield return Runs();
            bool underTower = runs;
            zone.isLit = false;
            DestroyImmediate(tower);
            On(16);
            yield return Runs();
            Check("the time runs in the fog on 17, not where a lit tower keeps the fog off, and not on 16", inFog && !underTower && !runs, $"in the fog {inFog}, under a lit tower {underTower}, on 16 {runs}");
            On(17);

            // Another player's scout: everyone's game draws theirs, and nobody else is chilled by it.
            held = true;
            SpiritsGone();
            GloomSpirits.BlindUntil = 0f;
            yield return new WaitForSeconds(1.5f);
            Transform eye = MainCamera.instance.transform;
            yield return Steady(local);
            LookAtPoint(local, floor + way * 4f + Vector3.up * 1.2f);
            yield return new WaitForSeconds(0.6f);
            other = new StandIn();
            yield return MakeStandIn(other, floor + way * 3.5f + Vector3.up * 1.2f);
            Protect(false);
            ClearStatuses(Afflictions);
            float looksBefore = local.data.lookValues.x, whitest = 0f;
            SpiritFor(other.Scout, 2, 0, 900f, 1300f, 3.5f, 0f);
            yield return null;
            GloomSpirits.Spirit theirs = GloomSpirits.Around.LastOrDefault();
            bool right = theirs != null && theirs.Scout == other.Scout;
            float away = 0f;
            float theirSeconds = right ? theirs.Seconds : 0f;
            for (float until = Time.time + 6f; Time.time < until;)
            {
                away = theirs != null && theirs.Age < theirSeconds ? Mathf.Max(away, Vector3.Distance(theirs.Face, other.Scout.Center)) : away;
                whitest = Mathf.Max(whitest, GloomSpirits.Blind);
                yield return null;
            }
            float mine = Afflictions.GetCurrentStatus(Status.Cold), turnedHere = local.data.lookValues.x - looksBefore;
            Protect(true);
            Check("a spirit around another scout is seen here, and neither chills, spins nor blinds anybody here (17)", right && away < 2.4f && mine <= 0f && Mathf.Abs(turnedHere) < 5f && whitest <= 0f,
                $"seen {right}, at most {away:0.0} m from that scout; here cold {mine * 100f:0.0}, turned by {turnedHere:0} degrees, white fog {whitest:0.00}");
            SpiritsGone();
            // On an onlooker's screen it goes round evenly and leans over from one side to the other, never in a jump.
            Camera lens = MainCamera.instance.cam;
            float TailLeans(GloomSpirits.Spirit of)
            {
                Vector3 tip = lens.WorldToViewportPoint(of.Face), end = lens.WorldToViewportPoint(of.Tail);
                return Mathf.Atan2(end.y - tip.y, (end.x - tip.x) * lens.aspect) * Mathf.Rad2Deg;
            }
            List<string> leaning = new List<string>();
            float worstLean = 0f, worstPace = 0f;
            bool oneWay = true;
            foreach ((float lead, float spin, float seconds) in new[] { (720f, 960f, 3.5f), (-900f, -1200f, 3.5f), (915f, 1245f, 3f) })
            {
                SpiritFor(other.Scout, 1, 1, lead, spin, seconds, 0f);
                yield return null;
                yield return null;
                theirs = GloomSpirits.Around.LastOrDefault();
                float Angle() => Mathf.Atan2(theirs.Face.z - other.Scout.Center.z, theirs.Face.x - other.Scout.Center.x) * Mathf.Rad2Deg;
                float Should(float after) => lead * after / seconds + spin * SpiritFlight.Ramped(Mathf.Clamp01(after / seconds), 1f / 6f);
                float at = Angle(), lean = TailLeans(theirs), age = theirs.Age, most = 0f, mostFrame = 0f, uneven = 0f, fastest = Mathf.Abs(lead + 1.2f * spin) / seconds;
                int frames = 0;
                yield return null;
                for (; theirs != null && theirs.Age <= seconds; frames++)
                {
                    float flown = Mathf.DeltaAngle(at, Angle()), leant = Mathf.DeltaAngle(lean, TailLeans(theirs)), took = theirs.Age - age;
                    if (took > 0.0001f)
                    {
                        most = Mathf.Max(most, Mathf.Abs(leant) / took / fastest);
                        mostFrame = Mathf.Max(mostFrame, Mathf.Abs(leant));
                        oneWay &= flown > 0f == lead > 0f;
                        uneven = Mathf.Max(uneven, Mathf.Abs(Mathf.DeltaAngle(flown, Should(theirs.Age) - Should(age))));
                    }
                    at = Angle();
                    lean = TailLeans(theirs);
                    age = theirs.Age;
                    yield return null;
                }
                worstLean = Mathf.Max(worstLean, most);
                worstPace = Mathf.Max(worstPace, uneven);
                leaning.Add($"{lead + spin:0} degrees in {seconds:0.0} s ({frames} frames): the tail leans at most {most:0.0} times as fast as it flies, {mostFrame:0} degrees in a frame; in a frame it comes at most {uneven:0.0} degrees farther or less far than it should");
                yield return new WaitForSeconds(0.8f);
            }
            Check("around another scout it flies evenly, one way all the time, and never flips over (17)", oneWay && worstLean < 2.5f && worstPace < 4f, string.Join("; ", leaning));
            // (The message as another player's game would send it, for a scout that is not theirs.)
            SpiritsGone();
            GloomSpirits.Wait = 60f;
            EventData foreign = new EventData { Code = Net.EventCode };
            foreign.Parameters.Add(245, new object[] { "spirit", local.photonView.ViewID, 0, 0, 540f, 720f, 3.5f, 0f, new float[0] });
            foreign.Parameters.Add(254, 99);
            Net.Receive(foreign);
            Check("nobody can send one to somebody else's scout", GloomSpirits.Around.Count == 0, $"from player {foreign.Sender}: {GloomSpirits.Around.Count} came");

            // What they look like: one all the way round the other scout, then each colour close by, from one's own eyes. That
            // they are really drawn is read off the pictures.
            List<float> round = new List<float>(), own = new List<float>();
            for (int shot = 0; shot < 8; shot++)
            {
                SpiritFor(other.Scout, shot % 5, 0, 720f, 0f, 4f, SpiritFrom(Quaternion.Euler(0f, 45f * shot, 0f) * way, 720f, 4f, 1f));
                yield return SpiritShows(1f, $"spirits-other-{shot}", round);
            }
            for (int c = 0; c < GloomSpirits.Colours.Length; c++)
            {
                SpiritFor(local, c, 0, 540f, 0f, 3.5f, SpiritFrom(eye.forward, 540f, 3.5f, 1f));
                yield return SpiritShows(1.03f, $"spirits-own-{c}", own);
            }
            string Levels255(List<float> of) => string.Join(", ", of.Select(o => o.ToString("0")));
            Check("one is seen all the way round another scout, but for behind them, and each colour from one's own eyes (17)", round.Count == 8 && round.Count(r => r > 15f) >= 6 && own.Count == 5 && own.All(o => o > 25f),
                $"how much the picture changes at its head when it goes, in levels of 255: round the other scout {Levels255(round)}; one's own {Levels255(own)}");
            GloomSpirits.Wait = 60f;

            // The white fog: how far one sees in it, off the picture as for the upper fog, and how white it is.
            new[] { 0.7f, 0.9f, 1.1f, 1.3f, 1.4f, 1.5f, 1.6f, 1.7f, 1.8f, 1.9f, 2f, 2.1f, 2.2f, 2.5f, 3f, 4f, 6f, 10f }.CopyTo(CardsAt, 0);
            LookAtPoint(local, floor + way * 6f + Vector3.up * 1.5f);
            other.Put(local.Center - way * 3f);
            yield return new WaitForSeconds(0.5f);
            yield return ReadCards(true);
            yield return White(60f);
            yield return ReadCards(false, "spirits-white-cards");
            Check("in the white fog one sees less and less up to 2 m, and nothing farther off (17)", CardsBetween(0.7f, 1.5f, 0.65f, 1.3f, 4) && CardsBetween(2f, 10f, -0.05f, 0.05f, 6), $"what is left of the difference between white and black, in %: {CardsText()}");
            usual.CopyTo(CardsAt, 0);
            cardsClear = null;
            other.Put(floor + way * 1.6f + Vector3.right * 0.3f + Vector3.up * 1.1f);
            Vector4 white = GloomSpirits.White.Tint;
            List<string> shades = new List<string>();
            foreach (float light in new[] { 0.5f, 0.7f, 0.85f, 1f, 1.3f, 1.8f, white.x })
            {
                GloomSpirits.White.Tint = new Vector4(light, light, light, 1f);
                yield return new WaitForSeconds(0.3f);
                yield return TakeShot(light == white.x ? "spirits-white" : null);
                Color[] seen = shotNow.GetPixels(shotNow.width * 60 / 100, shotNow.height * 60 / 100, shotNow.width / 5, shotNow.height / 5);
                Destroy(shotNow);
                float[] grey = seen.Select(p => p.grayscale * 255f).ToArray();
                shades.Add($"{light:0.00}: {seen.Average(p => p.r) * 255f:0}/{seen.Average(p => p.g) * 255f:0}/{seen.Average(p => p.b) * 255f:0} (from {grey.Min():0} to {grey.Max():0})");
            }
            GloomSpirits.White.Tint = white;
            Info("the white fog on the screen", string.Join("; ", shades));
            GloomUpperFog.ForTests = true;
            LookAtPoint(local, floor + way * 6f + Vector3.up * 5f);
            yield return new WaitForSeconds(3f);
            Screenshot("spirits-white-and-upper-fog");
            yield return null;
            GloomUpperFog.ForTests = null;
            GloomSpirits.BlindUntil = 0f;
            yield return new WaitForSeconds(0.4f);
            Screenshot("spirits-white-clearing");
            yield return new WaitForSeconds(3f);
            // How they sound, over the fog's own sounds (which hum below their wails), beside two of the game's own from as near.
            // (40 m off a wail is only a few dB over that hum: the rolloff leaves a fifth of it there.)
            foreach (string sound in new[] { "SFXI Raven Voice Soft", "SFXI Frog Voice 1" })
            {
                SFX_Instance game = Resources.FindObjectsOfTypeAll<SFX_Instance>().FirstOrDefault(s => s.name == sound);
                string path = System.IO.Path.Combine(BepInEx.Paths.BepInExRootPath, "UltimateAscent.SmokeTest.loudness-" + sound.Replace(' ', '-') + ".wav");
                yield return MeasureSound(sound, game, local.Center + way * GloomSpirits.Spirit.Reach, (_, _) => { });
                Info($"for comparison {sound}", HighLevels(path).text);
                yield return new WaitForSeconds(2.5f);
            }
            for (int v = 0; v < GloomSpirits.Voices.Length; v++)
            {
                ListenerRecorder recorder = ListenerRecorder.Attach();
                recorder.Begin();
                yield return new WaitForSeconds(0.32f);
                SpiritFor(local, 0, v, 540f, 0f, 3.5f, 0f);
                yield return new WaitForSeconds(3.6f);
                string path = System.IO.Path.Combine(BepInEx.Paths.BepInExRootPath, $"UltimateAscent.SmokeTest.spirit-voice-{v}.wav");
                recorder.End(path);
                (float before, float after, string text) = HighLevels(path);
                Check($"voice {v} is heard over the fog's sounds ({GloomSpirits.Voices[v]})", after > before + 10f, text);
                yield return new WaitForSeconds(1f);
                SpiritsGone();
            }
            // Every player hears the ones around the others too, the farther the softer.
            List<(float before, float after)> theirVoices = new List<(float, float)>();
            List<string> heardAt = new List<string>();
            foreach (float off in new[] { 5f, 20f, 40f })
            {
                other.Put(local.Center + way * off);
                yield return null;
                ListenerRecorder recorder = ListenerRecorder.Attach();
                recorder.Begin();
                yield return new WaitForSeconds(0.32f);
                SpiritFor(other.Scout, 0, 1, 540f, 0f, 3.5f, 0f);
                yield return new WaitForSeconds(2.5f);
                string path = System.IO.Path.Combine(BepInEx.Paths.BepInExRootPath, $"UltimateAscent.SmokeTest.spirit-voice-at-{off:0}m.wav");
                recorder.End(path);
                (float before, float after, string text) = HighLevels(path);
                theirVoices.Add((before, after));
                heardAt.Add($"{off:0} m off: {text}");
                yield return new WaitForSeconds(2f);
                SpiritsGone();
            }
            Check("the voice of a spirit around another scout is heard here too, close by and 40 m off, the farther the softer (17)",
                theirVoices.All(v => v.after > v.before + 3f) && theirVoices[0].after > theirVoices[1].after && theirVoices[1].after > theirVoices[2].after, string.Join("; ", heardAt));
            other.Remove();
            other = null;

            // Left to themselves, by the clock.
            held = false;
            yield return null;
            GloomSpirits.Wait = null;
            float started = Time.time;
            // (The countdown stands still while one is there and runs once it has faded away.)
            List<float> came = new List<float>(), gone = new List<float>(), held1 = new List<float>(), held2 = new List<float>();
            for (float until = Time.time + 105f; Time.time < until && came.Count < 4;)
            {
                bool there = GloomSpirits.Around.Count > 0;
                float left = GloomSpirits.Wait ?? -1f;
                if (there && came.Count == gone.Count)
                {
                    came.Add(Time.time - started);
                    held1.Add(left);
                    held2.Add(left);
                }
                else if (there)
                {
                    held2[held2.Count - 1] = left;
                }
                else if (came.Count > gone.Count)
                {
                    gone.Add(Time.time - started);
                }
                yield return null;
            }
            List<float> gaps = came.Skip(1).Zip(gone, (next1, last) => next1 - last).ToList();
            Check("left alone in the fog, the first check comes within 30 s, and each next one 25-30 s after the last spirit has gone (each made to bring one here, 17)",
                came.Count >= 3 && came[0] <= 30.1f && gaps.All(g => g > 24.9f && g < 30.2f) && held1.Zip(held2, (a, b) => a == b && a >= 25f && a <= 30f).All(same => same),
                $"came after {string.Join(", ", came.Select(c => c.ToString("0.0")))} s, gone after {string.Join(", ", gone.Select(g => g.ToString("0.0")))} s: {string.Join(", ", gaps.Select(g => g.ToString("0.0")))} s between; the countdown from their coming to their going {string.Join(", ", held1.Zip(held2, (a, b) => $"{a:0.00} -> {b:0.00}"))} s");
        }
        finally
        {
            running = false;
            mouse.UnpatchSelf();
            usual.CopyTo(CardsAt, 0);
            GloomUpperFog.ForTests = null;
            GloomSpirits.Sure = false;
            GloomSpirits.BlindUntil = 0f;
            Ascents._currentAscent = climbed;
            HostOptions.Invalidate();
            SpiritsGone();
            foreach (GameObject thing in made.Where(m => m != null))
            {
                Destroy(thing);
            }
            other?.Remove();
            Protect(true);
            calm();
        }
    }

    /// <summary>
    /// How far to the side of the way its player looks a spirit's face is, in each frame once the camera and the spirit have
    /// moved. (By the way they look, not by the camera, which the game shakes at every chill.)
    /// </summary>
    [DefaultExecutionOrder(700)]
    private sealed class SeenBy : MonoBehaviour
    {
        internal GloomSpirits.Spirit Of;
        internal float Seen = float.NaN;
        internal float Age;

        private void LateUpdate()
        {
            Seen = Vector3.SignedAngle(Vector3.ProjectOnPlane(Of.Scout.data.lookDirection, Vector3.up), Vector3.ProjectOnPlane(Of.Face - MainCamera.instance.transform.position, Vector3.up), Vector3.up);
            Age = Of.Age;
        }
    }
}
