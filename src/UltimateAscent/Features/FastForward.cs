using System;
using System.Collections.Generic;
using Photon.Pun;
using Photon.Realtime;
using UltimateAscent.Core;
using UnityEngine;
using Zorro.Core;

namespace UltimateAscent.Features;

/// <summary>
/// Time can be fast-forwarded at a burning campfire, on every ascent (the user's rules, 2027-01-01). Whoever is near one opens a small panel with T
/// (<see cref="FastForwardPanel"/>) and chooses how far into the day or the night it is to be. Nothing is skipped: the world runs many times as fast until
/// then, with its sky, its weather, its creatures and the scouts' ailments, as if they had waited by the fire.
/// <para>Everybody has to be as near the fire as for lighting it, awake and standing. Meanwhile nobody moves or does anything, and nothing around them harms
/// them (<see cref="FastForwardHold"/>).</para>
/// <para>The fog waits for scouts who rest by a fire, unless it is on its way already: then it goes on, and it ends before the fog is at the fire. So it does when
/// the lava or the gloom begins to rise. At a fire that has just been lit it starts once the next part of the map has come up behind the fog.</para>
/// <para>Not while the Scoutmaster is after anybody (the user's rule, 2027-01-02): it does not start then, and it ends if he is sent after somebody meanwhile.
/// (Before, he gave up on them as it began.)</para>
/// <para>The host sees to it: it starts it when asked and ends it at the right moment, or earlier when somebody is about to pass out, leaves the fire or joins.
/// That is one room property, so a new host knows about it too. With it goes how far the world has got ahead of the clock all players share
/// (<see cref="Net.Ahead"/>): what follows that clock (ascent 25's weather, the Caldera's tide, the Gloom's upper fog, the Citadel's arrows) runs on as fast as
/// the rest and is the same for everybody afterwards.</para>
/// <para>How fast it goes is up to the computer. The physics keep their small steps, so that nothing falls through the ground, and a frame takes twenty of
/// them at most. With several players the host tells how far it is, the others keep to that, and the host waits for whoever falls behind.</para>
/// </summary>
internal static class FastForward
{
    private const string RoomKey = Net.Prefix + "ff", Ask = "ff-ask", No = "ff-no", At = "ff-at", Full = "ff-full";

    /// <summary>So many times as fast as usual the world runs, as long as the game keeps up with it.</summary>
    internal const float Pace = 20f;

    /// <summary>The last percent that can be chosen: 0 is the beginning, this the end.</summary>
    internal const int LastPercent = 99;

    /// <summary>The scouts stand still for so long before it starts, and may take so long to come to that (real seconds).</summary>
    private const float Rest = 0.4f, RestWithin = 3f;

    /// <summary>It never runs for longer than this, and not on while the time of day stands still for so long (real seconds).</summary>
    private const float Longest = 240f, StandsStill = 2f;

    /// <summary>It waits so long at most for the next part of the map (real seconds; that is there some 13 s after the fire has been lit).</summary>
    private const float ArrivesWithin = 30f;

    /// <summary>The fog drawn round a fire never comes closer to it than 30 units; the one on its way may come so near to the scouts by the fire (units: 40 m).</summary>
    private const float RoundTheFire = 32f, FogMargin = 25f;

    /// <summary>A time that is not longer ago than this has only just come: nobody means the whole day until it comes again (hours).</summary>
    internal const float JustNow = 0.5f;

    /// <summary>How often the games tell each other how far they are, and for how long that counts (real seconds).</summary>
    private const float TellEvery = 0.2f, Silent = 3f;

    /// <summary>The host waits once somebody is so far behind, and all but stops at so much more (seconds of the world's time).</summary>
    private const float Lag = 2f, MostLag = 4f;

    internal enum Why
    {
        Nothing,
        NoFire,
        NotAllNear,
        SomeoneDown,
        NotStanding,
        Already,
        AlmostDown,
        Rising,
        Hunt,
        Stopped,
        Fog,
        NotSame,
        NoTime
    }

    /// <summary>(In the order they follow on each other.)</summary>
    private enum Stage
    {
        ComingToRest,
        Running,
        Over
    }

    private sealed class State
    {
        internal string climb;
        internal int number;
        internal Stage stage;
        internal int fire;
        internal bool night;
        internal int percent;

        /// <summary>The time of day it ends at, and how long that is from its start on (hours).</summary>
        internal float until, hours;

        /// <summary>By how much the world was ahead of the shared clock before (seconds).</summary>
        internal double ahead;

        internal State With(Stage next) => new State
        {
            climb = climb, number = number, stage = next, fire = fire, night = night, percent = percent, until = until, hours = hours, ahead = ahead
        };

        internal bool After(State other) => other == null || number > other.number || (number == other.number && stage > other.stage);
    }

    /// <summary>How far another game was at a moment of the clock they share, and how fast it went.</summary>
    private struct Mark
    {
        internal float ran, pace, heard;
        internal double at;
    }

    private static State state;
    private static object received;
    private static Room room;

    /// <summary>The one this game sees to, as the host; and the last one it heard of before its scout was there: it has no part in that.</summary>
    private static int mine = -1, missed = -1;

    private static readonly Dictionary<int, Mark> marks = new Dictionary<int, Mark>();

    /// <summary>The line on the screen that tells what is going on is there.</summary>
    private static bool says;

    private static int asker, scouts, players;
    private static float askedAt, stageSince, restSince, clockAt, gone, movedAt, nextTell;
    private static double began;

    /// <summary>The world is running fast here, and for which one; for how long it has, in its own time and in real seconds; the longest frame the game allows otherwise.</summary>
    private static bool fast;
    private static int runs;
    private static float ran, spent, longestFrame;

    /// <summary>For the tests: how fast it goes now, and how far and for how long it has run.</summary>
    internal static float Speed => fast ? Time.timeScale : 0f;
    internal static float Ran => ran;
    internal static float Spent => spent;

    /// <summary>The scouts' hands are off everything, from the moment it is asked for.</summary>
    internal static bool On => state != null && state.stage != Stage.Over && state.number > missed && state.climb != null && state.climb == Net.RunKey;

    /// <summary>The world is running fast right now.</summary>
    internal static bool Running => fast && On && state.stage == Stage.Running;

    /// <summary>What it runs to: the night or the day.</summary>
    internal static bool ToNight => state != null && state.night;

    /// <summary>How much of it is over (0 to 1).</summary>
    internal static float Done => Running && state.hours > 0f ? Mathf.Clamp01(gone / state.hours) : 0f;

    /// <summary>It can be done in this climb (the host's setting). Not in True Final Ascent's ranked daily runs: its board takes a world that runs faster for cheating.</summary>
    internal static bool Allowed => HostOptions.FastForwardOn && !Compat.Tfa.RankedDaily;

    /// <summary>The clock all games share, without what the world has got ahead of it.</summary>
    private static double Shared => PhotonNetwork.InRoom ? PhotonNetwork.Time : Time.unscaledTimeAsDouble;

    internal static void Listen()
    {
        Net.Handle(Ask, args =>
        {
            if (args.Length > 2 && args[0] is int fire && args[1] is bool night && args[2] is int percent)
            {
                Asked(Net.Sender, fire, night, percent);
            }
        });
        Net.Handle(No, args =>
        {
            if (args.Length > 1 && args[0] is int why && args[1] is int fire)
            {
                Say((Why)why, Fire(fire));
            }
        });
        Net.Handle(At, args =>
        {
            if (args.Length > 2 && args[0] is int number && args[1] is float far && args[2] is double at && state != null && number == state.number && !Mine(Net.Sender))
            {
                float pace = Pace;
                if (marks.TryGetValue(Net.Sender, out Mark before))
                {
                    float since = (float)Net.Elapsed(at, before.at);
                    pace = since > 0.05f ? Mathf.Clamp((far - before.ran) / since, 0f, Pace) : before.pace;
                }
                marks[Net.Sender] = new Mark { ran = far, at = at, pace = pace, heard = Time.unscaledTime };
            }
        });
        Net.Handle(Full, args =>
        {
            if (args.Length > 0 && args[0] is int number && Rules.IsHost && Running && number == state.number)
            {
                End(Why.AlmostDown);
            }
        });
    }

    private static bool Mine(int player) => PhotonNetwork.LocalPlayer != null && PhotonNetwork.LocalPlayer.ActorNumber == player;

    /// <summary>When the day and the night begin where the scouts are (hours). In the Alps the night is longer from ascent 18 on.</summary>
    internal static (float day, float night) Begins
    {
        get
        {
            DayNightManager clock = DayNightManager.instance;
            float quarter = A18_AlpineNights.LongNights ? (clock.dayEnd - clock.dayStart) / 4f : 0f;
            return (clock.dayStart + quarter, clock.dayEnd - quarter);
        }
    }

    /// <summary>The time of day that is so far into the day or the night (hours).</summary>
    internal static float TimeAt(bool night, int percent)
    {
        (float day, float dusk) = Begins;
        float from = night ? dusk : day, lasts = night ? 24f - (dusk - day) : dusk - day;
        return Mathf.Repeat(from + lasts * Mathf.Clamp(percent, 0, LastPercent) / 100f, 24f);
    }

    /// <summary>The time of day it is: the night or the day, and how far into it (whole percent).</summary>
    internal static (bool night, int percent) TimeOfDay
    {
        get
        {
            DayNightManager clock = DayNightManager.instance;
            if (clock == null)
            {
                return (false, 0);
            }
            (float day, float dusk) = Begins;
            float light = dusk - day, since = Mathf.Repeat(clock.timeOfDay - day, 24f);
            bool dark = since >= light;
            float into = dark ? (since - light) / (24f - light) : since / light;
            // (The hundredth: what rounding takes from a time that is exactly so many percent in.)
            return (dark, Mathf.Clamp(Mathf.FloorToInt(into * 100f + 0.01f), 0, LastPercent));
        }
    }

    /// <summary>How long it is until that time of day comes (hours).</summary>
    private static float HoursUntil(float time) => Mathf.Repeat(time - DayNightManager.instance.timeOfDay, 24f);

    /// <summary>The burning campfire this scout is near enough to (as near as for lighting it).</summary>
    internal static Campfire FireOf(Character scout) => Nearest(scout, fire => fire.Lit);

    /// <summary>The campfire this scout is that near to, whether it burns or not.</summary>
    internal static Campfire AnyFireOf(Character scout) => Nearest(scout, _ => true);

    private static Campfire Nearest(Character scout, Func<Campfire, bool> wanted)
    {
        Campfire nearest = null;
        float least = float.MaxValue;
        foreach (Campfire fire in Campfire.ALL_CAMPFIRES)
        {
            // (A Portable Stove that has been set up is a campfire to the game, too: not for this.)
            if (fire == null || fire.view == null || fire.nameOverride == A14_Items.StoveName)
            {
                continue;
            }
            float off = Vector3.Distance(fire.transform.position, scout.Center);
            if (off <= fire.moraleBoostRadius && off < least && wanted(fire))
            {
                least = off;
                nearest = fire;
            }
        }
        return nearest;
    }

    private static Campfire Fire(int view)
    {
        PhotonView found = PhotonView.Find(view);
        return found != null ? found.GetComponent<Campfire>() : null;
    }

    private static int InRoom => PhotonNetwork.InRoom ? PhotonNetwork.CurrentRoom.PlayerCount : 1;

    /// <summary>The players without the mod or with another version of it, which a lobby can have up to ascent 8: their world would not run along.</summary>
    private static string Without()
    {
        if (!PhotonNetwork.InRoom)
        {
            return null;
        }
        string who = null;
        foreach (Photon.Realtime.Player player in PhotonNetwork.CurrentRoom.Players.Values)
        {
            if (!player.IsLocal && !player.IsInactive && player.CustomProperties[BoardingPassUi.VersionKey] as string != Plugin.Version)
            {
                who += "\n" + player.NickName;
            }
        }
        return who;
    }

    private static OrbFogHandler Fog
    {
        get
        {
            OrbFogHandler fog = Singleton<OrbFogHandler>.Instance;
            return fog != null && fog.sphere != null && fog.sphere.isActiveAndEnabled ? fog : null;
        }
    }

    /// <summary>It is this fire that the fog closes on, as it does when one has just been lit.</summary>
    private static bool FogRound(OrbFogHandler fog, Campfire fire) => Vector3.Distance(fog.sphere.fogPoint, fire.transform.position) < RoundTheFire;

    /// <summary>The fog is on its way to the next fire and nearly at the scouts, or past them already.</summary>
    private static bool FogComes(Campfire fire)
    {
        OrbFogHandler fog = Fog;
        return fog != null && Ascents.fogEnabled && (fog.isMoving || fog.hasArrived) && !FogRound(fog, fire)
            && Vector3.Distance(fog.sphere.fogPoint, fire.transform.position) + fire.moraleBoostRadius + FogMargin > fog.currentSize;
    }

    /// <summary>The fire has just been lit: the next part of the map comes up behind the fog, and what is new in it must not fall before its ground is there.</summary>
    internal static bool Arriving(Campfire fire)
    {
        if (SmoothArrival.Coming || SmoothArrival.Busy)
        {
            return true;
        }
        MapHandler map = Singleton<MapHandler>.Instance;
        int here = (int)map.GetCurrentSegment();
        if (!Compat.Tfa.FinalAscentActive && !Compat.Tfa.BuilderActive && here < map.segments.Length && map.segments[here].segmentParent != null && !map.segments[here].segmentParent.activeInHierarchy)
        {
            return true;
        }
        OrbFogHandler fog = Fog;
        return fog != null && fire != null && fog.sphere.ENABLE > 0f && FogRound(fog, fire);
    }

    /// <summary>What rises in this part of the climb by now (the lava, the gloom): there is no time to wait then.</summary>
    private static LavaRising Rising()
    {
        Segment here = Singleton<MapHandler>.Instance.GetCurrentSegment();
        foreach (LavaRising rising in LavaRising.ALL_LAVA)
        {
            if (rising != null && rising.requiredSegment == here && rising.started && !rising.ended)
            {
                return rising;
            }
        }
        return null;
    }

    /// <summary>The Scoutmaster is after somebody, whoever sent him. (Every game knows whom he is after, and when he is done: <see cref="Fixes.ScoutmasterFixes"/>.)</summary>
    private static bool Hunted()
    {
        foreach (Scoutmaster scoutmaster in Scoutmaster.AllScoutmasters)
        {
            if (scoutmaster != null && scoutmaster.currentTarget != null)
            {
                return true;
            }
        }
        return false;
    }

    /// <summary>What keeps it from starting at this fire now, and from going on.</summary>
    internal static Why WhyNot(Campfire fire)
    {
        if (fire == null || !fire.Lit || !Map.Ready || DayNightManager.instance == null)
        {
            return Why.NoFire;
        }
        if (Without() != null)
        {
            return Why.NotSame;
        }
        if (Rising() != null)
        {
            return Why.Rising;
        }
        if (FogComes(fire))
        {
            return Why.Fog;
        }
        if (Hunted())
        {
            return Why.Hunt;
        }
        foreach (Character scout in PlayerHandler.GetAllPlayerCharacters())
        {
            if (!scout.data.dead && (scout.data.passedOut || scout.data.fullyPassedOut))
            {
                return Why.SomeoneDown;
            }
        }
        return fire.EveryoneInRange() ? Why.Nothing : Why.NotAllNear;
    }

    /// <summary>...or with this choice.</summary>
    private static Why WhyNot(Campfire fire, bool night, int percent)
    {
        Why why = WhyNot(fire);
        return why == Why.Nothing && HoursUntil(TimeAt(night, percent)) > 24f - JustNow ? Why.Already : why;
    }

    /// <summary>The player pressed the button: the host is asked to start it. Says what is in the way, if anything is.</summary>
    internal static bool Request(Campfire fire, bool night, int percent)
    {
        Why why = WhyNot(fire, night, percent);
        if (why != Why.Nothing)
        {
            Say(why, fire);
            return false;
        }
        Net.SendTo(PhotonNetwork.MasterClient, Ask, fire.view.ViewID, night, percent);
        return true;
    }

    /// <summary>On the host: somebody asks for it.</summary>
    private static void Asked(int who, int view, bool night, int percent)
    {
        if (!Rules.IsHost || !Allowed || Net.RunKey == null || (state != null && state.stage != Stage.Over && state.climb == Net.RunKey))
        {
            return;
        }
        Why why = WhyNot(Fire(view), night, percent);
        if (why != Why.Nothing)
        {
            Refuse(who, why, view);
            return;
        }
        asker = who;
        mine = (state?.number ?? 0) + 1;
        stageSince = askedAt = Time.unscaledTime;
        restSince = -1f;
        scouts = PlayerHandler.GetAllPlayerCharacters().Count;
        players = InRoom;
        Share(new State
        {
            climb = Net.RunKey, number = mine, stage = Stage.ComingToRest, fire = view, night = night, percent = percent, until = TimeAt(night, percent), ahead = Net.Ahead
        });
    }

    private static void Refuse(int who, Why why, int view) => Net.SendTo(PhotonNetwork.InRoom ? PhotonNetwork.CurrentRoom.GetPlayer(who) : null, No, (int)why, view);

    /// <summary>Called every frame, before anything that goes by the clock all players share.</summary>
    internal static void Tick()
    {
        try
        {
            Receive();
            if (state != null && Character.localCharacter == null)
            {
                missed = state.number;
            }
            if (fast && (!On || state.number != runs))
            {
                // Over, or already the next one (this game stood still in between).
                Slow();
            }
            if (says && !On)
            {
                says = false;
                Notice.Clear();
            }
            if (fast)
            {
                Count();
            }
            if (On && Rules.IsHost)
            {
                See();
            }
            if (On && state.stage == Stage.Running)
            {
                Run();
            }
            else if (fast)
            {
                Slow();
            }
            FastForwardPanel.Tick();
        }
        catch
        {
            // (This one is not called again then: nobody may be left held, nor the world racing on. The others wait for the host's word that it is over.)
            bool open = On && Rules.IsHost;
            missed = state != null ? state.number : missed;
            GiveBack();
            if (open)
            {
                ShareEnd();
            }
            throw;
        }
    }

    /// <summary>The host sees to it that it starts, and that it ends.</summary>
    private static void See()
    {
        // (Another host's, who is gone: nobody sees to it any more.)
        if (state.number != mine)
        {
            End(Why.Stopped);
            return;
        }
        List<Character> all = PlayerHandler.GetAllPlayerCharacters();
        Campfire fire = Fire(state.fire);
        // (Somebody has joined: their world does not run fast, and they are not held. Their game tells only a moment later which mods it has.)
        Why why = all.Count > scouts || InRoom > players ? Why.Stopped : WhyNot(fire);
        scouts = Mathf.Min(scouts, all.Count);
        players = Mathf.Min(players, InRoom);
        if (why != Why.Nothing)
        {
            End(why);
            return;
        }
        if (state.stage == Stage.ComingToRest)
        {
            bool still = true;
            if (Arriving(fire) && Time.unscaledTime - askedAt < ArrivesWithin)
            {
                stageSince = Time.unscaledTime;
                still = false;
            }
            foreach (Character scout in all)
            {
                still &= scout.data.dead || FastForwardHold.Standing(scout);
            }
            restSince = !still ? -1f : restSince < 0f ? Time.unscaledTime : restSince;
            if (still && Time.unscaledTime - restSince > Rest)
            {
                // (None: it has come while they came to rest.)
                float hours = HoursUntil(state.until);
                State next = state.With(Stage.Running);
                next.hours = hours < 24f - JustNow ? hours : 0f;
                Share(next);
            }
            else if (!still && Time.unscaledTime - stageSince > RestWithin)
            {
                End(Why.NotStanding);
            }
            return;
        }
        if (!fast)
        {
            return;
        }
        if (gone >= state.hours)
        {
            DayNightManager clock = DayNightManager.instance;
            clock.photonView.RPC("RPCA_SyncTime", RpcTarget.All, clock.dayCount, clock.timeOfDay);
            End(Why.Nothing);
        }
        else if (spent - movedAt > StandsStill)
        {
            // (As during some of the weathers of True Final Ascent's Apocalypse.)
            End(Why.NoTime);
        }
        else if (spent > Longest)
        {
            End(Why.Stopped);
        }
    }

    private static void End(Why why)
    {
        bool running = state.stage == Stage.Running;
        int fire = state.fire;
        Plugin.Debug($"Fast-forward {state.number}: over after {(running ? gone : 0f):0.00} of {state.hours:0.00} hours{(why != Why.Nothing ? " (" + why + ")" : "")}; {ran:0} s in {spent:0.0} s.");
        ShareEnd();
        if (why == Why.Nothing || why == Why.Stopped)
        {
            return;
        }
        if (running)
        {
            Net.SendAll(No, (int)why, fire);
        }
        else
        {
            Refuse(asker, why, fire);
        }
    }

    /// <summary>How far the world has come since the last frame.</summary>
    private static void Count()
    {
        ran += Time.deltaTime;
        float now = DayNightManager.instance != null ? DayNightManager.instance.timeOfDay : clockAt;
        float hours = Mathf.DeltaAngle(clockAt * 15f, now * 15f) / 15f;
        clockAt = now;
        gone += hours;
        Net.Ahead = state.ahead + Math.Max(0.0, ran / GameUtils.GetTimeScale() - Net.Elapsed(Shared, began));
        if (Time.timeScale > 0f)
        {
            spent += Mathf.Min(Time.unscaledDeltaTime, 0.5f);
            movedAt = hours > 0.0001f ? spent : movedAt;
        }
    }

    /// <summary>Every frame while it runs, on every game: the world is kept fast, as far as this game keeps up.</summary>
    private static void Run()
    {
        if (!fast)
        {
            fast = true;
            runs = state.number;
            longestFrame = Time.maximumDeltaTime;
            ran = spent = gone = movedAt = nextTell = 0f;
            clockAt = DayNightManager.instance != null ? DayNightManager.instance.timeOfDay : 0f;
            began = Shared;
            marks.Clear();
            FastForwardHold.Hold();
        }
        FastForwardHold.Tick();
        // (None: the pause menu of a climb alone. It goes on afterwards.)
        if (Time.timeScale <= 0f)
        {
            return;
        }
        // (The map of this game may be later than the host's.)
        bool waits = spent < ArrivesWithin && Arriving(Fire(state.fire));
        Time.maximumDeltaTime = Time.fixedDeltaTime;
        Time.timeScale = waits ? GameUtils.GetTimeScale() : Mathf.Clamp(Mathf.Round(Scale()), 1f, Pace);
        if (PhotonNetwork.InRoom && !PhotonNetwork.OfflineMode && spent >= nextTell)
        {
            nextTell = spent + TellEvery;
            Net.SendAll(At, state.number, ran, Shared);
        }
    }

    /// <summary>How fast the world is to run in the next frame: all it can, or as the host's does.</summary>
    private static float Scale()
    {
        if (Rules.IsHost)
        {
            float behind = 0f;
            foreach (Mark other in marks.Values)
            {
                if (Time.unscaledTime - other.heard < Silent)
                {
                    behind = Mathf.Max(behind, ran - Now(other));
                }
            }
            return Mathf.Lerp(Pace, 1f, (behind - Lag) / MostLag);
        }
        if (PhotonNetwork.MasterClient == null || !marks.TryGetValue(PhotonNetwork.MasterClient.ActorNumber, out Mark host))
        {
            return Pace;
        }
        // (A frame of more than one physics step counts as one, before it is made that many times as long.)
        return (host.pace + 2f * (Now(host) - ran)) * Mathf.Max(1f, Time.unscaledDeltaTime / Time.fixedDeltaTime);
    }

    private static float Now(Mark other) => other.ran + other.pace * Mathf.Min(Silent, (float)Net.Elapsed(Shared, other.at));

    private static void Slow()
    {
        fast = false;
        if (Time.timeScale > 0f)
        {
            Time.timeScale = GameUtils.GetTimeScale();
        }
        Time.maximumDeltaTime = longestFrame;
        marks.Clear();
        FastForwardHold.LetGo();
    }

    /// <summary>This game's scout is about to pass out: the host ends it, so that they can do something about it.</summary>
    internal static void AlmostOut() => Net.SendTo(PhotonNetwork.MasterClient, Full, state.number);

    /// <summary>The mod goes: the world back at its own pace, and nothing of it on the screen any more.</summary>
    internal static void GiveBack()
    {
        if (fast)
        {
            Slow();
        }
        if (says)
        {
            says = false;
            Notice.Clear();
        }
    }

    private static void ShareEnd()
    {
        State next = state.With(Stage.Over);
        next.ahead = Net.Ahead;
        Share(next);
    }

    private static void Share(State next)
    {
        Take(next);
        Net.SetRoom(RoomKey, new object[] { next.climb, next.number, (int)next.stage, next.fire, next.night, next.percent, next.until, next.hours, next.ahead });
    }

    private static void Take(State next)
    {
        bool begins = state == null || next.number != state.number;
        state = next;
        Net.Ahead = next.ahead;
        if (begins && On)
        {
            FastForwardHold.HandsOff();
            says = true;
            Notice.Keep("Fast-forwarding time...", "Время ускорено...");
        }
    }

    private static void Receive()
    {
        Room now = PhotonNetwork.InRoom ? PhotonNetwork.CurrentRoom : null;
        if (!ReferenceEquals(now, room))
        {
            // (Another room: nothing has been ahead of its clock yet, unless it says so.)
            room = now;
            state = null;
            received = null;
            mine = missed = -1;
            Net.Ahead = 0.0;
        }
        object value = now != null ? Net.GetRoom(RoomKey) : null;
        if (value == null || ReferenceEquals(value, received))
        {
            return;
        }
        received = value;
        if (!(value is object[] v) || v.Length < 9 || !(v[1] is int number) || !(v[2] is int stage) || !(v[3] is int fire) || !(v[4] is bool night) || !(v[5] is int percent)
            || !(v[6] is float until) || !(v[7] is float hours) || !(v[8] is double ahead))
        {
            return;
        }
        State next = new State
        {
            climb = v[0] as string, number = number, stage = (Stage)stage, fire = fire, night = night, percent = percent, until = until, hours = hours, ahead = ahead
        };
        // (The host hears its own only after a while, and what was there before until then.)
        if (next.After(state))
        {
            Take(next);
        }
    }

    /// <summary>Tells the player what is in the way.</summary>
    internal static void Say(Why why, Campfire fire)
    {
        switch (why)
        {
            case Why.NoFire:
                Notice.Show("The campfire has to be burning!", "Костёр должен гореть!");
                break;
            case Why.NotAllNear:
                string who = "";
                if (fire != null)
                {
                    foreach (Character scout in PlayerHandler.GetAllPlayerCharacters())
                    {
                        float off = Vector3.Distance(fire.transform.position, scout.Center);
                        who += scout.data.dead || off <= fire.moraleBoostRadius ? "" : $"\n{scout.photonView.Owner.NickName} {Mathf.RoundToInt(off * CharacterStats.unitsToMeters)}m";
                    }
                }
                Notice.Show("Everyone has to be near the campfire!" + who, "Все должны быть рядом с костром!" + who);
                break;
            case Why.SomeoneDown:
                Notice.Show("Someone is unconscious!", "Кто-то без сознания!");
                break;
            case Why.NotStanding:
                Notice.Show("Everyone has to be standing on the ground!", "Все должны стоять на земле!");
                break;
            case Why.Already:
                Notice.Show("It's that time already!", "Это время уже наступило!");
                break;
            case Why.AlmostDown:
                Notice.Show("Someone is about to pass out!", "Кто-то вот-вот потеряет сознание!");
                break;
            case Why.NotSame:
                string without = Without();
                Notice.Show($"Everyone needs Ultimate Ascent {Plugin.Version} for this!" + without, $"Для этого всем нужен Ultimate Ascent {Plugin.Version}!" + without);
                break;
            case Why.Fog:
                Notice.Show("The fog is too close!", "Туман слишком близко!");
                break;
            case Why.Hunt:
                Notice.Show("The Scoutmaster is chasing someone!", "Вожатый скаутов за кем-то гонится!");
                break;
            case Why.NoTime:
                Notice.Show("The time of day is standing still!", "Время суток стоит на месте!");
                break;
            case Why.Rising:
                // The game's own announcement once more.
                LavaRising rising = Map.Ready ? Rising() : null;
                if (rising != null)
                {
                    string text = LocalizedText.GetText(rising.risingFieldType == LavaRising.RisingFieldType.Gloom ? "THEGLOOMRISES" : "THELAVARISES");
                    Notice.Show(text, text);
                }
                break;
        }
    }
}
