using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using Photon.Pun;
using UltimateAscent.Core;
using UltimateAscent.Features;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;
using Zorro.ControllerSupport;
using Zorro.Core;

namespace UltimateAscent.SmokeTest;

/// <summary>
/// An unconscious scout taken up and put down with X, and what is stuck in them pulled out with E (carrykey), with a
/// second scout in the run lying limp on the ground, the keys pressed on the keyboard.
/// </summary>
internal sealed partial class Runner
{
    /// <summary>The places for needles in a scout; the local scout's own copied onto one who has none.</summary>
    private static List<ThornOnMe> NeedlePlaces(Character scout)
    {
        CharacterAfflictions theirs = scout.refs.afflictions;
        if (!theirs.physicalThorns.Any(t => t != null && t.isThorn))
        {
            foreach (ThornOnMe own in Local.refs.afflictions.physicalThorns.Where(t => t != null && t.isThorn && t.GetComponentInParent<Bodypart>() != null).ToList())
            {
                Bodypart part = scout.GetBodypart(own.GetComponentInParent<Bodypart>().partType);
                if (part != null)
                {
                    ThornOnMe made = Instantiate(own, part.transform);
                    made.transform.localPosition = own.transform.localPosition;
                    made.transform.localRotation = own.transform.localRotation;
                    made.character = scout;
                    made.gameObject.SetActive(false);
                    theirs.availableThornIndices.Add((ushort)theirs.physicalThorns.Count);
                    theirs.physicalThorns.Add(made);
                }
            }
        }
        return theirs.physicalThorns.Where(t => t != null && t.isThorn).ToList();
    }

    /// <summary>These needles stuck in, as by the game.</summary>
    private static void Stick(Character scout, params ThornOnMe[] needles)
    {
        foreach (ThornOnMe needle in needles)
        {
            scout.refs.afflictions.AddThorn(0, (ushort)scout.refs.afflictions.physicalThorns.IndexOf(needle), false);
        }
    }

    /// <summary>What another mod's rule against carrying does (True Final Ascent's for its ball and mini scouts).</summary>
    private static void NobodyCanBeCarried(ref bool __result) => __result = false;

    private static void PullAll(Character scout)
    {
        foreach (ThornOnMe thorn in scout.refs.afflictions.physicalThorns.Where(t => t != null && t.stuckIn).ToList())
        {
            scout.refs.afflictions.RemoveThorn(thorn, false);
        }
    }

    private IEnumerator CarryKeyCheck()
    {
        Character local = Local;
        Interaction hand = Interaction.instance;
        GUIManager gui = GUIManager.instance;
        BepInEx.Configuration.ConfigEntry<bool> byKey = UltimateAscent.Plugin.CarryByKey;
        bool was = byKey.Value;
        Check("the setting: an unconscious player is carried with X unless switched off", byKey.DefaultValue is true && was, $"default {byKey.DefaultValue}, here {was}");
        Protect(true);
        yield return UntilUp(local);
        TidyThorns();
        RemoveTicks(local);
        Vector3 home = GroundUnder(local.Center);
        GameObject floor = RouteFloor(local.Center, out Vector3 ground);
        if (floor == null)
        {
            Fail("room for the carrying checks (a floor of 24 × 22 m)");
            yield break;
        }
        BepInEx.Configuration.ConfigFile file = UltimateAscent.Plugin.Instance.Config;
        bool saves = file.SaveOnConfigSet;
        file.SaveOnConfigSet = false;
        InputSettings.BackgroundBehavior background = InputSystem.settings.backgroundBehavior;
        InputSystem.settings.backgroundBehavior = InputSettings.BackgroundBehavior.IgnoreFocus;
        StandIn other = new StandIn();
        List<GameObject> things = new List<GameObject>();
        bool down = true, held = false;
        void Each()
        {
            if (other.Scout != null)
            {
                Array.Clear(other.Scout.refs.afflictions.currentStatuses, 0, other.Scout.refs.afflictions.currentStatuses.Length);
                other.Scout.data.passedOut = other.Scout.data.fullyPassedOut = down;
                other.Scout.data.deathTimer = 0f;
                // (The game wakes one whose bar is clear 3 s after they passed out, and lets go of them.)
                other.Scout.data.lastPassedOut = Time.time;
                if (held)
                {
                    other.Stay();
                }
            }
        }
        IEnumerator Frames(float seconds, Action each = null)
        {
            for (float end = Time.time + seconds; Time.time < end;)
            {
                Each();
                each?.Invoke();
                yield return null;
            }
        }
        Vector3 at = Vector3.zero;
        void Look()
        {
            Each();
            LookAtPoint(local, at);
        }
        IEnumerator Aim(Vector3 point)
        {
            at = point;
            yield return Frames(0.6f, Look);
        }
        IEnumerator Press(Key key, float hold = 0f)
        {
            yield return Tap(key, hold, Look);
            yield return Frames(0.25f, Look);
        }
        bool Carrying() => local.data.carriedPlayer == other.Scout && other.Scout.data.carrier == local;
        bool GamesPrompt() => gui.interactPromptPrimary.activeInHierarchy;
        string Prompts() => $"E '{(GamesPrompt() ? gui.interactPromptText.text : "-")}', right click '{(gui.interactPromptSecondary.activeInHierarchy ? gui.secondaryInteractPromptText.text : "-")}', X '{CarryKey.takeUp.Words ?? "-"}', X in the corner '{CarryKey.putDown.Words ?? "-"}'";
        string Has() => hand.bestInteractable switch { null => "nothing", CharacterInteractible _ => "them", ThornOnMe _ => "a needle", Bugfix _ => "a tick", Item item => item.GetItemName(), IInteractible thing => thing.GetType().Name };
        void PutDown()
        {
            if (local.data.carriedPlayer != null)
            {
                local.refs.carriying.Drop(local.data.carriedPlayer);
            }
        }
        try
        {
            local.photonView.RPC("WarpPlayerRPC", RpcTarget.All, ground + Vector3.up * 1.2f, false);
            yield return new WaitForSeconds(1.5f);
            yield return UntilUp(local);
            yield return MakeStandIn(other, local.Center + Vector3.forward * 2.5f + Vector3.up * 0.3f);
            // Unconscious, they go limp and lie where they fell; then they are kept lying so.
            foreach (Bodypart part in other.Scout.refs.ragdoll.partList)
            {
                part.Rig.isKinematic = false;
            }
            yield return Frames(3.5f);
            CharacterInteractible body = other.Scout.refs.interactible;
            other.Put(other.Scout.Center);
            held = true;
            Vector3 stand = new Vector3(other.Scout.Center.x, ground.y + 1.2f, other.Scout.Center.z - 1.15f);
            local.photonView.RPC("WarpPlayerRPC", RpcTarget.All, stand, false);
            yield return Frames(1.8f);
            yield return Aim(other.Scout.Center);
            Vector3 eye = MainCamera.instance.transform.position;
            List<ThornOnMe> spots = NeedlePlaces(other.Scout);
            Collider touch = spots.Count > 0 ? spots[0].GetComponentInChildren<Collider>(true) : null;
            Info("the unconscious scout", $"{other.Scout.Center.y - ground.y:0.00} m above the ground, {Vector3.Distance(eye, other.Scout.Center):0.0} m from the eyes; {spots.Count} places for needles, taken hold of by {(touch is SphereCollider ball ? $"a ball of {ball.radius * ball.transform.lossyScale.x * 100f:0} cm" : touch is BoxCollider box ? $"a box of {Vector3.Scale(box.size, box.transform.lossyScale) * 100f} cm" : touch != null ? touch.GetType().Name : "nothing")}; reach {hand.distance:0.0} m, look-around {hand.area:0.00} m; can be carried {body.CanBeCarried()}");

            // Each needle alone, the crosshair on it and beside it: what E gets in the game, now, and on a scout who is awake.
            float[] offs = { 0f, 0.05f, 0.1f, 0.15f, 0.2f, 0.3f, 0.4f };
            int[,] needle = new int[3, offs.Length], scout = new int[3, offs.Length];
            int[] tries = new int[offs.Length];
            List<(ThornOnMe thorn, Vector3 way, float off)> stolen = new List<(ThornOnMe, Vector3, float)>();
            List<ThornOnMe> direct = new List<ThornOnMe>();
            IInteractible Get(int state, Vector3 way)
            {
                byKey.Value = state > 0;
                other.Scout.data.passedOut = other.Scout.data.fullyPassedOut = state < 2;
                IInteractible found = Under(true, way);
                byKey.Value = true;
                other.Scout.data.passedOut = other.Scout.data.fullyPassedOut = true;
                return found;
            }
            int near = 0;
            foreach (ThornOnMe thorn in spots.Where(t => Vector3.Distance(t.transform.position, eye) < hand.distance))
            {
                near++;
                Stick(other.Scout, thorn);
                Physics.SyncTransforms();
                Vector3 to = thorn.Center() - eye;
                for (int o = 0; o < offs.Length; o++)
                {
                    for (int round = 0; round < (o == 0 ? 1 : 8); round++)
                    {
                        Vector3 way = OffBy(to.normalized, Mathf.Atan(offs[o] / to.magnitude) * Mathf.Rad2Deg, round * 45f);
                        tries[o]++;
                        IInteractible[] got = { Get(0, way), Get(1, way), Get(2, way) };
                        for (int state = 0; state < 3; state++)
                        {
                            needle[state, o] += ReferenceEquals(got[state], thorn) ? 1 : 0;
                            scout[state, o] += ReferenceEquals(got[state], body) ? 1 : 0;
                        }
                        // For the keys: a place where the game has the scout and we the needle, a little to all sides too.
                        if (ReferenceEquals(got[0], body) && ReferenceEquals(got[1], thorn)
                            && Enumerable.Range(0, 4).All(i => ReferenceEquals(Get(0, OffBy(way, 1.5f, i * 90f)), body) && ReferenceEquals(Get(1, OffBy(way, 1.5f, i * 90f)), thorn)))
                        {
                            stolen.Add((thorn, way, offs[o]));
                        }
                        if (o == 0 && ReferenceEquals(got[0], thorn))
                        {
                            direct.Add(thorn);
                        }
                    }
                }
                other.Scout.refs.afflictions.RemoveThorn(thorn, false);
            }
            string Share(int[,] of, int state) => string.Join(", ", offs.Select((off, o) => $"{off * 100f:0} cm {100f * of[state, o] / Mathf.Max(tries[o], 1):0}%"));
            Info("what E gets by how far the crosshair is off a needle", $"{near} needles one by one, {tries.Sum()} looks; in the game the needle: {Share(needle, 0)}; the scout: {Share(scout, 0)}; now the needle: {Share(needle, 1)}; awake the needle: {Share(needle, 2)}; {direct.Count} of them can be aimed at in the game, {stolen.Count} places to test the keys at");
            bool asAwake = Enumerable.Range(0, offs.Length).All(o => needle[1, o] == needle[2, o]);
            int more = Enumerable.Range(0, offs.Length).Sum(o => needle[1, o] - needle[0, o]), scoutNow = Enumerable.Range(0, offs.Length).Sum(o => scout[1, o]);
            Check("E gets the needles in an unconscious scout as easily as in one who is awake, and never the scout", asAwake && more > 0 && scoutNow == 0, $"as awake {asAwake}, {more} more looks find the needle than in the game, the scout at {scoutNow}");

            // Three needles anywhere in them, the crosshair anywhere on them.
            ThornOnMe[] three = spots.Where(t => Vector3.Distance(t.transform.position, eye) < hand.distance).OrderBy(_ => UnityEngine.Random.value).Take(3).ToArray();
            Stick(other.Scout, three);
            Physics.SyncTransforms();
            Vector3 middle = (other.Scout.Center - eye).normalized;
            int[] anyNeedle = new int[2], anyScout = new int[2];
            int onThem = 0;
            for (float side = -40f; side <= 40f; side += 2f)
            {
                for (float tilt = -40f; tilt <= 40f; tilt += 2f)
                {
                    Vector3 way = Quaternion.AngleAxis(side, Vector3.up) * (Quaternion.AngleAxis(tilt, Vector3.Cross(middle, Vector3.up).normalized) * middle);
                    if (Physics.Raycast(eye, way, out RaycastHit hit, hand.distance, HelperFunctions.AllPhysical, QueryTriggerInteraction.Ignore) && hit.collider.GetComponentInParent<Character>() == other.Scout)
                    {
                        onThem++;
                        for (int state = 0; state < 2; state++)
                        {
                            IInteractible got = Get(state, way);
                            anyNeedle[state] += got is ThornOnMe ? 1 : 0;
                            anyScout[state] += ReferenceEquals(got, body) ? 1 : 0;
                        }
                    }
                }
            }
            PullAll(other.Scout);
            Info("three needles in them, the crosshair anywhere on them", $"{onThem} places: in the game E gets a needle at {100f * anyNeedle[0] / Mathf.Max(onThem, 1):0}% and picks them up at {100f * anyScout[0] / Mathf.Max(onThem, 1):0}%; now a needle at {100f * anyNeedle[1] / Mathf.Max(onThem, 1):0}% and them at {100f * anyScout[1] / Mathf.Max(onThem, 1):0}%");
            if (stolen.Count == 0 || direct.Count == 0)
            {
                Fail("a place where the game picks the scout up instead of pulling the needle out", $"{stolen.Count} places, {direct.Count} needles right under the crosshair");
                yield break;
            }
            (ThornOnMe wanted, Vector3 sight, float beyond) = stolen.OrderBy(s => s.off).ThenBy(s => Vector3.Distance(s.thorn.transform.position, eye)).First();
            Vector3 beside = eye + sight * Vector3.Distance(wanted.Center(), eye);
            Stick(other.Scout, wanted);

            // The same spot, with the keys. In the game E picks the scout up.
            byKey.Value = false;
            yield return Aim(beside);
            string gamePrompts = Prompts();
            yield return Press(Key.E);
            bool gameCarried = Carrying();
            PutDown();
            yield return Frames(0.4f, Look);
            yield return Press(KeyOf(OwnKeys.Carry));
            bool offCarried = Carrying();
            PutDown();
            Check("with the setting off E picks an unconscious player up, needles or not, and X does nothing, as in the game", gameCarried && wanted.stuckIn && !offCarried && CarryKey.takeUp.Words == null,
                $"the crosshair {beyond * 100f:0} cm beside a needle; {gamePrompts}; E: carried {gameCarried}, the needle still in {wanted.stuckIn}; X: carried {offCarried}");
            byKey.Value = true;
            yield return Aim(beside);
            string hadBefore = Has(), promptsBefore = Prompts();
            bool bothShown = GamesPrompt() && CarryKey.takeUp.Words != null;
            Screenshot("carry-key-needle");
            yield return null;
            yield return Press(Key.E, 1.4f);
            Check("now E held at the same spot pulls the needle out, and the player stays where they are", !wanted.stuckIn && local.data.carriedPlayer == null && bothShown,
                $"E had {hadBefore}; {promptsBefore}; the needle still in {wanted.stuckIn}, carried {Carrying()}");

            // X with the crosshair right on a needle: the player is taken up all the same.
            ThornOnMe next = direct.OrderBy(t => Vector3.Distance(t.transform.position, eye)).First();
            Stick(other.Scout, next);
            yield return Aim(next.Center());
            string onNeedle = Has();
            yield return Press(KeyOf(OwnKeys.Carry));
            bool taken = Carrying();
            yield return Press(KeyOf(OwnKeys.Carry));
            Check("X picks the player up with the crosshair on a needle too, and X again puts them down", onNeedle == "a needle" && taken && local.data.carriedPlayer == null && other.Scout.data.carrier == null && !other.Scout.data.isCarried,
                $"E had {onNeedle}; X: carried {taken}; X again: carried {Carrying()}; the needle still in {next.stuckIn}");

            // No needles: the body alone. E does nothing, X takes them up; with slot 4 chosen E does not drop them, X does.
            PullAll(other.Scout);
            yield return Aim(other.Scout.GetBodypart(BodypartType.Torso).transform.position);
            string bare = Prompts(), bareHas = Has();
            bool onlyX = !GamesPrompt() && CarryKey.takeUp.Words != null && CarryKey.takeUp.Words == body.GetInteractionText();
            (string picture, bool rightPicture) = PromptsKey(CarryKey.takeUp, OwnKeys.Carry);
            Check("the prompt for picking them up shows the key it has", rightPicture, $"{KeyOf(OwnKeys.Carry)}: {picture}");
            Screenshot("carry-key-body");
            yield return null;
            yield return Press(Key.E);
            bool byE = Carrying();
            yield return Press(KeyOf(OwnKeys.Carry));
            bool byX = Carrying();
            Check("an unconscious player is picked up with X and not with E, and the prompt says so", onlyX && !byE && byX, $"E had {bareHas}; {bare}; E: carried {byE}; X: carried {byX}");
            local.refs.items.lastEquippedSlotTime = 0f;
            local.refs.items.EquipSlot(Optionable<byte>.Some((byte)3));
            yield return Frames(0.4f, Look);
            string carrying = Prompts();
            bool cornerShown = !GamesPrompt() && CarryKey.takeUp.Words == null && CarryKey.putDown.Words == body.GetInteractionText();
            yield return Press(Key.E);
            bool afterE = Carrying();
            yield return Press(KeyOf(OwnKeys.Carry));
            Check("with slot 4 chosen E does not put them down, X does, and its prompt is there while they are carried", cornerShown && afterE && local.data.carriedPlayer == null && CarryKey.putDown.Words == null,
                $"{carrying}; E: still carried {afterE}; X: still carried {Carrying()}; then {Prompts()}");

            // The game's own quick way, 4, still puts them down.
            yield return Aim(other.Scout.Center);
            yield return Press(KeyOf(OwnKeys.Carry));
            bool before4 = Carrying();
            yield return Press(Key.Digit4);
            Check("4 puts them down at once, as in the game", before4 && !Carrying(), $"carried {before4}, after 4 {Carrying()}");

            // Carrying with slot 4 chosen, E is free for other things.
            Item apple = ItemByName("Airplane Food");
            Item lying = PhotonNetwork.InstantiateItemRoom(apple.gameObject.name, new Vector3(local.Center.x + 1f, ground.y + 0.2f, local.Center.z), Quaternion.identity).GetComponent<Item>();
            things.Add(lying.gameObject);
            yield return Aim(other.Scout.Center);
            yield return Press(KeyOf(OwnKeys.Carry));
            local.refs.items.lastEquippedSlotTime = 0f;
            local.refs.items.EquipSlot(Optionable<byte>.Some((byte)3));
            yield return Frames(0.5f);
            at = lying.Center();
            yield return Frames(0.6f, () =>
            {
                at = lying.Center();
                Look();
            });
            bool nowItem = Carrying() && ReferenceEquals(hand.bestInteractable, lying);
            string itemPrompts = Prompts();
            byKey.Value = false;
            yield return Frames(0.2f, Look);
            bool gameThem = Carrying() && ReferenceEquals(hand.bestInteractable, body);
            byKey.Value = true;
            yield return Frames(0.2f, Look);
            yield return Press(KeyOf(OwnKeys.Carry));
            Check("carrying them with slot 4 chosen, E gets what the crosshair is on (in the game only them)", nowItem && gameThem && !Carrying(), $"an item: now {nowItem} ({itemPrompts}), in the game them {gameThem}");
            PhotonNetwork.Destroy(lying.gameObject);

            // In a menu, awake, and dead: nothing.
            yield return Aim(other.Scout.Center);
            gui.pauseMenu.SetActive(true);
            yield return null;
            yield return null;
            yield return Tap(KeyOf(OwnKeys.Carry));
            bool inMenu = local.data.carriedPlayer != null;
            gui.pauseMenu.SetActive(false);
            yield return Frames(0.3f, Look);
            down = false;
            yield return Aim(other.Scout.Center);
            string awakePrompts = Prompts();
            yield return Press(KeyOf(OwnKeys.Carry));
            bool whileAwake = local.data.carriedPlayer != null || CarryKey.takeUp.Words != null;
            down = true;
            Check("in a menu X does nothing, nor on a player who is awake", !inMenu && !whileAwake, $"in a menu: carried {inMenu}; awake: carried or offered {whileAwake} ({awakePrompts})");

            // Something in the hands for them: E still gets the needle, and they can still be fed or healed.
            Item bandage = SingletonAsset<ItemDatabase>.Instance.itemLookup.Values.Where(i => i.canUseOnFriend && !i.overrideFeedAngle).OrderBy(i => i.gameObject.name.Contains("Bandage") ? 0 : 1).First();
            yield return SpawnIntoHand(bandage);
            Stick(other.Scout, wanted);
            yield return Aim(beside);
            byKey.Value = false;
            yield return Frames(0.2f, Look);
            string gameHas = Has();
            byKey.Value = true;
            yield return Frames(0.2f, Look);
            bool needleToo = hand.bestInteractable is ThornOnMe, stillThem = hand.hasValidTargetCharacter && ReferenceEquals(hand.bestCharacter, body);
            bool allThree = GamesPrompt() && gui.interactPromptSecondary.activeInHierarchy && CarryKey.takeUp.Words != null;
            string prompts = Prompts();
            Screenshot("carry-key-bandage");
            yield return null;
            ThornOnMe aimedAt = hand.bestInteractable as ThornOnMe;
            yield return Press(Key.E, 1.4f);
            bool pulled = aimedAt != null && !aimedAt.stuckIn;
            PullAll(other.Scout);
            yield return Aim(other.Scout.GetBodypart(BodypartType.Torso).transform.position);
            string bodyOnly = Prompts();
            bool feedsBare = ReferenceEquals(hand.bestInteractable, body) && ReferenceEquals(hand.bestCharacter, body) && !GamesPrompt();
            yield return Press(Key.E);
            bool bareE = local.data.carriedPlayer != null;
            Check("with something in the hands for them E still pulls needles out, and they can still be fed or healed", needleToo && stillThem && allThree && pulled && feedsBare && !bareE,
                $"{bandage.GetItemName()}: E had (in the game {gameHas}) a needle {needleToo}, they are the one to be healed {stillThem}; {prompts}; pulled out {pulled}; no needles: {bodyOnly}, E: carried {bareE}");

            // Another mod's rule against carrying holds for X, with something in the hands for them and with nothing.
            Harmony rule = new Harmony("UltimateAscent.SmokeTest.nocarry");
            string ruled, ruledEmpty;
            bool ruledCarried;
            try
            {
                rule.Patch(AccessTools.Method(typeof(CharacterInteractible), nameof(CharacterInteractible.IsPrimaryInteractible)), postfix: new HarmonyMethod(typeof(Runner), nameof(NobodyCanBeCarried)));
                yield return Aim(other.Scout.Center);
                ruled = Prompts();
                yield return Press(KeyOf(OwnKeys.Carry));
                ruledCarried = Carrying();
                local.refs.items.lastEquippedSlotTime = 0f;
                local.refs.items.EquipSlot(Optionable<byte>.None);
                yield return Frames(0.6f, Look);
                ruledEmpty = Prompts();
                yield return Press(KeyOf(OwnKeys.Carry));
                ruledCarried |= Carrying();
            }
            finally
            {
                rule.UnpatchSelf();
            }
            yield return Frames(0.2f, Look);
            Check("where another mod forbids carrying, X neither offers nor does it", !ruled.Contains("X 'carry") && ruled.Contains("heal") && !ruledEmpty.Contains("X 'carry") && !ruledCarried && CarryKey.takeUp.Words != null,
                $"a bandage in the hands: {ruled}; nothing: {ruledEmpty}; carried {ruledCarried}; without the rule again: {Prompts()}");
            yield return SpawnIntoHand(bandage);

            // A tick 20 cm beside the crosshair, which in the game is only taken over a player who can be carried when right on it.
            if (Rules.Enabled(Lvl.Hazards))
            {
                Bugfix tick = PutTick(other.Scout, BodypartType.Torso, eye - other.Scout.GetBodypart(BodypartType.Torso).transform.position);
                yield return Frames(1.5f, Look);
                Vector3 to = tick.transform.position - MainCamera.instance.transform.position;
                Vector3 off = MainCamera.instance.transform.position + OffBy(to.normalized, Mathf.Atan(0.2f / to.magnitude) * Mathf.Rad2Deg, 90f) * to.magnitude;
                yield return Aim(off);
                bool nowTick = hand.bestInteractable is Bugfix;
                string tickPrompts = Prompts();
                byKey.Value = false;
                yield return Frames(0.2f, Look);
                bool gameTick = hand.bestInteractable is Bugfix;
                byKey.Value = true;
                Check("a tick in them comes off with E from 20 cm beside it too", nowTick, $"now {nowTick} ({tickPrompts}); with the setting off {gameTick}");
                RemoveTicks(other.Scout);
            }

            // On a gamepad everything is as in the game.
            InputScheme scheme = InputHandler.GetCurrentUsedInputScheme();
            Gamepad pad = InputSystem.AddDevice<Gamepad>("UltimateAscentTestPad");
            bool padGames = false;
            string padPrompts = "";
            InputScheme then;
            try
            {
                for (float until = Time.realtimeSinceStartup + 2f; Time.realtimeSinceStartup < until && InputHandler.GetCurrentUsedInputScheme() != InputScheme.Gamepad;)
                {
                    InputSystem.QueueStateEvent(pad, new GamepadState { leftStick = new Vector2(0f, 0.6f) });
                    yield return null;
                    yield return null;
                    InputSystem.QueueStateEvent(pad, new GamepadState());
                    yield return null;
                }
                then = InputHandler.GetCurrentUsedInputScheme();
                yield return Aim(other.Scout.Center);
                padGames = ReferenceEquals(hand.bestInteractable, body) && GamesPrompt() && CarryKey.takeUp.Words == null;
                padPrompts = Prompts();
            }
            finally
            {
                InputSystem.RemoveDevice(pad);
            }
            for (float until = Time.realtimeSinceStartup + 3f; Time.realtimeSinceStartup < until && InputHandler.GetCurrentUsedInputScheme() != InputScheme.KeyboardMouse;)
            {
                yield return Tap(Key.LeftAlt);
            }
            if (then == InputScheme.Gamepad)
            {
                Check("on a gamepad (no X there) the game's button picks them up, as in the game", padGames, $"input {scheme} -> {then}; {padPrompts}");
            }
            else
            {
                Info("the gamepad part is skipped", $"the game did not switch to the test's gamepad ({scheme} -> {then})");
            }

            // For the picture: really on the back.
            yield return Aim(other.Scout.Center);
            held = false;
            foreach (Bodypart part in other.Scout.refs.ragdoll.partList)
            {
                part.Rig.isKinematic = false;
            }
            yield return Press(KeyOf(OwnKeys.Carry));
            bool up = Carrying();
            yield return Frames(1.5f, () => local.data.lookValues = Vector2.zero);
            float apart = Vector3.Distance(other.Scout.Center, local.Center);
            Screenshot("carry-key-carrying");
            yield return FollowPicture("carry-key-on-the-back");
            string whileCarrying = Prompts();
            yield return Tap(KeyOf(OwnKeys.Carry));
            yield return Frames(1f);
            bool downAgain = !Carrying();
            other.Put(other.Scout.Center);
            held = true;
            at = other.Scout.Center;
            local.photonView.RPC("WarpPlayerRPC", RpcTarget.All, new Vector3(at.x, ground.y + 1.2f, at.z - 1.15f), false);
            yield return Frames(1.8f, Look);
            string beforeLeaving = CarryKey.takeUp.Words;
            float lay = other.Scout.Center.y - ground.y;
            other.Remove();
            yield return null;
            yield return null;
            yield return null;
            Check("the prompt goes with a player who leaves the game", beforeLeaving != null && CarryKey.takeUp.Words == null, $"before '{beforeLeaving ?? "-"}', after '{CarryKey.takeUp.Words ?? "-"}'");
            Check("picked up they are on the back, put down they are on the ground again", up && apart < 1.2f && downAgain && whileCarrying.EndsWith("'drop'"), $"carried {up}, {apart:0.0} m from the carrier's middle to theirs; {whileCarrying}; then down {downAgain}, {lay:0.0} m above the ground");
        }
        finally
        {
            gui.pauseMenu.SetActive(false);
            byKey.Value = was;
            file.SaveOnConfigSet = saves;
            InputSystem.settings.backgroundBehavior = background;
            PutDown();
            if (other.Scout != null)
            {
                RemoveTicks(other.Scout);
            }
            other.Remove();
            foreach (GameObject thing in things.Where(g => g != null))
            {
                PhotonNetwork.Destroy(thing);
            }
            Destroy(floor);
            local.data.lookValues = Vector2.zero;
            local.photonView.RPC("WarpPlayerRPC", RpcTarget.All, home + Vector3.up * 1.2f, false);
        }
        yield return new WaitForSeconds(2f);
    }
}
