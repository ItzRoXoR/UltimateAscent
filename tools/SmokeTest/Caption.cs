using UnityEngine;

namespace UltimateAscent.SmokeTest;

/// <summary>Words on the screen for whoever watches a test: what is being shown (at the top), and a list of what came of it so far (at the left).</summary>
internal sealed class Caption : MonoBehaviour
{
    internal string Title, Under, List;

    private GUIStyle big, small, listed;

    internal static Caption Show()
    {
        GameObject holder = new GameObject("UltimateAscentTestCaption");
        DontDestroyOnLoad(holder);
        return holder.AddComponent<Caption>();
    }

    internal void Over() => Destroy(gameObject);

    private void OnGUI()
    {
        if (big == null)
        {
            big = new GUIStyle(GUI.skin.label) { alignment = TextAnchor.MiddleCenter, fontSize = Screen.height / 16, fontStyle = FontStyle.Bold };
            small = new GUIStyle(GUI.skin.label) { alignment = TextAnchor.MiddleCenter, fontSize = Screen.height / 32 };
            listed = new GUIStyle(GUI.skin.label) { alignment = TextAnchor.UpperLeft, fontSize = Screen.height / 42 };
            big.normal.textColor = small.normal.textColor = listed.normal.textColor = Color.white;
        }
        float wide = Screen.width, high = Screen.height;
        if (!string.IsNullOrEmpty(Title))
        {
            Rect box = new Rect(wide * 0.2f, high * 0.03f, wide * 0.6f, high * 0.15f);
            Darken(box);
            GUI.Label(new Rect(box.x, box.y, box.width, box.height * 0.6f), Title, big);
            GUI.Label(new Rect(box.x, box.y + box.height * 0.56f, box.width, box.height * 0.4f), Under ?? "", small);
        }
        if (!string.IsNullOrEmpty(List))
        {
            Vector2 size = listed.CalcSize(new GUIContent(List));
            Rect box = new Rect(wide * 0.015f, high * 0.22f, size.x + high * 0.03f, size.y + high * 0.02f);
            Darken(box);
            GUI.Label(new Rect(box.x + high * 0.015f, box.y + high * 0.01f, size.x + 4f, size.y + 4f), List, listed);
        }
    }

    private static void Darken(Rect box)
    {
        Color before = GUI.color;
        GUI.color = new Color(0f, 0f, 0f, 0.62f);
        GUI.DrawTexture(box, Texture2D.whiteTexture);
        GUI.color = before;
    }
}
