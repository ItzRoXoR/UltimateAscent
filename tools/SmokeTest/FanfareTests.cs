using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UltimateAscent.Core;
using UltimateAscent.Features;
using UnityEngine;

namespace UltimateAscent.SmokeTest;

/// <summary>
/// How loud a recording is: to the ear (dBA), and as broadcasters measure it (LUFS, ITU-R BS.1770-4), who take low sounds nearly in
/// full. For the game's announcements, a rumble, the two are far apart; a model of the ear (Zwicker's, on these recordings) agrees
/// with the first within a decibel.
/// </summary>
internal sealed class Heard
{
    /// <summary>Its loudest 0.4 s, and all of it but its quiet parts, to the ear (dBA) and as broadcast (LUFS); its highest sample (dB under full scale); from its first to its last sample that can be heard (s).</summary>
    internal float Loudest = -120f, Whole = -120f, LoudestLufs = -120f, WholeLufs = -120f, Highest = -120f, Lasts;

    /// <summary>What of it lies between 180 and 560 Hz, where bees hum (dB).</summary>
    internal float Hum = -120f;

    public override string ToString() => $"{Loudest:0.0} dBA at its loudest ({Whole:0.0} on average; {LoudestLufs:0.0} and {WholeLufs:0.0} LUFS), highest {Highest:0.0} dB, {Lasts:0.0} s long";

    /// <summary>Of a 16-bit WAV as <see cref="ListenerRecorder"/> writes it.</summary>
    internal static Heard Of(string path)
    {
        byte[] wav = File.ReadAllBytes(path);
        int channels = BitConverter.ToInt16(wav, 22), rate = BitConverter.ToInt32(wav, 24);
        float[] samples = new float[(wav.Length - 44) / 2];
        for (int i = 0; i < samples.Length; i++)
        {
            samples[i] = BitConverter.ToInt16(wav, 44 + 2 * i) / 32768f;
        }
        return Of(samples, channels, rate);
    }

    internal static Heard Of(float[] samples, int channels, int rate)
    {
        Heard heard = new Heard();
        // (A tone of 1000 Hz comes through the ear's filters as it is.)
        double through = 0.0;
        Biquad[] ear = Ear(rate);
        for (int i = 0; i < rate; i++)
        {
            double v = Next(ear, Math.Sin(2.0 * Math.PI * 1000.0 * i / rate));
            through += i < rate / 2 ? 0.0 : v * v * 4.0 / rate;
        }
        (heard.Whole, heard.Loudest) = Levels(samples, channels, rate, Ear, -10.0 * Math.Log10(through));
        (heard.WholeLufs, heard.LoudestLufs) = Levels(samples, channels, rate, Broadcast, -0.691);
        float highest = samples.Length > 0 ? samples.Max(s => Mathf.Abs(s)) : 0f;
        heard.Highest = highest > 0f ? 20f * Mathf.Log10(highest) : -120f;
        heard.Hum = Levels(samples, channels, rate, Humming, 0.0).whole;
        int first = Array.FindIndex(samples, s => Mathf.Abs(s) > highest * 0.01f), last = Array.FindLastIndex(samples, s => Mathf.Abs(s) > highest * 0.01f);
        heard.Lasts = first >= 0 ? (last - first) / (float)(channels * rate) : 0f;
        return heard;
    }

    /// <summary>The A-weighting: from about 1 to 6 kHz a sound counts in full, at 100 Hz 19 dB less.</summary>
    private static Biquad[] Ear(int rate)
    {
        Biquad Of(double low, double high, bool lets)
        {
            double c = 2.0 * rate, a = 2.0 * Math.PI * low, b = 2.0 * Math.PI * high, all = (c + a) * (c + b);
            double top = lets ? c * c / all : a * b / all;
            return new Biquad(top, lets ? -2.0 * top : 2.0 * top, top, ((c + a) * (b - c) + (a - c) * (c + b)) / all, (a - c) * (b - c) / all);
        }
        return new[] { Of(20.598997, 20.598997, true), Of(107.65265, 737.86223, true), Of(12194.217, 12194.217, false) };
    }

    private static Biquad[] Broadcast(int rate)
    {
        double k = Math.Tan(Math.PI * 1681.974450955533 / rate), q = 0.7071752369554196, high = Math.Pow(10.0, 3.999843853973347 / 20.0), band = Math.Pow(high, 0.4996667741545416), a0 = 1.0 + k / q + k * k;
        Biquad shelf = new Biquad((high + band * k / q + k * k) / a0, 2.0 * (k * k - high) / a0, (high - band * k / q + k * k) / a0, 2.0 * (k * k - 1.0) / a0, (1.0 - k / q + k * k) / a0);
        k = Math.Tan(Math.PI * 38.13547087602444 / rate);
        q = 0.5003270373238773;
        a0 = 1.0 + k / q + k * k;
        return new[] { shelf, new Biquad(1.0, -2.0, 1.0, 2.0 * (k * k - 1.0) / a0, (1.0 - k / q + k * k) / a0) };
    }

    private static Biquad[] Humming(int rate)
    {
        Biquad Of(double at, bool over)
        {
            double w = 2.0 * Math.PI * at / rate, cos = Math.Cos(w), alpha = Math.Sin(w) / Math.Sqrt(2.0), a0 = 1.0 + alpha, top = (over ? 1.0 + cos : 1.0 - cos) / 2.0 / a0;
            return new Biquad(top, over ? -2.0 * top : 2.0 * top, top, -2.0 * cos / a0, (1.0 - alpha) / a0);
        }
        return new[] { Of(180.0, true), Of(180.0, true), Of(560.0, false), Of(560.0, false) };
    }

    private static double Next(Biquad[] through, double v)
    {
        foreach (Biquad one in through)
        {
            v = one.Next(v);
        }
        return v;
    }

    private static (float whole, float loudest) Levels(float[] samples, int channels, int rate, Func<int, Biquad[]> filters, double plus)
    {
        float Level(double p) => p > 1e-12 ? (float)(plus + 10.0 * Math.Log10(p)) : -120f;
        int step = rate / 10, steps = samples.Length / channels / step;
        double[] power = new double[steps];
        for (int c = 0; c < channels; c++)
        {
            Biquad[] through = filters(rate);
            for (int i = 0; i < steps * step; i++)
            {
                double v = Next(through, samples[i * channels + c]);
                power[i / step] += v * v / step;
            }
        }
        List<double> blocks = new List<double>();
        for (int i = 0; i + 4 <= steps; i++)
        {
            blocks.Add((power[i] + power[i + 1] + power[i + 2] + power[i + 3]) / 4.0);
        }
        double[] loud = blocks.Where(b => Level(b) > -70f).ToArray();
        if (loud.Length == 0)
        {
            return (-120f, -120f);
        }
        float gate = Level(loud.Average()) - 10f;
        return (Level(loud.Where(b => Level(b) > gate).Average()), Level(loud.Max()));
    }

    private sealed class Biquad
    {
        private readonly double b0, b1, b2, a1, a2;
        private double z1, z2;

        internal Biquad(double b0, double b1, double b2, double a1, double a2)
        {
            this.b0 = b0;
            this.b1 = b1;
            this.b2 = b2;
            this.a1 = a1;
            this.a2 = a2;
        }

        internal double Next(double x)
        {
            double y = b0 * x + z1;
            z1 = b1 * x - a1 * y + z2;
            z2 = b2 * x - a2 * y;
            return y;
        }
    }
}

/// <summary>
/// "-Only fanfare" (18): the rain of arrows is announced with the user's trumpets, 1.5 times as loud as the game's own announcements
/// are (the user, 2026-12-26 and 2026-12-28). Both are recorded as they come out of the game, with everything else quiet. In play, in the Citadel,
/// with "fanfare,arrowrain" (that check then ends with the announcement).
/// </summary>
internal sealed partial class Runner
{
    /// <summary>As loud to the ear, but for so much (dBA).</summary>
    private const float AsLoud = 2f;

    /// <summary>1.5 times as loud (dB).</summary>
    private static readonly float Louder = 20f * Mathf.Log10(1.5f);

    private bool hush;

    /// <summary>The game's announcement of the gloom as it was heard (only once in a climb: its sound leaves its words then).</summary>
    private Heard gloomHeard;

    private static bool Announces(AudioSource sound) => sound == Announcement.LastSound || sound.clip != null && sound.clip.name.StartsWith("Music Stinger", StringComparison.Ordinal);

    /// <summary>All but the announcements (or what else is to be heard) is quiet, until <see cref="hush"/> is taken back.</summary>
    private IEnumerator Hush(Func<AudioSource, bool> but = null)
    {
        but = but ?? Announces;
        HashSet<AudioSource> quiet = new HashSet<AudioSource>();
        hush = true;
        while (hush)
        {
            foreach (AudioSource sound in FindObjectsByType<AudioSource>(FindObjectsSortMode.None))
            {
                if (!sound.mute && !but(sound))
                {
                    sound.mute = true;
                    quiet.Add(sound);
                }
            }
            yield return null;
        }
        foreach (AudioSource sound in quiet.Where(s => s != null))
        {
            sound.mute = false;
        }
    }

    private static string LoudnessFile(string name) => System.IO.Path.Combine(BepInEx.Paths.BepInExRootPath, $"UltimateAscent.SmokeTest.loudness-{name}.wav");

    /// <summary>What an announcement's sound is played with.</summary>
    private static string PlayedWith(AudioSource sound)
    {
        if (sound == null)
        {
            return "no sound";
        }
        AudioClip clip = sound.clip;
        return $"'{(clip != null ? clip.name : "-")}' {(clip != null ? $"{clip.length:0.00} s, {clip.channels} channel(s), {clip.frequency} Hz, {clip.loadType}" : "")}; volume {sound.volume:0.###}, pitch {sound.pitch:0.##}, {sound.spatialBlend:0.#} in space, through '{(sound.outputAudioMixerGroup != null ? $"{sound.outputAudioMixerGroup.audioMixer.name}/{sound.outputAudioMixerGroup.name}" : "none")}'"
            + $"{(sound.playOnAwake ? "" : ", not by itself")}{(sound.loop ? ", over and over" : "")}{(sound.bypassListenerEffects ? ", past the listener's effects" : "")}{(sound.ignoreListenerVolume ? ", past the listener's volume" : "")}; on '{sound.name}': {string.Join(", ", sound.GetComponents<Component>().Select(c => c.GetType().Name))}";
    }

    private IEnumerator Recorded(string name, Action show, Func<AudioSource> sound, Action<Heard> done)
    {
        ListenerRecorder recorder = ListenerRecorder.Attach();
        recorder.Begin();
        yield return new WaitForSeconds(0.3f);
        show();
        yield return null;
        AudioSource playing = sound();
        string with = PlayedWith(playing);
        yield return new WaitForSeconds((playing != null && playing.clip != null ? playing.clip.length : 1f) + 0.5f);
        recorder.End(LoudnessFile(name));
        Heard heard = Heard.Of(LoudnessFile(name));
        Info($"heard: {name}", $"{heard}; {with}");
        done(heard);
    }

    private IEnumerator FanfareCheck()
    {
        GUIManager screen = GUIManager.instance;
        if (!Rules.Enabled(Lvl.ExtremeWeather) || screen == null)
        {
            Info("the fanfare is skipped", $"testing ascent {target}");
            yield break;
        }
        foreach ((string name, GameObject of) in new[] { ("fog", screen.fogRises), ("lava", screen.lavaRises), ("gloom", screen.gloomRises), ("ghosts", screen.ghostsRise) })
        {
            Info($"the game's announcement of its {name}", of != null ? PlayedWith(of.GetComponentInChildren<AudioSource>(true)) : "none");
        }
        System.Diagnostics.Stopwatch took = System.Diagnostics.Stopwatch.StartNew();
        AudioClip trumpets = ArrowRain.Fanfare();
        Check("the trumpets are there (18)", trumpets != null && trumpets.length > 2f, $"{(trumpets != null ? $"{trumpets.length:0.00} s, {trumpets.channels} channels, {trumpets.frequency} Hz" : "none")}; {took.Elapsed.TotalMilliseconds:0.0} ms to get them");
        Announcement.Prepare();
        AudioSource gloom = screen.gloomRises.GetComponentInChildren<AudioSource>(true), fog = screen.fogRises.GetComponentInChildren<AudioSource>(true);
        StartCoroutine(Hush());
        try
        {
            yield return new WaitForSeconds(0.5f);
            Heard fogs = null, own = null;
            yield return Recorded("game-gloom-rises", screen.TheGloomRises, () => gloom, l => gloomHeard = l);
            yield return Recorded("arrows-rain-down", ArrowRain.Announce, () => Announcement.LastSound, l => own = l);
            yield return Recorded("game-fog-rises", screen.TheFogRises, () => fog, l => fogs = l);
            Check("the announcement of the rain of arrows is 1.5 times as loud to the ear as the game's own, and nothing of it is cut off (18)", gloomHeard.Loudest > -60f && Mathf.Abs(own.Loudest - gloomHeard.Loudest - Louder) < AsLoud && own.Highest < -6f, $"{own.Loudest - gloomHeard.Loudest:0.0} dB over the gloom's; the gloom's {gloomHeard}; the fog's {fogs}; the trumpets {own}");
        }
        finally
        {
            hush = false;
        }
        yield return new WaitForSeconds(1f);
    }
}
