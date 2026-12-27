using System.Collections;
using System.Collections.Generic;
using System.Linq;
using Photon.Pun;
using UltimateAscent.Features;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;
using Zorro.Core;
using Status = CharacterAfflictions.STATUSTYPE;

namespace UltimateAscent.SmokeTest;

/// <summary>
/// How low above the ground a fall can still be saved with the Glider (lateglider): the game's own pulled out of its slot
/// with the slot's key, and the mod's, held folded and opened with C.
/// </summary>
internal sealed partial class Runner
{
    /// <summary>One fall from 40 m with a key pressed on the way down.</summary>
    private sealed class Rescue
    {
        internal float Above, Speed, InHand = -1f, Glides = -1f, GlidesAt, Counted, Landing, Injury;
        internal bool HadIt, StillHasIt;

        public override string ToString() => $"{Above:0.0} m above the ground at {Speed:0.0} m/s: in the hands after {(InHand < 0f ? "-" : $"{InHand * 1000f:0} ms")}, gliding after {(Glides < 0f ? "-" : $"{Glides * 1000f:0} ms, {GlidesAt:0.0} m up")}; landed at {Landing:0.0} m/s with {Counted:0.00} s of falling counted: {Injury * 100f:0.#} injury (had the Glider {HadIt}, has it after the landing {StillHasIt})";
    }

    private static bool HasGlider(Item glider, out byte slot)
    {
        slot = SlotOf(glider);
        ItemSlot its = Local.player.GetItemSlot(slot);
        return !its.IsEmpty() && its.prefab != null && its.prefab.itemID == glider.itemID;
    }

    /// <summary>The Glider in its slot (the game's way: pulled out with the slot's key) or in the hands, folded (C); height 0: no key.</summary>
    private IEnumerator FallAndRescue(Rescue made, Vector3 home, Item gliderItem, bool gamesWay, float height)
    {
        Character local = Local;
        Protect(true);
        yield return BackHome(home);
        yield return UntilUp(local);
        // A fall that hurts drops everything from ascent 13: a new one then.
        if (!HasGlider(gliderItem, out byte slot))
        {
            yield return SpawnIntoHand(gliderItem);
        }
        made.HadIt = HasGlider(gliderItem, out slot);
        UltimateAscent.Plugin.GliderByKey.Value = !gamesWay;
        local.refs.items.lastEquippedSlotTime = 0f;
        local.refs.items.EquipSlot(gamesWay ? Optionable<byte>.None : Optionable<byte>.Some(slot));
        yield return new WaitForSeconds(0.6f);
        Shield(true);
        Meter injury = new Meter(Status.Injury);
        yield return DropFrom(home, 40f);
        while (!local.data.isGrounded && local.Center.y > home.y + height)
        {
            yield return null;
        }
        made.Above = local.Center.y - home.y;
        made.Speed = -local.data.avarageVelocity.y;
        float pressed = Time.time;
        Keyboard keyboard = Keyboard.current ?? InputSystem.AddDevice<Keyboard>();
        if (height > 0f)
        {
            InputSystem.QueueStateEvent(keyboard, new KeyboardState(gamesWay ? (Key)((int)Key.Digit1 + slot) : KeyOf(OwnKeys.Glider)));
        }
        for (int frame = 0; Time.time < pressed + 8f && !local.data.isGrounded; frame++)
        {
            made.Landing = -local.data.avarageVelocity.y;
            made.Counted = local.data.sinceGrounded;
            yield return null;
            if (frame == 2)
            {
                InputSystem.QueueStateEvent(keyboard, new KeyboardState());
            }
            if (made.InHand < 0f && DeployKey.Held(local) != null)
            {
                made.InHand = Time.time - pressed;
            }
            if (made.Glides < 0f && DeployKey.Gliding(local))
            {
                made.Glides = Time.time - pressed;
                made.GlidesAt = local.Center.y - home.y;
            }
        }
        InputSystem.QueueStateEvent(keyboard, new KeyboardState());
        yield return new WaitForSeconds(0.4f);
        injury.Stop();
        made.Injury = injury.Total;
        made.StillHasIt = HasGlider(gliderItem, out _);
        Protect(true);
    }

    private IEnumerator LateGliderCheck()
    {
        Character local = Local;
        Item gliderItem = ItemByName("Glider");
        Protect(true);
        yield return UntilUp(local);
        Vector3 home = local.Center;
        bool was = UltimateAscent.Plugin.GliderByKey.Value;
        BepInEx.Configuration.ConfigFile file = UltimateAscent.Plugin.Instance.Config;
        bool saves = file.SaveOnConfigSet;
        file.SaveOnConfigSet = false;
        InputSettings.BackgroundBehavior background = InputSystem.settings.backgroundBehavior;
        InputSystem.settings.backgroundBehavior = InputSettings.BackgroundBehavior.IgnoreFocus;
        float[] heights = { 16f, 8f, 4f, 2f };
        List<Rescue> game = new List<Rescue>(), key = new List<Rescue>();
        Rescue none = new Rescue();
        try
        {
            yield return FallAndRescue(none, home, gliderItem, false, 0f);
            Info("a fall from 40 m with the Glider held folded all the way", $"{none}; the game counts a fall as one that hurts from {local.refs.movement.fallDamageTime:0.00} s on");
            foreach (float height in heights)
            {
                Rescue one = new Rescue();
                yield return FallAndRescue(one, home, gliderItem, true, height);
                Info($"the game's Glider pulled out of its slot at {height:0} m", one.ToString());
                game.Add(one);
                Rescue other = new Rescue();
                yield return FallAndRescue(other, home, gliderItem, false, height);
                Info($"the Glider in the hands opened with C at {height:0} m", other.ToString());
                key.Add(other);
            }
            Check("a fall is saved with C no lower than with the game's Glider pulled out of its slot",
                none.Injury > 0.5f && game.Concat(key).All(r => r.HadIt) && Enumerable.Range(0, heights.Length).All(i => (game[i].Injury == 0f) == (key[i].Injury == 0f)),
                string.Join("; ", heights.Select((h, i) => $"{h:0} m: the game's {game[i].Injury * 100f:0.#} injury, C {key[i].Injury * 100f:0.#}")));
        }
        finally
        {
            UltimateAscent.Plugin.GliderByKey.Value = was;
            file.SaveOnConfigSet = saves;
            InputSystem.settings.backgroundBehavior = background;
            Protect(true);
        }
        yield return BackHome(home);
    }
}
