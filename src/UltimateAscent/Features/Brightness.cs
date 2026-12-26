using Unity.Mathematics;
using UltimateAscent.Core;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using Zorro.Settings;
using Object = UnityEngine.Object;

namespace UltimateAscent.Features;

/// <summary>
/// "Brightness Boost": the dark and middle tones of the picture brighter, for a monitor that shows the game too dark (PEAK has no setting for
/// that). It is the last step of the picture's colours, after all of the game's own, as if the monitor's gamma were turned up: black stays black
/// and white stays white, so nothing bright burns out, and whatever takes a scout's sight still does. The menus and the bars are drawn after
/// it and stay as they are. At 0 nothing at all is added to the picture.
/// <para>Each player's own: in the mod's settings, and as a slider among the game's own Graphics settings. It is the only one of the mod's
/// settings that can be changed during a climb too (<see cref="ConfigLock.Open"/>): only there does one see what it does.</para>
/// </summary>
internal static class Brightness
{
    /// <summary>What the slider is called, and its place in the game's texts.</summary>
    internal const string NameKey = "BRIGHTNESS BOOST";

    /// <summary>At 100 a tone (0 to 1, as the monitor gets it) becomes itself to the power of 1 / this.</summary>
    internal static float Power = 2.2f;

    /// <summary>So much of that is done to the three colours together, by the strongest of them, and they stay as deep as they were; the rest to each by itself, and they get paler.</summary>
    internal static float Together = 0.5f;

    /// <summary>The slider has been left alone for so long (s): what it says is written to the player's file.</summary>
    private const float Rest = 0.4f;

    /// <summary>The layer PEAK keeps its picture effects on.</summary>
    private const int GamesLayer = 31;

    private static Volume volume;
    private static ColorLookup step;
    private static Texture2D table;
    private static Camera eye;

    private static SettingsHandler menu;
    private static Slider slider;
    private static int? slid;
    private static float slidAt;

    /// <summary>How much of the boost the picture has now, 0 to 1.</summary>
    internal static float Shown { get; private set; }

    /// <summary>The slider in the game's settings (there once the game has made those).</summary>
    internal static Setting InTheMenu => slider;

    /// <summary>Among the game's Graphics settings. It keeps nothing in the game's own file: the mod's setting is what counts.</summary>
    private sealed class Slider : FloatSetting, IExposedSetting
    {
        public string GetDisplayName() => NameKey;
        public string GetCategory() => nameof(SettingsCategory.Graphics);
        public override DisplayType GetDisplayType() => DisplayType.Percentage;
        protected override float GetDefaultValue() => 0f;
        protected override float2 GetMinMaxValue() => new float2(0f, 1f);

        public override void Load(ISettingsSaveLoad loader)
        {
            MinValue = 0f;
            MaxValue = 1f;
            Value = Plugin.BrightnessBoost.Value / 100f;
        }

        /// <summary>Called as the player moves it.</summary>
        public override void Save(ISettingsSaveLoad saver)
        {
            slid = Mathf.RoundToInt(Value * 100f);
            slidAt = Time.unscaledTime;
        }

        public override void ApplyValue()
        {
        }

        internal void Follow(float value) => Value = value;
    }

    /// <summary>Called every frame.</summary>
    internal static void Tick()
    {
        SettingsHandler now = SettingsHandler.Instance;
        if (now != null && now != menu)
        {
            menu = now;
            now.AddSetting(slider = new Slider());
        }
        if (slid.HasValue && Time.unscaledTime - slidAt >= Rest)
        {
            Plugin.BrightnessBoost.Value = slid.Value;
            slid = null;
        }
        float wanted = Mathf.Clamp01((slid ?? Plugin.BrightnessBoost.Value) / 100f);
        if (wanted != Shown || wanted > 0f && (volume == null || table == null || table.height != Size))
        {
            Show(wanted);
        }
        if (wanted > 0f)
        {
            WhereTheCameraLooks();
        }
    }

    /// <summary>For the tests: worked out anew as it is next shown.</summary>
    internal static void Forget()
    {
        if (table != null)
        {
            Object.Destroy(table);
        }
        table = null;
    }

    /// <summary>How finely the engine's colour tables are divided (they must all be the same).</summary>
    private static int Size
    {
        get
        {
            UniversalRenderPipelineAsset drawing = UniversalRenderPipeline.asset;
            return drawing != null ? drawing.colorGradingLutSize : 32;
        }
    }

    private static void Show(float wanted)
    {
        Shown = wanted;
        slider?.Follow(wanted);
        if (wanted > 0f)
        {
            if (volume == null)
            {
                Make();
            }
            int size = Size;
            if (table == null || table.height != size)
            {
                Forget();
                step.texture.value = table = Table(size);
            }
            step.contribution.value = wanted;
        }
        if (volume != null)
        {
            volume.enabled = wanted > 0f;
        }
        eye = null;
    }

    /// <summary>A camera takes only the effects that are on its own layers.</summary>
    private static void WhereTheCameraLooks()
    {
        Camera now = MainCamera.instance != null ? MainCamera.instance.cam : null;
        if (now == null || now == eye)
        {
            return;
        }
        eye = now;
        int looked = now.TryGetComponent(out UniversalAdditionalCameraData data) ? data.volumeLayerMask.value : 0;
        int layer = GamesLayer;
        while (looked != 0 && (looked & 1 << layer) == 0)
        {
            layer--;
        }
        volume.gameObject.layer = layer;
    }

    private static void Make()
    {
        GameObject here = new GameObject("UltimateAscentBrightness") { hideFlags = HideFlags.HideAndDontSave, layer = GamesLayer };
        Object.DontDestroyOnLoad(here);
        VolumeProfile only = ScriptableObject.CreateInstance<VolumeProfile>();
        only.hideFlags = HideFlags.HideAndDontSave;
        step = only.Add<ColorLookup>(overrides: true);
        volume = here.AddComponent<Volume>();
        volume.isGlobal = true;
        volume.priority = 1000f;
        volume.sharedProfile = only;
    }

    /// <summary>What becomes of each colour at 100: a cube of size x size x size, its slices side by side (red across, green up, blue from slice to slice).</summary>
    private static Texture2D Table(int size)
    {
        Color[] colours = new Color[size * size * size];
        float[] boosted = new float[size];
        for (int i = 0; i < size; i++)
        {
            boosted[i] = Mathf.Pow(i / (size - 1f), 1f / Power);
        }
        for (int blue = 0; blue < size; blue++)
        {
            for (int green = 0; green < size; green++)
            {
                for (int red = 0; red < size; red++)
                {
                    int most = Mathf.Max(red, Mathf.Max(green, blue));
                    float more = most > 0 ? boosted[most] / most : 0f;
                    colours[(green * size + blue) * size + red] = Color.Lerp(
                        new Color(boosted[red], boosted[green], boosted[blue], 1f), new Color(red * more, green * more, blue * more, 1f), Together);
                }
            }
        }
        Texture2D made = new Texture2D(size * size, size, TextureFormat.RGBAHalf, mipChain: false, linear: true)
        {
            name = "UltimateAscent Brightness",
            hideFlags = HideFlags.HideAndDontSave,
            wrapMode = TextureWrapMode.Clamp,
            filterMode = FilterMode.Bilinear,
            anisoLevel = 0,
        };
        made.SetPixels(colours);
        made.Apply(updateMipmaps: false, makeNoLongerReadable: true);
        return made;
    }
}
