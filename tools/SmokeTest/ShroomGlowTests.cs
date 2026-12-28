using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using Peak;
using Peak.Afflictions;
using Photon.Pun;
using UltimateAscent.Core;
using UltimateAscent.Features;
using UnityEngine;
using Zorro.Core.Serizalization;
using Kind = Peak.Afflictions.Affliction.AfflictionType;

namespace UltimateAscent.SmokeTest;

/// <summary>A scout glowing after a Weird Shroom is a light in the Gloom's upper fog and in a spirit's white one (17, 18; the user, 2026-12-28).</summary>
internal sealed partial class Runner
{
    /// <summary>
    /// The mushroom in the hand and then eaten, in the white fog, with a real spirit, and in the upper fog (there read off the
    /// picture too); then another player's scout who glows, at several distances, and whose glow ends.
    /// </summary>
    private IEnumerator ShroomGlow()
    {
        Character local = Local;
        CharacterAfflictions mine = Afflictions;
        int climbed = Ascents._currentAscent;
        Item shroom = ItemByName(WildFoods.WeirdShroomPrefab);
        if (shroom == null)
        {
            Fail("the Weird Shroom in the item database");
            yield break;
        }
        List<GameObject> made = new List<GameObject>();
        Character second = null;
        StandIn aside = null;
        bool running = true, visited = false;
        Action calm = CalmForMeasuring();
        Protect(true);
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
                aside?.Stay();
                yield return null;
            }
        }
        void On(int ascent)
        {
            Ascents._currentAscent = ascent;
            HostOptions.Invalidate();
        }
        IEnumerator White(float seconds)
        {
            GloomSpirits.BlindCloses = 0.3f;
            GloomSpirits.BlindUntil = Time.time + seconds;
            yield return new WaitForSeconds(seconds > 0f ? 1.2f : 1f);
        }
        bool Glows(Character scout) => scout.refs.afflictions.HasAfflictionType(Kind.Glowing, out _);
        bool Shines(Character scout) => scout.refs.afflictions.afflictionList.OfType<Affliction_Glowing>().Any(g => g.pointLightInstance != null);
        // Eats the one in the hand; how long the glow then lasts.
        float lasts = 0f;
        IEnumerator Eats()
        {
            yield return EatHeld();
            lasts = TimeLeft(mine, Kind.Glowing);
            yield return new WaitForSeconds(1.3f);
        }
        IEnumerator Fades()
        {
            SkipTo(mine, 0.2f);
            yield return new WaitForSeconds(1.6f);
        }
        try
        {
            On(17);
            yield return UntilUp(local);
            yield return ToTheGloom();
            if (!Map.InGloom)
            {
                Info("a glowing scout in the Gloom's fogs is skipped", $"no Gloom on this map ({Map.CurrentPlace})");
                yield break;
            }
            StartCoroutine(NoGhosts());
            mine.RemoveAffliction(Kind.Glowing);
            float surface = GloomUpperFog.SleepyFogTop;
            Vector3 floor = Vector3.zero, way = Vector3.zero;
            IEnumerable<Vector3> spots = FindObjectsByType<StatusFieldGloom>(FindObjectsSortMode.None).Where(f => f.isActiveAndEnabled).Select(f => f.transform.position);
            if (!spots.Any(near => GhostLane(near, 10f, out floor, out way, out _, at => at.y + 3f < surface)))
            {
                Fail("open ground in the sleepy fog");
                yield break;
            }

            // A spirit's white fog.
            yield return WarpOnto(floor + Vector3.up * 1.1f);
            LookAtPoint(local, floor + way * 6f + Vector3.up * 1.5f);
            yield return SpawnIntoHand(shroom);
            if (held == null)
            {
                Fail("a Weird Shroom in the hand");
                yield break;
            }
            yield return White(90f);
            float uneaten = GloomSpirits.Sees;
            Screenshot("shroomglow-white-uneaten");
            yield return new WaitForSeconds(0.3f);
            yield return Eats();
            float eaten = GloomSpirits.Sees;
            bool glows = Glows(local), shines = Shines(local);
            Screenshot("shroomglow-white-eaten");
            yield return new WaitForSeconds(0.3f);
            yield return Fades();
            Check("in a spirit's white fog one sees 2 m with a Weird Shroom in the hand, 4 m glowing after eating it, and 2 m once the glow is over (17)",
                GloomSpirits.Blind >= 1f && GloomUpperFog.Drawn <= 0f && glows && shines && !Glows(local) && Mathf.Abs(uneaten - 2f) < 0.01f && Mathf.Abs(eaten - 4f) < 0.01f && Mathf.Abs(GloomSpirits.Sees - 2f) < 0.01f,
                $"in the hand {uneaten:0.00} m; eaten {eaten:0.00} m, glows {glows}, its light there {shines}, for {lasts:0.0} s more; over {GloomSpirits.Sees:0.00} m; white {GloomSpirits.Blind:0.00}");
            yield return White(0f);

            // A real one.
            yield return SpawnIntoHand(shroom);
            yield return Eats();
            Protect(false);
            GloomSpirits.Call(local);
            FlightLog log = new FlightLog();
            yield return Follow(log);
            float atEnd = GloomSpirits.Sees, white = GloomSpirits.Blind;
            yield return new WaitForSeconds(1f);
            Screenshot("shroomglow-spirit");
            yield return new WaitForSeconds(0.3f);
            Check("after a real spirit a glowing scout sees 4 m in its white fog (17)", log.Took && white >= 1f && Glows(local) && Mathf.Abs(atEnd - 4f) < 0.05f && Mathf.Abs(GloomSpirits.Sees - 4f) < 0.01f,
                $"as it ended {atEnd:0.00} m, white {white:0.00}; 1.3 s later {GloomSpirits.Sees:0.00} m; the glow {TimeLeft(mine, Kind.Glowing):0.0} s more");
            Protect(true);
            yield return White(0f);
            yield return Fades();
            yield return UntilUp(local);

            // The upper fog, over the swamp on a platform of one's own.
            On(18);
            GloomUpperFog.ForTests = false;
            Vector3 top = new Vector3(floor.x, GloomUpperFog.SleepyFogSurface + 20f, floor.z);
            made.Add(TestBlock("high stage", top + Vector3.down * 0.25f, new Vector3(18f, 0.5f, 18f), way));
            yield return WarpOnto(top - way * 7f + Vector3.up * 1.1f);
            local.data.lookValues = new Vector2(Quaternion.LookRotation(way).eulerAngles.y, 0f);
            yield return SpawnIntoHand(shroom);
            yield return new WaitForSeconds(GloomUpperFog.FadeSeconds + 0.5f);
            cardsClear = null;
            yield return ReadCards(true);
            GloomUpperFog.ForTests = true;
            yield return new WaitForSeconds(GloomUpperFog.FadeSeconds + 0.8f);
            uneaten = GloomUpperFog.Radius;
            yield return ReadCards(false, "shroomglow-upper-uneaten");
            string cards4 = CardsText();
            // (The mushroom's cap sways before the card at 10 m.)
            bool four = CardsBetween(1.5f, 3f, 0.8f, 1.1f, 3) && CardsBetween(4f, 9.5f, -0.08f, 0.08f, 7) && CardsBetween(12f, 15f, -0.08f, 0.08f, 2);
            yield return Eats();
            eaten = GloomUpperFog.Radius;
            (glows, shines) = (Glows(local), Shines(local));
            yield return ReadCards(false, "shroomglow-upper-eaten");
            string cards9 = CardsText();
            bool nine = CardsBetween(1.5f, 7f, 0.8f, 1.1f, 8) && CardsBetween(9f, 15f, -0.08f, 0.08f, 4);
            yield return Fades();
            Check("in the upper fog one sees 4 m with a Weird Shroom in the hand, 9 m glowing after eating it, and 4 m once the glow is over (18)",
                glows && shines && !Glows(local) && Mathf.Abs(uneaten - 4f) < 0.01f && Mathf.Abs(eaten - 9f) < 0.01f && Mathf.Abs(GloomUpperFog.Radius - 4f) < 0.01f,
                $"in the hand {uneaten:0.0} m; eaten {eaten:0.0} m, for {lasts:0.0} s more; over {GloomUpperFog.Radius:0.0} m");
            Check("the same off the picture", four && nine, $"left of the difference between white and black, in %: in the hand {cards4}; eaten {cards9}");

            // Another player's scout: what their game tells the others when they eat one, and when the glow ends.
            OtherHost.Visit();
            visited = true;
            second = OtherHost.Brings("Character", local.Center + way * 6f, 1)?.GetComponent<Character>();
            global::Player theirs = OtherHost.Brings("Player", Vector3.zero, 101)?.GetComponent<global::Player>();
            yield return new WaitForSeconds(0.5f);
            if (second == null || theirs == null || second.IsLocal || Local != local)
            {
                Fail("a second player with a scout", $"scout {second != null}, slots {theirs != null}");
                yield break;
            }
            void Tells(int kind, params Affliction[] all) => OtherHost.Asks(second.photonView, "SyncAfflictionsRPC", IBinarySerializable.ToManagedArray(new AfflictionSyncData { afflictions = all.ToList() }), kind);
            aside = new StandIn { Scout = second };
            aside.Put(local.Center + way * 6f);
            yield return new WaitForSeconds(1.5f);
            float dark = GloomUpperFog.Radius;
            Screenshot("shroomglow-friend-dark");
            yield return new WaitForSeconds(0.3f);
            Tells((int)Kind.Glowing, new Affliction_Glowing { totalTime = 60f });
            yield return new WaitForSeconds(1.5f);
            Screenshot("shroomglow-friend-glows");
            yield return new WaitForSeconds(0.3f);
            (glows, shines) = (Glows(second), Shines(second));
            List<string> steps = new List<string>();
            bool right = !Glows(local);
            foreach ((float off, float expected) in new[] { (6f, 1f), (10f, 0.5f), (14f, 0f) })
            {
                aside.Put(local.Center + way * off);
                yield return new WaitForSeconds(1.5f);
                float got = GloomUpperFog.Light(local.Center);
                right &= Mathf.Abs(got - expected) < 0.06f && Mathf.Abs(GloomUpperFog.Radius - Mathf.Lerp(4f, 9f, got)) < 0.3f;
                steps.Add($"{Vector3.Distance(second.Center, local.Center):0.0} m off: {got:0.00}, {GloomUpperFog.Radius:0.0} m");
            }
            aside.Put(local.Center + way * 6f);
            yield return new WaitForSeconds(1.3f);
            float again = GloomUpperFog.Radius;
            Tells(-1);
            yield return new WaitForSeconds(1.6f);
            Check("another scout's glow lights the fog for those near them, in full within 7.5 m, none from 12.5 m on, and until it ends (18)",
                right && glows && shines && Mathf.Abs(dark - 4f) < 0.01f && Mathf.Abs(again - 9f) < 0.01f && !Glows(second) && Mathf.Abs(GloomUpperFog.Radius - 4f) < 0.01f,
                $"6 m off, before it glows: {dark:0.0} m; glowing (their light there {shines}): {string.Join("; ", steps)}; 6 m off again {again:0.0} m; its glow over {GloomUpperFog.Radius:0.0} m");
        }
        finally
        {
            running = false;
            aside = null;
            if (visited)
            {
                OtherHost.Remove();
            }
            cardsClear = null;
            GloomUpperFog.ForTests = null;
            GloomSpirits.BlindUntil = 0f;
            mine.RemoveAffliction(Kind.Glowing);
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
