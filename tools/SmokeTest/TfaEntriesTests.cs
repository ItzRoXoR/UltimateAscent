using System;
using System.Collections;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using UltimateAscent.Core;
using UltimateAscent.Features;
using UnityEngine;
using UnityEngine.UI;
using Tfa = UltimateAscent.Compat.Tfa;

namespace UltimateAscent.SmokeTest;

/// <summary>
/// True Final Ascent's own entries on the boarding pass, FINAL ASCENT and (TFA 3.2 on) its Builder: both are reached with
/// the pass's arrows, with "Wrap Around" on and off, and lead to TFA's setup window for what they are.
/// </summary>
internal sealed partial class Runner
{
    /// <summary>The ascent index of TFA's Builder entry, read from TFA (int.MinValue: a TFA without one).</summary>
    private static int TfaBuilderIndex => TfaType("FinalAscent") is Type type && AccessTools.Field(type, "BuilderEntry") is FieldInfo entry
        ? (int)entry.GetRawConstantValue() : int.MinValue;

    private static string TfaText(string key) => AccessTools.Method(TfaType("FinalAscentText"), "Get", new[] { typeof(string) })?.Invoke(null, new object[] { key }) as string ?? "";

    /// <summary>What a click on one of the pass's buttons does (nothing while it cannot be used).</summary>
    private static bool Click(Button button)
    {
        bool usable = button.gameObject.activeInHierarchy && button.IsInteractable();
        if (usable)
        {
            button.onClick.Invoke();
        }
        return usable;
    }

    /// <summary>One of TFA's entries is on the pass: TFA's own title and text, and nothing of this mod's that is an ascent's.</summary>
    private void TfaEntryChecks(BoardingPass pass, string what)
    {
        string title = Plain(TfaText(pass.ascentIndex == TfaBuilderIndex ? "builder.mode.title" : "mode.title"));
        Toggle hot = ChallengeModesUi.HotBox;
        Check($"{what} shows TFA's own title, no reward line and no counts, and both arrows and Start can be used",
            Plain(pass.ascentTitle.text) == title && title.Length > 0 && !pass.reward.activeSelf && pass.incrementAscentButton.interactable && pass.decrementAscentButton.interactable && pass.startGameButton.interactable,
            $"title '{Plain(pass.ascentTitle.text)}' (TFA's: '{title}'), reward {pass.reward.activeSelf}, right {pass.incrementAscentButton.interactable}, left {pass.decrementAscentButton.interactable}, start {pass.startGameButton.interactable}");
        Check($"on {what} there is no map to pick (a picked one has no effect there)", MapPicker.Line == null || !MapPicker.Line.activeSelf, $"the map line shown: {(MapPicker.Line == null ? "none made" : MapPicker.Line.activeSelf.ToString())}");
        Check($"on {what} Hot Mode is free to choose, as below ascent 23", hot != null && hot.interactable && hot.isOn == ChallengeModes.Hot,
            hot == null ? "no box" : $"can be ticked {hot.interactable}, shown ticked {hot.isOn}, ticked {ChallengeModes.Hot}");
    }

    /// <summary>With "Wrap Around" off the list has two ends: TFA's last entry and Tenderfoot; every entry between them is reached.</summary>
    private void TfaEntriesWithoutWrapping(BoardingPass pass)
    {
        bool wrap = UltimateAscent.Plugin.WrapAround.Value;
        UltimateAscent.Plugin.WrapAround.Value = false;
        try
        {
            pass.ascentIndex = Lvl.Last;
            pass.UpdateAscent();
            string way = Lvl.Last.ToString();
            for (int i = 0; i < 6 && Click(pass.incrementAscentButton); i++)
            {
                way += " > " + pass.ascentIndex;
            }
            string expected = $"{Lvl.Last} > {BoardingPassUi.FinalAscentIndex} > {TfaBuilderIndex}";
            Check("with Wrap Around off the right arrow goes on to FINAL ASCENT and the Builder, and ends there", way == expected, $"{way} (expected {expected})");
            way = pass.ascentIndex.ToString();
            for (int i = 0; i < 2 && Click(pass.decrementAscentButton); i++)
            {
                way += " > " + pass.ascentIndex;
            }
            expected = $"{TfaBuilderIndex} > {BoardingPassUi.FinalAscentIndex} > {Lvl.Last}";
            Check("and the left arrow comes back the same way", way == expected, $"{way} (expected {expected})");
            pass.ascentIndex = -1;
            pass.UpdateAscent();
            Check("with it off nothing lies left of Tenderfoot", !Click(pass.decrementAscentButton) && pass.ascentIndex == -1, $"index {pass.ascentIndex}");
        }
        finally
        {
            UltimateAscent.Plugin.WrapAround.Value = wrap;
        }
    }

    /// <summary>
    /// As a player does it: with the arrows' own clicks from ascent 25 to FINAL ASCENT, to the Builder, round to Tenderfoot
    /// and back, each pictured; Start opens TFA's setup window for the entry the pass is on.
    /// </summary>
    private IEnumerator TfaEntriesCheck()
    {
        if (!Tfa.Present)
        {
            Info("TFA's entries on the boarding pass are skipped", "no True Final Ascent");
            yield break;
        }
        BoardingPass pass = GUIManager.instance.boardingPass;
        Type window = TfaType("FinalAscentSetupWindow");
        bool Open() => (bool)AccessTools.Property(window, "IsOpen").GetValue(null);
        object Shown() => AccessTools.Field(window, "_instance").GetValue(null);
        bool ForBuilder() => (bool)AccessTools.Field(window, "_builder").GetValue(Shown());
        int was = pass.ascentIndex;
        try
        {
            pass.ascentIndex = Lvl.Last;
            pass.UpdateAscent();
            bool picks = MapPicker.Line != null && MapPicker.Line.activeSelf;
            foreach ((string what, int index, bool builder) in new[] { ("FINAL ASCENT", BoardingPassUi.FinalAscentIndex, false), ("the Builder", TfaBuilderIndex, true) })
            {
                Click(pass.incrementAscentButton);
                yield return new WaitForSecondsRealtime(0.5f);
                Check($"a click on the right arrow leads to {what}", pass.ascentIndex == index, $"index {pass.ascentIndex}");
                Screenshot(builder ? "pass-builder" : "pass-final-ascent");
                yield return new WaitForSecondsRealtime(0.3f);
                Click(pass.startGameButton);
                yield return new WaitForSecondsRealtime(0.5f);
                Check($"Start on {what} opens TFA's setup window for it, and nothing departs yet", Open() && ForBuilder() == builder && !LoadingScreenHandler.loading,
                    $"open {Open()}, for the Builder {(Shown() != null ? ForBuilder().ToString() : "-")}, loading {LoadingScreenHandler.loading}");
                Screenshot(builder ? "pass-builder-window" : "pass-final-ascent-window");
                yield return new WaitForSecondsRealtime(0.3f);
                AccessTools.Method(window, "CloseWithPass").Invoke(null, null);
                yield return null;
            }
            Click(pass.incrementAscentButton);
            Check("a click on the right arrow of the last entry goes round to Tenderfoot", pass.ascentIndex == -1, $"index {pass.ascentIndex}");
            bool back = MapPicker.Line != null && MapPicker.Line.activeSelf;
            Check("the map picker is there on an ordinary ascent, and again after TFA's entries", picks && back && MapPicker.Line.transform.IsChildOf(pass.transform), $"on ascent 25 {picks}, on Tenderfoot after the round {back}");
            Click(pass.decrementAscentButton);
            Check("a click on Tenderfoot's left arrow goes round to the last entry, the Builder", pass.ascentIndex == TfaBuilderIndex, $"index {pass.ascentIndex}");
        }
        finally
        {
            if (Open())
            {
                AccessTools.Method(window, "CloseWithPass").Invoke(null, null);
            }
            pass.ascentIndex = was;
            pass.UpdateAscent();
        }
    }

    /// <summary>
    /// The chain set for this climb is started as a player starts one: Start on the pass's Builder entry opens TFA's window,
    /// whose own Start departs (TFA closes the window and confirms the setup itself).
    /// </summary>
    private void DepartThroughTheBuilder(BoardingPass pass)
    {
        pass.ascentIndex = Chain == FinalAscentItself ? BoardingPassUi.FinalAscentIndex : TfaBuilderIndex;
        pass.UpdateAscent();
        pass.StartGame();
        Type window = TfaType("FinalAscentSetupWindow");
        object shown = AccessTools.Field(window, "_instance").GetValue(null);
        bool daily = false;
        if (shown != null && Chain == FinalAscentItself)
        {
            // FINAL ASCENT's window opens on the daily map (which a test never starts): over to the page for a climb of one's own.
            AccessTools.Method(window, "ShowTab", new[] { typeof(int) }).Invoke(shown, new object[] { 0 });
            daily = (int)AccessTools.Field(window, "_tab").GetValue(shown) != 0;
        }
        Button start = shown != null ? AccessTools.Field(window, "_start").GetValue(shown) as Button : null;
        bool usable = start != null && start.IsInteractable() && !daily;
        string problem = shown != null ? AccessTools.Field(window, "_chainProblem")?.GetValue(shown) as string : null;
        Check("TFA's Builder window can start this chain", usable && string.IsNullOrEmpty(problem), $"start {(start == null ? "missing" : usable ? "usable" : "not usable")}, problem '{problem}'");
        if (usable)
        {
            start.onClick.Invoke();
        }
    }
}
