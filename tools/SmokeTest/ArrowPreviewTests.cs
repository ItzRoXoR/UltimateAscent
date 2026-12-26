using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using BepInEx.Bootstrap;
using HarmonyLib;
using Peak.Afflictions;
using UltimateAscent.Core;
using UnityEngine;
using Status = CharacterAfflictions.STATUSTYPE;

namespace UltimateAscent.SmokeTest;

/// <summary>What Effect Preview shows of an arrow stuck in the scout ("-Only arrowpreview", with -WithMods OnlyCook-Effect_Preview).</summary>
internal sealed partial class Runner
{
    private static bool forcedPull;
    private static bool pulledBefore;

    /// <summary>The interact key, held down or not (the game reads its keys once a frame).</summary>
    private static void ForcePull(CharacterInput __instance)
    {
        Character local = Character.localCharacter;
        if (local == null || local.input != __instance)
        {
            return;
        }
        __instance.interactIsPressed = forcedPull;
        __instance.interactWasPressed = forcedPull && !pulledBefore;
        __instance.interactWasReleased = !forcedPull && pulledBefore;
        pulledBefore = forcedPull;
    }

    /// <summary>
    /// An arrow in the scout, on ascents 1, 15 and 17: the game offers to pull it out, and Effect Preview shows nothing of it;
    /// it shows it as soon as the key is held, no longer once the key is let go, and what it showed is what happens to the bar.
    /// The same with a berry in the hand, whose own effects show before and after. Invincible: the injury that lands then; a
    /// skeleton: that it dies of it.
    /// </summary>
    private IEnumerator ArrowPreviewCheck()
    {
        Type tracker = AccessTools.TypeByName("EffectPreview.Preview.HeldItemPreviewTracker"), overlayType = AccessTools.TypeByName("EffectPreview.Ui.GhostBarOverlay");
        if (!Chainloader.PluginInfos.ContainsKey(UltimateAscent.Compat.EffectPreview.Guid) || tracker == null || overlayType == null)
        {
            Info("the check of Effect Preview on a stuck arrow needs Effect Preview", "run with -WithMods OnlyCook-Effect_Preview");
            yield break;
        }
        MethodInfo read = AccessTools.Method(overlayType, "GetStatusPreview");
        PropertyInfo current = AccessTools.Property(tracker, "Current"), instance = AccessTools.Property(tracker, "Instance");
        UnityEngine.Object overlay = FindAnyObjectByType(overlayType);
        Character local = Local;
        CharacterAfflictions body = local.refs.afflictions;
        Status[] all = Enum.GetValues(typeof(Status)).Cast<Status>().ToArray();
        // What the bar shows as about to change, status by status (off: as much of it as is there).
        Dictionary<Status, float> Shown()
        {
            Dictionary<Status, float> shown = new Dictionary<Status, float>();
            object preview = current.GetValue(instance.GetValue(null));
            foreach (Status type in all)
            {
                object[] values = { local, preview, type, 0f, 0f, 0f, 0f };
                read.Invoke(overlay, values);
                float off = Mathf.Min((float)values[4], (float)values[3]), more = (float)values[5];
                if (off > 0.0001f || more > 0.0001f)
                {
                    shown[type] = Mathf.Round((more - off) * 1000f) / 10f;
                }
            }
            return shown;
        }
        Dictionary<Status, float> Bar() => all.ToDictionary(type => type, type => body.GetCurrentStatus(type) * 100f);
        // What pulling out changes on the bar (and what else changed meanwhile: hunger grows).
        Dictionary<Status, float> Changes(Dictionary<Status, float> before, bool pulls) => Bar().Select(now => (now.Key, by: Mathf.Round((now.Value - before[now.Key]) * 10f) / 10f))
            .Where(c => Mathf.Abs(c.by) > 0.05f && (c.Key == Status.Arrow || c.Key == Status.Injury) == pulls).ToDictionary(c => c.Key, c => c.by);
        string Told(Dictionary<Status, float> some) => some.Count == 0 ? "nothing" : string.Join(", ", some.OrderBy(s => s.Key).Select(s => $"{s.Key} {s.Value:+0.#;-0.#}"));
        bool Same(Dictionary<Status, float> one, Dictionary<Status, float> other) => one.Count == other.Count && one.All(s => other.TryGetValue(s.Key, out float value) && Mathf.Abs(value - s.Value) < 0.06f);
        Dictionary<Status, float> Expected(float arrow, float injury) => new[] { (Status.Arrow, -arrow), (Status.Injury, injury) }.Where(s => s.Item2 != 0f).ToDictionary(s => s.Item1, s => s.Item2);

        Harmony keys = new Harmony("UltimateAscent.SmokeTest.arrowkeys");
        int climbed = Ascents._currentAscent;
        ThornOnMe arrow = null;
        IEnumerator Frames(float seconds, Func<bool> until = null, Action each = null)
        {
            for (float end = Time.time + seconds; Time.time < end && (until == null || !until());)
            {
                each?.Invoke();
                yield return null;
            }
        }
        void Look()
        {
            if (arrow != null)
            {
                LookAtPoint(local, arrow.Center());
            }
        }
        bool Offered() => arrow != null && ReferenceEquals(Interaction.instance.currentHovered, arrow);
        // One arrow into the chest, nothing else on the bar.
        IEnumerator Shoot()
        {
            local.statusesLocked = true;
            body.RemoveAllThorns();
            local.statusesLocked = false;
            ClearStatuses(body);
            body.AddArrow(local.Center + local.data.lookDirection_Flat * 0.3f, local.data.lookDirection_Flat);
            arrow = body.physicalThorns.FirstOrDefault(t => t != null && t.isArrow && t.stuckIn);
            yield return Frames(3f, Offered, Look);
            yield return Frames(0.3f, null, Look);
        }
        try
        {
            keys.Patch(AccessTools.Method(typeof(CharacterInput), "Sample"), postfix: new HarmonyMethod(typeof(Runner), nameof(ForcePull)));
            forcedPull = false;
            Protect(false);
            Info("a stuck arrow's own settings", string.Join("; ", body.physicalThorns.Where(t => t != null && t.isArrow).GroupBy(t => $"drops out by itself {t.popsOutAutomatically} (after {t.popOutTimeSolo:0} s alone, {t.popOutTimeMulti:0} s with others), damage {t.thornDamage}, "
                + $"pulled out {t.addStatusOnRemove} {t.statusToAddOnRemove} {t.statusToAddOnRemoveAmt * 100f:0.#}, takes {t.GetInteractTime(local):0.#} s").Select(g => $"{g.Count()} places: {g.Key}")));
            foreach ((int ascent, float off, float injury, float invincibly) in new[] { (1, 7.5f, 12.5f, 0f), (15, 7.5f, 12.5f, 2.5f), (17, 15f, 25f, 5f) })
            {
                Ascents._currentAscent = ascent;
                HostOptions.Invalidate();
                foreach (bool berry in new[] { false, true })
                {
                    Dictionary<Status, float> own = new Dictionary<Status, float>();
                    yield return Shoot();
                    if (berry)
                    {
                        body.SetStatus(Status.Hunger, 0.4f);
                        yield return SpawnIntoHand(ItemByName("Apple Berry Red"));
                        yield return Frames(0.8f, null, Look);
                        own = Shown();
                    }
                    string hands = berry ? "a berry in the hand" : "empty hands";
                    bool offered = Offered();
                    Dictionary<Status, float> looking = Shown();
                    // The key held for less than it takes, then let go.
                    forcedPull = true;
                    yield return Frames(0.5f, null, Look);
                    Dictionary<Status, float> pulling = Shown();
                    float share = Interaction.instance.constantInteractableProgress;
                    if (!berry || ascent == 17)
                    {
                        Screenshot($"arrow-preview-{ascent}{(berry ? "-berry" : "")}");
                    }
                    yield return Frames(0.2f, null, Look);
                    forcedPull = false;
                    yield return Frames(0.4f, null, Look);
                    Dictionary<Status, float> letGo = Shown();
                    bool stillIn = arrow.stuckIn;
                    // Held to the end.
                    Dictionary<Status, float> before = Bar(), last = new Dictionary<Status, float>();
                    float stamina = local.GetMaxStamina();
                    forcedPull = true;
                    yield return Frames(3f, () => !arrow.stuckIn, () =>
                    {
                        Look();
                        if (arrow.stuckIn && Interaction.instance.constantInteractableProgress > 0.3f)
                        {
                            last = Shown();
                        }
                    });
                    Dictionary<Status, float> change = Changes(before, true), beside = Changes(before, false);
                    float staminaChange = (local.GetMaxStamina() - stamina) * 100f + beside.Values.Sum();
                    forcedPull = false;
                    yield return Frames(0.5f);
                    Dictionary<Status, float> after = Shown();
                    Dictionary<Status, float> right = Expected(off, injury);
                    Check($"an arrow in the scout, {hands}: Effect Preview shows what pulling it out does from the moment it is being pulled, not before ({ascent})",
                        offered && share > 0.2f && share < 1f && stillIn && Same(looking, own) && Same(pulling, right) && Same(letGo, own) && (!berry || own.Count > 0 && !own.ContainsKey(Status.Arrow) && Same(after, own)),
                        $"offered by the game {offered}; shown while only looked at: {Told(looking)}{(berry ? $" (the berry's own: {Told(own)})" : "")}; while pulled ({share * 100f:0}% through): {Told(pulling)}; let go: {Told(letGo)}, still in {stillIn}; pulled out: {Told(after)}");
                    Check($"...and that is what happens to the bar ({ascent}, {hands})", !arrow.stuckIn && Same(last, right) && Same(change, right) && Mathf.Abs(staminaChange - (off - injury)) < 0.1f,
                        $"shown last: {Told(last)}; the bar: {Told(change)}; the stamina's end {staminaChange:+0.#;-0.#}{(beside.Count == 0 ? "" : $" (besides {Told(beside)})")}");
                    if (berry)
                    {
                        yield return PutAway(ItemByName("Apple Berry Red"));
                    }
                }

                // Invincible: shown while it is pulled, and what lands.
                yield return Shoot();
                body.AddAffliction(new Affliction_Invincibility { totalTime = 8f });
                yield return Frames(0.3f, null, Look);
                bool invincible = local.data.isInvincible;
                Dictionary<Status, float> had = Bar(), seen = new Dictionary<Status, float>();
                forcedPull = true;
                yield return Frames(3f, () => !arrow.stuckIn, () =>
                {
                    Look();
                    if (arrow.stuckIn && Interaction.instance.constantInteractableProgress > 0.3f)
                    {
                        seen = Shown();
                    }
                });
                Dictionary<Status, float> landed = Changes(had, true);
                forcedPull = false;
                Check($"...an invincible scout: the injury that lands then ({ascent})", invincible && Same(seen, Expected(off, invincibly)) && Same(landed, seen), $"invincible {invincible}; shown {Told(seen)}; the bar: {Told(landed)}");
                body.RemoveAffliction(Affliction.AfflictionType.Invincibility);
                yield return Frames(0.5f);

                // A skeleton takes eight times the injury (the number alone: taking it would end the climb).
                bool wasSkeleton = local.data._isSkeleton;
                local.data._isSkeleton = true;
                float cost = UltimateAscent.Compat.EffectPreview.PullCost(arrow) * 100f;
                local.data._isSkeleton = wasSkeleton;
                Check($"...a skeleton: the whole bar ({ascent})", Mathf.Abs(cost - 100f) < 0.1f, $"shown {cost:0.#}");
            }
        }
        finally
        {
            forcedPull = false;
            keys.UnpatchSelf();
            Protect(true);
            body.RemoveAllThorns();
            ClearStatuses(body);
            Ascents._currentAscent = climbed;
            HostOptions.Invalidate();
        }
    }
}
