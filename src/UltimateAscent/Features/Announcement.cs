using TMPro;
using UnityEngine;

namespace UltimateAscent.Features;

/// <summary>
/// The game's own announcement "THE GLOOM RISES" with other words in another colour: the same place and lettering, the same swing
/// in and wobbling letters, and the same sound or another one in its place (for a quiet line without all that see
/// <see cref="Notice"/>). Shown only on this player's screen.
/// </summary>
internal static class Announcement
{
    /// <summary>The game shows its own this long.</summary>
    private const float Seconds = 4f;

    /// <summary>
    /// The pattern, a sleeping copy of the game's. Made before the game shows its own for the first time in a climb: its sound then
    /// leaves it for good, to play on after the words are gone.
    /// </summary>
    private static GameObject pattern;
    private static GameObject shown;

    /// <summary>The last one shown, its colour, and the sound that came with it (for the tests).</summary>
    internal static string Last { get; private set; }
    internal static Color LastColour { get; private set; }
    internal static AudioSource LastSound { get; private set; }

    internal static void Reset()
    {
        pattern = null;
        shown = null;
    }

    /// <summary>To be called well before the first <see cref="Show"/>.</summary>
    internal static void Prepare()
    {
        GUIManager screen = GUIManager.instance;
        GameObject source = pattern == null && screen != null ? screen.gloomRises : null;
        if (source == null || source.activeSelf)
        {
            return;
        }
        pattern = Object.Instantiate(source, source.transform.parent, false);
        pattern.name = "UltimateAscent Announcement";
        // Our words, not their translation.
        foreach (LocalizedText translation in pattern.GetComponentsInChildren<LocalizedText>(true))
        {
            Object.DestroyImmediate(translation);
        }
        if (pattern.GetComponentInChildren<AudioSource>(true) == null && screen.lavaRises != null)
        {
            // The game has shown its own already. The lava's, which never rises here, has the same sound.
            AudioSource sound = screen.lavaRises.GetComponentInChildren<AudioSource>(true);
            if (sound != null)
            {
                Object.Instantiate(sound.gameObject, pattern.transform, false);
            }
        }
    }

    /// <summary>With a sound of its own, that is played by what plays the game's (the player's settings for that hold for it, too), at this share of its volume.</summary>
    internal static void Show(string english, string russian, Color colour, AudioClip sound = null, float volume = 1f)
    {
        string line = LocalizedText.CURRENT_LANGUAGE == LocalizedText.Language.Russian ? russian : english;
        Last = line;
        LastColour = colour;
        LastSound = null;
        Prepare();
        if (pattern == null)
        {
            Notice.Show(english, russian);
            return;
        }
        if (shown != null)
        {
            Object.Destroy(shown);
        }
        shown = Object.Instantiate(pattern, pattern.transform.parent, false);
        TMP_Text text = shown.GetComponentInChildren<TMP_Text>(true);
        text.text = line;
        text.color = colour;
        // The wobble colours the letters, too.
        Gradient plain = new Gradient();
        plain.SetKeys(new[] { new GradientColorKey(colour, 0f), new GradientColorKey(colour, 1f) }, new[] { new GradientAlphaKey(1f, 0f), new GradientAlphaKey(1f, 1f) });
        foreach (TextUmamiEffect wobble in shown.GetComponentsInChildren<TextUmamiEffect>(true))
        {
            wobble.colorGradient = plain;
        }
        LastSound = shown.GetComponentInChildren<AudioSource>(true);
        if (LastSound != null && sound != null)
        {
            LastSound.clip = sound;
            LastSound.volume *= volume;
        }
        shown.SetActive(true);
        Object.Destroy(shown, Seconds);
        if (LastSound != null)
        {
            Object.Destroy(LastSound.gameObject, (LastSound.clip != null ? LastSound.clip.length : 0f) + 1f);
        }
    }
}
