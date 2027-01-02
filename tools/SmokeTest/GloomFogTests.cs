using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using BepInEx;
using HarmonyLib;
using Peak;
using Photon.Pun;
using UltimateAscent.Compat;
using UltimateAscent.Core;
using UltimateAscent.Features;
using UnityEngine;
using Zorro.Core;
using Status = CharacterAfflictions.STATUSTYPE;

namespace UltimateAscent.SmokeTest;

/// <summary>
/// The Gloom's upper fog (18). How far one sees in it is read off the game's own picture: a white and a black card side
/// by side at each of many distances from the eye; what is left of the difference between them is what one still sees there.
/// </summary>
internal sealed partial class Runner
{
    private static readonly float[] CardsAt = { 1.5f, 2f, 2.5f, 3f, 3.3f, 3.6f, 4f, 4.5f, 5f, 6f, 7f, 7.5f, 8f, 9f, 9.5f, 10f, 12f, 15f };

    /// <summary>What the last reading found: how much of the difference is left at each distance (1: as clear as without fog).</summary>
    private readonly Dictionary<float, float> cardsSeen = new Dictionary<float, float>();
    private Dictionary<float, float> cardsClear;

    /// <summary>
    /// Holds the cards up before the eye, reads them off one picture, and takes them away; without fog first
    /// (<paramref name="clear"/>), to compare with.
    /// </summary>
    private IEnumerator ReadCards(bool clear, string picture = null, float[] distances = null)
    {
        distances = distances ?? CardsAt;
        Transform eye = MainCamera.instance.transform;
        Shader unlit = Shader.Find("Universal Render Pipeline/Unlit");
        Material white = new Material(unlit), black = new Material(unlit);
        white.SetColor("_BaseColor", Color.white);
        black.SetColor("_BaseColor", Color.black);
        List<(float at, Transform light, Transform dark)> cards = new List<(float, Transform, Transform)>();
        GameObject holder = new GameObject("UltimateAscent Test Cards");
        holder.transform.SetParent(eye, false);
        Transform Card(float at, float yaw, float pitch, Material look)
        {
            GameObject card = GameObject.CreatePrimitive(PrimitiveType.Quad);
            DestroyImmediate(card.GetComponent<Collider>());
            card.GetComponent<MeshRenderer>().sharedMaterial = look;
            card.transform.SetParent(holder.transform, false);
            Vector3 way = Quaternion.Euler(-pitch, yaw, 0f) * Vector3.forward;
            card.transform.localPosition = way * at;
            card.transform.localRotation = Quaternion.LookRotation(way);
            float wide = at * Mathf.Tan(3f * Mathf.Deg2Rad);
            card.transform.localScale = new Vector3(wide, wide * 1.6f, 1f);
            return card.transform;
        }
        for (int i = 0; i < distances.Length; i++)
        {
            float yaw = (i % 6 - 2.5f) * 9f, pitch = (1 - i / 6) * 9f + 4f;
            cards.Add((distances[i], Card(distances[i], yaw - 1.6f, pitch, white), Card(distances[i], yaw + 1.6f, pitch, black)));
        }
        yield return null;
        yield return null;
        yield return new WaitForEndOfFrame();
        Texture2D shot = ScreenCapture.CaptureScreenshotAsTexture();
        Camera camera = MainCamera.instance.cam;
        float Bright(Transform card)
        {
            Vector3 on = camera.WorldToViewportPoint(card.position);
            int x = Mathf.RoundToInt(on.x * shot.width), y = Mathf.RoundToInt(on.y * shot.height);
            float sum = 0f;
            int count = 0;
            for (int dx = -3; dx <= 3; dx++)
            {
                for (int dy = -3; dy <= 3; dy++)
                {
                    if (x + dx >= 0 && y + dy >= 0 && x + dx < shot.width && y + dy < shot.height)
                    {
                        sum += shot.GetPixel(x + dx, y + dy).grayscale;
                        count++;
                    }
                }
            }
            return count > 0 ? sum / count : 0f;
        }
        cardsSeen.Clear();
        foreach ((float at, Transform light, Transform dark) in cards)
        {
            // (A card hidden behind a rock or an item cannot be read.)
            float difference = Bright(light) - Bright(dark);
            cardsSeen[at] = clear || cardsClear == null ? difference : cardsClear[at] > 0.03f ? difference / cardsClear[at] : float.NaN;
        }
        if (clear)
        {
            cardsClear = new Dictionary<float, float>(cardsSeen);
        }
        if (picture != null)
        {
            File.WriteAllBytes(Path.Combine(Paths.BepInExRootPath, "UltimateAscent.SmokeTest." + picture + ".png"), shot.EncodeToPNG());
        }
        Destroy(shot);
        Destroy(holder);
        Destroy(white);
        Destroy(black);
    }

    private string CardsText() => string.Join(", ", cardsSeen.OrderBy(c => c.Key).Select(c => $"{c.Key:0.#} m {(float.IsNaN(c.Value) ? "hidden" : (c.Value * 100f).ToString("0"))}"));

    /// <summary>Whether the cards' share left is within these bounds at every distance in question (at least <paramref name="least"/> of them read).</summary>
    private bool CardsBetween(float nearest, float farthest, float low, float high, int least, int odd = 0)
    {
        List<float> read = cardsSeen.Where(c => c.Key >= nearest && c.Key <= farthest && !float.IsNaN(c.Value)).Select(c => c.Value).ToList();
        int right = read.Count(v => v >= low && v <= high);
        return right >= least && read.Count - right <= odd;
    }

    /// <summary>A trial of the fog's look ("-Only gloomfogprobe"): what it is made with, how far one sees, and pictures from below and above the sleepy fog's surface.</summary>
    private IEnumerator GloomFogProbe()
    {
        yield return ToTheGloom();
        if (!Map.InGloom)
        {
            Info("the upper fog's trial is skipped", $"no Gloom on this map ({Map.CurrentPlace}); run with -Biome MS");
            yield break;
        }
        Character local = Local;
        Action calm = CalmForMeasuring();
        Protect(true);
        List<GameObject> stages = new List<GameObject>();
        float noon = DayNightManager.instance.timeOfDay;
        try
        {
            foreach (string name in new[] { "Universal Render Pipeline/Unlit", "Universal Render Pipeline/Particles/Unlit", "Sprites/Default" })
            {
                Info("shader " + name, Shader.Find(name) != null ? "found" : "NOT found");
            }
            float surface = Shader.GetGlobalFloat("HeightFogHeight");
            Info("the sleepy fog", $"drawn up to {surface:0.00} (amount {Shader.GetGlobalFloat("HeightFogAmount"):0.00}, opening {Shader.GetGlobalFloat("GloomVisibiltyOffset"):0.00}, soft {Shader.GetGlobalFloat("GloomSoften"):0.00}, colour {Shader.GetGlobalColor("DeepFogColor")}); its field's top "
                + string.Join(", ", FindObjectsByType<StatusFieldGloom>(FindObjectsInactive.Include, FindObjectsSortMode.None).Select(f => $"{HierarchyPath(f.transform)} {f.transform.position.y:0.00} size {f.size:F0} active {f.isActiveAndEnabled}"))
                + "; height set by " + string.Join(", ", FindObjectsByType<ForceFogShaderHeight>(FindObjectsInactive.Include, FindObjectsSortMode.None).Select(f => $"{HierarchyPath(f.transform)} {f.fogType} {f.transform.position.y:0.00} active {f.isActiveAndEnabled}")));
            foreach (Renderer screen in Resources.FindObjectsOfTypeAll<Renderer>().Where(r => r.sharedMaterial != null && r.sharedMaterial.shader != null && (r.sharedMaterial.shader.name == "GD/ScreenFog" || r.sharedMaterial.shader.name == "GD/SphereFog")))
            {
                Info("the game's fog " + screen.sharedMaterial.shader.name, $"{HierarchyPath(screen.transform)} at {screen.transform.position:F0} scale {screen.transform.lossyScale:F0}, layer {LayerMask.LayerToName(screen.gameObject.layer)}, queue {screen.sharedMaterial.renderQueue}, order {screen.sortingOrder}, active {screen.gameObject.activeInHierarchy} {screen.enabled}");
            }
            OrbFogHandler rising = Singleton<OrbFogHandler>.Instance;
            Material sphere = rising.sphere.GetComponent<Renderer>().sharedMaterial;
            Info("the rising fog here", $"size {rising.sphere.currentSize:0}, on {rising.sphere.ENABLE:0.00}, object active {rising.sphere.gameObject.activeInHierarchy}; tint {sphere.GetColor("_FogtintColor")}");
            foreach (string part in new[] { "_Innernoise", "_DistortTexture" })
            {
                Texture texture = sphere.GetTexture(part);
                if (texture == null)
                {
                    Info(part, "none");
                    continue;
                }
                RenderTexture small = RenderTexture.GetTemporary(256, 256, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.Linear);
                RenderTexture before = RenderTexture.active;
                Graphics.Blit(texture, small);
                RenderTexture.active = small;
                Texture2D copy = new Texture2D(256, 256, TextureFormat.RGBA32, false, true);
                copy.ReadPixels(new Rect(0, 0, 256, 256), 0, 0);
                RenderTexture.active = before;
                RenderTexture.ReleaseTemporary(small);
                File.WriteAllBytes(Path.Combine(Paths.BepInExRootPath, "UltimateAscent.SmokeTest.gloomfog-texture" + part + ".png"), copy.EncodeToPNG());
                Destroy(copy);
                Info(part, $"{texture.name} {texture.width}x{texture.height}");
            }

            // Where the scouts come into the Gloom, high over the sleepy fog, without and with the fog.
            Vector3 ledge = local.Center;
            Info("where the scouts arrive", $"{ledge:F0}, {ledge.y - surface:0} m over the sleepy fog, at {noon:0.00} h");
            Vector3 centre = FindObjectsByType<StatusFieldGloom>(FindObjectsSortMode.None).Where(f => f.isActiveAndEnabled).Select(f => f.transform.position).FirstOrDefault();
            LookAtPoint(local, new Vector3(centre.x, ledge.y - 6f, centre.z));
            yield return new WaitForSeconds(1f);
            Screenshot("gloomfog-ledge-off");
            yield return null;
            GloomUpperFog.ForTests = true;
            foreach (int part in new[] { 1, 2, 3 })
            {
                yield return new WaitForSeconds(0.45f);
                Screenshot($"gloomfog-closing-{part}");
                Info("closing in", $"drawn {GloomUpperFog.Drawn:0.00}, {GloomUpperFog.Radius:0.0} m, wall {GloomUpperFog.WallShown}");
            }
            yield return new WaitForSeconds(2f);
            Screenshot("gloomfog-ledge-on");
            yield return null;
            local.data.lookValues = new Vector2(local.data.lookValues.x, 65f);
            yield return new WaitForSeconds(0.5f);
            Screenshot("gloomfog-ledge-up");
            yield return null;

            // Down in the swamp: stages at heights around the sleepy fog's surface.
            GloomUpperFog.ForTests = false;
            Vector3 start = Vector3.zero, way = Vector3.forward;
            IEnumerable<Vector3> floors = FindObjectsByType<StatusFieldGloom>(FindObjectsSortMode.None).Where(f => f.isActiveAndEnabled).Select(f => f.transform.position)
                .Concat(FindObjectsByType<Item>(FindObjectsSortMode.None).Where(i => i.gameObject.name.StartsWith("Glizzy_CattailVariant")).Select(i => i.transform.position));
            if (!floors.Any(near => GhostLane(near, 5f, out start, out way, out _, at => at.y + 1.8f < surface)))
            {
                Fail("open ground in the sleepy fog");
                yield break;
            }
            Info("open ground in the swamp", $"{start:F0}, {start.y - surface:0.0} m from the sleepy fog's surface");
            yield return WarpOnto(start + Vector3.up * 1.1f);
            LookAtPoint(local, MainCamera.instance.transform.position + way * 5f);
            yield return new WaitForSeconds(0.5f);
            float tall = MainCamera.instance.transform.position.y - GroundUnder(local.Center).y;
            Info("the eye", $"{tall:0.00} m over the ground, {MainCamera.instance.transform.position.y - surface:0.00} m from the surface; {Vector3.Distance(MainCamera.instance.transform.position, local.Head):0.00} m from the head");
            foreach (float pitch in new[] { 0f, 45f })
            {
                local.data.lookValues = new Vector2(local.data.lookValues.x, pitch);
                yield return new WaitForSeconds(0.4f);
                Screenshot($"gloomfog-floor-off-{pitch:0}");
                yield return null;
            }
            GloomUpperFog.ForTests = true;
            yield return new WaitForSeconds(3f);
            foreach (float pitch in new[] { 0f, 45f })
            {
                local.data.lookValues = new Vector2(local.data.lookValues.x, pitch);
                yield return new WaitForSeconds(0.4f);
                Screenshot($"gloomfog-floor-on-{pitch:0}");
                yield return null;
            }
            foreach (float high in new[] { -0.4f, 0.4f, 1.5f, 4f, 20f })
            {
                float top = surface + high - tall;
                GameObject stage = TestBlock($"stage {high}", new Vector3(start.x, top - 0.25f, start.z), new Vector3(2f, 0.5f, 2f), way);
                stages.Add(stage);
                yield return WarpOnto(new Vector3(start.x, top + 1.1f, start.z));
                foreach (float pitch in new[] { 0f, -30f })
                {
                    local.data.lookValues = new Vector2(Quaternion.LookRotation(way).eulerAngles.y, pitch);
                    yield return new WaitForSeconds(0.4f);
                    Screenshot($"gloomfog-eye{high:+0.0;-0.0}-{(pitch < 0f ? "down" : "level")}");
                    yield return null;
                }
                Info($"the eye {high:+0.0;-0.0} m from the surface", $"really {MainCamera.instance.transform.position.y - surface:+0.00;-0.00}; the fog's lowest point {GloomUpperFog.Lowest - surface:+0.000;-0.000} from the surface; drawn in {GloomUpperFog.DrawMilliseconds:0.000} ms");
                if (high < 20f)
                {
                    Destroy(stage);
                }
            }
            // The colour on the screen for several of the materials' own.
            local.data.lookValues = new Vector2(Quaternion.LookRotation(way).eulerAngles.y, 0f);
            Vector4 tint = GloomUpperFog.Tint;
            yield return new WaitForSeconds(0.5f);
            int tried = 0;
            foreach (Vector4 colour in new[]
            {
                new Vector4(0.34f, 0.64f, 0.89f, 1f), new Vector4(0.20f, 0.50f, 0.90f, 1f), new Vector4(0.12f, 0.45f, 1.00f, 1f), new Vector4(0.10f, 0.40f, 0.85f, 1f),
                new Vector4(0.05f, 0.40f, 1.20f, 1f), new Vector4(0.15f, 0.55f, 1.30f, 1f), new Vector4(0.08f, 0.30f, 0.70f, 1f), new Vector4(0.02f, 0.30f, 1.00f, 1f),
            })
            {
                GloomUpperFog.Tint = colour;
                yield return new WaitForSeconds(0.2f);
                yield return TakeShot($"gloomfog-tint-{tried++}");
                Color32[] seen = shotNow.GetPixels(shotNow.width * 35 / 100, shotNow.height * 35 / 100, shotNow.width * 3 / 10, shotNow.height * 3 / 10).Select(c => (Color32)c).ToArray();
                float mean = (float)seen.Average(c => c.g), spread = Mathf.Sqrt((float)seen.Average(c => (c.g - mean) * (c.g - mean)));
                Info($"colour {tried - 1} {colour:F2}", $"on the screen {seen.Average(c => c.r):0} {mean:0} {seen.Average(c => c.b):0}, its swirls +-{spread:0.0}");
                Destroy(shotNow);
            }
            GloomUpperFog.Tint = tint;
            // Up there, in the open: how far one sees.
            local.data.lookValues = new Vector2(Quaternion.LookRotation(way).eulerAngles.y, 0f);
            GloomUpperFog.ForTests = false;
            yield return new WaitForSeconds(3f);
            yield return ReadCards(clear: true, "gloomfog-cards-clear");
            Info("the cards without fog (white less black)", CardsText());
            GloomUpperFog.ForTests = true;
            yield return new WaitForSeconds(3f);
            yield return ReadCards(clear: false, "gloomfog-cards-6");
            Info("the cards in the fog (100: as clear as without it)", CardsText());
            yield return SpawnIntoHand(ItemByName("Lantern"));
            if (held != null && held.TryGetComponent(out Lantern lantern))
            {
                lantern.LightLantern(true);
                GloomUpperFog.ForTests = false;
                yield return new WaitForSeconds(3f);
                yield return ReadCards(clear: true);
                GloomUpperFog.ForTests = true;
                yield return new WaitForSeconds(3f);
                Info("a lit Lantern in the hand", $"clears {GloomUpperFog.Light(local.Center):0.00}, sight {GloomUpperFog.Radius:0.0} m");
                yield return ReadCards(clear: false, "gloomfog-cards-12");
                Info("the cards with a lit Lantern", CardsText());
                Screenshot("gloomfog-lantern");
                yield return new WaitForSeconds(0.3f);
                yield return WarpOnto(ledge);
                LookAtPoint(local, new Vector3(centre.x, ledge.y - 6f, centre.z));
                yield return new WaitForSeconds(1f);
                Screenshot("gloomfog-lantern-ledge");
                yield return null;
            }
            GloomUpperFog.ForTests = false;
            yield return new WaitForSeconds(1.2f);
            Screenshot("gloomfog-clearing");
            yield return new WaitForSeconds(2f);
            Check("the upper fog is gone after its time", GloomUpperFog.Drawn <= 0f && !GloomUpperFog.WallShown, $"drawn {GloomUpperFog.Drawn:0.00}");
        }
        finally
        {
            GloomUpperFog.ForTests = null;
            DayNightManager.instance.timeOfDay = noon;
            foreach (GameObject stage in stages.Where(s => s != null))
            {
                Destroy(stage);
            }
            calm();
        }
    }
    /// <summary>The picture on the screen, once this frame is drawn.</summary>
    private Texture2D shotNow;

    private IEnumerator TakeShot(string save = null)
    {
        yield return new WaitForEndOfFrame();
        shotNow = ScreenCapture.CaptureScreenshotAsTexture();
        if (save != null)
        {
            File.WriteAllBytes(Path.Combine(Paths.BepInExRootPath, "UltimateAscent.SmokeTest." + save + ".png"), shotNow.EncodeToPNG());
        }
    }

    /// <summary>
    /// How much two pictures differ between two heights of the screen (0 its bottom, 1 its top), in levels of 255: the average
    /// colours of 8 x 6 patches are compared, for reeds sway and the sleepy fog drifts, and the middle one of the 48 counts,
    /// for a raven may fly by.
    /// </summary>
    private static float Differ(Texture2D one, Texture2D other, float from, float to)
    {
        const int Across = 8, Up = 6;
        Color32[] a = one.GetPixels32(), b = other.GetPixels32();
        List<float> patches = new List<float>();
        for (int row = 0; row < Up; row++)
        {
            for (int column = 0; column < Across; column++)
            {
                int bottom = (int)(Mathf.Lerp(from, to, (float)row / Up) * one.height), top = (int)(Mathf.Lerp(from, to, (row + 1f) / Up) * one.height);
                // The middle of the screen only: the HUD keeps to its edges.
                int left = (int)((0.25f + 0.5f * column / Across) * one.width), right = (int)((0.25f + 0.5f * (column + 1) / Across) * one.width);
                long red = 0, green = 0, blue = 0;
                int count = 0;
                for (int y = bottom; y < top; y += 2)
                {
                    for (int x = left; x < right; x += 2, count++)
                    {
                        Color32 p = a[y * one.width + x], q = b[y * one.width + x];
                        red += p.r - q.r;
                        green += p.g - q.g;
                        blue += p.b - q.b;
                    }
                }
                patches.Add((Mathf.Abs(red) + Mathf.Abs(green) + Mathf.Abs(blue)) / (3f * Mathf.Max(1, count)));
            }
        }
        return patches.OrderBy(p => p).ElementAt(patches.Count / 2);
    }

    /// <summary>
    /// The Gloom's upper fog (18) as a climb has it: not on 17; on 18 up for the first 25 s of every minute of the room's
    /// clock and gone again; it adds no status; one sees 4 m in it, and 9 m with each lamp lit (in the hand, in a backpack,
    /// a teammate's candle) or a burning Portable Stove, and 4 m again once it is out or far away; it starts at the sleepy
    /// fog's surface, and a scout in the sleepy fog sees what lies in there as without it; a dead player sees it round the
    /// scout they watch; it ends at once with the Gloom.
    /// </summary>
    private IEnumerator GloomFogCheck()
    {
        if (target < Lvl.ExtremeWeather)
        {
            Info("the upper fog's checks are skipped", $"testing ascent {target} (the fog comes from 18)");
            yield break;
        }
        if (Rules.Enabled(Lvl.AllWeather))
        {
            Info("the upper fog's checks are skipped", $"testing ascent {target} (from 25 on it takes turns with the storms: turns, strayfog)");
            yield break;
        }
        yield return ToTheGloom();
        if (!Map.InGloom)
        {
            Info("the upper fog's checks are skipped", $"no Gloom on this map ({Map.CurrentPlace}); run with -Biome MS");
            yield break;
        }
        Character local = Local;
        int climbed = Ascents._currentAscent;
        float Phase() => (float)(Net.Clock % GloomUpperFog.Period);
        float Surface() => Shader.GetGlobalFloat("HeightFogHeight");
        List<GameObject> made = new List<GameObject>();
        DeathWatch death = null;
        Harmony stoves = null, shoves = new Harmony("UltimateAscent.SmokeTest.fogshoves");
        shoves.CreateClassProcessor(typeof(ShoveNotes)).Patch();
        Action calm = CalmForMeasuring();
        Protect(true);
        // The fog's comings and goings, noted while everything else goes on.
        List<string> moments = new List<string>();
        List<float> comes = new List<float>(), full = new List<float>(), goes = new List<float>(), gone = new List<float>();
        bool watching = true;
        IEnumerator Watch()
        {
            float before = GloomUpperFog.Drawn;
            while (watching)
            {
                yield return null;
                // No ghosts meanwhile: their burst has statuses of its own. No spirits either: their white fog covers the cards.
                GloomSpirits.Wait = 600f;
                if (GhostBallSpawner.Instance != null)
                {
                    GhostBallSpawner.Instance.tick = 0f;
                    if (GhostBallSpawner.Instance.currentGhostBall != null)
                    {
                        PhotonNetwork.Destroy(GhostBallSpawner.Instance.currentGhostBall.gameObject);
                    }
                }
                float now = GloomUpperFog.Drawn;
                if (GloomUpperFog.ForTests == null && Ascents._currentAscent >= Lvl.ExtremeWeather)
                {
                    if (before <= 0f && now > 0f) { comes.Add(Phase()); moments.Add($"comes at {Phase():0.00}"); }
                    if (before < 1f && now >= 1f) { full.Add(Phase()); moments.Add($"full at {Phase():0.00}"); }
                    if (before >= 1f && now < 1f) { goes.Add(Phase()); moments.Add($"goes at {Phase():0.00}"); }
                    if (before > 0f && now <= 0f) { gone.Add(Phase()); moments.Add($"gone at {Phase():0.00}"); }
                }
                before = now;
            }
        }
        try
        {
            // Not on 17, on 18 at once: in the middle of its 25 s.
            for (float until = Time.time + 70f; Time.time < until && !(Phase() > 3f && Phase() < 12f);)
            {
                yield return null;
            }
            Ascents._currentAscent = 17;
            HostOptions.Invalidate();
            yield return new WaitForSeconds(GloomUpperFog.FadeSeconds + 1f);
            float on17 = GloomUpperFog.Drawn;
            float phase17 = Phase();
            Ascents._currentAscent = 18;
            HostOptions.Invalidate();
            for (int i = 1; i <= 4; i++)
            {
                for (float until = Time.time + 5f; Time.time < until && GloomUpperFog.Drawn < 0.2f * i;)
                {
                    yield return null;
                }
                yield return TakeShot($"gloomfog-closing-{i}");
                Destroy(shotNow);
            }
            yield return new WaitForSeconds(GloomUpperFog.FadeSeconds + 0.5f);
            Check("the upper fog comes on 18 and not on 17", on17 <= 0f && GloomUpperFog.Drawn >= 1f && GloomUpperFog.WallShown,
                $"{phase17:0} s into the minute on 17: {on17:0.00} of it; {Phase():0} s into it on 18: {GloomUpperFog.Drawn:0.00}, wall {GloomUpperFog.WallShown}");
            Ascents._currentAscent = climbed;
            HostOptions.Invalidate();
            StartCoroutine(Watch());

            foreach (IGrouping<string, Renderer> water in FindObjectsByType<Renderer>(FindObjectsSortMode.None).Where(r => r.sharedMaterial != null && r.sharedMaterial.shader.name.Contains("Water")).GroupBy(r => r.sharedMaterial.name))
            {
                Info("water " + water.Key, $"{water.First().sharedMaterial.shader.name}, queue {water.First().sharedMaterial.renderQueue}, {water.Count()} of them, the nearest's middle {water.Min(r => Vector3.Distance(r.bounds.center, local.Center)):0} m off, the widest {water.Max(r => r.bounds.size.x):0} m");
            }

            // Open air over the swamp, on a platform of one's own: nothing but fog around.
            float surface = Surface();
            Vector3 start = Vector3.zero, way = Vector3.forward;
            IEnumerable<Vector3> floors = FindObjectsByType<StatusFieldGloom>(FindObjectsSortMode.None).Where(f => f.isActiveAndEnabled).Select(f => f.transform.position)
                .Concat(FindObjectsByType<Item>(FindObjectsSortMode.None).Where(i => i.gameObject.name.StartsWith("Glizzy_CattailVariant")).Select(i => i.transform.position));
            if (!floors.Any(near => GhostLane(near, 5f, out start, out way, out _, at => at.y + 1.8f < surface)))
            {
                Fail("open ground in the sleepy fog");
                yield break;
            }
            Vector3 top = new Vector3(start.x, surface + 20f, start.z);
            made.Add(TestBlock("high stage", top + Vector3.down * 0.25f, new Vector3(14f, 0.5f, 14f), way));
            yield return WarpOnto(top + Vector3.up * 1.1f);
            local.data.lookValues = new Vector2(Quaternion.LookRotation(way).eulerAngles.y, 0f);
            yield return new WaitForSeconds(0.5f);

            // A whole fog and more with nothing guarding the scout: no status but hunger. Should anything else in the Gloom
            // throw them off the platform meanwhile, the next minute counts (and what it was is noted).
            Dictionary<Status, float> added = new Dictionary<Status, float>();
            void Note(Status type, float amount)
            {
                added[type] = added.TryGetValue(type, out float had) ? had + amount : amount;
                if (type != Status.Hunger && type != Status.Weight)
                {
                    Shoves.Note(local, $"{type} {amount * 100f:0.##}");
                }
            }
            float drawn = 0f, cost = 0f;
            int frames = 0;
            bool thrown = true;
            for (int minute = 0; minute < 3 && thrown; minute++)
            {
                Vector3 put = local.Center;
                float putAt = Time.time;
                for (float until = Time.time + 70f; Time.time < until && Phase() < 58f;)
                {
                    yield return null;
                }
                for (float until = Time.time + 5f; Time.time < until && Phase() >= 58f;)
                {
                    yield return null;
                }
                Info("the scout left standing alone before it", $"moved {Vector3.Distance(put, local.Center):0.00} m in {Time.time - putAt:0} s");
                added.Clear();
                drawn = cost = 0f;
                frames = 0;
                thrown = false;
                Vector3 stood = local.Center;
                string near = null;
                List<string> trail = new List<string>();
                float nextStep = 0f;
                Shoves.Seen.Clear();
                Shoves.Of = local;
                Protect(false);
                Afflictions.OnAddedIncrementalStatus += Note;
                while (Phase() < GloomUpperFog.Seconds + GloomUpperFog.FadeSeconds + 1f)
                {
                    drawn = Mathf.Max(drawn, GloomUpperFog.Drawn);
                    if (GloomUpperFog.Drawn >= 1f)
                    {
                        cost += (float)GloomUpperFog.DrawMilliseconds;
                        frames++;
                    }
                    Vector3 moved = local.Center - stood;
                    if (Time.time >= nextStep)
                    {
                        nextStep = Time.time + 1f;
                        trail.Add($"{Phase():0} s {moved:F1}{(local.data.isGrounded ? "" : " in the air")}{(local.data.fallSeconds > 0f ? " down" : "")}");
                    }
                    if (near == null && moved.magnitude > 0.7f)
                    {
                        near = $"{Phase():0.0} s, moved {moved:F1}, near: " + string.Join(", ", Physics.OverlapSphere(local.Center, 6f, ~0, QueryTriggerInteraction.Collide)
                            .Where(c => c.GetComponentInParent<Character>() != local).Select(c => $"{c.transform.root.name}/{c.name} {Vector3.Distance(c.bounds.center, local.Center):0.0} m").Distinct().Take(12));
                    }
                    if (moved.magnitude > 2f)
                    {
                        thrown = true;
                        break;
                    }
                    yield return null;
                }
                Afflictions.OnAddedIncrementalStatus -= Note;
                Protect(true);
                Shoves.Of = null;
                if (near != null || added.Any(s => s.Key != Status.Hunger && s.Key != Status.Weight))
                {
                    Info("the scout was moved or hurt meanwhile", $"{near}; {string.Join(" | ", Shoves.Seen)}; {string.Join(", ", trail)}");
                }
                if (thrown)
                {
                    yield return new WaitForSeconds(3f);
                    yield return WarpOnto(top + Vector3.up * 1.1f);
                    local.data.lookValues = new Vector2(Quaternion.LookRotation(way).eulerAngles.y, 0f);
                }
            }
            Check("the upper fog adds no status", !thrown && drawn >= 1f && added.All(s => s.Key == Status.Hunger || s.Key == Status.Weight || s.Value < 0.0001f),
                $"a whole fog long: {(added.Count == 0 ? "nothing added" : string.Join(", ", added.Select(s => $"{s.Key} {s.Value * 100f:0.##}")))}");
            Info("drawing it takes on the processor", $"{cost / Mathf.Max(1, frames):0.000} ms a frame (over {frames} frames)");
            Check("after its 25 s it is gone altogether", GloomUpperFog.Drawn <= 0f && !GloomUpperFog.WallShown && !GloomUpperFog.LayersShown, $"{GloomUpperFog.Drawn:0.00} of it {Phase():0.0} s into the minute");

            // How far one sees: 4 m, and 9 m with a light.
            yield return ReadCards(clear: true);
            Info("the cards without fog (white less black)", CardsText());
            GloomUpperFog.ForTests = true;
            yield return new WaitForSeconds(GloomUpperFog.FadeSeconds + 0.5f);
            yield return ReadCards(clear: false, "gloomfog-sight-4");
            // (The swirls themselves differ by a few percent from card to card.)
            Check("one sees 4 m in it", CardsBetween(1.5f, 3f, 0.8f, 1.1f, 4) && CardsBetween(3.3f, 3.3f, 0.6f, 1f, 1) && CardsBetween(4f, 15f, -0.08f, 0.08f, 11), $"left of the difference between white and black, in %: {CardsText()}");
            foreach (string name in new[] { "Lantern", "Lantern_Faerie", "Torch", "Candle" })
            {
                Item lamp = ItemByName(name);
                if (lamp == null)
                {
                    Fail($"{name} in the item database");
                    continue;
                }
                yield return SpawnIntoHand(lamp);
                if (held == null)
                {
                    Fail($"a {name} in the hand");
                    continue;
                }
                yield return new WaitForSeconds(0.5f);
                float unlit = GloomUpperFog.Light(local.Center);
                Burn(held, true);
                yield return new WaitForSeconds(1.8f);
                float lit = GloomUpperFog.Light(local.Center), sight = GloomUpperFog.Radius;
                Burn(held, false);
                yield return new WaitForSeconds(1.8f);
                Check($"a {name} widens the sight to 9 m while it burns", unlit <= 0f && lit >= 1f && Mathf.Abs(sight - 9f) < 0.01f && Mathf.Abs(GloomUpperFog.Radius - 4f) < 0.01f,
                    $"unlit {unlit:0.00}; burning {lit:0.00}, {sight:0.0} m; out {GloomUpperFog.Light(local.Center):0.00}, {GloomUpperFog.Radius:0.0} m");
                yield return PutAway(lamp);
            }
            // Lying there, at the distances of the game's lanterns in the rising fog; a teammate's candle, whose flame is all this game hears of.
            foreach (string name in new[] { "Lantern", "Candle" })
            {
                GameObject lying;
                if (name == "Candle")
                {
                    lying = SpawnInFront(ItemByName(name), 2f);
                    yield return new WaitForSeconds(0.5f);
                    lying.GetComponent<Candle>().lit = true;
                }
                else
                {
                    yield return SpawnIntoHand(ItemByName(name));
                    Burn(held, true);
                    yield return new WaitForSeconds(0.6f);
                    byte slot = local.refs.items.currentSelectedSlot.Value;
                    ItemInstanceData data = local.player.GetItemSlot(slot).data;
                    local.refs.items.photonView.RPC("DropItemRpc", RpcTarget.All, 0f, slot, held.transform.position, Vector3.zero, held.transform.rotation, data, false);
                    yield return new WaitForSeconds(0.8f);
                    lying = Item.ALL_ITEMS.FirstOrDefault(i => i != null && i.data == data && i.itemState == ItemState.Ground)?.gameObject;
                    held = null;
                }
                if (lying == null)
                {
                    Fail($"a lit {name} lying there");
                    continue;
                }
                made.Add(lying);
                Item item = lying.GetComponent<Item>();
                yield return new WaitForSeconds(0.3f);
                item.rig.isKinematic = true;
                List<string> steps = new List<string>();
                bool right = true;
                foreach ((float off, float expected) in new[] { (5f, 1f), (10f, 0.5f), (14f, 0f) })
                {
                    lying.transform.position += local.Center + way * off - LightOf(item).position;
                    yield return new WaitForSeconds(1.5f);
                    float got = GloomUpperFog.Light(local.Center);
                    right &= Mathf.Abs(got - expected) < 0.06f && Mathf.Abs(GloomUpperFog.Radius - Mathf.Lerp(4f, 9f, got)) < 0.3f;
                    steps.Add($"{Vector3.Distance(LightOf(item).position, local.Center):0.0} m off: {got:0.00}, {GloomUpperFog.Radius:0.0} m");
                }
                Check($"a burning {name} someone else has clears the fog within its reach", right, string.Join("; ", steps));
                if (name == "Lantern")
                {
                    // Behind the scout, where neither it nor its glow is in the way of the cards.
                    lying.transform.position += local.Center - way * 2f - LightOf(item).position;
                    GloomUpperFog.ForTests = false;
                    yield return new WaitForSeconds(GloomUpperFog.FadeSeconds + 0.5f);
                    yield return ReadCards(clear: true);
                    GloomUpperFog.ForTests = true;
                    yield return new WaitForSeconds(GloomUpperFog.FadeSeconds + 1.5f);
                    yield return ReadCards(clear: false, "gloomfog-sight-9");
                    Check("one sees 9 m in it with a lit Lantern", CardsBetween(1.5f, 7f, 0.8f, 1.1f, 9) && CardsBetween(7.5f, 7.5f, 0.6f, 1f, 1) && CardsBetween(9f, 15f, -0.08f, 0.08f, 4),
                        $"left of the difference between white and black, in %: {CardsText()}");
                }
                PhotonNetwork.Destroy(lying);
                yield return new WaitForSeconds(0.3f);
            }
            // In a backpack.
            GameObject pack = SpawnInFront(ItemByName("Backpack"), 1.2f);
            made.Add(pack);
            yield return SpawnIntoHand(ItemByName("Lantern"));
            if (held != null)
            {
                Burn(held, true);
                yield return new WaitForSeconds(0.6f);
                pack.GetComponent<Backpack>().Stash(local, 0);
                yield return new WaitForSeconds(1.8f);
                Check("a lit Lantern in a backpack widens it too", local.data.currentItem == null && GloomUpperFog.Light(local.Center) >= 1f && Mathf.Abs(GloomUpperFog.Radius - 9f) < 0.01f,
                    $"in the hand {(local.data.currentItem != null ? local.data.currentItem.name : "nothing")}; {GloomUpperFog.Light(local.Center):0.00}, {GloomUpperFog.Radius:0.0} m");
            }
            held = null;
            PhotonNetwork.Destroy(pack);
            yield return new WaitForSeconds(0.5f);
            // A Portable Stove, set up from the hand.
            Item stove = ItemByName("PortableStovetopItem");
            stoves = WatchStoves("fogstove");
            yield return SetUpStove(stove, top - way * 1.5f, way, climbed);
            if (setUp != null)
            {
                Campfire fire = setUp;
                made.Add(fire.gameObject);
                yield return new WaitForSeconds(1.5f);
                float burning = GloomUpperFog.Radius;
                bool lit = fire.Lit;
                Screenshot("gloomfog-stove");
                yield return BurnOut(fire);
                yield return new WaitForSeconds(1.5f);
                Check("a burning Portable Stove widens the sight to 9 m, and no longer once it is out", lit && Mathf.Abs(burning - 9f) < 0.01f && !fire.Lit && Mathf.Abs(GloomUpperFog.Radius - 4f) < 0.01f,
                    $"burning {lit}: {burning:0.0} m; out {!fire.Lit}: {GloomUpperFog.Radius:0.0} m; {Vector3.Distance(fire.transform.position, local.Center):0.0} m off");
            }

            // What a frame costs with it and without it, taken in turns (rough: other programs may run).
            int sync = QualitySettings.vSyncCount;
            QualitySettings.vSyncCount = 0;
            local.data.lookValues = new Vector2(Quaternion.LookRotation(way).eulerAngles.y, 0f);
            for (int turn = 0; turn < 6; turn++)
            {
                GloomUpperFog.ForTests = turn % 2 == 0;
                yield return new WaitForSeconds(GloomUpperFog.FadeSeconds + 0.3f);
                yield return Measure(turn % 2 == 0 ? "with the upper fog" : "without the upper fog", 2.5f);
            }
            QualitySettings.vSyncCount = sync;
            GloomUpperFog.ForTests = true;

            // Around the scout a dead player watches.
            death = new DeathWatch(local);
            yield return MakeStandIn(death.Other, death.Place);
            death.Die();
            yield return death.WatchOther();
            Vector3 camera = MainCamera.instance.transform.position;
            Vector3 seen = death.Other.Scout.GetSpectatePosition();
            Screenshot("gloomfog-watching");
            yield return death.Wait(0.3f);
            Check("a dead player sees it all round their own view, as far beyond the scout they watch as that scout does", death.Watching && Vector3.Distance(GloomUpperFog.Centre, camera) < 0.3f
                && Mathf.Abs(GloomUpperFog.Radius - 4f - Vector3.Distance(camera, seen)) < 0.3f && GloomUpperFog.WallShown,
                $"watching {death.Watching}; the clear air's middle {Vector3.Distance(GloomUpperFog.Centre, camera):0.0} m from the camera, that scout {Vector3.Distance(camera, seen):0.0} m, {GloomUpperFog.Radius:0.0} m of sight");
            yield return death.Revive();
            death.End();
            death = null;

            // It starts at the sleepy fog's surface; in there one sees as without it.
            GloomUpperFog.ForTests = false;
            yield return WarpOnto(start + Vector3.up * 1.1f);
            float yaw = Quaternion.LookRotation(way).eulerAngles.y;
            float tall = MainCamera.instance.transform.position.y - GroundUnder(local.Center).y;
            List<string> heights = new List<string>();
            bool floorRight = true;
            foreach (float high in new[] { -1f, -0.3f, 0.3f, 2f, 8f })
            {
                float stand = surface + high - tall;
                GameObject stage = TestBlock($"stage {high}", new Vector3(start.x, stand - 0.25f, start.z), new Vector3(2f, 0.5f, 2f), way);
                made.Add(stage);
                yield return WarpOnto(new Vector3(start.x, stand + 1.1f, start.z));
                local.data.lookValues = new Vector2(yaw, high < 0f ? -30f : 0f);
                GloomUpperFog.ForTests = false;
                yield return new WaitForSeconds(GloomUpperFog.FadeSeconds + 0.5f);
                float eye = MainCamera.instance.transform.position.y - Surface();
                if (high == -1f)
                {
                    yield return TakeShot("gloomfog-under-off");
                    Texture2D before = shotNow;
                    yield return new WaitForSeconds(0.7f);
                    yield return TakeShot();
                    Texture2D again = shotNow;
                    yield return ReadCards(clear: true);
                    GloomUpperFog.ForTests = true;
                    yield return new WaitForSeconds(GloomUpperFog.FadeSeconds + 0.5f);
                    yield return TakeShot("gloomfog-under-on");
                    // Looking 30 degrees down, all of the lower three quarters of the picture is ground in the sleepy fog.
                    float still = Differ(before, again, 0.15f, 0.7f), with = Differ(before, shotNow, 0.15f, 0.7f);
                    yield return ReadCards(clear: false, "gloomfog-under-cards");
                    // (Farther off, the ground and the reeds hide the cards more or less; a reed may sway before one of the near ones too.)
                    Check("in the sleepy fog one sees what lies there as without the upper fog", eye < -0.6f && with < 1.5f && CardsBetween(2f, 9f, 0.85f, 1.15f, 8, 1),
                        $"the eye {-eye:0.0} m under the surface; the picture differs by {with:0.0} levels of 255 (two without it: {still:0.0}); left of the cards' difference, in % of what the sleepy fog leaves: {CardsText()}");
                    Destroy(before);
                    Destroy(again);
                    Destroy(shotNow);
                }
                GloomUpperFog.ForTests = true;
                yield return new WaitForSeconds(GloomUpperFog.FadeSeconds + 0.5f);
                float lowest = GloomUpperFog.Lowest - Surface();
                // (From 8 m up, the clear air ends over the surface: the fog fills all in between.)
                floorRight &= lowest > -0.001f && (high > 6f ? Mathf.Abs(lowest - eye + GloomUpperFog.Radius) < 0.4f : lowest < 0.001f) && Mathf.Abs(GloomUpperFog.Floor - Surface()) < 0.001f;
                heights.Add($"eye {eye:+0.0;-0.0} m: fog from {lowest:+0.000;-0.000} m");
                Screenshot($"gloomfog-at{high:+0.0;-0.0}");
                yield return null;
                Destroy(stage);
            }
            Check("it starts exactly at the sleepy fog's surface", floorRight, $"over the surface: {string.Join("; ", heights)}");
            float field = FindObjectsByType<StatusFieldGloom>(FindObjectsSortMode.None).Where(f => f.isActiveAndEnabled).Select(f => f.transform.position.y).DefaultIfEmpty(float.NaN).Max();
            Info("the sleepy fog's surface", $"drawn at {Surface():0.00}, its drowsiness ends at {field:0.00}");

            // Its hours, over one whole fog.
            GloomUpperFog.ForTests = null;
            yield return WarpOnto(top + Vector3.up * 1.1f);
            for (float until = Time.time + 70f; Time.time < until && !(Phase() > 30f && Phase() < 58f && GloomUpperFog.Drawn <= 0f);)
            {
                yield return null;
            }
            comes.Clear();
            full.Clear();
            goes.Clear();
            gone.Clear();
            moments.Clear();
            for (float until = Time.time + 70f; Time.time < until && gone.Count == 0;)
            {
                yield return null;
            }
            Check("it comes at the minute's start, for 25 s", comes.Count == 1 && (comes[0] < 0.2f || comes[0] > 59.9f) && full.Count == 1 && Mathf.Abs(full[0] - GloomUpperFog.FadeSeconds) < 0.3f
                && goes.Count == 1 && Mathf.Abs(goes[0] - 25f) < 0.2f && gone.Count == 1 && Mathf.Abs(gone[0] - 25f - GloomUpperFog.FadeSeconds) < 0.3f, string.Join(", ", moments));

            // The way on, in the middle of a fog.
            GloomUpperFog.ForTests = null;
            for (float until = Time.time + 70f; Time.time < until && !(Phase() > 3f && Phase() < 8f);)
            {
                yield return null;
            }
            bool thick = GloomUpperFog.Drawn >= 1f;
            Protect(true);
            MapHandler.JumpToSegment(Segment.TheKiln);
            for (float until = Time.time + 12f; Time.time < until && Map.InGloom;)
            {
                yield return null;
            }
            float left = Phase();
            yield return new WaitForSeconds(GloomUpperFog.FadeSeconds + 0.3f);
            Check("it ends with the Gloom", thick && !Map.InGloom && left < 22f && GloomUpperFog.Drawn <= 0f && !GloomUpperFog.WallShown && !GloomUpperFog.LayersShown,
                $"thick in the Gloom {thick}; in the {Map.CurrentPlace} {left:0} s into the minute, and {GloomUpperFog.Drawn:0.00} of it at {Phase():0} s");
        }
        finally
        {
            watching = false;
            Shoves.Of = null;
            useButton = useButtonBefore = false;
            stoves?.UnpatchSelf();
            shoves.UnpatchSelf();
            GloomUpperFog.ForTests = null;
            Ascents._currentAscent = climbed;
            HostOptions.Invalidate();
            death?.End();
            Protect(true);
            foreach (GameObject left in made.Where(m => m != null))
            {
                Destroy(left);
            }
            calm();
        }
    }

    /// <summary>
    /// A Gloom block of a Builder chain, wherever TFA has put it: its upper fog starts at that block's own sleepy fog, also in
    /// the 2 s the Gloom's light takes to come up as one enters (the game then puts the sleepy fog at its old height every
    /// frame, and TFA takes it to the block's own last in the frame).
    /// </summary>
    private IEnumerator BlockGloom(Tfa.Stage stage, string name)
    {
        if (!Rules.Enabled(Lvl.ExtremeWeather))
        {
            yield break;
        }
        // (TFA wakes only the block the climb is in.)
        float[] tops = FindObjectsByType<StatusFieldGloom>(FindObjectsSortMode.None).Where(f => f.isActiveAndEnabled).Select(f => f.transform.position.y).ToArray();
        AimsInTheFog aims = null;
        GloomUpperFog.ForTests = true;
        try
        {
            yield return new WaitForSeconds(GloomUpperFog.FadeSeconds + 1f);
            yield return new WaitForEndOfFrame();
            aims = Local.gameObject.AddComponent<AimsInTheFog>();
            aims.Eye = new Vector3(Local.Center.x, Shader.GetGlobalFloat("HeightFogHeight") - 5f, Local.Center.z);
            DayNightManager light = DayNightManager.instance;
            light.BlendProfiles(light.currentProfile);
            float worst = 0f, least = float.PositiveInfinity;
            int frames = 0, blending = 0;
            for (float until = Time.time + 3f; Time.time < until; frames++)
            {
                yield return new WaitForEndOfFrame();
                float shown = Shader.GetGlobalFloat("HeightFogHeight");
                worst = Mathf.Max(worst, Mathf.Abs(GloomUpperFog.Floor - shown));
                least = Mathf.Min(least, GloomUpperFog.Lowest - shown);
                blending += light.isBlending ? 1 : 0;
            }
            float surface = Shader.GetGlobalFloat("HeightFogHeight");
            Check($"{name}: the upper fog starts at this block's own sleepy fog, also as one enters (18)",
                Map.InGloom && GloomUpperFog.WallShown && tops.Any(t => Mathf.Abs(t - surface) < 0.05f) && worst < 0.001f && least > -0.001f && blending > 0,
                $"in the Gloom {Map.InGloom}, wall {GloomUpperFog.WallShown}; the sleepy fog's surface {surface:0.0}, its drowsiness ends at {string.Join(" / ", tops.Select(t => t.ToString("0.0")))}; over {frames} frames ({blending} with the light coming up) at most {worst:0.000} m off, never lower than {least:0.000} m over it; the scout at {Local.Center.y:0.0}");
            Check($"{name}: a shot from 5 m under this block's sleepy fog's surface gets out nowhere, one from over it goes on as before (15)",
                aims.Frames > 30 && aims.Least > 4.95f && aims.Most < 5.05f && float.IsPositiveInfinity(SleepyFogShots.WayOut(aims.Eye + Vector3.up * 6f, Vector3.up)),
                $"straight up it ends after {aims.Least:0.00} to {aims.Most:0.00} m (over {aims.Frames} frames, the light coming up meanwhile); from 1 m over the surface after {SleepyFogShots.WayOut(aims.Eye + Vector3.up * 6f, Vector3.up):0} m");
            Screenshot("gloomfog-" + name.Replace(", ", "-").Replace(" ", ""));
            yield return new WaitForSeconds(0.3f);
        }
        finally
        {
            Destroy(aims);
            GloomUpperFog.ForTests = null;
        }
    }

    /// <summary>How far a shot straight up gets out of the sleepy fog, looked at when the game's items aim (in Update).</summary>
    private sealed class AimsInTheFog : MonoBehaviour
    {
        internal Vector3 Eye;
        internal float Least = float.PositiveInfinity, Most;
        internal int Frames;

        private void Update()
        {
            float way = SleepyFogShots.WayOut(Eye, Vector3.up);
            Least = Mathf.Min(Least, way);
            Most = Mathf.Max(Most, way);
            Frames++;
        }
    }

    /// <summary>What pushes, knocks down or hurts one character: when in the minute, how hard, and where it came from.</summary>
    internal static class Shoves
    {
        internal static Character Of;
        internal static readonly List<string> Seen = new List<string>();

        internal static void Note(Character who, string what)
        {
            if (Of == null || who != Of || Seen.Count >= 30)
            {
                return;
            }
            IEnumerable<string> callers = new System.Diagnostics.StackTrace(1, false).GetFrames()?.Select(f => f.GetMethod())
                .Where(m => m != null && m.DeclaringType != typeof(Shoves) && m.DeclaringType != typeof(ShoveNotes)).Take(6).Select(m => $"{m.DeclaringType?.Name}.{m.Name}") ?? Enumerable.Empty<string>();
            Seen.Add($"{Net.Clock % GloomUpperFog.Period:0.0} s {what} from {string.Join(" < ", callers)}");
        }
    }

    [HarmonyPatch(typeof(Character))]
    internal static class ShoveNotes
    {
        [HarmonyPatch(nameof(Character.AddForce), typeof(Vector3), typeof(float), typeof(float)), HarmonyPrefix]
        private static void Push(Character __instance, Vector3 move) => Shoves.Note(__instance, $"push {move.magnitude:0}");

        [HarmonyPatch(nameof(Character.RPCA_AddForceAtPosition)), HarmonyPrefix]
        private static void Blow(Character __instance, Vector3 force) => Shoves.Note(__instance, $"blow {force.magnitude:0}");

        [HarmonyPatch(nameof(Character.RPCA_AddForceToBodyPart)), HarmonyPrefix]
        private static void Hit(Character __instance, Vector3 force) => Shoves.Note(__instance, $"hit {force.magnitude:0}");

        [HarmonyPatch(nameof(Character.RPCA_Fall)), HarmonyPrefix]
        private static void Down(Character __instance, float seconds) => Shoves.Note(__instance, $"down for {seconds:0.0} s");
    }

    /// <summary>Lights a lamp in the game's own way, or puts it out.</summary>
    private static void Burn(Item lamp, bool on)
    {
        if (lamp.TryGetComponent(out Lantern lantern))
        {
            lantern.LightLantern(on);
        }
        if (lamp.TryGetComponent(out Candle candle))
        {
            candle.LightCandle(on);
        }
    }

    /// <summary>Where a lamp's light is.</summary>
    private static Transform LightOf(Item lamp)
    {
        DispelFogField field = lamp.GetComponentInChildren<DispelFogField>(true);
        return field != null ? field.transform : lamp.transform;
    }
}
