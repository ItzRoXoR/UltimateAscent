using System;
using System.Collections;
using System.Linq;
using Peak.Afflictions;
using UltimateAscent.Features;
using UnityEngine;
using Zorro.Core;
using Status = CharacterAfflictions.STATUSTYPE;

namespace UltimateAscent.SmokeTest;

/// <summary>A ground snake's poison ends with the game's own poison over time: by a lit Faerie Lantern, by a cure (snakevenom).</summary>
internal sealed partial class Runner
{
    /// <summary>
    /// Bites as a snake's game gives them: one left alone, one while a Faerie Lantern is lit (the way a scout lights it),
    /// two in its light, and one before each of the poison cures is used. A tree snake's paralysis is not the lantern's to end.
    /// </summary>
    private IEnumerator SnakeVenomCheck()
    {
        Character local = Local;
        float whole = Snakes.GroundPoison * NewMobs.Strength * 100f;
        float step = whole / Snakes.GroundPoisonSeconds;
        Item lanternPrefab = ItemByName("Lantern_Faerie");
        if (lanternPrefab == null)
        {
            Fail("the Faerie Lantern is in the item database");
            yield break;
        }
        int Bite()
        {
            Snakes.Bitten(local, Snakes.Kind.Ground);
            return Snakes.PoisonByBite.Count - 1;
        }
        float Given(int bite) => Snakes.PoisonByBite[bite] * 100f;
        IEnumerator UntilGiven(int bite, float poison)
        {
            for (float until = Time.time + 5f; Time.time < until && Given(bite) < poison - 0.01f;)
            {
                yield return null;
            }
        }
        Action undo = CalmForMeasuring();
        try
        {
            // Left alone: all of it, natural recovery or not.
            Protect(false);
            ClearStatuses(Afflictions);
            int alone = Bite();
            yield return new WaitForSeconds(Snakes.GroundPoisonSeconds + 0.5f);
            Check($"a ground snake's bite left alone gives all its poison ({whole:0})", Mathf.Abs(Given(alone) - whole) < 0.1f, $"{Given(alone):0.0} poison");
            ClearStatuses(Afflictions);

            // Lit while the poison runs.
            yield return SpawnIntoHand(lanternPrefab);
            Item lantern = held;
            if (lantern == null)
            {
                yield break;
            }
            int running = Bite();
            yield return UntilGiven(running, step);
            lantern.StartUsePrimary();
            for (float until = Time.realtimeSinceStartup + 3f; Time.realtimeSinceStartup < until && !lantern.finishedCast;)
            {
                lantern.ContinueUsePrimary();
                yield return null;
            }
            lantern.CancelUsePrimary();
            StatusField field = lantern.GetComponentsInChildren<StatusField>(true).FirstOrDefault();
            for (float until = Time.time + 2f; Time.time < until && (field == null || !field.gameObject.activeInHierarchy || !field.characterInField);)
            {
                yield return null;
            }
            bool lit = field != null && field.gameObject.activeInHierarchy && field.characterInField;
            yield return null;
            float atLight = Given(running);
            float bar = Afflictions.GetCurrentStatus(Status.Poison) * 100f;
            yield return new WaitForSeconds(3.2f);
            float after = Given(running);
            float barAfter = Afflictions.GetCurrentStatus(Status.Poison) * 100f;
            Check("lighting a Faerie Lantern stops a ground snake's poison at once, and heals what has landed", lit && atLight >= step - 0.1f && atLight < whole && Mathf.Abs(after - atLight) < 0.01f && barAfter < bar,
                $"in its light {lit}; {atLight:0.0} poison given when lit, {after:0.0} 3.2 s later (of {whole:0}); on the bar {bar:0.0}, then {barAfter:0.0}");

            // Bitten in its light, twice; and the game's own poison over time, for comparison.
            ClearStatuses(Afflictions);
            float injury = Afflictions.GetCurrentStatus(Status.Injury) * 100f;
            int first = Bite();
            int second = Bite();
            float injuryTaken = Afflictions.GetCurrentStatus(Status.Injury) * 100f - injury;
            Afflictions.AddAffliction(new Affliction_PoisonOverTime(10f, 0f, 0.04f));
            yield return null;
            yield return null;
            bool gameCleared = !Afflictions.afflictionList.Any(a => a is Affliction_PoisonOverTime);
            SnakeParalysis.Bite(local);
            yield return new WaitForSeconds(2.2f);
            bool paralysed = SnakeParalysis.Left(local) > 0f;
            SnakeParalysis.Stop();
            Check("bites in a lit Faerie Lantern's light give their injury but no poison, as the game's own poison over time", Given(first) + Given(second) < 0.01f && injuryTaken > 0.1f && gameCleared,
                $"two bites: {injuryTaken:0.0} injury, {Given(first):0.0} and {Given(second):0.0} poison; the game's effect gone after two frames {gameCleared}");
            Check("a tree snake's paralysis goes on in a lit Faerie Lantern's light", paralysed, $"paralysed 2 s later {paralysed}");
            lantern.GetComponent<Lantern>()?.SnuffLantern();
            yield return PutAway(lanternPrefab);
            ClearStatuses(Afflictions);

            // The cures, each used as a scout uses it, a second into the poison; the game's own poison over time beside it.
            Info("items that take poison off", string.Join(", ", SingletonAsset<ItemDatabase>.Instance.itemLookup.Values
                .Where(i => i != null && i.GetComponentsInChildren<Action_ModifyStatus>(true).Any(m => m.statusType == Status.Poison && m.changeAmount < 0f)).Select(i => i.gameObject.name).OrderBy(n => n)));
            foreach ((string prefabName, string how) in new[]
            {
                ("FirstAidKit", "used"), ("Antidote", "used"), ("Cure-All", "used"), ("MedicinalRoot", "eaten"), ("Napberry", "fed"), ("HealingDart Variant", "darted"), ("HealingPuffShroom", "thrown at the feet"),
            })
            {
                Item cure = ItemByName(prefabName);
                if (cure == null)
                {
                    Info("a cure is not in the item database", prefabName);
                    continue;
                }
                for (float until = Time.time + 10f; Time.time < until && (local.data.passedOut || local.data.fallSeconds > 0f);)
                {
                    ClearStatuses(Afflictions);
                    yield return null;
                }
                var had = Afflictions.afflictionList.ToList();
                int cured = Bite();
                yield return UntilGiven(cured, step);
                Affliction_PoisonOverTime games = new Affliction_PoisonOverTime(30f, 0f, 0.0001f);
                Afflictions.AddAffliction(games);
                float last = Given(cured);
                float unchangedFrom = Time.time;
                bool Stopped()
                {
                    if (Given(cured) != last)
                    {
                        last = Given(cured);
                        unchangedFrom = Time.time;
                    }
                    return Time.time - unchangedFrom > 1.5f;
                }
                yield return UseCure(local, cure, how, Stopped);
                float used = Given(cured);
                bool gamesGone = !Afflictions.afflictionList.Any(a => a is Affliction_PoisonOverTime);
                ClearStatuses(Afflictions);
                yield return new WaitForSeconds(2.2f);
                // These two take the poison off the bar, but leave the game's own poison over time running, and so the bite's.
                bool barOnly = prefabName == "Napberry" || prefabName == "HealingDart Variant";
                bool stopped = Mathf.Abs(Given(cured) - used) < 0.01f;
                Check($"a {Plain(cure.GetItemName())} ({how}) {(barOnly ? "does not stop" : "stops")} a ground snake's poison, as the game's own", used >= step - 0.1f && used < whole - step && stopped == !barOnly && gamesGone == !barOnly,
                    $"{used:0.0} poison given when used, {Given(cured):0.0} 2.2 s later (of {whole:0}); the game's own poison over time ended by it too: {gamesGone}");
                Snakes.Venom.EndAll();
                foreach (Affliction brought in Afflictions.afflictionList.Where(a => !had.Contains(a)).ToList())
                {
                    Afflictions.RemoveAffliction(brought);
                }
                if (how != "thrown at the feet")
                {
                    yield return PutAway(cure);
                }
                ClearStatuses(Afflictions);
            }
        }
        finally
        {
            Snakes.Venom.EndAll();
            undo();
            Protect(true);
        }
    }
}
