using System.Collections;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using Photon.Pun;
using UltimateAscent.Core;
using UnityEngine;
using Zorro.Core;

namespace UltimateAscent.Features;

/// <summary>
/// Ascent 17: zombies dressed as scouts wait at the top of the peak (<see cref="PeakHill"/>: the hill after the Kiln or
/// the Citadel), by the statue the gems go in and on the rocks around the peak. Fifteen places are picked for each climb
/// by the host once a scout is near enough for the hill to be in the map, all on level ground with room round it: five on
/// the ledges of the hill's rocks, off its top (<see cref="PeakHill.Ledges"/>: anywhere, 6 m apart), three by the statue
/// (the nearest it, 4 m apart), the rest at the very top (<see cref="PeakHill.TopGround"/>: the highest, 4 m apart,
/// closer where the top is small; where it has too little room, more by the statue, and where the rocks have too few
/// ledges, more at the top); the hill's bee swarms are put out then too (<see cref="ScatteredBees"/>). Each place gets its zombie as a scout comes within the game's own zombie
/// spawning range (the game removes zombies with nobody within 100 m), so they wait asleep like the game's; one the
/// game took away that way comes back when a scout does, a dead one (or one that fell off the mountain) does not. Until then one wakes as a scout looks at it,
/// but whoever comes within 10 m of the statue wakes them all, and all go for the scouts, whether they see one or not
/// (<see cref="Rouse"/>); those already after one stay after them. Half wear one look, half the other:
/// <list type="bullet">
/// <item>yellow skin, the Fairy outfit and hat (the flower), sparkling eyes, a toothy grin, freckles;</item>
/// <item>lime skin, the green tee with cargo shorts, the Sprout hat, solid angry eyes, a small frown, freckles.</item>
/// </list>
/// No sash and no medal, and none of the game's zombie mushrooms growing on them (they would hide the hats). Every
/// player's game dresses them (the look comes with the zombie); a player who has the game's zombie phobia setting on
/// sees the game's mushroom men instead. Otherwise they are the game's zombies, with ascent 17's zombie rules but one: they do
/// not burst after a missed jump (<see cref="ZombieBursts"/>).
/// </summary>
internal static class PeakZombies
{
    internal const string Marker = "UltimateAscent.peakzombie";
    internal const int Count = 15;
    internal const int ByStatue = 3;
    internal const int OnRocks = 5;
    private const float Apart = 4f;
    private const float RocksApart = 6f;
    private const string ZombiePrefab = "MushroomZombie";

    /// <summary>The time between two zombies put on the hill (s): all fifteen are there 2 s after a scout has come near.</summary>
    private const float BetweenTwo = 0.13f;

    /// <summary>A scout this near the statue the gems go in (m) wakes them all...</summary>
    internal const float StatueWakes = 10f;

    /// <summary>...for so long (s) that those the game had put away come back and wake too...</summary>
    private const float RousedFor = 8f;

    /// <summary>...wherever they are on the hill (its farthest rocks lie some 180 m out): up to so far from a scout (m; the game puts away any zombie with nobody within 100 m).</summary>
    internal const float RousedReach = 250f;

    /// <summary>One that falls (m/s) so far under the lowest of the places (m) has fallen off the mountain: it does not come back, like a dead one.</summary>
    private const float FallenUnder = 25f, Falls = 15f;

    /// <summary>How often, and how many times, the hill is looked for while a scout is near it and it is not found.</summary>
    private const float LookAgain = 10f;
    private const int MostLooks = 6;

    /// <summary>A look: indices into the game's skins, eyes, mouths, accessories, outfits and hats.</summary>
    internal sealed class Look
    {
        internal string Skin, Eyes, Mouth, Accessory, Fit, Hat;
    }

    internal static readonly Look[] Looks =
    {
        new Look { Skin = "Skin_Yellow", Eyes = "Eye_Anime", Mouth = "Mouth_Teeth", Accessory = "Accessory_Face_Paint", Fit = "Fit_Fairy", Hat = "Hat_34_Fairy" },
        new Look { Skin = "Skin_Lime", Eyes = "Eye_Aggro", Mouth = "Mouth_Sad", Accessory = "Accessory_Face_Paint", Fit = "Fit_GreenTeeCargo", Hat = "Hat_35_Sprout" },
    };

    private static bool On => Rules.Enabled(Lvl.Hazards);

    /// <summary>The places of this climb (host).</summary>
    internal static readonly List<Vector3> Places = new List<Vector3>();

    /// <summary>Each place's zombie while it is there, and the places whose zombie has died (killed, or its time up).</summary>
    private static readonly Dictionary<int, MushroomZombie> standing = new Dictionary<int, MushroomZombie>();
    internal static readonly HashSet<int> dead = new HashSet<int>();
    private static bool hillDone;
    private static int looks;
    private static float nextPick;
    private static float nextLook;
    private static float spawnRange = -1f;

    /// <summary>Until when all are to wake, and those that were woken by the statue: once up, they go for a scout at once.</summary>
    private static float rousedUntil;
    private static readonly HashSet<MushroomZombie> roused = new HashSet<MushroomZombie>();

    /// <summary>The zombies this game has dressed (for the tests).</summary>
    internal static int Dressed;

    internal static void Reset()
    {
        Places.Clear();
        standing.Clear();
        dead.Clear();
        hillDone = false;
        looks = 0;
        nextPick = 0f;
        nextLook = 0f;
        rousedUntil = 0f;
        roused.Clear();
        PeakHill.Reset();
    }

    internal static bool IsPeakZombie(MushroomZombie zombie, out int look)
    {
        look = 0;
        object[] data = zombie != null && zombie.photonView != null ? zombie.photonView.InstantiationData : null;
        if (data == null || data.Length < 2 || data[0] as string != Marker || !(data[1] is int index))
        {
            return false;
        }
        look = Mathf.Clamp(index, 0, Looks.Length - 1);
        return true;
    }

    /// <summary>Host; every frame.</summary>
    internal static void Tick()
    {
        if (!On || !Rules.IsHost || !PhotonNetwork.InRoom || !MapHandler.ExistsAndInitialized || LoadingScreenHandler.loading || Time.time < nextLook)
        {
            return;
        }
        nextLook = Time.time + 0.5f;
        // The hill, once a scout is near enough for it to be in the map: its zombie places and its bees, once a climb.
        if (!hillDone && looks < MostLooks && Time.time >= nextPick && PeakHill.ScoutNear())
        {
            nextPick = Time.time + LookAgain;
            looks++;
            Piecemeal.Begin("the peak's zombies and bees", OnTheHill(), () => MapHandler.ExistsAndInitialized);
        }
        if (!Rules.Hazard(RunSettings.SETTINGTYPE.Hazard_Zombies))
        {
            return;
        }
        if (AtTheStatue())
        {
            if (Time.time > rousedUntil)
            {
                Plugin.Debug("Ascent 17: a scout by the statue the gems go in: the peak's zombies wake.");
            }
            rousedUntil = Time.time + RousedFor;
        }
        bool all = Time.time <= rousedUntil;
        if (all)
        {
            Rouse();
        }
        Transform summit = PeakHill.Summit();
        float range = all ? RousedReach : SpawnRange();
        float lowest = Places.Count > 0 ? Places.Min(p => p.y) : 0f;
        for (int i = 0; i < Places.Count; i++)
        {
            // A zombie the game took away with nobody near (not dead) comes back when a scout does; a dead one does not, nor one that fell off.
            if (standing.TryGetValue(i, out MushroomZombie there) && there != null)
            {
                if (there.currentState == MushroomZombie.State.Dead || there.character.Center.y < lowest - FallenUnder && there.character.refs.hip.Rig.linearVelocity.y < -Falls)
                {
                    dead.Add(i);
                }
                continue;
            }
            if (dead.Contains(i) || !Character.AllCharacters.Any(c => c != null && !c.isBot && Vector3.Distance(c.Center, Places[i]) <= range))
            {
                continue;
            }
            Vector3 away = Places[i] - (summit != null ? summit.position : Places[i]);
            away.y = 0f;
            Quaternion facing = away.sqrMagnitude > 0.01f ? Quaternion.LookRotation(-away.normalized) : Quaternion.identity;
            GameObject made = PhotonNetwork.Instantiate(ZombiePrefab, Places[i] + Vector3.up * 0.1f, facing, 0, new object[] { Marker, i % Looks.Length });
            standing[i] = made != null ? made.GetComponent<MushroomZombie>() : null;
            if (all && standing[i] != null)
            {
                roused.Add(standing[i]);
            }
            Plugin.Debug($"Ascent 17: a zombie on the peak's hill ({i + 1} of {Places.Count}).");
            // One at a time (each is a whole scout, 15-25 ms): with one in every frame the game would stutter for half a second.
            nextLook = Time.time + BetweenTwo;
            return;
        }
    }

    /// <summary>A living scout is within 10 m of the statue the gems go in.</summary>
    private static bool AtTheStatue()
    {
        Peak.ScoutStatue statue = PeakHill.Statue;
        if (statue == null)
        {
            return false;
        }
        Vector3 at = statue.transform.position;
        return Character.AllCharacters.Any(c => c != null && !c.isBot && !c.data.dead && Vector3.Distance(c.Center, at) <= StatueWakes);
    }

    /// <summary>Every zombie of the peak's that sleeps wakes up; one already after a scout stays after them.</summary>
    private static void Rouse()
    {
        foreach (MushroomZombie zombie in ZombieManager.Instance.zombies)
        {
            if (zombie == null || !zombie.photonView.IsMine || zombie.currentState == MushroomZombie.State.Dead || !IsPeakZombie(zombie, out _) || !roused.Add(zombie) && zombie.currentState != MushroomZombie.State.Sleeping)
            {
                continue;
            }
            if (zombie.currentState != MushroomZombie.State.Sleeping)
            {
                ZombieTargets.StayAfter(zombie);
            }
            else if (zombie.visible)
            {
                // (Just put there, it is not to be seen yet: next time.)
                zombie.WakeUpFromSleep();
            }
        }
    }

    /// <summary>One the statue woke goes for scouts from further off than the others (<see cref="ZombieTargets"/>).</summary>
    internal static bool Roused(MushroomZombie zombie) => roused.Count > 0 && roused.Contains(zombie);

    /// <summary>The game puts away a zombie with no scout within 100 m (asleep: 45 m): not one the statue woke, on its way across the hill.</summary>
    [HarmonyPatch(typeof(MushroomZombie), nameof(MushroomZombie.ReadyToDisable))]
    private static class NotPutAway
    {
        private static void Postfix(MushroomZombie __instance, ref bool __result)
        {
            if (__result && __instance.currentState != MushroomZombie.State.Dead && Roused(__instance)
                && Character.AllCharacters.Any(c => c != null && !c.isBot && Vector3.Distance(c.Center, __instance.character.Center) <= RousedReach))
            {
                __result = false;
            }
        }
    }

    /// <summary>The game's zombie looks about for two seconds once it is up, and then waits until it sees a scout; one the statue woke does not.</summary>
    [HarmonyPatch(typeof(MushroomZombie), nameof(MushroomZombie.DoIdle))]
    private static class StraightAfterThem
    {
        private static bool Prefix(MushroomZombie __instance)
        {
            if (!roused.Contains(__instance))
            {
                return true;
            }
            __instance.TryLookForTarget();
            if (__instance.currentTarget == null)
            {
                return true;
            }
            __instance.StartChasing();
            return false;
        }
    }

    /// <summary>How near a scout comes before a zombie is put there (the game's own zombie spawning range).</summary>
    private static float SpawnRange()
    {
        if (spawnRange < 0f)
        {
            GameObject prefab = Resources.Load<GameObject>(ZombiePrefab);
            MushroomZombie zombie = prefab != null ? prefab.GetComponent<MushroomZombie>() : null;
            spawnRange = zombie != null && zombie.distanceToEnable > 0f ? zombie.distanceToEnable : 60f;
        }
        return spawnRange;
    }

    /// <summary>The hill's ground (one pass over it, a little every frame): fifteen places for the zombies, at its top, by the statue and on its rocks, and the bee swarms.</summary>
    internal static IEnumerator OnTheHill()
    {
        PeakHill.Found hill = new PeakHill.Found();
        yield return PeakHill.LookOver(hill);
        if (hillDone)
        {
            // (Looked over twice: the first look had to wait for its turn.)
            yield break;
        }
        List<Vector3> onRocks = PeakHill.Spread(hill.Ledges, OnRocks, RocksApart);
        List<Vector3> atStatue = PeakHill.InTurn(hill.ByStatue, ByStatue, Apart);
        List<Vector3> onTop = PeakHill.InTurn(hill.Top, Count - atStatue.Count - onRocks.Count, Apart);
        if (onTop.Count + atStatue.Count + onRocks.Count < Count)
        {
            // The top has too little room: more by the statue.
            atStatue = PeakHill.InTurn(hill.ByStatue, Count - onTop.Count - onRocks.Count, Apart);
        }
        Places.Clear();
        Places.AddRange(onTop);
        Places.AddRange(atStatue);
        Places.AddRange(onRocks);
        Plugin.Log.LogInfo($"Ascent 17: the peak's hill: {hill.GroundSaid}; its top: {hill.TopSaid}; its rocks: {hill.LedgesSaid}; {Places.Count} places for zombies "
            + $"({onTop.Count} at the top, {atStatue.Count} by the statue, {onRocks.Count} on the rocks).");
        if (hill.Ground.Count == 0)
        {
            yield break;
        }
        hillDone = true;
        yield return null;
        yield return ScatteredBees.SpawnOnHill(hill.Ground.Select(h => h.point).ToList(), Places);
    }

    /// <summary>
    /// Every game gives a peak zombie ascent 17's zombie rules (no spawner of the game's makes it, which is where the others
    /// get them) and dresses it once it has set itself up (the game's own setup takes a frame).
    /// </summary>
    [HarmonyPatch(typeof(MushroomZombie), "Start")]
    private static class DressedOnStart
    {
        private static void Postfix(MushroomZombie __instance)
        {
            if (IsPeakZombie(__instance, out int look))
            {
                A17_Hazards.ZombieRules(__instance);
                __instance.StartCoroutine(Dress(__instance, look));
            }
        }
    }

    /// <summary>The game picks shorts or a skirt for its own zombies; a peak zombie keeps what its outfit has.</summary>
    [HarmonyPatch(typeof(MushroomZombie), "RPC_SetOutfit")]
    private static class OwnOutfit
    {
        private static bool Prefix(MushroomZombie __instance) => !IsPeakZombie(__instance, out _);
    }

    private static IEnumerator Dress(MushroomZombie zombie, int look)
    {
        yield return null;
        yield return null;
        Apply(zombie, look);
        // The game fades its zombies in after a second, and puts the mushroom man on then for those who want him.
        yield return new WaitForSeconds(1.2f);
        Apply(zombie, look);
    }

    internal static void Apply(MushroomZombie zombie, int look)
    {
        if (zombie == null || zombie.character == null || zombie.isMushroomMan)
        {
            return;
        }
        CharacterCustomization customization = zombie.character.refs.customization;
        Customization options = Singleton<Customization>.Instance;
        if (customization == null || options == null)
        {
            return;
        }
        Look chosen = Looks[look];
        PersistentPlayerData data = new PersistentPlayerData();
        data.customizationData.currentSkin = Index(options.skins, chosen.Skin);
        data.customizationData.currentEyes = Index(options.eyes, chosen.Eyes);
        data.customizationData.currentMouth = Index(options.mouths, chosen.Mouth);
        data.customizationData.currentAccessory = Index(options.accessories, chosen.Accessory);
        data.customizationData.currentOutfit = Index(options.fits, chosen.Fit);
        data.customizationData.currentHat = Index(options.hats, chosen.Hat);
        bool ignored = customization.ignorePlayerCosmetics;
        customization.ignorePlayerCosmetics = false;
        try
        {
            customization.OnPlayerDataChange(data);
        }
        finally
        {
            customization.ignorePlayerCosmetics = ignored;
        }
        zombie.ClearMushroomVisuals();
        CustomizationRefs refs = customization.refs;
        if (refs.sashRenderer != null)
        {
            refs.sashRenderer.enabled = false;
        }
        if (refs.medalRenderer != null)
        {
            refs.medalRenderer.gameObject.SetActive(false);
        }
        Dressed++;
    }

    private static int Index(CustomizationOption[] options, string name)
    {
        for (int i = 0; i < options.Length; i++)
        {
            if (options[i] != null && options[i].name == name)
            {
                return i;
            }
        }
        Plugin.Log.LogWarning($"Ascent 17: the cosmetic {name} was not found; a peak zombie wears the first one instead.");
        return 0;
    }
}
