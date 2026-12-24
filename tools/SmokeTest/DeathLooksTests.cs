using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using Peak.Afflictions;
using Photon.Pun;
using UltimateAscent.Core;
using UltimateAscent.Features;
using UltimateAscent.Features.Fixes;
using UnityEngine;
using Status = CharacterAfflictions.STATUSTYPE;

namespace UltimateAscent.SmokeTest;

/// <summary>What a scout ate, drank or used leaves its player's screen with its death (deathlooks, only when asked).</summary>
internal sealed partial class Runner
{
    /// <summary>
    /// A Sunscreen, a Heat Pack, a Big Lollipop and an Energy Drink are used the game's way, their scout dies and its player
    /// watches another one: first with the fix off, then on. The effects themselves run on, and the drowsiness after an Energy
    /// Drink and a lollipop lands on a scout revived before they are over, the same with the fix and without. Then: over while
    /// the scout is dead, turned into a zombie, taken right before dying, knocked out but alive, again after a revival.
    /// </summary>
    private IEnumerator DeathLooksCheck()
    {
        const float Stretched = 60f;
        // The slowest of the looks takes 0.9 s to fade.
        const float Faded = 1.3f;
        Character local = Local;
        GUIManager screen = GUIManager.instance;
        string[] names = { "Sunscreen", "Heat Pack", CherryLollipop.LollipopPrefab, "Energy Drink" };
        Item[] items = names.Select(ItemByName).ToArray();
        if (items.Any(i => i == null) || screen == null)
        {
            Fail("the Sunscreen, the Heat Pack, the Big Lollipop and the Energy Drink are in the item database", string.Join(", ", names.Zip(items, (n, i) => $"{n} {i != null}")));
            yield break;
        }
        // (The sugar rush is a volume of the render pipeline's, which the harness does not refer to.)
        object rush = AccessTools.Field(typeof(GUIManager), "sugarRushVolume").GetValue(screen);
        System.Reflection.FieldInfo weight = AccessTools.Field(rush.GetType(), "weight");
        float Fx(ScreenVFX effect) => effect.gameObject.activeInHierarchy ? effect.renderer.material.GetFloat("_Intensity") : 0f;
        (string name, Func<float> shown)[] looks =
        {
            ("Sunscreen", () => Fx(screen.sunscreenSVFX)),
            ("Heat Pack", () => Fx(screen.heatSVFX)),
            ("infinite stamina", () => (float)weight.GetValue(rush)),
            ("its rainbow on the bar", () => screen.bar.rainbowStamina.enabled ? screen.bar.rainbowStamina.color.a : 0f),
            ("Energy Drink", () => Fx(screen.energySVFX)),
        };
        List<(float at, float[] shown)> seen = new List<(float, float[])>();
        string Now() => string.Join(", ", looks.Select(l => $"{l.name} {l.shown():0.00}"));
        bool AllOn() => looks.All(l => l.shown() > 0.99f);
        bool AllOff() => looks.All(l => l.shown() < 0.01f);
        float Least(float from) => seen.Where(s => s.at >= from).Select(s => s.shown.Min()).DefaultIfEmpty(-1f).Min();
        float Most(float from) => seen.Where(s => s.at >= from).Select(s => s.shown.Max()).DefaultIfEmpty(2f).Max();
        // The four effects, whether still on the scout or not.
        List<Affliction> Own() => Afflictions.afflictionList.Where(a => a is Affliction_Sunscreen || a is Affliction_FasterBoi || a is Affliction_AdjustColdOverTime || a is Affliction_InfiniteStamina).ToList();
        void Left(float seconds)
        {
            foreach (Affliction effect in Own())
            {
                effect.totalTime = effect.timeElapsed + seconds;
            }
        }

        DeathWatch watch = new DeathWatch(local) { EachFrame = () => seen.Add((Time.time, looks.Select(l => l.shown()).ToArray())) };
        IEnumerator Use(Item item)
        {
            yield return SpawnIntoHand(item);
            if (held != null)
            {
                yield return EatHeld();
            }
            if (item == items[0] && !local.data.wearingSunscreen)
            {
                yield return new WaitForSeconds(0.5f);
                yield return StepIntoSunscreen();
            }
            // As long as it takes to watch: the drinks would be over before.
            Left(Stretched);
        }
        IEnumerator UseAll()
        {
            foreach (Item item in items)
            {
                yield return Use(item);
            }
            yield return watch.Wait(3f, AllOn);
        }
        // The same effects, as the items give them.
        void GiveAll(float seconds)
        {
            Afflictions.AddAffliction(new Affliction_Sunscreen(seconds));
            Afflictions.AddAffliction(new Affliction_AdjustColdOverTime { statusPerSecond = -0.01f, totalTime = seconds });
            Afflictions.AddAffliction(new Affliction_InfiniteStamina(seconds));
            Afflictions.AddAffliction(new Affliction_FasterBoi { moveSpeedMod = 0.5f, climbSpeedMod = 1.5f, totalTime = seconds });
        }
        // Revived with nothing keeping its statuses off: the drowsiness that follows.
        float drowsy = 0f;
        IEnumerator ReviveDrowsy()
        {
            Protect(false);
            yield return watch.Revive();
            drowsy = Afflictions.GetCurrentStatus(Status.Drowsy);
            Protect(true);
            Afflictions.RemoveAffliction(Affliction.AfflictionType.DrowsyOverTime);
            ClearStatuses(Afflictions);
        }

        try
        {
            Protect(true);
            expectingDeath = true;
            yield return UntilUp(local);
            yield return MakeStandIn(watch.Other, watch.Place);

            // As in the game.
            ItemFixes.ShownPastDeath = true;
            yield return UseAll();
            Check("a Sunscreen, a Heat Pack, a Big Lollipop and an Energy Drink show on their living scout's screen", AllOn() && Own().Count == 4, $"{Now()}; {Own().Count} effects on the scout");
            watch.Die();
            yield return watch.WatchOther();
            Screenshot("looks-ghost-before");
            Check("without the fix they all stay on a dead player's screen, over the scout they watch (the bug)", watch.Watching && Least(watch.Died) > 0.99f, $"watching the other one {watch.Watching}; {Time.time - watch.Died:0.0} s after death: {Now()}, never under {Least(watch.Died):0.00}");
            yield return ReviveDrowsy();
            float drowsyInGame = drowsy;
            Check("revived, the scout's screen is clear (the game's own)", !local.data.dead && AllOff() && Own().Count == 0, $"{Now()}; {Own().Count} effects left");

            // The fix.
            ItemFixes.ShownPastDeath = false;
            yield return UseAll();
            bool shownAlive = AllOn();
            float[] ran = Own().Select(a => a.timeElapsed).ToArray();
            watch.Die();
            yield return watch.Wait(3f, AllOff);
            float gone = Time.time - watch.Died;
            yield return watch.WatchOther();
            Screenshot("looks-ghost-after");
            Check("with it they are off a dead player's screen within a second or so, and the bar is plainly the watched scout's", shownAlive && watch.Watching && gone < Faded && Most(watch.Died + Faded) < 0.01f && Mathf.Abs(watch.Share - DeathWatch.Stamina) < 0.03f,
                $"shown before {shownAlive}; gone {gone:0.00} s after death, from then on never over {Most(watch.Died + Faded):0.00}; the bar shows {watch.Share * 100f:0}% (the watched scout has {DeathWatch.Stamina * 100f:0}%)");
            Check("only their looks: the four effects themselves still run on the dead scout, as in the game", Own().Count == 4 && ran.Length == 4 && Own().Zip(ran, (a, then) => a.timeElapsed - then).All(s => s > 2f),
                string.Join(", ", Own().Zip(ran, (a, then) => $"{a.GetAfflictionType()} ran {a.timeElapsed - then:0.0} s since, {a.totalTime - a.timeElapsed:0} s more")));
            yield return ReviveDrowsy();
            Check("revived before they are over, the scout gets the Energy Drink's and the lollipop's drowsiness just as without the fix", drowsyInGame > 0.05f && Mathf.Abs(drowsy - drowsyInGame) <= 0.05f && AllOff() && Own().Count == 0,
                $"{drowsy * 100f:0.#} drowsiness 2 s after the revival, without the fix {drowsyInGame * 100f:0.#}; {Now()}");

            // Over while the scout is dead, and dead by turning into a zombie.
            GiveAll(Stretched);
            yield return watch.Wait(3f, AllOn);
            shownAlive = AllOn();
            watch.Die(zombie: true);
            Left(4f);
            yield return watch.WatchOther();
            yield return watch.Wait(1f);
            Check("a scout turned into a zombie: gone too, and nothing comes back when the effects run out", shownAlive && watch.Watching && Own().Count == 0 && Most(watch.Died + Faded) < 0.01f,
                $"shown before {shownAlive}; over {(Own().Count == 0 ? "by now" : "not yet")}, {Time.time - watch.Died:0.0} s after death; from {Faded:0.0} s on never over {Most(watch.Died + Faded):0.00}");
            yield return watch.Revive();

            // Taken as it dies: the looks are only coming up.
            GiveAll(Stretched);
            watch.Die();
            yield return watch.WatchOther();
            Check("taken in the moment of death they do not stay either", watch.Watching && Own().Count == 4 && Most(watch.Died + Faded) < 0.01f, $"from {Faded:0.0} s on never over {Most(watch.Died + Faded):0.00}: {Now()}");
            yield return watch.Revive();

            // Alive: knocked out they stay, and after a revival they show and end as ever.
            GiveAll(Stretched);
            yield return watch.Wait(3f, AllOn);
            local.photonView.RPC("RPCA_PassOut", RpcTarget.All);
            yield return watch.Wait(6f, () => local.data.fullyPassedOut);
            float outAt = Time.time;
            bool lay = local.data.fullyPassedOut && !local.data.dead;
            yield return watch.Wait(1.5f);
            float whileOut = Least(outAt);
            yield return watch.Wait(12f, () => local.data.fullyConscious);
            Check("a scout knocked out, not dead, keeps them as in the game", lay && local.data.fullyConscious && whileOut > 0.99f && AllOn(), $"knocked out {lay}, never under {whileOut:0.00} meanwhile; awake again: {Now()}");
            Left(1f);
            float ends = Time.time + 1f;
            yield return watch.Wait(5f, () => Own().Count == 0 && AllOff());
            Check("alive they still show until they run out, after a revival too", AllOff() && Time.time - ends < Faded, $"gone {Time.time - ends:0.0} s after their end: {Now()}");
            Afflictions.RemoveAffliction(Affliction.AfflictionType.DrowsyOverTime);
        }
        finally
        {
            ItemFixes.ShownPastDeath = false;
            foreach (Affliction effect in Own())
            {
                Afflictions.RemoveAffliction(effect);
            }
            Afflictions.RemoveAffliction(Affliction.AfflictionType.DrowsyOverTime);
            watch.End();
            Protect(true);
            expectingDeath = false;
        }
        yield return UntilUp(local);
    }

    /// <summary>
    /// The darkness of a real banana peel (17) ends with its scout's death, on the screen and in the sound: died in it, first
    /// with the fix off, then on (nor does it come back on a revival within its 20 s), and before it came. Blind Mode, which
    /// holds the same screen effect at its darkest, stays dark through a peel and a death.
    /// </summary>
    private IEnumerator DeathPeelCheck()
    {
        Character local = Local;
        Item peelItem = ItemByName("Berrynana Peel Yellow");
        if (!Rules.Enabled(Lvl.Hazards))
        {
            Info("the banana darkness after death is skipped", $"testing ascent {target} (it comes from 17)");
            yield break;
        }
        if (peelItem == null || !Scoutmaster.GetPrimaryScoutmaster(out Scoutmaster scoutmaster))
        {
            Fail("a banana peel, and the Scoutmaster whose screen effect darkens it", $"a peel {peelItem != null}");
            yield break;
        }
        UnityEngine.Audio.AudioMixer mixer = SettingsHandler.OriginalMixer;
        string Sound()
        {
            mixer.GetFloat("SFXVolume", out float sound);
            mixer.GetFloat("MusicVolume", out float music);
            return $"{sound:0.0} dB, music {music:0.0} dB";
        }
        float Dark() => scoutmaster.mat.GetFloat("_Strength");
        List<(float at, float dark, int muffled)> darkness = new List<(float, float, int)>();
        DeathWatch watch = new DeathWatch(local) { EachFrame = () => darkness.Add((Time.time, Dark(), A17_BananaDarkness.MuffledSources)) };
        float Darkest(float from) => darkness.Where(d => d.at >= from).Select(d => d.dark).DefaultIfEmpty(2f).Max();
        float Brightest(float from) => darkness.Where(d => d.at >= from).Select(d => d.dark).DefaultIfEmpty(-1f).Min();
        int Muffled(float from) => darkness.Where(d => d.at >= from).Select(d => d.muffled).DefaultIfEmpty(-1).Max();
        float slipped = 0f;
        IEnumerator Slip(float thenWait)
        {
            GameObject peel = SpawnInFront(peelItem, 1f);
            yield return watch.Wait(1f);
            peel.GetComponent<PhotonView>().RPC("RPCA_TriggerBanana", RpcTarget.All, local.refs.view.ViewID);
            slipped = Time.time;
            yield return watch.Wait(thenWait);
            if (peel != null)
            {
                PhotonNetwork.Destroy(peel);
            }
        }
        try
        {
            Protect(true);
            expectingDeath = true;
            yield return UntilUp(local);
            yield return MakeStandIn(watch.Other, watch.Place);
            string clear = Sound();

            // As in the game (this one is the mod's own).
            ItemFixes.ShownPastDeath = true;
            yield return Slip(5f);
            watch.Die();
            yield return watch.WatchOther();
            Screenshot("banana-ghost-before");
            Check("without the fix a banana peel's darkness stays on a dead player's screen, the sound muffled (17)", watch.Watching && Brightest(watch.Died) > 0.99f && A17_BananaDarkness.MuffledSources > 0,
                $"{Time.time - slipped:0.0} s after the slip, {Time.time - watch.Died:0.0} s after death: darkness {Dark():0.00}, {A17_BananaDarkness.MuffledSources} sounds muffled, {Sound()} (clear: {clear})");
            ItemFixes.ShownPastDeath = false;
            yield return watch.Revive();
            A17_BananaDarkness.Reset();
            scoutmaster.mat.SetFloat("_Strength", 0f);

            yield return Slip(5f);
            float before = Dark();
            watch.Die();
            yield return watch.Wait(4f, () => Dark() < 0.01f && A17_BananaDarkness.MuffledSources == 0);
            float gone = Time.time - watch.Died;
            yield return watch.WatchOther();
            Screenshot("banana-ghost-after");
            Check("with it the darkness and the muffling fade out as the scout dies, over before its player watches the others (17)", before > 0.99f && watch.Watching && gone < 2.2f && Darkest(watch.Died + 2.2f) < 0.01f && Muffled(watch.Died + 2.2f) == 0 && Sound() == clear,
                $"darkness {before:0.00} before; gone {gone:0.0} s after death, then never over {Darkest(watch.Died + 2.2f):0.00}, {Muffled(watch.Died + 2.2f)} sounds muffled, {Sound()} (clear: {clear})");
            yield return watch.Revive();
            yield return watch.Wait(1f);
            Check("revived within the peel's 20 s, it does not come back (17)", Time.time - slipped < 21f && Dark() < 0.01f && Darkest(watch.Died + 2.2f) < 0.01f && A17_BananaDarkness.Strength <= 0f, $"{Time.time - slipped:0.0} s after the slip: darkness {Dark():0.00}");

            yield return Slip(1f);
            watch.Die();
            yield return watch.WatchOther();
            Check("a scout who dies in the 3 s before the darkness comes never gets it (17)", watch.Watching && Time.time - slipped > 5f && Darkest(slipped) < 0.01f && Muffled(slipped) == 0, $"{Time.time - slipped:0.0} s after the slip: never over {Darkest(slipped):0.00}, {Muffled(slipped)} sounds muffled");
            yield return watch.Revive();

            // Blind Mode holds the same screen effect at its darkest, for a dead player too: its rule.
            // (The harness keeps it unseen for its other checks.)
            bool blind = ChallengeModes.Blind;
            ChallengeModes.Blind = BlindModeUnseen.Shown = true;
            yield return Slip(4.5f);
            watch.Die();
            yield return watch.WatchOther();
            float least = Brightest(slipped);
            bool blinding = ChallengeModes.Blinding;
            ChallengeModes.Blind = blind;
            yield return watch.Wait(1f);
            Check("Blind Mode stays dark through a banana peel and a death, as before, and clears once it is off", watch.Watching && blinding && least > 0.99f && Dark() < 0.01f,
                $"Blind Mode on {blinding}, then dead and watching the other one {watch.Watching}: never under {least:0.00} from the slip on; off: {Dark():0.00}");
            yield return watch.Revive();
        }
        finally
        {
            ItemFixes.ShownPastDeath = false;
            BlindModeUnseen.Shown = false;
            A17_BananaDarkness.Reset();
            watch.End();
            Protect(true);
            expectingDeath = false;
        }
        yield return UntilUp(local);
    }

    /// <summary>The sunscreen's cloud hangs a little ahead of the can and works on whoever is in it: step into it (the game's own warp).</summary>
    private IEnumerator StepIntoSunscreen()
    {
        Character local = Local;
        AOE cloud = FindObjectsByType<AOE>(FindObjectsSortMode.None)
            .Where(a => a != null && a.transform.root.name.StartsWith("VFX_Sunscreen", StringComparison.Ordinal))
            .OrderBy(a => Vector3.Distance(a.transform.position, local.Center))
            .FirstOrDefault();
        if (cloud == null)
        {
            yield break;
        }
        Info("the sunscreen's cloud", $"{Vector3.Distance(cloud.transform.position, local.Center):0.0} m from the scout, reach {cloud.range:0.#} m; the scout steps into it");
        Vector3 into = cloud.transform.position;
        if (Physics.Raycast(into + Vector3.up * 2f, Vector3.down, out RaycastHit floor, 6f, HelperFunctions.terrainMapMask))
        {
            into = floor.point + Vector3.up * 1.2f;
        }
        local.photonView.RPC("WarpPlayerRPC", RpcTarget.All, into, false);
        yield return new WaitForSeconds(1.5f);
    }
}
