using System;
using System.Collections;
using System.Linq;
using Photon.Pun;
using UltimateAscent.Features;
using UltimateAscent.Features.Fixes;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UI;

namespace UltimateAscent.SmokeTest;

/// <summary>Time is not fast-forwarded while the Scoutmaster is after anybody (the user, 2027-01-02; ffhunt, only when asked, every ascent).</summary>
internal sealed partial class Runner
{
    /// <summary>
    /// At a lit campfire. He is after this scout: T and the panel's button only say so. He is after a second player's scout: neither this player gets it nor that one, who asks this
    /// game as their host. He is sent after somebody while the scouts still come to rest, then in the middle of it: it ends. And his hunt ends by itself: it runs as ever, and he
    /// takes up nobody meanwhile.
    /// </summary>
    private IEnumerator FastForwardHunted()
    {
        const string Chasing = "The Scoutmaster is chasing someone!";
        yield return ToAFire(Segment.Tropics);
        if (ffFire == null)
        {
            yield break;
        }
        if (!Scoutmaster.GetPrimaryScoutmaster(out Scoutmaster him) || him.preventSpawning)
        {
            Fail("the Scoutmaster is there", "none, or he is switched off");
            yield break;
        }
        Character local = Local;
        DayNightManager clock = DayNightManager.instance;
        LocalizedText.Language language = LocalizedText.CURRENT_LANGUAGE;
        Key key = KeyOf(OwnKeys.FastForward);
        float wasAt = clock.timeOfDay;
        StandIn stand = new StandIn();
        bool others = false, hides = true, cares = true;
        HarmonyLib.Harmony listens = null;
        Action calm = CalmForMeasuring();
        IEnumerator Care()
        {
            while (cares)
            {
                if (hides)
                {
                    // He stays where he hides: only whom he is after counts here.
                    him.chillForSeconds = 1f;
                    him.tpCounter = 0f;
                }
                if (stand.Scout != null)
                {
                    stand.Stay();
                    // (Their own game says so of them; this one only shows them.)
                    CharacterData theirs = stand.Scout.data;
                    theirs.isGrounded = true;
                    theirs.groundedFor = theirs.currentRagdollControll = 1f;
                    theirs.avarageVelocity = Vector3.zero;
                    theirs.fallSeconds = 0f;
                }
                yield return null;
            }
        }
        bool Free() => !FastForward.On && !FastForwardHold.Any && BodyFree(local) && Time.timeScale == GameUtils.GetTimeScale();
        void Done()
        {
            ScoutmasterFixes.GiveUp(him);
            A11_RuleZero.Reset();
        }
        try
        {
            StartCoroutine(Care());
            clock.timeOfDay = 8f;
            yield return LookFor(20, ffFire.transform.position + Vector3.up * 0.4f);

            // With the key and the mouse, as a player does it.
            him.SetCurrentTarget(local, 70f);
            yield return new WaitForSeconds(0.3f);
            bool hunted = him.currentTarget == local && him.targetForced;
            yield return Tap(key);
            yield return new WaitForSeconds(0.3f);
            bool open = FastForwardPanel.Open, began = false;
            Button moon = FastForwardPanel.Parts.moon, go = FastForwardPanel.Parts.go;
            yield return ClickWithTheMouse(moon);
            FastForwardPanel.Parts.slider.value = 37f;
            (bool night, int percent) chosen = FastForwardPanel.Choice;
            Notice.Show("-", "-");
            yield return ClickWithTheMouse(go);
            for (float until = Time.realtimeSinceStartup + 1.5f; Time.realtimeSinceStartup < until;)
            {
                began |= FastForward.On;
                yield return null;
            }
            string said = Notice.Last;
            Screenshot("ffhunt-refused");
            yield return new WaitForSeconds(0.4f);
            Check("the Scoutmaster is after the scout: T opens the panel, but its button only says so, and nothing happens", hunted && open && chosen == (true, 37) && !began && !FastForwardPanel.Open && said == Chasing
                && him.currentTarget == local && HoursApart(clock.timeOfDay, 8f) < 0.3f, $"hunted {hunted}, open {open}, chosen {chosen}, began {began}, '{said}', still after them {him.currentTarget == local}, {clock.timeOfDay:0.00} h");
            LocalizedText.CURRENT_LANGUAGE = LocalizedText.Language.Russian;
            bool asked = FastForward.Request(ffFire, true, 37);
            said = Notice.Last;
            LocalizedText.CURRENT_LANGUAGE = language;
            Check("in Russian", !asked && said == "Вожатый скаутов за кем-то гонится!", $"'{said}'");

            // A second player's scout.
            Done();
            OtherHost.Visit();
            others = true;
            Vector3 beside = local.Center + Vector3.Cross(Vector3.up, Vector3.ProjectOnPlane(local.Center - ffFire.transform.position, Vector3.up).normalized) * 1.6f;
            Character second = OtherHost.Brings("Character", beside, 1)?.GetComponent<Character>();
            global::Player slots = OtherHost.Brings("Player", Vector3.zero, 101)?.GetComponent<global::Player>();
            yield return new WaitForSeconds(0.6f);
            if (second == null || slots == null || second.player != slots || second.IsLocal)
            {
                Fail("a second player with a scout and slots of their own", $"scout {second != null}, slots {slots != null}");
                yield break;
            }
            stand.Put(beside, second);
            yield return new WaitForSeconds(0.5f);
            him.SetCurrentTarget(second, 70f);
            yield return new WaitForSeconds(0.3f);
            hunted = him.currentTarget == second;
            Forwarded log = new Forwarded();
            yield return Forward(true, 37, log);
            listens = new HarmonyLib.Harmony("UltimateAscent.SmokeTest.ffhunt");
            listens.Patch(HarmonyLib.AccessTools.Method(typeof(PhotonNetwork), nameof(PhotonNetwork.RaiseEvent)), new HarmonyLib.HarmonyMethod(typeof(Runner), nameof(HeardEvent)));
            heardEvents.Clear();
            began = false;
            OtherHost.Says(OtherHost.Actor, "ff-ask", ffFire.view.ViewID, true, 37);
            for (float until = Time.realtimeSinceStartup + 1f; Time.realtimeSinceStartup < until;)
            {
                began |= FastForward.On;
                yield return null;
            }
            string answer = heardEvents.FirstOrDefault(e => e.StartsWith("ff-")) ?? "nothing";
            Check("he is after another player's scout: neither this player gets it nor that one, and both are told why", hunted && !log.Began && log.Said == Chasing && !began
                && answer == $"ff-no,{(int)FastForward.Why.Hunt},{ffFire.view.ViewID}", $"hunted {hunted}; this player: began {log.Began}, '{log.Said}'; the other one: began {began}, answered {answer}");

            // He is sent after somebody while they still come to rest.
            Done();
            yield return new WaitForSeconds(0.3f);
            log = new Forwarded();
            asked = false;
            Notice.Show("-", "-");
            yield return Forward(true, 37, log, null, () =>
            {
                asked = FastForward.Request(ffFire, true, 37);
                him.SetCurrentTarget(second, 70f);
                return asked;
            });
            Check("he is sent after somebody while the scouts come to rest: it does not begin, and says why", asked && !log.Began && log.Said == Chasing && Free(), $"asked {asked}, began {log.Began}, '{log.Said}', free {Free()}");

            // ...and in the middle of it (as some of True Final Ascent's weathers do).
            Done();
            yield return new WaitForSeconds(0.3f);
            log = new Forwarded();
            float sent = -1f;
            yield return Forward(true, 60, log, () =>
            {
                if (sent < 0f && log.Frames > 40)
                {
                    sent = clock.timeOfDay;
                    him.view.RPC("RPCA_SetCurrentTarget", RpcTarget.All, local.photonView.ViewID, 70f);
                }
            });
            yield return new WaitForSeconds(0.3f);
            Check("he is sent after somebody in the middle of it: it ends at once, everybody is free and told why, and he is still after them", log.Began && sent > 0f && Free() && log.Said == Chasing && him.currentTarget == local
                && HoursApart(log.To, sent) < 0.6f && HoursApart(log.To, FastForward.TimeAt(true, 60)) > 2f, $"'{log.Said}', sent at {sent:0.00} h, free {Free()}, still after them {him.currentTarget == local}; {log}");

            // His hunt ends by itself.
            Done();
            him.SetCurrentTarget(local, 2.5f);
            hides = false;
            him.chillForSeconds = him.tpCounter = 0f;
            bool refused = !FastForward.Request(ffFire, true, 37);
            float since = Time.time;
            for (float until = Time.time + 10f; Time.time < until && him.currentTarget != null;)
            {
                yield return null;
            }
            float lasted = Time.time - since;
            hides = true;
            log = new Forwarded();
            bool picked = false;
            yield return Forward(true, 37, log, () => picked |= him.currentTarget != null);
            Check("his hunt is over: it runs as ever, and he takes up nobody meanwhile", refused && lasted > 2f && lasted < 4f && log.Began && HoursApart(clock.timeOfDay, FastForward.TimeAt(true, 37)) < 0.1f && !picked && Free(),
                $"refused {refused}, over after {lasted:0.0} s, began {log.Began}, {clock.timeOfDay:0.00} h, took up somebody {picked}, free {Free()}; {log}");
        }
        finally
        {
            cares = false;
            listens?.UnpatchSelf();
            LocalizedText.CURRENT_LANGUAGE = language;
            FastForwardPanel.Close();
            FastForward.GiveBack();
            Done();
            if (others)
            {
                OtherHost.Remove();
            }
            stand.Remove();
            calm();
            clock.timeOfDay = wasAt;
        }
    }
}
