using System;
using System.Globalization;
using System.Linq;
using HarmonyLib;
using TMPro;
using UltimateAscent.Core;
using UnityEngine;
using UnityEngine.UI;

namespace UltimateAscent.Features;

/// <summary>
/// The small panel at a burning campfire on which a scout chooses the time that is to come (<see cref="FastForward"/>), opened and closed with T (or the key they
/// give it, <see cref="OwnKeys"/>; Esc closes it too). The user's design (2027-01-01): a dark, see-through rectangle with a white moon for the night and a yellow
/// sun for the day at the top, a slider from 0 to 99 % of it, "Start", the percentage and "End" below that, and the button at the bottom.
/// <para>It is only on the screen of the one who opened it. It opens at the time it is (the user's, 2027-01-01; before, at what was chosen last), and goes along
/// with the clock until they choose something: else the time it opened at would soon be one that has passed, and come again only a day later. Like the mod's other
/// keys this one is for the keyboard: a gamepad has no button left for it.</para>
/// </summary>
internal static class FastForwardPanel
{
    /// <summary>The prompt for the key is there when the scout looks at the fire from so near (units), so straight (degrees).</summary>
    private const float PromptWithin = 6f, PromptAngle = 22f;

    private static readonly Color Backdrop = new Color(0.03f, 0.03f, 0.045f, 0.9f);
    private static readonly Color Moon = Color.white;
    private static readonly Color Sun = new Color(1f, 0.84f, 0.16f);
    private static readonly Color Chosen = new Color(1f, 1f, 1f, 0.1f);

    private static readonly KeyPrompt prompt = new KeyPrompt(OwnKeys.FastForward, gui => (gui.interactPromptPrimary, gui.interactPromptText, gui.interactPromptSecondary));

    private static Window window;
    private static Campfire fire;
    private static int openedAt;

    private static Slider slider;
    private static Image filled, chosen;
    private static Button moon, sun, go;
    private static TMP_Text start, end, share, goes;

    /// <summary>What the panel shows, and whether the player has chosen any of it since it opened.</summary>
    private static bool night, chose;
    private static int percent;

    private static bool Russian => LocalizedText.CURRENT_LANGUAGE == LocalizedText.Language.Russian;

    internal static bool Open => window != null && window.isOpen;

    // For the tests.
    internal static KeyPrompt Prompt => prompt;
    internal static (Button moon, Button sun, Slider slider, Button go, TMP_Text start, TMP_Text share, TMP_Text end) Parts => (moon, sun, slider, go, start, share, end);
    internal static (bool night, int percent) Choice => (night, percent);

    /// <summary>One of the game's own windows: it frees the cursor, keeps the scout still while it is open, and closes on Esc.</summary>
    private sealed class Window : MenuWindow
    {
        internal GameObject content;

        public override bool openOnStart => false;
        public override bool selectOnOpen => false;
        public override bool closeOnPause => true;
        public override bool closeOnUICancel => true;
        public override GameObject panel => content;
    }

    /// <summary>
    /// The key, read where and when the game reads its own (never while typing, in a menu or with a wheel open). T is the game's key too: in place of the
    /// mouse's wheel it lets out rope, zooms and turns pages. Once it has opened the panel it does nothing of that until it has been let go.
    /// </summary>
    [HarmonyPatch(typeof(CharacterInput), nameof(CharacterInput.Sample))]
    private static class ReadsKey
    {
        private static bool taken;

        private static void Postfix(CharacterInput __instance, bool playerMovementActive)
        {
            if (playerMovementActive && OwnKeys.FastForward.Pressed && Press(Character.localCharacter))
            {
                taken = true;
            }
            if (taken)
            {
                taken = Open || OwnKeys.FastForward.Held;
                __instance.scrollForwardWasPressed = __instance.scrollForwardIsPressed = __instance.scrollBackwardWasPressed = __instance.scrollBackwardIsPressed = false;
            }
        }
    }

    /// <summary>What they hold has a use of its own for that key.</summary>
    private static bool Scrolls(Item item) => item != null && (item.OnScrollForwardPressed != null || item.OnScrollForwardHeld != null || item.GetComponent<RopeSpool>() != null);

    private static bool Able(Character scout) => scout != null && scout.data.fullyConscious && !scout.data.isClimbingAnything && !scout.data.isCarried
        && FastForward.Allowed && !FastForward.On && Map.Ready;

    /// <summary>True if it opens the panel.</summary>
    private static bool Press(Character scout)
    {
        if (!Able(scout) || Compat.Tfa.HandsTied || Open)
        {
            return false;
        }
        Campfire burning = FastForward.FireOf(scout);
        if (burning != null)
        {
            Show(burning);
        }
        else if (FastForward.AnyFireOf(scout) != null && !Scrolls(scout.data.currentItem))
        {
            FastForward.Say(FastForward.Why.NoFire, null);
        }
        return Open;
    }

    /// <summary>Called every frame: it closes with the same key, and by itself once the scout is no longer at the fire. Until something is chosen it shows the time it is.</summary>
    internal static void Tick()
    {
        if (!Open)
        {
            return;
        }
        Character scout = Character.localCharacter;
        if (!Able(scout) || fire == null || !fire.Lit || Vector3.Distance(fire.transform.position, scout.Center) > fire.moraleBoostRadius
            || (Time.frameCount > openedAt && OwnKeys.FastForward.Pressed))
        {
            Close();
        }
        else if (!chose && FastForward.TimeOfDay != (night, percent))
        {
            ShowNow();
        }
    }

    internal static void Close()
    {
        if (Open)
        {
            window.Close();
        }
    }

    private static void Show(Campfire at)
    {
        if (window == null && !Make())
        {
            return;
        }
        fire = at;
        openedAt = Time.frameCount;
        start.text = Russian ? "Начало" : "Start";
        end.text = Russian ? "Конец" : "End";
        goes.text = Russian ? "Перемотать" : "Fast Forward";
        chose = false;
        ShowNow();
        window.Open();
    }

    private static void ShowNow()
    {
        (night, percent) = FastForward.TimeOfDay;
        slider.SetValueWithoutNotify(percent);
        Look();
    }

    private static void Choose(bool theNight)
    {
        chose |= theNight != night;
        night = theNight;
        Look();
    }

    private static void Slide(float value)
    {
        chose = true;
        percent = Mathf.Clamp(Mathf.RoundToInt(value), 0, FastForward.LastPercent);
        Look();
    }

    private static void Go()
    {
        Campfire at = fire;
        Close();
        FastForward.Request(at, night, percent);
    }

    /// <summary>The panel shows what is chosen: the moon or the sun is bright, the slider in its colour.</summary>
    private static void Look()
    {
        Shade(moon, night);
        Shade(sun, !night);
        chosen.rectTransform.anchoredPosition = ((RectTransform)(night ? moon : sun).transform).anchoredPosition;
        filled.color = night ? Moon : Sun;
        share.text = percent.ToString(CultureInfo.InvariantCulture) + "%";
    }

    private static void Shade(Button icon, bool bright)
    {
        ColorBlock colors = icon.colors;
        colors.normalColor = colors.selectedColor = new Color(1f, 1f, 1f, bright ? 1f : 0.3f);
        colors.highlightedColor = new Color(1f, 1f, 1f, bright ? 1f : 0.65f);
        colors.pressedColor = new Color(1f, 1f, 1f, 0.85f);
        icon.colors = colors;
    }

    // ------------------------------------------------------------------ the key's prompt

    /// <summary>In the place and lettering of the game's own: a burning campfire offers nothing by itself, except cooking.</summary>
    [HarmonyPatch(typeof(Interaction), nameof(Interaction.LateUpdate))]
    private static class Offers
    {
        [HarmonyPriority(Priority.Last)]
        private static void Postfix(Interaction __instance)
        {
            prompt.Show(Offered(__instance, Character.localCharacter) ? Russian ? "перемотать время" : "fast forward time" : null);
        }
    }

    private static bool Offered(Interaction interaction, Character scout)
    {
        if (scout == null || Campfire.ALL_CAMPFIRES.Count == 0 || !DeployKey.HasKey || !Able(scout) || !interaction.canInteract || MainCamera.instance == null)
        {
            return false;
        }
        Campfire near = FastForward.FireOf(scout);
        if (near == null || (interaction.currentHovered != null && !ReferenceEquals(interaction.currentHovered, near)))
        {
            return false;
        }
        Transform eye = MainCamera.instance.transform;
        Vector3 to = near.transform.position + Vector3.up * 0.4f - eye.position;
        return to.magnitude < PromptWithin && Vector3.Angle(to, eye.forward) < PromptAngle;
    }

    // ------------------------------------------------------------------ its making

    private static bool Make()
    {
        GUIManager gui = GUIManager.instance;
        if (gui == null || gui.hudCanvas == null || gui.interactPromptText == null)
        {
            return false;
        }
        GameObject holder = new GameObject("UltimateAscent Fast Forward", typeof(RectTransform)) { layer = gui.hudCanvas.gameObject.layer };
        Canvas canvas = holder.AddComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder = gui.hudCanvas.rootCanvas.sortingOrder + 1;
        // As large as the game's own things on the screen.
        CanvasScaler scaler = holder.AddComponent<CanvasScaler>(), huds = gui.hudCanvas.rootCanvas.GetComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = new Vector2(1920f, 1080f);
        scaler.screenMatchMode = CanvasScaler.ScreenMatchMode.MatchWidthOrHeight;
        scaler.matchWidthOrHeight = 0.5f;
        if (huds != null && huds.uiScaleMode == CanvasScaler.ScaleMode.ScaleWithScreenSize)
        {
            scaler.referenceResolution = huds.referenceResolution;
            scaler.screenMatchMode = huds.screenMatchMode;
            scaler.matchWidthOrHeight = huds.matchWidthOrHeight;
        }
        holder.AddComponent<GraphicRaycaster>();

        Image back = Picture("Panel", holder.transform, Vector2.zero, new Vector2(520f, 340f), Round(8f), Backdrop);
        Transform panel = back.transform;
        chosen = Picture("Chosen", panel, Vector2.zero, new Vector2(112f, 112f), Round(8f), Chosen);
        chosen.raycastTarget = false;
        moon = Press("Moon", panel, new Vector2(-72f, 92f), new Vector2(112f, 112f), Crescent(), Moon, 14f, () => Choose(true));
        sun = Press("Sun", panel, new Vector2(72f, 92f), new Vector2(112f, 112f), Sunny(), Sun, 8f, () => Choose(false));

        MakeSlider(panel, new Vector2(0f, 4f), 410f);
        start = Words("Start", panel, new Vector2(-145f, -36f), new Vector2(120f, 36f), 25f, TextAlignmentOptions.Left);
        share = Words("Percent", panel, new Vector2(0f, -36f), new Vector2(140f, 40f), 31f, TextAlignmentOptions.Center);
        end = Words("End", panel, new Vector2(145f, -36f), new Vector2(120f, 36f), 25f, TextAlignmentOptions.Right);

        go = Press("Go", panel, new Vector2(0f, -112f), new Vector2(280f, 62f), Round(8f), Color.white, 0f, Go);
        ColorBlock colors = go.colors;
        colors.normalColor = colors.selectedColor = new Color(1f, 1f, 1f, 0.16f);
        colors.highlightedColor = new Color(1f, 1f, 1f, 0.3f);
        colors.pressedColor = new Color(1f, 1f, 1f, 0.45f);
        go.colors = colors;
        goes = Words("Words", go.transform, Vector2.zero, new Vector2(270f, 50f), 30f, TextAlignmentOptions.Center);

        window = holder.AddComponent<Window>();
        window.content = back.gameObject;
        return true;
    }

    private static void MakeSlider(Transform panel, Vector2 at, float width)
    {
        const float Handle = 30f, Track = 10f;
        // (Clear, but the whole height takes a click.)
        Image row = Picture("Slider", panel, at, new Vector2(width, 44f), null, Color.clear);
        slider = row.gameObject.AddComponent<Slider>();
        Picture("Track", row.transform, Vector2.zero, new Vector2(width, Track), Round(Track / 2f), new Color(1f, 1f, 1f, 0.2f)).raycastTarget = false;
        RectTransform fillArea = Area("Fill Area", row.transform, 0f, Handle / 2f, Track);
        filled = Picture("Fill", fillArea, Vector2.zero, Vector2.zero, Round(Track / 2f), Sun);
        filled.raycastTarget = false;
        RectTransform handleArea = Area("Handle Area", row.transform, Handle / 2f, Handle / 2f, Handle);
        Image handle = Picture("Handle", handleArea, Vector2.zero, new Vector2(Handle, 0f), Round(Handle / 2f), Color.white);
        slider.fillRect = filled.rectTransform;
        slider.handleRect = handle.rectTransform;
        slider.targetGraphic = handle;
        slider.direction = Slider.Direction.LeftToRight;
        slider.minValue = 0f;
        slider.maxValue = FastForward.LastPercent;
        slider.wholeNumbers = true;
        slider.navigation = Nowhere(slider.navigation);
        slider.onValueChanged.AddListener(Slide);
    }

    private static RectTransform Area(string name, Transform parent, float left, float right, float height)
    {
        RectTransform area = (RectTransform)new GameObject(name, typeof(RectTransform)) { layer = parent.gameObject.layer }.transform;
        area.SetParent(parent, false);
        area.anchorMin = new Vector2(0f, 0.5f);
        area.anchorMax = new Vector2(1f, 0.5f);
        area.offsetMin = new Vector2(left, -height / 2f);
        area.offsetMax = new Vector2(-right, height / 2f);
        return area;
    }

    private static Navigation Nowhere(Navigation navigation)
    {
        navigation.mode = Navigation.Mode.None;
        return navigation;
    }

    private static Image Picture(string name, Transform parent, Vector2 at, Vector2 size, Sprite sprite, Color color)
    {
        GameObject made = new GameObject(name, typeof(RectTransform)) { layer = parent.gameObject.layer };
        made.transform.SetParent(parent, false);
        Image image = made.AddComponent<Image>();
        image.sprite = sprite;
        image.type = sprite != null && sprite.border != Vector4.zero ? Image.Type.Sliced : Image.Type.Simple;
        image.color = color;
        image.rectTransform.anchoredPosition = at;
        image.rectTransform.sizeDelta = size;
        return image;
    }

    /// <summary>A picture to click on, with the sounds of the game's own buttons; the picture itself may be smaller than what takes the click.</summary>
    private static Button Press(string name, Transform parent, Vector2 at, Vector2 size, Sprite sprite, Color color, float inset, UnityEngine.Events.UnityAction does)
    {
        Image area = Picture(name, parent, at, size, inset > 0f ? null : sprite, inset > 0f ? Color.clear : color);
        Image shown = inset > 0f ? Picture("Icon", area.transform, Vector2.zero, size - new Vector2(inset, inset) * 2f, sprite, color) : area;
        shown.raycastTarget = shown == area;
        Button button = area.gameObject.AddComponent<Button>();
        button.targetGraphic = shown;
        button.navigation = Nowhere(button.navigation);
        ColorBlock colors = button.colors;
        colors.colorMultiplier = 1f;
        colors.fadeDuration = 0.08f;
        button.colors = colors;
        button.onClick.AddListener(does);
        (SFX_Instance click, SFX_Instance hover) = Sounds();
        if (click != null && hover != null)
        {
            // (Its parts first: it looks for them as it wakes.)
            NicksButtonSFX sounds = area.gameObject.AddComponent<NicksButtonSFX>();
            sounds.button = button;
            sounds.sfxClick = click;
            sounds.sfxHover = hover;
        }
        return button;
    }

    private static (SFX_Instance click, SFX_Instance hover) Sounds()
    {
        GUIManager gui = GUIManager.instance;
        NicksButtonSFX theirs = gui != null && gui.pauseMenu != null ? gui.pauseMenu.GetComponentsInChildren<NicksButtonSFX>(true).FirstOrDefault(n => n.sfxClick != null && n.sfxHover != null) : null;
        return theirs != null ? (theirs.sfxClick, theirs.sfxHover) : (null, null);
    }

    private static TMP_Text Words(string name, Transform parent, Vector2 at, Vector2 size, float fontSize, TextAlignmentOptions alignment)
    {
        GameObject made = new GameObject(name, typeof(RectTransform)) { layer = parent.gameObject.layer };
        made.transform.SetParent(parent, false);
        TextMeshProUGUI words = made.AddComponent<TextMeshProUGUI>();
        words.font = GUIManager.instance.interactPromptText.font;
        words.fontSize = fontSize;
        words.alignment = alignment;
        words.color = Color.white;
        words.enableWordWrapping = false;
        words.raycastTarget = false;
        words.rectTransform.anchoredPosition = at;
        words.rectTransform.sizeDelta = size;
        return words;
    }

    // ------------------------------------------------------------------ its pictures, drawn here

    /// <summary>A shape's picture, drawn once: how far inside it each point is (in its own units, from -1 to 1 across; negative: outside).</summary>
    private static Sprite Draw(string name, int size, float border, float perUnit, Func<Vector2, float> inside)
    {
        Texture2D texture = new Texture2D(size, size, TextureFormat.RGBA32, false) { name = "UltimateAscent " + name, wrapMode = TextureWrapMode.Clamp };
        Color32[] pixels = new Color32[size * size];
        for (int y = 0; y < size; y++)
        {
            for (int x = 0; x < size; x++)
            {
                Vector2 at = new Vector2((x + 0.5f) / size * 2f - 1f, (y + 0.5f) / size * 2f - 1f);
                pixels[y * size + x] = new Color32(255, 255, 255, (byte)Mathf.RoundToInt(255f * Mathf.Clamp01(inside(at) * size / 2f + 0.5f)));
            }
        }
        texture.SetPixels32(pixels);
        texture.Apply(false, true);
        Sprite sprite = Sprite.Create(texture, new Rect(0f, 0f, size, size), new Vector2(0.5f, 0.5f), perUnit, 0, SpriteMeshType.FullRect, new Vector4(border, border, border, border));
        sprite.name = texture.name;
        return sprite;
    }

    /// <summary>A rectangle of any size with corners this round.</summary>
    private static Sprite Round(float radius)
    {
        // (Drawn at twice the size it shows.)
        int size = Mathf.RoundToInt(radius * 4f);
        return Draw("Round", size, size / 2f - 1f, 200f, at => 1f - at.magnitude);
    }

    private static Sprite Crescent() => Draw("Moon", 192, 0f, 100f, at => Mathf.Min(0.92f - at.magnitude, (at - new Vector2(0.42f, 0.24f)).magnitude - 0.74f));

    private static Sprite Sunny() => Draw("Sun", 192, 0f, 100f, at =>
    {
        // Eight rays round a disc: the nearest of them, turned to lie along x.
        float turn = Mathf.Repeat(Mathf.Atan2(at.y, at.x) * Mathf.Rad2Deg + 22.5f, 45f) - 22.5f, far = at.magnitude;
        Vector2 along = new Vector2(far * Mathf.Cos(turn * Mathf.Deg2Rad), far * Mathf.Sin(turn * Mathf.Deg2Rad));
        float ray = 0.075f - (along - new Vector2(Mathf.Clamp(along.x, 0.66f, 0.88f), 0f)).magnitude;
        return Mathf.Max(0.46f - far, ray);
    });
}
