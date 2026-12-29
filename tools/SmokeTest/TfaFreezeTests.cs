using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using Peak;
using Peak.Afflictions;
using Photon.Pun;
using UltimateAscent.Core;
using UltimateAscent.Features;
using UnityEngine;
using Zorro.Core;
using Status = CharacterAfflictions.STATUSTYPE;
using Tfa = UltimateAscent.Compat.Tfa;

namespace UltimateAscent.SmokeTest;

/// <summary>
/// True Final Ascent's Spike Boots, its extreme Food Frenzy and its Flash Freeze with this mod's rules (with -Apocalypse).
/// </summary>
internal sealed partial class Runner
{
    /// <summary>TFA's weathers started and stopped by hand, as its weather menu does; no other comes meanwhile.</summary>
    private sealed class TfaByHand
    {
        private readonly MethodInfo start, stop, manual;

        internal TfaByHand()
        {
            Type weather = Tfa.Present ? TfaType("FinalAscentWeather") : null, level = Tfa.Present ? TfaType("FinalAscentApoLevel") : null;
            start = weather != null ? AccessTools.Method(weather, "Start", new[] { typeof(string), typeof(float), typeof(bool) }) : null;
            stop = weather != null ? AccessTools.Method(weather, "Stop") : null;
            manual = level != null ? AccessTools.Method(level, "RestoreManual") : null;
        }

        internal bool Works => Tfa.ApocalypseActive && start != null && stop != null && manual != null;

        internal string Why => $"Apocalypse {Tfa.ApocalypseActive}, started by hand {start != null}, stopped {stop != null}, manual {manual != null}";

        internal void Manual(bool on)
        {
            manual.Invoke(null, new object[] { on });
            PhotonNetwork.CurrentRoom.SetCustomProperties(new ExitGames.Client.Photon.Hashtable { { "APOM", on } });
        }

        internal void Stop() => stop.Invoke(null, null);

        internal IEnumerator Off()
        {
            for (float until = Time.time + 12f; Time.time < until && Tfa.WeatherRunning;)
            {
                Stop();
                yield return new WaitForSeconds(0.5f);
            }
        }

        internal IEnumerator On(string key, float seconds, bool extreme)
        {
            yield return Off();
            start.Invoke(null, new object[] { key, seconds, extreme });
            for (float until = Time.time + 10f; Time.time < until && (Tfa.Weather != key || Tfa.WeatherExtreme != extreme);)
            {
                yield return null;
            }
        }
    }

    /// <summary>The way from here with nothing in it for this far, at the scout's height.</summary>
    private static Vector3 OpenWay(Vector3 from, float length)
    {
        for (int i = 0; i < 24; i++)
        {
            Vector3 way = Quaternion.Euler(0f, i * 15f, 0f) * Vector3.forward;
            if (!Physics.SphereCast(from, 0.5f, way, out _, length, HelperFunctions.terrainMapMask))
            {
                return way;
            }
        }
        return Vector3.forward;
    }

    /// <summary>
    /// TFA's Spike Boots in a scout's pocket: what TFA lets them stand up to (jellyfish, banana peels, tumbleweeds, blasts,
    /// beetles) does not knock them down by this mod's rules either; without them it does. Then a Toxic Drink in its extreme
    /// Food Frenzy, where food and drink harm nobody: its boost, and no poison after it.
    /// </summary>
    private IEnumerator TfaSpikeBoots()
    {
        TfaByHand tfa = new TfaByHand();
        // (Its items are registered with its own name before theirs.)
        Item boots = SingletonAsset<ItemDatabase>.Instance.itemLookup.Values.FirstOrDefault(i => i != null && i.name.EndsWith("FA_SpikeBoots", StringComparison.Ordinal));
        MethodInfo worn = Tfa.Present ? AccessTools.Method(TfaType("FinalAscentSpikeBoots"), "Worn", new[] { typeof(Character) }) : null;
        if (!tfa.Works || worn == null || !Rules.Enabled(Lvl.Hazards))
        {
            Info("TFA's Spike Boots are skipped", $"{tfa.Why}; boots {(boots != null ? boots.name : "none")}, asked {worn != null}; ascent {Rules.Level}");
            yield break;
        }
        if (boots == null)
        {
            Fail("TFA's Spike Boots are in the item database", string.Join(", ", SingletonAsset<ItemDatabase>.Instance.itemLookup.Values.Where(i => i != null && i.name.Contains("FA_")).Select(i => i.name)));
            yield break;
        }
        Character local = Local;
        bool Worn() => (bool)worn.Invoke(null, new object[] { local });
        Protect(true);
        tfa.Manual(true);
        Action calm = CalmForMeasuring();
        Item dynamite = ItemByName("Dynamite"), peel = ItemByName("Berrynana Peel Yellow");
        GameObject blast = dynamite != null ? dynamite.GetComponent<Dynamite>()?.explosionPrefab : null;
        SlipperyJellyfish jelly = FindObjectsByType<SlipperyJellyfish>(FindObjectsInactive.Include, FindObjectsSortMode.None).OrderBy(j => Vector3.Distance(j.transform.position, local.Center)).FirstOrDefault();
        Vector3 home = local.Center;
        int Thorns() => Afflictions.physicalThorns.Count(t => t != null && t.stuckIn);
        IEnumerator Ready()
        {
            for (float until = Time.time + 25f; Time.time < until && (local.data.fallSeconds > 0f || !local.data.fullyConscious);)
            {
                ClearStatuses(Afflictions);
                yield return null;
            }
            local.photonView.RPC("WarpPlayerRPC", RpcTarget.All, home + Vector3.up * 0.3f, false);
            yield return new WaitForSeconds(1f);
            TidyThorns();
            Unlocked(() => ClearStatuses(Afflictions));
            A17_BananaDarkness.Reset();
        }
        // What the scout goes through for some seconds: the longest they are down for, the most drowsiness, the darkest it gets.
        float down = 0f, drowsy = 0f, dark = 0f, fling = 0f;
        IEnumerator Watch(float seconds)
        {
            down = drowsy = dark = fling = 0f;
            Vector3 from = local.Center;
            for (float until = Time.time + seconds; Time.time < until;)
            {
                yield return null;
                down = Mathf.Max(down, local.data.fallSeconds);
                drowsy = Mathf.Max(drowsy, Afflictions.GetCurrentStatus(Status.Drowsy));
                dark = Mathf.Max(dark, A17_BananaDarkness.Strength);
                fling = Mathf.Max(fling, Vector3.Distance(local.Center, from));
            }
        }
        try
        {
            yield return tfa.Off();
            foreach (bool with in new[] { true, false })
            {
                local.refs.items.EquipSlot(Optionable<byte>.None);
                yield return new WaitForSeconds(0.3f);
                foreach (byte slot in new byte[] { 0, 1, 2 })
                {
                    if (!local.player.GetItemSlot(slot).IsEmpty())
                    {
                        local.player.EmptySlot(Optionable<byte>.Some(slot), true);
                    }
                }
                yield return new WaitForSeconds(0.3f);
                if (with)
                {
                    local.player.AddItem(boots.itemID, null, out _);
                    yield return new WaitForSeconds(0.5f);
                }
                if (Worn() != with)
                {
                    Fail($"the scout {(with ? "has the Spike Boots on" : "is without the Spike Boots")}", $"worn {Worn()}; pockets: {string.Join(", ", local.player.itemSlots.Select(s => s.IsEmpty() ? "-" : s.prefab.name))}");
                    yield break;
                }
                string who = with ? "with TFA's Spike Boots" : "without them (to compare)";
                if (jelly != null)
                {
                    yield return Ready();
                    float poison = 0f;
                    Unlocked(() => poison = Added(Status.Poison, () => jelly.Trigger(local.photonView.ViewID)));
                    yield return Watch(1.5f);
                    Check($"{who}: a jellyfish {(with ? "makes nobody slip and stings little, as TFA has it" : "is this mod's (17)")}", with ? down <= 0f && poison < 0.1f : down > 5f && Mathf.Abs(poison - 0.2f) < 0.001f,
                        $"down for {down:0.0} s, {poison * 100f:0.#} poison");
                }
                if (peel != null)
                {
                    yield return Ready();
                    GameObject spawned = SpawnInFront(peel, 1f);
                    yield return new WaitForSeconds(0.7f);
                    spawned.GetComponent<PhotonView>().RPC("RPCA_TriggerBanana", RpcTarget.All, local.refs.view.ViewID);
                    yield return Watch(5f);
                    Check($"{who}: a banana peel {(with ? "neither trips a scout nor darkens their screen" : "does both (17)")}", with ? down <= 0f && dark <= 0f : down > 0f && dark > 0.9f, $"down for {down:0.0} s, darkness {dark:0.00}");
                    if (spawned != null)
                    {
                        PhotonNetwork.Destroy(spawned);
                    }
                }
                if (blast != null)
                {
                    yield return Ready();
                    Vector3 way = OpenWay(local.Center, 5f);
                    GameObject burst = Instantiate(blast, local.Center + way * 4f, Quaternion.identity);
                    yield return Watch(2f);
                    Check($"{who}: dynamite 4 m away {(with ? "leaves a scout standing" : "throws them (17)")}", with ? down <= 0f && fling < 1.5f : down > 0f, $"down for {down:0.0} s, moved {fling:0.0} m, drowsiness {drowsy * 100f:0.#}");
                    if (burst != null)
                    {
                        Destroy(burst, 4f);
                    }
                }
                // A tumbleweed rolled into the scout (up to four, till one meets them).
                bool met = false;
                for (int roll = 0; roll < 4 && !met; roll++)
                {
                    yield return Ready();
                    int thorns = Thorns();
                    Vector3 way = OpenWay(local.Center, 6f);
                    GameObject weed = PhotonNetwork.InstantiateRoomObject("tumbleweed", local.Center + way * 4.5f + Vector3.up * 0.4f, Quaternion.identity);
                    yield return new WaitForFixedUpdate();
                    Rigidbody rolls = weed.GetComponent<Rigidbody>();
                    for (float until = Time.time + 1.2f; Time.time < until && weed != null && Thorns() == thorns;)
                    {
                        Vector3 to = local.Center - weed.transform.position;
                        rolls.linearVelocity = to.normalized * 16f;
                        yield return new WaitForFixedUpdate();
                    }
                    met = Thorns() > thorns;
                    yield return Watch(1f);
                    if (met || roll == 3)
                    {
                        Check($"{who}: a tumbleweed {(with ? "leaves its thorns and a scout standing" : "leaves its thorns and knocks them down (17)")}", met && (with ? down <= 0f : down > 0f), $"{Thorns() - thorns} thorns, down for {down:0.0} s");
                    }
                    if (weed != null)
                    {
                        PhotonNetwork.Destroy(weed);
                    }
                }
            }
            // A beetle's blow (the Roots', where the map has them).
            TidyThorns();
            yield return Ready();
            if (FindObjectsByType<Beetle>(FindObjectsInactive.Include, FindObjectsSortMode.None).Length > 0)
            {
                MapHandler.JumpToSegment(Segment.Tropics);
                yield return new WaitForSeconds(8f);
                home = local.Center;
            }
            Beetle beetle = FindObjectsByType<Beetle>(FindObjectsSortMode.None).OrderBy(b => Vector3.Distance(b.transform.position, local.Center)).FirstOrDefault();
            if (beetle == null)
            {
                Info("a beetle's blow is skipped", $"no beetles here ({Map.CurrentPlace})");
            }
            else
            {
                MethodInfo attack = AccessTools.Method(typeof(Beetle), "InflictAttack");
                foreach (bool with in new[] { true, false })
                {
                    if (with)
                    {
                        local.player.AddItem(boots.itemID, null, out _);
                    }
                    else
                    {
                        for (byte slot = 0; slot < 3; slot++)
                        {
                            if (!local.player.GetItemSlot(slot).IsEmpty())
                            {
                                local.player.EmptySlot(Optionable<byte>.Some(slot), true);
                            }
                        }
                    }
                    yield return Ready();
                    float hurt = 0f;
                    Unlocked(() => hurt = Added(Status.Injury, () => attack.Invoke(beetle, new object[] { local })));
                    yield return Watch(1.5f);
                    Check($"{(with ? "with TFA's Spike Boots" : "without them (to compare)")}: a beetle's blow {(with ? "neither knocks a scout down nor hurts" : "does both (17)")}", Worn() == with && (with ? down <= 0f && hurt <= 0f : down > 5f && Mathf.Abs(hurt - 0.1f) < 0.001f),
                        $"boots on {Worn()}; down for {down:0.0} s, {hurt * 100f:0.#} injury");
                }
            }
            yield return Ready();

            // The extreme Food Frenzy: TFA gives a drink's boost itself and leaves out what harms.
            Item toxic = ToxicDrink.Template;
            if (toxic != null)
            {
                Protect(false);
                foreach (bool frenzy in new[] { true, false })
                {
                    if (frenzy)
                    {
                        yield return tfa.On("foodfrenzy", 90f, true);
                        yield return new WaitForSeconds(4f);
                    }
                    else
                    {
                        yield return tfa.Off();
                        yield return new WaitForSeconds(3f);
                    }
                    Afflictions.RemoveAffliction(Affliction.AfflictionType.FasterBoi);
                    ToxicDrink.Reset();
                    ClearStatuses(Afflictions);
                    yield return SpawnIntoHand(toxic);
                    if (held == null)
                    {
                        Fail("a Toxic Drink in hand");
                        break;
                    }
                    yield return EatHeld();
                    float boost = Afflictions.HasAfflictionType(Affliction.AfflictionType.FasterBoi, out Affliction running) ? running.totalTime : 0f;
                    Check(frenzy ? "in TFA's extreme Food Frenzy, where food and drink harm nobody, a Toxic Drink boosts as on this ascent and poisons nobody after" : "after it a Toxic Drink poisons once its boost is over again",
                        Mathf.Abs(boost - ToxicDrink.SecondsNow) < 0.01f && ToxicDrink.DosesPending == (frenzy ? 0 : 1),
                        $"weather '{Tfa.Weather}', extreme {Tfa.WeatherExtreme}; boost {boost:0.0} s (this ascent's {ToxicDrink.SecondsNow:0.0}), poison to come {ToxicDrink.DosesPending}");
                }
            }
            yield return tfa.Off();
            TfaPartsFound("after its Spike Boots and Food Frenzy");
        }
        finally
        {
            tfa.Stop();
            tfa.Manual(false);
            Afflictions.RemoveAffliction(Affliction.AfflictionType.FasterBoi);
            ToxicDrink.Reset();
            calm();
            Protect(true);
        }
    }

    /// <summary>One of this mod's creatures as the freeze's test sees it.</summary>
    private sealed class Animal
    {
        internal Component Who;
        internal Func<Vector3> At;
        internal Func<bool> Frozen;
        internal Func<string> Doing;
        internal Vector3 Last;

        /// <summary>How far the point watched went in the stretch of time watched.</summary>
        internal float Went;
    }

    private static List<Animal> AnimalsHere()
    {
        List<Animal> all = new List<Animal>();
        all.AddRange(Snakes.All.Where(s => s != null && s.isActiveAndEnabled).Select(s => new Animal { Who = s, At = () => s.Head, Frozen = () => s.Frozen, Doing = () => s.Doing }));
        all.AddRange(Goats.All.Where(g => g != null && g.isActiveAndEnabled).Select(g => new Animal { Who = g, At = () => g.Nose, Frozen = () => g.Frozen, Doing = () => g.Doing }));
        all.AddRange(BeachCrabs().Select(c => new Animal { Who = c, At = () => c.transform.position, Frozen = () => Tfa.FrozenAt(c.transform.position), Doing = () => c.Striking ? "striking" : c.Target != null ? "after a scout" : c.Resting ? "resting" : "crawling" }));
        return all;
    }

    private static float LoudnessOf(Component who) => who == null ? 0f
        : who is Snake snake ? snake.SlitherLoudness + snake.RattleLoudness
        : who is Goat goat ? goat.HoofLoudness
        : who.GetComponentInChildren<CrabLook>() is CrabLook look ? look.ScuttleLoudness : 0f;

    /// <summary>
    /// This mod's creatures in a part of the map while TFA's Flash Freeze holds: about their business before, stock-still and
    /// silent in it, no threat to a scout standing by one, and on with it after.
    /// </summary>
    private IEnumerator FrozenAnimals(TfaByHand tfa, string what, float stand)
    {
        Character local = Local;
        List<Animal> all = AnimalsHere().Where(a => what == "crabs" ? a.Who is BeachCrab : what == "snakes" ? a.Who is Snake : a.Who is Goat).ToList();
        Info($"{what} here", $"{all.Count} ({string.Join(", ", all.GroupBy(a => a.Doing()).Select(g => $"{g.Count()} {g.Key}"))}); {Map.CurrentPlace}");
        // Next to one on open ground (a snake on a tree, a goat on a ledge have none).
        Animal near = null;
        Vector3? spot = null;
        foreach (Animal one in all.Where(a => !(a.Who is Snake s) || !s.IsTree).OrderBy(a => Vector3.Distance(a.At(), local.Center)))
        {
            Vector3 at = one.Who is Goat goat ? goat.Feet + Vector3.up * 0.6f : one.At() + Vector3.up * 0.1f;
            spot = StandNear(at, 5f, 9f, seeIt: true);
            if (spot.HasValue)
            {
                near = one;
                break;
            }
        }
        if (near == null)
        {
            Fail($"a place to watch one of the {what} from", $"none 5-9 m from any of {all.Count}");
            yield break;
        }
        IEnumerator Watch(float seconds, Action<float> each = null)
        {
            foreach (Animal one in all.Where(a => a.Who != null))
            {
                one.Last = one.At();
                one.Went = 0f;
            }
            for (float from = Time.time; Time.time - from < seconds;)
            {
                yield return null;
                foreach (Animal one in all.Where(a => a.Who != null))
                {
                    Vector3 at = one.At();
                    one.Went += (at - one.Last).magnitude;
                    one.Last = at;
                }
                each?.Invoke(Time.time - from);
            }
        }
        string Went() => $"{all.Count(a => a.Who != null && a.Went > 0.1f)} of {all.Count(a => a.Who != null)} moved, the farthest {all.Where(a => a.Who != null).Select(a => a.Went).DefaultIfEmpty(0f).Max():0.00} m, the one by the scout {(near.Who != null ? near.Went : -1f):0.00} m";
        int Hurt() => Snakes.BitesTaken + Goats.RamsTaken + Crabs.PinchesTaken;
        local.photonView.RPC("WarpPlayerRPC", RpcTarget.All, spot.Value + Vector3.up * 1.2f, false);
        yield return new WaitForSeconds(1.5f);
        Protect(true);
        yield return Watch(8f);
        int before = all.Count(a => a.Who != null && a.Went > 0.1f);
        string wentBefore = Went();

        yield return tfa.On("shockfrost", 120f, false);
        for (float until = Time.time + 12f; Time.time < until && !Tfa.FreezeHolds;)
        {
            yield return null;
        }
        // What is in the air or halfway through a strike finishes it first.
        yield return new WaitForSeconds(3f);
        List<string> doing = all.Select(a => a.Who != null ? a.Doing() : "gone").ToList();
        float loudest = 0f;
        yield return Watch(6f, t =>
        {
            LookAtPoint(local, near.Who != null ? near.At() : local.Center + Vector3.forward);
            loudest = Mathf.Max(loudest, all.Max(a => LoudnessOf(a.Who)));
        });
        List<Animal> alive = all.Where(a => a.Who != null).ToList();
        List<Animal> moving = alive.Where(a => a.Went > 0.05f).ToList();
        bool same = Enumerable.Range(0, all.Count).All(i => all[i].Who == null || all[i].Doing() == doing[i]);
        Screenshot("freeze-" + what);
        Check($"while TFA's Flash Freeze holds the {what} stand still and make no sound (17)", Tfa.FreezeHolds && before > 0 && alive.Count > 0 && alive.All(a => a.Frozen()) && moving.Count == 0 && loudest <= 0f && same,
            $"holds {Tfa.FreezeHolds}; before: {wentBefore}; in it: {Went()}; frozen {alive.Count(a => a.Frozen())} of {alive.Count}, the loudest {loudest:0.00}; at the same as before {same}"
            + (moving.Count > 0 ? $"; moving: {string.Join(", ", moving.Take(5).Select(a => $"{a.Who.name} {a.Doing()} {a.Went:0.00} m, {Vector3.Distance(a.At(), local.Center):0} m off"))}" : ""));

        // Right next to it, for longer than any of them takes to strike.
        Vector3? close = near.Who != null ? StandNear(near.Who is Goat by ? by.Feet + Vector3.up * 0.6f : near.At() + Vector3.up * 0.1f, stand, stand + 1.2f, firm: false) : null;
        if (close.HasValue)
        {
            int hurt = Hurt();
            local.photonView.RPC("WarpPlayerRPC", RpcTarget.All, close.Value + Vector3.up * 1f, false);
            Shield(true);
            yield return Watch(6f, t => LookAtPoint(local, near.Who != null ? near.At() : local.Center + Vector3.forward));
            Protect(true);
            Screenshot("freeze-" + what + "-close");
            Check($"a scout right next to one of the frozen {what} is safe (17)", Tfa.FreezeHolds && Hurt() == hurt && (near.Who == null || near.Went < 0.05f),
                $"{(near.Who != null ? $"{Vector3.Distance(local.Center, near.At()):0.0} m from it, {near.Doing()}, it moved {near.Went:0.00} m" : "it broke when touched, as TFA's ice does")}; hurt {Hurt() - hurt} times; the scout down for {local.data.fallSeconds:0.0} s");
        }
        else
        {
            Info($"no place right next to one of the frozen {what}");
        }

        // The thaw. (Broken by the scout's touch: watched from by another one. Far from every scout they sleep.)
        if (near.Who == null)
        {
            foreach (Animal one in all.Where(a => a.Who != null && (!(a.Who is Snake s) || !s.IsTree)).OrderBy(a => Vector3.Distance(a.At(), local.Center)))
            {
                spot = StandNear(one.Who is Goat goat ? goat.Feet + Vector3.up * 0.6f : one.At() + Vector3.up * 0.1f, 5f, 9f, seeIt: true);
                if (spot.HasValue)
                {
                    near = one;
                    local.photonView.RPC("WarpPlayerRPC", RpcTarget.All, spot.Value + Vector3.up * 1.2f, false);
                    yield return new WaitForSeconds(1.5f);
                    break;
                }
            }
        }
        tfa.Stop();
        for (float until = Time.time + 6f; Time.time < until && Tfa.FreezeHolds;)
        {
            yield return null;
        }
        int struck = Hurt();
        Shield(true);
        yield return Watch(12f);
        Protect(true);
        Check($"thawed, the {what} go on (17)", !Tfa.FreezeHolds && all.All(a => a.Who == null || !a.Frozen()) && (all.Any(a => a.Who != null && a.Went > 0.1f) || Hurt() > struck), $"{Went()}; the scout hurt {Hurt() - struck} times");
        yield return UntilUp(local);
        TidyThorns();
        yield return tfa.Off();
    }

    /// <summary>
    /// TFA's Flash Freeze through a mountain with a volcano: the beach's crabs, the Tropics' snakes, the Alps' goats, the
    /// Caldera's lava and eruptions and the Kiln's ash hold with it and go on after; on one with a Gloom: its sleepy fog, its
    /// upper fog, its spirits and the shots it stops.
    /// </summary>
    private IEnumerator TfaFreeze()
    {
        TfaByHand tfa = new TfaByHand();
        if (!tfa.Works || !Rules.Enabled(Lvl.ExtremeWeather) || Tfa.freezeHolds == null)
        {
            Info("TFA's Flash Freeze is skipped", $"{tfa.Why}; asked about it {Tfa.freezeHolds != null}; ascent {Rules.Level}");
            yield break;
        }
        Character local = Local;
        Action calm = CalmForMeasuring();
        Protect(true);
        tfa.Manual(true);
        Item torch = TorchItem.Template;
        Info("what thaws TFA's ice round it (a lit lamp with a safe zone)", $"the Torch: a Lantern {torch != null && torch.GetComponent<Lantern>() != null}, a safe zone {torch != null && torch.GetComponent<Peak.GloomSafeZone>() != null}");
        try
        {
            yield return tfa.Off();
            if (Map.CurrentPlace == Place.Shore && BeachCrabs().Count > 0)
            {
                yield return FrozenAnimals(tfa, "crabs", 0.7f);
            }
            MapHandler map = Singleton<MapHandler>.Instance;
            foreach (Segment part in new[] { Segment.Tropics, Segment.Alpine })
            {
                MapHandler.JumpToSegment(part);
                yield return new WaitForSeconds(9f);
                if (Snakes.All.Any(s => s != null && s.isActiveAndEnabled) && Map.CurrentPlace == Place.Tropics)
                {
                    yield return FrozenAnimals(tfa, "snakes", 1f);
                }
                else if (Goats.All.Any(g => g != null && g.isActiveAndEnabled) && Map.CurrentPlace == Place.Alpine)
                {
                    yield return FrozenAnimals(tfa, "goats", 1.5f);
                }
                else
                {
                    Info("no creatures of this mod's here", $"{Map.CurrentPlace}");
                }
            }
            MapHandler.JumpToSegment(Segment.Caldera);
            yield return new WaitForSeconds(9f);
            if (Map.InGloom)
            {
                yield return FrozenGloom(tfa);
            }
            else if (Map.InVolcanoCaldera)
            {
                yield return FrozenCaldera(tfa);
                MapHandler.JumpToSegment(Segment.TheKiln);
                yield return new WaitForSeconds(7f);
                yield return FrozenRock(tfa);
                yield return FrozenKiln(tfa);
            }
            TfaPartsFound("after its Flash Freeze");
        }
        finally
        {
            tfa.Stop();
            tfa.Manual(false);
            calm();
            Protect(true);
        }
    }

    /// <summary>The Caldera in the freeze: the river of lava stands (this mod's tide with it), nothing erupts; then all goes on from there.</summary>
    private IEnumerator FrozenCaldera(TfaByHand tfa)
    {
        Character local = Local;
        Lava river = FindObjectsByType<Lava>(FindObjectsSortMode.None).FirstOrDefault(l => l.name == "River");
        if (river == null || !CalderaPathEruptions.Build() || CalderaPathEruptions.Ground.Count == 0)
        {
            Fail("the Caldera's river and last stretch", $"river {river != null}, spots {CalderaPathEruptions.Ground.Count}");
            yield break;
        }
        // Halfway up the last stretch, where it erupts every few seconds, on a spot off its eruptions' heat.
        Vector3 middle = Vector3.Lerp(CalderaPathEruptions.HasStatue ? CalderaPathEruptions.Statue : CalderaPathEruptions.Campfire, CalderaPathEruptions.Campfire, 0.5f);
        yield return WarpOnto(CalderaPathEruptions.Ground.OrderBy(g => Flat(g, middle)).First() + Vector3.up * 1.3f);
        float low = float.MaxValue, high = float.MinValue, step = 0f, last = river.transform.position.y;
        IEnumerator Watch(float seconds)
        {
            low = float.MaxValue;
            high = float.MinValue;
            step = 0f;
            for (float until = Time.time + seconds; Time.time < until;)
            {
                yield return null;
                float level = river.transform.position.y;
                low = Mathf.Min(low, level);
                high = Mathf.Max(high, level);
                step = Mathf.Max(step, Mathf.Abs(level - last) / Mathf.Max(Time.deltaTime, 0.004f));
                last = level;
            }
        }
        int erupted = EruptionsSeen.All.Count;
        yield return Watch(14f);
        float moved = high - low, fastest = step;
        int before = EruptionsSeen.All.Count - erupted;
        List<RemoveAfterSeconds> Burning() => FindObjectsByType<RemoveAfterSeconds>(FindObjectsSortMode.None).Where(e => e != null && e.name.StartsWith("Eruption", StringComparison.Ordinal)).ToList();
        if (Burning().FirstOrDefault() is RemoveAfterSeconds one)
        {
            Info("an eruption's parts", $"shrinks {one.shrink}: " + string.Join("; ", one.GetComponentsInChildren<Transform>(true).Select(t => t.name + (t.gameObject.activeSelf ? "" : " (off)") + " [" + string.Join(", ", t.GetComponents<Component>().Where(c => c != null && !(c is Transform)).Select(c => c.GetType().Name)) + "]")));
        }
        yield return tfa.On("shockfrost", 120f, false);
        for (float until = Time.time + 12f; Time.time < until && !Tfa.FreezeHolds;)
        {
            yield return null;
        }
        int burning = Burning().Count;
        yield return new WaitForSeconds(0.5f);
        // The condors, as if on their way back to their rounds: they fly back faster the longer they are on it.
        List<Condor> condors = FindObjectsByType<Condor>(FindObjectsSortMode.None).Where(c => Tfa.FrozenAt(c.transform.position)).ToList();
        List<Vector3> hung = condors.Select(c => c.transform.position).ToList();
        foreach (Condor condor in condors)
        {
            condor._state = Condor.CondorState.ReturnToLoop;
            condor._returnToLoopSpeed = 1f;
        }
        erupted = EruptionsSeen.All.Count;
        float stoodAt = river.transform.position.y;
        last = stoodAt;
        yield return Watch(14f);
        Screenshot("freeze-caldera");
        if (condors.Count > 0)
        {
            Check("a condor held by TFA's Flash Freeze on its way back to its rounds gets no faster meanwhile (17)", condors.All(c => c._returnToLoopSpeed < 1.02f),
                string.Join("; ", condors.Select((c, i) => $"its speed-up {c._returnToLoopSpeed - 1f:0.000} after 14 s, moved {Vector3.Distance(c.transform.position, hung[i]):0.00} m")));
        }
        else
        {
            Info("no condor in the frozen part", $"{FindObjectsByType<Condor>(FindObjectsSortMode.None).Length} about");
        }
        List<RemoveAfterSeconds> left = Burning();
        Check("the eruptions under way as it takes hold go out (17)", burning > 0 && left.All(e => !Tfa.FrozenAt(e.transform.position)),
            $"{burning} as the freeze took hold, 14 s later {left.Count}" + (left.Count > 0 ? $": {string.Join(", ", left.Select(e => $"at {e.transform.position:F0}, {e.seconds:0.0} s left, scale {e.transform.localScale.x:0.00}, frozen there {Tfa.FrozenAt(e.transform.position)}"))}" : ""));
        Check("while TFA's Flash Freeze holds the Caldera's lava stands and nothing erupts (17, 18)", Tfa.FreezeHolds && Tfa.FreezeSolid && moved > 0.05f && before > 0 && high - low < 0.001f && EruptionsSeen.All.Count == erupted,
            $"holds {Tfa.FreezeHolds}, ice on the lava {Tfa.FreezeSolid}; before, in 14 s: the river {moved:0.00} m up or down, {before} eruptions; in it: {high - low:0.000} m, {EruptionsSeen.All.Count - erupted} eruptions");
        yield return WarpOnto(CalderaPathEruptions.Ground.OrderBy(g => Flat(g, middle)).First() + Vector3.up * 1.3f);
        bool still = Tfa.FreezeSolid && Mathf.Abs(river.transform.position.y - stoodAt) < 0.001f;
        tfa.Stop();
        last = river.transform.position.y;
        erupted = EruptionsSeen.All.Count;
        yield return Watch(18f);
        Check("thawed, the tide goes on from where it stood and the Caldera erupts again (17, 18)", still && !Tfa.FreezeSolid && high - low > 0.05f && step < Mathf.Max(fastest * 2f, 0.6f) && EruptionsSeen.All.Count > erupted,
            $"stood until the thaw {still}; in 18 s the river {high - low:0.00} m up or down, at most {step:0.00} m/s (before the freeze {fastest:0.00}); {EruptionsSeen.All.Count - erupted} eruptions");
        yield return tfa.Off();
    }

    /// <summary>The open top of something a scout can be dropped on.</summary>
    private static Vector3? TopOf(CollisionModifier what)
    {
        Collider body = what.GetComponent<Collider>();
        Bounds box = body.bounds;
        if (box.size.y > 40f || !body.enabled || body.isTrigger)
        {
            return null;
        }
        foreach (Vector3 off in new[] { Vector3.zero, Vector3.right, Vector3.left, Vector3.forward, Vector3.back })
        {
            Vector3 above = new Vector3(box.center.x, box.max.y + 3f, box.center.z) + Vector3.Scale(off, box.extents) * 0.4f;
            if (Physics.Raycast(above, Vector3.down, out RaycastHit hit, box.size.y + 6f, HelperFunctions.terrainMapMask) && hit.collider == body && hit.normal.y > 0.7f && !Physics.CheckSphere(hit.point + Vector3.up * 1.2f, 0.6f, HelperFunctions.terrainMapMask))
            {
                return hit.point;
            }
        }
        return null;
    }

    /// <summary>One of the Kiln's hot rocks (the volcano has them there only): it burns, in the freeze it does not, and after it does again.</summary>
    private IEnumerator FrozenRock(TfaByHand tfa)
    {
        List<CollisionModifier> hot = FindObjectsByType<CollisionModifier>(FindObjectsSortMode.None).Where(c => c.isActiveAndEnabled && c.applyEffects && !c.applyPetrify && c.statusType == Status.Hot && c.damage > 0f && c.GetComponent<Collider>() != null).ToList();
        CollisionModifier rock = hot.OrderByDescending(c => c.transform.position.y).FirstOrDefault(c => TopOf(c).HasValue);
        if (rock == null)
        {
            Fail("a hot rock with an open top in the Kiln", $"{hot.Count} hot rocks: {string.Join(", ", hot.Take(6).Select(c => $"{c.name} at {c.transform.position:F0}, {c.GetComponent<Collider>().bounds.size:F0} m"))}");
            yield break;
        }
        float heat = rock.damage;
        yield return OnTheRock(rock, "before the freeze", heat, frozen: false);
        yield return tfa.On("shockfrost", 120f, false);
        for (float until = Time.time + 12f; Time.time < until && !Tfa.FreezeHolds;)
        {
            yield return null;
        }
        yield return OnTheRock(rock, "in TFA's Flash Freeze", heat, frozen: true);
        Screenshot("freeze-rock");
        yield return tfa.Off();
        for (float until = Time.time + 8f; Time.time < until && (Tfa.FreezeHolds || Tfa.TurnedCold(rock) || rock.statusType != Status.Hot);)
        {
            yield return null;
        }
        yield return OnTheRock(rock, "thawed again", heat, frozen: false);
    }

    /// <summary>A scout set on a hot rock: this mod's heat, or in the freeze TFA's cold and no heat.</summary>
    private IEnumerator OnTheRock(CollisionModifier rock, string when, float heat, bool frozen)
    {
        Character local = Local;
        Vector3? top = TopOf(rock);
        if (!top.HasValue)
        {
            Info("the hot rock's top is no longer open", when);
            yield break;
        }
        yield return WarpOnto(top.Value + Vector3.up * 1.2f);
        Shield(true);
        Meter hot = new Meter(Status.Hot), cold = new Meter(Status.Cold);
        bool turned = Tfa.TurnedCold(rock);
        yield return new WaitForSeconds(3f);
        hot.Stop();
        cold.Stop();
        Protect(true);
        Info($"on the hot rock '{rock.name}' {when}", $"turned cold {turned}, its status {rock.statusType}, {rock.damage * 100f:0.##} a touch (before the freeze {heat * 100f:0.##} heat); in 3 s {hot.Total * 100f:0.#} heat, {cold.Total * 100f:0.#} cold; the scout {Vector3.Distance(local.Center, top.Value):0.0} m from its top");
        Check($"{when} a hot rock {(frozen ? "burns nobody" : "burns")} (17)", frozen ? turned && rock.statusType == Status.Cold && hot.Total <= 0f : !turned && rock.statusType == Status.Hot && hot.Total > 0f,
            $"turned cold {turned}, {hot.Total * 100f:0.#} heat, {cold.Total * 100f:0.#} cold, {rock.statusType}");
    }

    /// <summary>The Kiln in the freeze, come while its ash falls: it neither shows nor burns any more, and thawed the rest of it falls.</summary>
    private IEnumerator FrozenKiln(TfaByHand tfa)
    {
        Character local = Local;
        LavaRising rising = LavaRising.ALL_LAVA.FirstOrDefault(l => l != null && l.requiredSegment == Segment.TheKiln && l.risingFieldType == LavaRising.RisingFieldType.Lava);
        if (!Map.InVolcanoKiln || rising == null || !(KilnLedge(rising) is Vector3 ledge))
        {
            Fail("a ledge high in the Kiln to stand on", $"{Map.CurrentPlace}, lava {rising != null}");
            yield break;
        }
        // An eruption's knock or TFA's ice may take the scout off the ledge, down into the lava: back onto it then.
        Shield(true);
        IEnumerator Stay()
        {
            if (Vector3.Distance(local.Center, ledge) > 3f || local.data.fallSeconds > 0f)
            {
                yield return WarpOnto(ledge);
            }
        }
        yield return WarpOnto(ledge);
        for (float until = Time.time + 60f; Time.time < until && !rising.started;)
        {
            yield return null;
        }
        // So that it comes a few seconds into the ash. (TFA holds the Kiln's lava still in it, by which the ash keeps time.)
        float falls = KilnAsh.Period - KilnAsh.Seconds;
        for (float until = Time.time + 80f; Time.time < until && (KilnAsh.Phase < falls - 4f || KilnAsh.Phase > falls - 2.5f);)
        {
            yield return Stay();
            yield return null;
        }
        yield return tfa.On("shockfrost", 120f, false);
        for (float until = Time.time + 12f; Time.time < until && !Tfa.FreezeHolds;)
        {
            yield return null;
        }
        float held = KilnAsh.Phase, drawnThen = KilnAsh.Drawn, drawn = 0f;
        yield return new WaitForSeconds(2.2f);
        yield return Stay();
        Shield(true);
        Meter hot = new Meter(Status.Hot);
        int erupted = EruptionsSeen.All.Count;
        bool pictured = false;
        for (float from = Time.time; Time.time - from < 10f;)
        {
            drawn = Mathf.Max(drawn, KilnAsh.Drawn);
            if (!pictured && Time.time - from > 4f)
            {
                pictured = true;
                Screenshot("freeze-kiln");
            }
            yield return null;
        }
        hot.Stop();
        bool holds = Tfa.FreezeHolds;
        float heat = hot.Total;
        Check("while TFA's Flash Freeze holds the Kiln's ash neither shows nor burns, and nothing erupts (17, 18)",
            holds && held > falls && held < KilnAsh.Period && drawnThen > 0.5f && Mathf.Abs(KilnAsh.Phase - held) < 0.5f && drawn <= 0.01f && heat <= 0f && EruptionsSeen.All.Count == erupted && !KilnAsh.Burning,
            $"it came {held:0.0} s into the minute (the ash falls from {falls:0} on; drawn {drawnThen:0.00}), 12 s later its clock stands at {KilnAsh.Phase:0.0}; ash drawn {drawn:0.00}, {heat * 100f:0.#} heat, {EruptionsSeen.All.Count - erupted} eruptions; the scout {Vector3.Distance(local.Center, ledge):0.0} m from the ledge");
        yield return Stay();
        tfa.Stop();
        for (float until = Time.time + 4f; Time.time < until && Tfa.FreezeHolds;)
        {
            yield return null;
        }
        Shield(true);
        Meter back = new Meter(Status.Hot);
        yield return new WaitForSeconds(4f);
        back.Stop();
        Check("thawed, the rest of the ash falls (18)", KilnAsh.Burning && KilnAsh.Drawn > 0.5f && back.Total > 0f, $"the scout {Vector3.Distance(local.Center, ledge):0.0} m from the ledge; {KilnAsh.Phase:0.0} s into the minute, burning {KilnAsh.Burning}, drawn {KilnAsh.Drawn:0.00}, {back.Total * 100f:0.#} heat in 4 s, sheltered {KilnAsh.Sheltered}");
        Protect(true);
        yield return tfa.Off();
    }

    /// <summary>The Gloom in the freeze: no sleepy fog, so no drowsiness, no spirits, no upper fog and shots fly free; all back after.</summary>
    private IEnumerator FrozenGloom(TfaByHand tfa)
    {
        Character local = Local;
        float surface = GloomUpperFog.SleepyFogSurface;
        IEnumerable<Vector3> spots = FindObjectsByType<StatusFieldGloom>(FindObjectsSortMode.None).Where(f => f.isActiveAndEnabled).Select(f => f.transform.position)
            .Concat(FindObjectsByType<Item>(FindObjectsSortMode.None).Where(i => i.gameObject.name.StartsWith("Glizzy_CattailVariant")).Select(i => i.transform.position));
        Vector3 floor = Vector3.zero;
        if (!spots.Any(near => GhostLane(near, 4f, out floor, out _, out _, at => at.y + 3f < surface)))
        {
            Fail("open ground in the Gloom's sleepy fog");
            yield break;
        }
        yield return WarpOnto(floor + Vector3.up * 1.1f);
        // Neither the big ghost nor a spirit meanwhile.
        IEnumerator Watch(float seconds, List<string> seen)
        {
            Shield(true);
            Meter drowsy = new Meter(Status.Drowsy);
            GloomSpirits.Wait = 40f;
            int upper = 0, wouldBe = 0, frames = 0;
            for (float until = Time.time + seconds; Time.time < until;)
            {
                if (GhostBallSpawner.Instance != null)
                {
                    GhostBallSpawner.Instance.tick = 0f;
                    if (GhostBallSpawner.Instance.currentGhostBall != null)
                    {
                        PhotonNetwork.Destroy(GhostBallSpawner.Instance.currentGhostBall.gameObject);
                    }
                }
                yield return null;
                frames++;
                upper += GloomUpperFog.Up ? 1 : 0;
                // (At 25 it does not come by this clock, but by turns.)
                wouldBe += Net.Clock % 60.0 < 25.0 && !Rules.Enabled(Lvl.AllWeather) ? 1 : 0;
            }
            drowsy.Stop();
            Protect(true);
            gloomDrowsy = drowsy.Total;
            gloomWaited = 40f - (GloomSpirits.Wait ?? 40f);
            gloomUpper = upper;
            gloomUpperTime = wouldBe;
            seen.Add($"{drowsy.Total * 100f:0.#} drowsiness in {seconds:0} s, the spirits' clock ran {gloomWaited:0.0} s, the upper fog up in {upper} of {frames} pictures (its time in {wouldBe}), a shot straight up gets {SleepyFogShots.WayOut(local.Center, Vector3.up):0.0} m, spirits may come {GloomSpirits.InTheFog(local)}");
        }
        List<string> text = new List<string>();
        yield return Watch(5f, text);
        bool was = gloomDrowsy > 0f && gloomWaited > 3f && !float.IsInfinity(SleepyFogShots.WayOut(local.Center, Vector3.up)) && GloomSpirits.InTheFog(local);
        // So that the upper fog's 25 s come while it holds.
        for (float until = Time.time + 62f; Time.time < until && (Net.Clock % 60.0 < 46.0 || Net.Clock % 60.0 > 50.0);)
        {
            yield return null;
        }
        yield return tfa.On("shockfrost", 120f, false);
        for (float until = Time.time + 12f; Time.time < until && !Tfa.FreezeHolds;)
        {
            yield return null;
        }
        yield return new WaitForSeconds(1f);
        yield return Watch(16f, text);
        Screenshot("freeze-gloom");
        Check("while TFA's Flash Freeze clears the Gloom's sleepy fog: no drowsiness, no spirits, no upper fog, and shots fly free (15, 17, 18)",
            Tfa.FreezeHolds && Tfa.FreezeClearsFog && was && gloomDrowsy <= 0f && gloomWaited < 0.1f && gloomUpper == 0 && (gloomUpperTime > 0 || Rules.Enabled(Lvl.AllWeather)) && float.IsInfinity(SleepyFogShots.WayOut(local.Center, Vector3.up)) && !GloomSpirits.InTheFog(local),
            $"holds {Tfa.FreezeHolds}, clears the fog {Tfa.FreezeClearsFog}; before: {text[0]}; in it: {text[1]}");
        tfa.Stop();
        yield return new WaitForSeconds(5f);
        yield return Watch(6f, text);
        Check("thawed, the sleepy fog and what goes with it are back (15, 17, 18)", !Tfa.FreezeClearsFog && gloomDrowsy > 0f && gloomWaited > 3f && (gloomUpper > 0) == (gloomUpperTime > 0) && !float.IsInfinity(SleepyFogShots.WayOut(local.Center, Vector3.up)), text[2]);
        yield return tfa.Off();
    }

    private float gloomDrowsy, gloomWaited;
    private int gloomUpper, gloomUpperTime;
}
