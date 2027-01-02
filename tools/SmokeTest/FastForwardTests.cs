using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using Photon.Pun;
using TMPro;
using UltimateAscent.Core;
using UltimateAscent.Features;
using UltimateAscent.Features.Weather;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;
using UnityEngine.UI;
using Zorro.Core;
using Hashtable = ExitGames.Client.Photon.Hashtable;
using Object = UnityEngine.Object;
using Status = CharacterAfflictions.STATUSTYPE;

namespace UltimateAscent.SmokeTest;

/// <summary>
/// Time fast-forwarded at a campfire (the user, 2027-01-01; see <see cref="FastForward"/>). "-Only ffpanel": the panel, with the key and the mouse as a player uses them, and
/// the time it opens at. "-Only ffrun": a night fast-forwarded, what the scout can and cannot do meanwhile, and everything they can do afterwards. "-Only ffailments": what is in the
/// scout goes on, nothing from around them reaches them. "-Only ffguest": with another player, this game the host's and then a guest's. "-Only ffalps" (from 18, a map with the
/// Alps): the long nights. "-Only ffweather" (25): the weather afterwards. All of them on any map; each by the lit campfire the part before has.
/// </summary>
internal sealed partial class Runner
{
    private Campfire ffFire;

    /// <summary>By the lit campfire of this part of the climb, 3.5 units from it.</summary>
    private IEnumerator ToAFire(Segment part)
    {
        ffFire = null;
        if (Singleton<MapHandler>.Instance.GetCurrentSegment() != part)
        {
            MapHandler.JumpToSegment(part);
            yield return new WaitForSeconds(9f);
        }
        Character local = Local;
        Campfire fire = LitFire(local.Center);
        if (fire == null)
        {
            Fail("there is a lit campfire", $"{Campfire.ALL_CAMPFIRES.Count} campfires, none lit (in the {Map.CurrentPlace})");
            yield break;
        }
        Protect(true);
        // (From a side with nothing to take in front of the fire, a hot dog on its stick for one: there the game says what E does, in the place of our prompt.)
        Vector3 side = Vector3.ProjectOnPlane(local.Center - fire.transform.position, Vector3.up).normalized * 3.5f;
        for (int turns = 0; turns < 5; turns++)
        {
            yield return WarpOnto(fire.transform.position + Quaternion.Euler(0f, 60f * turns, 0f) * side);
            yield return new WaitForSeconds(2f);
            yield return LookFor(20, fire.transform.position + Vector3.up * 0.4f);
            IInteractible seen = Interaction.instance.currentHovered;
            if (seen == null || ReferenceEquals(seen, fire))
            {
                break;
            }
            Info("something lies before the fire: on to another side of it", seen.GetName());
        }
        ffFire = fire;
    }

    private static void PointAt(Vector2 at, bool pressed)
    {
        Mouse mouse = Mouse.current ?? InputSystem.AddDevice<Mouse>();
        if (!mouse.enabled)
        {
            InputSystem.EnableDevice(mouse);
        }
        MouseState state = new MouseState { position = at };
        InputSystem.QueueStateEvent(mouse, pressed ? state.WithButton(MouseButton.Left) : state);
    }

    private static Vector2 OnScreen(Component part)
    {
        RectTransform rect = (RectTransform)part.transform;
        return RectTransformUtility.WorldToScreenPoint(null, rect.TransformPoint(rect.rect.center));
    }

    /// <summary>What a click there would hit.</summary>
    private static string UnderThePointer(Vector2 at)
    {
        List<RaycastResult> hits = new List<RaycastResult>();
        EventSystem.current.RaycastAll(new PointerEventData(EventSystem.current) { position = at }, hits);
        return hits.Count > 0 ? hits[0].gameObject.name : "nothing";
    }

    /// <summary>The mouse moved onto it, pressed and let go.</summary>
    private static IEnumerator ClickWithTheMouse(Component on)
    {
        Vector2 at = OnScreen(on);
        foreach (bool pressed in new[] { false, true, false })
        {
            PointAt(at, pressed);
            yield return null;
            yield return null;
            yield return null;
        }
    }

    private static IEnumerator HoldKeys(float seconds, params Key[] keys)
    {
        Keyboard keyboard = Keyboard.current ?? InputSystem.AddDevice<Keyboard>();
        if (!keyboard.enabled)
        {
            InputSystem.EnableDevice(keyboard);
        }
        InputSystem.QueueStateEvent(keyboard, new KeyboardState(keys));
        yield return new WaitForSecondsRealtime(seconds);
        InputSystem.QueueStateEvent(keyboard, new KeyboardState());
        yield return null;
        yield return null;
    }

    private IEnumerator FastForwardPanelCheck()
    {
        yield return ToAFire(Segment.Tropics);
        if (ffFire == null)
        {
            yield break;
        }
        Character local = Local;
        LocalizedText.Language language = LocalizedText.CURRENT_LANGUAGE;
        Campfire.FireState burning = ffFire.state;
        bool forced = ffFire.forceLit;
        Key key = KeyOf(OwnKeys.FastForward);
        DayNightManager clock = DayNightManager.instance;
        float wasAt = clock.timeOfDay;
        try
        {
            yield return LookFor(20, ffFire.transform.position + Vector3.up * 0.4f);
            (string picture, bool right) = PromptsKey(FastForwardPanel.Prompt, OwnKeys.FastForward);
            string words = FastForwardPanel.Prompt.Words;
            Screenshot("ffpanel-0-prompt");
            yield return new WaitForSeconds(0.4f);
            yield return LookFor(20, local.Center + (local.Center - ffFire.transform.position) * 3f + Vector3.up);
            bool gone = !FastForwardPanel.Prompt.Shown;
            Check("looking at a burning campfire the scout is shown the key for fast-forwarding time, and not with their back to it", words == "fast forward time" && right && gone,
                $"'{picture}' right {right}, '{words}', gone when they turn round {gone}");

            // (A burning fire must be needed: the same one not burning for a moment.)
            ffFire.state = Campfire.FireState.Off;
            ffFire.forceLit = false;
            yield return Tap(key);
            bool shut = !FastForwardPanel.Open;
            string told = Notice.Last;
            ffFire.state = burning;
            ffFire.forceLit = forced;
            Check("at a campfire that does not burn the key only says so", shut && told == "The campfire has to be burning!", $"open {!shut}, '{told}'");

            // What the panel makes of every hour: the other way round than its choice becomes a time. (In the Alps, whose nights are longer from 18 on, by a place put in for this frame.)
            _ = Map.CurrentPlace;
            Place here = Map.placeCached;
            List<string> wrong = new List<string>();
            List<string> hours = new List<string>();
            try
            {
                foreach (Place place in new[] { here, Place.Alpine })
                {
                    Map.placeCached = place;
                    for (int i = 0; i < 200; i++)
                    {
                        (bool night, int percent) asks = (i >= 100, i % 100);
                        clock.timeOfDay = FastForward.TimeAt(asks.night, asks.percent);
                        if (FastForward.TimeOfDay != asks)
                        {
                            wrong.Add($"{place} {asks} -> {clock.timeOfDay:0.000} h -> {FastForward.TimeOfDay}");
                        }
                    }
                    bool longNights = place == Place.Alpine && Rules.Level >= 18;
                    foreach ((float at, (bool, int) means) in longNights
                        ? new[] { (17.01f, (true, 0)), (18f, (true, 6)), (1f, (true, 50)), (8.99f, (true, 99)), (9.01f, (false, 0)), (12f, (false, 37)), (16.99f, (false, 99)) }
                        : new[] { (5.01f, (false, 0)), (11.5f, (false, 40)), (13f, (false, 50)), (20.99f, (false, 99)), (21.01f, (true, 0)), (0f, (true, 37)), (2f, (true, 62)), (4.99f, (true, 99)) })
                    {
                        clock.timeOfDay = at;
                        hours.Add($"{at:0.00} h {FastForward.TimeOfDay}");
                        if (FastForward.TimeOfDay != means)
                        {
                            wrong.Add($"{place} {at:0.00} h is {FastForward.TimeOfDay} instead of {means}");
                        }
                    }
                }
            }
            finally
            {
                Map.placeCached = here;
                clock.timeOfDay = 11.5f;
            }
            Check("the panel knows the time of day it is, the day and the night to the percent, in the Alps too", wrong.Count == 0 && hours.Count >= 15, $"{string.Join("; ", wrong.Take(6))}{(wrong.Count == 0 ? string.Join(", ", hours) : "")}");

            yield return LookFor(5, ffFire.transform.position + Vector3.up * 0.4f);
            clock.timeOfDay = 11.5f;
            yield return Tap(key);
            yield return new WaitForSeconds(0.5f);
            (Button moon, Button sun, Slider slider, Button go, TMP_Text start, TMP_Text share, TMP_Text end) = FastForwardPanel.Parts;
            bool open = FastForwardPanel.Open, free = GUIManager.instance.windowShowingCursor && Cursor.visible && Cursor.lockState == CursorLockMode.None, still = !local.CanDoInput();
            if (!open)
            {
                Fail("T opens the panel", $"the key {key}, near a fire {FastForward.FireOf(local) != null}, allowed {FastForward.Allowed}");
                yield break;
            }
            Check("T opens it at the time it is, half past eleven the day's 40%, with a free cursor, the scout standing still", free && still && FastForwardPanel.Choice == (false, 40) && share.text == "40%" && slider.value == 40f
                && start.text == "Start" && end.text == "End" && go.GetComponentInChildren<TMP_Text>().text == "Fast Forward" && !FastForwardPanel.Prompt.Shown,
                $"cursor {free}, still {still}, {FastForwardPanel.Choice}, '{start.text}' '{share.text}' '{end.text}' '{go.GetComponentInChildren<TMP_Text>().text}', the prompt gone {!FastForwardPanel.Prompt.Shown}");
            Info("the panel's place", $"screen {UnityEngine.Screen.width} x {UnityEngine.Screen.height}, moon {OnScreen(moon):0}, sun {OnScreen(sun):0}, slider {OnScreen(slider):0}, button {OnScreen(go):0}; under them: "
                + string.Join(", ", new Component[] { moon, sun, slider.handleRect, go }.Select(c => UnderThePointer(OnScreen(c)))) + $"; focus {Application.isFocused}, runs in the background {Application.runInBackground}");
            Screenshot("ffpanel-1-day");
            yield return new WaitForSeconds(0.4f);

            // It goes along with the clock until something is chosen: so its button never brings a whole day by mistake.
            List<(bool, int)> along = new List<(bool, int)>();
            foreach (float hour in new[] { 15f, 20.95f, 21.1f, 6.7f })
            {
                clock.timeOfDay = hour;
                yield return null;
                yield return null;
                along.Add(FastForwardPanel.Choice);
            }
            float value = slider.value;
            Notice.Show("-", "-");
            yield return ClickWithTheMouse(go);
            yield return new WaitForSeconds(1f);
            Check("it goes along with the clock until something is chosen, and its button then says that it is that time already", along.SequenceEqual(new[] { (false, 62), (false, 99), (true, 1), (false, 10) }) && value == 10f
                && !FastForwardPanel.Open && !FastForward.On && Notice.Last == "It's that time already!", $"{string.Join(", ", along)}, the slider at {value}; then open {FastForwardPanel.Open}, running {FastForward.On}, '{Notice.Last}'");
            yield return Tap(key);
            yield return new WaitForSeconds(0.3f);

            yield return ClickWithTheMouse(moon);
            bool night = FastForwardPanel.Choice.night;
            // The handle taken and pulled along by 37% of the way.
            int began = FastForwardPanel.Choice.percent;
            Vector2 from = OnScreen(slider.handleRect);
            float width = ((RectTransform)slider.handleRect.parent).rect.width * slider.transform.lossyScale.x;
            PointAt(from, false);
            yield return null;
            yield return null;
            PointAt(from, true);
            yield return null;
            yield return null;
            List<int> seen = new List<int>();
            for (int i = 1; i <= 10; i++)
            {
                PointAt(from + new Vector2(width * 37f / 99f * i / 10f, 0f), true);
                yield return null;
                yield return null;
                seen.Add(FastForwardPanel.Choice.percent);
            }
            PointAt(from + new Vector2(width * 37f / 99f, 0f), false);
            yield return null;
            yield return null;
            clock.timeOfDay = 9f;
            yield return null;
            yield return null;
            Check("a click on the moon chooses the night, the slider can be pulled along with the mouse, and what is chosen stays as the clock goes on", night && began >= 10 && began <= 12 && FastForwardPanel.Choice == (true, began + 37)
                && share.text == began + 37 + "%" && seen.Distinct().Count() >= 8, $"night {night}, from {began}% to {FastForwardPanel.Choice}, '{share.text}', on the way {string.Join(" ", seen)}");
            Screenshot("ffpanel-2-night");
            yield return new WaitForSeconds(0.4f);

            // To both ends, past them too.
            List<int> ends = new List<int>();
            foreach (float far in new[] { 3f, -3f })
            {
                Vector2 handle = OnScreen(slider.handleRect);
                PointAt(handle, false);
                yield return null;
                yield return null;
                PointAt(handle, true);
                yield return null;
                yield return null;
                PointAt(handle + new Vector2(width * far, 0f), true);
                yield return null;
                yield return null;
                PointAt(handle + new Vector2(width * far, 0f), false);
                yield return null;
                yield return null;
                ends.Add(FastForwardPanel.Choice.percent);
            }
            Check("the slider goes from 0 to 99%", ends.SequenceEqual(new[] { 99, 0 }), string.Join(", ", ends));

            // (A click into the slider's middle goes there at once.)
            Vector2 middle = OnScreen(slider);
            foreach (bool pressed in new[] { false, true, false })
            {
                PointAt(middle, pressed);
                yield return null;
                yield return null;
            }
            (bool night, int percent) chosen = FastForwardPanel.Choice;
            yield return Tap(key);
            bool closed = !FastForwardPanel.Open;
            yield return new WaitForSeconds(0.3f);
            bool moves = local.CanDoInput();
            clock.timeOfDay = 2f;
            yield return Tap(key);
            bool again = FastForwardPanel.Open && FastForwardPanel.Choice == (true, 62) && slider.value == 62f && share.text == "62%";
            Check("T closes it, and the next time it opens at the time it is then, two at night, whatever was chosen last", closed && moves && again && Mathf.Abs(chosen.percent - 50) <= 1 && chosen.night,
                $"closed {closed}, the scout moves {moves}; chosen {chosen}, then {FastForwardPanel.Choice} '{share.text}', open {FastForwardPanel.Open}");

            yield return Tap(Key.Escape);
            bool escaped = !FastForwardPanel.Open, paused = GUIManager.InPauseMenu;
            yield return new WaitForSecondsRealtime(0.3f);
            paused |= GUIManager.InPauseMenu;
            Check("Esc closes it, without the pause menu opening", escaped && !paused, $"closed {escaped}, paused {paused}");

            LocalizedText.CURRENT_LANGUAGE = LocalizedText.Language.Russian;
            yield return LookFor(5, ffFire.transform.position + Vector3.up * 0.4f);
            string asked = FastForwardPanel.Prompt.Words;
            yield return Tap(key);
            yield return new WaitForSeconds(0.3f);
            Check("in Russian", FastForwardPanel.Open && start.text == "Начало" && end.text == "Конец" && go.GetComponentInChildren<TMP_Text>().text == "Перемотать" && asked == "перемотать время",
                $"open {FastForwardPanel.Open}, '{start.text}' '{end.text}' '{go.GetComponentInChildren<TMP_Text>().text}', the prompt '{asked}'");
            Screenshot("ffpanel-3-russian");
            yield return new WaitForSeconds(0.4f);
            LocalizedText.CURRENT_LANGUAGE = language;

            // T is the game's key too: for what the wheel does with a thing in the hands. At the burning fire it is ours alone, elsewhere the game's.
            FastForwardPanel.Close();
            yield return new WaitForSeconds(0.3f);
            yield return SpawnIntoHand(ItemByName("RopeSpool"));
            yield return new WaitForSeconds(0.6f);
            RopeSpool spool = held != null ? held.GetComponent<RopeSpool>() : null;
            if (spool == null)
            {
                Fail("a rope in the hands for T", held != null ? held.name : "nothing");
            }
            else
            {
                float most = 0f, before = spool.Segments;
                yield return Tap(key, 0.5f, () => most = Mathf.Max(most, Mathf.Abs(spool.scroll)));
                bool with = FastForwardPanel.Open;
                yield return Tap(key, 0.5f, () => most = Mathf.Max(most, Mathf.Abs(spool.scroll)));
                bool shutAgain = !FastForwardPanel.Open;
                float atFire = spool.Segments;
                ffFire.state = Campfire.FireState.Off;
                ffFire.forceLit = false;
                Notice.Show("-", "-");
                float lets = 0f;
                yield return Tap(key, 0.8f, () => lets = Mathf.Max(lets, spool.scroll));
                bool quietly = Notice.Last == "-" && !FastForwardPanel.Open;
                ffFire.state = burning;
                ffFire.forceLit = forced;
                Check("with a rope in the hands T opens the panel at the burning fire and lets out no rope there; anywhere else it lets it out as in the game, and says nothing", with && shutAgain && most == 0f && Mathf.Abs(atFire - before) < 0.3f && lets > 0.3f && quietly,
                    $"opens {with}, closes {shutAgain}, rope {before:0.00} -> {atFire:0.00}, pulled {most:0.0}; at a fire that does not burn: pulled {lets:0.0}, rope {spool.Segments:0.00}, said '{Notice.Last}'");
                local.refs.items.EquipSlot(Optionable<byte>.None);
                yield return new WaitForSeconds(0.5f);
            }

            // Still open: the scout gets away from the fire.
            yield return LookFor(5, ffFire.transform.position + Vector3.up * 0.4f);
            yield return Tap(key);
            Vector3 home = local.Center;
            yield return WarpOnto(ffFire.transform.position + (home - ffFire.transform.position).normalized * (ffFire.moraleBoostRadius + 6f));
            yield return null;
            bool left = !FastForwardPanel.Open && FastForwardPanel.openedAt > Time.frameCount - 2000;
            yield return Tap(key);
            bool nothing = !FastForwardPanel.Open;
            Check("it closes when the scout is no longer near the fire, and T does nothing there", left && nothing, $"closed {left}, {Vector3.Distance(local.Center, ffFire.transform.position):0.0} units off, T opens it {!nothing}");

            // A burning Portable Stove is a campfire to the game: not for this.
            GameObject stove = PhotonNetwork.InstantiateRoomObject("PortableStovetop_Placed", GroundUnder(local.Center + local.data.lookDirection_Flat * 1.5f), Quaternion.identity, 0);
            yield return new WaitForSeconds(0.7f);
            Campfire grill = stove != null ? stove.GetComponentInChildren<Campfire>() : null;
            Notice.Show("-", "-");
            bool burns = grill != null && grill.Lit;
            yield return Tap(key);
            yield return null;
            Check("nor at a burning Portable Stove", burns && !FastForwardPanel.Open && Notice.Last == "-" && FastForward.FireOf(local) == null,
                $"burns {burns}, {(grill != null ? Vector3.Distance(local.Center, grill.transform.position) : -1f):0.0} units off, near enough within {(grill != null ? grill.moraleBoostRadius : -1f):0.0}; T opens it {FastForwardPanel.Open}, said '{Notice.Last}'");
            if (stove != null)
            {
                PhotonNetwork.Destroy(stove);
            }
            yield return WarpOnto(home);
            yield return new WaitForSeconds(0.5f);
        }
        finally
        {
            LocalizedText.CURRENT_LANGUAGE = language;
            ffFire.state = burning;
            ffFire.forceLit = forced;
            FastForwardPanel.Close();
            clock.timeOfDay = wasAt;
        }
    }

    private IEnumerator LookFor(int frames, Vector3 at)
    {
        for (int i = 0; i < frames; i++)
        {
            LookAtPoint(Local, at);
            yield return null;
        }
    }

    /// <summary>What came of one.</summary>
    private sealed class Forwarded
    {
        internal bool Began;
        internal float Real, World, From, To, Drift, LongestFrame, LongestStep, Rested;
        internal int Frames, Days;
        internal double Ahead;
        internal string Said, Heard = "";

        public override string ToString() => $"{From:0.00} -> {To:0.00} h (day {Days:+0;-0;0}), {World:0} s of the world's time in {Real:0.0} s ({World / Mathf.Max(0.01f, Real):0.0} times as fast, {Frames / Mathf.Max(0.01f, Real):0} frames a second, "
            + $"the longest {LongestFrame * 1000f:0} ms, {LongestStep:0.00} s of the world's), after {Rested:0.0} s of coming to rest; the scout moved {Drift:0.00}; the shared clock ahead by {Ahead:0.0} s; sounds: {Heard}";
    }

    /// <summary>Asked for as the panel's button asks, and watched until it is over.</summary>
    private IEnumerator Forward(bool night, int percent, Forwarded log, Action each = null, Func<bool> ask = null)
    {
        Character local = Local;
        DayNightManager clock = DayNightManager.instance;
        float asked = Time.realtimeSinceStartup;
        int days = clock.dayCount;
        double ahead = Net.Ahead;
        if (!(ask?.Invoke() ?? FastForward.Request(ffFire, night, percent)))
        {
            log.Said = Notice.Last;
            yield break;
        }
        for (float until = Time.realtimeSinceStartup + 35f; Time.realtimeSinceStartup < until && !FastForward.Running;)
        {
            yield return null;
            if (!FastForward.On && Time.realtimeSinceStartup - asked > 0.2f)
            {
                break;
            }
        }
        log.Said = Notice.Last;
        log.Began = FastForward.Running;
        log.Rested = Time.realtimeSinceStartup - asked;
        if (!log.Began)
        {
            yield break;
        }
        log.From = clock.timeOfDay;
        HarmonyLib.Harmony ears = new HarmonyLib.Harmony("UltimateAscent.SmokeTest.ffears");
        foreach (System.Reflection.MethodInfo play in HarmonyLib.AccessTools.GetDeclaredMethods(typeof(SFX_Player)).Where(m => m.Name == "PlaySFX"))
        {
            ears.Patch(play, postfix: new HarmonyLib.HarmonyMethod(typeof(Runner), nameof(PlayedSound)));
        }
        soundsHeard.Clear();
        Vector3 stood = local.Center;
        float real = Time.realtimeSinceStartup;
        double world = Time.timeAsDouble;
        while (FastForward.Running && Time.realtimeSinceStartup - real < 250f)
        {
            each?.Invoke();
            yield return null;
            log.Frames++;
            log.Drift = Mathf.Max(log.Drift, Vector3.Distance(local.Center, stood));
            log.LongestFrame = Mathf.Max(log.LongestFrame, Time.unscaledDeltaTime);
            log.LongestStep = Mathf.Max(log.LongestStep, Time.deltaTime);
        }
        log.Real = Time.realtimeSinceStartup - real;
        log.Heard = $"{soundsHeard.Values.Sum()}{string.Concat(soundsHeard.OrderByDescending(s => s.Value).Take(8).Select(s => $", {s.Key} {s.Value}"))}";
        ears.UnpatchSelf();
        log.World = (float)(Time.timeAsDouble - world);
        log.To = clock.timeOfDay;
        log.Days = clock.dayCount - days;
        log.Ahead = Net.Ahead - ahead;
        log.Said = Notice.Last;
    }

    private static float HoursApart(float a, float b) => Mathf.Abs(Mathf.DeltaAngle(a * 15f, b * 15f)) / 15f;

    private static bool BodyFree(Character scout) => scout.refs.ragdoll.partList.All(p => !p.Rig.isKinematic) && !scout.data.isKinecmatic;

    /// <summary>The scout walks, jumps and looks round with the real keys.</summary>
    private IEnumerator GetsAbout(string when)
    {
        Character local = Local;
        Vector3 away = Vector3.ProjectOnPlane(local.Center - ffFire.transform.position, Vector3.up).normalized;
        yield return LookFor(3, local.Center + away * 10f);
        Vector3 from = local.Center;
        yield return HoldKeys(0.8f, Key.W);
        float walked = HelperFunctions.FlatDistance(local.Center, from);
        yield return new WaitForSeconds(0.4f);
        float foot = local.Center.y, top = foot;
        IEnumerator jump = HoldKeys(0.1f, Key.Space);
        for (float until = Time.time + 0.8f; Time.time < until;)
        {
            jump.MoveNext();
            top = Mathf.Max(top, local.Center.y);
            yield return null;
        }
        while (jump.MoveNext())
        {
            yield return null;
        }
        yield return new WaitForSeconds(0.5f);
        Check($"{when}: the scout walks and jumps", walked > 0.8f && top - foot > 0.4f && BodyFree(local), $"walked {walked:0.0} units in 0.8 s, jumped {top - foot:0.0} high, the body free {BodyFree(local)}, on the ground {local.data.isGrounded}");
        yield return WarpOnto(from);
        yield return new WaitForSeconds(0.6f);
    }

    private static List<string> handStory;

    private static void HandChanges(CharacterItems __instance, Optionable<byte> slotID)
    {
        if (handStory == null || __instance.character != Character.localCharacter)
        {
            return;
        }
        IEnumerable<string> callers = new System.Diagnostics.StackTrace(1, false).GetFrames().Select(f => f.GetMethod()).Where(m => m != null && m.DeclaringType != null && !m.Name.Contains("HandChanges") && m.DeclaringType.Name != "Harmony")
            .Select(m => m.DeclaringType.Name + "." + m.Name).Take(5);
        handStory.Add($"[slot {(slotID.IsSome ? slotID.Value.ToString() : "none")} asked for by {string.Join(" < ", callers)}]");
    }

    /// <summary>The key of a slot pressed twice: what was in hand is put away and taken out again. What there was after each press comes back in <paramref name="inHand"/>, and what happened from frame to frame in <paramref name="story"/>.</summary>
    private IEnumerator OffAndOn(Key its, Item[] inHand, List<string> story)
    {
        Character local = Local;
        CharacterItems items = local.refs.items;
        string last = null;
        float from = Time.time;
        void Look()
        {
            string now = $"{(local.data.currentItem != null ? local.data.currentItem.name.Replace("(Clone)", "") : "nothing")} (slot {(items.currentSelectedSlot.IsSome ? items.currentSelectedSlot.Value.ToString() : "none")}"
                + $"{(local.CanDoInput() ? "" : ", no input")}{(local.data.fullyConscious ? "" : ", not awake")}{(items.lockedFromSwitching ? ", locked" : "")}{(local.data.isClimbing || local.data.isRopeClimbing ? ", climbing" : "")}"
                + $"{(FastForwardHold.Bound(local) ? ", bound" : "")}{(local.input.itemSwitchBlocked ? ", blocked" : "")}{(Application.isFocused ? "" : ", window behind")})";
            if (now != last)
            {
                story.Add($"{Time.time - from:0.00} s: {now}");
                last = now;
            }
        }
        HarmonyLib.Harmony spy = new HarmonyLib.Harmony("ua.smoketest.hand");
        spy.Patch(HarmonyLib.AccessTools.Method(typeof(CharacterItems), nameof(CharacterItems.EquipSlot)), prefix: new HarmonyLib.HarmonyMethod(typeof(Runner), nameof(HandChanges)));
        handStory = story;
        try
        {
            for (int press = 0; press < inHand.Length; press++)
            {
                Look();
                story.Add($"{Time.time - from:0.00} s: {its}");
                yield return Tap(its, 0.05f, Look);
                for (float until = Time.time + 0.6f; Time.time < until;)
                {
                    Look();
                    yield return null;
                }
                inHand[press] = local.data.currentItem;
            }
        }
        finally
        {
            handStory = null;
            spy.UnpatchSelf();
        }
    }

    private IEnumerator FastForwardRunCheck()
    {
        yield return ToAFire(Segment.Tropics);
        if (ffFire == null)
        {
            yield break;
        }
        Character local = Local;
        DayNightManager clock = DayNightManager.instance;
        Backpack bag = null;
        List<GameObject> made = new List<GameObject>();
        Action calm = CalmForMeasuring();
        try
        {
            yield return GetsAbout("before");
            // Something in the hands, something in a slot, and a backpack by the fire with something in it.
            GameObject laid = SpawnInFront(ItemByName("Backpack"), 1.3f);
            made.Add(laid);
            bag = laid.GetComponent<Backpack>();
            yield return new WaitForSeconds(0.6f);
            if (bag.data == null)
            {
                NewData(bag);
            }
            yield return SpawnIntoHand(ItemByName("Lollipop"));
            yield return new WaitForSeconds(0.5f);
            bag.Interact(local);
            BackpackWheel wheel = GUIManager.instance.backpackWheel;
            wheel.Hover(new BackpackWheelSlice.SliceData { backpackReference = BackpackReference.GetFromBackpackItem(bag), slotID = 0 });
            wheel.Choose();
            GUIManager.instance.CloseBackpackWheel();
            yield return new WaitForSeconds(0.6f);
            bool packed = !bag.GetData<BackpackData>(DataEntryKey.BackpackData).itemSlots[0].IsEmpty();
            yield return SpawnIntoHand(ItemByName("Bandages"));
            yield return new WaitForSeconds(0.5f);
            Item held = local.data.currentItem;
            Key its = new[] { Key.Digit1, Key.Digit2, Key.Digit3 }[Mathf.Clamp(local.refs.items.currentSelectedSlot.IsSome ? local.refs.items.currentSelectedSlot.Value : 0, 0, 2)];
            // (Before, to compare.)
            Item[] hands = new Item[2];
            List<string> story = new List<string>();
            yield return OffAndOn(its, hands, story);
            Check("before: what they hold goes into its slot and comes out again", hands[0] == null && hands[1] != null, string.Join("; ", story));
            held = local.data.currentItem;

            clock.timeOfDay = 19f;
            float scale = Time.timeScale, longest = Time.maximumDeltaTime, physics = Time.fixedDeltaTime;
            float until = FastForward.TimeAt(true, 37);
            bool sameItem = true, frozen = true, hidden = true, quiet = true;
            float turned = 0f, look = local.data.lookValues.x;
            int shots = 0;
            string line = null;
            Key[][] tries = { new[] { Key.W }, new[] { Key.Space }, new[] { Key.Digit2 }, new[] { Key.Digit1 }, new[] { Key.G }, new[] { Key.E }, new[] { Key.LeftShift, Key.W }, new[] { Key.LeftCtrl }, new[] { Key.B } };
            Keyboard keyboard = Keyboard.current;
            Forwarded log = new Forwarded();
            // Started with the panel's own button; the scout tries everything meanwhile, and the mouse is moved.
            yield return LookFor(5, ffFire.transform.position + Vector3.up * 0.4f);
            yield return Tap(KeyOf(OwnKeys.FastForward));
            yield return new WaitForSeconds(0.3f);
            yield return ClickWithTheMouse(FastForwardPanel.Parts.moon);
            FastForwardPanel.Parts.slider.value = 37f;
            Button go = FastForwardPanel.Parts.go;
            bool open = FastForwardPanel.Open;
            yield return ClickWithTheMouse(go);
            yield return Forward(true, 37, log, () =>
            {
                InputSystem.QueueStateEvent(keyboard, log.Frames % 8 < 5 ? new KeyboardState(tries[log.Frames / 8 % tries.Length]) : new KeyboardState());
                InputSystem.QueueStateEvent(Mouse.current, new MouseState { delta = new Vector2(6f, 0f) });
                frozen &= !local.CanDoInput() && local.refs.ragdoll.partList.All(p => p.Rig.isKinematic);
                sameItem &= local.data.currentItem == held;
                quiet &= GUIManager.instance.backpackWheel == null || (!GUIManager.instance.backpackWheel.gameObject.activeSelf && !GUIManager.instance.emoteWheel.activeSelf);
                hidden &= !FastForwardPanel.Open && !FastForwardPanel.Prompt.Shown;
                turned = Mathf.Max(turned, Mathf.Abs(Mathf.DeltaAngle(local.data.lookValues.x, look)));
                line = Notice.Last;
                if (log.Frames == 25 || log.Frames == 110 || log.Frames == 220)
                {
                    Screenshot("ffrun-" + shots++);
                }
            }, () => true);
            InputSystem.QueueStateEvent(keyboard, new KeyboardState());
            float after = clock.timeOfDay;
            bool back = Time.timeScale == scale && Time.maximumDeltaTime == longest && Time.fixedDeltaTime == physics && scale == GameUtils.GetTimeScale();
            yield return null;
            yield return null;
            Info("a night fast-forwarded", log.ToString());
            Check("the panel's button starts it, and the world runs many times as fast until the night is 37% over", open && log.Began && HoursApart(after, until) < 0.1f && after < 24f && log.World / log.Real > 6f && log.LongestStep < 0.35f,
                $"open {open}, began {log.Began}; asked for {until:0.00} h, came to {after:0.00} h; {log.World / Mathf.Max(0.01f, log.Real):0.0} times as fast");
            Check("meanwhile the scout stands still whatever they press, keeps what they hold, and opens nothing", frozen && sameItem && quiet && hidden && log.Drift < 0.35f,
                $"held {frozen}, moved {log.Drift:0.00} units, the same thing in hand {sameItem}, no wheel {quiet}, no panel {hidden}");
            Check("they can look round, and are told what is going on", turned > 20f && line == "Fast-forwarding time...", $"turned by {turned:0} degrees, '{line}'");
            Check("afterwards the world runs at its own pace again", back && !FastForward.On && !FastForwardHold.Any, $"{scale} -> {Time.timeScale}, longest frame {longest:0.000} -> {Time.maximumDeltaTime:0.000}, physics step {physics:0.0000} -> {Time.fixedDeltaTime:0.0000}");
            yield return new WaitForSeconds(1f);
            yield return GetsAbout("after it");

            // Everything else a scout does: another slot, something laid down, the backpack opened with E and something taken out of it, put to use.
            string slots = string.Join(", ", local.player.itemSlots.Select(s => s.IsEmpty() ? "-" : s.GetPrefabName()));
            story = new List<string>();
            yield return OffAndOn(its, hands, story);
            // (Named now: once something else is in hand, this one is gone.)
            bool empty = hands[0] == null, back2 = hands[1] != null;
            string other = back2 ? hands[1].name : "nothing";
            Info("after it: the slot's key twice", string.Join("; ", story));
            yield return LookFor(10, bag.Center());
            bool hovered = ReferenceEquals(Interaction.instance.currentHovered, bag);
            bool opened = false;
            yield return Tap(Key.E, 0.5f, () =>
            {
                opened |= GUIManager.instance.backpackWheel.gameObject.activeSelf;
                if (GUIManager.instance.backpackWheel.gameObject.activeSelf)
                {
                    GUIManager.instance.backpackWheel.Hover(new BackpackWheelSlice.SliceData { backpackReference = BackpackReference.GetFromBackpackItem(bag), slotID = 0 });
                }
            });
            yield return new WaitForSeconds(1f);
            bool took = local.data.currentItem != null && local.data.currentItem.name.Contains("Lollipop") && bag.GetData<BackpackData>(DataEntryKey.BackpackData).itemSlots[0].IsEmpty();
            Check("they put away what they hold and take it out again, open the backpack with E and take out of it what was in there", packed && empty && back2 && opened && took,
                $"packed {packed}; the slots {slots}; key {its}: empty hands {empty}, then '{other}'; looking at the backpack {hovered}, it opens {opened}, in hand now '{(local.data.currentItem != null ? local.data.currentItem.name : "nothing")}'");

            // What they have just taken goes back into the backpack, and that onto their back.
            bag.Interact(local);
            wheel.Hover(new BackpackWheelSlice.SliceData { backpackReference = BackpackReference.GetFromBackpackItem(bag), slotID = 0 });
            wheel.Choose();
            GUIManager.instance.CloseBackpackWheel();
            yield return new WaitForSeconds(0.6f);
            bag.Wear(local);
            yield return new WaitForSeconds(0.8f);
            bool worn = !local.player.backpackSlot.IsEmpty() && local.player.backpackSlot.data.TryGetDataEntry(DataEntryKey.BackpackData, out BackpackData carried) && !carried.itemSlots[0].IsEmpty();

            // Another right after it, to the next day, and back to back with a look at what is refused.
            Forwarded none = new Forwarded();
            yield return Forward(true, Mathf.Max(0, Mathf.FloorToInt(Mathf.Repeat(clock.timeOfDay - 21f, 24f) / 8f * 100f)), none);
            Check("the time it is already: it is not run round to the next day", !none.Began && none.Said == "It's that time already!", $"began {none.Began}, '{none.Said}'");
            Forwarded morning = new Forwarded();
            int day = clock.dayCount;
            yield return Forward(false, 0, morning);
            yield return null;
            Info("on to the next morning", morning.ToString());
            Check("and on to the next morning", morning.Began && HoursApart(clock.timeOfDay, 5f) < 0.1f, $"{clock.timeOfDay:0.00} h, day {day} -> {clock.dayCount}");
            float[] hours = { clock.timeOfDay, 0f };
            yield return new WaitForSeconds(5f);
            hours[1] = clock.timeOfDay;
            Check("the time of day goes on at its own pace", Mathf.Abs(Mathf.DeltaAngle(hours[0] * 15f, hours[1] * 15f) / 15f - 0.2f) < 0.03f, $"{Mathf.DeltaAngle(hours[0] * 15f, hours[1] * 15f) / 15f:0.00} h in 5 s, day {clock.dayCount}");

            // The backpack on their back: 4 takes it in hand, Q lays it down, E opens it, and something is taken out of it.
            yield return Tap(Key.Digit4, 0.05f);
            yield return new WaitForSeconds(0.6f);
            bool inHands = local.data.currentItem is Backpack;
            yield return Tap(Key.Q, 0.05f);
            yield return new WaitForSeconds(1.2f);
            Backpack down = FindObjectsByType<Backpack>(FindObjectsSortMode.None).Where(b => b.itemState == ItemState.Ground).OrderBy(b => Vector3.Distance(b.transform.position, local.Center)).FirstOrDefault();
            bool laidDown = down != null && Vector3.Distance(down.transform.position, local.Center) < 4f && local.player.backpackSlot.IsEmpty();
            bool opens = false, got = false;
            if (laidDown)
            {
                made.Add(down.gameObject);
                yield return LookFor(10, down.Center());
                yield return Tap(Key.E, 0.5f, () =>
                {
                    opens |= wheel.gameObject.activeSelf;
                    if (wheel.gameObject.activeSelf)
                    {
                        wheel.Hover(new BackpackWheelSlice.SliceData { backpackReference = BackpackReference.GetFromBackpackItem(down), slotID = 0 });
                    }
                });
                yield return new WaitForSeconds(1f);
                got = local.data.currentItem != null && local.data.currentItem.name.Contains("Lollipop") && down.GetData<BackpackData>(DataEntryKey.BackpackData).itemSlots[0].IsEmpty();
            }
            Check("so can they with the backpack on their back: 4, Q, E", worn && inHands && laidDown && opens && got, $"worn with something in it {worn}; 4: in hand {inHands}; Q: on the ground {laidDown}; E: open {opens}, taken out {got}");

            // The pause menu in the middle (alone it stops the world), and then on.
            Forwarded paused = new Forwarded();
            bool stopped = false, resumed = false;
            IEnumerator run = Forward(false, 60, paused);
            float pausedAt = -1f, hour = 0f;
            while (run.MoveNext())
            {
                if (run.Current is IEnumerator)
                {
                    break;
                }
                if (FastForward.Running && paused.Frames == 60 && pausedAt < 0f)
                {
                    pausedAt = Time.realtimeSinceStartup;
                    GUIManager.instance.pauseMenu.SetActive(true);
                    Time.timeScale = 0f;
                    hour = clock.timeOfDay;
                }
                if (pausedAt > 0f && !resumed && Time.realtimeSinceStartup - pausedAt > 1.5f)
                {
                    stopped = Time.timeScale == 0f && clock.timeOfDay == hour;
                    GUIManager.instance.pauseMenu.SetActive(false);
                    Time.timeScale = GameUtils.GetTimeScale();
                    resumed = true;
                }
                yield return run.Current;
            }
            yield return null;
            Check("the pause menu stops it, and it goes on afterwards", stopped && resumed && HoursApart(clock.timeOfDay, FastForward.TimeAt(false, 60)) < 0.1f && Time.timeScale == scale,
                $"stood still {stopped}, went on {resumed}: {clock.timeOfDay:0.00} h of {FastForward.TimeAt(false, 60):0.00}; {paused}");

            // The time of day stands still, as during some of the weathers of True Final Ascent's Apocalypse.
            HarmonyLib.Harmony stop = new HarmonyLib.Harmony("UltimateAscent.SmokeTest.ffclock");
            stop.Patch(HarmonyLib.AccessTools.Method(typeof(DayNightManager), nameof(DayNightManager.Update)), new HarmonyLib.HarmonyMethod(typeof(Runner), nameof(ClockAsItWas)), new HarmonyLib.HarmonyMethod(typeof(Runner), nameof(ClockBack)));
            Forwarded noTime = new Forwarded();
            (bool dark, int part) = InAbout(120f);
            yield return Forward(dark, part, noTime);
            stop.UnpatchSelf();
            yield return new WaitForSeconds(0.5f);
            Check("the time of day stands still: it ends soon, and says why", noTime.Began && noTime.Real < 4f && Notice.Last == "The time of day is standing still!" && !FastForward.On && Time.timeScale == scale && BodyFree(local),
                $"'{Notice.Last}'; {noTime}");
        }
        finally
        {
            InputSystem.QueueStateEvent(Keyboard.current, new KeyboardState());
            FastForward.GiveBack();
            calm();
            Remove(made);
        }
    }

    private static float ffClock;

    private static void ClockAsItWas(DayNightManager __instance) => ffClock = __instance.timeOfDay;

    private static void ClockBack(DayNightManager __instance) => __instance.timeOfDay = ffClock;

    private static bool ffBreaks;

    private static void BreaksDown()
    {
        if (ffBreaks && FastForward.Running && FastForward.Ran > 20f)
        {
            ffBreaks = false;
            throw new InvalidOperationException("made up by the test");
        }
    }

    /// <summary>
    /// Something in it fails in the middle: the world slows down, everybody can move again, and the other players are told that it is over. (The last of these
    /// checks: it is switched off for the rest of the game then.)
    /// </summary>
    private IEnumerator FastForwardBreaks()
    {
        yield return ToAFire(Segment.Tropics);
        if (ffFire == null)
        {
            yield break;
        }
        Action calm = CalmForMeasuring();
        HarmonyLib.Harmony trap = new HarmonyLib.Harmony("UltimateAscent.SmokeTest.ffbreak");
        trap.Patch(HarmonyLib.AccessTools.Method(typeof(FastForwardHold), nameof(FastForwardHold.Tick)), new HarmonyLib.HarmonyMethod(typeof(Runner), nameof(BreaksDown)));
        try
        {
            float scale = Time.timeScale, longest = Time.maximumDeltaTime;
            double ahead = Net.Ahead;
            Forwarded log = new Forwarded();
            (bool dark, int part) = InAbout(120f);
            ffBreaks = true;
            yield return Forward(dark, part, log);
            yield return null;
            yield return null;
            object[] said = Net.GetRoom(Net.Prefix + "ff") as object[];
            int mine = ModErrors.Forget("made up by the test");
            Check("it fails in the middle: the world slows down, everybody is free, and the room is told that it is over", log.Began && mine > 0 && !FastForward.On && Time.timeScale == scale && Time.maximumDeltaTime == longest && !FastForwardHold.Any
                    && BodyFree(Local) && said != null && (int)said[2] == 2 && Mathf.Abs((float)(Net.Ahead - ahead) - log.World + log.Real) < 2f && (double)said[8] == Net.Ahead,
                $"errors {mine}; on {FastForward.On}, {Time.timeScale} times as fast, longest frame {Time.maximumDeltaTime:0.000}, free {BodyFree(Local)}; the room's stage {(said != null ? said[2] : "none")}, ahead {ahead:0.0} -> {Net.Ahead:0.0}; {log}");
            yield return GetsAbout("after it failed");
        }
        finally
        {
            ffBreaks = false;
            trap.UnpatchSelf();
            FastForward.GiveBack();
            calm();
        }
    }

    private static void Remove(IEnumerable<GameObject> things)
    {
        foreach (GameObject thing in things)
        {
            if (thing != null && thing.TryGetComponent(out PhotonView view) && view.IsMine)
            {
                PhotonNetwork.Destroy(thing);
            }
        }
    }

    /// <summary>So much of the day or the night that the time chosen comes in about so many seconds of the world's time.</summary>
    private static (bool night, int percent) InAbout(float seconds)
    {
        DayNightManager clock = DayNightManager.instance;
        float at = Mathf.Repeat(clock.timeOfDay + seconds / 25f, 24f);
        (float day, float dusk) = FastForward.Begins;
        bool night = at < day || at >= dusk;
        float share = night ? Mathf.Repeat(at - dusk, 24f) / (24f - (dusk - day)) : (at - day) / (dusk - day);
        return (night, Mathf.Clamp(Mathf.RoundToInt(share * 100f), 0, 99));
    }

    private IEnumerator FastForwardAilments()
    {
        yield return ToAFire(Segment.Tropics);
        if (ffFire == null)
        {
            yield break;
        }
        Character local = Local;
        DayNightManager clock = DayNightManager.instance;
        CharacterAfflictions afflictions = Afflictions;
        List<GameObject> made = new List<GameObject>();
        Action calm = CalmForMeasuring();
        float Has(Status type) => afflictions.GetCurrentStatus(type) * 100f;
        string All() => string.Join(", ", new[] { Status.Injury, Status.Hunger, Status.Cold, Status.Poison, Status.Curse, Status.Drowsy, Status.Hot, Status.Spores, Status.Petrify }.Select(s => $"{s} {Has(s):0.0}"));
        try
        {
            // ---- What is in the scout goes on as if they had waited: first at the world's own pace, then fast-forwarded, the same time each.
            float[][] left = new float[2][];
            Status[] types = { Status.Injury, Status.Poison, Status.Drowsy, Status.Hot, Status.Hunger };
            float took = 0f;
            foreach (bool forwarded in new[] { true, false })
            {
                clock.timeOfDay = 10f;
                Protect(false, sky: true);
                ClearStatuses(afflictions);
                afflictions.SetStatus(Status.Injury, 0.05f);
                afflictions.SetStatus(Status.Poison, 0.1f);
                afflictions.SetStatus(Status.Drowsy, 0.45f);
                afflictions.SetStatus(Status.Hot, 0.2f);
                afflictions.lastAddedStatus[(int)Status.Poison] = afflictions.lastAddedStatus[(int)Status.Drowsy] = afflictions.lastAddedStatus[(int)Status.Hot] = Time.time;
                if (forwarded)
                {
                    double from = Time.timeAsDouble;
                    (bool night, int percent) = InAbout(20f);
                    Forwarded log = new Forwarded();
                    yield return Forward(night, percent, log);
                    took = (float)(Time.timeAsDouble - from);
                    Info("ailments fast-forwarded", log.ToString());
                }
                else
                {
                    yield return new WaitForSeconds(took);
                }
                left[forwarded ? 1 : 0] = types.Select(Has).ToArray();
            }
            Check("what is in the scout passes as if they had waited by the fire for so long", types.Select((t, i) => Mathf.Abs(left[0][i] - left[1][i])).Max() <= 2.6f && took > 15f && left[1][3] < 15f && left[1][2] < 30f,
                $"{took:0} s: waited " + string.Join(", ", types.Select((t, i) => $"{t} {left[0][i]:0.0}")) + "; fast-forwarded " + string.Join(", ", types.Select((t, i) => $"{t} {left[1][i]:0.0}")));

            // ---- Nothing from around them: no harm, no fall, no creature after them. A curse does come, and what they ate.
            ClearStatuses(afflictions);
            Protect(false, sky: true);
            Vector3 beside = ffFire.transform.position + Vector3.ProjectOnPlane(local.Center - ffFire.transform.position, Vector3.up).normalized * 7f;
            GameObject swarm = PhotonNetwork.Instantiate("BeeSwarm", beside + Vector3.up * 2f, Quaternion.identity);
            made.Add(swarm);
            GameObject scorpion = PhotonNetwork.InstantiateItemRoom("Scorpion", beside + Vector3.up * 0.6f, Quaternion.identity);
            made.Add(scorpion);
            GameObject zombie = PhotonNetwork.InstantiateRoomObject("MushroomZombie", beside + Vector3.up * 1.2f + Vector3.right * 3f, Quaternion.identity);
            if (zombie != null)
            {
                made.Add(zombie);
            }
            yield return new WaitForSeconds(1f);
            BeeSwarm bees = swarm.GetComponent<BeeSwarm>();
            Mob mob = scorpion.GetComponent<Mob>();
            MushroomZombie walker = zombie != null ? zombie.GetComponent<MushroomZombie>() : null;
            if (walker != null)
            {
                walker.currentState = MushroomZombie.State.Idle;
            }
            Protect(true);
            for (float until = Time.time + 6f; Time.time < until && (bees.currentAggroCharacter == null || mob.targetChar == null);)
            {
                yield return null;
            }
            string before = $"bees after {(bees.currentAggroCharacter != null ? "the scout" : "nobody")}, scorpion {(mob.targetChar != null ? "the scout" : "nobody")}, zombie {(walker != null && walker.currentTarget != null ? "the scout" : "nobody")}";
            ClearStatuses(afflictions);
            Protect(false, sky: true);
            bool hit = false, fell = false, noticed = false, cursed = false, ate = false;
            string who = "";
            clock.timeOfDay = 20.5f;
            Forwarded safe = new Forwarded();
            // (As soon as they are held: until then a sting is a sting.)
            local.statusesLocked = true;
            yield return Forward(true, 50, safe, () =>
            {
                if (safe.Frames == 1)
                {
                    local.statusesLocked = false;
                    ClearStatuses(afflictions);
                }
                if (safe.Frames == 20)
                {
                    hit |= afflictions.AddStatus(Status.Injury, 0.3f) | afflictions.AddStatus(Status.Poison, 0.3f) | afflictions.AddStatus(Status.Cold, 0.3f, fromRPC: true);
                    afflictions.AddPetrify(10);
                    local.Fall(3f);
                    local.photonView.RPC(nameof(Character.RPCA_Fall), RpcTarget.All, 3f);
                }
                if (safe.Frames == 24)
                {
                    cursed = afflictions.AddStatus(Status.Curse, 0.05f);
                    FastForwardHold.FromWithin(afflictions, Status.Poison, 0.05f, "test");
                    ate = Has(Status.Poison) > 4f;
                }
                fell |= local.data.fallSeconds > 0f || local.data.currentRagdollControll < 0.9f;
                if (safe.Frames > 2)
                {
                    bool now = bees.currentAggroCharacter == local || mob.targetChar == local || (walker != null && walker.currentTarget == local);
                    who = now && !noticed ? $"frame {safe.Frames}: bees {bees.currentAggroCharacter == local}, scorpion {mob.targetChar == local}, zombie {walker != null && walker.currentTarget == local}" : who;
                    noticed |= now;
                }
            });
            Info("with bees, a scorpion and a zombie by the fire", safe + "; " + before);
            Check("nothing around the scout harms them, knocks them down or comes for them, and the night makes nobody cold", safe.Began && !hit && !fell && !noticed && Has(Status.Injury) == 0f && Has(Status.Cold) == 0f && Has(Status.Petrify) == 0f,
                $"{All()}; hit {hit}, fell {fell}, noticed {noticed} {who}");
            Check("a curse still comes, and what they have eaten still works", cursed && ate && Has(Status.Curse) > 4f, $"curse {cursed} {Has(Status.Curse):0.0}, eaten {ate}");
            Protect(true);
            bool again = false;
            for (float until = Time.time + 8f; Time.time < until && !again;)
            {
                again = bees.currentAggroCharacter == local || mob.targetChar == local;
                yield return null;
            }
            Check("afterwards the creatures notice them again", again, $"bees {bees.currentAggroCharacter == local}, scorpion {mob.targetChar == local}");
            Remove(made);
            made.Clear();
            yield return new WaitForSeconds(0.5f);

            // ---- Nobody passes out by it: it ends before.
            local.data.fallSeconds = 0f;
            yield return UntilUp(local);
            yield return WarpOnto(ffFire.transform.position + Vector3.ProjectOnPlane(local.Center - ffFire.transform.position, Vector3.up).normalized * 3.5f);
            yield return new WaitForSeconds(1f);
            clock.timeOfDay = 6f;
            ClearStatuses(afflictions);
            Protect(false, sky: true);
            afflictions.SetStatus(Status.Injury, 0.75f);
            Forwarded near = new Forwarded();
            bool down = false;
            yield return Forward(false, 90, near, () =>
            {
                if (near.Frames > 5 && near.Frames % 4 == 0)
                {
                    FastForwardHold.FromWithin(afflictions, Status.Poison, 0.025f, "test");
                }
                down |= local.data.passedOut || local.data.fullyPassedOut;
            });
            float bar = afflictions.statusSum;
            Protect(true);
            ClearStatuses(afflictions);
            yield return new WaitForSeconds(0.5f);
            Check("somebody about to pass out: it ends at once, they stay up and are told", near.Began && !down && bar < 0.99f && bar >= 0.95f && near.To < 23f && Notice.Last == "Someone is about to pass out!" && BodyFree(local),
                $"the bar at {bar * 100f:0.0}, out cold {down}, '{Notice.Last}'; {near}");

            // ---- Somebody who does not stand.
            Forwarded air = new Forwarded();
            yield return WarpOnto(local.Center + Vector3.up * 60f);
            air.Said = "";
            bool sent = FastForward.Request(ffFire, false, 50);
            Info("60 units above the fire", $"asked {sent}, '{Notice.Last}'");
            yield return ToAFire(Segment.Tropics);
        }
        finally
        {
            FastForward.GiveBack();
            Protect(true);
            ClearStatuses(afflictions);
            calm();
            Remove(made);
        }
    }

    /// <summary>Ascent 18 in the Alps: the night begins at 17:00 and ends at 9:00 there.</summary>
    private IEnumerator FastForwardAlps()
    {
        yield return ToAFire(Segment.Alpine);
        if (ffFire == null)
        {
            yield break;
        }
        DayNightManager clock = DayNightManager.instance;
        CharacterAfflictions afflictions = Afflictions;
        Action calm = CalmForMeasuring();
        try
        {
            (float day, float night) = FastForward.Begins;
            bool longNights = Map.InAlpine && Rules.Enabled(Lvl.ExtremeWeather);
            Check("the Alps' day and night, as they are there", longNights ? day == 9f && night == 17f : day == 5f && night == 21f, $"the {Map.CurrentPlace}, ascent {Ascents._currentAscent}: day from {day}, night from {night}");
            Check("what the slider stands for there", !longNights || (HoursApart(FastForward.TimeAt(true, 50), 1f) < 0.01f && HoursApart(FastForward.TimeAt(true, 99), 8.84f) < 0.01f && HoursApart(FastForward.TimeAt(false, 50), 13f) < 0.01f),
                string.Join(", ", new[] { 0, 50, 99 }.Select(p => $"night {p}% {FastForward.TimeAt(true, p):0.00} h, day {p}% {FastForward.TimeAt(false, p):0.00} h")));
            clock.timeOfDay = 12f;
            Protect(false, sky: true);
            ClearStatuses(afflictions);
            float coldest = 0f;
            bool dark = false;
            foreach ((bool toNight, int percent, string name) in new[] { (true, 0, "dusk"), (true, 50, "midnight"), (true, 99, "the night's end"), (false, 0, "morning"), (false, 50, "noon") })
            {
                Forwarded log = new Forwarded();
                yield return Forward(toNight, percent, log, () =>
                {
                    coldest = Mathf.Max(coldest, afflictions.GetCurrentStatus(Status.Cold));
                    dark |= Ascents.isNightCold;
                });
                float came = clock.timeOfDay;
                Info("the Alps, on to " + name, log + $"; the sun {clock.sun.intensity:0.00}, dark quarter {A18_AlpineNights.DarkQuarterNow(clock)}");
                Screenshot("ffalps-" + name.Replace(' ', '-').Replace("'", ""));
                yield return new WaitForSeconds(0.5f);
                Check("the Alps, on to " + name, log.Began && HoursApart(came, FastForward.TimeAt(toNight, percent)) < 0.1f, $"{came:0.00} h, asked for {FastForward.TimeAt(toNight, percent):0.00} h");
            }
            Check("nobody freezes while a night is fast-forwarded, and it is as cold as ever afterwards", coldest == 0f && !dark && Ascents.isNightCold, $"cold {coldest * 100f:0.0}, cold nights meanwhile {dark}, now {Ascents.isNightCold}");
        }
        finally
        {
            FastForward.GiveBack();
            Protect(true);
            ClearStatuses(afflictions);
            calm();
        }
    }

    /// <summary>With another player: this game the host's, then a guest's.</summary>
    private IEnumerator FastForwardGuests()
    {
        yield return ToAFire(Segment.Tropics);
        if (ffFire == null)
        {
            yield break;
        }
        Character local = Local;
        DayNightManager clock = DayNightManager.instance;
        StandIn stand = new StandIn();
        Action calm = CalmForMeasuring();
        string Key9() => PhotonNetwork.CurrentRoom.CustomProperties["UA.ff"] is object[] v ? $"number {v[1]}, stage {v[2]}, ahead {v[8]:0.0}" : "nothing";
        bool others = false;
        try
        {
            OtherHost.Visit();
            others = true;
            Vector3 side = Vector3.Cross(Vector3.up, Vector3.ProjectOnPlane(local.Center - ffFire.transform.position, Vector3.up).normalized);
            Vector3 theirs = local.Center + side * 1.6f, far = local.Center + Vector3.ProjectOnPlane(local.Center - ffFire.transform.position, Vector3.up).normalized * 14f;
            Character second = OtherHost.Brings("Character", far, 1)?.GetComponent<Character>();
            global::Player slots = OtherHost.Brings("Player", Vector3.zero, 101)?.GetComponent<global::Player>();
            yield return new WaitForSeconds(0.6f);
            if (second == null || slots == null || second.player != slots || second.IsLocal)
            {
                Fail("a second player with a scout and slots of their own", $"scout {second != null}, slots {slots != null}");
                yield break;
            }
            stand.Scout = second;
            stand.Put(far);
            clock.timeOfDay = 8f;
            Forwarded log = new Forwarded();
            yield return Forward(false, 40, log);
            string said = Notice.Last;
            Check("somebody is not near the fire: nothing happens, and it says who and how far off they are", !log.Began && !FastForward.On && said.StartsWith("Everyone has to be near the campfire!\n") && said.EndsWith("m"),
                $"began {log.Began}, '{said.Replace('\n', '/')}'");

            // They come near, but without the mod, or with an old one.
            stand.Put(theirs);
            yield return new WaitForSeconds(0.3f);
            Photon.Realtime.Player they = PhotonNetwork.CurrentRoom.GetPlayer(OtherHost.Actor);
            List<string> unequal = new List<string>();
            foreach (string has in new[] { null, "1.7.4" })
            {
                they.CustomProperties[BoardingPassUi.VersionKey] = has;
                log = new Forwarded();
                yield return Forward(false, 40, log);
                unequal.Add($"{has ?? "none"}: began {log.Began}, '{Notice.Last.Replace('\n', '/')}'");
            }
            they.CustomProperties[BoardingPassUi.VersionKey] = UltimateAscent.Plugin.Version;
            Check("a player without the mod, or with another version of it: nothing happens, and it says who", unequal.All(u => u.EndsWith($"began False, 'Everyone needs Ultimate Ascent {UltimateAscent.Plugin.Version} for this!/Bing Bong'")), string.Join("; ", unequal));

            // And as it should be; they ask for it themselves.
            stand.Put(theirs);
            second.data.isGrounded = true;
            yield return new WaitForSeconds(0.3f);
            void Stands()
            {
                // (Their own game says so of them; this one only shows them.)
                second.data.isGrounded = true;
                second.data.groundedFor = 1f;
                second.data.avarageVelocity = Vector3.zero;
                second.data.currentRagdollControll = 1f;
                second.data.fallSeconds = 0f;
            }
            Info("the other scout", $"{Vector3.Distance(second.Center, ffFire.transform.position):0.0} units off, grounded {second.data.isGrounded}, since {second.data.groundedFor:0.0}, speed {second.data.avarageVelocity.magnitude:0.00}, control {second.data.currentRagdollControll:0.0}");
            log = new Forwarded();
            bool bothHeld = true, freed;
            float slowest = float.MaxValue, full = 0f, theirRan = 0f;
            int lagFrom = 60, lagTo = 140;
            yield return Forward(false, 50, log, () =>
            {
                bothHeld &= FastForwardHold.Hidden(second) && FastForwardHold.Hidden(local);
                // Their game tells how far it is: with this one at first, then it falls behind, then it has caught up.
                theirRan = log.Frames < lagFrom || log.Frames > lagTo ? FastForward.Ran : theirRan;
                if (log.Frames % 6 == 0)
                {
                    OtherHost.Says(OtherHost.Actor, "ff-at", FastForward.state.number, theirRan, PhotonNetwork.Time);
                }
                if (log.Frames > 20 && log.Frames < lagFrom)
                {
                    full = Mathf.Max(full, FastForward.Speed);
                }
                if (log.Frames > lagFrom + 20 && log.Frames < lagTo)
                {
                    slowest = Mathf.Min(slowest, FastForward.Speed);
                }
            }, () =>
            {
                StartCoroutine(Keeps());
                OtherHost.Says(OtherHost.Actor, "ff-ask", ffFire.view.ViewID, false, 50);
                return true;
            });
            IEnumerator Keeps()
            {
                for (float until = Time.realtimeSinceStartup + 3f; Time.realtimeSinceStartup < until && !FastForward.Running;)
                {
                    Stands();
                    yield return null;
                }
            }
            freed = !FastForwardHold.Any && BodyFree(local);
            Info("a guest asks for it", log.ToString());
            Check("a guest asks for it: both scouts are held, the host waits for whoever falls behind, and both are free afterwards", log.Began && bothHeld && freed && full >= 19f && slowest < 8f && HoursApart(clock.timeOfDay, 13f) < 0.1f,
                $"began {log.Began}, both held {bothHeld}, free {freed}; {full:0} times with them, {slowest:0} times while they lag; {clock.timeOfDay:0.00} h; the room's {Key9()}");

            // The guest leaves in the middle: it goes on. Somebody joins: it ends.
            stand.Put(theirs);
            yield return new WaitForSeconds(0.3f);
            log = new Forwarded();
            bool went = false, without = false;
            yield return Forward(false, 80, log, () =>
            {
                if (log.Frames == 40)
                {
                    OtherHost.Leaves();
                    went = true;
                }
                without |= went && log.Frames > 60;
            }, () =>
            {
                StartCoroutine(Keeps());
                return FastForward.Request(ffFire, false, 80);
            });
            others = false;
            Check("a guest who leaves does not end it", log.Began && without && HoursApart(clock.timeOfDay, FastForward.TimeAt(false, 80)) < 0.1f && !FastForwardHold.Any, $"went {went}, on without them {without}, {clock.timeOfDay:0.00} h; {log}");
            yield return new WaitForSeconds(0.5f);
            stand.Scout = null;

            log = new Forwarded();
            Character late = null;
            yield return Forward(true, 60, log, () =>
            {
                if (log.Frames == 40)
                {
                    OtherHost.Visit();
                    others = true;
                    late = OtherHost.Brings("Character", theirs, 201)?.GetComponent<Character>();
                    OtherHost.Brings("Player", Vector3.zero, 301);
                }
            });
            Check("somebody joins in the middle: it ends, and everybody can move", log.Began && late != null && log.Frames < 120 && !FastForward.On && Time.timeScale == GameUtils.GetTimeScale() && BodyFree(local), $"{late != null}; {log}");
            yield return new WaitForSeconds(0.5f);

            // ---- The other way round: they are the host, this game a guest's.
            if (late != null)
            {
                stand.Scout = late;
                stand.Put(theirs);
            }
            OtherHost.Enter();
            yield return null;
            Hashtable room = PhotonNetwork.CurrentRoom.CustomProperties;
            clock.timeOfDay = 8f;
            bool toThem = false;
            string content = "";
            HarmonyLib.Harmony listens = new HarmonyLib.Harmony("UltimateAscent.SmokeTest.ff");
            listens.Patch(HarmonyLib.AccessTools.Method(typeof(PhotonNetwork), nameof(PhotonNetwork.RaiseEvent)), new HarmonyLib.HarmonyMethod(typeof(Runner), nameof(HeardEvent)));
            // (Offline the game takes itself for the room's host, whoever is.)
            listens.Patch(HarmonyLib.AccessTools.PropertyGetter(typeof(PhotonNetwork), nameof(PhotonNetwork.MasterClient)), postfix: new HarmonyLib.HarmonyMethod(typeof(Runner), nameof(TheirHost)));
            heardEvents.Clear();
            bool asks = FastForward.Request(ffFire, false, 70);
            content = string.Join(" ", heardEvents);
            toThem = heardEvents.Any(e => e.StartsWith("ff-ask"));
            int number = (room["UA.ff"] as object[])?[1] is int had ? had + 1 : 1;
            float until70 = FastForward.TimeAt(false, 70), hours = until70 - 8f;
            void Says(int stage, float most, double ahead) => room["UA.ff"] = new object[] { Net.RunKey, number, stage, ffFire.view.ViewID, false, 70, until70, most, ahead };
            double aheadWas = Net.Ahead;
            Says(0, 0f, aheadWas);
            yield return null;
            yield return null;
            bool bound = FastForward.On && !FastForward.Running && !local.CanDoInput();
            yield return new WaitForSecondsRealtime(0.5f);
            Says(1, hours, aheadWas);
            // Their world: six times as fast, with a second in which it nearly stands still.
            float ran = 0f, real = Time.realtimeSinceStartup, last = real, apart = 0f, told = 0f, worst = 0f;
            bool heldToo = true;
            int frames = 0;
            while (Time.realtimeSinceStartup - real < 9f)
            {
                yield return null;
                frames++;
                float now = Time.realtimeSinceStartup, since = now - real;
                ran += (now - last) * (since > 4f && since < 5f ? 1f : 6f);
                last = now;
                if (now - told > 0.2f)
                {
                    told = now;
                    OtherHost.Lives();
                    OtherHost.Says(OtherHost.Actor, "ff-at", number, ran, PhotonNetwork.Time);
                }
                if (since > 2.5f)
                {
                    apart = FastForward.Ran - ran;
                    worst = Mathf.Max(worst, Mathf.Abs(apart));
                }
                heldToo &= frames < 3 || (FastForward.Running && FastForwardHold.Hidden(local) && !BodyFree(local));
            }
            float came = FastForward.Ran;
            double ahead = aheadWas + 47.5;
            Says(2, hours, ahead);
            yield return null;
            yield return null;
            bool over = !FastForward.On && !FastForwardHold.Any && BodyFree(local) && Time.timeScale == GameUtils.GetTimeScale() && Math.Abs(Net.Ahead - ahead) < 0.001;
            Check("as a guest: the button asks the host", asks && toThem, $"sent: {content}");
            Check("as a guest: held as soon as the host says so, the world as fast as the host's all the time, and free when it is over", bound && heldToo && over && worst < 3f && ran > 40f,
                $"hands off {bound}, held {heldToo}; the host's world {ran:0.0} s, this one's {came:0.0} s, never more than {worst:0.0} s apart; over {over}, the shared clock ahead by {Net.Ahead:0.0} s (the host's {ahead:0.0})");

            // The host goes away in the middle: this game is the host now and ends it.
            number++;
            Says(0, 0f, ahead);
            yield return null;
            yield return null;
            Says(1, hours, ahead);
            yield return new WaitForSecondsRealtime(1f);
            bool running = FastForward.Running;
            OtherHost.Leaves();
            others = false;
            yield return null;
            yield return null;
            yield return null;
            Check("the host leaves in the middle: it ends for everybody", running && !FastForward.On && BodyFree(local) && Time.timeScale == GameUtils.GetTimeScale(), $"ran {running}, over {!FastForward.On}; the room's {Key9()}");
            listens.UnpatchSelf();
            stand.Scout = null;
            yield return new WaitForSeconds(0.5f);
            yield return GetsAbout("after all that");
        }
        finally
        {
            FastForward.GiveBack();
            if (others)
            {
                OtherHost.Remove();
            }
            stand.Remove();
            calm();
        }
    }

    private static readonly List<string> heardEvents = new List<string>();

    private static void PlayedSound(SFX_Instance SFX, SFX_Player.SoundEffectHandle __result)
    {
        if (__result != null)
        {
            HeardSound(SFX);
        }
    }

    private static void TheirHost(ref Photon.Realtime.Player __result) => __result = PhotonNetwork.CurrentRoom.GetPlayer(PhotonNetwork.CurrentRoom.MasterClientId);

    private static void HeardEvent(byte eventCode, object eventContent)
    {
        if (eventCode == Net.EventCode && eventContent is object[] content)
        {
            heardEvents.Add(string.Join(",", content));
        }
    }

    /// <summary>What lies about with nothing under it any more: fallen through the ground.</summary>
    private static List<string> Fallen() => Item.ALL_ITEMS.Where(i => i != null && i.itemState == ItemState.Ground && i.rig != null && !i.rig.isKinematic
        && !Physics.Raycast(i.transform.position + Vector3.up * 2f, Vector3.down, 80f, HelperFunctions.AllPhysicalExceptCharacter, QueryTriggerInteraction.Ignore)).Select(i => $"{i.name} at {i.transform.position:0}").ToList();

    /// <summary>"-Only ffarrival" (from the beach on): a campfire has just been lit and somebody fast-forwards at once; the fog already on its way; the lava that begins to rise.</summary>
    private IEnumerator FastForwardArrival()
    {
        MapHandler map = Singleton<MapHandler>.Instance;
        OrbFogHandler fog = Singleton<OrbFogHandler>.Instance;
        DayNightManager clock = DayNightManager.instance;
        Character local = Local;
        try
        {
            Info("the fog's ways", string.Join(" | ", fog.origins.Select((o, i) => $"{i} {o.name}: round {o.transform.position:0}, {o.size:0} wide, off {o.disableFog}")) + "; the campfires: "
                + string.Join(" | ", map.segments.Where(s => s.segmentCampfire != null).Select(s => $"{s.segmentCampfire.transform.parent?.name} {s.segmentCampfire.GetComponentInChildren<Campfire>(true)?.transform.position:0}")));
            Campfire fire = map.segments[0].segmentCampfire.GetComponentInChildren<Campfire>(true);
            Protect(true);
            yield return WarpOnto(fire.transform.position + Vector3.back * 1.6f + Vector3.up * 1.2f);
            yield return new WaitForSeconds(2f);
            clock.timeOfDay = 19f;
            ffFire = fire;
            Info("before the fire is lit", $"here {map.GetCurrentSegment()}, lit {fire.Lit}, arriving {FastForward.Arriving(fire)}, the fog round {Vector3.Distance(fog.sphere.fogPoint, fire.transform.position):0} units off, {fog.currentSize:0} wide, moving {fog.isMoving}, there {fog.sphere.ENABLE:0.00}");
            float lit = Time.realtimeSinceStartup;
            fire.Interact_CastFinished(local);
            yield return null;
            yield return null;
            bool arriving = FastForward.Arriving(fire);
            float there = -1f, ran = -1f;
            bool early = false;
            Forwarded log = new Forwarded();
            IEnumerator Watches()
            {
                for (float until = Time.realtimeSinceStartup + 45f; Time.realtimeSinceStartup < until && ran < 0f;)
                {
                    if (there < 0f && !FastForward.Arriving(fire))
                    {
                        there = Time.realtimeSinceStartup - lit;
                    }
                    if (Time.timeScale > 1.5f)
                    {
                        ran = Time.realtimeSinceStartup - lit;
                        early = FastForward.Arriving(fire) || !map.segments[1].segmentParent.activeInHierarchy;
                    }
                    yield return null;
                }
            }
            StartCoroutine(Watches());
            bool held = false;
            yield return Forward(true, 37, log, () => held |= FastForwardHold.Hidden(local), () =>
            {
                bool asked = FastForward.Request(fire, true, 37);
                held = false;
                return asked;
            });
            Info("fast-forwarded as soon as the fire burned", log.ToString());
            Check("at a fire that has just been lit it waits until the next part of the map is there, and then runs", log.Began && arriving && !early && there > 0f && ran >= there && ran < 30f && HoursApart(clock.timeOfDay, FastForward.TimeAt(true, 37)) < 0.1f,
                $"arriving {arriving}; the next part there after {there:0.0} s, the world fast after {ran:0.0} s (too early {early}); {clock.timeOfDay:0.00} h");
            yield return new WaitForSeconds(3f);
            List<string> fallen = Fallen();
            Check("nothing of the new part has fallen through the ground", fallen.Count == 0 && Item.ALL_ITEMS.Count > 20, $"{Item.ALL_ITEMS.Count} things; fallen: {string.Join(", ", fallen.Take(8))}");
            Check("the fog waits at the new part's beginning, as it does while scouts rest", !fog.isMoving && !fog.hasArrived && fog.currentID == 1 && Mathf.Abs(fog.currentSize - fog.origins[1].size) < 1f,
                $"fog {fog.currentID}, {fog.currentSize:0} wide of {fog.origins[1].size:0}, moving {fog.isMoving}, arrived {fog.hasArrived}, has waited {fog.currentWaitTime:0.0} s");

            // ---- The fog on its way already.
            float off = Vector3.Distance(fog.sphere.fogPoint, fire.transform.position);
            fog.StartMovingRPC();
            fog.currentSize = off + 12f + 25f + 20f;
            float speed = fog.speed;
            clock.timeOfDay = 6f;
            Forwarded with = new Forwarded();
            bool inFog = false;
            yield return Forward(false, 90, with, () => inFog |= local.data.isInFog);
            string said = Notice.Last;
            float gap = fog.currentSize - off;
            Info("with the fog on its way", $"{with}; the fire {off:0} units from where the fog ends, the fog at {fog.currentSize:0}, its pace {speed:0.00}");
            Check("with the fog on its way it ends before the fog is at the fire", with.Began && said == "The fog is too close!" && !inFog && gap > 30f && gap < 38f && BodyFree(local), $"'{said}', the fog {gap:0} units from the fire, in the fog {inFog}");
            Forwarded no = new Forwarded();
            yield return Forward(false, 90, no);
            Check("and it does not begin again there", !no.Began && no.Said == "The fog is too close!", $"began {no.Began}, '{no.Said}'");
            fog.isMoving = false;
            fog.hasArrived = false;
            fog.SetFogOrigin(1);
        }
        finally
        {
            FastForward.GiveBack();
        }
    }

    /// <summary>"-Only ffkiln" (from ascent 9, a map with the Kiln): the lava begins to rise while time is fast-forwarded at the Kiln's foot.</summary>
    private IEnumerator FastForwardKiln()
    {
        Character local = Local;
        Protect(true);
        try
        {
            MapHandler.JumpToSegment(Segment.TheKiln);
            yield return new WaitForSeconds(6f);
            Campfire last = LitFire(local.Center);
            LavaRising lava = LavaRising.ALL_LAVA.FirstOrDefault(l => l != null && l.requiredSegment == Segment.TheKiln);
            if (last == null || lava == null)
            {
                Info("the Kiln's lava is skipped", $"fire {last != null}, lava {lava != null}, here {Map.CurrentPlace}");
                yield break;
            }
            yield return WarpOnto(last.transform.position + Vector3.ProjectOnPlane(local.Center - last.transform.position, Vector3.up).normalized * 3.5f);
            yield return new WaitForSeconds(1f);
            ffFire = last;
            Forwarded kiln = new Forwarded();
            string state = $"started {lava.started}, waited {lava.secondsWaitedToStart:0.0} of {lava.initialWaitTime:0} s";
            yield return Forward(false, 90, kiln);
            Info("at the foot of the Kiln", $"{kiln}; before: {state}; after: started {lava.started}, risen for {lava.timeTraveled:0.0} s of {lava.travelTime:0}; '{Notice.Last}'");
            Check("it ends as the lava begins to rise", lava.started && !FastForward.On && Notice.Last == LocalizedText.GetText("THELAVARISES") && lava.timeTraveled < 2f && BodyFree(local), $"risen for {lava.timeTraveled:0.0} s, '{Notice.Last}'");
        }
        finally
        {
            FastForward.GiveBack();
        }
    }

    /// <summary>Which weather there is now, and how often each has come in this climb.</summary>
    private static string WeatherNow()
    {
        WeatherRotation.State turns = Turns();
        return string.Join(", ", TurnNames.Select((name, i) => $"{name} {turns.times[i]}{(turns.lasts[i] > 0f && Net.Since(turns.began[i]) < turns.lasts[i] ? " (now)" : "")}"));
    }

    /// <summary>Ascent 25: what goes by the clock all games share has gone on as fast as the rest, and goes on from there.</summary>
    private IEnumerator FastForwardWeather()
    {
        yield return ToAFire(Segment.Tropics);
        if (ffFire == null)
        {
            yield break;
        }
        CharacterAfflictions afflictions = Afflictions;
        afflictions.RemoveAllThorns();
        ClearStatuses(afflictions);
        Protect(false, sky: true);
        TurnsGoOn();
        HeldWeather.Hold(false);
        Dictionary<Status, float> worst = CareStatuses.Concat(new[] { Status.Thorns, Status.Arrow }).Distinct().ToDictionary(s => s, _ => 0f);
        try
        {
            double before = Net.Clock;
            float world = Time.time;
            string was = WeatherNow();
            HashSet<string> seen = new HashSet<string>();
            int changes = 0;
            string last = was;
            Forwarded log = new Forwarded();
            (bool night, int percent) = InAbout(400f);
            yield return Forward(night, percent, log, () =>
            {
                string now = WeatherNow();
                if (now != last)
                {
                    last = now;
                    changes++;
                }
                if (log.Frames == 1)
                {
                    // (From here on they are held: until then a gust is a gust.)
                    afflictions.RemoveAllThorns();
                    ClearStatuses(afflictions);
                }
                else if (log.Frames > 2)
                {
                    foreach (Status type in worst.Keys.ToList())
                    {
                        worst[type] = Mathf.Max(worst[type], afflictions.GetCurrentStatus(type));
                    }
                }
            });
            Protect(true);
            Check("nothing of ascent 25's weather harms them meanwhile", log.Began && log.World > 300f && worst.All(w => w.Value == 0f), $"{log.World:0} s; the most of each: {string.Join(", ", worst.Select(w => $"{w.Key} {w.Value * 100f:0.0}"))}; it ended with '{Notice.Last}'");
            double clock = Net.Clock - before;
            float passed = Time.time - world;
            Info("ascent 25's weather meanwhile", $"{log}; it changed {changes} times; before: {was}; after: {WeatherNow()}");
            Check("the clock the weather goes by has gone on with the world", log.Began && Math.Abs(clock - passed) < 2.0, $"{clock:0.0} s on that clock, {passed:0.0} s in the world");
            // And afterwards: things still come and go by themselves.
            int later = 0;
            last = WeatherNow();
            float since = Time.time;
            for (float until = Time.time + 75f; Time.time < until && later < 2;)
            {
                string now = WeatherNow();
                if (now != last)
                {
                    last = now;
                    later++;
                }
                if (Time.frameCount % 40 == 0 && afflictions.thornData.stuckThornIndices.Count > 0)
                {
                    afflictions.RemoveAllThorns();
                }
                yield return null;
            }
            // (In its Apocalypse True Final Ascent has the say: none of ours while its own runs, nor while the scouts rest by a fire.)
            Check("the weather goes on afterwards", later >= 1 || UltimateAscent.Compat.Tfa.ApocalypseActive, $"changed {later} times in {Time.time - since:0} s: {WeatherNow()}{(UltimateAscent.Compat.Tfa.ApocalypseActive ? " (TFA's Apocalypse)" : "")}");
            HeldWeather.Hold(true);
            yield return new WaitForSeconds(4f);
            afflictions.RemoveAllThorns();
            ClearStatuses(afflictions);
            yield return UntilUp(Local);
            yield return GetsAbout("in ascent 25's weather");
        }
        finally
        {
            FastForward.GiveBack();
            Protect(true);
            afflictions.RemoveAllThorns();
            HeldWeather.Hold(true);
        }
    }
}
