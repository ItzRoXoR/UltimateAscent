using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using Photon.Pun;
using UltimateAscent.Core;
using UltimateAscent.Features;
using UnityEngine;
using Zorro.Core;

namespace UltimateAscent.SmokeTest;

/// <summary>From ascent 8 luggage holds no Flares (see <see cref="FlareLoot"/>; flareloot).</summary>
internal sealed partial class Runner
{
    /// <summary>How many times each kind of luggage is filled for one count.</summary>
    private const int FlareFills = 2000;

    private static bool IsFlare(GameObject thing) => thing != null && thing.TryGetComponent(out Flare _);

    private IEnumerator FlareLootCheck()
    {
        List<Item> flares = SingletonAsset<ItemDatabase>.Instance.itemLookup.Values.Where(i => i != null && IsFlare(i.gameObject)).ToList();
        Item bandages = ItemByName("Bandages");
        if (flares.Count == 0 || bandages == null)
        {
            Fail("the Flare and the Bandages are in the game", $"Flares {flares.Count}, Bandages {bandages != null}");
            yield break;
        }
        Item flare = flares[0];
        LootData.PopulateLootData();
        Info("the Flares in the game and the loot tables they are in", $"{string.Join(", ", flares.Select(f => $"{f.gameObject.name} ({f.GetComponent<LootData>()?.Rarity})"))}: "
            + string.Join(", ", LootData.AllSpawnWeightData.Where(t => t.Value.ContainsKey(flare.itemID)).Select(t => $"{t.Key} {100f * t.Value[flare.itemID] / t.Value.Values.Sum():0.0}%"))
            + "; loose spawners that draw from those: " + string.Join(", ", UnityEngine.Object.FindObjectsByType<Spawner>(FindObjectsInactive.Include, FindObjectsSortMode.None)
                .Where(s => s != null && !(s is Luggage) && s.gameObject.scene.IsValid() && s.spawnMode != Spawner.SpawnMode.SingleItem
                    && LootData.AllSpawnWeightData.TryGetValue(s.GetSpawnPool(), out Dictionary<ushort, int> table) && table.ContainsKey(flare.itemID))
                .GroupBy(s => $"{s.gameObject.name}/{s.GetSpawnPool()}").Select(g => $"{g.Count()} x {g.Key}").DefaultIfEmpty("none")));

        // One of each kind of luggage on this map, whichever part of the climb it is in.
        List<Luggage> kinds = UnityEngine.Object.FindObjectsByType<Luggage>(FindObjectsInactive.Include, FindObjectsSortMode.None)
            .Where(l => l != null && l.gameObject.scene.IsValid() && l.GetSpawnPool() != SpawnPool.None && l.GetSpawnSpots().Count > 0)
            .GroupBy(l => $"{l.displayName}/{l.GetSpawnPool()}").OrderBy(g => g.Key).Select(g => g.First()).ToList();

        BepInEx.Configuration.ConfigEntry<bool> ascent8 = UltimateAscent.Plugin.Ascent8;
        BepInEx.Configuration.ConfigFile file = UltimateAscent.Plugin.Instance.Config;
        bool saves = file.SaveOnConfigSet, switchWas = ascent8.Value;
        file.SaveOnConfigSet = false;
        try
        {
            // Filled as the game fills it, all of a count in one frame: nothing else sees the ascent it is counted for.
            foreach ((string what, int ascent, bool custom, bool on, bool wanted) in new[]
            {
                ("on ascent 7", 7, false, true, true),
                ("on ascent 8", 8, false, true, false),
                ($"on ascent {target}", target, false, true, false),
                ("in a custom run with no ascent picked", 0, true, true, true),
                ("in a custom run on ascent 8", 8, true, true, false),
                ($"on ascent {target} with the \"Ascent 8\" switch off", target, false, false, true),
            })
            {
                int climbed = Ascents._currentAscent;
                bool wasCustom = RunSettings._isCustomRun;
                int empty = 0, items = 0, got = 0;
                List<string> each = new List<string>();
                try
                {
                    Ascents._currentAscent = ascent;
                    RunSettings._isCustomRun = custom;
                    ascent8.Value = on;
                    HostOptions.Invalidate();
                    foreach (Luggage luggage in kinds)
                    {
                        int here = 0;
                        for (int fill = 0; fill < FlareFills; fill++)
                        {
                            int spots = luggage.GetSpawnSpots().Count;
                            List<GameObject> things = luggage.GetObjectsToSpawn(spots, luggage.canRepeatSpawns);
                            here += things.Count(IsFlare);
                            items += things.Count(t => t != null);
                            empty += spots - things.Count(t => t != null);
                        }
                        got += here;
                        if (here > 0)
                        {
                            each.Add($"{luggage.displayName}/{luggage.GetSpawnPool()} {100f * here / FlareFills:0.0}%");
                        }
                    }
                }
                finally
                {
                    Ascents._currentAscent = climbed;
                    RunSettings._isCustomRun = wasCustom;
                    ascent8.Value = switchWas;
                    HostOptions.Invalidate();
                }
                Check($"{what} luggage {(wanted ? "holds Flares, as in the game" : "holds no Flares")}, and no spot in it stays empty", (got > 0) == wanted && empty == 0,
                    $"{kinds.Count} kinds of luggage filled {FlareFills} times each: {got} Flares among {items} items, {empty} empty spots{(each.Count > 0 ? "; how often one is in: " + string.Join(", ", each) : "")}");
                yield return null;
            }

            // The Alpine's own tables still come out at their averages with the Flare gone.
            AlpineLoot.Tables();
            if (AlpineLoot.Expected.Count > 0)
            {
                Check("the Alpine still holds its stoves, Lanterns, Heat Packs, milk and Torches on average",
                    AlpineLoot.Targets.All(t => !AlpineLoot.Expected.TryGetValue(t.prefab, out float expected) || Mathf.Abs(expected - t.count) < 0.05f),
                    string.Join(", ", AlpineLoot.Targets.Select(t => $"{t.prefab} {(AlpineLoot.Expected.TryGetValue(t.prefab, out float expected) ? expected.ToString("0.00") : "-")} of {t.count:0.##}")));
            }
            else
            {
                Info("the Alpine's averages", "no Alpine on this map");
            }

            // Two suitcases opened the game's way, their table nearly all Flares: what is in it now, and with the switch off.
            Dictionary<ushort, int> table2 = new Dictionary<ushort, int> { [flare.itemID] = 1000000, [bandages.itemID] = 1 };
            List<Item> now = null, off = null;
            yield return OpenWith(table2, "Flares and Bandages", items => now = items);
            ascent8.Value = false;
            HostOptions.Invalidate();
            yield return OpenWith(table2, "Flares and Bandages (the \"Ascent 8\" switch off)", items => off = items);
            Check($"a suitcase opened on ascent {target} gives no Flare even from a table of nearly nothing else; with the \"Ascent 8\" switch off the next one does",
                now != null && now.Count > 0 && now.All(i => !IsFlare(i.gameObject)) && off != null && off.Any(i => IsFlare(i.gameObject)),
                $"gave {(now == null ? "-" : Names(now))}; with the switch off {(off == null ? "-" : Names(off))}");
            foreach (Item item in (now ?? new List<Item>()).Concat(off ?? new List<Item>()).Where(i => i != null && i.photonView != null))
            {
                PhotonNetwork.Destroy(item.gameObject);
            }
        }
        finally
        {
            ascent8.Value = switchWas;
            HostOptions.Invalidate();
            file.SaveOnConfigSet = saves;
        }
    }
}
