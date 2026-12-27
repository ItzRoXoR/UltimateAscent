using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using Peak;
using Photon.Pun;
using UltimateAscent.Core;
using UltimateAscent.Features;
using UnityEngine;
using UnityEngine.InputSystem;
using Zorro.Core;

namespace UltimateAscent.SmokeTest;

/// <summary>
/// The way to the Nadir with charred gems (gemstatue): burned in a backpack, the Strange Gem goes back on the statue on the
/// peak and the four gems into it, E held as a player does; it makes Scout's Honor, and a charred Scout's Honor still takes
/// the climb to the Nadir.
/// </summary>
internal sealed partial class Runner
{
    /// <summary>
    /// The zombies on the peak (17) taken away as they come: they are not what is tested. (Not in their first frame: the
    /// game names them in the next, and fails on one already gone.)
    /// </summary>
    private static void ClearZombies()
    {
        foreach (MushroomZombie zombie in FindObjectsByType<MushroomZombie>(FindObjectsSortMode.None).Where(z => z != null && z.photonView.IsMine && z.gameObject.name.StartsWith("Zombie")))
        {
            PhotonNetwork.Destroy(zombie.gameObject);
        }
    }

    /// <summary>A place to stand in front of the statue on the peak, on level ground, seeing the spot its gem lies on.</summary>
    private static Vector3 InFrontOf(ScoutStatue statue)
    {
        Vector3 gemAt = statue.gemSpot.position;
        for (int k = 0; k < 24; k++)
        {
            Vector3 beside = Quaternion.Euler(0f, k * 15f, 0f) * statue.transform.forward * 1.7f;
            if (Physics.Raycast(new Vector3(gemAt.x, gemAt.y + 1.5f, gemAt.z) + beside, Vector3.down, out RaycastHit floor, 6f, HelperFunctions.terrainMapMask) && floor.normal.y > 0.8f
                && !Physics.CheckSphere(floor.point + Vector3.up * 1.1f, 0.45f, HelperFunctions.terrainMapMask))
            {
                return floor.point + Vector3.up * 1.1f;
            }
        }
        return gemAt + statue.transform.forward * 1.7f + Vector3.up;
    }

    /// <summary>What is in the hand held to the statue: looked at where its box is met first (what is offered there told), then E held until it is in.</summary>
    private IEnumerator HoldTo(ScoutStatue statue, Action<string, bool> seen)
    {
        Character local = Local;
        Collider box = statue.GetComponentsInChildren<Collider>().FirstOrDefault(c => c.enabled && !c.isTrigger);
        Vector3 aim = box != null ? box.bounds.center : statue.Center();
        void Aim()
        {
            LookAtPoint(local, aim);
            ClearZombies();
        }
        for (float until = Time.time + 1.2f; Time.time < until;)
        {
            Aim();
            yield return null;
        }
        IInteractible met = Interaction.instance.bestInteractable;
        seen(met != null ? $"{met.GetName()}: {met.GetInteractionText()}" : "nothing", ReferenceEquals(met, statue) && statue.IsConstantlyInteractable(local));
        yield return null;
        yield return Tap(Key.E, Mathf.Max(statue.GetInteractTime(local), 0.5f) + 1f, Aim);
    }

    private IEnumerator GemStatueCheck()
    {
        Character local = Local;
        CharacterItems hands = local.refs.items;
        int climbed = Ascents._currentAscent;
        IEnumerator Wait(float most, Func<bool> done)
        {
            for (float until = Time.time + most; Time.time < until && !done();)
            {
                yield return null;
            }
        }
        void EmptyHands()
        {
            hands.lastEquippedSlotTime = 0f;
            hands.EquipSlot(Optionable<byte>.None);
            for (byte slot = 0; slot < local.player.itemSlots.Length; slot++)
            {
                local.player.EmptySlot(Optionable<byte>.Some(slot));
            }
            local.player.EmptySlot(Optionable<byte>.Some((byte)250));
        }
        Ascents._currentAscent = 17;
        HostOptions.Invalidate();
        Action calm = CalmForMeasuring();
        Protect(true);
        EmptyHands();
        try
        {
            if (Singleton<MapHandler>.Instance.GetCurrentSegment() < Segment.TheKiln)
            {
                MapHandler.JumpToSegment(Segment.TheKiln);
                yield return new WaitForSeconds(8f);
            }
            Transform summit = PeakHill.Summit();
            ScoutStatue statue = summit == null ? null
                : FindObjectsByType<ScoutStatue>(FindObjectsSortMode.None).Where(s => s != null).OrderBy(s => Vector3.Distance(s.transform.position, summit.position)).FirstOrDefault();
            if (statue == null)
            {
                Fail("the statue the gems go in, on the peak", summit == null ? "no summit" : "none");
                yield break;
            }
            yield return WarpOnto(InFrontOf(statue));
            ClearZombies();
            yield return UntilUp(local);

            // The gems and Scout's Honor in a backpack that an explosion chars, everything in it with it.
            string honor = SingletonAsset<ItemDatabase>.Instance.itemLookup.Values.First(i => i != null && i.CompareTag("ScoutsHonor")).gameObject.name;
            string[] kinds = { "Strange Gem", "Amulet_Healing", "Amulet_SuperJump", "Amulet_InfiniteStamina", "Amulet_Clone", honor };
            Backpack bag = SpawnInFront(ItemByName("Backpack"), 0.9f).GetComponent<Backpack>();
            yield return new WaitForSeconds(0.5f);
            if (bag.data == null)
            {
                NewData(bag);
            }
            Pack(bag.data, kinds);
            yield return new WaitForSeconds(0.3f);
            A17_LavaAndBlastCooking.Enter();
            try
            {
                bag.cooking.FinishCooking();
            }
            finally
            {
                A17_LavaAndBlastCooking.Leave(null);
            }
            yield return new WaitForSeconds(0.6f);
            Info("in the charred backpack", $"the backpack {BurnedItems.CookedLevel(bag.data)}: {InsideOf(bag.data)}");
            // The statue's own Strange Gem is taken off it (the charred one is to take its place).
            yield return Wait(5f, () => statue.spawnedGem_master != null);
            string itsOwn = statue.spawnedGem_master != null ? LookOf(statue.spawnedGem_master.GetComponent<Item>()) : "nothing";
            if (statue.spawnedGem_master != null)
            {
                hands.lastEquippedSlotTime = 0f;
                statue.spawnedGem_master.GetComponent<Item>().Interact(local);
                yield return Wait(3f, () => local.data.currentItem != null && statue.spawnedGem_master == null);
                yield return new WaitForSeconds(0.4f);
            }
            Info("taken off the statue", $"{itsOwn}; on it now: {(statue.spawnedGem_master != null ? "still one" : "nothing")}");
            EmptyHands();
            yield return new WaitForSeconds(0.4f);
            // What is in it: the four gems, and the Strange Gem on it.
            int In() => statue.hasAmulets.Count(a => a != -1) + (statue.spawnedGem_master != null ? 1 : 0);
            IEnumerator TakeOut(byte slot)
            {
                hands.lastEquippedSlotTime = 0f;
                if (bag.GetComponent<BackpackVisuals>().TryGetSpawnedItem(slot, out Item inside))
                {
                    inside.Interact(local);
                }
                yield return Wait(3f, () => local.data.currentItem != null);
                yield return new WaitForSeconds(0.5f);
            }
            for (byte slot = 0; slot < 5; slot++)
            {
                yield return TakeOut(slot);
                Item gem = local.data.currentItem;
                string look = LookOf(gem);
                bool black = gem != null && BurnedItems.CookedLevel(gem) == 5;
                int before = In();
                bool offered = false;
                string prompt = "nothing";
                yield return HoldTo(statue, (said, takes) =>
                {
                    prompt = said;
                    offered = takes;
                    if (slot == 1)
                    {
                        Screenshot("gemstatue-charred-gem");
                    }
                });
                yield return Wait(4f, () => In() > before && local.data.currentItem == null);
                Check($"the statue on the peak takes a charred {kinds[slot]} (17)", black && offered && In() == before + 1 && local.data.currentItem == null,
                    $"{look}; looking at it: '{prompt}'; in it and on it {before} -> {In()} ({string.Join(" ", statue.hasAmulets)}), in the hands then: {(local.data.currentItem != null ? local.data.currentItem.GetItemName() : "nothing")}");
                if (In() == before)
                {
                    EmptyHands();
                    yield return new WaitForSeconds(0.4f);
                }
            }
            yield return Wait(10f, () => statue.spawnedGem_master != null && statue.spawnedGem_master.CompareTag("ScoutsHonor"));
            yield return new WaitForSeconds(0.5f);
            GameObject made = statue.spawnedGem_master;
            LookAtPoint(local, statue.gemSpot.position);
            yield return new WaitForSeconds(0.4f);
            Screenshot("gemstatue-scouts-honor");
            yield return null;
            Check("with four charred gems in it the statue makes Scout's Honor", made != null && made.CompareTag("ScoutsHonor"), made != null ? LookOf(made.GetComponent<Item>()) : "nothing on it");

            // A charred Scout's Honor opens the way.
            yield return TakeOut(5);
            Item key = local.data.currentItem;
            string keyLook = LookOf(key);
            bool charred = key != null && BurnedItems.CookedLevel(key) == 5 && key.CompareTag("ScoutsHonor");
            ClearZombies();
            if (key != null)
            {
                key.StartUsePrimary();
                for (float until = Time.time + 15f; Time.time < until && key != null && !key.finishedCast;)
                {
                    key.ContinueUsePrimary();
                    yield return null;
                }
            }
            yield return Wait(30f, () => Map.InNadir && !LoadingScreenHandler.loading);
            yield return new WaitForSeconds(3f);
            Screenshot("gemstatue-nadir");
            yield return null;
            Check("a charred Scout's Honor still opens the way to the Nadir (17)", charred && Map.InNadir, $"{keyLook}; then in the {Map.CurrentPlace}, the Nadir {Map.InNadir}");
        }
        finally
        {
            Ascents._currentAscent = climbed;
            HostOptions.Invalidate();
            calm();
        }
    }
}
