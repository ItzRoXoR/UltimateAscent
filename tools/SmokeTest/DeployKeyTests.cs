using System;
using System.Collections;
using System.Collections.Generic;
using Photon.Pun;
using UltimateAscent.Core;
using UltimateAscent.Features;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;
using Zorro.ControllerSupport;
using Zorro.Core;
using Status = CharacterAfflictions.STATUSTYPE;

namespace UltimateAscent.SmokeTest;

/// <summary>The Glider and the Auto-Parachute opened with C (see <see cref="DeployKey"/>), the key pressed on the keyboard.</summary>
internal sealed partial class Runner
{
    /// <summary>What was seen while the scout was in the air.</summary>
    private sealed class Flight
    {
        internal float Seconds, Glided, Stamina, Down;

        /// <summary>What the opening itself took, beyond the gliding's own use (see <see cref="OpenAndFly"/>).</summary>
        internal float Opening;

        /// <summary>How fast the scout's fall grew (m/s every second): the same whatever speed they had at the start.</summary>
        internal float Pull;
        internal bool Wind, SprintBlocked, Parachute, SeenByOthers;

        internal bool NoGliding => Costing(0f);

        /// <summary>No gliding, and no stamina used but this much (a jump's own).</summary>
        internal bool Costing(float stamina) => Seconds > 0.2f && Glided == 0f && !Wind && !SprintBlocked && Mathf.Abs(Stamina - stamina) < 0.002f;

        internal bool AllGliding => Seconds > 0.2f && Glided >= Seconds - 0.1f && Wind && SprintBlocked;

        public override string ToString() => $"gliding {Glided:0.00} of {Seconds:0.00} s, {Down:0.0} m down, pulled down {Pull:0.0} m/s2, {Stamina * 100f:0.0} stamina used, wind heard {Wind}, sprint blocked {SprintBlocked}, parachute open {Parachute}";
    }

    private static IEnumerator TapC() => Tap(KeyOf(OwnKeys.Glider));

    private static IEnumerator TapParachute() => Tap(KeyOf(OwnKeys.Parachute));

    /// <summary>The picture of a key a prompt of the mod's shows, and whether it is the one its action has now.</summary>
    private static (string shown, bool right) PromptsKey(KeyPrompt prompt, OwnKeys.OwnKey own)
    {
        string shown = prompt.Shown ? prompt.made.GetComponentInChildren<InputIcon>(true).GetComponent<TMPro.TMP_Text>().text : "none";
        return (shown, shown == PictureOf(own.Path));
    }

    /// <summary>The Glider's key changed on the game's Controls page in mid-climb: the prompt shows it at once, the new one opens it and the old one no longer.</summary>
    private IEnumerator GliderKeyChangedCheck(Vector3 home)
    {
        string usual = OwnKeys.Glider.kept.Value;
        Key before = KeyOf(OwnKeys.Glider);
        (string first, bool firstRight) = PromptsKey(DeployKey.prompt, OwnKeys.Glider);
        List<PauseMenuControlsPage> opened = new List<PauseMenuControlsPage>();
        RebindsNotWritten.On = true;
        try
        {
            yield return OpenControls(opened);
            PauseMenuRebindButton row = opened[0] != null ? RowOf(opened[0], OwnKeys.Glider.Name) : null;
            if (row == null)
            {
                Fail("the Glider's row on the Controls page during a climb");
                yield break;
            }
            yield return ChangeKey(row, Key.N);
        }
        finally
        {
            GUIManager.instance.pauseMenu.SetActive(false);
            RebindsNotWritten.On = false;
        }
        yield return new WaitForSeconds(0.3f);
        (string now, bool nowRight) = PromptsKey(DeployKey.prompt, OwnKeys.Glider);
        Screenshot("glider-prompt-other-key");
        yield return new WaitForSeconds(0.3f);
        yield return Tap(before);
        bool byOld = DeployKey.opened != null;
        yield return Tap(Key.N);
        bool byNew = DeployKey.opened != null;
        yield return Tap(Key.N);
        bool folded = DeployKey.opened == null;
        // A mouse's side button, of which the game has no picture.
        OwnKeys.Glider.kept.Value = "<Mouse>/forwardButton";
        yield return new WaitForSeconds(0.3f);
        (string side, _) = PromptsKey(DeployKey.prompt, OwnKeys.Glider);
        TMPro.TMP_Text sideText = DeployKey.prompt.made.GetComponentInChildren<InputIcon>(true).GetComponent<TMPro.TMP_Text>();
        string letters = sideText.GetParsedText();
        string lettering = sideText.textInfo.characterCount > 0 ? sideText.textInfo.characterInfo[0].fontAsset.name : "none";
        bool prompts = lettering == GUIManager.instance.interactPromptText.font.name;
        Screenshot("glider-prompt-side-button");
        yield return new WaitForSeconds(0.3f);
        Vector2 pointer = Mouse.current.position.ReadValue();
        List<bool> bySide = new List<bool>();
        for (int press = 0; press < 2; press++)
        {
            InputSystem.QueueStateEvent(Mouse.current, new MouseState { position = pointer }.WithButton(MouseButton.Forward));
            yield return null;
            yield return null;
            InputSystem.QueueStateEvent(Mouse.current, new MouseState { position = pointer });
            yield return new WaitForFixedUpdate();
            yield return null;
            bySide.Add(DeployKey.opened != null);
        }
        Check("the Glider on a mouse's side button: the prompt says which one, and it opens and folds the Glider", letters.Trim() == "M5" && prompts && bySide[0] && !bySide[1],
            $"the prompt '{letters}' in {lettering} (the prompts' own {prompts}), from '{side}'; pressed: open {bySide[0]}; again: open {bySide[1]}");
        OwnKeys.Glider.kept.Value = "None";
        yield return null;
        yield return null;
        bool hidden = !DeployKey.prompt.Shown;
        OwnKeys.Glider.kept.Value = usual;
        yield return null;
        yield return null;
        Check("the Glider's key changed on the Controls page during the climb: its prompt shows the new one at once, which opens and folds it, and the old one does nothing; without a key there is no prompt",
            firstRight && nowRight && now != first && !byOld && byNew && folded && hidden && KeyOf(OwnKeys.Glider) == before && PromptsKey(DeployKey.prompt, OwnKeys.Glider).right,
            $"{before}: prompt {first} right {firstRight}; N: prompt {now} right {nowRight}; pressed: {before} opens it {byOld}, N opens it {byNew} and folds it {folded}; cleared: no prompt {hidden}");
    }

    /// <summary>The key one of the mod's own actions has right now (C and X unless a check has changed them).</summary>
    private static Key KeyOf(OwnKeys.OwnKey own) => ((UnityEngine.InputSystem.Controls.KeyControl)InputSystem.FindControl(own.Path)).keyCode;

    /// <summary>A key pressed on the keyboard, held for so long and let go, as a player does (the Input System's own events, read where the game reads its keys).</summary>
    private static IEnumerator Tap(Key key, float hold = 0f, Action each = null)
    {
        Keyboard keyboard = Keyboard.current ?? InputSystem.AddDevice<Keyboard>();
        if (!keyboard.enabled)
        {
            InputSystem.EnableDevice(keyboard);
        }
        InputSystem.QueueStateEvent(keyboard, new KeyboardState(key));
        float until = Time.realtimeSinceStartup + hold;
        do
        {
            each?.Invoke();
            yield return null;
        }
        while (Time.realtimeSinceStartup < until);
        each?.Invoke();
        yield return null;
        InputSystem.QueueStateEvent(keyboard, new KeyboardState());
        each?.Invoke();
        yield return null;
        if (Time.timeScale > 0f)
        {
            // The Glider's next step; none comes while the pause menu has stopped a solo climb's time.
            yield return new WaitForFixedUpdate();
        }
        yield return null;
    }

    /// <summary>C pressed, then the scout watched for so long: also what the opening itself took.</summary>
    private IEnumerator OpenAndFly(Flight flight, float seconds)
    {
        Character local = Local;
        float had = local.data.currentStamina + local.data.extraStamina;
        float from = Time.time;
        yield return TapC();
        yield return Fly(flight, seconds);
        Glider glider = DeployKey.Held(local);
        flight.Opening = had - local.data.currentStamina - local.data.extraStamina - (Time.time - from) * glider.stamUse * (Rules.Level >= 15 ? 1.5f : 1f) * Ascents.climbStaminaMultiplier;
    }

    private static void Rest()
    {
        Local.data.currentStamina = Local.GetMaxStamina();
        Local.data.fallSeconds = 0f;
    }

    /// <summary>The scout put high above the starting spot, until the game counts them in the air.</summary>
    private IEnumerator DropFrom(Vector3 home, float height)
    {
        Character local = Local;
        Rest();
        local.photonView.RPC("WarpPlayerRPC", RpcTarget.All, home + Vector3.up * height, false);
        for (float until = Time.realtimeSinceStartup + 4f; Time.realtimeSinceStartup < until && (local.warping || local.data.isGrounded || local.Center.y < home.y + height * 0.6f);)
        {
            yield return null;
        }
        Rest();
        yield return new WaitForFixedUpdate();
    }

    private IEnumerator BackHome(Vector3 home)
    {
        Character local = Local;
        local.photonView.RPC("WarpPlayerRPC", RpcTarget.All, home, false);
        yield return new WaitForSeconds(0.5f);
        for (float until = Time.realtimeSinceStartup + 6f; Time.realtimeSinceStartup < until && !(local.data.isGrounded && local.data.groundedFor > 0.4f);)
        {
            yield return null;
        }
        Rest();
        yield return new WaitForSeconds(0.2f);
    }

    /// <summary>Watches the scout in the air for so long (or until they land). Tireless: their stamina is kept full, so what the glide uses is not counted.</summary>
    private IEnumerator Fly(Flight flight, float seconds, bool tireless = false, Action eachFrame = null)
    {
        Character local = Local;
        float started = Time.time;
        float from = local.Center.y;
        float speed = local.data.avarageVelocity.y;
        float before = local.data.currentStamina + local.data.extraStamina;
        float real = Time.realtimeSinceStartup;
        while (Time.time - started < seconds && Time.realtimeSinceStartup - real < seconds + 5f && !local.data.isGrounded)
        {
            yield return null;
            Glider glider = DeployKey.Held(local);
            if (glider != null)
            {
                flight.Glided += glider._gliding ? Time.deltaTime : 0f;
                flight.Wind |= glider.sfxLoop.activeSelf;
                flight.SprintBlocked |= glider.item.blocksSprint;
            }
            flight.Parachute |= local.refs.balloons._isParachuteOpen;
            eachFrame?.Invoke();
            if (tireless)
            {
                local.data.currentStamina = local.GetMaxStamina();
            }
        }
        flight.Seconds = Time.time - started;
        flight.Down = from - local.Center.y;
        flight.Pull = (speed - local.data.avarageVelocity.y) / Mathf.Max(flight.Seconds, 0.01f);
        flight.Stamina = tireless ? 0f : before - local.data.currentStamina - local.data.extraStamina;
    }

    /// <summary>The Glider's physics step as another player's game runs it for this scout: not its own, by what this game told the others.</summary>
    private static bool OthersSeeGliding()
    {
        Character local = Local;
        Glider glider = DeployKey.Held(local);
        bool was = glider._gliding;
        Character.localCharacter = null;
        try
        {
            glider.FixedUpdate();
            return glider._gliding;
        }
        finally
        {
            Character.localCharacter = local;
            glider._gliding = was;
        }
    }

    /// <summary>The scout pictured from behind and above by a camera that goes with them.</summary>
    private IEnumerator FollowPicture(string name)
    {
        Character local = Local;
        GameObject holder = new GameObject("UltimateAscentTestCamera");
        try
        {
            Camera camera = holder.AddComponent<Camera>();
            camera.depth = (Camera.main != null ? Camera.main.depth : 0f) + 10f;
            camera.fieldOfView = 50f;
            camera.nearClipPlane = 0.05f;
            for (int frame = 0; frame < 14; frame++)
            {
                Vector3 forward = local.data.lookDirection_Flat.normalized;
                Vector3 chest = local.Center + Vector3.up * 0.8f;
                holder.transform.position = chest - forward * 4.5f + Vector3.Cross(Vector3.up, forward) * 2.5f + Vector3.up * 1f;
                holder.transform.LookAt(chest);
                if (frame == 9)
                {
                    Screenshot(name);
                }
                yield return new WaitForEndOfFrame();
            }
        }
        finally
        {
            Destroy(holder);
        }
    }

    private IEnumerator DeployKeyCheck()
    {
        Character local = Local;
        Item gliderItem = ItemByName("Glider");
        Item food = ItemByName("Airplane Food");
        if (gliderItem == null || food == null || AutoParachute.Template == null)
        {
            Fail("the Glider, the Auto-Parachute and an Airplane Food are there", $"Glider {gliderItem != null}, food {food != null}, parachute {AutoParachute.Template != null}");
            yield break;
        }
        BepInEx.Configuration.ConfigEntry<bool> byKey = UltimateAscent.Plugin.GliderByKey;
        BepInEx.Configuration.ConfigEntry<bool> parachuteByKey = UltimateAscent.Plugin.ParachuteByKey;
        bool gliderWas = byKey.Value, parachuteWas = parachuteByKey.Value;
        Check("the settings: the Glider opens by key unless switched off, the Auto-Parachute only if switched on",
            byKey.DefaultValue is true && parachuteByKey.DefaultValue is false && gliderWas && !parachuteWas,
            $"defaults {byKey.DefaultValue} and {parachuteByKey.DefaultValue}, here {gliderWas} and {parachuteWas}");
        for (float until = Time.realtimeSinceStartup + 12f; Time.realtimeSinceStartup < until && !(local.data.fullyConscious && local.data.isGrounded && local.data.fallSeconds <= 0f);)
        {
            yield return null;
        }
        yield return new WaitForSeconds(3f);
        Vector3 home = local.Center;
        BepInEx.Configuration.ConfigFile file = UltimateAscent.Plugin.Instance.Config;
        bool saves = file.SaveOnConfigSet;
        file.SaveOnConfigSet = false;
        InputSettings.BackgroundBehavior background = InputSystem.settings.backgroundBehavior;
        // The game's window may not be in front during a test: the keys count all the same (in memory only).
        InputSystem.settings.backgroundBehavior = InputSettings.BackgroundBehavior.IgnoreFocus;
        Protect(true);
        try
        {
            yield return GliderKeyCheck(home, gliderItem, food);
            yield return ParachuteKeyCheck(home, gliderItem);
            yield return GamepadGliderCheck(home, gliderItem);
        }
        finally
        {
            byKey.Value = gliderWas;
            parachuteByKey.Value = parachuteWas;
            file.SaveOnConfigSet = saves;
            InputSystem.settings.backgroundBehavior = background;
            GUIManager.instance.pauseMenu.SetActive(false);
        }
        if (!local.player.backpackSlot.IsEmpty())
        {
            local.player.EmptySlot(Optionable<byte>.Some((byte)3), true);
        }
        yield return BackHome(home);
    }

    private IEnumerator GliderKeyCheck(Vector3 home, Item gliderItem, Item food)
    {
        Character local = Local;
        yield return SpawnIntoHand(food);
        yield return DropFrom(home, 80f);
        Flight other = new Flight();
        yield return Fly(other, 1f);
        yield return BackHome(home);

        yield return SpawnIntoHand(gliderItem);
        yield return GliderKeyChangedCheck(home);
        yield return DropFrom(home, 80f);
        Flight folded = new Flight();
        yield return Fly(folded, 1f);
        bool toldFolded = DeployKey.ToldFolded(PhotonNetwork.LocalPlayer), seenFolded = OthersSeeGliding();
        Check("held but not opened, the Glider does nothing: the scout falls as with food in the hands",
            folded.NoGliding && Mathf.Abs(folded.Pull - other.Pull) < other.Pull * 0.06f, $"the Glider: {folded}; food: {other.Down:0.0} m down in {other.Seconds:0.00} s, pulled down {other.Pull:0.0} m/s2");
        yield return FollowPicture("glider-folded");

        Flight open = new Flight();
        yield return OpenAndFly(open, 1.2f);
        bool toldOpen = !DeployKey.ToldFolded(PhotonNetwork.LocalPlayer), seenOpen = OthersSeeGliding();
        Check("C opens it in the air: it glides as in the game", open.AllGliding && open.Stamina > 0.05f && open.Down < folded.Down * 0.6f, open.ToString());
        yield return FollowPicture("glider-open");
        Check("the other players see the same: no gliding while it is folded, gliding once it is open", toldFolded && !seenFolded && toldOpen && seenOpen,
            $"folded: told {toldFolded}, seen gliding {seenFolded}; open: told {toldOpen}, seen gliding {seenOpen}");
        Screenshot("glider-prompt-open");

        yield return TapC();
        Flight again = new Flight();
        yield return Fly(again, 0.6f);
        Check("C again folds it: the scout falls", again.NoGliding && again.Down > 1f, again.ToString());

        // Opened once more, then down to the ground (out of stamina, the glide ends as in the game): the landing folds it.
        Flight last = new Flight();
        yield return OpenAndFly(last, 0.4f);
        bool openBefore = DeployKey.opened != null;
        for (float until = Time.realtimeSinceStartup + 12f; Time.realtimeSinceStartup < until && !local.data.isGrounded;)
        {
            local.data.currentStamina = 0f;
            local.data.extraStamina = 0f;
            yield return null;
        }
        // (They may tumble on for a while: folded once they are on the ground for good.)
        float touched = Time.time;
        for (float until = Time.realtimeSinceStartup + 8f; Time.realtimeSinceStartup < until && !(local.data.isGrounded && local.data.groundedFor > DeployKey.LandingSeconds + 0.1f);)
        {
            yield return null;
        }
        float settled = Time.time - touched;
        bool openAfter = DeployKey.opened != null;
        yield return BackHome(home);
        Flight hop = new Flight();
        yield return Hop(hop);
        float jump = local.refs.movement.jumpStaminaUsage * Ascents.climbStaminaMultiplier;
        Check("landing folds it, and a jump afterwards does not glide", last.AllGliding && openBefore && !openAfter && hop.Costing(jump),
            $"open in the air {openBefore}, on the ground for good ({settled:0.0} s after the first touch) {openAfter}; the jump (which takes {jump * 100f:0.0} stamina itself): {hop}");

        // Opened standing, before the jump.
        yield return BackHome(home);
        yield return TapC();
        bool openStanding = DeployKey.opened != null;
        yield return new WaitForSeconds(0.6f);
        bool stillOpen = DeployKey.opened != null;
        Flight opened = new Flight();
        yield return Hop(opened);
        for (float until = Time.realtimeSinceStartup + 12f; Time.realtimeSinceStartup < until && !local.data.isGrounded;)
        {
            yield return null;
        }
        yield return new WaitForSeconds(0.6f);
        Check("C on the ground opens it for the next flight only", openStanding && stillOpen && opened.Glided > 0.2f && DeployKey.opened == null,
            $"open after the press {openStanding}, 0.6 s later {stillOpen}; the jump: {opened}; open after the landing {DeployKey.opened != null}");

        // In a menu (or typing: other mods' chats block the game's keys the same way) C does nothing. The pause menu stops a
        // solo climb's time; with others the time goes on: pressed once in each.
        yield return BackHome(home);
        yield return DropFrom(home, 80f);
        GUIManager.instance.pauseMenu.SetActive(true);
        yield return null;
        yield return null;
        bool stopped = Time.timeScale == 0f;
        yield return TapC();
        bool openStopped = DeployKey.opened != null;
        Time.timeScale = 1f;
        yield return TapC();
        Flight paused = new Flight();
        yield return Fly(paused, 0.3f);
        GUIManager.instance.pauseMenu.SetActive(false);
        yield return null;
        yield return null;
        yield return TapC();
        Flight resumed = new Flight();
        yield return Fly(resumed, 0.4f);
        Check("with a menu open C does nothing, and works again once it is closed", stopped && !openStopped && paused.NoGliding && resumed.AllGliding,
            $"menu open, time stopped {stopped}: open {openStopped}; menu open, time going on: {paused}; closed: {resumed}");

        // Put away and taken out again, it is folded.
        yield return SwitchAwayAndBack(gliderItem);
        Flight fresh = new Flight();
        yield return Fly(fresh, 0.4f);
        Check("put away and taken out again it is folded", DeployKey.Held(local) != null && fresh.NoGliding, fresh.ToString());
        Flight pulled = new Flight();
        yield return OpenAndFly(pulled, 0.3f);
        float extra = DeployKey.Held(local).extraOpeningCost * Ascents.climbStaminaMultiplier;
        Check("opening takes the game's extra stamina only where the game takes it: pulled out in the air, or opened a second time in one flight",
            Mathf.Abs(open.Opening) < extra * 0.25f && Mathf.Abs(last.Opening - extra) < extra * 0.25f && Mathf.Abs(pulled.Opening - extra) < extra * 0.25f,
            $"the game's extra {extra * 100f:0.0}; opened once in a flight {open.Opening * 100f:0.0}, a second time {last.Opening * 100f:0.0}, pulled out in the air {pulled.Opening * 100f:0.0}");
        yield return BackHome(home);

        // The switch off: the game's Glider.
        UltimateAscent.Plugin.GliderByKey.Value = false;
        yield return DropFrom(home, 60f);
        Flight automatic = new Flight();
        yield return Fly(automatic, 1f);
        Check("with its setting off it glides by itself, as in the game", automatic.AllGliding && !DeployKey.ToldFolded(PhotonNetwork.LocalPlayer) && !PhotonNetwork.LocalPlayer.CustomProperties.ContainsKey(DeployKey.OpenKey), automatic.ToString());
        UltimateAscent.Plugin.GliderByKey.Value = true;
        yield return BackHome(home);
    }

    /// <summary>A jump where the scout stands, watched until they are down again (at most 1.5 s).</summary>
    private IEnumerator Hop(Flight flight)
    {
        Character local = Local;
        Rest();
        local.photonView.RPC("JumpRpc", RpcTarget.All, false);
        for (float until = Time.realtimeSinceStartup + 1.5f; Time.realtimeSinceStartup < until && local.data.isGrounded;)
        {
            yield return null;
        }
        // The jump itself uses stamina: counted from here.
        yield return Fly(flight, 1.5f);
    }

    private static byte SlotOf(Item item)
    {
        ItemSlot[] slots = Local.player.itemSlots;
        for (byte i = 0; i < slots.Length; i++)
        {
            if (!slots[i].IsEmpty() && slots[i].prefab != null && slots[i].prefab.itemID == item.itemID)
            {
                return i;
            }
        }
        return 0;
    }

    private IEnumerator SwitchAwayAndBack(Item item)
    {
        Character local = Local;
        byte slot = SlotOf(item);
        local.refs.items.lastEquippedSlotTime = 0f;
        local.refs.items.EquipSlot(Optionable<byte>.None);
        yield return new WaitForSeconds(0.15f);
        local.refs.items.lastEquippedSlotTime = 0f;
        local.refs.items.EquipSlot(Optionable<byte>.Some(slot));
        for (float until = Time.realtimeSinceStartup + 2f; Time.realtimeSinceStartup < until && DeployKey.Held(local) == null;)
        {
            yield return null;
        }
        yield return new WaitForFixedUpdate();
    }

    private IEnumerator ParachuteKeyCheck(Vector3 home, Item gliderItem)
    {
        Character local = Local;
        if (DeployKey.Held(local) == null)
        {
            yield return SpawnIntoHand(gliderItem);
        }
        Backpack parachute = SpawnInFront(AutoParachute.Template, 1.4f)?.GetComponent<Backpack>();
        yield return new WaitForSeconds(0.6f);
        if (parachute != null)
        {
            local.refs.items.lastEquippedSlotTime = 0f;
            parachute.Wear(local);
        }
        for (float until = Time.realtimeSinceStartup + 4f; Time.realtimeSinceStartup < until && !AutoParachute.Wears(local);)
        {
            yield return null;
        }
        if (!AutoParachute.Wears(local))
        {
            Fail("an Auto-Parachute can be put on");
            yield break;
        }
        yield return new WaitForSeconds(0.3f);
        if (DeployKey.Held(local) == null)
        {
            yield return SpawnIntoHand(gliderItem);
        }
        ItemInstanceData Data() => local.player.backpackSlot.data;
        void Full() => AutoParachute.SetCharges(Data(), AutoParachute.Charges);
        int Left() => AutoParachute.ChargesLeft(Data());
        CharacterBalloons balloons = local.refs.balloons;
        int cost = AutoParachute.Cost;

        // As it comes: the parachute opens by itself, the Glider with C. Gliding, the parachute stays shut (also far below
        // the top of a high launch); the Glider folded, it saves the scout.
        Full();
        yield return DropFrom(home, 90f);
        Flight falling = new Flight();
        yield return Fly(falling, 0.5f);
        yield return TapC();
        Flight gliding = new Flight();
        yield return Fly(gliding, 1.5f, tireless: true, () => AutoParachute.airTop = Mathf.Max(AutoParachute.airTop, local.Center.y + 30f));
        int leftGliding = Left();
        yield return TapC();
        float foldedAt = Time.time;
        for (float until = Time.realtimeSinceStartup + 3f; Time.realtimeSinceStartup < until && !balloons._isParachuteOpen && !local.data.isGrounded;)
        {
            yield return null;
        }
        float after = Time.time - foldedAt;
        Check("the Glider in the hands and the parachute on the back: C opens the Glider, and the parachute stays shut while it glides",
            falling.NoGliding && !falling.Parachute && gliding.AllGliding && !gliding.Parachute && leftGliding == AutoParachute.Charges, $"{gliding}; {leftGliding} charges left");
        Check("by default the parachute still opens by itself once the Glider is folded", balloons._isParachuteOpen && after < 1.2f && Left() == AutoParachute.Charges - cost,
            $"open {balloons._isParachuteOpen} {after:0.00} s after folding, {Left()} charges left (one opening costs {cost})");
        yield return BackHome(home);
        yield return new WaitForSeconds(0.5f);

        // By default C does nothing to it.
        local.refs.items.EquipSlot(Optionable<byte>.None);
        yield return new WaitForSeconds(0.3f);
        Full();
        yield return DropFrom(home, 60f);
        yield return TapParachute();
        Flight early = new Flight();
        yield return Fly(early, 0.6f);
        Check("by default C does not open the parachute", !early.Parachute && Left() == AutoParachute.Charges, early.ToString());
        yield return BackHome(home);
        yield return new WaitForSeconds(0.5f);

        // Its own setting on: only with C.
        UltimateAscent.Plugin.ParachuteByKey.Value = true;
        yield return new WaitForSeconds(0.2f);
        Full();
        yield return TapParachute();
        bool openStanding = balloons._isParachuteOpen;
        int leftStanding = Left();
        yield return DropFrom(home, 110f);
        Flight long3 = new Flight();
        yield return Fly(long3, 3f);
        int leftFalling = Left();
        yield return TapParachute();
        bool opened = balloons._isParachuteOpen;
        int leftOpened = Left();
        Flight carried = new Flight();
        yield return Fly(carried, 0.8f);
        yield return TapParachute();
        bool stillOpen = balloons._isParachuteOpen;
        int leftAgain = Left();
        Check("with its setting on the parachute never opens by itself", !openStanding && leftStanding == AutoParachute.Charges && !long3.Parachute && long3.Down > AutoParachute.OpenAfterFall && long3.Seconds > 2f && leftFalling == AutoParachute.Charges,
            $"{long3}; {leftFalling} charges left; C on the ground: open {openStanding}, {leftStanding} charges left");
        Check("C opens it, for the usual charges, and another press changes nothing", opened && leftOpened == AutoParachute.Charges - cost && stillOpen && leftAgain == leftOpened && carried.Down < long3.Down * 0.6f,
            $"open {opened}, {leftOpened} charges left (one opening costs {cost}); pressed again: open {stillOpen}, {leftAgain} left; {carried.Down:0.0} m down in the next {carried.Seconds:0.0} s");
        yield return BackHome(home);
        Check("it folds on landing", !balloons._isParachuteOpen, $"open {balloons._isParachuteOpen}");

        // Both on C: the Glider in the hands has it.
        yield return SwitchAwayAndBack(gliderItem);
        Full();
        yield return DropFrom(home, 100f);
        yield return Fly(new Flight(), 0.4f);
        yield return TapC();
        Flight both = new Flight();
        yield return Fly(both, 1f, tireless: true);
        yield return TapC();
        Flight fallen = new Flight();
        yield return Fly(fallen, 1.5f);
        Check("both on C: with the Glider in the hands C opens and folds the Glider, never the parachute", both.AllGliding && !both.Parachute && fallen.NoGliding && !fallen.Parachute && Left() == AutoParachute.Charges,
            $"first press: {both}; second: {fallen}; {Left()} charges left");
        yield return BackHome(home);

        if (OwnKeys.Parachute.Path != OwnKeys.Glider.Path)
        {
            yield return ApartKeysCheck(home, gliderItem, Full, Left);
        }

        // The Glider gliding by itself (its setting off) has no use for C: then it is the parachute's.
        UltimateAscent.Plugin.GliderByKey.Value = false;
        Full();
        yield return DropFrom(home, 60f);
        Flight byItself = new Flight();
        yield return Fly(byItself, 0.8f);
        yield return TapParachute();
        Check("the Glider's setting off and the parachute's on: the Glider glides by itself, C opens the parachute", byItself.AllGliding && !byItself.Parachute && balloons._isParachuteOpen && Left() == AutoParachute.Charges - cost,
            $"{byItself}; after C: parachute open {balloons._isParachuteOpen}, {Left()} charges left");
        UltimateAscent.Plugin.GliderByKey.Value = true;
        UltimateAscent.Plugin.ParachuteByKey.Value = false;
        yield return BackHome(home);
    }

    /// <summary>The parachute with a key of its own: it opens with the Glider folded in the hands, and gliding too, and then folds it.</summary>
    private IEnumerator ApartKeysCheck(Vector3 home, Item gliderItem, Action full, Func<int> left)
    {
        Character local = Local;
        CharacterBalloons balloons = local.refs.balloons;
        if (DeployKey.Held(local) == null)
        {
            yield return SpawnIntoHand(gliderItem);
        }
        full();
        yield return DropFrom(home, 110f);
        yield return Fly(new Flight(), 0.4f);
        yield return TapC();
        Flight glides = new Flight();
        yield return Fly(glides, 0.8f, tireless: true);
        int leftGliding = left();
        yield return TapParachute();
        bool opens = balloons._isParachuteOpen, folds = DeployKey.opened == null;
        Flight under = new Flight();
        yield return Fly(under, 0.6f);
        yield return BackHome(home);
        yield return new WaitForSeconds(0.5f);
        full();
        yield return DropFrom(home, 110f);
        yield return Fly(new Flight(), 0.4f);
        yield return TapParachute();
        bool withFolded = DeployKey.Held(local) != null && DeployKey.opened == null && balloons._isParachuteOpen;
        Check("each with a key of its own: the Glider's opens the Glider only; the parachute's opens the parachute, with the Glider folded in the hands or gliding, and folds it",
            glides.AllGliding && !glides.Parachute && leftGliding == AutoParachute.Charges && opens && folds && under.Glided == 0f && withFolded,
            $"the Glider's {KeyOf(OwnKeys.Glider)}: {glides}, {leftGliding} charges left; the parachute's {KeyOf(OwnKeys.Parachute)}: open {opens}, the Glider folded {folds}, then {under}; with it folded: open {withFolded}");
        yield return BackHome(home);
        yield return new WaitForSeconds(0.5f);
    }

    /// <summary>On a gamepad, which has no C, the Glider opens by itself with the setting on too; back at the keyboard it waits for C again.</summary>
    private IEnumerator GamepadGliderCheck(Vector3 home, Item gliderItem)
    {
        Character local = Local;
        if (DeployKey.Held(local) == null)
        {
            yield return SpawnIntoHand(gliderItem);
        }
        InputScheme before = InputHandler.GetCurrentUsedInputScheme();
        Gamepad pad = InputSystem.AddDevice<Gamepad>("UltimateAscentTestPad");
        Flight onPad = new Flight();
        InputScheme then = before;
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
            yield return DropFrom(home, 60f);
            yield return Fly(onPad, 0.8f);
        }
        finally
        {
            InputSystem.RemoveDevice(pad);
        }
        yield return BackHome(home);
        for (float until = Time.realtimeSinceStartup + 3f; Time.realtimeSinceStartup < until && InputHandler.GetCurrentUsedInputScheme() != InputScheme.KeyboardMouse;)
        {
            yield return TapC();
            yield return new WaitForSeconds(0.1f);
        }
        InputScheme back = InputHandler.GetCurrentUsedInputScheme();
        yield return new WaitForSeconds(0.2f);
        if (DeployKey.opened != null)
        {
            yield return TapC();
        }
        yield return DropFrom(home, 60f);
        Flight atKeys = new Flight();
        yield return Fly(atKeys, 0.6f);
        yield return BackHome(home);
        if (then != InputScheme.Gamepad)
        {
            Info("the gamepad part is skipped", $"the game did not switch to the test's gamepad ({before} -> {then})");
            yield break;
        }
        Check("on a gamepad (no C there) the Glider opens by itself; at the keyboard it waits for C again", onPad.AllGliding && back == InputScheme.KeyboardMouse && atKeys.NoGliding,
            $"input {before} -> {then} -> {back}; gamepad: {onPad}; keyboard: {atKeys}");
    }
}
