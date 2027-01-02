using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using BepInEx;
using HarmonyLib;
using TMPro;
using UltimateAscent.Features;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;
using UnityEngine.UI;
using Zorro.ControllerSupport;
using Zorro.Core;

namespace UltimateAscent.SmokeTest;

/// <summary>The mod's own keys on the game's Controls page, changed there as a player does it (ownkeys).</summary>
internal sealed partial class Runner
{
    /// <summary>Every part of a screen with its place in dots from the bottom left, its texts and what lays it out.</summary>
    private static void WriteBoxes(Transform root, string file)
    {
        List<string> lines = new List<string>();
        Vector3[] corners = new Vector3[4];
        void Walk(Transform part, int depth)
        {
            string at = "";
            if (part is RectTransform rect)
            {
                Rect box = Dots(rect, corners);
                at = $" [{box.xMin:0},{box.yMin:0} {box.width:0}x{box.height:0}] size {rect.rect.width:0.#}x{rect.rect.height:0.#} at {rect.anchoredPosition.x:0.#},{rect.anchoredPosition.y:0.#}";
            }
            string shows = string.Join(", ", part.GetComponents<Component>().Where(c => c != null && !(c is Transform) && !(c is CanvasRenderer)).Select(c =>
                c is TMP_Text text ? $"Text('{text.text}' {text.fontSize:0.#}{(text.enableAutoSizing ? $" auto {text.fontSizeMin:0.#}-{text.fontSizeMax:0.#}" : "")} wants {text.preferredWidth:0.#}x{text.preferredHeight:0.#} {text.overflowMode}/{text.textWrappingMode})"
                : c is LocalizedText localized ? $"LocalizedText({localized.index})"
                : c is GridLayoutGroup grid ? $"Grid({grid.startAxis} {grid.constraint} {grid.constraintCount} cell {grid.cellSize} gap {grid.spacing} pad {grid.padding})"
                : c is HorizontalOrVerticalLayoutGroup group ? $"{c.GetType().Name}(gap {group.spacing} pad {group.padding} control {group.childControlWidth}/{group.childControlHeight} expand {group.childForceExpandWidth}/{group.childForceExpandHeight} {group.childAlignment})"
                : c is LayoutElement element ? $"LayoutElement(ignore {element.ignoreLayout} min {element.minWidth}x{element.minHeight} pref {element.preferredWidth}x{element.preferredHeight})"
                : c is ContentSizeFitter fitter ? $"Fitter({fitter.horizontalFit}/{fitter.verticalFit})"
                : c is PauseMenuRebindButton row ? $"RebindButton({row.inputActionName})"
                : c is InputIcon icon ? $"InputIcon({icon.action})"
                : c is CustomOptionToggle toggle ? $"Toggle({toggle.settingType})"
                : c.GetType().Name));
            lines.Add(new string('.', depth) + part.name + (part.gameObject.activeSelf ? "" : " (off)") + at + ": " + shows);
            foreach (Transform child in part)
            {
                Walk(child, depth + 1);
            }
        }
        Walk(root, 0);
        File.WriteAllLines(Path.Combine(Paths.BepInExRootPath, "UltimateAscent.SmokeTest." + file + ".txt"), lines);
    }

    /// <summary>Where a piece of the screen is, in dots from the bottom left.</summary>
    private static Rect Dots(RectTransform rect, Vector3[] corners = null)
    {
        corners ??= new Vector3[4];
        rect.GetWorldCorners(corners);
        Canvas canvas = rect.GetComponentInParent<Canvas>(true);
        canvas = canvas != null ? canvas.rootCanvas : null;
        Camera eye = canvas == null || canvas.renderMode == RenderMode.ScreenSpaceOverlay ? null : canvas.worldCamera;
        Vector2 low = RectTransformUtility.WorldToScreenPoint(eye, corners[0]), high = RectTransformUtility.WorldToScreenPoint(eye, corners[2]);
        return Rect.MinMaxRect(Mathf.Min(low.x, high.x), Mathf.Min(low.y, high.y), Mathf.Max(low.x, high.x), Mathf.Max(low.y, high.y));
    }

    /// <summary>While a check changes keys, the game's own changed ones are not written: they are the player's, whatever profile the game runs with.</summary>
    [HarmonyPatch(typeof(Rebinding), nameof(Rebinding.SaveRebindingsToFile))]
    internal static class RebindsNotWritten
    {
        internal static bool On;

        [HarmonyPriority(Priority.First)]
        private static bool Prefix() => !On;
    }

    /// <summary>The game's Controls page as a player opens it: the pause menu, then its button.</summary>
    private IEnumerator OpenControls(List<PauseMenuControlsPage> opened)
    {
        GUIManager gui = GUIManager.instance;
        gui.pauseMenu.SetActive(true);
        yield return new WaitForSecondsRealtime(0.4f);
        gui.pauseMenuMainPage.m_controllsButton.onClick.Invoke();
        yield return new WaitForSecondsRealtime(0.8f);
        opened.Add(gui.pauseMenu.GetComponentInChildren<PauseMenuControlsPage>(false));
    }

    private static PauseMenuRebindButton RowOf(PauseMenuControlsPage page, string action) =>
        page.GetComponentsInChildren<PauseMenuRebindButton>(false).FirstOrDefault(row => row.inputActionName == action);

    private static string LabelOf(PauseMenuRebindButton row) => Plain(row.inputDescriptionText.tmp.text);

    private static string PictureOn(PauseMenuRebindButton row) => row.GetComponentInChildren<InputIcon>(true).GetComponent<TMP_Text>().text;

    private static string PictureOf(string path) => SingletonAsset<InputSpriteData>.Instance.GetSpriteTagFromInputPathKeyboard(path);

    /// <summary>A row clicked with the mouse, and then the key pressed (or the mouse button) that the game waits for.</summary>
    private IEnumerator ChangeKey(PauseMenuRebindButton row, Key key, MouseButton? button = null, List<string> asked = null)
    {
        ClickOn((RectTransform)row.rebindButton.transform);
        yield return new WaitForSecondsRealtime(0.4f);
        PauseMenuRebindKeyPage waiting = GUIManager.instance.pauseMenu.GetComponentInChildren<PauseMenuRebindKeyPage>(false);
        asked?.Add(waiting != null ? Plain(waiting.promptText.text) : "nothing");
        if (button != null)
        {
            Mouse mouse = Mouse.current;
            Vector2 at = mouse.position.ReadValue();
            InputSystem.QueueStateEvent(mouse, new MouseState { position = at }.WithButton(button.Value));
            yield return null;
            yield return null;
            InputSystem.QueueStateEvent(mouse, new MouseState { position = at });
            yield return null;
        }
        else
        {
            yield return Tap(key);
        }
        yield return new WaitForSecondsRealtime(0.5f);
    }

    private IEnumerator OwnKeysPage()
    {
        GUIManager gui = GUIManager.instance;
        if (gui.boardingPass.isOpen)
        {
            gui.boardingPass.Close();
            yield return new WaitForSecondsRealtime(0.8f);
        }
        string gamesKeys = InputSystem.actions.SaveBindingOverridesAsJson(), written = PlayerPrefs.GetString("rebinds");
        InputSettings.BackgroundBehavior background = InputSystem.settings.backgroundBehavior;
        InputSystem.settings.backgroundBehavior = InputSettings.BackgroundBehavior.IgnoreFocus;
        LocalizedText.Language language = LocalizedText.CURRENT_LANGUAGE;
        bool parachuteBefore = UltimateAscent.Plugin.ParachuteByKey.Value, carryBefore = UltimateAscent.Plugin.CarryByKey.Value;
        RebindsNotWritten.On = true;
        try
        {
            yield return OwnKeysChecks(gui);
        }
        finally
        {
            LocalizedText.SetLanguage((int)language);
            UltimateAscent.Plugin.ParachuteByKey.Value = parachuteBefore;
            UltimateAscent.Plugin.CarryByKey.Value = carryBefore;
            InputSystem.actions.RemoveAllBindingOverrides();
            if (!string.IsNullOrEmpty(gamesKeys))
            {
                InputSystem.actions.LoadBindingOverridesFromJson(gamesKeys);
            }
            RebindsNotWritten.On = false;
            InputSystem.settings.backgroundBehavior = background;
            gui.pauseMenu.SetActive(false);
        }
        Check("the player's own changed keys are as they were", PlayerPrefs.GetString("rebinds") == written && InputSystem.actions.SaveBindingOverridesAsJson() == gamesKeys, "");
        if (AskedFor("otherkeys"))
        {
            // The climb's checks of the keys go on with these.
            OwnKeys.Glider.kept.Value = "<Keyboard>/b";
            OwnKeys.Parachute.kept.Value = AskedFor("apartkeys") ? "<Keyboard>/h" : "<Keyboard>/b";
            OwnKeys.Carry.kept.Value = "<Keyboard>/j";
            Info("the climb goes on with other keys", string.Join(", ", OwnKeys.All.Select(key => $"{key.English} {key.Path}")));
        }
    }

    private IEnumerator OwnKeysChecks(GUIManager gui)
    {
        foreach (OwnKeys.OwnKey key in OwnKeys.All)
        {
            key.kept.Value = key.Usual;
        }
        UltimateAscent.Plugin.ParachuteByKey.Value = false;
        UltimateAscent.Plugin.CarryByKey.Value = true;
        List<PauseMenuControlsPage> opened = new List<PauseMenuControlsPage>();
        yield return OpenControls(opened);
        PauseMenuControlsPage page = opened[0];
        if (page == null)
        {
            Fail("the game's Controls page");
            yield break;
        }
        Canvas.ForceUpdateCanvases();
        WriteBoxes(page.transform, "controls");

        // The rows: under the game's last one of the left column, like it, each with its name and key.
        PauseMenuRebindButton last = RowOf(page, "PushToTalk");
        PauseMenuRebindButton[] rows = OwnKeys.All.Select(key => RowOf(page, key.Name)).ToArray();
        if (last == null || rows.Any(row => row == null))
        {
            Fail("the mod's four keys are on the game's Controls page", string.Join(", ", OwnKeys.All.Select((key, i) => $"{key.Name} {rows[i] != null}")));
            yield break;
        }
        Rect above = Dots((RectTransform)last.transform);
        Rect[] places = rows.Select(row => Dots((RectTransform)row.transform)).ToArray();
        // (Three under the last of the left column, the one for the time under the last of the right one: no more fit on the left.)
        PauseMenuRebindButton right = RowOf(page, "ScrollBackward");
        Rect beside = right != null ? Dots((RectTransform)right.transform) : default;
        bool Under(Rect p, Rect upper) => Mathf.Abs(p.xMin - upper.xMin) < 1f && Mathf.Abs(p.width - upper.width) < 1f && Mathf.Abs(p.height - upper.height) < 1f && p.yMin >= 0f && p.yMax <= upper.yMin + 0.5f;
        bool inPlace = Under(places[0], above) && Under(places[1], places[0]) && Under(places[2], places[1]) && Under(places[3], beside);
        string[] labels = rows.Select(LabelOf).ToArray();
        bool named = labels[0] == "OPEN GLIDER" && labels[1] == "OPEN AUTO-PARACHUTE (OFF)" && labels[2] == "PICK UP PLAYER" && labels[3] == "FAST-FORWARD TIME";
        bool pictured = Enumerable.Range(0, rows.Length).All(i => PictureOn(rows[i]) == PictureOf(OwnKeys.All[i].Usual));
        Check("the mod's four keys are rows of the game's Controls page, under its own, with their names and keys (the parachute's says it is off, as its setting is)",
            inPlace && (named || LocalizedText.CURRENT_LANGUAGE != LocalizedText.Language.English) && pictured,
            $"{string.Join(", ", labels.Select((label, i) => $"'{label}' {PictureOn(rows[i])} {Describe(places[i])}"))}, under {LabelOf(last)} {Describe(above)} and {(right != null ? LabelOf(right) : "nothing")} {Describe(beside)}; the screen {UnityEngine.Screen.width}x{UnityEngine.Screen.height}");
        Screenshot("controls");
        yield return new WaitForSecondsRealtime(0.4f);

        // T is the game's for the mouse's wheel too, and neither is marked for it: at a burning campfire it is the one, anywhere else the other. Any other key that two have is.
        PauseMenuRebindButton wheelOn = RowOf(page, "ScrollForward"), wheelBack = RowOf(page, "ScrollBackward");
        List<string> marked = page.GetComponentsInChildren<PauseMenuRebindButton>(false).Where(row => row.warning.activeSelf).Select(LabelOf).ToList();
        yield return ChangeKey(rows[3], Key.G);
        bool both = rows[3].warning.activeSelf && wheelBack != null && wheelBack.warning.activeSelf && !(wheelOn != null && wheelOn.warning.activeSelf);
        Screenshot("controls-time-on-G");
        yield return new WaitForSecondsRealtime(0.4f);
        ClickOn((RectTransform)rows[3].resetButton.transform);
        yield return new WaitForSecondsRealtime(0.3f);
        Check("T for fast-forwarding time and the game's T for the wheel are not marked, another key that two have is", marked.Count == 0 && both && OwnKeys.FastForward.Path == OwnKeys.FastForward.Usual,
            $"marked with the usual keys: {(marked.Count == 0 ? "none" : string.Join(", ", marked))}; on G: marked with '{(wheelBack != null ? LabelOf(wheelBack) : "no such row")}' {both}; back to {OwnKeys.FastForward.Path}; the wheel's other row '{(wheelOn != null ? LabelOf(wheelOn) : "none")}'");

        // One changed: a click on its row, then the key.
        List<string> asked = new List<string>();
        yield return ChangeKey(rows[0], Key.B, null, asked);
        string file = File.ReadAllText(UltimateAscent.Plugin.Instance.Config.ConfigFilePath);
        Check("a click on a row and then a key gives it that key: the row, the mod's setting and its file show it, the other rows stay",
            asked[0].Contains(labels[0]) && page.isActiveAndEnabled && OwnKeys.Glider.Path == "<Keyboard>/b" && OwnKeys.Glider.kept.Value == "<Keyboard>/b" && PictureOn(rows[0]) == PictureOf("<Keyboard>/b")
            && rows[0].inputDescriptionText.tmp.color == rows[0].overriddenTextColor && OwnKeys.Parachute.Path == OwnKeys.Parachute.Usual && PictureOn(rows[1]) == PictureOf(OwnKeys.Parachute.Usual)
            && (file.Contains("Open Glider = <Keyboard>/b") || !UltimateAscent.Plugin.Instance.Config.SaveOnConfigSet),
            $"the game asked '{asked[0]}'; now {OwnKeys.Glider.Path}, the setting {OwnKeys.Glider.kept.Value}, the picture {PictureOn(rows[0])}, in the file {file.Contains("Open Glider = <Keyboard>/b")}; back on the page {page.isActiveAndEnabled}");
        yield return ChangeKey(rows[2], Key.None, MouseButton.Back);
        Check("a mouse button will do too, a side button by its number", OwnKeys.Carry.Path == "<Mouse>/backButton" && OwnKeys.Carry.kept.Value == "<Mouse>/backButton" && PictureOn(rows[2]).Contains("M4"),
            $"{OwnKeys.Carry.Path}, shown as {PictureOn(rows[2])}");
        Screenshot("controls-side-button");
        yield return new WaitForSecondsRealtime(0.4f);
        Screenshot("controls-changed");
        yield return new WaitForSecondsRealtime(0.4f);

        // Two with the same key: a warning, unless it is the Glider's and the parachute's, or one is switched off.
        UltimateAscent.Plugin.ParachuteByKey.Value = true;
        yield return ChangeKey(rows[1], Key.B);
        bool shared = OwnKeys.Parachute.Path == "<Keyboard>/b" && !rows[0].warning.activeSelf && !rows[1].warning.activeSelf;
        string on = LabelOf(rows[1]);
        PauseMenuRebindButton interact = RowOf(page, "Interact");
        yield return ChangeKey(rows[2], Key.E);
        bool warned = rows[2].warning.activeSelf && interact.warning.activeSelf && !rows[0].warning.activeSelf;
        Screenshot("controls-warning");
        yield return new WaitForSecondsRealtime(0.4f);
        UltimateAscent.Plugin.CarryByKey.Value = false;
        InputHandler.Instance.InputSchemeChanged?.Invoke(InputHandler.GetCurrentUsedInputScheme());
        yield return null;
        bool off = !rows[2].warning.activeSelf && !interact.warning.activeSelf && (LabelOf(rows[2]).EndsWith("(OFF)") || LabelOf(rows[2]).EndsWith("(ВЫКЛ.)"));
        string offName = LabelOf(rows[2]);
        UltimateAscent.Plugin.CarryByKey.Value = true;
        InputHandler.Instance.InputSchemeChanged?.Invoke(InputHandler.GetCurrentUsedInputScheme());
        yield return null;
        Check("two actions with the same key are marked, as the game does it: not the Glider and the parachute, nor one that is switched off",
            shared && warned && off && (on == "OPEN AUTO-PARACHUTE" || LocalizedText.CURRENT_LANGUAGE != LocalizedText.Language.English),
            $"the Glider and the parachute both on B: no mark {shared} ('{on}'); picking up on E: marked with INTERACT {warned}; picking up switched off: no mark {off}, '{offName}'");

        // Back again: one, then all.
        ClickOn((RectTransform)rows[2].resetButton.transform);
        yield return new WaitForSecondsRealtime(0.3f);
        bool one = OwnKeys.Carry.Path == OwnKeys.Carry.Usual && OwnKeys.Carry.kept.Value == OwnKeys.Carry.Usual && OwnKeys.Glider.Changed && PictureOn(rows[2]) == PictureOf(OwnKeys.Carry.Usual);
        ClickOn((RectTransform)page.restoreAllButton.transform);
        yield return new WaitForSecondsRealtime(0.3f);
        bool all = OwnKeys.All.All(key => !key.Changed && key.kept.Value == key.Usual) && Enumerable.Range(0, rows.Length).All(i => PictureOn(rows[i]) == PictureOf(OwnKeys.All[i].Usual));
        Check("a row's reset button gives its key back, and Restore Defaults all of them", one && all, $"one {one}; all {all}: {string.Join(", ", OwnKeys.All.Select(key => key.Path))}");

        // Changed in the mod's settings: the page follows. What is no key is the usual one.
        OwnKeys.Glider.kept.Value = "<Keyboard>/h";
        yield return null;
        bool follows = OwnKeys.Glider.Path == "<Keyboard>/h" && PictureOn(rows[0]) == PictureOf("<Keyboard>/h");
        List<string> read = new List<string>();
        foreach ((string text, string path) in new[] { ("k", "<Keyboard>/k"), ("LeftAlt", "<Keyboard>/leftAlt"), ("<keyboard>/F4", "<Keyboard>/f4"), ("<Mouse>/middleButton", "<Mouse>/middleButton"),
            ("none", ""), ("", "<Keyboard>/c"), ("nonsense", "<Keyboard>/c"), ("<Gamepad>/buttonSouth", "<Keyboard>/c"), ("<Keyboard>/nothing", "<Keyboard>/c") })
        {
            OwnKeys.Glider.kept.Value = text;
            if (OwnKeys.Glider.Path != path)
            {
                read.Add($"'{text}': {OwnKeys.Glider.Path}");
            }
        }
        // Cleared (as ModConfig's Clear button does): no key, no mark for having the same as another without one, and the row's reset button brings it back.
        OwnKeys.Glider.kept.Value = OwnKeys.Carry.kept.Value = "None";
        yield return null;
        bool cleared = OwnKeys.Glider.Path == "" && !rows[0].warning.activeSelf && !rows[2].warning.activeSelf && PictureOn(rows[0]) == PictureOf("");
        yield return Tap(Key.C);
        ClickOn((RectTransform)rows[0].resetButton.transform);
        yield return new WaitForSecondsRealtime(0.3f);
        bool back = OwnKeys.Glider.Path == OwnKeys.Glider.Usual && OwnKeys.Glider.kept.Value == OwnKeys.Glider.Usual && OwnKeys.Carry.kept.Value == "None";
        OwnKeys.Carry.kept.Value = OwnKeys.Carry.Usual;
        Check("a key changed in the mod's settings is the page's too, also written by hand; cleared there it has none; what is no key of a keyboard or a mouse is the usual one",
            follows && read.Count == 0 && cleared && back, $"follows {follows}; read otherwise: {(read.Count == 0 ? "none" : string.Join(", ", read))}; cleared {cleared}, and put back {back}");

        // In every language: nothing on anything else.
        LocalizedText.Language language = LocalizedText.CURRENT_LANGUAGE;
        List<string> wrong = new List<string>();
        foreach (LocalizedText.Language each in LanguagesAsked())
        {
            LocalizedText.SetLanguage((int)each);
            page.gameObject.SetActive(false);
            page.gameObject.SetActive(true);
            yield return null;
            yield return null;
            Canvas.ForceUpdateCanvases();
            foreach (PauseMenuRebindButton row in rows)
            {
                // Within its own part of the row: clear of the key's picture and the buttons beside it.
                Words name = Shown(page.transform, row.inputDescriptionText.tmp), picture = Shown(page.transform, row.GetComponentInChildren<InputIcon>().GetComponent<TMP_Text>());
                if (name == null || (picture != null && Into(name.All, picture.All) > 1.5f))
                {
                    wrong.Add($"{each}: '{(name != null ? name.Said : "nothing")}' and its key's picture");
                }
            }
            string[] mine = rows.Select(LabelOf).ToArray();
            wrong.AddRange(InTheWay(page.transform).Where(what => mine.Any(label => what.Contains(label.Length > 40 ? label.Substring(0, 40) : label))).Select(what => $"{each}: {what}"));
            if (each == LocalizedText.Language.Russian)
            {
                Screenshot("controls-Russian");
                yield return new WaitForSecondsRealtime(0.4f);
            }
        }
        LocalizedText.SetLanguage((int)language);
        Check("the four rows' words are on nothing else and nothing is on them, in every language", wrong.Count == 0, wrong.Count == 0 ? "none" : string.Join("; ", wrong.Take(12)));

        // On screens of other shapes: ours are on the screen wherever the game's own are.
        CanvasScaler scaler = page.GetComponentInParent<Canvas>().rootCanvas.GetComponent<CanvasScaler>();
        Info("the page's canvas", scaler == null ? "no scaler" : $"{scaler.uiScaleMode}, {scaler.referenceResolution}, {scaler.screenMatchMode} {scaler.matchWidthOrHeight}");
        int width = UnityEngine.Screen.width, height = UnityEngine.Screen.height;
        FullScreenMode mode = UnityEngine.Screen.fullScreenMode;
        List<string> lost = new List<string>(), sizes = new List<string>();
        try
        {
            foreach ((string shape, int w, int h) in new[] { ("21:9", 1890, 810), ("32:9", 1920, 540), ("16:10", 1280, 800), ("4:3", 1280, 960), ("5:4", 1200, 960) })
            {
                UnityEngine.Screen.SetResolution(w, h, FullScreenMode.Windowed);
                yield return new WaitForSecondsRealtime(0.8f);
                Canvas.ForceUpdateCanvases();
                PauseMenuRebindButton[] games = page.GetComponentsInChildren<PauseMenuRebindButton>(false).Except(rows).ToArray();
                float lowest = games.Min(row => Dots((RectTransform)row.transform).yMin), ours = rows.Min(row => Dots((RectTransform)row.transform).yMin);
                sizes.Add($"{shape} ({UnityEngine.Screen.width}x{UnityEngine.Screen.height}): the game's lowest row at {lowest:0}, the mod's at {ours:0}");
                if (ours < 0f && lowest >= 0f)
                {
                    lost.Add(shape);
                }
                Screenshot("controls-" + shape.Replace(':', '-'));
                yield return new WaitForSecondsRealtime(0.4f);
            }
        }
        finally
        {
            UnityEngine.Screen.SetResolution(width, height, mode);
        }
        yield return new WaitForSecondsRealtime(0.8f);
        Check("the four rows are on screens of every shape", lost.Count == 0 && UnityEngine.Screen.width == width && UnityEngine.Screen.height == height, string.Join("; ", sizes));
    }
}
