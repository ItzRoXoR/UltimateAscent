using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using UltimateAscent.Core;
using UltimateAscent.Features;
using UnityEngine;
using Blindness = Peak.Afflictions.Affliction_Blind;
using Kind = Peak.Afflictions.Affliction.AfflictionType;

namespace UltimateAscent.SmokeTest;

/// <summary>A revival takes the blindness off the screen too (the user, 2027-01-02; blindrevive, only when asked, every ascent, a map with the Alps).</summary>
internal sealed partial class Runner
{
    /// <summary>How far from the scout's middle the last blinding flash went off, and how many did.</summary>
    [HarmonyPatch(typeof(AOE), nameof(AOE.Explode))]
    private static class BlindingFlash
    {
        internal static float Far;
        internal static int Count;

        private static void Prefix(AOE __instance)
        {
            if (string.Equals(__instance.illegalStatus, "BLIND", StringComparison.OrdinalIgnoreCase))
            {
                Far = Vector3.Distance(__instance.transform.position, Character.localCharacter.Center);
                Count++;
            }
        }
    }

    /// <summary>
    /// The Alps' flash plants, set off with the scout at several distances, on 16 and on 18: how long each blinds. Then the scout walks into one, dies blinded, its player
    /// watches another one, and it is revived: first as in the game, then with the fix. And what has to stay: a blindness that runs out by itself, and one after an early end.
    /// </summary>
    private IEnumerator BlindReviveCheck()
    {
        const float Reach = 4f, Bend = 0.3f, Least = 0.3f;
        Character local = Local;
        IllegalScreenEffect glare = FindAnyObjectByType<IllegalScreenEffect>();
        if (glare == null || glare.mat == null)
        {
            Fail("there is a glare for the blind", $"found {glare != null}");
            yield break;
        }
        Harmony notes = new Harmony("UltimateAscent.SmokeTest.blindrevive");
        foreach (Type patch in new[] { typeof(CameInto), typeof(BlindingFlash) })
        {
            notes.CreateClassProcessor(patch).Patch();
        }
        int climb = Ascents._currentAscent;
        DeathWatch death = null;
        float Alpha() => glare.mat.GetFloat(glare.shaderVarName);
        bool Glares() => glare.rend.enabled;
        float Blinded() => Afflictions.HasAfflictionType(Kind.Blind, out Peak.Afflictions.Affliction blind) ? blind.totalTime : 0f;
        void Climb(int ascent)
        {
            Ascents._currentAscent = ascent;
            HostOptions.Invalidate();
        }
        void Sees()
        {
            Afflictions.RemoveAffliction(Kind.Blind);
            local.AddIllegalStatus("BLIND", 0f);
            glare.mat.SetFloat(glare.shaderVarName, 0f);
        }
        Vector3 home = local.Center;
        Protect(true);
        try
        {
            yield return OnTo(IsFlashPlant);
            home = local.Center;
            HeldWeather.Hold(true);
            Vector3 At(TriggerEvent t) => t.transform.Find("Explosion").position;
            Queue<TriggerEvent> fresh = new Queue<TriggerEvent>(Around(IsFlashPlant)
                .Where(t => t.gameObject.activeInHierarchy && !t.hasTriggered && !t.hasActivated && !Physics.Raycast(At(t) + Vector3.up * 0.4f, Vector3.up, 7f, HelperFunctions.terrainMapMask, QueryTriggerInteraction.Ignore))
                .OrderBy(t => (t.transform.position - home).sqrMagnitude));
            if (fresh.Count < 14)
            {
                Fail("a part of the map with flash plants in the open", $"{Map.CurrentPlace}, {fresh.Count} plants");
                yield break;
            }

            // How long, by distance: the game's 45 s below ascent 17, 180 s from it on.
            foreach (int ascent in new[] { 16, 18 })
            {
                Climb(ascent);
                List<string> each = new List<string>();
                bool right = true;
                foreach (float off in new[] { 1f, 2f, 3f, 3.8f, 4.3f })
                {
                    TriggerEvent plant = fresh.Dequeue();
                    Vector3 spot = At(plant) + Vector3.up * off;
                    Sees();
                    BlindingFlash.Count = 0;
                    PutScout(local, spot);
                    for (float until = Time.time + 3f; Time.time < until && Vector3.Distance(local.Center, spot) > 0.3f;)
                    {
                        yield return null;
                    }
                    // (Held there; and no flash finds a scout who is still on the way.)
                    local.refs.ragdoll.ToggleKinematic(true);
                    for (float until = Time.time + 3f; Time.time < until && local.warping && BlindingFlash.Count == 0;)
                    {
                        yield return null;
                    }
                    if (!plant.hasActivated)
                    {
                        plant.TriggerEntered();
                    }
                    for (int frame = 0; frame < 12; frame++)
                    {
                        yield return null;
                    }
                    local.refs.ragdoll.ToggleKinematic(false);
                    float share = Mathf.Pow(Mathf.Max(0f, 1f - BlindingFlash.Far / Reach), Bend), due = share < Least ? 0f : share * (ascent < Lvl.Hazards ? 45f : 180f), got = Blinded();
                    right &= BlindingFlash.Count == 1 && Mathf.Abs(got - due) < 0.5f && Glares() == due > 0f;
                    each.Add($"{BlindingFlash.Far:0.00} m off {got:0.0} s ({due:0.0})" + (BlindingFlash.Count == 1 ? "" : $", {BlindingFlash.Count} flashes"));
                }
                Check($"a flash plant blinds the longer the nearer it is, and beyond its reach not at all ({ascent})", right, string.Join("; ", each));
            }

            // Blinded, dead, revived.
            Climb(18);
            Sees();
            yield return BackTo(home);
            home = local.Center;
            expectingDeath = true;
            death = new DeathWatch(local);
            yield return MakeStandIn(death.Other, death.Place);
            foreach (bool old in new[] { true, false })
            {
                BlindnessCures.AsInTheGame = old;
                Sees();
                BlindingFlash.Count = 0;
                yield return ComeInto(local, fresh.Dequeue());
                float since = Time.time, total = Blinded();
                yield return BackTo(home);
                yield return death.Wait(2f);
                bool blinded = BlindingFlash.Count > 0 && total > 0f && Glares() && local.data.isBlind && Alpha() > 0.8f;
                if (old)
                {
                    Screenshot("blindrevive-blinded");
                    yield return death.Wait(0.4f);
                }
                death.Die();
                yield return death.WatchOther();
                bool watches = death.Watching && !Glares();
                yield return death.Revive();
                float left = total - (Time.time - since), screen = glare.activeForSeconds;
                bool effect = Blinded() > 0f;
                int glaring = 0, frames = 0;
                death.EachFrame = () =>
                {
                    frames++;
                    glaring += Glares() || local.data.isBlind ? 1 : 0;
                };
                yield return death.Wait(3f);
                death.EachFrame = () => { };
                Screenshot(old ? "blindrevive-before" : "blindrevive-now");
                yield return death.Wait(0.4f);
                string what = $"blinded for {total:0} s {blinded}; dead, it watches the other one and sees {watches}; revived {!local.data.dead} with {left:0} s of it left: the effect {effect}, the glare there in {glaring} of "
                    + $"{frames} frames, for another {Mathf.Max(0f, screen):0} s";
                if (old)
                {
                    Check("as in the game, a scout who died blinded is blind again once revived (the bug)", blinded && watches && !local.data.dead && !effect && glaring == frames && Mathf.Abs(screen - left) < 1f, what);
                }
                else
                {
                    Check("a scout who died blinded sees again once revived", blinded && watches && !local.data.dead && !effect && frames > 20 && glaring == 0 && screen <= 0f && left > 60f, what);
                }
            }

            // What runs out by itself does so as ever: to the end, fading over its last 3 s.
            Dictionary<bool, (float ended, float fading, float last)> run = new Dictionary<bool, (float, float, float)>();
            foreach (bool old in new[] { true, false })
            {
                BlindnessCures.AsInTheGame = old;
                Sees();
                yield return null;
                Afflictions.AddAffliction(new Blindness { totalTime = 7f });
                float from = Time.time, ended = 0f, fading = 0f, last = 0f;
                for (bool was = false; ended <= 0f && Time.time - from < 10f;)
                {
                    yield return null;
                    float at = Time.time - from;
                    if (Glares())
                    {
                        was = true;
                        last = Alpha();
                        fading = at <= 5.5f ? last : fading;
                    }
                    else if (was)
                    {
                        ended = at;
                    }
                }
                run[old] = (ended, fading, last);
            }
            Check("blindness that runs out by itself lasts its whole time and fades as ever", run.Values.All(r => r.ended > 6.9f && r.ended < 7.2f && r.fading > 0.44f && r.fading < 0.6f && r.last < 0.1f)
                && Mathf.Abs(run[true].ended - run[false].ended) < 0.1f, $"7 s of it: {string.Join("; ", run.Select(r => $"{(r.Key ? "before" : "now")} {r.Value.ended:0.00} s, at 5.5 s {r.Value.fading:0.00} strong, at last {r.Value.last:0.00}"))}");

            // Taken away early (as the First Aid Kit does it), the next one grows as the first did.
            Dictionary<bool, string> next = new Dictionary<bool, string>();
            Dictionary<bool, float> growing = new Dictionary<bool, float>();
            foreach (bool old in new[] { true, false })
            {
                BlindnessCures.AsInTheGame = old;
                Sees();
                yield return null;
                Afflictions.AddAffliction(new Blindness { totalTime = 60f });
                yield return new WaitForSeconds(0.3f);
                float first = Alpha();
                yield return new WaitForSeconds(4f);
                float full = Alpha();
                Afflictions.RemoveAffliction(Kind.Blind);
                local.AddIllegalStatus("BLIND", 0f);
                yield return null;
                yield return null;
                bool clear = !Glares() && !local.data.isBlind;
                Afflictions.AddAffliction(new Blindness { totalTime = 60f });
                yield return new WaitForSeconds(0.3f);
                growing[old] = Mathf.Abs(Alpha() - first);
                next[old] = $"{(old ? "before" : "now")}: 0.3 s after the first {first:0.00} strong, then {full:0.00}, taken away {clear}, 0.3 s after the next {Alpha():0.00}";
            }
            Check("after an early end the next glare grows as the first did", growing[true] > 0.5f && growing[false] < 0.1f, string.Join("; ", next.Values));
        }
        finally
        {
            BlindnessCures.AsInTheGame = false;
            notes.UnpatchSelf();
            local.refs.ragdoll.ToggleKinematic(false);
            Sees();
            Climb(climb);
            death?.End();
            HeldWeather.Hold(false);
            expectingDeath = false;
            Protect(true);
        }
        yield return BackTo(home);
    }
}
