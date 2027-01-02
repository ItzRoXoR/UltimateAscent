using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using BepInEx;
using TMPro;
using UltimateAscent.Core;
using UltimateAscent.Features;
using UnityEngine;
using UnityEngine.UI;

namespace UltimateAscent.SmokeTest;

/// <summary>
/// The kiosk's screens in each of the game's languages: the boarding pass on every ascent and on a custom run, and the
/// Custom Run screen. No words may lie on others, on a button that is not theirs, or outside their own (languages).
/// </summary>
internal sealed partial class Runner
{
    /// <summary>A text as it shows: each of its letters' places, in the units of the screen's root.</summary>
    private sealed class Words
    {
        internal TMP_Text Text;
        internal List<Rect> Letters;
        internal Rect All;

        internal string Said
        {
            get
            {
                string said = Plain(Text.text);
                return said.Length > 40 ? said.Substring(0, 40) + "..." : said;
            }
        }
    }

    private static Rect Within(Transform root, Transform part, Vector3 low, Vector3 high)
    {
        Vector3 a = root.InverseTransformPoint(part.TransformPoint(low)), b = root.InverseTransformPoint(part.TransformPoint(high));
        return Rect.MinMaxRect(Mathf.Min(a.x, b.x), Mathf.Min(a.y, b.y), Mathf.Max(a.x, b.x), Mathf.Max(a.y, b.y));
    }

    private static Rect Joined(Rect a, Rect b) => Rect.MinMaxRect(Mathf.Min(a.xMin, b.xMin), Mathf.Min(a.yMin, b.yMin), Mathf.Max(a.xMax, b.xMax), Mathf.Max(a.yMax, b.yMax));

    /// <summary>The letters themselves (their ink, without the room a font keeps above and below).</summary>
    private static Words Shown(Transform root, TMP_Text text)
    {
        if (!text.isActiveAndEnabled || text.color.a < 0.05f || text.canvasRenderer.GetInheritedAlpha() < 0.05f || text.canvasRenderer.cull)
        {
            return null;
        }
        text.ForceMeshUpdate(true);
        List<Rect> letters = new List<Rect>();
        for (int i = 0; i < text.textInfo.characterCount; i++)
        {
            TMP_CharacterInfo letter = text.textInfo.characterInfo[i];
            if (!letter.isVisible || letter.textElement == null)
            {
                continue;
            }
            UnityEngine.TextCore.GlyphMetrics ink = letter.textElement.glyph.metrics;
            float x = letter.origin + ink.horizontalBearingX * letter.scale, y = letter.baseLine + ink.horizontalBearingY * letter.scale;
            letters.Add(Within(root, text.transform, new Vector3(x, y - ink.height * letter.scale), new Vector3(x + ink.width * letter.scale, y)));
        }
        return letters.Count == 0 ? null : new Words { Text = text, Letters = letters, All = letters.Aggregate(Joined) };
    }

    /// <summary>How far two places reach into each other (the smaller way).</summary>
    private static float Into(Rect a, Rect b) => Mathf.Min(Mathf.Min(a.xMax, b.xMax) - Mathf.Max(a.xMin, b.xMin), Mathf.Min(a.yMax, b.yMax) - Mathf.Max(a.yMin, b.yMin));

    /// <summary>
    /// What is in the way of what on a screen: words on words, words on a button that is not theirs, and words that stick
    /// out of their own button (each with how far, in the screen's units).
    /// </summary>
    private static List<string> InTheWay(Transform root, float allowed = 1.5f)
    {
        List<string> found = new List<string>();
        List<Words> words = root.GetComponentsInChildren<TMP_Text>(false).Select(text => Shown(root, text)).Where(w => w != null).ToList();
        for (int i = 0; i < words.Count; i++)
        {
            for (int j = i + 1; j < words.Count; j++)
            {
                Words a = words[i], b = words[j];
                // (A shadow is the same words a little beside them.)
                if (Into(a.All, b.All) <= allowed || (a.Text.text == b.Text.text && (a.All.center - b.All.center).magnitude < 12f))
                {
                    continue;
                }
                float most = 0f;
                foreach (Rect one in a.Letters)
                {
                    foreach (Rect other in b.Letters)
                    {
                        most = Mathf.Max(most, Into(one, other));
                    }
                }
                if (most > allowed)
                {
                    found.Add($"'{a.Said}' on '{b.Said}' by {most:0.0}");
                }
            }
        }
        List<(Selectable button, CustomOptionBase row, Rect place)> buttons = new List<(Selectable, CustomOptionBase, Rect)>();
        foreach (Selectable button in root.GetComponentsInChildren<Selectable>(false))
        {
            Graphic look = button.targetGraphic;
            if (!(button.transform is RectTransform rect) || look == null || !look.isActiveAndEnabled || look.canvasRenderer.GetInheritedAlpha() < 0.05f)
            {
                continue;
            }
            Rect place = Within(root, rect, rect.rect.min, rect.rect.max);
            // (A switch's name stands beside it, in the row that is its as well.)
            CustomOptionBase row = button.GetComponentInParent<CustomOptionBase>();
            foreach ((Selectable other, CustomOptionBase its, Rect there) in buttons)
            {
                if (Into(place, there) > allowed && (row == null || row != its) && !button.transform.IsChildOf(other.transform) && !other.transform.IsChildOf(button.transform))
                {
                    found.Add($"the button {button.name} on the button {other.name} by {Into(place, there):0.0}");
                }
            }
            buttons.Add((button, row, place));
            foreach (Words each in words)
            {
                if (row != null && each.Text.transform.IsChildOf(row.transform))
                {
                    continue;
                }
                if (each.Text.transform.IsChildOf(button.transform))
                {
                    float out_ = Mathf.Max(place.xMin - each.All.xMin, each.All.xMax - place.xMax);
                    if (out_ > allowed)
                    {
                        found.Add($"'{each.Said}' sticks out of its button {button.name} by {out_:0.0}");
                    }
                }
                else if (each.Letters.Max(letter => Into(letter, place)) > allowed)
                {
                    found.Add($"'{each.Said}' on the button {button.name} by {each.Letters.Max(letter => Into(letter, place)):0.0}");
                }
            }
        }
        return found;
    }

    /// <summary>The words "langXX" of the test's words: only these languages (by the first letters of their names), else all.</summary>
    private List<LocalizedText.Language> LanguagesAsked()
    {
        List<LocalizedText.Language> all = Enum.GetValues(typeof(LocalizedText.Language)).Cast<LocalizedText.Language>().ToList();
        List<LocalizedText.Language> asked = all.Where(l => only != null && only.Any(word => word.StartsWith("lang-") && l.ToString().StartsWith(word.Substring(5), StringComparison.OrdinalIgnoreCase))).ToList();
        return asked.Count > 0 ? asked : all.OrderBy(l => l != LocalizedText.Language.Russian).ToList();
    }

    private IEnumerator KioskInEveryLanguage()
    {
        BoardingPass pass = GUIManager.instance.boardingPass;
        CustomOptionsWindow window = pass.customOptionsWindow;
        AirportCheckInKiosk kiosk = FindAnyObjectByType<AirportCheckInKiosk>();
        LocalizedText.Language languageBefore = LocalizedText.CURRENT_LANGUAGE;
        int ascentBefore = pass.ascentIndex;
        bool customBefore = RunSettings.IsCustomRun;
        bool biomesBefore = UltimateAscent.Plugin.MapBiomes.Value;
        int pickedBefore = MapPicker.Picked;
        List<string> everything = new List<string>();
        try
        {
            FakeMaxAscent.To = 8;
            // The picker at its longest: with the biomes, on another map than today's.
            UltimateAscent.Plugin.MapBiomes.Value = true;
            List<int> maps = MapPicker.Order();
            MapPicker.Picked = maps[(maps.IndexOf(MapPicker.Today) + 1) % maps.Count];
            foreach (LocalizedText.Language language in LanguagesAsked())
            {
                // As a player does it: the settings are in the pause menu, which closes the pass; then the kiosk again.
                if (pass.isOpen)
                {
                    pass.Close();
                    yield return new WaitForSecondsRealtime(0.4f);
                }
                LocalizedText.SetLanguage((int)language);
                yield return null;
                RunSettings.IsCustomRun = false;
                pass.kiosk = kiosk;
                pass.Open();
                yield return new WaitForSecondsRealtime(1.2f);
                bool pictured = language == LocalizedText.Language.Russian || language == LocalizedText.Language.English || AskedFor("langpictures");
                Dictionary<string, List<string>> wrong = new Dictionary<string, List<string>>();
                List<string> moved = new List<string>();
                void Note(string where)
                {
                    foreach (string what in InTheWay(pass.transform))
                    {
                        if (!wrong.TryGetValue(what, out List<string> places))
                        {
                            wrong[what] = places = new List<string>();
                        }
                        places.Add(where);
                    }
                }
                for (int ascent = -1; ascent <= Lvl.Last; ascent++)
                {
                    // Ascents 0-8 each as the highest unlocked, so with their reward line.
                    FakeMaxAscent.To = ascent >= 0 && ascent <= Lvl.VanillaLast ? ascent : Lvl.VanillaLast;
                    pass.ascentIndex = ascent;
                    pass.UpdateAscent();
                    yield return null;
                    Canvas.ForceUpdateCanvases();
                    Note(ascent.ToString());
                    // (As the mod noted them before it ever changed them.)
                    float wider = pass.ascentDesc.rectTransform.offsetMax.x - BoardingPassUi.textEnd.x;
                    if (wider > 0.01f || pass.ascentDesc.fontSize < BoardingPassUi.textSize - 0.01f)
                    {
                        moved.Add($"{ascent} ({wider:0} wider{(pass.ascentDesc.fontSize < BoardingPassUi.textSize - 0.01f ? $", letters {pass.ascentDesc.fontSize:0} instead of {BoardingPassUi.textSize:0}" : "")})");
                    }
                    if (pictured && (ascent == -1 || ascent == 4 || ascent == 7 || ascent >= Lvl.VanillaLast))
                    {
                        if (ascent == 8)
                        {
                            WriteBoxes(pass.transform, "pass-" + language);
                        }
                        Screenshot($"pass-{language}-{ascent}");
                        yield return new WaitForSecondsRealtime(0.4f);
                    }
                }
                Info($"the ascents' texts that had to give way in {language}", moved.Count == 0 ? "none" : string.Join(", ", moved));
                if (language == LocalizedText.Language.English)
                {
                    Check("in English every ascent's text stays as the game has it", moved.Count == 0, moved.Count == 0 ? "none moved" : string.Join(", ", moved));
                }
                if (UltimateAscent.Compat.Tfa.Present)
                {
                    // True Final Ascent's two entries, after the last ascent.
                    pass.ascentIndex = Lvl.Last;
                    pass.UpdateAscent();
                    for (int entry = 1; entry <= 2; entry++)
                    {
                        pass.incrementAscentButton.onClick.Invoke();
                        yield return new WaitForSecondsRealtime(0.5f);
                        Canvas.ForceUpdateCanvases();
                        Note($"TFA's {entry} ({pass.ascentIndex})");
                        if (pictured)
                        {
                            Screenshot($"pass-{language}-tfa{entry}");
                            yield return new WaitForSecondsRealtime(0.4f);
                        }
                    }
                }
                FakeMaxAscent.To = Lvl.VanillaLast;
                pass.ascentIndex = 0;
                pass.customRunButton.onClick.Invoke();
                yield return new WaitForSecondsRealtime(0.6f);
                Canvas.ForceUpdateCanvases();
                Note("custom");
                if (pictured)
                {
                    Screenshot($"pass-{language}-custom");
                    yield return new WaitForSecondsRealtime(0.4f);
                }
                Check($"the boarding pass in {language}: no words on others, on another's button or out of their own (Tenderfoot to 25 and a custom run)", wrong.Count == 0,
                    wrong.Count == 0 ? "none" : string.Join("; ", wrong.OrderByDescending(w => w.Value.Count).Take(14).Select(w => $"{w.Key} ({string.Join(",", w.Value)})")));
                everything.AddRange(wrong.Select(w => $"{language} | pass | {w.Key} | {string.Join(",", w.Value)}"));

                pass.customOptionsButton.onClick.Invoke();
                yield return new WaitForSecondsRealtime(1.2f);
                Canvas.ForceUpdateCanvases();
                List<string> screen = InTheWay(window.transform);
                if (pictured)
                {
                    WriteBoxes(window.transform, "customrun-" + language);
                    Screenshot($"customrun-{language}");
                    yield return new WaitForSecondsRealtime(0.4f);
                }
                AscentOption row = window.GetComponentInChildren<AscentOption>(true);
                TMPro.TMP_Text name = row != null ? row.Button.GetComponentInChildren<TMPro.TMP_Text>() : null;
                if (name != null)
                {
                    name.ForceMeshUpdate();
                    // (The width it wants is at its full size, unsqueezed.)
                    float natural = name.preferredWidth * name.fontSize / name.fontSizeMax, squeezed = 1f - name.textBounds.size.x / natural;
                    Check($"the Ascent button in {language}: its letters keep their shape and stay readable", squeezed < 0.13f && name.fontSize >= name.fontSizeMax * 0.75f,
                        $"'{name.text}' {name.fontSize:0.#} of {name.fontSizeMax:0.#} high, narrowed by {squeezed:P0}, {name.textBounds.size.x:0} of the button's {((RectTransform)row.Button.transform).rect.width:0}");
                }
                Check($"the Custom Run screen in {language}: no words on others, on another's button or out of their own", screen.Count == 0,
                    screen.Count == 0 ? "none" : string.Join("; ", screen.Take(14)));
                everything.AddRange(screen.Select(w => $"{language} | custom run screen | {w}"));
                window.closeButtonCustom.onClick.Invoke();
                yield return new WaitForSecondsRealtime(0.6f);
            }
        }
        finally
        {
            File.WriteAllLines(Path.Combine(Paths.BepInExRootPath, "UltimateAscent.SmokeTest.languages.txt"), everything);
            FakeMaxAscent.To = -1;
            UltimateAscent.Plugin.MapBiomes.Value = biomesBefore;
            MapPicker.Picked = pickedBefore;
            RunSettings.IsCustomRun = customBefore;
            LocalizedText.SetLanguage((int)languageBefore);
            pass.ascentIndex = ascentBefore;
            if (!pass.isOpen)
            {
                pass.Open();
            }
            pass.UpdateAscent();
        }
    }
}
