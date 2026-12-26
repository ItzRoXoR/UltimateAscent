using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using Peak;
using Photon.Pun;
using UltimateAscent.Core;
using UltimateAscent.Features;
using UnityEngine;
using Zorro.Core;

namespace UltimateAscent.SmokeTest;

/// <summary>Light in the white fog a small spirit leaves a scout in (17; the user, 2026-12-25): one sees 4 m instead of 2 m.</summary>
internal sealed partial class Runner
{
    /// <summary>
    /// The white fog as a spirit leaves it, with a Lantern and a Candle in the hand, out and burning, and a burning Portable
    /// Stove; how far one sees read off the picture (cards), without a light and with a burning Lantern lying behind the scout; the
    /// same within the upper fog; and a real spirit, for a scout with a burning Lantern in the hand.
    /// </summary>
    private IEnumerator WhiteFogLight()
    {
        Character local = Local;
        int climbed = Ascents._currentAscent;
        float[] usual = (float[])CardsAt.Clone();
        List<GameObject> made = new List<GameObject>();
        Harmony stoves = null;
        Action calm = CalmForMeasuring();
        Protect(true);
        bool running = true;
        IEnumerator NoGhosts()
        {
            while (running)
            {
                GloomSpirits.Wait = 60f;
                if (GhostBallSpawner.Instance != null)
                {
                    GhostBallSpawner.Instance.tick = 0f;
                    if (GhostBallSpawner.Instance.currentGhostBall != null)
                    {
                        PhotonNetwork.Destroy(GhostBallSpawner.Instance.currentGhostBall.gameObject);
                    }
                }
                yield return null;
            }
        }
        void On(int ascent)
        {
            Ascents._currentAscent = ascent;
            HostOptions.Invalidate();
        }
        // As a spirit leaves it behind, whole at once; and gone.
        IEnumerator White(float seconds)
        {
            GloomSpirits.BlindCloses = 0.3f;
            GloomSpirits.BlindUntil = Time.time + seconds;
            yield return new WaitForSeconds(seconds > 0f ? 1.2f : 1f);
        }
        try
        {
            On(17);
            yield return UntilUp(local);
            yield return ToTheGloom();
            if (!Map.InGloom)
            {
                Info("light in the white fog is skipped", $"no Gloom on this map ({Map.CurrentPlace}); run with -Biome MS");
                yield break;
            }
            StartCoroutine(NoGhosts());
            float surface = GloomUpperFog.SleepyFogTop;
            Vector3 floor = Vector3.zero, way = Vector3.zero;
            IEnumerable<Vector3> spots = FindObjectsByType<StatusFieldGloom>(FindObjectsSortMode.None).Where(f => f.isActiveAndEnabled).Select(f => f.transform.position);
            if (!spots.Any(near => GhostLane(near, 10f, out floor, out way, out _, at => at.y + 3f < surface)))
            {
                Fail("open ground in the sleepy fog");
                yield break;
            }
            yield return WarpOnto(floor + Vector3.up * 1.1f);
            LookAtPoint(local, floor + way * 6f + Vector3.up * 1.5f);

            // In the hand.
            foreach (string name in new[] { "Lantern", "Candle" })
            {
                Item lamp = ItemByName(name);
                yield return SpawnIntoHand(lamp);
                if (held == null)
                {
                    Fail($"a {name} in the hand");
                    continue;
                }
                yield return White(60f);
                float unlit = GloomSpirits.Sees;
                Burn(held, true);
                yield return new WaitForSeconds(1.6f);
                float burning = GloomSpirits.Sees;
                if (name == "Lantern")
                {
                    Screenshot("whitelamp-hand");
                    yield return new WaitForSeconds(0.3f);
                }
                Burn(held, false);
                yield return new WaitForSeconds(1.6f);
                Check($"in the white fog one sees 2 m, and 4 m while a {name} burns in the hand (17)", GloomSpirits.Blind >= 1f && GloomUpperFog.Drawn <= 0f && Mathf.Abs(unlit - 2f) < 0.01f && Mathf.Abs(burning - 4f) < 0.01f && Mathf.Abs(GloomSpirits.Sees - 2f) < 0.01f,
                    $"unlit {unlit:0.00} m, burning {burning:0.00} m, out again {GloomSpirits.Sees:0.00} m; white {GloomSpirits.Blind:0.00}, the upper fog {GloomUpperFog.Drawn:0.00}");
                yield return PutAway(lamp);
            }

            // Off the picture: without a light, and with a Lantern lying behind the scout, where neither it nor its glow is in the way.
            new[] { 0.9f, 1.3f, 1.5f, 1.7f, 2f, 2.2f, 2.5f, 2.8f, 3f, 3.3f, 3.6f, 4f, 4.3f, 5f, 6f, 7f, 8f, 10f }.CopyTo(CardsAt, 0);
            cardsClear = null;
            yield return White(0f);
            yield return ReadCards(true);
            yield return White(60f);
            yield return ReadCards(false, "whitelamp-2m");
            Check("off the picture: without a light nothing is seen beyond 2 m (17)", CardsBetween(0.9f, 1.5f, 0.65f, 1.3f, 2) && CardsBetween(2f, 10f, -0.05f, 0.05f, 12), $"left of the difference between white and black, in %: {CardsText()}");
            yield return SpawnIntoHand(ItemByName("Lantern"));
            Burn(held, true);
            yield return new WaitForSeconds(0.6f);
            byte slot = local.refs.items.currentSelectedSlot.Value;
            ItemInstanceData data = local.player.GetItemSlot(slot).data;
            local.refs.items.photonView.RPC("DropItemRpc", RpcTarget.All, 0f, slot, held.transform.position, Vector3.zero, held.transform.rotation, data, false);
            yield return new WaitForSeconds(0.8f);
            Item lying = Item.ALL_ITEMS.FirstOrDefault(i => i != null && i.data == data && i.itemState == ItemState.Ground);
            held = null;
            if (lying == null)
            {
                Fail("a burning Lantern lying there");
                yield break;
            }
            made.Add(lying.gameObject);
            lying.rig.isKinematic = true;
            lying.transform.position += local.Center - way * 2f - LightOf(lying).position;
            yield return White(0f);
            yield return ReadCards(true);
            yield return White(60f);
            yield return new WaitForSeconds(0.5f);
            yield return ReadCards(false, "whitelamp-4m");
            Check("off the picture: with a burning Lantern close by one sees up to 4 m, and nothing beyond (17)", CardsBetween(0.9f, 3f, 0.65f, 1.3f, 6) && CardsBetween(4f, 10f, -0.05f, 0.05f, 5), $"{GloomSpirits.Sees:0.00} m; left of the difference between white and black, in %: {CardsText()}");

            // Farther off it helps less, as in the upper fog.
            List<string> steps = new List<string>();
            bool right = true;
            foreach ((float off, float expected) in new[] { (5f, 4f), (10f, 3f), (14f, 2f) })
            {
                lying.transform.position += local.Center + way * off - LightOf(lying).position;
                yield return new WaitForSeconds(1.3f);
                right &= Mathf.Abs(GloomSpirits.Sees - expected) < 0.15f;
                steps.Add($"{Vector3.Distance(LightOf(lying).position, local.Center):0.0} m off: {GloomSpirits.Sees:0.00} m");
            }
            Check("a burning Lantern farther off helps less, none from 12.5 m on (17)", right, string.Join("; ", steps));

            // Within the upper fog.
            On(18);
            GloomUpperFog.ForTests = true;
            lying.transform.position += local.Center - way * 2f - LightOf(lying).position;
            yield return new WaitForSeconds(GloomUpperFog.FadeSeconds + 1.5f);
            float upper = GloomUpperFog.Radius;
            Screenshot("whitelamp-both");
            yield return new WaitForSeconds(0.3f);
            Check("within the upper fog the white one stays the nearer: 4 m with a light, of the upper one's 9 m (18)", Mathf.Abs(upper - 9f) < 0.01f && Mathf.Abs(GloomSpirits.Sees - 4f) < 0.01f && GloomSpirits.White.WallShown, $"upper {upper:0.0} m, white {GloomSpirits.Sees:0.0} m");
            GloomUpperFog.ForTests = null;
            On(17);
            PhotonNetwork.Destroy(lying.gameObject);
            yield return White(0f);
            yield return new WaitForSeconds(2f);

            // A Portable Stove, set up from the hand.
            stoves = WatchStoves("whitestove");
            yield return SetUpStove(ItemByName("PortableStovetopItem"), floor - way * 1.5f, way, climbed);
            if (setUp != null)
            {
                Campfire fire = setUp;
                made.Add(fire.gameObject);
                On(17);
                yield return White(60f);
                yield return new WaitForSeconds(0.5f);
                bool lit = fire.Lit;
                float burning = GloomSpirits.Sees;
                yield return BurnOut(fire);
                yield return new WaitForSeconds(1.5f);
                Check("a burning Portable Stove does the same, until it is out (17)", lit && Mathf.Abs(burning - 4f) < 0.01f && !fire.Lit && Mathf.Abs(GloomSpirits.Sees - 2f) < 0.01f, $"burning {lit}: {burning:0.00} m; out {!fire.Lit}: {GloomSpirits.Sees:0.00} m");
            }
            yield return White(0f);

            // A real spirit, for a scout with a burning Lantern in the hand.
            yield return WarpOnto(floor + Vector3.up * 1.1f);
            yield return SpawnIntoHand(ItemByName("Lantern"));
            if (held != null)
            {
                Burn(held, true);
                yield return new WaitForSeconds(0.8f);
                Protect(false);
                GloomSpirits.Call(local);
                FlightLog log = new FlightLog();
                yield return Follow(log);
                float atEnd = GloomSpirits.Sees, white = GloomSpirits.Blind;
                yield return new WaitForSeconds(1f);
                Screenshot("whitelamp-spirit");
                yield return new WaitForSeconds(0.3f);
                Check("after a real spirit a scout with a burning Lantern in the hand sees 4 m in its white fog (17)", log.Took && white >= 1f && Mathf.Abs(atEnd - 4f) < 0.05f && Mathf.Abs(GloomSpirits.Sees - 4f) < 0.01f && GloomSpirits.Blind >= 1f,
                    $"as it ended {atEnd:0.00} m, white {white:0.00}; 1.3 s later {GloomSpirits.Sees:0.00} m; in the hand {(local.data.currentItem != null ? local.data.currentItem.name : "nothing")}");
                Protect(true);
                yield return PutAway(ItemByName("Lantern"));
            }
        }
        finally
        {
            running = false;
            stoves?.UnpatchSelf();
            usual.CopyTo(CardsAt, 0);
            cardsClear = null;
            GloomUpperFog.ForTests = null;
            GloomSpirits.BlindUntil = 0f;
            Ascents._currentAscent = climbed;
            HostOptions.Invalidate();
            Protect(true);
            foreach (GameObject left in made.Where(m => m != null))
            {
                Destroy(left);
            }
            calm();
        }
        yield return UntilUp(local);
    }
}
