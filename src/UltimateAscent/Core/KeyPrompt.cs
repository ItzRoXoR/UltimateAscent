using System;
using TMPro;
using UltimateAscent.Features;
using UnityEngine;
using Object = UnityEngine.Object;

namespace UltimateAscent.Core;

/// <summary>
/// A prompt on the screen for a key of the mod's own: a copy of one of the game's rows, with the key's picture and words
/// of its own, put right before another of them.
/// </summary>
internal sealed class KeyPrompt
{
    private readonly OwnKeys.OwnKey key;
    private readonly Func<GUIManager, (GameObject row, TextMeshProUGUI words, GameObject before)> original;

    private GameObject made;
    private TextMeshProUGUI words;

    internal KeyPrompt(OwnKeys.OwnKey key, Func<GUIManager, (GameObject row, TextMeshProUGUI words, GameObject before)> original)
    {
        this.key = key;
        this.original = original;
    }

    /// <summary>On the screen right now.</summary>
    internal bool Shown => made != null && made.activeInHierarchy;

    internal string Words => Shown ? words.text : null;

    /// <summary>Shown with these words; none, or without a key (the player has cleared it): hidden.</summary>
    internal void Show(string text)
    {
        if (key.Path.Length == 0)
        {
            text = null;
        }
        // Made when first needed, and again in the next scene: the game's own rows go with theirs.
        if (made == null && (text == null || !Make()))
        {
            return;
        }
        if (made.activeSelf != (text != null))
        {
            made.SetActive(text != null);
        }
        if (text != null && words.text != text)
        {
            words.text = text;
        }
    }

    private bool Make()
    {
        GUIManager gui = GUIManager.instance;
        if (gui == null)
        {
            return false;
        }
        (GameObject row, TextMeshProUGUI rowWords, GameObject before) = original(gui);
        int at = row != null && before != null ? Array.IndexOf(row.GetComponentsInChildren<TextMeshProUGUI>(true), rowWords) : -1;
        if (at < 0)
        {
            return false;
        }
        made = Object.Instantiate(row, row.transform.parent);
        made.name = "KeyPrompt " + key.Name;
        made.transform.SetSiblingIndex(before.transform.GetSiblingIndex());
        words = made.GetComponentsInChildren<TextMeshProUGUI>(true)[at];
        // (The row's own words would come back whenever it is shown or the language changes.)
        if (words.TryGetComponent(out LocalizedText rowsOwn))
        {
            rowsOwn.autoSet = false;
        }
        InputIcon icon = made.GetComponentInChildren<InputIcon>(true);
        if (icon != null)
        {
            // (Whatever hides the row's own.)
            icon.disableIfKeyboard = icon.disableIfController = icon.disableIfDirectInventorySelectOnController = icon.enableIfDirectInventorySelectOnController = false;
            if (icon.hold != null)
            {
                icon.hold.SetActive(false);
            }
            key.ShowOn(icon);
        }
        return true;
    }
}
