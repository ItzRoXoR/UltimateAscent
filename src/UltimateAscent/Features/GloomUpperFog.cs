using System;
using System.Collections.Generic;
using HarmonyLib;
using Peak.Afflictions;
using UltimateAscent.Core;
using UnityEngine;
using Zorro.Core;
using StatusFieldBounds = global::Peak.StatusFieldBounds;
using StatusFieldGloom = global::Peak.StatusFieldGloom;

namespace UltimateAscent.Features;

/// <summary>
/// Ascent 18: the Gloom's upper fog. Once a minute, for 25 s, a dense light-blue fog fills the whole Gloom above its
/// sleepy fog, as high as the mountain goes. It starts right at the sleepy fog's surface and never reaches below it: in the
/// sleepy fog all stays as it was, with the upper fog closing it off from above. It does nothing to a scout but hide the
/// world: one sees 4 m around oneself, and 9 m with a lit lamp (Lantern, Faerie Lantern, Torch, Candle; in the hand, in a
/// backpack or lying there), a burning Portable Stove (or campfire) or a scout glowing after a Weird Shroom (the user,
/// 2026-12-28) close by, which clear it as far as the game's lanterns clear the rising fog: in full within 7.5 m of them,
/// less and less up to 12.5 m.
/// Every player gets it at the same moment (the room's clock), and one who watches another scout sees as far as that one does. It comes with the
/// sound the game's own fog clears with ahead of the next location, once a campfire is lit (the user, 2026-12-25). For a scout who
/// has reached the stairs up to the Citadel it is gone until they come into the sleepy fog again (<see cref="GloomStairs"/>).
/// While True Final Ascent's Flash Freeze keeps the sleepy fog away, there is none either.
/// <para>Ascent 25: the same fog everywhere (the user's, 2026-12-26), and no longer once a minute: it takes turns with the storms (2026-12-29, see
/// <see cref="Weather.WeatherRotation"/>). In the Gloom it lasts its 25 s, elsewhere (2026-12-28) 15 s, and so it does from the stairs to the
/// Citadel on. With no sleepy fog there it covers all, from the ground up; in the Citadel, whose rising gloom is the Gloom's fog, it starts above
/// that. It waits for the first 25 s of a climb to pass, stays out of the Nadir, and leaves True Final Ascent's weathers alone.</para>
/// <para>How it is drawn: <see cref="DenseFog"/>. The sleepy fog covers its underside as it covers everything seen through it.</para>
/// </summary>
internal static class GloomUpperFog
{
    internal const float Period = 60f;
    internal const float Seconds = 25f;

    /// <summary>Ascent 25's lasts so long outside the Gloom.</summary>
    internal const float SecondsElsewhere = 15f;

    /// <summary>It closes in, and clears again, within this long.</summary>
    internal const float FadeSeconds = 2.5f;

    /// <summary>How far one sees in it, and with a lit lamp or a burning stove.</summary>
    internal const float Sight = 4f;
    internal const float LampSight = 9f;

    /// <summary>A lamp's clearing, as the game's lanterns clear the rising fog: in full this close to it, none from the second distance on.</summary>
    internal const float LampFull = 7.5f;
    internal const float LampReach = 12.5f;

    /// <summary>How quickly the sight widens and narrows with a lamp (metres a second).</summary>
    private const float LampPace = 6f;

    /// <summary>It closes in from this far away.</summary>
    private const float ComesFrom = 45f;

    /// <summary>The sound it comes with lasts this long (seconds), and never starts anew before.</summary>
    private const float SoundSeconds = 4.5f;

    /// <summary>Seen from the sleepy fog, the layers lie on its surface one above the other, the wall this high.</summary>
    private const float Underside = 1f;

    private static readonly int FogHeight = Shader.PropertyToID("HeightFogHeight");
    private static readonly int FogAmount = Shader.PropertyToID("HeightFogAmount");
    private static readonly int FogOpening = Shader.PropertyToID("GloomVisibiltyOffset");

    /// <summary>The lamps seen since this fog, or a small spirit's white one, came; candles that are out too.</summary>
    private static readonly List<Behaviour> lamps = new List<Behaviour>();

    private static float sight = Sight;

    /// <summary>The one that is up starts above another fog (see <see cref="AboveAnother"/>); where that changes, it clears first.</summary>
    private static bool above;

    /// <summary>The sound it comes with (null: not looked for yet), and when it was last heard.</summary>
    private static SFX_Instance[] sounds;
    private static float heard = float.NegativeInfinity;

    /// <summary>Its light blue, as the materials take it (linear light, before the game's grading).</summary>
    private static readonly DenseFog fog = new DenseFog("Upper Fog", new Vector4(0.26f, 0.60f, 1.08f, 1f), Draw);

    /// <summary>For the tests: its colour, whether its parts are to be seen, and its lowest point as drawn.</summary>
    internal static Vector4 Tint { get => fog.Tint; set => fog.Tint = value; }
    internal static bool WallShown => fog.WallShown;
    internal static bool LayersShown => fog.LayersShown;
    internal static float Lowest => fog.Lowest;

    /// <summary>For the tests: the Gloom's fog up or gone whatever the time and the ascent, and ascent 25's whatever the weather and the place.</summary>
    internal static bool? ForTests;
    internal static bool? ElsewhereForTests;

    /// <summary>For the tests: around the scout one watches, as until 1.7.4.</summary>
    internal static bool RoundTheWatched;

    /// <summary>How much of it there is right now, 0 to 1.</summary>
    internal static float Drawn { get; private set; }

    /// <summary>For the tests: how far one sees in it right now, the middle of the clear air, the height it starts at, and what drawing it took on the processor in the last frame.</summary>
    internal static float Radius { get; private set; }
    internal static Vector3 Centre { get; private set; }
    internal static float Floor { get; private set; }
    internal static double DrawMilliseconds { get; private set; }

    private static bool On => Rules.Enabled(Lvl.ExtremeWeather) && Map.InGloom;

    /// <summary>How high the sleepy fog reaches, as the game draws it (in the Gloom; its drowsiness ends there too).</summary>
    internal static float SleepyFogTop => Compat.Tfa.FreezeClearsFog ? float.NegativeInfinity : SleepyFogSurface;

    /// <summary>The height of its surface, also while there is no fog (True Final Ascent's Flash Freeze clears it for a while).</summary>
    internal static float SleepyFogSurface => Shader.GetGlobalFloat(FogHeight);

    /// <summary>The game's own fields of it, known as they wake with their Gloom (looking through the whole map for them takes 15-30 ms).</summary>
    private static readonly List<StatusFieldGloom> fields = new List<StatusFieldGloom>();

    /// <summary>
    /// Whether a place is in the sleepy fog: under its surface, and where the game has it. The beach and most of the mountain
    /// lie lower than its surface as well, and in a Mini Run from the Gloom on the host is still on the beach for a moment
    /// when the map is there already (the user, 2026-12-28: a spirit came right after spawning).
    /// </summary>
    internal static bool InSleepyFog(Vector3 at)
    {
        if (at.y >= SleepyFogTop)
        {
            return false;
        }
        foreach (StatusFieldGloom field in fields)
        {
            if (field == null || !field.isActiveAndEnabled)
            {
                continue;
            }
            Vector3 off = at - field.transform.position;
            if (Mathf.Abs(off.x) <= field.size.x / 2f && Mathf.Abs(off.z) <= field.size.z / 2f)
            {
                return true;
            }
        }
        return false;
    }

    [HarmonyPatch(typeof(StatusFieldBounds), nameof(StatusFieldBounds.Awake))]
    private static class FieldWakes
    {
        private static void Postfix(StatusFieldBounds __instance)
        {
            if (__instance is StatusFieldGloom field)
            {
                fields.RemoveAll(one => one == null);
                fields.Add(field);
            }
        }
    }

    /// <summary>The fog is up: the first 25 s of every minute of the clock the room shares, below ascent 25.</summary>
    internal static bool Up => ForTests ?? (On && !Rules.Enabled(Lvl.AllWeather) && Net.Clock % Period < Seconds && !Compat.Tfa.FreezeClearsFog);

    /// <summary>Ascent 25's is up for this scout: its turn has come, for the Gloom's 25 s before the stairs there, for 15 s elsewhere.</summary>
    internal static bool UpElsewhere(Character scout) => ElsewhereForTests ?? (Rules.Enabled(Lvl.AllWeather)
        && Weather.WeatherRotation.Last(Weather.WeatherKind.Fog, out float into, out float lasts, out _)
        && into < (Map.InGloom && !GloomStairs.Reached(scout) ? lasts : Mathf.Min(lasts, SecondsElsewhere)) && ReachesNow);

    private static bool ReachesNow => Map.Ready && !A25_AllWeather.Excluded && Map.CurrentPlace != Place.Unknown
        && !Weather.WeatherGrace.Blocking && !Compat.Tfa.WeatherRunning && !Compat.Tfa.RestPaused && !Compat.Tfa.FreezeHolds;

    /// <summary>There is another fog here that it starts above: the Gloom's sleepy fog, which rises through the Citadel (and may stand below the Peak).</summary>
    internal static bool AboveAnother
    {
        get
        {
            Place place = Map.CurrentPlace;
            return place == Place.Gloom || place == Place.Citadel || place == Place.Peak && Shader.GetGlobalFloat(FogAmount) > 0f;
        }
    }

    internal static void Reset()
    {
        fog.Reset();
        lamps.Clear();
        Drawn = 0f;
        above = false;
        sight = Sight;
        sounds = null;
        heard = float.NegativeInfinity;
    }

    internal static void Tick()
    {
        if (Drawn > 0f || On || Rules.Enabled(Lvl.AllWeather))
        {
            DenseFog.Weave();
        }
        Character watched = Character.observedCharacter;
        bool gone = Drawn <= 0f, other = AboveAnother;
        above = gone ? other : above;
        bool comes = Up && !GloomStairs.Reached(watched) || UpElsewhere(watched);
        Drawn = Map.Ending ? 0f : Mathf.MoveTowards(Drawn, comes && above == other ? 1f : 0f, Time.deltaTime / FadeSeconds);
        if (Drawn <= 0f)
        {
            sight = Sight;
            return;
        }
        if (gone)
        {
            Sound();
        }
        fog.Run();
        sight = Mathf.MoveTowards(sight, Mathf.Lerp(Sight, LampSight, watched != null ? Light(watched.Center) : 0f), LampPace * Time.deltaTime);
    }

    /// <summary>
    /// As it comes it is heard: what the game plays as its fog clears after a campfire ("SFXI Fog 2"), as loud as there and from
    /// nowhere in particular, for each player whose view it closes in on.
    /// </summary>
    private static void Sound()
    {
        if (SFX_Player.instance == null || Time.time - heard < SoundSeconds)
        {
            return;
        }
        if (sounds == null || Array.Exists(sounds, sound => sound == null))
        {
            sounds = Clearing();
        }
        foreach (SFX_Instance sound in sounds)
        {
            sound.Play();
            heard = Time.time;
        }
    }

    /// <summary>What the game's fog clears with. (Each map has a second fog sphere, which has no sounds.)</summary>
    private static SFX_Instance[] Clearing()
    {
        OrbFogHandler rising = Singleton<OrbFogHandler>.Instance;
        FogSphere sphere = rising != null && HasSound(rising.sphere) ? rising.sphere : Array.Find(WholeMap.All<FogSphere>(), HasSound);
        return sphere != null ? Array.FindAll(sphere.fogReveal, sound => sound != null) : Array.Empty<SFX_Instance>();
    }

    private static bool HasSound(FogSphere sphere) => sphere != null && sphere.fogReveal != null && Array.Exists(sphere.fogReveal, sound => sound != null);

    /// <summary>How much a lit lamp, a burning fire or a glowing scout near a point clears the fog there, 0 to 1.</summary>
    internal static float Light(Vector3 point)
    {
        float most = 0f;
        for (int i = lamps.Count - 1; i >= 0; i--)
        {
            Behaviour lamp = lamps[i];
            if (lamp == null || !lamp.isActiveAndEnabled)
            {
                lamps.RemoveAt(i);
            }
            else if (!(lamp is Candle candle) || candle.lit)
            {
                most = Mathf.Max(most, Light(lamp.transform.position, point));
            }
        }
        foreach (Campfire fire in Campfire.ALL_CAMPFIRES)
        {
            if (fire != null && fire.Lit)
            {
                most = Mathf.Max(most, Light(fire.transform.position, point));
            }
        }
        // The Weird Shroom's glow lasts 60 s from eating it, and the game tells every player of it. (One nobody has eaten gives no light.)
        foreach (Character scout in Character.AllCharacters)
        {
            if (scout != null && scout.refs.afflictions != null && scout.refs.afflictions.HasAfflictionType(Affliction.AfflictionType.Glowing, out _))
            {
                most = Mathf.Max(most, Light(scout.Center, point));
            }
        }
        return most;
    }

    private static float Light(Vector3 lamp, Vector3 point) => Mathf.InverseLerp(LampReach, LampFull, Vector3.Distance(lamp, point));

    private static void Know(Behaviour lamp)
    {
        if ((Drawn > 0f || GloomSpirits.Blind > 0f) && !lamps.Contains(lamp))
        {
            lamps.Add(lamp);
        }
    }

    /// <summary>The game's fog-clearing field of a Lantern, a Faerie Lantern or a Torch is only there while it burns, in backpacks too.</summary>
    [HarmonyPatch(typeof(DispelFogField), nameof(DispelFogField.Update))]
    private static class Lanterns
    {
        private static void Prefix(DispelFogField __instance) => Know(__instance);
    }

    /// <summary>The Candle has no such field.</summary>
    [HarmonyPatch(typeof(Candle), nameof(Candle.Update))]
    private static class Candles
    {
        private static void Prefix(Candle __instance) => Know(__instance);
    }

    private static void Draw()
    {
        if (Drawn <= 0f || MainCamera.instance == null || !fog.Ready())
        {
            fog.Hide();
            return;
        }
        long started = System.Diagnostics.Stopwatch.GetTimestamp();
        Vector3 eye = MainCamera.instance.transform.position, ahead = MainCamera.instance.transform.forward;
        // Around the eyes, also of a player who watches a scout from outside (the camera circles them at up to 8 m): the clear air
        // is that much wider then, and they see as far beyond that scout as the scout does. Around the scout, as it was until
        // 1.7.4, it had a shape from there: a blue ball over them, where the sleepy fog's surface cuts it off.
        Character watched = MainCameraMovement.specCharacter;
        Vector3 scout = watched != null ? watched.GetSpectatePosition() : eye;
        Centre = RoundTheWatched ? scout : eye;
        float off = Vector3.Distance(Centre, scout);
        Floor = above ? SleepyFogSurface : float.NegativeInfinity;
        float close = 1f - (1f - Drawn) * (1f - Drawn);
        float far = Mathf.Lerp(ComesFrom, sight, close);
        Radius = off + far;
        float open = Mathf.Clamp01(Drawn * 2.5f);
        bool under = eye.y < Floor;
        float rise = under ? Mathf.Min(Underside, Floor - eye.y) : 0f;
        // The game's sleepy fog closes round the eye from half a metre above its surface to half a metre below it.
        float clear = Mathf.Clamp01(eye.y - Floor + 0.5f);
        float sunk = (1f - clear * clear * (3f - 2f * clear)) * Mathf.Clamp01(Shader.GetGlobalFloat(FogAmount));
        float opening = sunk > 0f ? Shader.GetGlobalFloat(FogOpening) : 0f;
        fog.Show(eye, ahead, Centre, far, open, Floor, rise, under, sunk, opening, off);
        DrawMilliseconds = (System.Diagnostics.Stopwatch.GetTimestamp() - started) * 1000.0 / System.Diagnostics.Stopwatch.Frequency;
    }
}
