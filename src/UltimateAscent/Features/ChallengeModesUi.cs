using System.Linq;
using HarmonyLib;
using TMPro;
using UltimateAscent.Core;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace UltimateAscent.Features;

/// <summary>
/// The Blind Mode and Hot Mode boxes, in the boarding pass's blue header to the right of its title, one above the
/// other, in the header's own style: a white box in the shape of the pass's buttons with the pass's blue tick, the
/// name beside it in the title's white lettering, and the Custom Run screen's click and hover sounds. The host (or a
/// player alone) ticks them; the other players' passes show the host's boxes, dimmed, and cannot change them. Each row
/// takes the click over its box and name only, clear of True Final Ascent's light/dark switch at the header's right end.
/// In most of the game's languages the title is longer than "BOARDING PASS": there they come right after it, and it is made
/// a little smaller where the header has no room for both.
/// On ascent 23 and above the Hot Mode box shows ticked and cannot be changed (its name dims): that ascent's own sun
/// already does it.
/// </summary>
internal static class ChallengeModesUi
{
    /// <summary>Where the boxes sit on the pass (fractions of its card): its header, between the title and the dashed line.</summary>
    private static readonly Vector2 HeaderMin = new Vector2(0.40f, 0.80f);
    private static readonly Vector2 HeaderMax = new Vector2(0.665f, 0.965f);

    /// <summary>Where their room ends with True Final Ascent, whose light/dark switch is before the dashed line.</summary>
    private const float HeaderEndWithTfa = 0.587f;

    private const float LabelSize = 25f;
    private const float BoxSize = 28f;
    private const float BoxGap = 12f;

    /// <summary>The room kept between the title and the boxes, and the smallest the title and the boxes' names are made for it.</summary>
    private const float TitleGap = 20f;
    private const float Smallest = 0.7f;

    private static TMP_Text header;
    private static float headerSize;

    private static GameObject boxes;
    private static Toggle blind;
    private static Toggle hot;
    private static TMP_Text blindLabel;
    private static Image blindBox;
    private static TMP_Text hotLabel;
    private static Image hotBox;
    private static BoardingPass shownOn;
    private static float nextFollow;
    private static SFX_Instance clickSound;
    private static SFX_Instance hoverSound;

    internal static bool Shown => boxes != null && boxes.activeInHierarchy;

    internal static Toggle BlindBox => blind;

    internal static Toggle HotBox => hot;

    private static bool Russian => LocalizedText.CURRENT_LANGUAGE == LocalizedText.Language.Russian;

    [HarmonyPatch(typeof(BoardingPass), nameof(BoardingPass.UpdateAscent))]
    private static class Refresh
    {
        private static void Postfix(BoardingPass __instance)
        {
            if (boxes == null)
            {
                boxes = Make(__instance);
            }
            if (boxes != null)
            {
                SetOut();
            }
            Show(__instance);
        }
    }

    /// <summary>The boxes' names in the game's language, and the boxes clear of the header's title (both may have changed since the pass was last open).</summary>
    private static void SetOut()
    {
        blindLabel.text = Russian ? "СЛЕПОЙ РЕЖИМ" : "BLIND MODE";
        hotLabel.text = Russian ? "ЖАРКИЙ РЕЖИМ" : "HOT MODE";
        blindLabel.fontSize = hotLabel.fontSize = LabelSize;
        RectTransform place = (RectTransform)boxes.transform, card = (RectTransform)place.parent;
        float At(float part) => Mathf.Lerp(card.rect.xMin, card.rect.xMax, part);
        float right = At(Compat.Tfa.Present ? HeaderEndWithTfa : HeaderMax.x);
        float names = Mathf.Max(blindLabel.preferredWidth, hotLabel.preferredWidth), needed = BoxSize + BoxGap + names;
        SizeHeader(1f);
        Rect title = BoardingPassUi.TextArea(header, card);
        float titleEnd = right - needed - TitleGap;
        if (title.width > 0f && title.xMax > titleEnd)
        {
            SizeHeader(Mathf.Max(Smallest, (titleEnd - title.xMin) / title.width));
            title = BoardingPassUi.TextArea(header, card);
        }
        float left = Mathf.Max(At(HeaderMin.x), title.xMax + TitleGap);
        if (left + needed > right)
        {
            blindLabel.fontSize = hotLabel.fontSize = LabelSize * Mathf.Max(Smallest, (right - left - BoxSize - BoxGap) / names);
        }
        place.offsetMin = new Vector2(left - At(HeaderMin.x), 0f);
        place.offsetMax = new Vector2(right - At(HeaderMax.x), 0f);
    }

    /// <summary>The title in so much of its own size (the game fits it into its place by itself, up to that size).</summary>
    private static void SizeHeader(float part)
    {
        if (header.enableAutoSizing)
        {
            header.fontSizeMax = headerSize * part;
        }
        else
        {
            header.fontSize = headerSize * part;
        }
    }

    private static void Show(BoardingPass pass)
    {
        if (boxes == null)
        {
            return;
        }
        shownOn = pass;
        boxes.SetActive(ChallengeModes.Offered);
        bool fromHost = ChallengeModes.FromHost;
        blind.interactable = !fromHost;
        blind.SetIsOnWithoutNotify(ChallengeModes.Blind);
        Dim(blindLabel, blindBox, fromHost);
        bool byAscent = ChallengeModes.SunByAscent(CustomRunAscent.OnPass(pass));
        hot.interactable = !byAscent && !fromHost;
        hot.SetIsOnWithoutNotify(byAscent || ChallengeModes.Hot);
        Dim(hotLabel, hotBox, byAscent || fromHost);
    }

    private static void Dim(TMP_Text label, Image box, bool fixedBox)
    {
        label.alpha = fixedBox ? 0.55f : 1f;
        box.color = new Color(1f, 1f, 1f, fixedBox ? 0.7f : 1f);
    }

    /// <summary>While the pass is open, its boxes follow the host's (a host who ticks one, or a new host).</summary>
    internal static void Follow()
    {
        if (!Shown || shownOn == null || Time.unscaledTime < nextFollow)
        {
            return;
        }
        nextFollow = Time.unscaledTime + 0.25f;
        Show(shownOn);
    }

    private static GameObject Make(BoardingPass pass)
    {
        CustomOptionToggle template = pass.customOptionsWindow != null ? pass.customOptionsWindow.GetComponentsInChildren<CustomOptionToggle>(true).FirstOrDefault(t => t.toggle != null) : null;
        RectTransform passCard = Card(pass);
        Image buttonLook = pass.incrementAscentButton != null ? pass.incrementAscentButton.image : null;
        Image tickLook = template != null ? template.toggle.graphic as Image : null;
        TMP_Text title = HeaderTitle(pass, passCard);
        if (passCard == null || buttonLook == null || tickLook == null || title == null)
        {
            Plugin.Log.LogWarning($"Challenge modes: the boarding pass has no place for their boxes (card {passCard != null}, button {buttonLook != null}, tick {tickLook != null}, title {title != null}).");
            return null;
        }
        clickSound = template.sfxClick;
        hoverSound = template.sfxHover;
        header = title;
        headerSize = title.enableAutoSizing ? title.fontSizeMax : title.fontSize;
        GameObject holder = new GameObject("UltimateAscentChallenges", typeof(RectTransform));
        RectTransform rect = (RectTransform)holder.transform;
        rect.SetParent(passCard, false);
        rect.anchorMin = HeaderMin;
        rect.anchorMax = HeaderMax;
        rect.offsetMin = rect.offsetMax = Vector2.zero;
        VerticalLayoutGroup rows = holder.AddComponent<VerticalLayoutGroup>();
        rows.childAlignment = TextAnchor.MiddleLeft;
        rows.spacing = 4f;
        rows.childControlWidth = true;
        rows.childControlHeight = true;
        // Each row only as wide as its box and name: the header's right end is where True Final Ascent puts its
        // light/dark switch, which a row reaching across would cover and take the click from.
        rows.childForceExpandWidth = false;
        rows.childForceExpandHeight = true;
        blind = Box(holder.transform, buttonLook, tickLook, title, pass.ascentTitle.color, "Blind Mode", on => ChallengeModes.Blind = on, out blindLabel, out blindBox);
        hot = Box(holder.transform, buttonLook, tickLook, title, pass.ascentTitle.color, "Hot Mode", on => ChallengeModes.Hot = on, out hotLabel, out hotBox);
        return holder;
    }

    /// <summary>The boarding pass's card: the child of the window that holds its ascent title.</summary>
    private static RectTransform Card(BoardingPass pass)
    {
        Transform part = pass.ascentTitle != null ? pass.ascentTitle.transform : null;
        while (part != null && part.parent != null && part.parent != pass.transform)
        {
            part = part.parent;
        }
        return part as RectTransform;
    }

    /// <summary>
    /// The header's title: the game's own "BOARDING PASS", whatever the language (else the white lettering highest up on the
    /// pass; the empty text of True Final Ascent's light/dark switch is even higher).
    /// </summary>
    private static TMP_Text HeaderTitle(BoardingPass pass, RectTransform passCard)
    {
        if (passCard == null)
        {
            return null;
        }
        return passCard.GetComponentsInChildren<LocalizedText>(true).FirstOrDefault(t => t.index == "BOARDINGPASS")?.GetComponent<TMP_Text>()
            ?? passCard.GetComponentsInChildren<TMP_Text>(true)
                .Where(t => t.color.r > 0.9f && t.color.g > 0.9f && t.color.b > 0.9f && t != pass.ascentTitle && !string.IsNullOrEmpty(t.text))
                .OrderByDescending(t => t.rectTransform.position.y)
                .FirstOrDefault();
    }

    private static Toggle Box(Transform parent, Image buttonLook, Image tickLook, TMP_Text title, Color blue, string mode, System.Action<bool> changed, out TMP_Text label, out Image box)
    {
        GameObject row = new GameObject("UltimateAscent " + mode, typeof(RectTransform));
        row.transform.SetParent(parent, false);
        // The whole row (its box and its name) takes the click, not only the box.
        Image hit = row.AddComponent<Image>();
        hit.color = Color.clear;
        HorizontalLayoutGroup line = row.AddComponent<HorizontalLayoutGroup>();
        line.childAlignment = TextAnchor.MiddleLeft;
        line.spacing = BoxGap;
        line.childControlWidth = true;
        line.childControlHeight = true;
        line.childForceExpandWidth = false;
        line.childForceExpandHeight = false;

        GameObject frame = new GameObject("Box", typeof(RectTransform));
        frame.transform.SetParent(row.transform, false);
        box = frame.AddComponent<Image>();
        box.sprite = buttonLook.sprite;
        box.type = buttonLook.type;
        box.pixelsPerUnitMultiplier = buttonLook.pixelsPerUnitMultiplier;
        box.color = Color.white;
        LayoutElement boxSize = frame.AddComponent<LayoutElement>();
        boxSize.preferredWidth = boxSize.minWidth = BoxSize;
        boxSize.preferredHeight = boxSize.minHeight = BoxSize;

        GameObject mark = new GameObject("Tick", typeof(RectTransform));
        mark.transform.SetParent(frame.transform, false);
        Image tick = mark.AddComponent<Image>();
        tick.sprite = tickLook.sprite;
        tick.preserveAspect = true;
        tick.color = blue;
        tick.raycastTarget = false;
        RectTransform tickRect = (RectTransform)mark.transform;
        tickRect.anchorMin = Vector2.zero;
        tickRect.anchorMax = Vector2.one;
        tickRect.offsetMin = new Vector2(4f, 4f);
        tickRect.offsetMax = new Vector2(-4f, -4f);

        GameObject words = new GameObject("Label", typeof(RectTransform));
        words.transform.SetParent(row.transform, false);
        TextMeshProUGUI name = words.AddComponent<TextMeshProUGUI>();
        name.font = title.font;
        name.fontSharedMaterial = title.fontSharedMaterial;
        name.color = Color.white;
        name.fontSize = LabelSize;
        name.enableWordWrapping = false;
        name.alignment = TextAlignmentOptions.MidlineLeft;
        name.raycastTarget = false;
        label = name;

        Toggle toggle = row.AddComponent<Toggle>();
        toggle.targetGraphic = box;
        toggle.graphic = tick;
        ColorBlock colours = toggle.colors;
        colours.normalColor = Color.white;
        colours.highlightedColor = new Color(0.86f, 0.9f, 1f, 1f);
        colours.pressedColor = new Color(0.7f, 0.78f, 1f, 1f);
        colours.selectedColor = Color.white;
        colours.disabledColor = Color.white;
        toggle.colors = colours;
        toggle.onValueChanged.AddListener(on =>
        {
            Play(clickSound, row.transform);
            changed(on);
        });
        row.AddComponent<HoverSound>();
        return toggle;
    }

    private static void Play(SFX_Instance sound, Transform at)
    {
        if (sound != null && SFX_Player.instance != null)
        {
            SFX_Player.instance.PlaySFX(sound, at.position);
        }
    }

    /// <summary>The Custom Run screen's hover sound on the boxes.</summary>
    private sealed class HoverSound : MonoBehaviour, IPointerEnterHandler
    {
        public void OnPointerEnter(PointerEventData eventData)
        {
            Selectable box = GetComponent<Selectable>();
            if (box != null && box.interactable)
            {
                Play(hoverSound, transform);
            }
        }
    }
}
