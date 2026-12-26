using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using UltimateAscent.Core;
using UltimateAscent.Features;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using Zorro.Settings;

namespace UltimateAscent.SmokeTest;

/// <summary>
/// The Brightness Boost (brightness, only when asked): what the game itself does to the picture's colours, how dark and how bright the picture is
/// without and with the boost by day and at night (and in the parts asked for: part1 ...), the slider in the game's own settings, used
/// during a climb; and other ways of brightening (brightways) for the eye to choose from.
/// </summary>
internal sealed partial class Runner
{
    /// <summary>A picture's tones: how bright (0-255) the darkest tenth, quarter, half, three quarters and the brightest hundredth are at most.</summary>
    private static int[] Tones(Color32[] dots)
    {
        int[] many = new int[256];
        foreach (Color32 dot in dots)
        {
            many[(dot.r * 54 + dot.g * 183 + dot.b * 19) >> 8]++;
        }
        int[] tones = new int[5];
        float[] shares = { 0.1f, 0.25f, 0.5f, 0.75f, 0.99f };
        long sum = 0;
        for (int tone = 0, next = 0; tone < 256 && next < 5; tone++)
        {
            sum += many[tone];
            while (next < 5 && sum >= shares[next] * dots.Length)
            {
                tones[next++] = tone;
            }
        }
        return tones;
    }

    private IEnumerator BrightnessCheck()
    {
        Character local = Local;
        Protect(true);
        HeldWeather.Hold(true);
        int was = UltimateAscent.Plugin.BrightnessBoost.Value;
        float hour = DayNightManager.instance.timeOfDay, held = 12f;
        bool going = true;
        IEnumerator HoldTime()
        {
            while (going)
            {
                DayNightManager.instance.timeOfDay = held;
                yield return null;
            }
        }
        StartCoroutine(HoldTime());
        Harmony keys = new Harmony("UltimateAscent.SmokeTest.brightness");
        keys.Patch(AccessTools.Method(typeof(CharacterInput), "Sample"), postfix: new HarmonyMethod(typeof(Runner), nameof(StillMouse)));
        try
        {
            WhatColoursThePicture();
            List<int> parts = new List<int> { 0 };
            parts.AddRange(Enumerable.Range(1, 6).Where(p => AskedFor("part" + p)));
            foreach (int part in parts)
            {
                if (part > 0)
                {
                    MapHandler.JumpToSegment((Segment)part);
                    yield return new WaitForSeconds(9f);
                    yield return UntilUp(local);
                    Protect(true);
                }
                string place = Map.CurrentPlace.ToString();
                foreach ((string when, float time) in new[] { ("day", 12f), ("night", 1f) })
                {
                    held = time;
                    UltimateAscent.Plugin.BrightnessBoost.Value = 0;
                    yield return new WaitForSeconds(3f);
                    Dictionary<int, int[]> seen = new Dictionary<int, int[]>();
                    Color32 bar = default, barThen = default;
                    foreach (int boost in new[] { 0, 25, 50, 100 })
                    {
                        UltimateAscent.Plugin.BrightnessBoost.Value = boost;
                        yield return null;
                        yield return null;
                        yield return null;
                        Color32[] picture = null;
                        yield return Shoot(p => picture = p);
                        seen[boost] = Tones(picture);
                        Color32 now = picture[OnTheBar()];
                        if (boost == 0)
                        {
                            bar = now;
                        }
                        barThen = now;
                        SavePicture($"bright-{place}-{when}-{boost}", picture);
                    }
                    Info($"the picture's tones ({place}, {when})", string.Join("; ", seen.Select(s => $"boost {s.Key}: {string.Join("/", s.Value)}")) + "  (darkest tenth/quarter/half/three quarters/brightest hundredth, of 255)");
                    Check($"the boost makes the dark tones brighter, step by step, and burns nothing out ({place}, {when})",
                        seen[25][2] > seen[0][2] && seen[50][2] > seen[25][2] && seen[100][2] > seen[50][2] && seen[100][1] > seen[0][1] && (seen[0][4] > 252 || seen[100][4] < 253),
                        $"the middle tone {seen[0][2]} -> {seen[25][2]} -> {seen[50][2]} -> {seen[100][2]}, the darkest tenth {seen[0][0]} -> {seen[100][0]}, the brightest hundredth {seen[0][4]} -> {seen[100][4]}");
                    Check($"the bars stay as they are ({place}, {when})", Mathf.Abs(bar.r - barThen.r) <= 10 && Mathf.Abs(bar.g - barThen.g) <= 10 && Mathf.Abs(bar.b - barThen.b) <= 10, $"the stamina bar {bar} -> {barThen}");
                    if (AskedFor("brightways"))
                    {
                        float power = Brightness.Power, together = Brightness.Together;
                        foreach ((float p, float t) in new[] { (1.6f, 0.5f), (1.9f, 0.5f), (2.2f, 0f), (2.2f, 1f), (2.6f, 0.5f), (3f, 0.5f) })
                        {
                            Brightness.Power = p;
                            Brightness.Together = t;
                            Brightness.Forget();
                            yield return null;
                            yield return null;
                            yield return null;
                            Color32[] picture = null;
                            yield return Shoot(s => picture = s);
                            SavePicture($"brightway-{place}-{when}-{p * 10f:0}-{t * 10f:0}", picture);
                        }
                        Brightness.Power = power;
                        Brightness.Together = together;
                        Brightness.Forget();
                    }
                }
                held = 12f;
            }
            UltimateAscent.Plugin.BrightnessBoost.Value = 0;
            yield return null;
            yield return null;
            Volume mine = Resources.FindObjectsOfTypeAll<Volume>().FirstOrDefault(v => v.name == "UltimateAscentBrightness");
            Check("at 0 the boost adds nothing to the picture", Brightness.Shown == 0f && mine != null && !mine.isActiveAndEnabled, $"shown {Brightness.Shown}, {(mine == null ? "no volume" : mine.isActiveAndEnabled ? "its volume on" : "its volume off")}");
            yield return BrightnessSlider();
        }
        finally
        {
            keys.UnpatchSelf();
            going = false;
            DayNightManager.instance.timeOfDay = hour;
            UltimateAscent.Plugin.BrightnessBoost.Value = was;
        }
    }

    /// <summary>A dot in the left of the stamina bar, which is full.</summary>
    private int OnTheBar()
    {
        StaminaBar bar = GUIManager.instance.bar;
        Vector3[] corners = new Vector3[4];
        bar.staminaBar.GetWorldCorners(corners);
        Vector3 at = Vector3.Lerp(Vector3.Lerp(corners[0], corners[3], 0.12f), Vector3.Lerp(corners[1], corners[2], 0.12f), 0.5f);
        int x = Mathf.Clamp(Mathf.RoundToInt(at.x), 0, shotWide - 1), y = Mathf.Clamp(Mathf.RoundToInt(at.y), 0, shotHigh - 1);
        return y * shotWide + x;
    }

    /// <summary>All that colours the picture: the volumes with what they set, the cameras that ask for it, and the engine's own numbers.</summary>
    private void WhatColoursThePicture()
    {
        UniversalRenderPipelineAsset drawing = UniversalRenderPipeline.asset;
        Info("the engine's colours", $"table of {drawing.colorGradingLutSize}, {drawing.colorGradingMode}, HDR {drawing.supportsHDR} {drawing.hdrColorBufferPrecision}, render scale {drawing.renderScale} {drawing.upscalingFilter}");
        foreach (Camera camera in Camera.allCameras)
        {
            UniversalAdditionalCameraData data = camera.GetComponent<UniversalAdditionalCameraData>();
            Info($"camera {camera.name}", data == null ? "none of the engine's data" : $"{data.renderType}, post effects {data.renderPostProcessing}, volumes of layers {data.volumeLayerMask.value:X}, depth {camera.depth}, onto {(camera.targetTexture != null ? camera.targetTexture.name : "the screen")}");
        }
        foreach (Volume volume in Resources.FindObjectsOfTypeAll<Volume>().Where(v => v != null && v.gameObject.scene.IsValid()))
        {
            VolumeProfile profile = volume.sharedProfile;
            string sets = profile == null ? "no profile" : string.Join(", ", profile.components.Where(c => c != null && c.active).Select(c => c.GetType().Name
                + (c is Tonemapping || c is ColorAdjustments || c is ColorLookup || c is ColorCurves || c is LiftGammaGain ? "(" + string.Join(" ", c.parameters.Where(p => p.overrideState).Select(p => p.ToString())) + ")" : "")));
            Info($"volume {volume.name}", $"layer {volume.gameObject.layer}, {(volume.isGlobal ? "everywhere" : "in its place")}, priority {volume.priority}, weight {volume.weight:0.##}, {(volume.isActiveAndEnabled ? "on" : "off")}: {sets}");
        }
    }

    /// <summary>The slider among the game's Graphics settings, moved during a climb with the mod's settings locked as they are for players.</summary>
    private IEnumerator BrightnessSlider()
    {
        ConfigLock.Enforced = true;
        GameObject pause = GUIManager.instance.pauseMenu;
        pause.SetActive(true);
        try
        {
            yield return new WaitForSecondsRealtime(0.5f);
            GUIManager.instance.pauseMenuMainPage.m_settingsButton.onClick.Invoke();
            yield return new WaitForSecondsRealtime(0.5f);
            SettingsTABS tabs = pause.GetComponentInChildren<SettingsTABS>(false);
            SettingsTABSButton graphics = tabs != null ? tabs.GetComponentsInChildren<SettingsTABSButton>(true).FirstOrDefault(b => b.category == SettingsCategory.Graphics) : null;
            if (graphics == null)
            {
                Fail("the game's Graphics settings in the pause menu", $"tabs {tabs != null}");
                yield break;
            }
            tabs.Select(graphics);
            yield return new WaitForSecondsRealtime(1.5f);
            SettingsUICell[] rows = tabs.SettingsMenu.GetComponentsInChildren<SettingsUICell>(false);
            SettingsUICell row = rows.FirstOrDefault(r => r.localizedText.index == Brightness.NameKey);
            Zorro.Settings.UI.FloatSettingUI control = row != null ? row.GetComponentInChildren<Zorro.Settings.UI.FloatSettingUI>(true) : null;
            if (control == null)
            {
                Fail("the Brightness Boost among the game's Graphics settings", string.Join(", ", rows.Select(r => r.m_text.text)));
                yield break;
            }
            Screenshot("bright-menu-0");
            yield return new WaitForSecondsRealtime(0.3f);
            control.slider.value = 0.6f;
            yield return null;
            yield return null;
            float shown = Brightness.Shown;
            string says = control.inputField.text;
            Screenshot("bright-menu-60");
            yield return new WaitForSecondsRealtime(0.8f);
            int kept = UltimateAscent.Plugin.BrightnessBoost.Value;
            ConfigLock.Enforced = true;
            Check("the game's Graphics settings have a slider for it that works during a climb: the picture changes at once, and the mod's setting keeps it",
                ConfigLock.Locked && Mathf.Abs(shown - 0.6f) < 0.001f && kept == 60 && says == "60%",
                $"called '{row.m_text.text}', {Array.IndexOf(rows, row) + 1} of {rows.Length} rows; the picture had {shown:P0} two frames later, it says {says}, the setting is {kept}");
            UltimateAscent.Plugin.BrightnessBoost.Value = 20;
            yield return null;
            yield return null;
            Check("and the other way round: the setting changed moves the slider", Mathf.Abs(((FloatSetting)Brightness.InTheMenu).Value - 0.2f) < 0.001f && Mathf.Abs(Brightness.Shown - 0.2f) < 0.001f,
                $"the slider {((FloatSetting)Brightness.InTheMenu).Value:P0}, the picture {Brightness.Shown:P0}");
        }
        finally
        {
            pause.SetActive(false);
            ConfigLock.Enforced = false;
        }
        yield return null;
    }
}
