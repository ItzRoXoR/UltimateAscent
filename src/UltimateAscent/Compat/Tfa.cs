using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using BepInEx.Bootstrap;
using HarmonyLib;
using Photon.Pun;
using UltimateAscent.Core;
using UnityEngine;

namespace UltimateAscent.Compat;

/// <summary>
/// True Final Ascent (CptPICHU) integration. TFA has no public API, so everything goes through
/// reflection and is guarded: if TFA changes, the integration switches itself off and the rest of
/// the mod keeps working.
/// <list type="bullet">
/// <item>FINAL ASCENT stacks every biome into the vanilla segments; TFA's stage tracking tells
/// where the scouts really are, and its cold-night count tells where the nights end. Its Builder
/// (TFA 3.0) packs any chain of biomes into them, repeats included: there its blocks tell each one's
/// ground and campfires (<see cref="Stages"/>), its rest stops spare the resting scouts from the
/// weather and the sun (<see cref="RestSpares"/>), and the sun shines through its invisible walls
/// (<see cref="SunLineCheck"/>). Blocks can also go down the mountain (<see cref="Descending"/>, TFA 3.2),
/// be made up to five times as big (<see cref="ScoutmasterLead"/>) or be the flat Shore with its
/// lagoon to dive in (<see cref="UnderWater"/>, <see cref="InLagoon"/>, TFA 3.3).</item>
/// <item>Apocalypse mode: TFA decides how hard its own events are, so this mod's rules leave them
/// alone. What TFA's code does to a scout (<see cref="Causing"/>), what its events spawn
/// (<see cref="Spawned"/>) and, for what cannot be traced, the weather TFA is running
/// (<see cref="Weather"/>) are kept out of the rules that would change them. The same goes for a
/// weather another mod starts through TFA (TFA 3.0 on), in any climb. Its Flash Freeze holds this mod's creatures and
/// rules too (<see cref="FrozenAt"/>). What TFA has dealt with itself (a slip its Spike Boots kept a scout from, a suitcase
/// a Mini scout cannot open alone) is left alone: this mod's patches of the same methods come after TFA's and step aside.</item>
/// </list>
/// </summary>
internal static class Tfa
{
    internal const string Guid = "com.CptPICHU.peak.truefinalascent";

    private const string Ns = "TrueFinalAscent.";

    /// <summary>
    /// How what TFA puts in the network data of the things its events spawn begins: "FA_BloodMoon", "FA_CactusRain",
    /// "FA_SUPPLY"; from TFA 3.4 on also "TFA.x.storm" (its Supercell's tornado) and "x.wisps", "x.blood" (the ghosts of
    /// its Wisp Swarm and its Crimson Hunt).
    /// </summary>
    private static readonly string[] SpawnTags = { "FA_", "TFA.", "x." };

    /// <summary>
    /// TFA components that TFA adds to the game's own objects, not to what its events spawn: the voice lines it gives
    /// every Mandrake, and what it builds its mountain with (its start camp, its rest stops, the parts of its blocks that
    /// it makes bigger or floods, the lagoon's sea floor). They do not make an object, or what stands on it, an event's.
    /// </summary>
    private static readonly HashSet<string> OnGameObjects = new HashSet<string>(new[]
    {
        "FinalAscentMandrakeLine",
        "FinalAscentStartSupplies", "FinalAscentStartFrames", "FinalAscentStartMood", "FinalAscentStartPondWatch", "FinalAscentStartBed", "FinalAscentStartVineLate",
        "FinalAscentRestArea", "FinalAscentRestLinkLate", "FinalAscentCanyonRope", "FinalAscentCanyonRopeLook",
        "FinalAscentCitadelReach", "FinalAscentKilnReach", "FinalAscentGloomBedFollow", "FinalAscentLavaFollow",
        "FinalAscentSeaFindLoot", "FinalAscentSeaFloorLook",
    }.Select(name => Ns + name), StringComparer.Ordinal);

    private static bool? present;
    private static bool broken;

    private static Assembly assembly;
    private static PropertyInfo finalAscentActive;
    private static MethodInfo placeCurrent;
    private static MethodInfo placeInRun;
    private static PropertyInfo apocalypseActive;
    private static PropertyInfo weatherApplied;
    private static PropertyInfo modWeatherApplied;
    private static PropertyInfo iceFogDrawing;
    private static MethodInfo terrainComeBack;
    private static bool terrainFailed;
    private static MethodInfo coldNightReached;
    private static PropertyInfo mildNights;
    private static PropertyInfo chainBuild;
    private static PropertyInfo currentStage;
    private static MethodInfo allStages;
    private static FieldInfo stageKind;
    private static FieldInfo stageRoot;
    private static FieldInfo stageTerrain;
    private static FieldInfo stageCampfire;
    private static FieldInfo stageOrdinal;
    private static FieldInfo stageMod;
    private static PropertyInfo stageExit;
    private static FieldInfo chainBlocks;
    private static FieldInfo blockPercent;
    private static FieldInfo blockGrow;
    private static PropertyInfo summitKeeper;
    private static PropertyInfo restPaused;
    private static MethodInfo restSpares;
    private static MethodInfo sunLineCheck;
    private static Func<Transform, bool> builderWall;
    private static Func<Character, float> sizeOf;
    private static Func<bool> weatherExtreme;
    private static Func<bool> stageDescends;
    private static Func<bool> campfirePaused;
    private static Func<bool> rankedDaily;
    private static MethodInfo scoutmasterShare;
    private static Func<Character, string> scoutmasterSafe;
    private static Func<Vector3, bool> waterCovers;
    private delegate bool LagoonFloor(int place, out float floor, out Vector2 x, out Vector2 z);
    private static LagoonFloor lagoonFloor;
    private static Func<IReadOnlyList<int>> lagoons;
    private static Func<bool>[] handsTied = new Func<bool>[0];
    private static Func<bool> freezeHolds;
    private static Func<bool> freezeClears;
    private static Func<bool> freezeSolid;
    private static Func<Vector3, bool> freezeAt;
    private static ICollection<Component> freezeCold;

    internal static bool Present => present ??= Chainloader.PluginInfos.ContainsKey(Guid) && Bind();

    private static bool Bind()
    {
        try
        {
            Type finalAscent = OtherMods.Find(Ns + "FinalAscent");
            Type place = OtherMods.Find(Ns + "FinalAscentPlace");
            Type apocalypse = OtherMods.Find(Ns + "FinalAscentApocalypse");
            Type builder = OtherMods.Find(Ns + "FinalAscentBuilder");
            Type weather = OtherMods.Find(Ns + "FinalAscentWeather");

            finalAscentActive = AccessTools.Property(finalAscent, "Active");
            placeCurrent = AccessTools.Method(place, "Current");
            placeInRun = AccessTools.Method(place, "InRun");
            apocalypseActive = AccessTools.Property(apocalypse, "Active");
            weatherApplied = AccessTools.Property(weather, "Applied");
            // Optional (TFA 3.0 on): a weather another mod started through TFA, in any climb.
            modWeatherApplied = weather != null ? AccessTools.Property(weather, "AppliedApi") : null;
            // Optional: without it the fog colour simply does not check for TFA's Ice Fog.
            iceFogDrawing = AccessTools.Property(OtherMods.Find(Ns + "FinalAscentIceFog"), "Drawing");
            // Optional: without it, leaving FINAL ASCENT by wrapping around leaves the TerrainRandomiser mod as TFA set it.
            Type terrain = OtherMods.Find(Ns + "FinalAscentTerrainRandomiser");
            terrainComeBack = terrain != null ? AccessTools.Method(terrain, "ComeBack") : null;
            // Optional (TFA 2.9 on): how far FINAL ASCENT has come for the cold nights; without it the progress points count.
            Type coldNight = OtherMods.Find(Ns + "FinalAscentColdNight");
            coldNightReached = coldNight != null ? AccessTools.Method(coldNight, "Reached", new[] { typeof(MountainProgressHandler) }) : null;
            // Optional (TFA 3.0 on): a biome of another mod that has mild nights, where TFA's cold nights stay away.
            Type modBiomes = OtherMods.Find(Ns + "FinalAscentModBiomes");
            mildNights = modBiomes != null ? AccessTools.Property(modBiomes, "MildNights") : null;
            // Optional (TFA 3.0 on): the Builder's climb, block by block; without it the Builder is taken as FINAL ASCENT.
            Type segments = OtherMods.Find(Ns + "FinalAscentSegments");
            Type stage = OtherMods.Find(Ns + "FinalAscentStage");
            chainBuild = builder != null ? AccessTools.Property(builder, "ChainBuild") : null;
            summitKeeper = builder != null ? AccessTools.Property(builder, "SummitKeeper") : null;
            currentStage = segments != null ? AccessTools.Property(segments, "CurrentStage") : null;
            allStages = segments != null ? AccessTools.Method(segments, "AllStages") : null;
            if (stage != null)
            {
                stageKind = AccessTools.Field(stage, "Kind");
                stageRoot = AccessTools.Field(stage, "Root");
                stageTerrain = AccessTools.Field(stage, "Terrain");
                stageCampfire = AccessTools.Field(stage, "Campfire");
                stageOrdinal = AccessTools.Field(stage, "Ordinal");
                stageMod = AccessTools.Field(stage, "Mod");
                stageExit = AccessTools.Property(stage, "Exit");
            }
            if (chainBuild == null || currentStage == null || allStages == null || stageKind == null || stageRoot == null || stageTerrain == null || stageCampfire == null || stageOrdinal == null || stageExit == null)
            {
                chainBuild = null;
            }
            // Optional (TFA 3.2 on): how big the Builder built each block; without it each counts as its normal size.
            Type chain = OtherMods.Find(Ns + "FinalAscentChain");
            Type block = OtherMods.Find(Ns + "ChainInstance");
            chainBlocks = chain != null ? AccessTools.Field(chain, "Instances") : null;
            blockPercent = block != null ? AccessTools.Field(block, "Percent") : null;
            blockGrow = block != null ? AccessTools.Field(block, "Grow") : null;
            // Optional (TFA 3.0 on): the Builder's rest stops, where the weather and the sun leave resting scouts alone.
            Type rest = OtherMods.Find(Ns + "FinalAscentRestPause");
            restPaused = rest != null ? AccessTools.Property(rest, "Paused") : null;
            restSpares = rest != null ? AccessTools.Method(rest, "Spares", new[] { typeof(Character) }) : null;
            // Optional (TFA 3.0 on): a look at the sun that passes through the Builder's invisible walls between its blocks.
            Type shelter = OtherMods.Find(Ns + "FinalAscentSunShelter");
            sunLineCheck = shelter != null ? AccessTools.Method(shelter, "LineCheck") : null;
            // Optional (TFA 3.0 on): the Builder's invisible walls between its blocks, which what the wind carries passes.
            MethodInfo wall = builder != null ? AccessTools.Method(builder, "IsFogWall", new[] { typeof(Transform) }) : null;
            builderWall = wall != null ? Delegate.CreateDelegate(typeof(Func<Transform, bool>), wall, false) as Func<Transform, bool> : null;
            // Optional (TFA 3.0 on): how big its Mini and Mega sizes make a scout.
            MethodInfo size = AccessTools.Method(OtherMods.Find(Ns + "FinalAscentSizeRange"), "Of", new[] { typeof(Character) });
            sizeOf = size != null ? Delegate.CreateDelegate(typeof(Func<Character, float>), size, false) as Func<Character, float> : null;
            // Optional (TFA 3.4 on): its weathers' extreme forms, and the break in the weather that a lit campfire brings.
            weatherExtreme = Flag("FinalAscentWeather", "AppliedExtreme");
            campfirePaused = Flag("FinalAscentCampfirePause", "Paused");
            // Optional: a run on its daily map that counts for its board.
            rankedDaily = Flag("FinalAscentDailyRun", "Ranked");
            // Optional (TFA 3.2 on): the Builder's blocks that go down the mountain, and what it asks of its Scoutmaster.
            stageDescends = Flag("FinalAscentDescentRules", "InStage");
            Type reach = OtherMods.Find(Ns + "FinalAscentScoutmasterReach");
            scoutmasterShare = reach != null ? AccessTools.Method(reach, "Share") : null;
            scoutmasterSafe = Asks<Func<Character, string>>("FinalAscentScoutmasterSafe", "SafeWhy", typeof(Character));
            // Optional: water to dive in (its flood's, and from TFA 3.3 on its lagoon's).
            waterCovers = Asks<Func<Vector3, bool>>("FinalAscentFlood", "Covers", typeof(Vector3));
            lagoonFloor = Asks<LagoonFloor>("FinalAscentShoreFlat", "Floor", typeof(int), typeof(float).MakeByRefType(), typeof(Vector2).MakeByRefType(), typeof(Vector2).MakeByRefType());
            Type flat = OtherMods.Find(Ns + "FinalAscentShoreFlat");
            MethodInfo flats = flat != null ? AccessTools.PropertyGetter(flat, "Places") : null;
            lagoons = flats != null && flats.IsStatic ? Delegate.CreateDelegate(typeof(Func<IReadOnlyList<int>>), flats, false) as Func<IReadOnlyList<int>> : null;
            // Optional: what takes a scout's hands from them (buried by its avalanche, struck by its lightning, a zombie of its Spore Bloom).
            handsTied = new[] { Flag("FinalAscentAvalanche", "Frozen"), Flag("FinalAscentThunder", "Frozen"), Flag("FinalAscentSporeBloom", "SelfZombie") }.Where(flag => flag != null).ToArray();
            // Optional (TFA 3.1 on): its Flash Freeze.
            Type freeze = OtherMods.Find(Ns + "FinalAscentShockFrost");
            freezeHolds = Flag("FinalAscentShockFrost", "Holds");
            freezeClears = Flag("FinalAscentShockFrost", "Effective");
            freezeSolid = Flag("FinalAscentShockFrostIce", "Solid");
            freezeAt = Asks<Func<Vector3, bool>>("FinalAscentShockFrost", "HoldsAt", typeof(Vector3));
            FieldInfo cold = freeze != null ? AccessTools.Field(freeze, "ColdSources") : null;
            freezeCold = cold != null && cold.IsStatic ? cold.GetValue(null) as ICollection<Component> : null;

            if (finalAscent == null || finalAscentActive == null || placeCurrent == null || placeInRun == null || apocalypseActive == null || weatherApplied == null)
            {
                Plugin.Log.LogWarning("True Final Ascent was found, but not the parts Ultimate Ascent works with; TFA integration is off.");
                return false;
            }
            assembly = finalAscent.Assembly;
            Plugin.Log.LogInfo("True Final Ascent integration ready.");
            return true;
        }
        catch (Exception ex)
        {
            Plugin.Log.LogWarning("True Final Ascent integration is off: " + ex.Message);
            return false;
        }
    }

    /// <summary>One of TFA's own yes-or-no properties, by name; null if it has none like that.</summary>
    private static Func<bool> Flag(string type, string property)
    {
        Type of = OtherMods.Find(Ns + type);
        MethodInfo getter = of != null ? AccessTools.PropertyGetter(of, property) : null;
        return getter != null && getter.IsStatic && getter.ReturnType == typeof(bool) ? Delegate.CreateDelegate(typeof(Func<bool>), getter, false) as Func<bool> : null;
    }

    /// <summary>One of TFA's own static methods, by name; null if it has none like that.</summary>
    private static TDelegate Asks<TDelegate>(string type, string method, params Type[] takes) where TDelegate : Delegate
    {
        Type of = OtherMods.Find(Ns + type);
        MethodInfo found = of != null ? AccessTools.Method(of, method, takes) : null;
        return found != null && found.IsStatic ? Delegate.CreateDelegate(typeof(TDelegate), found, false) as TDelegate : null;
    }

    /// <summary>The optional parts of TFA that failed when asked: not asked again, while the rest goes on.</summary>
    private static readonly HashSet<string> failed = new HashSet<string>();

    private static T Optional<T>(string part, Func<T> call, T fallback)
    {
        if (broken || !Present || failed.Contains(part))
        {
            return fallback;
        }
        try
        {
            return call();
        }
        catch (Exception ex)
        {
            LeaveOut(part, ex);
            return fallback;
        }
    }

    private static void LeaveOut(string part, Exception why)
    {
        failed.Add(part);
        Plugin.Log.LogWarning($"True Final Ascent: its {part} could not be asked, so they are left out from now on: {why.GetBaseException().Message}");
    }

    private static T Guard<T>(Func<T> call, T fallback)
    {
        if (broken || !Present)
        {
            return fallback;
        }
        try
        {
            return call();
        }
        catch (Exception ex)
        {
            broken = true;
            Plugin.Log.LogWarning("True Final Ascent integration stopped after an error: " + ex.GetBaseException().Message);
            return fallback;
        }
    }

    private static int flagsFrame = -1;
    private static bool finalAscentCached;
    private static bool apocalypseCached;
    private static string weatherCached = "";
    private static string modWeatherCached = "";

    private static void RefreshFlags()
    {
        int frame = Time.frameCount;
        if (frame == flagsFrame)
        {
            return;
        }
        flagsFrame = frame;
        finalAscentCached = Rules.InRun && Guard(() => (bool)finalAscentActive.GetValue(null), false);
        apocalypseCached = Rules.InRun && Guard(() => (bool)apocalypseActive.GetValue(null) && (bool)placeInRun.Invoke(null, null), false);
        weatherCached = apocalypseCached ? Guard(() => weatherApplied.GetValue(null) as string ?? "", "") : "";
        modWeatherCached = Rules.InRun && modWeatherApplied != null ? Guard(() => modWeatherApplied.GetValue(null) as string ?? "", "") : "";
    }

    /// <summary>A FINAL ASCENT climb is loaded.</summary>
    internal static bool FinalAscentActive
    {
        get
        {
            if (!Present || broken)
            {
                return false;
            }
            RefreshFlags();
            return finalAscentCached;
        }
    }

    /// <summary>TFA's Apocalypse weather replaces the vanilla weather in this climb.</summary>
    internal static bool ApocalypseActive
    {
        get
        {
            if (!Present || broken)
            {
                return false;
            }
            RefreshFlags();
            return apocalypseCached;
        }
    }

    // ---- Apocalypse mode and other mods' weather: TFA's events are TFA's own ----

    /// <summary>
    /// The weather TFA is running right now ("" for none), e.g. "dark", "watch", "sleepfog", "sun": its Apocalypse
    /// weather, or one another mod started through TFA (TFA 3.0 on; in any climb, with or without Apocalypse).
    /// </summary>
    internal static string Weather
    {
        get
        {
            if (!Present || broken)
            {
                return "";
            }
            RefreshFlags();
            return weatherCached.Length > 0 ? weatherCached : modWeatherCached;
        }
    }

    /// <summary>A weather of TFA's is running (its Apocalypse's, or another mod's through TFA).</summary>
    internal static bool WeatherRunning => Weather.Length > 0;

    /// <summary>A weather another mod started through TFA is running (TFA 3.0 on).</summary>
    internal static bool ModWeatherRunning
    {
        get
        {
            if (!Present || broken)
            {
                return false;
            }
            RefreshFlags();
            return modWeatherCached.Length > 0;
        }
    }

    /// <summary>The weather TFA's Apocalypse is running is the extreme form of it (TFA 3.4 on); <see cref="Weather"/> has the same name for both.</summary>
    internal static bool WeatherExtreme => weatherExtreme != null && Weather.Length > 0 && Optional("extreme weathers", weatherExtreme, false);

    /// <summary>TFA's Blackout or Watch is driving the Scoutmaster, or its Crimson Hunt (the extreme Blood Moon), which sets him on the loudest.</summary>
    internal static bool ScoutmasterEvent
    {
        get
        {
            string weather = Weather;
            return weather == "dark" || weather == "watch" || (weather == "blood" && WeatherExtreme);
        }
    }

    /// <summary>
    /// One of TFA's weathers has taken the local scout's hands: buried by its avalanche, struck by its lightning, or turned
    /// into a zombie by its Spore Bloom. TFA lets go of the game's own keys then; this mod's are read apart from them.
    /// </summary>
    internal static bool HandsTied
    {
        get
        {
            // Whatever the weather now: it can end with a scout still buried.
            foreach (Func<bool> tied in handsTied)
            {
                if (Optional("held scouts", tied, false))
                {
                    return true;
                }
            }
            return false;
        }
    }

    // ---- Its Flash Freeze: everything turns to ice, and what this mod adds with it ----

    private const string Freeze = "Flash Freeze";

    /// <summary>
    /// TFA's Flash Freeze (TFA 3.1 on) has the world frozen: creatures and traps stand still, eruptions stop, hot things are
    /// cold. TFA holds what the game has; this mod's own creatures and rules ask here.
    /// </summary>
    internal static bool FreezeHolds => Present && freezeHolds != null && Optional(Freeze, freezeHolds, false);

    /// <summary>Lava and falling water are solid ice.</summary>
    internal static bool FreezeSolid => Present && freezeSolid != null && Optional(Freeze, freezeSolid, false);

    /// <summary>The Gloom's sleepy fog is gone for as long as the freeze holds.</summary>
    internal static bool FreezeClearsFog => Present && freezeClears != null && Optional(Freeze, freezeClears, false);

    /// <summary>This spot is frozen: the freeze holds, and no fire has thawed the ground here.</summary>
    internal static bool FrozenAt(Vector3 spot)
    {
        if (freezeAt == null || !FreezeHolds)
        {
            return false;
        }
        try
        {
            return freezeAt(spot);
        }
        catch (Exception ex)
        {
            LeaveOut(Freeze, ex);
            return false;
        }
    }

    /// <summary>Something hot (a magma rock, say) that the freeze has turned cold while it holds: its cold is TFA's. (Eruptions go out in it.)</summary>
    internal static bool TurnedCold(Component source) => freezeCold != null && FreezeHolds && source != null && freezeCold.Contains(source);

    /// <summary>
    /// TFA's own code is doing this right now, in Apocalypse mode or while another mod's weather runs through
    /// TFA: one of its methods is on the call stack. That covers what its events do to the local scout on this
    /// game, including the knock-downs, pushes and faints it sends (the game runs a scout's own messages at
    /// once). Only asked where a rule would change something, since it reads the stack.
    /// </summary>
    internal static bool Causing
    {
        get
        {
            if (assembly == null || !(ApocalypseActive || ModWeatherRunning))
            {
                return false;
            }
            StackFrame[] frames = new StackTrace(1, false).GetFrames();
            if (frames == null)
            {
                return false;
            }
            foreach (StackFrame frame in frames)
            {
                Type type = frame.GetMethod()?.DeclaringType;
                if (type != null && type.Assembly == assembly)
                {
                    return true;
                }
            }
            return false;
        }
    }

    private static ConditionalWeakTable<GameObject, StrongBox<bool>> spawned = new ConditionalWeakTable<GameObject, StrongBox<bool>>();

    /// <summary>
    /// Spawned by one of TFA's events, on every player's game: TFA tags what its events spawn over the
    /// network (<see cref="SpawnTags"/>), or builds it with components of its own (other than those it adds to the
    /// game's own objects, <see cref="OnGameObjects"/>). Looked up the object and its parents, never
    /// past a scout (TFA equips the scouts too); remembered per object.
    /// </summary>
    internal static bool Spawned(Component component)
    {
        if (assembly == null || broken || component == null)
        {
            return false;
        }
        GameObject self = component.gameObject;
        if (spawned.TryGetValue(self, out StrongBox<bool> known))
        {
            return known.Value;
        }
        bool result = false;
        for (Transform level = self.transform; level != null && !result; level = level.parent)
        {
            if (level.GetComponent<Character>() != null)
            {
                break;
            }
            foreach (MonoBehaviour behaviour in level.GetComponents<MonoBehaviour>())
            {
                if (behaviour == null)
                {
                    continue;
                }
                if (behaviour is PhotonView view && Tagged(view))
                {
                    result = true;
                    break;
                }
                if (behaviour.GetType().Assembly == assembly && !OnGameObjects.Contains(behaviour.GetType().FullName))
                {
                    result = true;
                    break;
                }
            }
        }
        spawned.Add(self, new StrongBox<bool>(result));
        return result;
    }

    /// <summary>
    /// Spawned over the network by one of TFA's events (tagged, <see cref="SpawnTags"/>), on every player's game. For
    /// what is a scout itself, such as the zombies of its Blood Moon, which <see cref="Spawned"/> does
    /// not look into.
    /// </summary>
    internal static bool Tagged(PhotonView view)
    {
        if (assembly == null || broken || view == null || !(view.InstantiationData is object[] data) || data.Length == 0 || !(data[0] is string tag))
        {
            return false;
        }
        foreach (string start in SpawnTags)
        {
            if (tag.StartsWith(start, StringComparison.Ordinal))
            {
                return true;
            }
        }
        return false;
    }

    /// <summary>
    /// The boarding pass leaves FINAL ASCENT: TFA switches the TerrainRandomiser mod back on if it switched
    /// it off for FINAL ASCENT (its own left arrow does this; the wrap-around to Tenderfoot is this mod's).
    /// </summary>
    internal static void LeaveFinalAscent()
    {
        if (terrainFailed || terrainComeBack == null || !Present)
        {
            return;
        }
        try
        {
            terrainComeBack.Invoke(null, null);
        }
        catch (Exception ex)
        {
            terrainFailed = true;
            Plugin.Log.LogWarning("Could not hand the TerrainRandomiser mod back to True Final Ascent: " + ex.GetBaseException().Message);
        }
    }

    /// <summary>
    /// TFA's Ice Fog is drawing its fog with the game's fog sphere: while it runs it takes the rising
    /// fog's sphere over, in its own colour and with its own cold.
    /// </summary>
    internal static bool IceFogDrawing => iceFogDrawing != null && Guard(() => (bool)iceFogDrawing.GetValue(null), false);

    // ---- FINAL ASCENT ----

    internal static bool TryGetFinalAscentPlace(out Place place)
    {
        place = Place.Unknown;
        if (!FinalAscentActive)
        {
            return false;
        }
        string name = Guard(() => placeCurrent.Invoke(null, null)?.ToString(), null);
        // TFA 3.0 named its places in English; before, the lower ones had German names.
        switch (name)
        {
            case "Shore":
            case "Kueste": place = Place.Shore; break;
            case "Tropics":
            case "Tropen": place = Place.Tropics; break;
            case "Roots":
            case "Wurzeln": place = Place.Roots; break;
            case "Alpine":
            case "Schnee": place = Place.Alpine; break;
            case "Mesa": place = Place.Mesa; break;
            case "Caldera": place = Place.Caldera; break;
            case "Kiln": place = Place.Kiln; break;
            case "Gloom": place = Place.Gloom; break;
            case "Citadel": place = Place.Citadel; break;
            case "Peak": place = Place.Peak; break;
            case "Nadir": place = Place.Nadir; break;
            default: return false;
        }
        return true;
    }

    /// <summary>
    /// How far the climb has come for the cold nights, counted the way the game's night cold counts it.
    /// FINAL ASCENT has ten progress points instead of five, so the game's "before point 3" would end
    /// the nights at its Alpine; TFA (2.9 on) counts there in segments instead, which ends them at its
    /// Mesa's campfire, where its Caldera begins.
    /// </summary>
    internal static int ColdNightReached(MountainProgressHandler progress)
    {
        int reached = progress.maxProgressPointReached;
        if (!FinalAscentActive || coldNightReached == null)
        {
            return reached;
        }
        // Where another mod's biome has mild nights, TFA's nights are not cold there: as if past them.
        if (mildNights != null && Guard(() => (bool)mildNights.GetValue(null), false))
        {
            return int.MaxValue;
        }
        return Guard(() => (int)coldNightReached.Invoke(null, new object[] { progress }), reached);
    }

    // ---- The Builder (TFA 3.0 on) ----

    /// <summary>
    /// A block of the Builder's climb (or a part of FINAL ASCENT, see <see cref="Parts"/>). The Builder packs its blocks into
    /// the game's five segments (the next one only when a block lies higher on the regular mountain), so the game's segment no
    /// longer tells the block; repeated biomes are copies.
    /// </summary>
    internal sealed class Stage
    {
        /// <summary>The block's kind ("Shore", "Tropics", "Roots", "Alpine", "Mesa", "Caldera", "Kiln", "Gloom", "Citadel", "Nadir").</summary>
        internal string Kind;
        internal GameObject Root;
        /// <summary>The block's ground, as a segment's on a regular map.</summary>
        internal GameObject Terrain;
        /// <summary>
        /// The campfire the scouts go on from (none for the last block): the one at its end, or where the next block has a
        /// camp of its own, that camp. The campfire at the end of its own ground (where TFA keeps its first one then). And
        /// the campfire the scouts come into it from (none for the first).
        /// </summary>
        internal GameObject Campfire;
        internal GameObject Exit;
        internal GameObject Before;
        internal bool First;
        /// <summary>
        /// How big the Builder built it, to its normal size (5 for 500%), and whether that made it higher (every block but
        /// the flat Shore, the Caldera and the Gloom, which only get longer).
        /// </summary>
        internal float Size = 1f;
        internal bool Higher;
        /// <summary>A biome of another mod stands in for the block's own (TFA keeps those at their normal size).</summary>
        internal bool OtherMods;
    }

    private static int builderFrame = -1;
    private static bool builderCached;

    /// <summary>The climb is a Builder climb (asked at most once a frame).</summary>
    internal static bool BuilderActive
    {
        get
        {
            if (chainBuild == null || !Present || broken)
            {
                return false;
            }
            if (builderFrame != Time.frameCount)
            {
                builderFrame = Time.frameCount;
                builderCached = Guard(() => (bool)chainBuild.GetValue(null), false);
            }
            return builderCached;
        }
    }

    private static int stagesFrame = -1;
    private static List<Stage> stagesCached = new List<Stage>();

    /// <summary>The Builder's blocks in the climb's order (none outside a Builder climb).</summary>
    internal static List<Stage> Stages() => BuilderActive ? Parts() : new List<Stage>();

    /// <summary>
    /// The parts of any climb of TFA's own in their order: the Builder's blocks, or the parts of FINAL ASCENT, which has two
    /// biomes in one of the game's segments. None in other climbs; read at most once a frame.
    /// </summary>
    internal static List<Stage> Parts()
    {
        if (chainBuild == null || !Present || broken)
        {
            return new List<Stage>();
        }
        if (stagesFrame == Time.frameCount)
        {
            return stagesCached;
        }
        stagesFrame = Time.frameCount;
        stagesCached = Guard(() =>
        {
            List<(int order, Stage stage)> read = new List<(int, Stage)>();
            if (!BuilderActive && !(bool)finalAscentActive.GetValue(null))
            {
                return new List<Stage>();
            }
            foreach (object raw in (IEnumerable)allStages.Invoke(null, null))
            {
                if (raw != null)
                {
                    read.Add(((int)stageOrdinal.GetValue(raw), Read(raw)));
                }
            }
            // (FINAL ASCENT's parts have no numbers: they stay in the order TFA lists them.)
            List<Stage> stages = read.OrderBy(r => r.order).Select(r => r.stage).ToList();
            for (int i = 0; i < stages.Count; i++)
            {
                stages[i].First = i == 0;
                stages[i].Before = i > 0 ? stages[i - 1].Campfire : null;
            }
            return stages;
        }, new List<Stage>());
        return stagesCached;
    }

    private static Stage Read(object raw)
    {
        Stage stage = new Stage
        {
            Kind = stageKind.GetValue(raw)?.ToString() ?? "",
            Root = stageRoot.GetValue(raw) as GameObject,
            Terrain = stageTerrain.GetValue(raw) as GameObject,
            Campfire = stageCampfire.GetValue(raw) as GameObject,
            Exit = stageExit.GetValue(raw) as GameObject,
            OtherMods = stageMod?.GetValue(raw) != null,
        };
        if (!stage.OtherMods && chainBlocks != null && blockPercent != null && blockGrow != null)
        {
            (stage.Size, stage.Higher) = Optional("blocks' sizes", () =>
            {
                // (A part of FINAL ASCENT itself has no number, and its normal size.)
                int place = (int)stageOrdinal.GetValue(raw);
                object built = place >= 0 && chainBlocks.GetValue(null) is IList blocks && place < blocks.Count ? blocks[place] : null;
                return built != null ? ((int)blockPercent.GetValue(built) / 100f, ((Vector3)blockGrow.GetValue(built)).y > 0f) : (1f, false);
            }, (1f, false));
        }
        return stage;
    }

    private static GameObject hereTerrain;
    private static Stage here;
    private static float hereUntil;

    /// <summary>The Builder block the scouts are in (null outside a Builder climb); read whole once a second, as rules ask every frame.</summary>
    internal static Stage CurrentStage
    {
        get
        {
            if (!BuilderActive)
            {
                return null;
            }
            object raw = Guard(() => currentStage.GetValue(null), null);
            GameObject terrain = raw != null ? Guard(() => stageTerrain.GetValue(raw) as GameObject, null) : null;
            if (terrain == null)
            {
                return null;
            }
            if (here == null || hereTerrain != terrain || Time.unscaledTime >= hereUntil)
            {
                hereTerrain = terrain;
                hereUntil = Time.unscaledTime + 1f;
                here = Stages().FirstOrDefault(s => s.Terrain == terrain);
            }
            return here;
        }
    }

    /// <summary>The peak of a Builder climb, which TFA puts after the chain's last block (null outside a Builder climb).</summary>
    internal static Transform BuilderSummit
    {
        get
        {
            if (summitKeeper == null || !BuilderActive)
            {
                return null;
            }
            Component peak = Guard(() => summitKeeper.GetValue(null) as Component, null);
            return peak != null ? peak.transform : null;
        }
    }

    /// <summary>The ground of every part of these kinds in a climb of TFA's own (none in other climbs).</summary>
    internal static List<GameObject> Grounds(params string[] kinds) =>
        Parts().Where(part => kinds.Contains(part.Kind) && part.Terrain != null).Select(part => part.Terrain).Distinct().ToList();

    /// <summary>The part of a climb of TFA's own this belongs to (its ground, or something on it); null in other climbs.</summary>
    internal static Stage StageOf(Transform part)
    {
        if (part == null)
        {
            return null;
        }
        List<Stage> stages = Parts();
        return stages.FirstOrDefault(s => s.Terrain != null && part.IsChildOf(s.Terrain.transform))
            ?? stages.FirstOrDefault(s => s.Root != null && part.IsChildOf(s.Root.transform));
    }

    /// <summary>How big the Builder built the block this belongs to, to its normal size (5 for 500%); 1 in other climbs.</summary>
    internal static float BlockSize(Transform part) => StageOf(part)?.Size ?? 1f;

    /// <summary>The Builder made the block this belongs to higher than normal (its foot stays as it is).</summary>
    internal static bool MadeHigher(Transform part) => StageOf(part)?.Higher ?? false;

    /// <summary>
    /// The weather holds still: most of the players rest at one of the Builder's rest stops, or (in TFA's Apocalypse, from
    /// TFA 3.4 on, on any map) they have lit a campfire and most are still by it.
    /// </summary>
    internal static bool RestPaused => (restPaused != null && FinalAscentActive && Guard(() => (bool)restPaused.GetValue(null), false))
        || (campfirePaused != null && ApocalypseActive && Optional("campfire breaks", campfirePaused, false));

    /// <summary>The run is on TFA's daily map and counts for its board, which goes by the time it took and watches the game's speed.</summary>
    internal static bool RankedDaily => rankedDaily != null && Optional("daily runs", rankedDaily, false);

    /// <summary>The Builder's rest stops spare this scout from the weather and the sun right now (all rest, or they are at one).</summary>
    internal static bool RestSpares(Character character) => restSpares != null && character != null && FinalAscentActive
        && Guard(() => (bool)restSpares.Invoke(null, new object[] { character }), false);

    /// <summary>In TFA's water at this spot: its lagoon's, or its flood's (a weather, on any map).</summary>
    internal static bool UnderWater(Vector3 at)
    {
        if (waterCovers == null || broken || failed.Contains("waters"))
        {
            return false;
        }
        try
        {
            return waterCovers(at);
        }
        catch (Exception ex)
        {
            LeaveOut("waters", ex);
            return false;
        }
    }

    /// <summary>The lagoon's water stands this high over its floor at high tide (at low tide 6.25 m), and its floor goes on this far past its open water to the sides.</summary>
    private const float HighTide = 12.5f;
    private const float LagoonSides = 45f;

    /// <summary>
    /// In the Builder's lagoon (its flat Shore, TFA 3.3 on): lower than its high tide, whatever the tide now. For what is
    /// placed on the map or stays on dry land: the water comes only a few seconds into the climb, after the creatures.
    /// </summary>
    internal static bool InLagoon(Vector3 at)
    {
        if (lagoonFloor == null || lagoons == null || !BuilderActive || failed.Contains("lagoon"))
        {
            return false;
        }
        try
        {
            IReadOnlyList<int> places = lagoons();
            for (int i = 0; i < places.Count; i++)
            {
                if (lagoonFloor(places[i], out float floor, out Vector2 x, out Vector2 z) && at.y < floor + HighTide
                    && at.x > Mathf.Min(x.x, x.y) - LagoonSides && at.x < Mathf.Max(x.x, x.y) + LagoonSides && at.z > Mathf.Min(z.x, z.y) && at.z < Mathf.Max(z.x, z.y))
                {
                    return true;
                }
            }
        }
        catch (Exception ex)
        {
            LeaveOut("lagoon", ex);
        }
        return false;
    }

    /// <summary>The storms and the sun leave this scout alone right now: resting (<see cref="RestSpares"/>), or in TFA's water, where TFA's own weathers do not reach a scout either.</summary>
    internal static bool Spares(Character character) => RestSpares(character) || (character != null && UnderWater(character.Center));

    /// <summary>The Builder's block the scouts are in goes down the mountain (TFA 3.2 on): uphill, along z, is the other way there.</summary>
    internal static bool Descending => stageDescends != null && FinalAscentActive && Optional("descents", stageDescends, false);

    /// <summary>How many times as far ahead as usual a scout must be before TFA's Scoutmaster comes: in a block the Builder made higher, as much as it is higher (1 elsewhere).</summary>
    internal static float ScoutmasterLead => scoutmasterShare != null && BuilderActive
        ? Mathf.Max(1f, Optional("bigger blocks", () => (float)scoutmasterShare.Invoke(null, new object[] { null }), 1f))
        : 1f;

    /// <summary>TFA keeps the Scoutmaster off this scout: at a rest stop, or in the lagoon.</summary>
    internal static bool ScoutmasterSafe(Character character) => scoutmasterSafe != null && character != null && BuilderActive
        && Optional("safe places", () => scoutmasterSafe(character), null) != null;

    /// <summary>
    /// What a ray towards the sun meets first. The Builder walls its blocks off with invisible walls that would shade the
    /// sun; TFA's look at the sun passes through them.
    /// </summary>
    internal static RaycastHit SunLineCheck(Vector3 from, Vector3 to, HelperFunctions.LayerType layer)
    {
        if (sunLineCheck != null && FinalAscentActive)
        {
            object hit = Guard(() => sunLineCheck.Invoke(null, new object[] { from, to, layer, 0f, QueryTriggerInteraction.Ignore }), null);
            if (hit is RaycastHit found)
            {
                return found;
            }
        }
        return HelperFunctions.LineCheck(from, to, layer);
    }

    /// <summary>Whether a collider is one of the Builder's invisible walls between its blocks: nothing there to see, so what flies passes it.</summary>
    internal static bool BuilderWall(Collider collider) => builderWall != null && collider != null && BuilderActive && AskWall(collider);

    /// <summary>(By themselves: what is asked about has to be wrapped up for it, which happens as the asking begins, whether it comes to that or not.)</summary>
    private static bool AskWall(Collider collider) => Guard(() => builderWall(collider.transform), false);

    /// <summary>How big TFA has made a scout, to the game's size (its Mini and Mega sizes, in its Apocalypse or a run of a mod's weather); 1 without TFA.</summary>
    internal static float SizeOf(Character character) => sizeOf != null && character != null && Present ? AskSize(character) : 1f;

    private static float AskSize(Character character) => Mathf.Clamp(Guard(() => sizeOf(character), 1f), 0.1f, 10f);

    internal static void Reset()
    {
        spawned = new ConditionalWeakTable<GameObject, StrongBox<bool>>();
    }
}
