using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using BepInEx.Configuration;
using HarmonyLib;
using Photon.Pun;
using UltimateAscent.Core;
using UltimateAscent.Features;
using UnityEngine;

namespace UltimateAscent.SmokeTest;

/// <summary>
/// Whether a zombie gets up onto what it climbs, or stays at its edge grabbing at the same spot (the user's question, 2026-12-26;
/// ztop, only when asked, 17): on the map's own rocks, their edges as round, sloping and ragged as they are, on the Shore or in the parts
/// asked for (part1, part2 ...). Each one the way zombies climb now (looking 30 degrees up, letting go 0.2 s after each grab), hand over
/// hand (zhands), and as the game's own zombie.
/// </summary>
internal sealed partial class Runner
{
    /// <summary>The top of a rock: where the scout stands on it, its edge and which way that faces, and where on its side below the zombie takes hold.</summary>
    private sealed class RockTop
    {
        internal Vector3 Stand, Edge, Outward, Hold, Normal;
    }

    /// <summary>How a zombie got up one: how long after it took hold (-1: never), how much of that at the edge (from 1 m under it on), and its grabs there, the most of them at one height.</summary>
    private sealed class GotUp
    {
        internal float After = -1f, AtTheEdge = -1f;
        internal int Grabs, Same, Hops, Hopped;
        internal readonly List<string> Went = new List<string>();

        internal bool Up => After >= 0f;

        public override string ToString() => (Up ? $"up after {After:0.0} s, {AtTheEdge:0.0} s of it at the edge" : $"NOT up, {AtTheEdge:0.0} s at the edge")
            + $", {Grabs} grab(s) there{(Same > 1 ? $", {Same} of them at one height" : "")}, {(Up ? $"{Hops} hop(s), {Hopped - Hops} more in the 2 s after it" : $"{Hopped} hop(s)")}" + (Up && AtTheEdge < 2f && Hopped - Hops < 1 ? "" : ": " + string.Join(" | ", Went));
    }

    private const float RockHoldUnder = 3.2f, RockSeconds = 12f;

    private IEnumerator ZombieTopCheck()
    {
        if (!Rules.Enabled(Lvl.Hazards))
        {
            Info("the zombies on the map's rocks are skipped", $"testing ascent {target}");
            yield break;
        }
        int[] parts = Enumerable.Range(0, 7).Where(p => AskedFor("part" + p)).ToArray();
        if (parts.Length == 0)
        {
            yield return ZombieTops(8);
        }
        foreach (int part in parts)
        {
            if (Zorro.Core.Singleton<MapHandler>.Instance.currentSegment != part)
            {
                MapHandler.JumpToSegment((Segment)part);
                yield return new WaitForSeconds(9f);
            }
            yield return ZombieTops(6);
        }
    }

    private IEnumerator ZombieTops(int many)
    {
        Character local = Local;
        Protect(true);
        bool held = HeldWeather.On;
        HeldWeather.Hold(true);
        yield return UntilUp(local);
        Vector3 home = GroundUnder(local.Center);
        string place = Map.CurrentPlace.ToString();
        List<RockTop> rocks = new List<RockTop>();
        yield return RockTops(home, 150f, many, rocks);
        if (rocks.Count < 3)
        {
            HeldWeather.Hold(held);
            Fail($"rocks on the map with a steep side, 4 m tall at least, and room to stand on top ({place})", $"{rocks.Count} within 150 m");
            yield break;
        }
        ConfigEntry<bool> hazards = UltimateAscent.Plugin.AscentSwitches[Lvl.Hazards];
        bool saved = hazards.Value;
        Vector2 look = local.data.lookValues;
        string[] ways = { "the way they climb now", "hand over hand", "the game's own zombie" };
        List<GotUp>[] seen = { new List<GotUp>(), new List<GotUp>(), new List<GotUp>() };
        Caption caption = Caption.Show();
        Harmony keys = new Harmony("UltimateAscent.SmokeTest.zombietops");
        keys.Patch(AccessTools.Method(typeof(CharacterInput), "Sample"), postfix: new HarmonyMethod(typeof(Runner), nameof(StillMouse)));
        keys.Patch(AccessTools.Method(typeof(CharacterClimbing), "StartClimbRpc"), postfix: new HarmonyMethod(typeof(Runner), nameof(NoteGrab)));
        GameObject camera = null;
        MushroomZombie zombie = null;
        try
        {
            for (int i = 0; i < rocks.Count; i++)
            {
                RockTop rock = rocks[i];
                caption.Title = $"Zombie over a rock's edge {i + 1}/{rocks.Count}";
                caption.Under = "the scout stands on top";
                yield return UntilUp(local);
                local.photonView.RPC("WarpPlayerRPC", RpcTarget.All, rock.Stand + Vector3.up * 1.1f, false);
                if (camera != null)
                {
                    Destroy(camera);
                }
                camera = WatchFrom(SeenFrom(rock), rock.Edge + Vector3.down * 0.5f);
                yield return new WaitForSeconds(1f);
                zombie = ZombieAt(rock.Stand - rock.Outward * 0.8f, rock.Edge);
                MushroomZombieBiteCollider teeth = zombie != null ? zombie.GetComponentInChildren<MushroomZombieBiteCollider>(true) : null;
                if (teeth == null)
                {
                    Fail("a mushroom zombie to climb", "the game's MushroomZombie could not be made");
                    yield break;
                }
                for (float until = Time.time + 4f; Time.time < until && zombie != null && !zombie.visible;)
                {
                    yield return null;
                }
                if (zombie == null)
                {
                    Info($"rock {i + 1} is left out", "the game took the sleeping zombie away");
                    continue;
                }
                // (Nobody is bitten here: they go through each other, or it would stay at the scout's body.)
                foreach (Collider a in zombie.GetComponentsInChildren<Collider>(true))
                {
                    foreach (Collider b in local.GetComponentsInChildren<Collider>(true))
                    {
                        Physics.IgnoreCollision(a, b);
                    }
                }
                zombie.WakeUpFromSleep();
                GotUp[] here = { new GotUp(), new GotUp(), new GotUp() };
                for (int way = 0; way < ways.Length && zombie != null; way++)
                {
                    if (way == 1 && !AskedFor("zhands"))
                    {
                        continue;
                    }
                    caption.Under = ways[way];
                    hazards.Value = way < 2;
                    HostOptions.Invalidate();
                    ZombieClimbs.OtherWays.Remove(zombie);
                    if (way == 1)
                    {
                        ZombieClimbs.OtherWays[zombie] = Vector2.zero;
                    }
                    yield return UpOnto(rock, zombie, teeth, way == 0 ? $"zombie-top-{place}-{i + 1}" : null, here[way]);
                    seen[way].Add(here[way]);
                }
                Info($"rock {i + 1} ({place})", $"{Vector3.Distance(rock.Edge, home):0} m off, its side {Vector3.Angle(rock.Normal, Vector3.up):0} degrees, the scout {HelperFunctions.FlatDistance(rock.Stand, rock.Edge):0.0} m from the edge: "
                    + string.Join("; ", ways.Select((w, n) => $"{w}: {here[n]}").Where((_, n) => seen[n].Count > 0)));
                if (zombie != null)
                {
                    PhotonNetwork.Destroy(zombie.gameObject);
                    zombie = null;
                }
            }
            string All(int way) => $"{ways[way]}: {seen[way].Count(g => g.Up)} of {seen[way].Count} up, at the edge {(seen[way].Any(g => g.Up) ? $"{seen[way].Where(g => g.Up).Average(g => g.AtTheEdge):0.0} s on average, {seen[way].Where(g => g.Up).Max(g => g.AtTheEdge):0.0} s at most" : "never over it")}, "
                + $"{(seen[way].Count > 0 ? seen[way].Max(g => g.Same) : 0)} grabs at one height at most, {seen[way].Sum(g => g.Hopped)} hop(s) in all";
            int now = seen[0].Count(g => g.Up);
            Check($"zombies get up onto the map's rocks, wherever the game's own do, and do not stay at the edge ({place}, 17)", seen[0].Count >= 3 && now >= Mathf.Max(seen[1].Count(g => g.Up), seen[2].Count(g => g.Up)) && seen[0].All(g => !g.Up || g.AtTheEdge < 3f),
                string.Join("; ", Enumerable.Range(0, ways.Length).Where(n => seen[n].Count > 0).Select(All)));
        }
        finally
        {
            keys.UnpatchSelf();
            caption.Over();
            hazards.Value = saved;
            HostOptions.Invalidate();
            if (camera != null)
            {
                Destroy(camera);
            }
            if (zombie != null && zombie.photonView != null)
            {
                PhotonNetwork.Destroy(zombie.gameObject);
            }
            local.data.lookValues = look;
            HeldWeather.Hold(held);
            Protect(true);
        }
        local.photonView.RPC("WarpPlayerRPC", RpcTarget.All, home + Vector3.up, false);
        yield return new WaitForSeconds(1f);
        yield return UntilUp(local);
    }

    /// <summary>The zombie put on the rock's side, 3 m under its edge, holding on: what it does until it stands on top.</summary>
    private IEnumerator UpOnto(RockTop rock, MushroomZombie zombie, MushroomZombieBiteCollider teeth, string picture, GotUp got)
    {
        Character him = zombie.character, local = Local;
        void Quiet()
        {
            // (It is about the climb: nobody is bitten, and it does not die of age.)
            local.data.currentStamina = 1f;
            teeth.lastBitLocalCharacter = Time.time;
            zombie.lifetime = 9999f;
        }
        for (float until = Time.time + 12f; Time.time < until && zombie != null && (zombie.currentState != MushroomZombie.State.Chasing || him.data.fallSeconds > 0f);)
        {
            Quiet();
            yield return null;
        }
        if (zombie == null)
        {
            yield break;
        }
        // (No lunge on the way there: it would be thrown off the rock with it.)
        zombie.timeSpentChasing = 0f;
        him.refs.climbing.StopAnyClimbing();
        him.photonView.RPC("WarpPlayerRPC", RpcTarget.All, rock.Hold + rock.Normal * 0.6f, false);
        yield return null;
        for (float until = Time.time + 3f; Time.time < until && zombie != null && him.warping;)
        {
            Quiet();
            zombie.timeSpentChasing = 0f;
            yield return null;
        }
        if (zombie == null)
        {
            yield break;
        }
        him.input.jumpWasPressed = false;
        him.refs.ragdoll.HaltBodyVelocity();
        him.photonView.RPC("StartClimbRpc", RpcTarget.All, rock.Hold, rock.Normal);
        zombie.timeSpentChasing = 0f;
        float began = Time.time, edgeAt = -1f, tell = 0f, stood = 0f;
        int hops = ZombieClimbs.Hops;
        while (Time.time - began < RockSeconds)
        {
            yield return null;
            if (zombie == null)
            {
                yield break;
            }
            Quiet();
            float t = Time.time - began, up = him.Center.y - rock.Edge.y, inside = Vector3.Dot(him.Center - rock.Edge, -rock.Outward);
            if (t >= tell)
            {
                tell += 0.25f;
                got.Went.Add($"{t:0.0}s {up:+0.0;-0.0} m, {inside:+0.0;-0.0} in, {(him.data.isClimbing ? "holds on" : him.data.isGrounded ? "stands" : "in the air")}{(zombie.currentState != MushroomZombie.State.Chasing ? $", {zombie.currentState}" : "")}");
            }
            edgeAt = edgeAt < 0f && up > -1f ? Time.time : edgeAt;
            if (picture != null && edgeAt >= 0f && Time.time > edgeAt + 0.3f)
            {
                Screenshot(picture);
                picture = null;
            }
            // (Up: over ground to stand on for a quarter of a second, no further over it than it stands.)
            stood = up > 0.2f && inside > 0.2f && !him.data.isClimbing && Physics.Raycast(him.Center, Vector3.down, out RaycastHit ground, 1.6f, HelperFunctions.terrainMapMask, QueryTriggerInteraction.Ignore) && ground.normal.y > 0.64f
                ? stood + Time.deltaTime : 0f;
            // (Or at the scout already: it lunges from the ground only, and in play that is the bite.)
            bool lunges = t > 0.5f && up > 0.2f && inside > 0.2f && zombie.currentState == MushroomZombie.State.Lunging;
            if ((stood > 0.25f || lunges) && got.After < 0f)
            {
                got.After = t;
                got.AtTheEdge = Time.time - edgeAt;
                got.Hops = ZombieClimbs.Hops - hops;
            }
            if (got.Up && t > got.After + 2f)
            {
                // (Two seconds more: whether it stays up there, and hops on.)
                break;
            }
        }
        got.Hopped = ZombieClimbs.Hops - hops;
        if (edgeAt >= 0f)
        {
            got.AtTheEdge = got.Up ? got.AtTheEdge : Time.time - edgeAt;
            List<float> grabs = grabNotes.Where(g => g.who == him && g.at >= edgeAt).Select(g => g.high).ToList();
            got.Grabs = grabs.Count;
            got.Same = grabs.Count == 0 ? 0 : grabs.Max(a => grabs.Count(b => Mathf.Abs(a - b) < 0.15f));
        }
    }

    /// <summary>A place to watch the edge from, with nothing in between.</summary>
    private static Vector3 SeenFrom(RockTop rock)
    {
        Vector3 side = Vector3.Cross(Vector3.up, rock.Outward), edge = rock.Edge + Vector3.up * 0.6f;
        foreach (Vector3 from in new[] { rock.Outward * 4.5f + side * 4f, rock.Outward * 4.5f - side * 4f, rock.Outward * 6f, rock.Outward * 3f + Vector3.up * 4f })
        {
            Vector3 at = rock.Edge + from + Vector3.up * 1.2f;
            if (HelperFunctions.LineCheck(edge, at, HelperFunctions.LayerType.TerrainMap).transform == null)
            {
                return at;
            }
        }
        return rock.Edge + rock.Outward * 2.5f + Vector3.up * 5f;
    }

    /// <summary>Rocks to climb about there, the nearest first, no two within 12 m of each other. (None in the Roots: the trees' crowns are over them.)</summary>
    private static IEnumerator RockTops(Vector3 around, float within, int many, List<RockTop> found)
    {
        int mask = HelperFunctions.terrainMapMask, looked = 0;
        List<RockTop> all = new List<RockTop>();
        for (float x = -within; x <= within; x += 2.5f)
        {
            for (float z = -within; z <= within; z += 2.5f)
            {
                if (++looked % 150 == 0)
                {
                    yield return null;
                }
                // (From high above: the mountains are hollow, and a spot inside one is none.)
                if (!Physics.Raycast(new Vector3(around.x + x, around.y + 400f, around.z + z), Vector3.down, out RaycastHit top, 420f, mask, QueryTriggerInteraction.Ignore)
                    || top.normal.y < 0.85f || top.point.y < around.y + 2f || top.point.y > around.y + 70f || Physics.CheckSphere(top.point + Vector3.up * 1.1f, 0.4f, mask, QueryTriggerInteraction.Ignore))
                {
                    continue;
                }
                for (int turn = 0; turn < 360; turn += 45)
                {
                    RockTop rock = RockEdge(top.point, Quaternion.Euler(0f, turn, 0f) * Vector3.forward, mask);
                    if (rock != null)
                    {
                        all.Add(rock);
                        break;
                    }
                }
            }
        }
        foreach (RockTop rock in all.OrderBy(r => Vector3.Distance(r.Edge, around)))
        {
            if (found.Count < many && found.All(f => Vector3.Distance(f.Edge, rock.Edge) > 12f))
            {
                found.Add(rock);
            }
        }
    }

    /// <summary>Going that way from there over the top: its edge 1.5 to 4 m on, a steep side under it, 4 m free below; none if it is not like that.</summary>
    private static RockTop RockEdge(Vector3 stand, Vector3 outward, int mask)
    {
        const QueryTriggerInteraction solid = QueryTriggerInteraction.Ignore;
        Vector3 edge = stand;
        float gone = 0f;
        bool ends = false;
        for (float go = 0.3f; go <= 4f && !ends; go += 0.3f)
        {
            Vector3 over = new Vector3(stand.x + outward.x * go, edge.y + 1.2f, stand.z + outward.z * go);
            if (Physics.Linecast(edge + Vector3.up * 1.2f, over, mask, solid))
            {
                return null;
            }
            if (Physics.Raycast(over, Vector3.down, out RaycastHit floor, 1.55f, mask, solid))
            {
                edge = floor.point;
                gone = go;
            }
            else
            {
                ends = true;
            }
        }
        if (!ends || gone < 1.5f || Physics.Raycast(edge + outward * 1.6f + Vector3.up * 0.5f, Vector3.down, 4.5f, mask, solid) || Physics.CheckSphere(edge + Vector3.up * 1.2f, 0.4f, mask, solid))
        {
            return null;
        }
        RaycastHit side = default;
        for (float under = 0.8f; under <= RockHoldUnder + 0.01f; under += 0.8f)
        {
            if (!Physics.Raycast(edge + outward * 2.2f + Vector3.down * under, -outward, out side, 3.4f, mask, solid) || Vector3.Angle(side.normal, Vector3.up) < 52f || Vector3.Angle(side.normal, Vector3.up) > 125f)
            {
                return null;
            }
        }
        return Physics.CheckSphere(side.point + side.normal * 0.6f, 0.35f, mask, solid) ? null : new RockTop { Stand = stand, Edge = edge, Outward = outward, Hold = side.point, Normal = side.normal };
    }
}
