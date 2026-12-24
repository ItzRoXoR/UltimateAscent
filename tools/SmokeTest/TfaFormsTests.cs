using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using Peak;
using Photon.Pun;
using UltimateAscent.Core;
using UltimateAscent.Features;
using UltimateAscent.Features.Weather;
using UnityEngine;
using UnityEngine.InputSystem;
using Zorro.Core;
using Tfa = UltimateAscent.Compat.Tfa;

namespace UltimateAscent.SmokeTest;

/// <summary>
/// What True Final Ascent brought with 3.2 to 3.4 and this mod's rules go by: its Builder's blocks that go down the mountain,
/// that are bigger or that are the flat Shore with its lagoon; its weathers' extreme forms with what they spawn; and the
/// break in the weather that a lit campfire brings.
/// </summary>
internal sealed partial class Runner
{
    /// <summary>How TFA built a block: going down the mountain, flat (the Shore with its lagoon), at what size, and how many times its normal height it is for TFA's Scoutmaster.</summary>
    private struct Form
    {
        internal bool Down;
        internal bool Flat;
        internal int Percent;
        internal float Higher;
        /// <summary>The height its way ends at, and how many times its normal height the block after it is.</summary>
        internal float End;
        internal float NextHigher;

        public override string ToString() => $"{(Down ? "going down" : Flat ? "flat" : "going up")}, {Percent}%";
    }

    private static Form FormOf(Tfa.Stage stage)
    {
        List<object> all = (AccessTools.Field(TfaType("FinalAscentChain"), "Instances")?.GetValue(null) as IEnumerable ?? Array.Empty<object>()).Cast<object>().ToList();
        float HigherOf(object block) => (float)AccessTools.Method(TfaType("FinalAscentScoutmasterReach"), "ShareOf").Invoke(null, new[] { block });
        foreach (object one in all)
        {
            Traverse t = Traverse.Create(one);
            if (t.Field("Terrain").GetValue() as GameObject == stage.Terrain)
            {
                int next = all.IndexOf(one) + 1;
                return new Form
                {
                    Down = t.Field("Down").GetValue<bool>(),
                    Flat = t.Field("Flat").GetValue<bool>(),
                    Percent = t.Field("Percent").GetValue<int>(),
                    Higher = HigherOf(one),
                    End = t.Field("Exit").GetValue<Vector3>().y,
                    NextHigher = next < all.Count ? HigherOf(all[next]) : 1f,
                };
            }
        }
        return new Form { Percent = 100, Higher = 1f };
    }

    /// <summary>The parts of TFA the mod can do without: this TFA has them all, and none of them failed when asked.</summary>
    private void TfaPartsFound(string when)
    {
        List<string> missing = new (string name, object part)[]
        {
            ("other mods' weather", Tfa.modWeatherApplied), ("Ice Fog", Tfa.iceFogDrawing), ("TerrainRandomiser", Tfa.terrainComeBack), ("cold nights", Tfa.coldNightReached), ("mild nights", Tfa.mildNights),
            ("the Builder", Tfa.chainBuild), ("the Builder's peak", Tfa.summitKeeper), ("rest stops", Tfa.restPaused), ("rest stops' shelter", Tfa.restSpares), ("the look at the sun", Tfa.sunLineCheck),
            ("walls between the blocks", Tfa.builderWall), ("the blocks' sizes", Tfa.chainBlocks != null && Tfa.blockPercent != null && Tfa.blockGrow != null ? Tfa.chainBlocks : null), ("other mods' biomes", Tfa.stageMod), ("scouts' sizes", Tfa.sizeOf), ("extreme weathers", Tfa.weatherExtreme), ("descents", Tfa.stageDescends), ("campfire breaks", Tfa.campfirePaused),
            ("the Scoutmaster's lead", Tfa.scoutmasterShare), ("where the Scoutmaster stays away", Tfa.scoutmasterSafe), ("waters", Tfa.waterCovers), ("held scouts (three)", Tfa.handsTied.Length == 3 ? Tfa.handsTied : null),
        }.Where(p => p.part == null).Select(p => p.name).ToList();
        Check($"every part of True Final Ascent the mod asks is there, and answers {when}", missing.Count == 0 && Tfa.failed.Count == 0 && !Tfa.broken,
            $"missing: {(missing.Count == 0 ? "none" : string.Join(", ", missing))}; failed: {(Tfa.failed.Count == 0 ? "none" : string.Join(", ", Tfa.failed))}; the integration stopped: {Tfa.broken}");
    }

    /// <summary>What the mod's rules ask about before they change it.</summary>
    private static bool AskedAbout(Component thing) => thing is Luggage || thing is Item || thing is Mob || thing is BeeSwarm || thing is TumbleWeed || thing is Mandrake || thing is AOE || thing is StatusEmitter
        || thing is VenusFlyTrap || thing is FrogTongue || thing is GhostBall || thing is Tornado || thing is CollisionModifier || thing is StatusField;

    /// <summary>With no weather of TFA's running, nothing in the climb is taken for one's doing: what TFA builds its mountain with is the map's.</summary>
    private void NothingIsAnEvents(string when)
    {
        Dictionary<string, List<string>> made = new Dictionary<string, List<string>>();
        void Note(string by, Component thing)
        {
            if (!made.TryGetValue(by, out List<string> things))
            {
                made[by] = things = new List<string>();
            }
            things.Add(thing.name);
        }
        int parts = 0;
        foreach (MonoBehaviour part in FindObjectsByType<MonoBehaviour>(FindObjectsInactive.Include, FindObjectsSortMode.None))
        {
            // (TFA's own items, its Oxygen Tank and Spike Boots, are TFA's in any weather.)
            if (part == null || part.GetType().Assembly != Tfa.assembly || Tfa.OnGameObjects.Contains(part.GetType().FullName)
                || (part.GetComponentInParent<Item>(true) is Item item && item.name.StartsWith(Tfa.Guid)))
            {
                continue;
            }
            parts++;
            foreach (Component thing in part.GetComponentsInChildren<Component>(true).Where(c => c != null && AskedAbout(c) && Tfa.Spawned(c)).Take(200))
            {
                Note(part.GetType().Name, thing);
            }
        }
        foreach (PhotonView view in FindObjectsByType<PhotonView>(FindObjectsInactive.Include, FindObjectsSortMode.None).Where(v => v != null && Tfa.Tagged(v)))
        {
            Note("the tag " + ((object[])view.InstantiationData)[0], view);
        }
        Check($"without a weather of TFA's, nothing in the climb is taken for one's doing {when}", made.Count == 0,
            made.Count == 0 ? $"{parts} parts of TFA's in the climb, none of them on a hazard, a creature, a suitcase or an item"
                : string.Join("; ", made.Select(m => $"{m.Key}: {m.Value.Count} ({string.Join(", ", m.Value.Distinct().Take(5))})")));
    }

    private readonly HashSet<string> huntedForms = new HashSet<string>();

    /// <summary>
    /// Which way a block goes and how big it is, as the mod's rules take it: the storms blow a little up the block's way,
    /// the lead the Scoutmaster's hunt needs grows with the block's height, and there is no hunt where the way goes down
    /// or in the lagoon (11). The hunt itself is tried in the first block of each form.
    /// </summary>
    private IEnumerator BlockForm(Tfa.Stage stage, string name)
    {
        Form form = FormOf(stage);
        Check($"{name}: the mod knows which way it goes", Tfa.Descending == form.Down, $"TFA built it {form}; down for the mod: {Tfa.Descending}");
        WindChillZone zone = FindObjectsByType<WindChillZone>(FindObjectsSortMode.None).FirstOrDefault(z => WeatherPhases.Handles(z) && !A25_AllWeather.SuppressZone(z));
        if (zone != null)
        {
            WeatherPhases.Apply(zone);
            float along = zone.currentWindDirection.z;
            Check($"{name}: the storms blow a little up its way (25)", form.Down ? along < -0.05f : along > 0.05f, $"{form}: the {zone.name}'s wind {zone.currentWindDirection:F2}");
        }
        float lead = Tfa.ScoutmasterLead;
        // (Going down there is no hunt. As soon as a scout is above a block's end, TFA takes the block after it where that one is higher.)
        if (!form.Down)
        {
            bool past = Local.Center.y > form.End + 10f;
            Check($"{name}: the Scoutmaster's hunt needs as many times the lead as TFA made it higher (11)", Mathf.Abs(lead - Mathf.Max(1f, form.Higher, past ? form.NextHigher : 1f)) < 0.01f,
                $"{form}: {form.Higher:0.00} times its normal height for TFA{(past ? $", the scout already above its end, the next block {form.NextHigher:0.00} times" : "")}; the lead {150f * lead:0} m (150 m in a normal one)");
        }
        string kind = form.Down ? "down" : form.Flat ? "flat" : lead > 1.2f ? "bigger" : "";
        if (kind.Length > 0 && huntedForms.Add(kind))
        {
            yield return HuntHere(name, form, 150f * lead);
        }
    }

    /// <summary>
    /// The ladder up the dome of a Kiln or a Citadel that goes down the mountain, which TFA puts there as the way in: one full
    /// bar gets a scout up all of it, as TFA means it to (17 makes only the game's own ladders worse). Then the same climb with
    /// the ladder as dear as the game's own, which ascent 17 takes for one of those: what became of it before. (On some domes,
    /// a Kiln's above all, TFA leans the ladder so far that nobody can use it, with this mod or without: the game lets a scout
    /// take hold only of what is steeper than 50 degrees, and the ladder does not carry them either, see "domeladder".)
    /// </summary>
    private IEnumerator DomeLadder(string name)
    {
        Character local = Local;
        Transform Above(Transform t, string called)
        {
            while (t != null && t.name != called)
            {
                t = t.parent;
            }
            return t;
        }
        Vector3 home = local.Center;
        List<ClimbModifierSurface> pieces = FindObjectsByType<ClimbModifierSurface>(FindObjectsInactive.Include, FindObjectsSortMode.None)
            .Where(c => c.GetComponent<Collider>() != null && Above(c.transform, "FA_DomeLadders") != null).GroupBy(c => Above(c.transform, "FA_DomeLadders"))
            .OrderBy(g => g.Min(c => Vector3.Distance(c.transform.position, local.Center))).FirstOrDefault()?.ToList();
        if (pieces == null || !Rules.Enabled(Lvl.Hazards))
        {
            Info($"{name}: the climb up its dome's ladder is not tried", pieces == null ? "TFA put no ladder there" : $"ascent {target}");
            yield break;
        }
        Transform off = pieces[0].transform;
        while (off != null && off.gameObject.activeSelf)
        {
            off = off.parent;
        }
        if (off != null)
        {
            Fail($"{name}: its dome's ladder is there as the scouts come to it", $"'{off.name}' under '{(off.parent != null ? off.parent.name : "-")}' is switched off; {pieces.Count} pieces, {Vector3.Distance(pieces[0].transform.position, home):0} m off");
            yield break;
        }
        List<Collider> rungs = pieces.Select(p => p.GetComponent<Collider>()).ToList();
        Bounds all = rungs[0].bounds;
        rungs.ForEach(r => all.Encapsulate(r.bounds));
        Collider lowest = rungs.OrderBy(r => r.bounds.min.y).First();
        Transform piece = Above(lowest.transform, "FA_DomeLadder") ?? lowest.transform;
        Vector3 into = Vector3.ProjectOnPlane(piece.forward, Vector3.up).normalized;
        float slope = 90f - Vector3.Angle(piece.up, Vector3.up);
        if (slope < 50f)
        {
            Info($"{name}: nobody gets up True Final Ascent's ladder there, with this mod or without", $"it leans at {slope:0} degrees, and the game lets a scout take hold only of what is steeper than 50");
            yield break;
        }
        Vector3 from = new Vector3(lowest.bounds.center.x, all.min.y + 1.6f, lowest.bounds.center.z) - into * 25f;
        RaycastHit rung = Physics.RaycastAll(from, into, 50f, HelperFunctions.terrainMapMask).Where(h => rungs.Contains(h.collider)).OrderBy(h => h.distance).FirstOrDefault();
        if (rung.collider == null)
        {
            Fail($"{name}: a rung of its dome's ladder to take hold of", $"{pieces.Count} pieces in {all.center:F1}, {all.size:F1}; none met from {from:F1} towards {into:F2}");
            yield break;
        }
        Vector3 stand = rung.point - into * 0.9f;
        float steep = Vector3.Angle(rung.normal, Vector3.up);
        float[] theirs = pieces.Select(p => p.staminaUsageMultiplier).ToArray();
        float used = 0f, highest = 0f, seconds = 0f;
        bool top = false, held = false;
        IEnumerator Up(string picture)
        {
            used = seconds = 0f;
            top = held = false;
            highest = stand.y;
            for (int tries = 0; tries < 4 && !held; tries++)
            {
                local.refs.climbing.StopAnyClimbing();
                yield return WarpOnto(stand);
                for (float until = Time.time + 3f; Time.time < until && !held;)
                {
                    Vector3 toward = (rung.point + Vector3.up * 0.4f - MainCamera.instance.transform.position).normalized;
                    local.data.lookValues = HelperFunctions.DirectionToLook(toward);
                    local.refs.climbing.TryToStartWallClimb(forceAttempt: true, toward);
                    yield return null;
                    held = local.data.isClimbing && pieces.Contains(local.data.climbMod);
                }
            }
            if (!held)
            {
                yield break;
            }
            local.data.currentStamina = 1f;
            local.data.extraStamina = 0f;
            forcedMove = new Vector2(0f, 1f);
            forcedSprint = false;
            forcingInput = true;
            float began = Time.time, higher = Time.time;
            bool pictured = false;
            while (Time.time - began < 120f && !top && Time.time - higher < 4f)
            {
                used = Mathf.Max(used, 1f - local.data.currentStamina);
                if (local.Center.y > highest + 0.05f)
                {
                    highest = local.Center.y;
                    higher = Time.time;
                }
                top = local.Center.y > all.max.y - 1.2f;
                if (!pictured && local.Center.y > all.center.y)
                {
                    pictured = true;
                    Screenshot(picture);
                }
                yield return null;
            }
            forcingInput = false;
            seconds = Time.time - began;
        }
        Harmony keys = new Harmony("ultimateascent.smoketest.domeladder");
        keys.Patch(AccessTools.Method(typeof(CharacterInput), "Sample"), postfix: new HarmonyMethod(typeof(Runner), nameof(ForceInput)));
        string How() => !held ? "the scout got no hold of it" : $"{(top ? "up" : $"only {highest - stand.y:0.0} m up")} in {seconds:0} s with {used * 100f:0} of 100 stamina";
        try
        {
            yield return Up("dome-ladder");
            Check($"{name}: one bar gets a scout up the whole ladder on its dome, as TFA means it to (17)", held && top && used < 0.9f,
                $"{pieces.Count} pieces, {steep:0} degrees steep, {all.max.y - stand.y:0} m to its top, {string.Join("/", theirs.Distinct().Select(m => m.ToString("0.##")))} of rock's stamina: "
                + How());
            pieces.ForEach(p => p.staminaUsageMultiplier = 0.25f);
            yield return Up("dome-ladder-before");
            Info($"{name}: the same ladder as dear as the game's own, which ascent 17 makes worse (what it did to this one before)", How());
        }
        finally
        {
            forcingInput = false;
            keys.UnpatchSelf();
            for (int i = 0; i < pieces.Count; i++)
            {
                if (pieces[i] != null)
                {
                    pieces[i].staminaUsageMultiplier = theirs[i];
                }
            }
        }
        local.refs.climbing.StopAnyClimbing();
        yield return WarpOnto(home);
    }

    private IEnumerator HuntHere(string name, Form form, float needed)
    {
        Character local = Local;
        if (!Rules.Enabled(Lvl.RuleZero) || !Scoutmaster.GetPrimaryScoutmaster(out Scoutmaster scoutmaster))
        {
            Info($"{name}: the Scoutmaster's hunt is not tried", $"ascent {target}");
            yield break;
        }
        yield return UntilUp(local);
        if (form.Flat)
        {
            // Not on the beach before the lagoon, which TFA takes for no part of it: on dry land in its middle.
            MethodInfo inIt = AccessTools.Method(AccessTools.TypeByName("TrueFinalAscent.FinalAscentScoutmasterSafe"), "InLagoon");
            Vector3 dry = FindObjectsByType<BeachCrab>(FindObjectsSortMode.None).Select(c => c.transform.position)
                .FirstOrDefault(p => !Tfa.InLagoon(p) && (bool)inIt.Invoke(null, new object[] { p }));
            if (dry == default)
            {
                Fail($"{name}: a dry place in the lagoon");
                yield break;
            }
            yield return WarpOnto(dry + Vector3.up * 1.2f);
        }
        StandIn other = new StandIn();
        yield return MakeStandIn(other, local.Center + Vector3.right * 5f);
        bool Hunted() => scoutmaster.currentTarget == local;
        // He stands by all through it: only whom he is after is looked at. The stand-in is kept well.
        IEnumerator Wait(float seconds, float[] took)
        {
            float from = Time.time;
            took[0] = -1f;
            while (Time.time - from < seconds)
            {
                scoutmaster.chillForSeconds = 1f;
                Array.Clear(other.Scout.refs.afflictions.currentStatuses, 0, other.Scout.refs.afflictions.currentStatuses.Length);
                other.Scout.data.passedOut = other.Scout.data.fullyPassedOut = false;
                other.Scout.data.deathTimer = 0f;
                other.Stay();
                yield return null;
                if (Hunted())
                {
                    took[0] = Time.time - from;
                    yield break;
                }
            }
        }
        void Forget()
        {
            scoutmaster.targetForcedUntil = 0f;
            scoutmaster.SetCurrentTarget(null);
            A11_RuleZero.Reset();
        }
        float[] t = new float[1];
        try
        {
            Forget();
            string safe = (Tfa.scoutmasterSafe?.Invoke(local)) ?? "no";
            if (form.Down || form.Flat)
            {
                other.Put(local.Center + Vector3.down * (needed + 60f));
                yield return Wait(20f, t);
                Check($"{name}: nobody is hunted for being ahead {(form.Down ? "where the way goes down" : "in the lagoon")} (11)", t[0] < 0f,
                    $"the other scout {Vector3.Distance(other.Scout.Center, local.Center):0} m below for 20 s: {(t[0] < 0f ? "no hunt" : $"hunted after {t[0]:0.0} s")}; safe there for TFA: {safe}");
                yield break;
            }
            other.Put(local.Center + Vector3.down * (needed - 25f));
            yield return Wait(20f, t);
            float early = t[0];
            other.Put(local.Center + Vector3.down * (needed + 25f));
            yield return Wait(30f, t);
            Check($"{name}: the Scoutmaster hunts a scout {needed:0} m ahead here, not sooner (11)", early < 0f && t[0] >= 0f,
                $"{needed - 25f:0} m ahead for 20 s: {(early < 0f ? "no hunt" : $"hunted after {early:0.0} s")}; {needed + 25f:0} m ahead: {(t[0] >= 0f ? $"hunted after {t[0]:0.0} s" : "no hunt within 30 s")}; safe there for TFA: {safe}");
        }
        finally
        {
            Forget();
            other.Remove();
            scoutmaster.chillForSeconds = 0f;
        }
    }

    /// <summary>
    /// Most of a block's crabs, ground snakes or goats live on its mountain, spread over its height, whichever way the block
    /// goes: this share of a normal block's, and all those a larger one has more of (as many times `whole` as it is larger, up
    /// to twice).
    /// </summary>
    private void SpreadOverTheMountain(string name, string mobs, Form form, int onIt, int all, int whole, float share, (float foot, float top) mountain, List<float> heights)
    {
        if (all == 0)
        {
            return;
        }
        int[] fifths = new int[5];
        if (!float.IsInfinity(mountain.foot))
        {
            foreach (float height in heights)
            {
                fifths[NewMobs.BandOf(height, mountain, 5)]++;
            }
        }
        int more = Mathf.RoundToInt(whole * (Mathf.Clamp(form.Percent / 100f, 1f, 2f) - 1f));
        Check($"{name}: most of its {mobs} live on the mountain, spread over its height", onIt >= all * (share - 0.15f) + more * 0.9f && fifths.Count(f => f > 0) >= 4,
            $"{form}: {onIt} of {all + more} on the mountain ({all * share + more:0} wanted), {mountain.foot:0} to {mountain.top:0} m up; by fifths of its height from the foot: {string.Join(" ", fifths)}");
    }

    /// <summary>In the lagoon of a flat Shore: a scout in its water is left alone by the storms and the sun, as by TFA's own weathers; on the beach they are not.</summary>
    private IEnumerator LagoonWater(Tfa.Stage stage, string name)
    {
        if (!FormOf(stage).Flat)
        {
            yield break;
        }
        Character local = Local;
        if (!Map.WayThrough(stage.Terrain.transform, 0, out Vector3 a, out Vector3 b))
        {
            Fail($"{name}: the way through the lagoon", "no campfires found");
            yield break;
        }
        // A place on the sea floor with some 4 m of water over it and room to stand; low enough to have them at low tide too
        // (the tide comes and goes within a minute, and stands 6.25 m over the lagoon's floor at its lowest, 12.5 m at its highest).
        Vector3? deep = null;
        Vector3 along = b - a;
        along.y = 0f;
        Vector3 across = Vector3.Cross(Vector3.up, along.normalized);
        int looked = 0;
        for (int i = 0; i < 1500 && !deep.HasValue; i++)
        {
            looked++;
            Vector3 probe = a + along * UnityEngine.Random.Range(0.1f, 0.9f) + across * UnityEngine.Random.Range(-60f, 60f);
            RaycastHit floor = HelperFunctions.LineCheck(probe + Vector3.up * 120f, probe + Vector3.down * 200f, HelperFunctions.LayerType.TerrainMap);
            if (floor.transform != null && floor.normal.y > 0.8f && Tfa.InLagoon(floor.point + Vector3.up * 10.5f) && Tfa.UnderWater(floor.point + Vector3.up * 4f) && !Tfa.UnderWater(floor.point + Vector3.up * 40f)
                && !Physics.CheckSphere(floor.point + Vector3.up * 1.4f, 0.9f, HelperFunctions.terrainMapMask))
            {
                deep = floor.point;
            }
        }
        if (!deep.HasValue)
        {
            Fail($"{name}: a place on the lagoon's floor", $"none in {looked} looked at");
            yield break;
        }
        WindChillZone snow = null;
        MethodInfo apply = AccessTools.Method(typeof(WindChillZone), "ApplyStatus");
        float reach = 0f, sun = 0f;
        bool slipped = false;
        IEnumerator Measure()
        {
            reach = 0f;
            slipped = false;
            HeldWeather.Hold(false);
            try
            {
                for (float until = Time.time + 2f; snow != null && Time.time < until;)
                {
                    local.data.slippy = 0f;
                    snow.hasBeenActiveFor = 10f;
                    snow.currentForceMult = 1f;
                    apply.Invoke(snow, new object[] { local });
                    reach = Mathf.Max(reach, snow.windPlayerFactor);
                    slipped |= local.data.slippy > 0f;
                    yield return null;
                }
            }
            finally
            {
                HeldWeather.Hold(true);
            }
            if (Rules.Enabled(Lvl.HotSun))
            {
                yield return OwnSun(3f, h => sun = h);
            }
        }
        for (float until = Time.time + 40f; Time.time < until && WeatherGrace.Blocking;)
        {
            yield return new WaitForSeconds(1f);
        }
        // (Only now: while the climb's calm lasts every storm is held.)
        snow = FindObjectsByType<WindChillZone>(FindObjectsSortMode.None).Where(z => WeatherPhases.Handles(z) && !A25_AllWeather.SuppressZone(z)).OrderBy(z => z.name == "SnowStorm" ? 0 : 1).FirstOrDefault();
        yield return WarpOnto(a + Vector3.up * 1.2f);
        yield return Measure();
        string dry = $"on the beach: in water {Tfa.UnderWater(local.Center)}, the {(snow != null ? snow.name : "(no storm there to try)")}'s reach {reach:0.00}, slippery {slipped}, the mod's sun {sun * 100f:0.##} in 3 s (in sunlight {InSunlight(local)})";
        bool dryRight = !Tfa.Spares(local) && (snow == null ? !Rules.Enabled(Lvl.AllWeather) : reach > 0f);
        local.photonView.RPC("WarpPlayerRPC", RpcTarget.All, deep.Value + Vector3.up * 1.2f, false);
        yield return new WaitForSeconds(1.5f);
        bool wet = Tfa.UnderWater(local.Center);
        yield return Measure();
        wet &= Tfa.UnderWater(local.Center);
        Screenshot("lagoon-floor");
        yield return null;
        Check($"{name}: in the lagoon's water neither the storms nor the mod's sun reach a scout (18, 23, 25)", dryRight && wet && Tfa.Spares(local) && reach <= 0f && !slipped && sun <= 0f,
            $"{dry}; on its floor at {deep.Value:F0}: in water {wet}, the reach {reach:0.00}, slippery {slipped}, the sun {sun * 100f:0.##} (in sunlight {InSunlight(local)})");
        // What this mod lays out on the Shore lies on its dry land, whatever the tide.
        Vector3[] crabs = FindObjectsByType<BeachCrab>(FindObjectsSortMode.None).Select(c => c.transform.position).ToArray();
        Item[] wild = GroundItems.Placed.Values.SelectMany(l => l).Where(i => i != null && i.itemState == ItemState.Ground).ToArray();
        // (A stick is dropped from half a metre and settles: one may lie a little lower than where it was put.)
        float Under(Item item) => Enumerable.Range(0, 400).Select(i => i * 0.1f).FirstOrDefault(h => !Tfa.InLagoon(item.transform.position + Vector3.up * h));
        string wildDeep = string.Join(", ", wild.Where(i => Tfa.InLagoon(i.transform.position)).Select(i => $"{i.name} {Under(i):0.0} m under the high tide's line"));
        int crabsIn = crabs.Count(Tfa.InLagoon), wildIn = wild.Count(i => Tfa.InLagoon(i.transform.position + Vector3.up * (StoneItem.IsStone(i) ? 0.1f : 1f)));
        Check($"{name}: the crabs, stones and sticks are on its islands and its shores, none in the lagoon even at high tide", Tfa.InLagoon(deep.Value) && !Tfa.InLagoon(a + Vector3.up) && crabs.Length > 0 && crabsIn == 0 && wildIn == 0,
            $"{crabs.Length} crabs, {crabsIn} of them in it; {wild.Length} stones and sticks, {wildIn} in it{(wildDeep.Length > 0 ? $" ({wildDeep})" : "")}; its bottom counts {Tfa.InLagoon(deep.Value)}, its shore {Tfa.InLagoon(a + Vector3.up)}; {Crabs.SpotsFound} spots found for crabs in {Crabs.SpotsTried} tries");
        yield return LagoonGear(name, a, deep.Value);
        yield return WarpOnto(a + Vector3.up * 1.2f);
    }

    /// <summary>
    /// What a scout carries into the lagoon: the Auto-Parachute on the back stays shut in the water however long they are off
    /// the ground, and an open one folds as it touches it; C does nothing in it and going in folds the Glider; a burning Torch
    /// goes out, as TFA's Candles do.
    /// </summary>
    private IEnumerator LagoonGear(string name, Vector3 beach, Vector3 floor)
    {
        Character local = Local;
        CharacterBalloons balloons = local.refs.balloons;
        Item gliderItem = ItemByName("Glider");
        InputSettings.BackgroundBehavior background = InputSystem.settings.backgroundBehavior;
        InputSystem.settings.backgroundBehavior = InputSettings.BackgroundBehavior.IgnoreFocus;
        bool Wet() => Tfa.UnderWater(local.Center);
        int Left() => AutoParachute.ChargesLeft(local.player.backpackSlot.data);
        IEnumerator Under(float over)
        {
            local.photonView.RPC("WarpPlayerRPC", RpcTarget.All, floor + Vector3.up * over, false);
            yield return new WaitForSeconds(1.3f);
        }
        try
        {
            yield return WarpOnto(beach + Vector3.up * 1.2f);
            Backpack parachute = SpawnInFront(AutoParachute.Template, 1.4f)?.GetComponent<Backpack>();
            yield return new WaitForSeconds(0.6f);
            if (parachute != null)
            {
                local.refs.items.lastEquippedSlotTime = 0f;
                parachute.Wear(local);
            }
            for (float until = Time.time + 4f; Time.time < until && !AutoParachute.Wears(local);)
            {
                yield return null;
            }
            if (!AutoParachute.Wears(local))
            {
                Fail($"{name}: an Auto-Parachute can be put on");
                yield break;
            }

            // Off the ground in the water for far longer than a fall takes to open it (each time from the middle of the water again).
            AutoParachute.SetCharges(local.player.backpackSlot.data, AutoParachute.Charges);
            yield return Under(3f);
            bool opened = false;
            float afloat = 0f, longest = 0f, fastest = 0f;
            for (float from = Time.time; Time.time - from < 8f;)
            {
                yield return new WaitForFixedUpdate();
                if (Wet() && !local.data.isGrounded)
                {
                    afloat += Time.fixedDeltaTime;
                    longest = Mathf.Max(longest, Mathf.Min(local.data.sinceGrounded, local.data.sinceJump));
                    fastest = Mathf.Min(fastest, local.data.avarageVelocity.y);
                }
                else if (local.data.isGrounded && !local.warping)
                {
                    local.photonView.RPC("WarpPlayerRPC", RpcTarget.All, floor + Vector3.up * 3f, false);
                }
                opened |= balloons._isParachuteOpen;
            }
            // And as after a long dive, by the game's own count.
            for (float from = Time.time; Time.time - from < 2f;)
            {
                yield return new WaitForFixedUpdate();
                if (Wet())
                {
                    local.data.sinceGrounded = Mathf.Max(local.data.sinceGrounded, 3f);
                    local.data.sinceJump = Mathf.Max(local.data.sinceJump, 3f);
                }
                opened |= balloons._isParachuteOpen;
            }
            Check($"{name}: the Auto-Parachute stays shut in the lagoon's water, however long the scout is off its floor", !opened && afloat > 3f && Left() == AutoParachute.Charges,
                $"{afloat:0.0} s afloat in it (the game counted up to {longest:0.0} s in the air, then 3 s and more; sinking at up to {-fastest:0.0} m/s): opened {opened}, {Left()} of {AutoParachute.Charges} charges left");

            // A real fall into it from high up: it opens in the air and folds in the water.
            local.photonView.RPC("WarpPlayerRPC", RpcTarget.All, floor + Vector3.up * 70f, false);
            float openAt = -1f, wetAt = -1f, foldedAt = -1f;
            bool again = false;
            for (float from = Time.time; Time.time - from < 25f && (foldedAt < 0f || Time.time - foldedAt < 3f);)
            {
                yield return null;
                openAt = openAt < 0f && balloons._isParachuteOpen ? Time.time - from : openAt;
                wetAt = wetAt < 0f && openAt >= 0f && Wet() ? Time.time - from : wetAt;
                again |= foldedAt >= 0f && balloons._isParachuteOpen;
                foldedAt = foldedAt < 0f && wetAt >= 0f && !balloons._isParachuteOpen ? Time.time : foldedAt;
            }
            Check($"{name}: falling into the lagoon the Auto-Parachute opens in the air as ever, folds in the water and stays folded", openAt >= 0f && wetAt > openAt && foldedAt >= 0f && !again && Left() == AutoParachute.Charges - AutoParachute.Cost,
                $"open after {openAt:0.0} s, in the water after {wetAt:0.0} s, folded {(foldedAt >= 0f ? "there" : "never")}, open again {again}; {Left()} of {AutoParachute.Charges} charges left (one opening costs {AutoParachute.Cost})");
            local.player.EmptySlot(Optionable<byte>.Some((byte)3), true);

            // The Glider and its key.
            if (gliderItem != null)
            {
                yield return WarpOnto(beach + Vector3.up * 1.2f);
                yield return SpawnIntoHand(gliderItem);
                yield return Under(3f);
                bool wet = Wet();
                yield return TapC();
                bool byKey = DeployKey.opened != null, prompt = GUIManager.instance.itemPromptSecondary.gameObject.activeSelf && GUIManager.instance.itemPromptSecondary.text.IndexOf("OPEN", StringComparison.OrdinalIgnoreCase) >= 0;
                wet &= Wet();
                local.data.currentStamina = local.GetMaxStamina();
                // Some 8 m over the high tide, looking to where the water goes on for longest.
                Vector3 above = floor + Vector3.up * 21f;
                int Ahead(Vector3 way) => Enumerable.Range(1, 15).TakeWhile(n => Tfa.InLagoon(above + way * n * 10f + Vector3.down * 10f)
                    && HelperFunctions.LineCheck(above, above + way * n * 10f, HelperFunctions.LayerType.TerrainMap).transform == null).Count();
                Vector3 along = Enumerable.Range(0, 16).Select(i => Quaternion.Euler(0f, i * 22.5f, 0f) * Vector3.forward).OrderByDescending(Ahead).First();
                local.photonView.RPC("WarpPlayerRPC", RpcTarget.All, above + Vector3.up * 6f, false);
                yield return new WaitForSeconds(0.8f);
                LookAtPoint(local, local.Head + along * 100f);
                bool dry = !Wet();
                yield return TapC();
                bool inAir = DeployKey.opened != null;
                float entered = -1f, folded = -1f;
                for (float from = Time.time; Time.time - from < 25f && folded < 0f;)
                {
                    yield return null;
                    local.data.currentStamina = local.GetMaxStamina();
                    entered = entered < 0f && Wet() ? Time.time : entered;
                    folded = entered >= 0f && DeployKey.opened == null ? Time.time - entered : folded;
                }
                Check($"{name}: C opens no Glider in the lagoon's water, and one opened in the air folds as it goes into it", wet && !byKey && dry && inAir && entered >= 0f && folded >= 0f && folded < 0.2f,
                    $"in water {wet}: C opened it {byKey} (its prompt shown {prompt}); in the air {dry}: opened {inAir}, in the water {entered >= 0f}, folded {folded:0.00} s later (water ahead for {Ahead(along) * 10} m, the scout ends at {local.Center - floor:F0} from where it began over the floor)");
                yield return PutAway(gliderItem);
            }

            // A burning Torch, next to a burning Faerie Lantern.
            if (TorchItem.Template != null)
            {
                yield return WarpOnto(beach + Vector3.up * 1.2f);
                yield return SpawnIntoHand(TorchItem.Template);
                Lantern torch = local.data.currentItem != null ? local.data.currentItem.GetComponent<Lantern>() : null;
                torch?.LightLantern(true);
                yield return new WaitForSeconds(1f);
                bool burns = torch != null && torch.lit;
                float fuel = torch != null ? torch.fuel : -1f;
                yield return Under(1.2f);
                float from = Time.time, outAfter = -1f;
                while (Time.time - from < 8f && outAfter < 0f)
                {
                    yield return null;
                    outAfter = torch != null && !torch.lit ? Time.time - from : outAfter;
                }
                Check($"{name}: a burning Torch goes out in the lagoon's water, as TFA's Candles do", burns && Wet() && outAfter >= 0f && outAfter < 6f && torch.fuel <= 0f,
                    $"lit on the beach {burns} ({fuel:0} s of fuel), out after {outAfter:0.0} s in the water, {(torch != null ? torch.fuel : -1f):0} s of fuel left");
                yield return PutAway(TorchItem.Template);
            }
        }
        finally
        {
            InputSystem.settings.backgroundBehavior = background;
            if (!local.player.backpackSlot.IsEmpty())
            {
                local.player.EmptySlot(Optionable<byte>.Some((byte)3), true);
            }
        }
    }

    /// <summary>A calm that is over goes on as long as the scouts rest (the snowstorm's clock is asked).</summary>
    private static bool CalmLasts(WindChillZone snow)
    {
        Type phaseType = AccessTools.Inner(typeof(WeatherPhases), "Phase");
        object calm = AccessTools.CreateInstance(phaseType);
        Traverse t = Traverse.Create(calm);
        t.Field("run").SetValue(Net.RunKey);
        t.Field("clock").SetValue(Net.Clock - 100.0);
        t.Field("duration").SetValue(10f);
        t.Field("active").SetValue(false);
        t.Field("direction").SetValue(1);
        Traverse state = Traverse.Create(typeof(WeatherPhases)).Field("snow").Field("state");
        state.SetValue(calm);
        WeatherPhases.Apply(snow);
        return ReferenceEquals(state.GetValue(), calm);
    }

    /// <summary>
    /// True Final Ascent's extreme weathers (3.4 on), started one after another as its weather menu does: what they spawn
    /// keeps TFA's numbers while the game's own get ascent 17's, and its Crimson Hunt's Scoutmaster is TFA's. Then the first
    /// campfire is lit: TFA's break in the weather holds this mod's too, until the scout goes on.
    /// </summary>
    private IEnumerator TfaExtremes()
    {
        Type weather = Tfa.Present ? TfaType("FinalAscentWeather") : null;
        MethodInfo start = weather != null ? AccessTools.Method(weather, "Start", new[] { typeof(string), typeof(float), typeof(bool) }) : null;
        MethodInfo stop = weather != null ? AccessTools.Method(weather, "Stop") : null;
        Type level = TfaType("FinalAscentApoLevel");
        MethodInfo manual = level != null ? AccessTools.Method(level, "RestoreManual") : null;
        if (!Tfa.ApocalypseActive || start == null || stop == null || manual == null)
        {
            Info("TFA's extreme weathers are skipped", $"Apocalypse {Tfa.ApocalypseActive}, started by hand {start != null}, stopped {stop != null}, manual {manual != null}");
            yield break;
        }
        Character local = Local;
        void Manual(bool on)
        {
            manual.Invoke(null, new object[] { on });
            PhotonNetwork.CurrentRoom.SetCustomProperties(new ExitGames.Client.Photon.Hashtable { { "APOM", on } });
        }
        IEnumerator Off()
        {
            for (float until = Time.time + 12f; Time.time < until && Tfa.WeatherRunning;)
            {
                stop.Invoke(null, null);
                yield return new WaitForSeconds(0.5f);
            }
            TidyThorns();
            yield return new WaitForSeconds(1.5f);
        }
        IEnumerator On(string key, bool extreme)
        {
            yield return Off();
            start.Invoke(null, new object[] { key, 90f, extreme });
            for (float until = Time.time + 10f; Time.time < until && (Tfa.Weather != key || Tfa.WeatherExtreme != extreme);)
            {
                yield return null;
            }
        }
        IEnumerator Until(Func<bool> done, float seconds)
        {
            for (float until = Time.time + seconds; Time.time < until && !done();)
            {
                TidyThorns();
                yield return new WaitForSeconds(0.25f);
            }
        }
        Protect(true);
        Manual(true);
        try
        {
            yield return new WaitForSeconds(1f);

            // The Pollen Storm's bees, next to a swarm of the game's.
            yield return On("hayfever", true);
            GameObject plainBees = PhotonNetwork.Instantiate(A17_BeeAmbush.PrefabName(), local.Center + Vector3.up * 25f, Quaternion.identity);
            BeeSwarm[] Stormy() => FindObjectsByType<BeeSwarm>(FindObjectsSortMode.None).Where(s => Tfa.Tagged(s.photonView)).ToArray();
            yield return Until(() => Stormy().Length > 0, 30f);
            yield return new WaitForSeconds(0.5f);
            BeeSwarm bees = Stormy().FirstOrDefault();
            BeeSwarm own = plainBees != null ? plainBees.GetComponent<BeeSwarm>() : null;
            BeeSwarm games = Beehive.ALL_BEEHIVES.Select(h => h != null ? h.beeSwarmPrefab : null).FirstOrDefault(p => p != null) ?? A17_BeeAmbush.template;
            string Bees(BeeSwarm s) => s == null ? "none" : $"stings within {s.stingerField.radius:0.0#} m, stays with its hive for {s.maxHiveDistance:0} m, angry for {s.beesAngerTimeHiveDestroyed:0} s";
            Check("the bees of TFA's Pollen Storm stay TFA's, the game's own get ascent 17's numbers", bees != null && own != null && Tfa.WeatherExtreme
                    && Mathf.Approximately(bees.stingerField.radius, games.stingerField.radius) && !Mathf.Approximately(bees.beesAngerTimeHiveDestroyed, A17_Hazards.BeeAngerSeconds)
                    && !Mathf.Approximately(own.stingerField.radius, games.stingerField.radius) && Mathf.Approximately(own.maxHiveDistance, A17_Hazards.BeeChaseDistance),
                $"weather '{Tfa.Weather}', extreme {Tfa.WeatherExtreme}; {Stormy().Length} swarm(s) of the storm's: {Bees(bees)}; the game's own: {Bees(own)}; as the game makes them: {Bees(games)}");
            if (plainBees != null)
            {
                PhotonNetwork.Destroy(plainBees);
            }

            // The Wisp Swarm's ghosts (conjured out of some of its wisps).
            yield return On("wisps", true);
            GhostBall games2 = Resources.Load<GameObject>("GhostBall")?.GetComponent<GhostBall>();
            GhostBall[] Conjured() => FindObjectsByType<GhostBall>(FindObjectsSortMode.None).Where(g => Tfa.Tagged(g.photonView)).ToArray();
            AccessTools.Method(TfaType("FinalAscentWispSwarm"), "Conjure", new[] { typeof(Vector3), typeof(string) })?.Invoke(null, new object[] { local.Center + new Vector3(0f, 9f, 25f), "x.wisps" });
            yield return Until(() => Conjured().Length > 0, 10f);
            yield return new WaitForSeconds(0.5f);
            GhostBall ghost = Conjured().FirstOrDefault();
            string Ghost(GhostBall g) => g == null ? "none" : $"armed after {g.timeBeforeExplosion:0.0#} s, no going back after {g.timeBeforeNoGoingBackImGonnaExplode:0.0#} s, lives {g.lifetime:0} s";
            if (ghost == null || games2 == null)
            {
                Info("no ghost of TFA's Wisp Swarm came within 10 s", $"weather '{Tfa.Weather}', extreme {Tfa.WeatherExtreme}");
            }
            else
            {
                Check("the ghosts TFA's Wisp Swarm conjures stay TFA's", Mathf.Approximately(ghost.timeBeforeNoGoingBackImGonnaExplode, games2.timeBeforeNoGoingBackImGonnaExplode) && !A17_GloomGhost.OnFor(ghost),
                    $"{Conjured().Length} of them: {Ghost(ghost)}; as the game makes them: {Ghost(games2)}; ascent 17's: no going back after 0.9 s");
            }

            // High Noon's tumbleweeds, next to one of the game's.
            yield return On("cactusrain", true);
            TumbleWeed[] Weeds() => FindObjectsByType<TumbleWeed>(FindObjectsSortMode.None).Where(w => Tfa.Tagged(w.GetComponent<PhotonView>())).ToArray();
            MethodInfo place = AccessTools.Method(TfaType("FinalAscentHighNoonWeeds"), "Place");
            for (int i = 0; i < 40 && Weeds().Length == 0; i++)
            {
                place?.Invoke(null, new object[] { local.Center.x + UnityEngine.Random.Range(-20f, 20f), local.Center.z + UnityEngine.Random.Range(-20f, 20f), local.Center.y, "FA_HighNoonWeed", "[test]" });
                yield return new WaitForSeconds(0.1f);
            }
            GameObject plainWeed = PhotonNetwork.InstantiateRoomObject("tumbleweed", local.Center + Vector3.up * 30f, Quaternion.identity);
            yield return new WaitForSeconds(0.3f);
            TumbleWeed games3 = Resources.Load<GameObject>("tumbleweed")?.GetComponent<TumbleWeed>();
            TumbleWeed weed = Weeds().FirstOrDefault();
            TumbleWeed plain = plainWeed != null ? plainWeed.GetComponent<TumbleWeed>() : null;
            string Weed(TumbleWeed w) => w == null ? "none" : $"power {w.powerMultiplier:0.####}, rolling {w.rollForce:0.##}";
            if (weed == null || games3 == null || plain == null)
            {
                Info("no tumbleweed of TFA's High Noon came", $"weather '{Tfa.Weather}', extreme {Tfa.WeatherExtreme}; the game's own {Weed(plain)}, as made {Weed(games3)}");
            }
            else
            {
                Check("the tumbleweeds of TFA's High Noon stay TFA's, the game's own hit 1.5 times as hard (17)",
                    Mathf.Approximately(weed.powerMultiplier, games3.powerMultiplier) && Mathf.Abs(plain.powerMultiplier - games3.powerMultiplier * 1.5f) < 0.0005f,
                    $"High Noon's: {Weed(weed)}; the game's own: {Weed(plain)}; as the game makes them: {Weed(games3)}");
            }
            if (plainWeed != null)
            {
                PhotonNetwork.Destroy(plainWeed);
            }

            // The Supercell's tornado. (No Cactus Balls after the rain here: they are tried on their own.)
            AccessTools.Method(TfaType("FinalAscentBallMode"), "SkipNext")?.Invoke(null, null);
            yield return On("storm", true);
            Tornado[] Cells() => FindObjectsByType<Tornado>(FindObjectsSortMode.None).Where(c => Tfa.Spawned(c)).ToArray();
            yield return Until(() => Cells().Length > 0, 45f);
            Tornado cell = Cells().FirstOrDefault();
            Check("the tornado of TFA's Supercell is told apart as TFA's", cell != null && !ExtraTornadoes.IsCustom(cell),
                cell != null ? $"'{cell.name}', tagged {string.Join(", ", (cell.GetComponent<PhotonView>().InstantiationData ?? new object[0]).Select(d => d?.ToString()))}"
                    : $"none within 45 s; weather '{Tfa.Weather}', extreme {Tfa.WeatherExtreme}; tornadoes about {FindObjectsByType<Tornado>(FindObjectsSortMode.None).Length}");

            // The Blood Moon leaves this mod's Scoutmaster alone, its extreme form sends its own.
            yield return On("blood", false);
            bool plainMoon = Tfa.Weather == "blood" && !Tfa.WeatherExtreme && !Tfa.ScoutmasterEvent;
            string moon = $"Blood Moon: weather '{Tfa.Weather}', extreme {Tfa.WeatherExtreme}, his own Scoutmaster {Tfa.ScoutmasterEvent}";
            yield return On("blood", true);
            yield return new WaitForSeconds(2f);
            Check("TFA's Crimson Hunt sends its own Scoutmaster (this mod's hunt steps aside), its Blood Moon does not (11)", plainMoon && Tfa.WeatherExtreme && Tfa.ScoutmasterEvent && !A11_RuleZero.Hunting,
                $"{moon}; Crimson Hunt: weather '{Tfa.Weather}', extreme {Tfa.WeatherExtreme}, its own {Tfa.ScoutmasterEvent}, this mod's hunting {A11_RuleZero.Hunting}");
            MushroomZombie[] Risen() => FindObjectsByType<MushroomZombie>(FindObjectsSortMode.None).Where(z => Tfa.Tagged(z.photonView)).ToArray();
            yield return Until(() => Risen().Length > 0, 25f);
            MushroomZombie risen = Risen().FirstOrDefault();
            if (risen != null)
            {
                Check("the zombies of TFA's Blood Moon choose their scouts as TFA has them (17)", !ZombieTargets.Hunting(risen), $"{Risen().Length} of them; counted among those this mod shares out: {ZombieTargets.Hunting(risen)}");
            }
            else
            {
                Info("no zombie of TFA's Blood Moon rose within 25 s");
            }
            yield return Off();
            TfaPartsFound("during its weathers");
        }
        finally
        {
            stop.Invoke(null, null);
            Manual(false);
        }
        yield return CampfireBreak(stop);
    }

    /// <summary>On a regular map with TFA's Apocalypse (no FINAL ASCENT, no Builder): the break a lit campfire brings, and its flood's water.</summary>
    private IEnumerator TfaBreak()
    {
        Type weather = Tfa.Present ? TfaType("FinalAscentWeather") : null;
        MethodInfo start = weather != null ? AccessTools.Method(weather, "Start", new[] { typeof(string), typeof(float), typeof(bool) }) : null;
        MethodInfo stop = weather != null ? AccessTools.Method(weather, "Stop") : null;
        MethodInfo manual = AccessTools.Method(TfaType("FinalAscentApoLevel"), "RestoreManual");
        MethodInfo levelAt = AccessTools.Method(TfaType("FinalAscentFlood"), "LevelAt", new[] { typeof(Vector3) });
        if (!Tfa.ApocalypseActive || start == null || stop == null || manual == null || levelAt == null)
        {
            Info("TFA's campfire break and flood are skipped", $"Apocalypse {Tfa.ApocalypseActive}, started by hand {start != null}, stopped {stop != null}, manual {manual != null}, water {levelAt != null}");
            yield break;
        }
        Character local = Local;
        Vector3 beach = local.Center;
        Protect(true);
        yield return UntilUp(local);
        // The flood first, on the beach: by hand, so that nothing else comes.
        manual.Invoke(null, new object[] { true });
        PhotonNetwork.CurrentRoom.SetCustomProperties(new ExitGames.Client.Photon.Hashtable { { "APOM", true } });
        for (float until = Time.time + 12f; Time.time < until && Tfa.WeatherRunning;)
        {
            stop.Invoke(null, null);
            yield return new WaitForSeconds(0.5f);
        }
        bool dry = !Tfa.UnderWater(local.Center);
        start.Invoke(null, new object[] { "flood", 90f, false });
        float began = Time.time, wetAfter = -1f, level = float.NaN;
        for (; Time.time - began < 60f && wetAfter < 0f;)
        {
            level = (float)levelAt.Invoke(null, new object[] { local.Center });
            wetAfter = level > local.Center.y + 0.3f ? Time.time - began : wetAfter;
            yield return new WaitForSeconds(0.25f);
        }
        if (wetAfter < 0f)
        {
            Info("TFA's flood did not reach the scout within 60 s", $"its water at {level:0.0} m, the scout at {local.Center.y:0.0} m (FINAL ASCENT {Tfa.FinalAscentActive})");
        }
        else
        {
            Check("in TFA's flood on a regular map a scout counts as in its water: the storms and suns leave them alone, the parachute and the Glider stay shut", dry && Tfa.UnderWater(local.Center) && Tfa.Spares(local) && !Tfa.FinalAscentActive,
                $"dry before {dry}; after {wetAfter:0} s its water at {level:0.0} m, the scout at {local.Center.y:0.0} m: in it {Tfa.UnderWater(local.Center)}, spared {Tfa.Spares(local)} (FINAL ASCENT {Tfa.FinalAscentActive})");
        }
        for (float until = Time.time + 12f; Time.time < until && Tfa.WeatherRunning;)
        {
            stop.Invoke(null, null);
            yield return new WaitForSeconds(0.5f);
        }
        manual.Invoke(null, new object[] { false });
        PhotonNetwork.CurrentRoom.SetCustomProperties(new ExitGames.Client.Photon.Hashtable { { "APOM", false } });
        yield return CampfireBreak(stop);
        yield return WarpOnto(beach);
    }

    /// <summary>The first campfire, lit with TFA's weathers rolling: its break holds this mod's calm and extra tornadoes too (25), until the scout goes on.</summary>
    private IEnumerator CampfireBreak(MethodInfo stop)
    {
        Character local = Local;
        Campfire fire = Campfire.ALL_CAMPFIRES.FirstOrDefault(c => c != null && !c.Lit && c.advanceToSegment == Segment.Tropics);
        if (fire == null || !Rules.Enabled(Lvl.AllWeather))
        {
            Info("TFA's campfire break is skipped", fire == null ? "no unlit first campfire" : $"ascent {target}");
            yield break;
        }
        IEnumerator Clear(float seconds)
        {
            for (float until = Time.time + seconds; Time.time < until;)
            {
                if (Tfa.WeatherRunning)
                {
                    stop.Invoke(null, null);
                }
                yield return null;
            }
        }
        int Tornadoes() => FindObjectsByType<Tornado>(FindObjectsSortMode.None).Count(ExtraTornadoes.IsCustom);
        WindChillZone Snow() => FindObjectsByType<WindChillZone>(FindObjectsSortMode.None).FirstOrDefault(z => z.name == "SnowStorm" && WeatherPhases.Handles(z));
        Vector3 stand = fire.transform.position + Vector3.back * 1.8f + Vector3.up * 1.2f;
        yield return WarpOnto(stand);
        bool before = Tfa.RestPaused;
        Step("light the first campfire", () => fire.Interact_CastFinished(local));
        for (float until = Time.time + 12f; Time.time < until && !Tfa.RestPaused;)
        {
            yield return null;
        }
        yield return Clear(3f);
        bool paused = Tfa.RestPaused;
        HeldWeather.Hold(false);
        ExtraTornadoes.untilNext = 0f;
        int had = Tornadoes();
        yield return Clear(3f);
        int came = Tornadoes() - had;
        WindChillZone snow = Snow();
        bool held = snow != null && CalmLasts(snow);
        Check("in the break a lit campfire brings in TFA's Apocalypse, a calm lasts and no extra tornado comes (25)", !before && paused && came == 0 && held,
            $"a break before it was lit {before}, after {paused}; extra tornadoes come {came}; the calm lasts {held} ({(snow != null ? snow.name : "no snowstorm")})");
        yield return WarpOnto(stand + Vector3.back * 45f + Vector3.up * 6f);
        for (float until = Time.time + 8f; Time.time < until && Tfa.RestPaused;)
        {
            yield return null;
        }
        yield return Clear(2f);
        bool over = !Tfa.RestPaused;
        snow = Snow();
        bool moves = snow != null && !CalmLasts(snow);
        Check("once the scout leaves the fire, the weather moves on again (25)", over && moves,
            $"the break over {over}, {Vector3.Distance(fire.transform.position, local.Center):0} m from the fire (it reaches {fire.moraleBoostRadius:0} m); the weather moves on {moves}");
        ExtraTornadoes.untilNext = 100000f;
        WeatherPhases.Reset();
        HeldWeather.Hold(true);
    }

    /// <summary>
    /// A scout turned into TFA's Cactus Ball (for a minute or so after its Cactus Rain) and warped: as by a Warp Compass,
    /// they come out where they are sent and stay there. Bare: with every patch of this mod taken off first, to tell
    /// whose doing it is when they do not.
    /// </summary>
    private IEnumerator TfaBallWarp(bool bare)
    {
        Type weather = Tfa.Present ? TfaType("FinalAscentWeather") : null;
        MethodInfo start = weather != null ? AccessTools.Method(weather, "Start", new[] { typeof(string), typeof(float), typeof(bool) }) : null;
        MethodInfo stop = weather != null ? AccessTools.Method(weather, "Stop") : null;
        MethodInfo manual = AccessTools.Method(TfaType("FinalAscentApoLevel"), "RestoreManual");
        MethodInfo clings = AccessTools.Method(TfaType("FinalAscentBallBody"), "Clings", new[] { typeof(Character) });
        PropertyInfo mine = AccessTools.Property(TfaType("FinalAscentBallBody"), "Local");
        FieldInfo on = AccessTools.Field(TfaType("FinalAscentBallBody"), "_on"), rigOf = AccessTools.Field(TfaType("FinalAscentBallBody"), "_rig");
        if (!Tfa.ApocalypseActive || start == null || stop == null || manual == null || on == null || rigOf == null)
        {
            Info("the Cactus Ball's warp is skipped", $"Apocalypse {Tfa.ApocalypseActive}; start {start != null}, ball {on != null} {rigOf != null} {mine != null} {clings != null}");
            yield break;
        }
        Character local = Local;
        manual.Invoke(null, new object[] { true });
        PhotonNetwork.CurrentRoom.SetCustomProperties(new ExitGames.Client.Photon.Hashtable { { "APOM", true } });
        Protect(true);
        yield return UntilUp(local);
        start.Invoke(null, new object[] { "cactusrain", 90f, false });
        yield return new WaitForSeconds(3f);
        for (float until = Time.time + 10f; Time.time < until && Tfa.WeatherRunning;)
        {
            stop.Invoke(null, null);
            yield return new WaitForSeconds(0.5f);
        }
        Component Ball() => local.GetComponent(TfaType("FinalAscentBallBody"));
        bool Rolls() => Ball() != null && (bool)on.GetValue(Ball());
        for (float until = Time.time + 15f; Time.time < until && !Rolls();)
        {
            yield return null;
        }
        bool rolls = Rolls();
        Info("the scout is a Cactus Ball", $"{rolls}; at {local.Center:F1}");
        if (bare)
        {
            HarmonyLib.Harmony.UnpatchID(UltimateAscent.Plugin.Guid);
            Info("every patch of this mod taken off");
        }
        yield return new WaitForSeconds(2f);
        Campfire fire = Campfire.ALL_CAMPFIRES.FirstOrDefault(c => c != null && c.advanceToSegment == Segment.Tropics);
        Vector3 spot = (fire != null ? fire.transform.position : local.Center + Vector3.forward * 40f) + Vector3.back * 2.5f + Vector3.up * 1.4f;
        Transform hip = local.refs.hip.transform, torso = local.GetBodypart(BodypartType.Torso).transform;
        string chain = "";
        for (Transform up = torso; up != null && up != hip.parent; up = up.parent)
        {
            chain += $"{up.name}{(up.GetComponent<Rigidbody>() != null ? "*" : "")} < ";
        }
        Info("the scout's middle hangs from their hip by (* a body of its own)", $"{chain}; held still {local.refs.hip.Rig.isKinematic}; own syncing {Physics.autoSyncTransforms}");
        for (int turn = 1; turn <= 3 && Rolls(); turn++)
        {
            Vector3 to = turn % 2 == 1 ? spot : spot + Vector3.back * 6f + Vector3.up * 1.5f, from = local.Center;
            local.photonView.RPC("WarpPlayerRPC", RpcTarget.All, to, false);
            float fastest = 0f, farthest = 0f, over = -1f, began = Time.time, worst = 0f;
            string body = "";
            List<string> steps = new List<string>();
            int step = 0;
            while (Time.time - began < 3f && !float.IsNaN(local.Center.x))
            {
                yield return new WaitForFixedUpdate();
                if (step++ < 70 && turn == 1)
                {
                    Rigidbody around = rigOf.GetValue(Ball()) as Rigidbody;
                    steps.Add($"{step}{(local.warping ? "w" : "")}: hip {hip.position - to:F1} (body {local.refs.hip.Rig.position - to:F1}), middle {torso.position - to:F1} (body {torso.GetComponent<Rigidbody>().position - to:F1}), ball {(around != null ? (around.position - to).ToString("F1") : "none")}");
                }
                over = over < 0f && !local.warping && Time.time - began > 0.1f ? Time.time - began : over;
                float speed = local.data.avarageVelocity.magnitude, off = Vector3.Distance(local.Center, to);
                fastest = Mathf.Max(fastest, over >= 0f ? speed : 0f);
                farthest = Mathf.Max(farthest, over >= 0f ? off : 0f);
                Rigidbody ball = rigOf.GetValue(Ball()) as Rigidbody;
                foreach (Bodypart part in local.refs.ragdoll.partList)
                {
                    float moves = part.Rig.linearVelocity.magnitude;
                    if (moves > worst)
                    {
                        worst = moves;
                        body = $"{part.partType} at {moves:0} m/s after {Time.time - began:0.00} s";
                    }
                }
            }
            Check($"a Cactus Ball warped ({turn}) comes out where it is sent and stays there{(bare ? ", without this mod's patches" : "")}", over >= 0f && farthest < 25f && fastest < 40f,
                $"{Vector3.Distance(from, to):0} m; the warp took {over:0.00} s; after it at most {farthest:0} m off and {fastest:0} m/s; the fastest part: {body}");
            foreach (string line in steps)
            {
                Info("  from where it is sent, step", line);
            }
            if (float.IsNaN(local.Center.x) || farthest > 1000f)
            {
                break;
            }
        }
    }
}
