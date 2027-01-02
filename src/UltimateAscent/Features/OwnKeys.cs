using System;
using System.Collections.Generic;
using System.Linq;
using BepInEx.Configuration;
using HarmonyLib;
using TMPro;
using UnityEngine;
using UnityEngine.InputSystem;
using Zorro.ControllerSupport;
using Zorro.Core;
using Object = UnityEngine.Object;

namespace UltimateAscent.Features;

/// <summary>
/// The mod's own keys, which the player changes like the game's: the Glider's and the Auto-Parachute's
/// (<see cref="DeployKey"/>), the one an unconscious scout is picked up with (<see cref="CarryKey"/>) and the one that opens the
/// panel for fast-forwarding time at a campfire (<see cref="FastForwardPanel"/>).
/// <para>They are rows of the game's own Controls page (pause menu), after its own, and it does with them what it does
/// with those: it waits for a key or a mouse button, warns when two of them share one, and puts one or all of them back.
/// They are kept in the mod's settings, where they can be changed too (ModConfig waits for a key there as well), and never
/// in the game's own file of changed keys. Like the game's they can be changed during a climb
/// (<see cref="Core.ConfigLock.Open"/>).</para>
/// <para>At the keyboard only: a gamepad has no button left for them.</para>
/// </summary>
internal static class OwnKeys
{
    private const string Keyboard = "<Keyboard>/", Mouse = "<Mouse>/";

    /// <summary>What the game calls the keyboard and mouse among an action's bindings.</summary>
    private const string Group = "Keyboard&Mouse";

    /// <summary>What ModConfig's Clear button writes: no key at all.</summary>
    private const string NoKey = "None";

    /// <summary>The game's actions for turning the mouse's wheel (T and G on the keyboard).</summary>
    private const string WheelForward = "ScrollForward", WheelBackward = "ScrollBackward";

    /// <summary>After the name of one that is switched off (its setting in the mod's settings).</summary>
    internal const string OffKey = "UA_KEY_OFF";

    internal static readonly OwnKey Glider = new OwnKey("UA_KEY_GLIDER", "Open Glider", "Открыть глайдер", "c", 91000, () => Plugin.GliderByKey);
    internal static readonly OwnKey Parachute = new OwnKey("UA_KEY_PARACHUTE", "Open Auto-Parachute", "Открыть авто-парашют", "c", 91001, () => Plugin.ParachuteByKey);
    internal static readonly OwnKey Carry = new OwnKey("UA_KEY_CARRY", "Pick Up Player", "Поднять игрока", "x", 91002, () => Plugin.CarryByKey);
    internal static readonly OwnKey FastForward = new OwnKey("UA_KEY_FASTFORWARD", "Fast-Forward Time", "Перемотать время", "t", 91003, () => Plugin.FastForwardAtFires);

    internal static readonly OwnKey[] All = { Glider, Parachute, Carry, FastForward };

    internal sealed class OwnKey
    {
        /// <summary>Its name for the game's pages, and its words' place in the game's texts.</summary>
        internal readonly string Name, English, Russian;

        /// <summary>Its number among the game's pictures of keys.</summary>
        internal readonly InputSpriteData.InputAction Picture;

        /// <summary>The key it has unless the player changes it.</summary>
        internal readonly string Usual;

        /// <summary>
        /// None before the first frame (<see cref="Listen"/>): Unity's input system takes the game's settings for it as it
        /// is first used, and while the mods are loaded these may not be there yet.
        /// </summary>
        internal InputAction Action { get; private set; }

        private readonly Func<ConfigEntry<bool>> forWhat;
        private ConfigEntry<string> kept;

        internal OwnKey(string name, string english, string russian, string usual, int picture, Func<ConfigEntry<bool>> forWhat)
        {
            Name = name;
            English = english;
            Russian = russian;
            Usual = Keyboard + usual;
            Picture = (InputSpriteData.InputAction)picture;
            this.forWhat = forWhat;
        }

        /// <summary>The key it has now, as the game writes it; "" for none.</summary>
        internal string Path => Action != null ? Action.bindings[0].effectivePath : Usual;

        internal bool Changed => Action != null && Action.bindings[0].overridePath != null;

        internal bool Pressed => Action != null && Action.WasPressedThisFrame();

        internal bool Held => Action != null && Action.IsPressed();

        /// <summary>What it does is switched on in the mod's settings.</summary>
        internal bool Used => forWhat().Value;

        internal bool KeptIn(ConfigEntryBase entry) => entry == kept;

        /// <summary>One of the game's pictures of keys shows this one from now on, also after it has been changed.</summary>
        internal void ShowOn(InputIcon icon)
        {
            icon.action = Picture;
            if (icon.isActiveAndEnabled)
            {
                icon.OnDeviceChange(InputHandler.GetCurrentUsedInputScheme());
            }
        }

        internal void Keep(ConfigFile file, string section, string setting, string description)
        {
            kept = file.Bind(section, setting, Usual, description);
            kept.SettingChanged += (_, _) =>
            {
                if (Action != null && Follow())
                {
                    // Its pictures on the screen, as the game does it after a change on its page.
                    RetrievableResourceSingleton<InputHandler>.Instance.InputSchemeChanged?.Invoke(InputHandler.GetCurrentUsedInputScheme());
                }
            };
        }

        internal void Listen()
        {
            Action = new InputAction(Name, InputActionType.Button);
            Action.AddBinding(Usual, groups: Group);
            Follow();
            Action.Enable();
            InputSpriteData.ActionToBackendNameKeyboard[Picture] = Name;
        }

        /// <summary>The key is what the setting says.</summary>
        private bool Follow()
        {
            string path = Read(kept.Value);
            if (path == Path)
            {
                return false;
            }
            if (path == Usual)
            {
                Action.RemoveAllBindingOverrides();
            }
            else
            {
                Action.ApplyBindingOverride(0, path);
            }
            return true;
        }

        /// <summary>The setting says what the key is (changed on the game's page).</summary>
        internal void Save()
        {
            if (Action != null && Path != Read(kept.Value))
            {
                kept.Value = Path.Length > 0 ? Path : NoKey;
            }
        }

        /// <summary>
        /// The key a setting stands for, as the game writes it ("&lt;Keyboard&gt;/c", "&lt;Mouse&gt;/middleButton"); a key's
        /// bare name, which somebody may write by hand, will do. "" for <see cref="NoKey"/>, and the usual one if it is no key of a
        /// keyboard or a mouse.
        /// </summary>
        private string Read(string written)
        {
            string path = (written ?? "").Trim();
            if (path.Equals(NoKey, StringComparison.OrdinalIgnoreCase))
            {
                return "";
            }
            int slash = path.IndexOf('/');
            string device = slash < 0 || path.StartsWith(Keyboard, StringComparison.OrdinalIgnoreCase) ? Keyboard : path.StartsWith(Mouse, StringComparison.OrdinalIgnoreCase) ? Mouse : null;
            string control = path.Substring(slash + 1);
            if (device == null || control.Length == 0)
            {
                return Usual;
            }
            // (Every key's name begins with a small letter, and the game looks its picture up by it.)
            path = device + char.ToLowerInvariant(control[0]) + control.Substring(1);
            return string.IsNullOrEmpty(InputControlPath.TryGetControlLayout(path)) ? Usual : path;
        }
    }

    internal static void Bind(ConfigFile file)
    {
        const string how = " Change it on the game's Controls page (pause menu) or here; any key or mouse button will do.";
        Glider.Keep(file, "Keys", "Open Glider", "The key that opens and folds the Glider, with Open Glider by Key on." + how);
        Parachute.Keep(file, "Keys", "Open Auto-Parachute", "The key that opens the Auto-Parachute, with Open Auto-Parachute by Key on. It may be the Glider's too: with the Glider in your hands it is the Glider's then." + how);
        Carry.Keep(file, "Keys", "Pick Up Player", "The key that picks up an unconscious player and puts them down again, with Carry Players with X on." + how);
        FastForward.Keep(file, "Keys", "Fast-Forward Time", "The key that opens the panel for fast-forwarding time near a burning campfire, and closes it, with Fast-Forward at Campfires on." + how);
    }

    /// <summary>In the first frame: the keys work from now on.</summary>
    internal static void Listen()
    {
        foreach (OwnKey key in All)
        {
            key.Listen();
        }
    }

    /// <summary>One of the settings the keys are kept in.</summary>
    internal static bool Keeps(ConfigEntryBase entry) => All.Any(key => key.KeptIn(entry));

    private static OwnKey Named(string name)
    {
        foreach (OwnKey key in All)
        {
            if (key.Name == name)
            {
                return key;
            }
        }
        return null;
    }

    /// <summary>The game asks by name which key an action has: for its pictures, and to find two that share one.</summary>
    [HarmonyPatch(typeof(InputSpriteData), nameof(InputSpriteData.GetBindingPath))]
    private static class TellsTheirKey
    {
        private static bool Prefix(string actionName, InputScheme scheme, ref bool hasOverride, ref string __result)
        {
            OwnKey key = Named(actionName);
            if (key == null)
            {
                return true;
            }
            hasOverride = key.Changed;
            __result = scheme == InputScheme.KeyboardMouse ? key.Path : "";
            return false;
        }
    }

    /// <summary>
    /// The game has no pictures of a mouse's side buttons and shows "??" for them, on the page and in its prompts: the mod's
    /// keys say which of the two it is, by the numbers players know them by.
    /// </summary>
    [HarmonyPatch(typeof(InputSpriteData), nameof(InputSpriteData.GetSpriteTag))]
    private static class SideButtons
    {
        private static void Postfix(InputSpriteData.InputAction action, InputScheme scheme, ref string __result)
        {
            if (scheme != InputScheme.KeyboardMouse || (int)action < (int)Glider.Picture)
            {
                return;
            }
            foreach (OwnKey key in All)
            {
                if (key.Picture == action)
                {
                    __result = key.Path == Mouse + "backButton" ? SideButton(4) : key.Path == Mouse + "forwardButton" ? SideButton(5) : __result;
                }
            }
        }

        /// <summary>In the lettering of the game's prompts: what shows the pictures has a plain one, as it never shows letters.</summary>
        private static string SideButton(int number)
        {
            string name = $"<nobr><size=65%>M{number}</size></nobr>";
            TMP_FontAsset lettering = GUIManager.instance != null && GUIManager.instance.interactPromptText != null ? GUIManager.instance.interactPromptText.font : null;
            if (lettering == null)
            {
                return name;
            }
            // (Known by its name from now on.)
            MaterialReferenceManager.AddFontAsset(lettering);
            return $"<font=\"{lettering.name}\">{name}</font>";
        }
    }

    /// <summary>
    /// Their rows on the game's Controls page: copies of one of its own, below the last of its left column, there while the
    /// game is played with the keyboard. That column has room for three; the one for fast-forwarding time is below the last of
    /// the right one.
    /// </summary>
    [HarmonyPatch(typeof(PauseMenuControlsPage), nameof(PauseMenuControlsPage.Awake))]
    private static class OnThePage
    {
        private static void Postfix(PauseMenuControlsPage __instance)
        {
            PauseMenuRebindButton[] rows = __instance.controlsMenuButtonsParent.GetComponentsInChildren<PauseMenuRebindButton>(true);
            PauseMenuRebindButton model = rows.FirstOrDefault(row => row.inputActionName == "Emote");
            if (model == null || rows.Any(row => Named(row.inputActionName) != null))
            {
                if (model == null)
                {
                    Plugin.Log.LogWarning("The game's Controls page is not as expected: the mod's keys are not on it (they can be changed in the mod's settings, under Keys).");
                }
                return;
            }
            PauseMenuRebindButton last = rows.FirstOrDefault(row => row.inputActionName == WheelBackward);
            List<GameObject> made = new List<GameObject>();
            Add(made, model, null, Glider, Parachute, Carry);
            Add(made, model, last, FastForward);
            __instance.keyboardOnlyObjects = __instance.keyboardOnlyObjects.Concat(made).ToArray();
        }

        /// <summary>A little apart from the game's: below this row (an empty space follows the last of the right column), or at the end of the left column.</summary>
        private static void Add(List<GameObject> made, PauseMenuRebindButton model, PauseMenuRebindButton below, params OwnKey[] keys)
        {
            Transform column = (below != null ? below : model).transform.parent;
            int at = below != null ? below.transform.GetSiblingIndex() + 1 : column.childCount;
            Transform gap = column.Cast<Transform>().FirstOrDefault(part => part.name.StartsWith("Gap"));
            if (gap != null)
            {
                GameObject apart = Object.Instantiate(gap.gameObject, column);
                apart.transform.SetSiblingIndex(at++);
                made.Add(apart);
            }
            foreach (OwnKey key in keys)
            {
                PauseMenuRebindButton row = Object.Instantiate(model, column);
                row.name = "UI_Control_" + key.Name;
                row.inputActionName = key.Name;
                row.inputAction = key.Action;
                row.inputDescriptionText.SetIndex(key.Name);
                foreach (InputIcon icon in row.GetComponentsInChildren<InputIcon>(true))
                {
                    key.ShowOn(icon);
                }
                row.transform.SetSiblingIndex(at++);
                made.Add(row.gameObject);
            }
        }
    }

    /// <summary>A row looks its action up among the game's as it wakes: ours are not there.</summary>
    [HarmonyPatch(typeof(PauseMenuRebindButton), nameof(PauseMenuRebindButton.Awake))]
    private static class RowsAction
    {
        private static void Postfix(PauseMenuRebindButton __instance)
        {
            OwnKey key = Named(__instance.inputActionName);
            if (key != null)
            {
                __instance.inputAction = key.Action;
            }
        }
    }

    [HarmonyPatch(typeof(PauseMenuRebindButton), nameof(PauseMenuRebindButton.UpdateBindingVisuals))]
    private static class RowsLook
    {
        private static void Postfix(PauseMenuRebindButton __instance, PauseMenuRebindButton[] allButtons, InputScheme scheme)
        {
            OwnKey key = Named(__instance.inputActionName);
            if (key != null)
            {
                __instance.inputDescriptionText.addendum = key.Used ? "" : " (" + LocalizedText.GetText(OffKey) + ")";
                __instance.inputDescriptionText.RefreshText();
            }
            if (__instance.warning.activeSelf)
            {
                __instance.warning.SetActive(__instance.currentBindingPath.Length > 0 && allButtons.Any(row => row != __instance && row.gameObject.activeInHierarchy && Clash(__instance.inputActionName, row.inputActionName)
                    && InputSpriteData.GetBindingPath(row.inputActionName, scheme, out _) == __instance.currentBindingPath));
            }
        }

        /// <summary>
        /// Two actions with the same key are in each other's way. Not one that is switched off, and not the Glider and the
        /// Auto-Parachute, which share theirs unless the player parts them. Nor the key for fast-forwarding time and the
        /// game's for the mouse's wheel turned forward, both T: at a burning campfire it is the one, anywhere else the other.
        /// </summary>
        private static bool Clash(string first, string second)
        {
            OwnKey one = Named(first), other = Named(second);
            return (one == null || one.Used) && (other == null || other.Used) && !(Opens(one) && Opens(other))
                && !(one == FastForward && second == WheelForward) && !(other == FastForward && first == WheelForward);
        }

        private static bool Opens(OwnKey key) => key == Glider || key == Parachute;
    }

    /// <summary>The page's "Restore Defaults" is for them too.</summary>
    [HarmonyPatch(typeof(PauseMenuControlsPage), nameof(PauseMenuControlsPage.OnResetClicked))]
    private static class AllBack
    {
        private static void Prefix()
        {
            foreach (OwnKey key in All)
            {
                key.Action?.RemoveAllBindingOverrides();
            }
        }
    }

    /// <summary>The game keeps its keys after every change on the page, and the mod its own.</summary>
    [HarmonyPatch(typeof(Rebinding), nameof(Rebinding.SaveRebindingsToFile))]
    private static class KeptToo
    {
        private static void Postfix()
        {
            foreach (OwnKey key in All)
            {
                key.Save();
            }
        }
    }
}
