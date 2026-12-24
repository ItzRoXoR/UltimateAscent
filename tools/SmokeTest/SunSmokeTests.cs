using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using Photon.Pun;
using UltimateAscent.Core;
using UltimateAscent.Features;
using UnityEngine;
using Zorro.Core;

namespace UltimateAscent.SmokeTest;

/// <summary>What the holder of a backpack (bagsmoke), a Glider or a parasol (heldsmoke) roasting in the sun sees of its smoke, their only warning.</summary>
internal sealed partial class Runner
{
    private static ParticleSystem SunSmokeOf(Item item) => item != null && item.transform.Find(A23_HotSun.SunSmokeName) is Transform t ? t.GetComponent<ParticleSystem>() : null;

    /// <summary>Every other smoke and dust around, hidden for the pictures; shown again by the returned action.</summary>
    private static Action HideOtherSmoke(Item but)
    {
        List<ParticleSystemRenderer> others = FindObjectsByType<ParticleSystemRenderer>(FindObjectsSortMode.None).Where(r => r.enabled && r.GetComponentInParent<Item>() != but).ToList();
        others.ForEach(r => r.enabled = false);
        return () => others.Where(r => r != null).ToList().ForEach(r => r.enabled = true);
    }

    private float darkened;

    /// <summary>
    /// The share of the view the smoke plainly darkens (by more than an eighth of full brightness), into <see cref="darkened"/>:
    /// one frozen moment, with the smoke and without it.
    /// </summary>
    private IEnumerator Darkens(ParticleSystem smoke, string picture)
    {
        ParticleSystemRenderer drawn = smoke.GetComponent<ParticleSystemRenderer>();
        bool shown = drawn.enabled;
        float pace = Time.timeScale;
        Time.timeScale = 0f;
        Color32[][] seen = new Color32[2][];
        for (int i = 0; i < 2; i++)
        {
            drawn.enabled = i == 0;
            yield return null;
            yield return null;
            yield return new WaitForEndOfFrame();
            Texture2D view = ScreenCapture.CaptureScreenshotAsTexture();
            seen[i] = view.GetPixels32();
            Destroy(view);
            if (i == 0 && picture != null)
            {
                Screenshot(picture);
                yield return null;
            }
        }
        drawn.enabled = shown;
        Time.timeScale = pace;
        int dark = 0, all = 0;
        for (int p = 0; p < Mathf.Min(seen[0].Length, seen[1].Length); p += 7)
        {
            float Light(Color32 c) => (0.3f * c.r + 0.59f * c.g + 0.11f * c.b) / 255f;
            dark += Light(seen[1][p]) - Light(seen[0][p]) > 0.125f ? 1 : 0;
            all++;
        }
        darkened = all > 0 ? (float)dark / all : 0f;
    }

    /// <summary>
    /// The smoke of the thing in the hands as its holder sees it, standing, and next to it the usual smoke of a thing
    /// roasting in the sun (which it had before: a faint haze).
    /// </summary>
    private IEnumerator SmokeSeenByHolder(Item smoking, string name, string how, string picture, Action facing, bool cost)
    {
        ParticleSystem now = SunSmokeOf(smoking);
        if (now == null)
        {
            Fail($"the smoke of {name} in the hands ({how})", "none");
            yield break;
        }
        Action showOthers = HideOtherSmoke(smoking);
        for (float until = Time.time + 2.5f; Time.time < until;)
        {
            facing();
            yield return null;
        }
        int puffs = now.particleCount;
        yield return Darkens(now, picture);
        float share = darkened;
        ParticleSystem usual = UsualSmoke(smoking);
        ParticleSystemRenderer nowDrawn = now.GetComponent<ParticleSystemRenderer>();
        nowDrawn.enabled = false;
        usual.Simulate(6f, true, true, true);
        usual.Pause();
        yield return Darkens(usual, picture + "-usual");
        float before = darkened;
        Destroy(usual.gameObject);
        nowDrawn.enabled = true;
        Check($"the holder of {name} roasting in the sun plainly sees its smoke ({how})", share > 0.05f && share > before * 2f,
            $"it darkens {share * 100f:0.0}% of the view, {puffs} puffs (the usual smoke: {before * 100f:0.0}%)");
        if (!cost)
        {
            showOthers();
            yield break;
        }
        // What it costs to draw: frames with it and without it, taken in turns.
        List<float> with = new List<float>(), without = new List<float>();
        int sync = QualitySettings.vSyncCount, most = Application.targetFrameRate;
        QualitySettings.vSyncCount = 0;
        Application.targetFrameRate = -1;
        for (int turn = 0; turn < 10; turn++)
        {
            nowDrawn.enabled = turn % 2 == 0;
            for (float until = Time.unscaledTime + 0.4f, from = Time.unscaledTime + 0.1f; Time.unscaledTime < until;)
            {
                facing();
                yield return null;
                if (Time.unscaledTime > from)
                {
                    (turn % 2 == 0 ? with : without).Add(Time.unscaledDeltaTime * 1000f);
                }
            }
        }
        QualitySettings.vSyncCount = sync;
        Application.targetFrameRate = most;
        nowDrawn.enabled = true;
        float Middle(List<float> of) => of.Count > 0 ? of.OrderBy(v => v).ElementAt(of.Count / 2) : 0f;
        Info($"a frame with the smoke and without it ({name}; rough, other programs may run)", $"{Middle(with):0.00} ms and {Middle(without):0.00} ms, {with.Count} and {without.Count} frames");
        showOthers();
    }

    /// <summary>The same while the holder walks on, towards the sun: the smoke must stay with the thing.</summary>
    private IEnumerator SmokeSeenWalking(Item smoking, string name, string picture, float yaw, Action facing)
    {
        const float Length = 16f;
        // (Longer than a puff lives: by then the smoke has fallen as far behind as it ever does.)
        const float On = 2.8f;
        Character local = Local;
        Vector3 toward = Quaternion.Euler(0f, yaw, 0f) * Vector3.forward;
        Vector3? spot = null;
        for (int ring = 0; ring <= 16 && spot == null; ring++)
        {
            for (int k = 0; k < Mathf.Max(1, ring * 6) && spot == null; k++)
            {
                Vector3? from = FlatOpen(local.Center + Quaternion.Euler(0f, k * 360f / Mathf.Max(1, ring * 6), 0f) * Vector3.forward * (ring * 5f));
                if (from == null || GroundItems.InWater(from.Value) || Physics.SphereCast(from.Value + Vector3.up * 1.1f, 0.5f, toward, out _, Length, HelperFunctions.terrainMapMask))
                {
                    continue;
                }
                bool open = true;
                for (float d = 2f; d <= Length && open; d += 2f)
                {
                    open = FlatOpen(from.Value + toward * d) is Vector3 on && Mathf.Abs(on.y - from.Value.y) < 1f && !GroundItems.InWater(on);
                }
                spot = open ? from : null;
            }
        }
        ParticleSystem now = SunSmokeOf(smoking);
        if (spot == null || now == null)
        {
            Info($"the smoke of {name} seen while walking is not checked", spot == null ? "no open ground towards the sun here" : "no smoke");
            yield break;
        }
        HarmonyLib.Harmony keys = new HarmonyLib.Harmony("ultimateascent.smoketest.bagsmoke");
        keys.Patch(AccessTools.Method(typeof(CharacterInput), "Sample"), postfix: new HarmonyMethod(typeof(Runner), nameof(ForceInput)));
        Action showOthers = HideOtherSmoke(smoking);
        float poured = -9f;
        IEnumerator For(float seconds)
        {
            for (float until = Time.time + seconds; Time.time < until;)
            {
                facing();
                poured = now != null && now.isEmitting ? Time.time : poured;
                // (Kept smoking: nothing burns meanwhile.)
                if (A23_HotSun.exposures.TryGetValue(smoking, out A23_HotSun.Exposure exposure))
                {
                    exposure.progress = 0.5f;
                }
                yield return null;
            }
        }
        foreach (bool sprint in new[] { false, true })
        {
            local.photonView.RPC("WarpPlayerRPC", RpcTarget.All, spot.Value + Vector3.up * 1.2f, false);
            yield return For(3f);
            Vector3 set = local.Center;
            forcedMove = new Vector2(0f, 1f);
            forcedSprint = sprint;
            forcingInput = true;
            yield return For(On);
            float went = Vector3.Distance(set, local.Center);
            // (A thing that bobs out of the sun's line while its holder runs stops smoking for that moment.)
            float since = Time.time - poured;
            bool smokes = now != null && since < 1f;
            yield return Darkens(now, picture + (sprint ? "-sprint" : "-walk"));
            forcingInput = false;
            Check($"and still sees it while {(sprint ? "running" : "walking")} on ({name})", smokes && darkened > 0.05f && went > 3f, $"it darkens {darkened * 100f:0.0}% of the view after {went:0.0} m in {On:0.0} s, {now.particleCount} puffs{(since > 0.05f ? $", not pouring for {since:0.0} s" : "")}");
            yield return For(0.3f);
        }
        showOthers();
        keys.UnpatchSelf();
    }

    /// <summary>The smoke every other thing roasting in the sun gives off (these had it before): the item's own cooking smoke or a backpack's, thickened.</summary>
    private static ParticleSystem UsualSmoke(Item item)
    {
        bool own = item.particles != null && item.particles.smoke != null;
        ParticleSystem from = own ? item.particles.smoke : A23_HotSun.SmokeTemplate();
        ParticleSystem usual = Instantiate(from, item.transform);
        if (own)
        {
            usual.transform.SetPositionAndRotation(from.transform.position, from.transform.rotation);
        }
        else
        {
            usual.transform.localPosition = from.transform.localPosition;
            usual.transform.localRotation = from.transform.localRotation;
        }
        usual.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
        A23_HotSun.Thicken(usual);
        return usual;
    }

    /// <summary>The scout as another player sees them, from a few metres to the front and the side, one frozen moment.</summary>
    private IEnumerator SeenFromOutside(string picture, float yaw)
    {
        MainCameraMovement mover = FindFirstObjectByType<MainCameraMovement>();
        Transform eye = Camera.main.transform;
        float pace = Time.timeScale;
        Time.timeScale = 0f;
        mover.enabled = false;
        Vector3 aim = Local.Center + Vector3.up * 0.9f;
        eye.position = aim + Quaternion.Euler(0f, yaw, 0f) * new Vector3(-3.6f, 0.3f, 2.6f);
        eye.rotation = Quaternion.LookRotation(aim - eye.position);
        yield return null;
        Screenshot(picture);
        yield return null;
        yield return null;
        mover.enabled = true;
        Time.timeScale = pace;
    }

    /// <summary>The smoke of a Glider and of both parasols roasting in the sun, as who holds them sees it (heldsmoke).</summary>
    private IEnumerator HeldSmokeCheck()
    {
        Character local = Local;
        DayNightManager clock = DayNightManager.instance;
        int climbed = Ascents._currentAscent;
        float time = clock.timeOfDay;
        bool byKey = UltimateAscent.Plugin.GliderByKey.Value;
        Ascents._currentAscent = 23;
        HostOptions.Invalidate();
        Action calm = CalmForMeasuring();
        Protect(true);
        Item item = null;
        Vector2 pose = local.data.lookValues;
        bool Smokes() => item != null && A23_HotSun.exposures.TryGetValue(item, out A23_HotSun.Exposure warm) && warm.smoking;
        void Facing()
        {
            clock.timeOfDay = 8f;
            local.data.lookValues = pose;
            // (Kept smoking: nothing burns meanwhile.)
            if (Smokes())
            {
                A23_HotSun.exposures[item].progress = 0.5f;
            }
        }
        try
        {
            clock.timeOfDay = 8f;
            yield return new WaitForSeconds(0.3f);
            yield return IntoSunlight(60f);
            Vector3 to = -clock.sun.transform.forward;
            float yaw = Quaternion.LookRotation(new Vector3(to.x, 0f, to.z)).eulerAngles.y;
            float height = Mathf.Asin(Mathf.Clamp(to.y, -1f, 1f)) * Mathf.Rad2Deg;
            Vector3 home = local.Center;
            foreach ((string kind, string name, string label, bool open, bool moving) in new[]
            {
                ("Glider", "a Glider", "glider", false, true),
                ("Parasol", "an open Parasol", "parasol", true, true),
                ("Parasol_Roots Variant", "an open Lightweight Parasol", "light", true, false),
                ("Parasol", "a closed Parasol", "closed", false, false),
            })
            {
                yield return SpawnIntoHand(ItemByName(kind));
                item = local.data.currentItem;
                if (item == null)
                {
                    Fail($"{name} in the hands");
                    continue;
                }
                if (open)
                {
                    item.GetComponent<Parasol>().ToggleOpen();
                }
                A23_HotSun.exposures.Remove(item);
                pose = new Vector2(yaw, height);
                float from = Time.time;
                while (Time.time - from < 14f && !Smokes())
                {
                    Facing();
                    yield return null;
                }
                Check($"{name} held against the hot sun starts to smoke by itself (23)", Smokes() && SunSmokeOf(item) is ParticleSystem poured && poured.isEmitting, $"after {Time.time - from:0.0} s, the sun {height:0}° high");
                if (!Smokes())
                {
                    continue;
                }
                // (A closed one shields only where it covers the sun.)
                foreach (float pitch in kind == "Parasol" && !open ? new[] { height } : new[] { 0f, height })
                {
                    pose = new Vector2(yaw, pitch);
                    yield return SmokeSeenByHolder(item, name, pitch == 0f ? "looking straight ahead" : "looking up at the sun", $"heldsmoke-{label}-{pitch:0}", Facing, label == "glider" && pitch == 0f);
                }
                yield return SeenFromOutside($"heldsmoke-{label}-outside", yaw);
                if (moving)
                {
                    pose = new Vector2(yaw, 0f);
                    yield return SmokeSeenWalking(item, name, $"heldsmoke-{label}", yaw, Facing);
                }
                if (label == "glider")
                {
                    UltimateAscent.Plugin.GliderByKey.Value = false;
                    yield return DropFrom(home, 45f);
                    Flight flight = new Flight();
                    yield return Fly(flight, 3f, true, Facing);
                    float speed = local.data.avarageVelocity.magnitude;
                    Glider glider = item.GetComponent<Glider>();
                    bool gliding = glider._gliding;
                    yield return Darkens(SunSmokeOf(item), $"heldsmoke-{label}-gliding");
                    Check("and still sees it while gliding", gliding && Smokes() && darkened > 0.04f, $"it darkens {darkened * 100f:0.0}% of the view after {flight.Glided:0.0} s of gliding, at {speed:0.0} m/s, {SunSmokeOf(item).particleCount} puffs");
                    yield return SeenFromOutside($"heldsmoke-{label}-gliding-outside", yaw);
                    yield return BackHome(home);
                    UltimateAscent.Plugin.GliderByKey.Value = byKey;
                }
                local.refs.items.lastEquippedSlotTime = 0f;
                local.refs.items.EquipSlot(Optionable<byte>.None);
                for (byte slot = 0; slot < local.player.itemSlots.Length; slot++)
                {
                    local.player.EmptySlot(Optionable<byte>.Some(slot));
                }
                yield return new WaitForSeconds(0.4f);
            }
        }
        finally
        {
            UltimateAscent.Plugin.GliderByKey.Value = byKey;
            Ascents._currentAscent = climbed;
            HostOptions.Invalidate();
            clock.timeOfDay = time;
            calm();
        }
    }
}
