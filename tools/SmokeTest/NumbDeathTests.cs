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
using Zorro.Core;

namespace UltimateAscent.SmokeTest;

/// <summary>Numbness ends with its scout's death, so a dead player sees the bars of those they watch (numbdeath, only when asked).</summary>
internal sealed partial class Runner
{
    /// <summary>How often the screen's bar was hidden and shown again by numbness.</summary>
    [HarmonyPatch(typeof(GUIManager))]
    private static class NumbScreen
    {
        internal static int Hidden, Shown;

        [HarmonyPostfix, HarmonyPatch(nameof(GUIManager.StartNumb))]
        private static void Hides() => Hidden++;

        [HarmonyPostfix, HarmonyPatch(nameof(GUIManager.StopNumb))]
        private static void Shows() => Shown++;
    }

    /// <summary>
    /// A Shroomberry that numbs is eaten the game's way, its scout dies by the game's own call and watches another one (a
    /// stand-in that keeps 60% of its stamina), first with the fix off, then on: numb as it dies, dead before the mushroom
    /// works, turned into a zombie, and (22) numb from the spores. A living scout, knocked out too, stays numb till it runs
    /// out, and one revived can be numb again.
    /// </summary>
    private IEnumerator NumbDeathCheck()
    {
        const int Numbing = 9;
        Character local = Local;
        GUIManager screen = GUIManager.instance;
        CanvasGroup bar = screen.staminaCanvasGroup, picture = screen.mushroomsCanvasGroup;
        MushroomManager table = MushroomManager.instance;
        List<Item> items = SingletonAsset<ItemDatabase>.Instance.itemLookup.Values.Where(i => i != null).ToList();
        List<Item> shrooms = items.Where(i => i.GetComponent<Action_RandomMushroomEffect>() != null).OrderBy(i => i.gameObject.name).ToList();
        if (bar == null || picture == null || table == null || shrooms.Count == 0)
        {
            Fail("the stamina bar, the mushrooms shown in its place, and a Shroomberry", $"{bar != null}, {picture != null}, {table != null}, {shrooms.Count}");
            yield break;
        }
        Item shroom = shrooms[0];
        int[] effects = table.mushroomEffects.ToArray();
        int kind = shroom.GetComponent<Action_RandomMushroomEffect>().mushroomTypeIndex % effects.Length;
        Info("what numbs a scout", string.Join(", ", items.Where(i => i.GetComponent<Action_Numb>() != null).Select(i => $"{i.gameObject.name} {i.GetComponent<Action_Numb>().numbAmount:0} s"))
            + $"; {shrooms.Count} mushrooms with a random effect ({string.Join(", ", shrooms.Select(i => $"{i.gameObject.name} {effects[i.GetComponent<Action_RandomMushroomEffect>().mushroomTypeIndex % effects.Length]}"))}; {Numbing} numbs)");

        List<(float at, float bar, float picture)> seen = new List<(float, float, float)>();
        Affliction Numbness() => Afflictions.HasAfflictionType(Affliction.AfflictionType.Numb, out Affliction numb) ? numb : null;
        float Least(float from) => seen.Where(s => s.at >= from).Select(s => s.bar).DefaultIfEmpty(-1f).Min();
        float Most(float from) => seen.Where(s => s.at >= from).Select(s => s.bar).DefaultIfEmpty(2f).Max();
        float Pictured(float from) => seen.Where(s => s.at >= from).Select(s => s.picture).DefaultIfEmpty(0f).Max();
        string Left() => Numbness() is Affliction numb ? $"numb for {numb.totalTime - numb.timeElapsed:0} s more" : "not numb";

        // The bar as it is on the screen, every frame.
        DeathWatch watch = new DeathWatch(local) { EachFrame = () => seen.Add((Time.time, bar.gameObject.activeInHierarchy ? bar.alpha : 0f, picture.gameObject.activeInHierarchy ? picture.alpha : 0f)) };
        IEnumerator Eat()
        {
            yield return SpawnIntoHand(shroom);
            if (held != null)
            {
                yield return EatHeld();
            }
        }
        IEnumerator GetNumb(float seconds)
        {
            Afflictions.AddAffliction(new Affliction_Numb { totalTime = seconds });
            yield return watch.Wait(3f, () => bar.alpha < 0.001f);
        }

        Harmony counting = new Harmony("UltimateAscent.SmokeTest.numbdeath");
        try
        {
            counting.CreateClassProcessor(typeof(NumbScreen)).Patch();
            Protect(true);
            expectingDeath = true;
            yield return UntilUp(local);
            yield return MakeStandIn(watch.Other, watch.Place);
            table.mushroomEffects[kind] = Numbing;
            float wanted = Rules.Enabled(Lvl.WorseItems) ? 120f : 60f;

            // The bug: numb as it dies.
            ItemFixes.ShownPastDeath = true;
            yield return Eat();
            yield return watch.Wait(6f, () => Numbness() != null && bar.alpha < 0.001f);
            float full = Numbness() is Affliction eaten ? eaten.totalTime : 0f;
            Check($"a Shroomberry that numbs hides its living scout's bar for {wanted:0} s, mushrooms in its place", Mathf.Approximately(full, wanted) && bar.alpha < 0.001f && picture.alpha > 0.99f,
                $"{shroom.gameObject.name} eaten; {Left()} of {full:0}, the bar at {bar.alpha:0.00}, the mushrooms at {picture.alpha:0.00}");
            watch.Die();
            yield return watch.WatchOther();
            Screenshot("numb-ghost-before");
            Check("without the fix a player who died numb sees nobody's bar (the bug)", watch.Watching && Numbness() != null && Most(watch.Died) < 0.001f && Pictured(watch.Died) > 0.99f,
                $"watching the other one {watch.Watching}; {Time.time - watch.Died:0.0} s after death {Left()}, the bar never above {Most(watch.Died):0.00}, the mushrooms {Pictured(watch.Died):0.00}");
            yield return watch.Revive();
            Check("revived, the scout has its bar back (the game's own)", !local.data.dead && Numbness() == null && bar.alpha > 0.99f, $"{Left()}, the bar at {bar.alpha:0.00}");

            // The bug's other way: dead before the mushroom works.
            yield return Eat();
            NumbScreen.Hidden = NumbScreen.Shown = 0;
            watch.Die();
            yield return watch.WatchOther();
            Check("without the fix a Shroomberry still hides the bar of a player who died in the 3 s before it works (the bug)", watch.Watching && NumbScreen.Hidden == 1 && Numbness() != null && bar.alpha < 0.001f,
                $"it worked {NumbScreen.Hidden} time after death; {Left()}, the bar at {bar.alpha:0.00} {Time.time - watch.Died:0.0} s after death");
            yield return watch.Revive();

            // The fix: numb as it dies.
            ItemFixes.ShownPastDeath = false;
            yield return Eat();
            yield return watch.Wait(6f, () => Numbness() != null && bar.alpha < 0.001f);
            bool numbAlive = Numbness() != null && bar.alpha < 0.001f;
            watch.Die();
            yield return watch.Wait(3f, () => bar.alpha > 0.99f && !picture.gameObject.activeInHierarchy);
            float back = Time.time - watch.Died;
            yield return watch.WatchOther();
            Screenshot("numb-ghost-after");
            Check("a player who dies numb has the bar back within a second or so, and it shows the scout they watch", numbAlive && watch.Watching && back < 1.5f && Numbness() == null && Least(watch.Died + 1.5f) > 0.99f && Pictured(watch.Died + 1.5f) < 0.001f && Mathf.Abs(watch.Share - DeathWatch.Stamina) < 0.03f,
                $"numb before {numbAlive}; back after {back:0.00} s, from then on never under {Least(watch.Died + 1.5f):0.00}, the mushrooms at most {Pictured(watch.Died + 1.5f):0.00}; {Left()}; it shows {watch.Share * 100f:0}% (the watched scout has {DeathWatch.Stamina * 100f:0}%)");
            yield return watch.Revive();
            Check("revived after that, the bar is the scout's own again", !local.data.dead && bar.alpha > 0.99f && !picture.gameObject.activeInHierarchy, $"{Left()}, the bar at {bar.alpha:0.00}");

            // The fix: dead before the mushroom works.
            yield return Eat();
            NumbScreen.Hidden = NumbScreen.Shown = 0;
            watch.Die();
            yield return watch.WatchOther();
            Check("a Shroomberry eaten just before death does not take the bar away afterwards", watch.Watching && NumbScreen.Hidden == 1 && NumbScreen.Shown == 1 && Numbness() == null && Least(watch.Died) > 0.9f && Pictured(watch.Died) < 0.1f,
                $"it worked {NumbScreen.Hidden} time after death and was ended {NumbScreen.Shown}; the bar never under {Least(watch.Died):0.000}, the mushrooms at most {Pictured(watch.Died):0.000}; {Left()}");
            yield return watch.Revive();

            // Alive: knocked out it stays, and it runs out by itself.
            yield return GetNumb(60f);
            local.photonView.RPC("RPCA_PassOut", RpcTarget.All);
            yield return watch.Wait(6f, () => local.data.fullyPassedOut);
            float outAt = Time.time;
            bool lay = local.data.fullyPassedOut && !local.data.dead;
            yield return watch.Wait(2f);
            float whileOut = Most(outAt);
            yield return watch.Wait(12f, () => local.data.fullyConscious);
            Check("a scout knocked out, not dead, stays numb as in the game", lay && local.data.fullyConscious && Numbness() != null && whileOut < 0.001f && bar.alpha < 0.001f,
                $"knocked out {lay}, the bar never above {whileOut:0.00} meanwhile; awake again {Left()}");
            if (Numbness() is Affliction last)
            {
                last.timeElapsed = last.totalTime - 1f;
            }
            float ends = Time.time + 1f;
            yield return watch.Wait(5f, () => Numbness() == null && bar.alpha > 0.99f);
            Check("numbness still runs out by itself, and the bar comes back (after a revival too)", Numbness() == null && bar.alpha > 0.99f && Time.time - ends < 1.6f, $"back {Time.time - ends:0.0} s after its end");

            // Dead by turning into a zombie.
            yield return GetNumb(60f);
            watch.Die(zombie: true);
            yield return watch.WatchOther();
            Check("a player whose numb scout turned into a zombie sees the bars too", watch.Watching && Numbness() == null && Least(watch.Died + 1.5f) > 0.99f, $"{Left()}, the bar never under {Least(watch.Died + 1.5f):0.00} from 1.5 s on");
            yield return watch.Revive();

            if (Rules.Enabled(Lvl.UniqueAilments))
            {
                A22_Episodes.StartSpores(local);
                yield return watch.Wait(3f, () => bar.alpha < 0.001f);
                bool spored = Numbness() != null && bar.alpha < 0.001f;
                watch.Die();
                yield return watch.WatchOther();
                Check("the spores' numbness ends with the scout too (22)", spored && watch.Watching && Numbness() == null && Least(watch.Died + 1.5f) > 0.99f, $"numb before {spored}; {Left()}, the bar never under {Least(watch.Died + 1.5f):0.00} from 1.5 s on");
                yield return watch.Revive();
            }
        }
        finally
        {
            counting.UnpatchSelf();
            ItemFixes.ShownPastDeath = false;
            table.mushroomEffects[kind] = effects[kind];
            Afflictions.RemoveAffliction(Affliction.AfflictionType.Numb);
            watch.End();
            expectingDeath = false;
        }
        yield return UntilUp(local);
    }
}
