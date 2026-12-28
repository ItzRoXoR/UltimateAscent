using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using Photon.Pun;
using UltimateAscent.Core;
using UltimateAscent.Features;
using UnityEngine;
using Zorro.Core;
using Status = CharacterAfflictions.STATUSTYPE;

namespace UltimateAscent.SmokeTest;

/// <summary>
/// Bees and a burning Torch (torchbees): none comes nearer than 5 m to the scout who holds it, and they stay after them all the
/// same. An ambush without the rule and with it; the scout running at the swarm and away from it; the Torch burning out, and lit
/// with the bees on the scout; a hive's bees; a wall behind the swarm, and a closed room; a swarm another player's game runs;
/// another player's Torch, and two at once. And the swarms that wait on the peak's hill (peaktorch).
/// </summary>
internal sealed partial class Runner
{
    /// <summary>How near a swarm's middle and its nearest bee come to a scout, by what is drawn in every frame.</summary>
    private sealed class BeeWatch : MonoBehaviour
    {
        private static readonly ParticleSystem.Particle[] bees = new ParticleSystem.Particle[4000];

        internal BeeSwarm Swarm;
        internal Character Scout;
        internal float Middle, Bee, Farthest, NowMiddle, NowBee, LastNear, Loudest, Softest;
        internal int Bees, Frames;
        internal bool After;

        internal static BeeWatch On(BeeSwarm swarm, Character scout)
        {
            BeeWatch watch = new GameObject("UltimateAscentTestBeeWatch").AddComponent<BeeWatch>();
            watch.Swarm = swarm;
            watch.Scout = scout;
            watch.Clear();
            return watch;
        }

        internal void Clear()
        {
            Middle = Bee = Softest = float.PositiveInfinity;
            Farthest = Loudest = 0f;
            LastNear = float.NegativeInfinity;
            Frames = 0;
            After = true;
        }

        internal void Over() => Destroy(gameObject);

        private IEnumerator Start()
        {
            WaitForEndOfFrame drawn = new WaitForEndOfFrame();
            while (true)
            {
                yield return drawn;
                if (Swarm == null || Scout == null)
                {
                    continue;
                }
                Vector3 centre = Scout.Center;
                NowMiddle = Vector3.Distance(Swarm.transform.position, centre);
                Bees = Swarm.beeParticles.GetParticles(bees);
                float nearest = float.PositiveInfinity;
                for (int i = 0; i < Bees; i++)
                {
                    nearest = Mathf.Min(nearest, (bees[i].position - centre).sqrMagnitude);
                }
                NowBee = Mathf.Sqrt(nearest);
                Middle = Mathf.Min(Middle, NowMiddle);
                Farthest = Mathf.Max(Farthest, NowMiddle);
                Bee = Mathf.Min(Bee, NowBee);
                LastNear = NowBee < 4.95f ? Time.time : LastNear;
                After &= Swarm.currentAggroCharacter == Scout;
                Loudest = Mathf.Max(Loudest, Swarm.beeAngryLoop.volume);
                Softest = Mathf.Min(Softest, Swarm.beeAngryLoop.volume);
                Frames++;
            }
        }

        public override string ToString() => $"its middle {Middle:0.00}-{Farthest:0.00} m from the scout, the nearest bee {Bee:0.00} m ({Bees} bees, {Frames} frames)";
    }

    private static void PlaceBees(BeeSwarm swarm, Vector3 at)
    {
        swarm.transform.position = at;
        swarm.rb.position = at;
        swarm.rb.linearVelocity = Vector3.zero;
    }

    private static void TakeBeesAway(BeeSwarm swarm)
    {
        if (swarm != null)
        {
            setMine.Invoke(swarm.photonView, new object[] { true });
            PhotonNetwork.Destroy(swarm.gameObject);
        }
    }

    private static BeeSwarm AmbushOf(Character scout)
    {
        HashSet<BeeSwarm> before = new HashSet<BeeSwarm>(FindObjectsByType<BeeSwarm>(FindObjectsSortMode.None));
        A17_BeeAmbush.Spawn(scout);
        return FindObjectsByType<BeeSwarm>(FindObjectsSortMode.None).FirstOrDefault(b => !before.Contains(b) && A17_BeeAmbush.IsSent(b));
    }

    private static float Of(List<float> sorted, float share) => sorted.Count == 0 ? float.NaN : sorted[Mathf.Clamp(Mathf.FloorToInt(sorted.Count * share), 0, sorted.Count - 1)];

    /// <summary>A ring on the ground, 5 m round the scout (for the pictures).</summary>
    private static GameObject FiveMetres(Character scout)
    {
        GameObject ring = new GameObject("UltimateAscentTestRing");
        LineRenderer line = ring.AddComponent<LineRenderer>();
        line.material = new Material(Shader.Find("Sprites/Default"));
        line.startColor = line.endColor = new Color(1f, 0.55f, 0.1f, 1f);
        line.widthMultiplier = 0.07f;
        line.loop = true;
        line.positionCount = 96;
        for (int i = 0; i < 96; i++)
        {
            Vector3 at = scout.Center + Quaternion.Euler(0f, i * 3.75f, 0f) * Vector3.forward * 5f;
            line.SetPosition(i, (Physics.Raycast(at + Vector3.up * 2f, Vector3.down, out RaycastHit floor, 6f, HelperFunctions.terrainMapMask) ? floor.point : at + Vector3.down) + Vector3.up * 0.06f);
        }
        return ring;
    }

    /// <summary>The scout and their bees from the side.</summary>
    private void BeesFromAside(Character scout, BeeSwarm swarm, string name)
    {
        Vector3 to = swarm.transform.position - scout.Center;
        to = new Vector3(to.x, 0f, to.z).sqrMagnitude > 0.5f ? new Vector3(to.x, 0f, to.z).normalized : scout.data.lookDirection_Flat.normalized;
        Vector3 middle = scout.Center + to * 2.5f, aside = Vector3.Cross(Vector3.up, to);
        foreach (Vector3 side in new[] { aside, -aside })
        {
            Vector3 eye = middle + side * 8.5f + Vector3.up * 3.2f;
            if (side == -aside || !Physics.Linecast(middle, eye, HelperFunctions.terrainMapMask))
            {
                GameObject ring = FiveMetres(scout);
                GameObject holder = new GameObject("UltimateAscentTestCamera");
                Camera camera = holder.AddComponent<Camera>();
                camera.fieldOfView = 55f;
                camera.nearClipPlane = 0.05f;
                camera.farClipPlane = 400f;
                camera.enabled = false;
                holder.transform.SetPositionAndRotation(eye, Quaternion.LookRotation(middle + Vector3.up * 0.3f - eye));
                RenderView(holder, name);
                Destroy(holder);
                Destroy(ring);
                break;
            }
        }
    }

    private IEnumerator TorchBeesCheck()
    {
        Character local = Local;
        if (TorchItem.Template == null)
        {
            Fail("bees and a burning Torch", "no Torch in this game");
            yield break;
        }
        if (!Rules.Enabled(Lvl.Hazards))
        {
            Info("bees and a burning Torch: skipped", $"testing ascent {target} (the ambushes come from 17)");
            yield break;
        }
        A17_BeeAmbush.HeldOff = true;
        Action calm = CalmForMeasuring();
        Harmony keys = new Harmony("UltimateAscent.SmokeTest.torchbees");
        keys.Patch(AccessTools.Method(typeof(CharacterInput), nameof(CharacterInput.Sample)), postfix: new HarmonyMethod(typeof(Runner), nameof(ForceInput)));
        List<GameObject> made = new List<GameObject>();
        List<BeeSwarm> swarms = new List<BeeSwarm>();
        List<BeeWatch> watches = new List<BeeWatch>();
        Lantern flame = null;
        bool keepsBurning = true;
        BeeWatch Watch(BeeSwarm swarm, Character scout)
        {
            BeeWatch watch = BeeWatch.On(swarm, scout);
            watches.Add(watch);
            swarms.Add(swarm);
            return watch;
        }
        IEnumerator Fuel()
        {
            while (this != null)
            {
                if (keepsBurning && flame != null && flame.lit && flame.fuel < 30f)
                {
                    flame.fuel = 40f;
                }
                yield return null;
            }
        }
        IEnumerator Run(Func<Vector3> way, float seconds, bool sprint)
        {
            forcedMove = new Vector2(0f, 1f);
            forcedSprint = sprint;
            forcingInput = true;
            for (float until = Time.time + seconds; Time.time < until;)
            {
                local.data.lookValues = new Vector2(Quaternion.LookRotation(way()).eulerAngles.y, 0f);
                yield return null;
            }
            forcingInput = false;
            forcedMove = Vector2.zero;
        }
        IEnumerator Until(Func<bool> done, float seconds)
        {
            for (float until = Time.time + seconds; Time.time < until && !done();)
            {
                yield return null;
            }
        }
        Vector3 Flat(Vector3 way) => new Vector3(way.x, 0f, way.z).normalized;
        Coroutine fuel = StartCoroutine(Fuel());
        try
        {
            if (Singleton<MapHandler>.Instance.currentSegment < (int)Segment.Tropics)
            {
                MapHandler.JumpToSegment(Segment.Tropics);
                yield return new WaitForSeconds(8f);
            }
            Protect(true);
            yield return UntilUp(local);
            Vector3 spot = local.Center, along = Vector3.forward;
            bool lane = GhostLane(local.Center, 24f, out spot, out along, out _) || GhostLane(local.Center, 18f, out spot, out along, out _);
            if (!lane)
            {
                // No room among the trees here: a floor over them.
                spot = local.Center + Vector3.up * 45f;
                along = Vector3.forward;
                made.Add(TestBlock("floor", spot + along * 12f + Vector3.down * 0.5f, new Vector3(40f, 1f, 60f), along));
            }
            Info("bees and a burning Torch: where", $"{(lane ? "open ground" : "a floor over the trees")} in the {Map.CurrentPlace}, {(A17_BeeAmbush.InTropics(local) ? "Tropics ground" : "other ground")}");
            yield return WarpOnto(spot + Vector3.up);
            yield return UntilUp(local);
            local.data.lookValues = new Vector2(Quaternion.LookRotation(along).eulerAngles.y, 0f);

            // The cloud as the game draws it, nobody about.
            BeeSwarm free = PhotonNetwork.Instantiate(A17_BeeAmbush.PrefabName(), local.Center + Vector3.up * 14f, Quaternion.identity, 0, new object[] { ScatteredBees.Marker }).GetComponent<BeeSwarm>();
            swarms.Add(free);
            yield return new WaitForSeconds(2.5f);
            List<float> from = new List<float>();
            ParticleSystem.Particle[] seen = new ParticleSystem.Particle[4000];
            int drawn = 0;
            for (int i = 0; i < 60; i++)
            {
                yield return new WaitForEndOfFrame();
                drawn = free.beeParticles.GetParticles(seen);
                for (int k = 0; k < drawn; k++)
                {
                    from.Add(Vector3.Distance(seen[k].position, free.transform.position));
                }
            }
            from.Sort();
            Info("a swarm's cloud", $"{drawn} bees ({free.beeParticles.main.simulationSpace} space, at most {free.beeParticles.main.maxParticles}), from its middle: half within {Of(from, 0.5f):0.00} m, 90% {Of(from, 0.9f):0.00}, 99% {Of(from, 0.99f):0.00}, the farthest {Of(from, 1f):0.00}; "
                + $"its body on layer {LayerMask.LayerToName(free.gameObject.layer)}, solid to {string.Join(", ", new[] { "Default", "Terrain", "Map", "Character", "Rope" }.Where(l => !Physics.GetIgnoreLayerCollision(free.gameObject.layer, LayerMask.NameToLayer(l))))}");
            TakeBeesAway(free);

            // An ambush of a scout with a burning Torch: as it was, and with the rule.
            yield return SpawnIntoHand(TorchItem.Template);
            Item torch = held;
            if (torch == null)
            {
                Fail("the Torch in the scout's hands");
                yield break;
            }
            yield return LightHeld(torch);
            flame = torch.GetComponent<Lantern>();
            Check("the Torch burns in the scout's hands", flame != null && flame.lit, $"lit {flame != null && flame.lit}");
            TorchBees.Off = true;
            BeeWatch watch = Watch(AmbushOf(local), local);
            Shield(true);
            Meter sting = new Meter(Status.Poison);
            yield return new WaitForSeconds(6.5f);
            sting.Stop();
            Protect(true);
            Check("without the rule an ambush gets at a scout with a burning Torch (to compare)", watch.Middle < 1.5f && sting.Total > 0.1f, $"{watch}; stung for {sting.Total * 100f:0.0}");
            BeesFromAside(local, watch.Swarm, "torchbees-before");
            Screenshot("torchbees-before-eyes");
            yield return null;

            // The Torch does its work again, the bees on the scout: driven out.
            TorchBees.Off = false;
            float since = Time.time;
            watch.Clear();
            yield return new WaitForSeconds(2f);
            Check("bees on a scout are driven out to 5 m within half a second", watch.LastNear - since < 0.6f && watch.NowBee > 4.95f, $"the last bee within 5 m after {watch.LastNear - since:0.00} s; then {watch.NowMiddle:0.00} m, the nearest bee {watch.NowBee:0.00} m");
            TakeBeesAway(watch.Swarm);

            watch = Watch(AmbushOf(local), local);
            Shield(true);
            sting = new Meter(Status.Poison);
            yield return new WaitForSeconds(A17_BeeAmbush.BuzzSeconds + 0.3f);
            float hovering = watch.Bee;
            watch.Clear();
            yield return new WaitForSeconds(4f);
            BeesFromAside(local, watch.Swarm, "torchbees-held");
            // (Past them a little: not with the flame in front of them.)
            LookAtPoint(local, watch.Swarm.transform.position + Vector3.Cross(Vector3.up, watch.Swarm.transform.position - local.Center).normalized * 2.4f);
            yield return new WaitForSeconds(0.6f);
            Screenshot("torchbees-held-eyes");
            yield return new WaitForSeconds(4f);
            sting.Stop();
            Protect(true);
            Check("an ambush comes no nearer than 5 m to a scout with a burning Torch, not a single bee (17)", watch.Bee > 4.95f && hovering > 4.95f, $"{watch}; while it hovered the nearest bee {hovering:0.00} m");
            Check("and it stays after them all the while, close by and angry (17)", watch.After && watch.Swarm.beesAngry && watch.Softest > 0.4f && watch.Farthest < TorchBees.Middle + 1f, $"after them {watch.After}, angry {watch.Swarm.beesAngry}, its angry buzz {watch.Softest:0.00}-{watch.Loudest:0.00}, never farther than {watch.Farthest:0.0} m");
            Check("nobody is stung", sting.Total < 0.001f, $"{sting.Total * 100f:0.0} poison");

            // Running at them, away from them, and standing again.
            PlaceBees(watch.Swarm, local.Center + along * 7f);
            yield return null;
            watch.Clear();
            Vector3 began = local.Center;
            yield return Run(() => along, 2.6f, true);
            float ran = Vector3.Distance(began, local.Center);
            Check("a scout running straight at the bees drives them along, none comes nearer than 5 m", watch.Bee > 4.95f && ran > 8f, $"ran {ran:0.0} m in 2.6 s; {watch}");
            BeesFromAside(local, watch.Swarm, "torchbees-pushed");
            watch.Clear();
            began = local.Center;
            yield return Run(() => -along, 2.6f, true);
            ran = Vector3.Distance(began, local.Center);
            float behind = watch.NowMiddle;
            yield return Until(() => watch.NowMiddle < TorchBees.Middle + 0.5f, 8f);
            Check("they follow a scout who runs away, and catch up to that distance", watch.After && watch.Bee > 4.95f && watch.NowMiddle < TorchBees.Middle + 0.5f && behind > 7f, $"ran {ran:0.0} m; {behind:0.0} m behind then, {watch.NowMiddle:0.0} m a little later; {watch}");

            // The Torch burns out, and is lit with them on the scout.
            keepsBurning = false;
            flame.fuel = 0.6f;
            Shield(true);
            yield return Until(() => !flame.lit, 3f);
            since = Time.time;
            bool wentOut = !flame.lit;
            sting = new Meter(Status.Poison);
            yield return Until(() => watch.NowMiddle < 1.5f, 6f);
            float came = Time.time - since;
            yield return new WaitForSeconds(1f);
            sting.Stop();
            Check("once the Torch has burned out they are upon the scout", wentOut && came < 5f && sting.Total > 0.03f, $"went out {wentOut}; {watch.NowMiddle:0.0} m away {came:0.0} s later, stung for {sting.Total * 100f:0.0}");
            flame.fuel = 40f;
            keepsBurning = true;
            float litAt = float.NaN;
            IEnumerator Lit()
            {
                yield return Until(() => flame.lit, 5f);
                litAt = Time.time;
                watch.Clear();
            }
            StartCoroutine(Lit());
            yield return LightHeld(torch);
            sting = new Meter(Status.Poison);
            yield return new WaitForSeconds(2f);
            sting.Stop();
            Protect(true);
            Check("a Torch lit with the bees on the scout drives them out to 5 m within half a second, and no sting comes after that", watch.LastNear - litAt < 0.6f && watch.NowBee > 4.95f && sting.Total < 0.001f,
                $"the last bee within 5 m {watch.LastNear - litAt:0.00} s after it was lit; then {watch.NowMiddle:0.00} m, the nearest bee {watch.NowBee:0.00} m; {sting.Total * 100f:0.0} poison from 0.8 s on");
            TakeBeesAway(watch.Swarm);

            // A wall behind the bees, the scout running at it.
            yield return WarpOnto(spot + Vector3.up);
            yield return UntilUp(local);
            watch = Watch(AmbushOf(local), local);
            yield return new WaitForSeconds(A17_BeeAmbush.BuzzSeconds + 0.3f);
            GameObject wall = TestBlock("wall", spot + along * 9f + Vector3.up * 3f, new Vector3(16f, 9f, 1f), along);
            made.Add(wall);
            PlaceBees(watch.Swarm, local.Center + along * 6.2f);
            yield return null;
            watch.Clear();
            bool went = false;
            Vector3 face = spot + along * 8.5f;
            IEnumerator Through()
            {
                while (watch != null && watch.Swarm != null)
                {
                    went |= watch.Swarm.rb.excludeLayers != 0;
                    yield return null;
                }
            }
            Coroutine through = StartCoroutine(Through());
            yield return Run(() => along, 2.4f, false);
            float gap = Vector3.Dot(face - local.Center, along);
            BeesFromAside(local, watch.Swarm, "torchbees-wall");
            yield return new WaitForSeconds(1.5f);
            bool open = HelperFunctions.LineCheck(local.Center, watch.Swarm.transform.position, HelperFunctions.LayerType.TerrainMap).transform == null;
            Check("with a wall behind them they come no nearer either: they go round the scout to an open place", watch.Bee > 4.95f && gap < 4.5f && open && watch.After && watch.Swarm.rb.excludeLayers == 0,
                $"the scout {gap:0.0} m from the wall; {watch}; in the open {open}, through the wall on the way {went}, solid again {watch.Swarm.rb.excludeLayers == 0}, after them {watch.After}");
            StopCoroutine(through);
            Destroy(wall);
            Physics.SyncTransforms();

            // A closed room, smaller than that: they stay in its walls. The Torch out: through them, at the scout.
            yield return WarpOnto(spot + Vector3.up);
            yield return UntilUp(local);
            List<GameObject> room = new List<GameObject> { TestBlock("roof", local.Center + Vector3.up * 3.5f, new Vector3(10f, 1f, 10f), along) };
            for (int i = 0; i < 4; i++)
            {
                Vector3 way = Quaternion.Euler(0f, 90f * i, 0f) * along;
                room.Add(TestBlock("side", local.Center + way * 4.5f, new Vector3(10f, 9f, 1f), way));
            }
            made.AddRange(room);
            PlaceBees(watch.Swarm, local.Center + along * 2f);
            yield return new WaitForSeconds(1f);
            watch.Clear();
            yield return new WaitForSeconds(2f);
            float inRoom = watch.Bee, middleThere = watch.Middle;
            bool passing = watch.Swarm.rb.excludeLayers != 0;
            keepsBurning = false;
            flame.fuel = 0.3f;
            yield return Until(() => !flame.lit, 3f);
            since = Time.time;
            yield return Until(() => watch.NowMiddle < 1f, 8f);
            Check("in a closed room they stay in its walls, no nearer than 5 m; the Torch out, they come through them and are solid to the land again",
                inRoom > 4.95f && passing && watch.NowMiddle < 1f && watch.Swarm.rb.excludeLayers == 0, $"its middle {middleThere:0.00} m from the scout, the nearest bee {inRoom:0.00} m, free of the land {passing}; then on the scout after {Time.time - since:0.0} s ({watch.NowMiddle:0.0} m), solid again {watch.Swarm.rb.excludeLayers == 0}");
            TakeBeesAway(watch.Swarm);
            foreach (GameObject part in room)
            {
                Destroy(part);
            }
            yield return null;
            Physics.SyncTransforms();
            flame.fuel = 40f;
            keepsBurning = true;
            yield return LightHeld(torch);

            // A hive's bees, calm: driven off it, and after the scout beyond the 6 m at which they give up otherwise.
            yield return WarpOnto(spot + Vector3.up);
            yield return UntilUp(local);
            GameObject hiveMade = PhotonNetwork.InstantiateItemRoom("Beehive", spot + along * 8f + Vector3.up * 0.6f, Quaternion.identity);
            Beehive hive = hiveMade != null ? hiveMade.GetComponent<Beehive>() : null;
            made.Add(hiveMade);
            yield return Until(() => hive != null && hive.currentBees != null, 4f);
            BeeSwarm hives = hive != null ? hive.currentBees : null;
            if (hives == null)
            {
                Fail("a beehive with its bees");
            }
            else
            {
                yield return new WaitForSeconds(1.5f);
                watch = Watch(hives, local);
                yield return null;
                watch.Clear();
                yield return Run(() => Flat(hive.transform.position - local.Center), 1.9f, false);
                yield return new WaitForSeconds(1.5f);
                Check("a scout with a burning Torch drives a hive's bees off it as they walk up", watch.Bee > 4.95f && Vector3.Distance(hive.transform.position, local.Center) < 4f,
                    $"the scout {Vector3.Distance(hive.transform.position, local.Center):0.0} m from the hive; {watch}; angry {hives.beesAngry}");
                hives.beehiveDangerTick = 0f;
                hives.currentAggroCharacter = local;
                yield return new WaitForSeconds(0.3f);
                watch.Clear();
                yield return new WaitForSeconds(3f);
                Check("calm ones that are after them stay after them, 5 m away", watch.After && !hives.beesAngry && watch.Bee > 4.95f, $"after them {watch.After}, angry {hives.beesAngry}; {watch}; they give up beyond {hives.deAggroDistance:0.#} m ({hives.hiveAggroDistance:0.#} m angry)");
                TakeBeesAway(hives);
                PhotonNetwork.Destroy(hiveMade);
                made.Remove(hiveMade);
            }

            // As on another player's game: the swarm is run by a host who does not have the rule, and comes right up to the scout.
            watch = Watch(AmbushOf(local), local);
            setMine.Invoke(watch.Swarm.photonView, new object[] { false });
            PositionSyncer told = watch.Swarm.GetComponent<PositionSyncer>();
            void Tell(Vector3 at)
            {
                PositionSyncer.Pos now = new PositionSyncer.Pos { Position = at };
                told.RemoteValue = Optionable<PositionSyncer.Pos>.Some(now);
                told.OnDataReceived(now);
            }
            foreach (bool off in new[] { true, false })
            {
                if (!off)
                {
                    // (On the scout from the time before.)
                    TorchBees.Off = false;
                    since = Time.time;
                    watch.Clear();
                    yield return new WaitForSeconds(1.5f);
                    Check("on that player's game too bees on the scout are driven out within half a second", watch.LastNear - since < 0.65f && watch.NowBee > 4.95f, $"the last bee within 5 m after {watch.LastNear - since:0.00} s; then {watch.NowMiddle:0.00} m, the nearest bee {watch.NowBee:0.00} m");
                }
                TorchBees.Off = off;
                Vector3 at = local.Center + along * 9f;
                watch.Swarm.transform.position = at;
                Tell(at);
                yield return new WaitForSeconds(0.5f);
                watch.Clear();
                Shield(true);
                sting = new Meter(Status.Poison);
                float next = 0f;
                for (float until = Time.time + 4f; Time.time < until;)
                {
                    at = Vector3.MoveTowards(at, local.Center, 4.7f * Time.deltaTime);
                    if (Time.time >= next)
                    {
                        next = Time.time + 1f / PhotonNetwork.SerializationRate;
                        Tell(at);
                    }
                    yield return null;
                }
                sting.Stop();
                Protect(true);
                Check(off ? "a swarm a host without the rule sends comes right up to the scout on another player's game (to compare)" : "with the rule that player sees none nearer than 5 m, and is not stung",
                    off ? watch.Middle < 1f && sting.Total > 0.03f : watch.Bee > 4.95f && sting.Total < 0.001f, $"{watch}; stung for {sting.Total * 100f:0.0}");
            }
            TakeBeesAway(watch.Swarm);

            yield return SecondTorch(local, spot, along, torch, Watch);
        }
        finally
        {
            forcingInput = false;
            TorchBees.Off = false;
            keepsBurning = false;
            StopCoroutine(fuel);
            keys.UnpatchSelf();
            foreach (BeeSwarm swarm in swarms)
            {
                TakeBeesAway(swarm);
            }
            foreach (BeeWatch watch in watches.Where(w => w != null))
            {
                watch.Over();
            }
            foreach (GameObject thing in made.Where(t => t != null))
            {
                Destroy(thing);
            }
            calm();
            Protect(true);
        }
        yield return PutAway(TorchItem.Template);
    }

    /// <summary>
    /// The swarms that wait on the peak's hill (peaktorch, 17), its zombies out of the way: among them with a burning Torch, walking on, and
    /// the Torch out.
    /// </summary>
    private IEnumerator PeakTorchBeesCheck()
    {
        Character local = Local;
        Transform summit = PeakHill.Summit();
        if (!Rules.Enabled(Lvl.Hazards) || summit == null)
        {
            Info("the peak's bees and a burning Torch: skipped", $"testing ascent {target}, summit {summit != null}");
            yield break;
        }
        Protect(true);
        Action calm = CalmForMeasuring();
        Harmony keys = new Harmony("UltimateAscent.SmokeTest.peaktorch");
        keys.Patch(AccessTools.Method(typeof(CharacterInput), nameof(CharacterInput.Sample)), postfix: new HarmonyMethod(typeof(Runner), nameof(ForceInput)));
        List<BeeWatch> watches = new List<BeeWatch>();
        bool alone = true;
        IEnumerator NoZombies()
        {
            while (alone)
            {
                foreach (MushroomZombie zombie in ZombieManager.Instance.zombies.Where(z => z != null && z.gameObject.activeSelf).ToList())
                {
                    zombie.gameObject.SetActive(false);
                }
                yield return null;
            }
        }
        StartCoroutine(NoZombies());
        try
        {
            if (Singleton<MapHandler>.Instance.GetCurrentSegment() < Segment.TheKiln)
            {
                MapHandler.JumpToSegment(Segment.TheKiln);
                yield return new WaitForSeconds(8f);
            }
            Vector3 onTop = summit.position + Vector3.up * 3f;
            if (Physics.Raycast(summit.position + Vector3.up * 80f, Vector3.down, out RaycastHit top, 200f, HelperFunctions.terrainMapMask))
            {
                onTop = top.point + Vector3.up * 1.5f;
            }
            yield return WarpOnto(onTop);
            List<BeeSwarm> Waiting() => FindObjectsByType<BeeSwarm>(FindObjectsSortMode.None).Where(b => b != null && ScatteredBees.IsWaiting(b) && !b.dispersing).ToList();
            for (float until = Time.time + 25f; Time.time < until && Waiting().Count < ScatteredBees.Count;)
            {
                yield return null;
            }
            List<BeeSwarm> swarms = Waiting();
            Check("twenty swarms wait on the peak's hill (17)", swarms.Count == ScatteredBees.Count, $"{swarms.Count} of them");
            if (swarms.Count == 0)
            {
                yield break;
            }
            foreach (BeeSwarm each in swarms)
            {
                watches.Add(BeeWatch.On(each, local));
            }
            yield return SpawnIntoHand(TorchItem.Template);
            yield return LightHeld(held);
            Lantern flame = held.GetComponent<Lantern>();
            // The swarm with the flattest ground under it, the scout right below it.
            (BeeSwarm swarm, Vector3 floor) = swarms.Select(b => (b, Physics.Raycast(b.transform.position, Vector3.down, out RaycastHit hit, 10f, HelperFunctions.terrainMapMask) ? hit : default))
                .OrderByDescending(p => p.Item2.normal.y).Select(p => (p.b, p.Item2.point)).First();
            Vector3 place = swarm.transform.position;
            Shield(true);
            Meter sting = new Meter(Status.Poison);
            yield return WarpOnto(floor + Vector3.up * 1.2f);
            yield return UntilUp(local);
            yield return new WaitForSeconds(1f);
            flame.fuel = 40f;
            watches.ForEach(w => w.Clear());
            yield return new WaitForSeconds(3f);
            BeesFromAside(local, swarm, "peaktorch-among");
            Vector3 began = local.Center;
            List<BeeSwarm> next = swarms.Where(b => b != swarm).OrderBy(b => Vector3.Distance(b.transform.position, local.Center)).ToList();
            forcedMove = new Vector2(0f, 1f);
            forcedSprint = false;
            forcingInput = true;
            for (float until = Time.time + 4f; Time.time < until;)
            {
                Vector3 to = next[0].transform.position - local.Center;
                local.data.lookValues = new Vector2(Quaternion.LookRotation(new Vector3(to.x, 0f, to.z)).eulerAngles.y, 0f);
                yield return null;
            }
            forcingInput = false;
            sting.Stop();
            BeeWatch nearest = watches.OrderBy(w => w.Bee).First();
            Check("among the peak's swarms with a burning Torch no bee comes nearer than 5 m, though they are after the scout (17)", nearest.Bee > 4.95f && sting.Total < 0.001f && swarms.Any(b => b.currentAggroCharacter == local),
                $"right below one of them, then {Vector3.Distance(began, local.Center):0.0} m towards the next; the nearest swarm: {nearest}; {swarms.Count(b => b.currentAggroCharacter != null)} after the scout; stung for {sting.Total * 100f:0.0}");
            yield return WarpOnto(floor + Vector3.up * 1.2f);
            yield return UntilUp(local);
            flame.fuel = 0.3f;
            for (float until = Time.time + 3f; Time.time < until && flame.lit;)
            {
                yield return null;
            }
            float since = Time.time;
            sting = new Meter(Status.Poison);
            for (float until = Time.time + 12f; Time.time < until && sting.Total < 0.05f;)
            {
                yield return null;
            }
            sting.Stop();
            Check("the Torch out, they go for the scout (17)", !flame.lit && sting.Total >= 0.05f, $"stung {Time.time - since:0.0} s later; {swarms.Count(b => b != null && b.currentAggroCharacter == local)} after the scout; the first one's place {Vector3.Distance(place, local.Center):0.0} m from the scout");
        }
        finally
        {
            alone = false;
            forcingInput = false;
            keys.UnpatchSelf();
            foreach (BeeWatch watch in watches.Where(w => w != null))
            {
                TakeBeesAway(watch.Swarm);
                watch.Over();
            }
            calm();
            Protect(true);
        }
        yield return PutAway(TorchItem.Template);
    }

    /// <summary>Another player's scout with a burning Torch: their bees, those after the scout beside them, and a swarm between two Torches.</summary>
    private IEnumerator SecondTorch(Character local, Vector3 spot, Vector3 along, Item torch, Func<BeeSwarm, Character, BeeWatch> watch)
    {
        OtherHost.Visit();
        GameObject other = OtherHost.Brings("Character", spot + along * 3f + Vector3.up, 1);
        OtherHost.Brings("Player", Vector3.zero, 101);
        Character second = other != null ? other.GetComponent<Character>() : null;
        if (second == null)
        {
            Fail("a second player's scout");
            yield break;
        }
        yield return new WaitForSeconds(1.5f);
        StandIn aside = new StandIn { Scout = second };
        yield return WarpOnto(spot + Vector3.up);
        yield return UntilUp(local);
        aside.Put(local.Center + along * 1.8f);
        GameObject theirs = Instantiate(torch.gameObject, second.Center, Quaternion.identity);
        theirs.GetComponent<Rigidbody>().isKinematic = true;
        foreach (Collider part in theirs.GetComponentsInChildren<Collider>(true))
        {
            part.enabled = false;
        }
        Lantern flame = theirs.GetComponent<Lantern>(), own = torch.GetComponent<Lantern>();
        BeeWatch atSecond = null, atLocal = null;
        try
        {
            second.data.currentItem = theirs.GetComponent<Item>();
            flame.lit = true;
            own.LightLantern(false);
            yield return null;
            yield return null;
            Info("the second scout's Torch", $"{TorchItem.Bearers().Count} burning in somebody's hands, the second scout's {TorchItem.Bearers().Any(b => b.scout == second)}; {Vector3.Distance(second.Center, local.Center):0.0} m from the first scout");
            // After the scout without a Torch, close beside the one who has it.
            BeeSwarm swarm = AmbushOf(local);
            atSecond = watch(swarm, second);
            atLocal = watch(swarm, local);
            Shield(true);
            Meter sting = new Meter(Status.Poison);
            yield return new WaitForSeconds(2.5f);
            atSecond.Clear();
            atLocal.Clear();
            for (float until = Time.time + 5f; Time.time < until;)
            {
                aside.Stay();
                flame.fuel = 40f;
                yield return null;
            }
            sting.Stop();
            Protect(true);
            Check("a teammate's burning Torch holds bees off that teammate, whoever they are after; whoever stands close beside them is not stung either", atSecond.Bee > 4.95f && sting.Total < 0.001f && atLocal.After,
                $"from the teammate: {atSecond}; from the scout without a Torch: {atLocal}; stung for {sting.Total * 100f:0.0}; after the scout {atLocal.After}");

            // Two Torches 7 m apart, the bees between them.
            own.LightLantern(true);
            own.fuel = 40f;
            aside.Put(local.Center + along * 7f);
            yield return null;
            PlaceBees(swarm, (local.Center + second.Center) / 2f);
            yield return new WaitForSeconds(1f);
            atSecond.Clear();
            atLocal.Clear();
            for (float until = Time.time + 3f; Time.time < until;)
            {
                aside.Stay();
                flame.fuel = own.fuel = 40f;
                yield return null;
            }
            Check("between two burning Torches they get out of reach of both", atSecond.Bee > 4.9f && atLocal.Bee > 4.9f, $"from the one: {atLocal}; from the other: {atSecond}");
            TakeBeesAway(swarm);
        }
        finally
        {
            second.data.currentItem = null;
            Destroy(theirs);
            aside.Remove();
        }
    }
}
