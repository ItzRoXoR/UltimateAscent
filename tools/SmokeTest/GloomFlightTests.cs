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
using Status = CharacterAfflictions.STATUSTYPE;

namespace UltimateAscent.SmokeTest;

/// <summary>The flight a small spirit of the Gloom takes its scout on (17): where it leads, how the body follows it, and how it ends.</summary>
internal sealed partial class Runner
{
    /// <summary>What a way looks like, read off it step by step.</summary>
    private sealed class FlightShape
    {
        internal float Apart, Farthest, Lifted, Fastest, Length;
        internal int Swings;
        internal bool Blocked;

        internal FlightShape(SpiritFlight flight, float seconds)
        {
            const float Step = 0.02f;
            Vector3 start = flight.Start, before = start;
            Apart = Flat(flight.End - start).magnitude;
            Swings = flight.Points.Count - 3;
            for (float age = 0f; age <= seconds; age += Step)
            {
                Vector3 at = flight.At(age);
                Farthest = Mathf.Max(Farthest, Flat(at - start).magnitude);
                Lifted = Mathf.Max(Lifted, at.y - start.y);
                float moved = Flat(at - before).magnitude;
                Fastest = Mathf.Max(Fastest, moved / Step);
                Length += moved;
                before = at;
                // (Looked at by another way than the one that picked it.)
                Blocked |= age > 0.3f && Physics.CheckCapsule(at, at + Vector3.up * 0.55f, 0.36f, HelperFunctions.terrainMapMask, QueryTriggerInteraction.Ignore);
            }
        }
    }

    /// <summary>How far a scout's body reaches down, up and to the sides from its hips.</summary>
    private static (float down, float up, float side) Extent(Character scout)
    {
        Vector3 hips = scout.refs.hip.Rig.position;
        float down = 0f, up = 0f, side = 0f;
        foreach (Collider part in scout.refs.ragdoll.partList.SelectMany(p => p.GetComponentsInChildren<Collider>()).Distinct().Where(c => c.enabled && !c.isTrigger && c.gameObject.layer == LayerMask.NameToLayer("Character")))
        {
            Bounds box = part.bounds;
            down = Mathf.Min(down, box.min.y - hips.y);
            up = Mathf.Max(up, box.max.y - hips.y);
            side = Mathf.Max(side, Mathf.Abs(box.min.x - hips.x), Mathf.Abs(box.max.x - hips.x), Mathf.Abs(box.min.z - hips.z), Mathf.Abs(box.max.z - hips.z));
        }
        return (down, up, side);
    }

    /// <summary>Why there is no way for a scout whose hips are here.</summary>
    private static string WhyNot(Character scout, Vector3 hips)
    {
        Type flight = typeof(SpiritFlight);
        System.Reflection.FieldInfo whose = AccessTools.Field(flight, "me");
        bool backs = Physics.queriesHitBackfaces;
        whose.SetValue(null, scout);
        Physics.queriesHitBackfaces = true;
        try
        {
            object[] near = { hips, null };
            if (!(bool)AccessTools.Method(flight, "FreeNear").Invoke(null, near))
            {
                return "nothing free beside them with room over it: " + string.Join(", ", Physics.OverlapCapsule(hips + Vector3.up * 0.04f, hips + Vector3.up * 0.8f, 0.42f, HelperFunctions.AllPhysical, QueryTriggerInteraction.Ignore).Select(c => c.name).Distinct().Take(5));
            }
            Vector3 off = (Vector3)near[1];
            float up = (float)AccessTools.Method(flight, "Reaches").Invoke(null, new object[] { off, Vector3.up, 3.8f, 0.42f });
            Vector3 top = (Vector3)AccessTools.Method(flight, "Roomy").Invoke(null, new object[] { off + Vector3.up * Mathf.Min(up, 2.2f) });
            object[] down = { top, hips.y, hips.y - 7f, null };
            bool lands = (bool)AccessTools.Method(flight, "Down").Invoke(null, down);
            string under = Physics.Raycast(top, Vector3.down, out RaycastHit floor, 9f, HelperFunctions.AllPhysicalExceptCharacter, QueryTriggerInteraction.Ignore) ? $"{floor.collider.name} {floor.distance:0.0} m under there, normal {floor.normal.y:0.00}" : "nothing under there";
            // The way up, bit by bit: what it touches.
            SpiritFlight way = (SpiritFlight)Activator.CreateInstance(flight, System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance, null, new object[] { new[] { hips, top, top, (Vector3)down[3] }, 3.5f }, null);
            List<string> touches = new List<string>();
            for (float age = 0f; age < 0.6f; age += 0.06f)
            {
                Vector3 at = way.At(age), on = way.At(age + 0.06f) - at;
                object[] hit = { at, on.normalized, on.magnitude, 0.42f, null };
                if ((bool)AccessTools.Method(flight, "Nearest").Invoke(null, hit))
                {
                    touches.Add($"{age:0.00} s {((RaycastHit)hit[4]).collider.name}");
                }
            }
            return $"{Flat(off - hips).magnitude:0.0} m aside, {up:0.0} m of room up, then {Flat(top - off).magnitude:0.0} m aside; back down {lands} ({under}); the way up touches {(touches.Count == 0 ? "nothing" : string.Join(", ", touches))}";
        }
        finally
        {
            Physics.queriesHitBackfaces = backs;
            whose.SetValue(null, null);
        }
    }

    /// <summary>Whether a point lies within one of the map's hollow rocks or trees: most ways out of it, the nearest thing is seen from behind.</summary>
    private static bool InAShell(Vector3 at)
    {
        int behind = 0;
        bool backs = Physics.queriesHitBackfaces;
        for (int i = 0; i < 9; i++)
        {
            Vector3 way = i == 8 ? Vector3.up : Quaternion.Euler(0f, 45f * i, 0f) * Vector3.forward;
            Physics.queriesHitBackfaces = false;
            float front = Physics.Raycast(at, way, out RaycastHit hit, 40f, HelperFunctions.terrainMapMask, QueryTriggerInteraction.Ignore) ? hit.distance : 99f;
            Physics.queriesHitBackfaces = true;
            behind += Physics.Raycast(at, way, out hit, 40f, HelperFunctions.terrainMapMask, QueryTriggerInteraction.Ignore) && hit.distance < front - 0.05f ? 1 : 0;
        }
        Physics.queriesHitBackfaces = backs;
        return behind >= 3;
    }

    /// <summary>What happens to a scout on a flight: read every frame until they have stood on the ground for a moment.</summary>
    private sealed class FlightLog
    {
        internal float Highest, Farthest, Fastest, OffMost, FellMost, Injured, Behind, Grounded = -1f, GaveUp = -1f;

        /// <summary>At the end of the circling: how much of the white fog there is, and how far one sees in it.</summary>
        internal float White, Sees;
        internal bool Took;
        internal Vector3 Stood, Ends;
        internal float Down, Up, Side;
        internal string Text => $"{Highest:0.0} m up, at most {Farthest:0.0} m from where they were, up to {Fastest:0.0} m/s, at most {OffMost:0.00} m off their way; at the end {Flat(Ends - Stood).magnitude:0.0} m away, on their feet {(Grounded < 0f ? "never" : Grounded.ToString("0.00") + " s after the last circle")}; the body at most {Behind:0} degrees behind the look; knocked down {FellMost:0.0} s, injury {Injured * 100f:0.0}";
    }

    /// <summary>Follows the scout's flight with the newest spirit; at the second given, something may happen.</summary>
    private IEnumerator Follow(FlightLog log, float at = -1f, Action happens = null, string picture = null)
    {
        Character local = Local;
        GloomSpirits.Spirit spirit = GloomSpirits.Around.LastOrDefault();
        log.Took = spirit != null && spirit.Flight != null;
        log.Stood = log.Ends = local.refs.hip.Rig.position;
        if (spirit == null)
        {
            yield break;
        }
        float seconds = spirit.Seconds, injury = Afflictions.GetCurrentStatus(Status.Injury), over = Time.time + seconds, off = 0f;
        Vector3 before = local.refs.hip.transform.position;
        bool done = false, shot = false;
        while (Time.time < over + 3f && !(log.Grounded >= 0f && Time.time > over + 0.6f))
        {
            yield return null;
            Vector3 now = local.refs.hip.transform.position;
            if (spirit != null && spirit.Flight != null)
            {
                log.OffMost = Mathf.Max(log.OffMost, spirit.Flight.Off);
                (float down, float up, float side) = Extent(local);
                (log.Down, log.Up, log.Side) = (Mathf.Min(log.Down, down), Mathf.Max(log.Up, up), Mathf.Max(log.Side, side));
                log.Behind = Mathf.Max(log.Behind, Vector3.Angle(Flat(local.refs.hip.transform.forward), local.data.lookDirection_Flat));
                log.GaveUp = -1f;
            }
            else if (log.Took && log.GaveUp < 0f)
            {
                log.GaveUp = Time.time - over + seconds;
            }
            if (Time.deltaTime > 0f)
            {
                log.Fastest = Mathf.Max(log.Fastest, Flat(now - before).magnitude / Time.deltaTime);
            }
            before = now;
            log.Highest = Mathf.Max(log.Highest, now.y - log.Stood.y);
            log.Farthest = Mathf.Max(log.Farthest, Flat(now - log.Stood).magnitude);
            log.FellMost = Mathf.Max(log.FellMost, local.data.fallSeconds);
            float age = Time.time - over + seconds;
            if (age <= seconds)
            {
                (log.White, log.Sees) = (GloomSpirits.Blind, GloomSpirits.Sees);
            }
            if (!done && happens != null && age >= at)
            {
                done = true;
                happens();
            }
            if (!shot && picture != null && age >= 1.6f)
            {
                shot = true;
                Screenshot(picture);
            }
            off = local.data.isGrounded ? off + Time.deltaTime : 0f;
            if (log.Grounded < 0f && off > 0.15f && (spirit == null || spirit.Flight == null))
            {
                log.Grounded = Mathf.Max(0f, Time.time - over);
            }
        }
        yield return new WaitForSeconds(0.3f);
        log.Ends = local.refs.hip.Rig.position;
        log.Injured = Afflictions.GetCurrentStatus(Status.Injury) - injury;
    }

    /// <summary>A scout of another player's on this game: the stand-in, let loose, standing at a place.</summary>
    private IEnumerator Loose(StandIn other, Vector3 at)
    {
        other.Put(at);
        yield return new WaitForFixedUpdate();
        foreach (Bodypart part in other.Scout.refs.ragdoll.partList)
        {
            part.Rig.isKinematic = false;
        }
        // (Its body was a sleeping zombie's: awake, and on its feet.)
        CharacterData now = other.Scout.data;
        now.fallSeconds = 0f;
        now.passedOut = now.fullyPassedOut = false;
        now.currentRagdollControll = 1f;
        yield return new WaitForSeconds(2f);
    }

    /// <summary>
    /// What a scout can do with the item in their hand while a small spirit has them in the air (flightitem, 17), clicking like a
    /// player whenever the item allows it: eat something; fire the Rescue Claw, whose kick tears them away from the spirit; and
    /// the things that want firm ground under the scout (the rope cannons, the Chain Launcher) or close by (the Portable Stove).
    /// </summary>
    private IEnumerator FlightItemCheck()
    {
        Character local = Local;
        Action calm = CalmForMeasuring();
        Protect(true);
        bool running = true;
        Harmony button = new Harmony("UltimateAscent.SmokeTest.flightitem");
        button.Patch(AccessTools.Method(typeof(CharacterInput), "Sample"), postfix: new HarmonyMethod(typeof(Runner), nameof(UseInput)));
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
        try
        {
            yield return UntilUp(local);
            yield return ToTheGloom();
            if (!Map.InGloom)
            {
                Info("using things on a spirit's flight is skipped", $"no Gloom on this map ({Map.CurrentPlace}); run with -Biome MS");
                yield break;
            }
            StartCoroutine(NoGhosts());
            float surface = GloomUpperFog.SleepyFogTop;
            Vector3 floor = Vector3.zero, way = Vector3.zero;
            IEnumerable<Vector3> spots = FindObjectsByType<StatusFieldGloom>(FindObjectsSortMode.None).Where(f => f.isActiveAndEnabled).Select(f => f.transform.position);
            if (!spots.Any(near => GhostLane(near, 6f, out floor, out way, out _, at => at.y + 3f < surface)))
            {
                Fail("open ground in the sleepy fog");
                yield break;
            }
            Protect(false);
            int shots = 0, freed = 0;
            foreach ((string thing, float pitch) in new[] { ("Granola Bar", 0f), ("RescueHook", 0f), ("RescueHook", -15f), ("RescueHook", -15f), ("RopeShooter", -15f), ("RopeShooterAnti", -15f), ("ChainShooter", -15f), ("PortableStovetopItem", -55f) })
            {
                GloomSpirits.BlindUntil = 0f;
                yield return WarpOnto(floor + Vector3.up * 1.1f);
                yield return Steady(local);
                ClearStatuses(Afflictions);
                Afflictions.SetStatus(Status.Hunger, 0.5f);
                yield return SpawnIntoHand(ItemByName(thing));
                Item item = held;
                RescueHook claw = item != null ? item.GetComponent<RescueHook>() : null;
                HashSet<Campfire> fires = new HashSet<Campfire>(FindObjectsByType<Campfire>(FindObjectsSortMode.None));
                float hunger = Afflictions.GetCurrentStatus(Status.Hunger), injury = Afflictions.GetCurrentStatus(Status.Injury), takes = item != null ? item.usingTimePrimary : -1f, began = Time.time;
                local.data.lookValues = new Vector2(local.data.lookValues.x, pitch);
                GloomSpirits.Call(local);
                GloomSpirits.Spirit spirit = GloomSpirits.Around.LastOrDefault();
                bool took = spirit != null && spirit.Flight != null;
                float seconds = took ? spirit.Seconds : 0f, first = -1f, done = -1f, last = 0f, off = 0f;
                int frames = 0, ready = 0, touching = 0, clicks = 0;
                bool Used() => item == null || item.lastFinishedCast > began;
                while (spirit != null && spirit.Flight != null)
                {
                    last = spirit.Age;
                    off = Mathf.Max(off, spirit.Flight.Off);
                    done = done < 0f && Used() ? last : done;
                    // Well up in the air: clicked as soon as the item allows it, held for as long as it does.
                    bool up = last > 0.5f && last < seconds - 0.5f, can = item != null && item.CanUsePrimary();
                    frames += up ? 1 : 0;
                    ready += up && can ? 1 : 0;
                    touching += up && local.data.isGrounded ? 1 : 0;
                    bool press = up && done < 0f && item != null && (can || item.isUsingPrimary);
                    clicks += press && !useButton ? 1 : 0;
                    first = first < 0f && press ? last : first;
                    useButton = press;
                    yield return null;
                }
                useButton = false;
                done = done < 0f && Used() ? last : done;
                // What the claw does with them then.
                Vector3 let = local.Center;
                float pulled = 0f, taken = 0f;
                for (float until = Time.time + 2.5f; Time.time < until;)
                {
                    yield return null;
                    pulled += claw != null && claw.isPulling ? Time.deltaTime : 0f;
                    taken = Mathf.Max(taken, Vector3.Distance(local.Center, let));
                }
                float hurt = (Afflictions.GetCurrentStatus(Status.Injury) - injury) * 100f;
                string found = $"looking {pitch:0} degrees up; carried {took}, for {last:0.00} of {seconds:0.00} s, at most {off:0.00} m off the way; it takes {takes:0.0#} s to use and could be used in {ready} of {frames} frames ({touching} of them by the ground); clicked {clicks} times, first at {first:0.00} s, used {(done < 0f ? "never" : $"at {done:0.00} s")}; injury {hurt:+0.#;-0.#;0}";
                if (thing == "Granola Bar")
                {
                    Check("a scout can eat what they hold while a small spirit has them in the air (17)", took && first > 0f && done > first && done < last && last > seconds - 0.15f, found + $"; hunger {hunger * 100f:0.#} to {Afflictions.GetCurrentStatus(Status.Hunger) * 100f:0.#}");
                }
                else if (claw != null)
                {
                    shots += done >= 0f ? 1 : 0;
                    freed += done >= 0f && last < done + 0.15f && last < seconds - 0.2f ? 1 : 0;
                    Info("the Rescue Claw on a spirit's flight", found + $"; then it pulled for {pulled:0.00} s, {taken:0.0} m from where the spirit let go");
                }
                else if (thing == "PortableStovetopItem")
                {
                    Info("the Portable Stove on a spirit's flight", found);
                }
                else
                {
                    Check($"{item?.GetItemName() ?? thing} cannot be fired while a small spirit has them in the air: it wants firm ground (17)", took && frames > 50 && ready == 0 && done < 0f, found);
                }
                foreach (Campfire fire in FindObjectsByType<Campfire>(FindObjectsSortMode.None).Where(f => !fires.Contains(f)))
                {
                    PhotonNetwork.Destroy(fire.gameObject);
                }
                yield return PutAway(ItemByName(thing));
            }
            Check("the Rescue Claw can be fired in the air, and its kick tears the scout away from the spirit (17)", shots > 0 && freed == shots, $"fired on {shots} of 3 flights, torn away {freed} times");
        }
        finally
        {
            running = false;
            useButton = useButtonBefore = false;
            button.UnpatchSelf();
            SpiritsGone();
            GloomSpirits.BlindUntil = 0f;
            ClearStatuses(Afflictions);
            Protect(true);
            calm();
        }
        yield return UntilUp(local);
    }

    private IEnumerator SpiritFlightCheck()
    {
        Character local = Local;
        int climbed = Ascents._currentAscent;
        StandIn other = null;
        Action calm = CalmForMeasuring();
        Protect(true);
        bool running = true;
        Harmony mouse = new Harmony("UltimateAscent.SmokeTest.stillmouse2");
        mouse.Patch(AccessTools.Method(typeof(CharacterInput), "Sample"), postfix: new HarmonyMethod(typeof(Runner), nameof(StillMouse)));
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
        try
        {
            Ascents._currentAscent = 17;
            HostOptions.Invalidate();
            yield return UntilUp(local);
            yield return ToTheGloom();
            if (!Map.InGloom)
            {
                Info("the spirits' flights are skipped", $"no Gloom on this map ({Map.CurrentPlace}); run with -Biome MS");
                yield break;
            }
            StartCoroutine(NoGhosts());
            float surface = GloomUpperFog.SleepyFogTop;
            Vector3 floor = Vector3.zero, way = Vector3.zero;
            IEnumerable<Vector3> spots = FindObjectsByType<StatusFieldGloom>(FindObjectsSortMode.None).Where(f => f.isActiveAndEnabled).Select(f => f.transform.position)
                .Concat(FindObjectsByType<Item>(FindObjectsSortMode.None).Where(i => i.gameObject.name.StartsWith("Glizzy_CattailVariant")).Select(i => i.transform.position));
            if (!spots.Any(near => GhostLane(near, 6f, out floor, out way, out _, at => at.y + 3f < surface)))
            {
                Fail("open ground in the sleepy fog");
                yield break;
            }
            yield return WarpOnto(floor + Vector3.up * 1.1f);
            yield return Steady(local);
            Vector3 middle = Vector3.zero;
            float mass = 0f;
            foreach (Bodypart part in local.refs.ragdoll.partList)
            {
                middle += part.Rig.worldCenterOfMass * part.Rig.mass;
                mass += part.Rig.mass;
            }
            RaycastHit[] under = Below(local.refs.hip.Rig.position, 3f);
            Info("a scout standing", $"the hips {(under.Length > 0 ? local.refs.hip.Rig.position.y - under[0].point.y : -1f):0.00} m over the ground (by the game {local.data.targetHipHeight:0.00}), the body's middle {middle.y / mass - local.refs.hip.Rig.position.y:+0.00;-0.00} m from them, {mass:0} heavy; {1f / Time.fixedDeltaTime:0} steps a second; scouts run into each other: {!Physics.GetIgnoreLayerCollision(LayerMask.NameToLayer("Character"), LayerMask.NameToLayer("Character"))}; told {PhotonNetwork.SerializationRate} times a second where they are");

            (float reachesDown, float reachesUp, float reachesOut) = Extent(local);
            Info("their body, standing, from the hips", $"{reachesDown:0.00} m down, {reachesUp:0.00} m up, {reachesOut:0.00} m to the sides; the eyes {MainCamera.instance.transform.position.y - local.refs.hip.Rig.position.y:0.00} m up");
            Info("what loose items are", string.Join(", ", FindObjectsByType<Item>(FindObjectsSortMode.None).Where(i => i.itemState == ItemState.Ground).GroupBy(i => LayerMask.LayerToName(i.GetComponentInChildren<Collider>() is Collider c ? c.gameObject.layer : i.gameObject.layer)).Select(g => $"{g.Count()} on the layer {g.Key}")));

            // Everywhere a scout can stand in the sleepy fog: is there a way, and what is it like?
            List<Vector3> stands = new List<Vector3>();
            int shells = 0;
            for (float x = -100f; x <= 100f; x += 5f)
            {
                for (float z = -100f; z <= 100f; z += 5f)
                {
                    Vector3 above = new Vector3(floor.x + x, surface + 1f, floor.z + z);
                    if (!Physics.CheckSphere(above, 0.3f, HelperFunctions.terrainMapMask) && Physics.Raycast(above, Vector3.down, out RaycastHit ground, 14f, HelperFunctions.AllPhysicalExceptCharacter, QueryTriggerInteraction.Ignore)
                        && ground.normal.y > 0.7f && ground.point.y < surface - 1.5f && ground.collider.GetComponentInParent<Item>() == null && !Physics.CheckCapsule(ground.point + Vector3.up * 0.6f, ground.point + Vector3.up * 1.2f, 0.35f, HelperFunctions.AllPhysicalExceptCharacter))
                    {
                        if (InAShell(ground.point + Vector3.up * 0.8f))
                        {
                            shells++;
                            continue;
                        }
                        stands.Add(ground.point + Vector3.up * 0.5f);
                    }
                }
                yield return null;
            }
            List<FlightShape> ways = new List<FlightShape>();
            List<double> costs = new List<double>();
            List<float> paces = new List<float>();
            List<string> without = new List<string>(), wrong = new List<string>();
            int near5 = 0;
            for (int i = 0; i < stands.Count; i++)
            {
                float seconds = UnityEngine.Random.Range(3f, 4f), speed = UnityEngine.Random.Range(480f, 720f) * Mathf.Deg2Rad * GloomSpirits.Spirit.Reach;
                System.Diagnostics.Stopwatch took = System.Diagnostics.Stopwatch.StartNew();
                SpiritFlight flight = SpiritFlight.Plan(local, stands[i], seconds, speed);
                costs.Add(took.Elapsed.TotalMilliseconds);
                if (flight == null)
                {
                    without.Add($"{stands[i]:F0} {WhyNot(local, stands[i])}");
                }
                else
                {
                    FlightShape shape = new FlightShape(flight, seconds);
                    ways.Add(shape);
                    paces.Add(shape.Fastest / speed);
                    near5 += shape.Apart >= SpiritFlight.Apart ? 1 : 0;
                    if (shape.Blocked || shape.Farthest > SpiritFlight.Within + 0.05f || shape.Fastest > speed * 1.5f)
                    {
                        wrong.Add($"{stands[i]:F0} (blocked {shape.Blocked}, {shape.Farthest:0.0} m, {shape.Fastest / speed:0.0} times the speed)");
                    }
                }
                if (i % 8 == 7)
                {
                    yield return null;
                }
            }
            string Range(IEnumerable<float> of)
            {
                float[] sorted = of.OrderBy(v => v).ToArray();
                return sorted.Length == 0 ? "none" : $"{sorted[0]:0.0} / {sorted[sorted.Length / 10]:0.0} / {sorted[sorted.Length / 2]:0.0} / {sorted[sorted.Length * 9 / 10]:0.0} / {sorted[sorted.Length - 1]:0.0}";
            }
            Check("wherever a scout stands in the sleepy fog, a spirit finds a free way to fly them, within 10 m, and nearly always puts them down 5 m or more away (17)",
                stands.Count > 100 && ways.Count > stands.Count * 0.95f && near5 > stands.Count * 0.85f && wrong.Count == 0,
                $"{ways.Count} of {stands.Count} places have one, {near5} of them at least 5 m away; none at {string.Join("; ", without.OrderBy(_ => UnityEngine.Random.value).Take(8))}; wrong: {(wrong.Count == 0 ? "none" : string.Join(", ", wrong.Take(8)))}");
            Info("the ways (least / tenth / middle / ninetieth / most)", $"put down away {Range(ways.Select(w => w.Apart))} m; farthest {Range(ways.Select(w => w.Farthest))} m; up {Range(ways.Select(w => w.Lifted))} m; at their fastest {Range(ways.Select(w => w.Fastest))} m/s; long {Range(ways.Select(w => w.Length))} m; swings {Range(ways.Select(w => (float)w.Swings))}");
            Info("how fast they are at their fastest, against the spirit's own speed", $"{Range(paces.Select(p => p * 100f))} %; {paces.Count(p => p > 0.8f && p < 1.2f)} of {paces.Count} within a fifth of it; {shells} places within hollow rocks left out");
            // And everywhere one can hang on a wall there.
            List<(Vector3 hips, Vector3 outward)> hangs = new List<(Vector3, Vector3)>();
            foreach (Vector3 stand in stands)
            {
                for (int angle = 0; angle < 360; angle += 45)
                {
                    float high = UnityEngine.Random.Range(1f, 6f);
                    Vector3 from = stand + Vector3.up * high;
                    if (from.y < surface - 0.5f && !Physics.Linecast(stand, from, HelperFunctions.terrainMapMask) && Physics.Raycast(from, Quaternion.Euler(0f, angle, 0f) * Vector3.forward, out RaycastHit wall, 4f, HelperFunctions.terrainMapMask, QueryTriggerInteraction.Ignore)
                        && wall.normal.y > -0.5f && wall.normal.y < 0.5f)
                    {
                        // (The game holds a climbing scout's chest 0.4 m off the wall.)
                        Vector3 hips = wall.point + wall.normal * 0.4f + Vector3.down * 0.35f;
                        if (!Physics.CheckCapsule(hips, hips + Vector3.up * 0.7f, 0.2f, HelperFunctions.terrainMapMask))
                        {
                            hangs.Add((hips, wall.normal));
                        }
                    }
                }
            }
            List<FlightShape> off = new List<FlightShape>();
            List<string> stay = new List<string>();
            int hung5 = 0, through = 0;
            foreach ((Vector3 hips, Vector3 outward) in hangs.OrderBy(_ => UnityEngine.Random.value).Take(800))
            {
                float seconds = UnityEngine.Random.Range(3f, 4f), speed = UnityEngine.Random.Range(480f, 720f) * Mathf.Deg2Rad * GloomSpirits.Spirit.Reach;
                bool climbs = local.data.isClimbing;
                local.data.isClimbing = true;
                System.Diagnostics.Stopwatch took = System.Diagnostics.Stopwatch.StartNew();
                SpiritFlight flight = SpiritFlight.Plan(local, hips, seconds, speed);
                costs.Add(took.Elapsed.TotalMilliseconds);
                local.data.isClimbing = climbs;
                if (flight == null)
                {
                    stay.Add($"{hips:F0}, the wall's normal {outward:F1}: {WhyNot(local, hips)}");
                }
                else
                {
                    FlightShape shape = new FlightShape(flight, seconds);
                    off.Add(shape);
                    hung5 += shape.Apart >= SpiritFlight.Apart ? 1 : 0;
                    through += shape.Blocked || shape.Farthest > SpiritFlight.Within + 0.05f ? 1 : 0;
                }
                if ((off.Count + stay.Count) % 8 == 7)
                {
                    yield return null;
                }
            }
            Check("from nearly every wall one can hang on there it finds a way too (17)", off.Count > 50 && off.Count > (off.Count + stay.Count) * 0.85f && hung5 > off.Count * 0.7f && through == 0,
                $"{off.Count} of {off.Count + stay.Count} places ({hangs.Count} found) have one, {hung5} of them at least 5 m away, {through} of them blocked; none at {string.Join("; ", stay.OrderBy(_ => UnityEngine.Random.value).Take(6))}");
            Info("the ways from walls (least / tenth / middle / ninetieth / most)", $"put down away {Range(off.Select(w => w.Apart))} m; up {Range(off.Select(w => w.Lifted))} m; at their fastest {Range(off.Select(w => w.Fastest))} m/s; swings {Range(off.Select(w => (float)w.Swings))}");
            costs.Sort();
            Info("picking one takes", $"{costs.Average():0.00} ms on average, 99 of 100 less than {costs[costs.Count * 99 / 100]:0.0} ms, at most {costs[costs.Count - 1]:0.0} ms");

            // Flown: three as they come.
            Protect(false);
            (float down, float up, float side) inAir = (0f, 0f, 0f);
            for (int i = 0; i < 3; i++)
            {
                GloomSpirits.BlindUntil = 0f;
                yield return new WaitForSeconds(1.2f);
                yield return Steady(local);
                ClearStatuses(Afflictions);
                GloomSpirits.Call(local);
                GloomSpirits.Spirit spirit = GloomSpirits.Around.LastOrDefault();
                FlightShape asked = spirit?.Flight != null ? new FlightShape(spirit.Flight, spirit.Seconds) : null;
                float ghost = spirit != null ? Mathf.Abs(spirit.Lead + spirit.Spin) / spirit.Seconds * Mathf.Deg2Rad * GloomSpirits.Spirit.Reach : 0f, seconds = spirit != null ? spirit.Seconds : 0f;
                Vector3 to = spirit?.Flight != null ? spirit.Flight.End : Vector3.zero;
                FlightLog log = new FlightLog();
                yield return Follow(log, picture: "flight-own-" + i);
                inAir = (Mathf.Min(inAir.down, log.Down), Mathf.Max(inAir.up, log.Up), Mathf.Max(inAir.side, log.Side));
                Check($"flight {i + 1}: up a couple of metres, from side to side about as fast as the spirit, and set down elsewhere on their feet, unhurt (17)",
                    log.Took && asked != null && log.Highest > 1f && log.Highest < 4.5f && log.Farthest < SpiritFlight.Within + 0.5f && asked.Swings >= 2 && log.Fastest > ghost * 0.6f && log.Fastest < ghost * 1.5f && log.OffMost < 1f
                        && Flat(log.Ends - to).magnitude < 1f && log.Grounded >= 0f && log.Grounded < 0.5f && log.FellMost <= 0f && log.Injured <= 0f,
                    $"asked {asked?.Lifted:0.0} m up, {asked?.Swings} swings, {asked?.Fastest:0.0} m/s (the spirit {ghost:0.0}), {asked?.Apart:0.0} m away in {seconds:0.0} s; done: {log.Text}; {Flat(log.Ends - to).magnitude:0.00} m from the place picked");
            }

            Info("their body in the air, from the hips", $"{inAir.down:0.00} m down, {inAir.up:0.00} m up, {inAir.side:0.00} m to the sides");

            // Knocked down on the way, passing out on the way, falling as it comes, and holding on to things.
            yield return WarpOnto(floor + Vector3.up * 1.1f);
            yield return Steady(local);
            ClearStatuses(Afflictions);
            GloomSpirits.Call(local);
            FlightLog knocked = new FlightLog();
            yield return Follow(knocked, 1.3f, () => local.Fall(1.5f));
            Check("a scout knocked down on the way is let go at once, and the fall does not hurt them (17)", knocked.Took && knocked.GaveUp > 1.2f && knocked.GaveUp < 1.6f && knocked.Injured <= 0f, $"let go after {knocked.GaveUp:0.00} s; {knocked.Text}");
            yield return WarpOnto(floor + Vector3.up * 1.1f);
            yield return Steady(local);
            ClearStatuses(Afflictions);
            GloomSpirits.Call(local);
            // (As if they had been falling for a while already.)
            local.data.sinceGrounded = 2.6f;
            FlightLog fell = new FlightLog();
            yield return Follow(fell, 1.8f, () => local.refs.climbing.TryToStartWallClimb(forceAttempt: true, way));
            Check("caught in a fall they come down unhurt too, and cannot take hold of a wall on the way (17)", fell.Took && fell.Injured <= 0f && fell.FellMost <= 0f && fell.GaveUp > 2.9f, fell.Text);
            ClearStatuses(Afflictions);
            yield return Steady(local);
            Afflictions.AddStatus(Status.FlyTrap, 0.2f);
            GloomSpirits.Call(local);
            bool tornAway = GloomSpirits.Around.LastOrDefault()?.Flight != null;
            SpiritsGone();
            Afflictions.SubtractStatus(Status.FlyTrap, 1f);
            ClearStatuses(Afflictions);
            Check("a scout a fly trap has hold of is not carried off (17)", !tornAway && Afflictions.GetCurrentStatus(Status.FlyTrap) <= 0f, $"carried {tornAway}");

            // From a wall.
            Vector3? face = null;
            Vector3 normal = Vector3.zero;
            foreach (Vector3 stand in stands.OrderBy(s => (s - floor).sqrMagnitude))
            {
                for (int angle = 0; angle < 360 && face == null; angle += 30)
                {
                    Vector3 toward = Quaternion.Euler(0f, angle, 0f) * Vector3.forward;
                    if (Physics.Raycast(stand + Vector3.up * 0.6f, toward, out RaycastHit wall, 1.4f, HelperFunctions.terrainMapMask) && Mathf.Abs(wall.normal.y) < 0.35f
                        && Physics.Raycast(stand + Vector3.up * 2f, toward, out RaycastHit higher, 2f, HelperFunctions.terrainMapMask) && Mathf.Abs(higher.normal.y) < 0.35f)
                    {
                        face = higher.point;
                        normal = higher.normal;
                    }
                }
                if (face != null)
                {
                    break;
                }
            }
            if (face != null)
            {
                yield return WarpOnto(face.Value + normal * 0.8f + Vector3.down * 0.6f);
                yield return Steady(local);
                ClearStatuses(Afflictions);
                local.photonView.RPC("StartClimbRpc", RpcTarget.All, face.Value, normal);
                yield return new WaitForSeconds(0.7f);
                bool hung = local.data.isClimbing;
                string why = WhyNot(local, local.refs.hip.Rig.position);
                GloomSpirits.Call(local);
                FlightLog fromWall = new FlightLog();
                yield return Follow(fromWall);
                Check("a scout climbing a wall is taken off it, flown about and set down (17)", hung && fromWall.Took && !local.data.isClimbing && fromWall.Grounded >= 0f && fromWall.Injured <= 0f && fromWall.OffMost < 1.5f, $"on the wall {hung} ({why}); taken {fromWall.Took}, let go after {fromWall.GaveUp:0.00} s; {fromWall.Text}");
            }
            else
            {
                Info("no wall to climb in the sleepy fog here", $"{stands.Count} places looked at");
            }
            yield return WarpOnto(floor + Vector3.up * 1.1f);
            yield return Steady(local);
            GloomSpirits.Call(local);
            FlightLog faint = new FlightLog();
            yield return Follow(faint, 1.5f, () => local.photonView.RPC("RPCA_PassOut", RpcTarget.All));
            Check("one who passes out on the way comes down unhurt (17)", faint.Took && faint.GaveUp > 1.4f && faint.GaveUp < 1.8f && faint.Injured <= 0f, $"let go after {faint.GaveUp:0.00} s; {faint.Text}");
            Protect(true);
            ClearStatuses(Afflictions);
            if (!local.data.fullyConscious)
            {
                local.photonView.RPC("RPCA_UnPassOut", RpcTarget.All);
            }
            GloomSpirits.BlindUntil = 0f;
            yield return WarpOnto(floor + Vector3.up * 1.1f - way * 6f);
            yield return Steady(local);

            // Another player's scout, as this game shows it: along the way it was told, evenly, spun evenly, the spirit round it.
            other = new StandIn();
            yield return MakeStandIn(other, floor + way * 1f + Vector3.up * 1.2f);
            for (int i = 0; i < 2; i++)
            {
                yield return Loose(other, floor + way * 1f + Vector3.up * 1.2f);
                Character scout = other.Scout;
                float seconds = 3.6f, lead = i == 0 ? 900f : -900f, spin = i == 0 ? 1250f : -1250f;
                SpiritFlight told = SpiritFlight.Plan(scout, scout.refs.hip.Rig.position, seconds, 14f);
                if (told == null)
                {
                    Fail("a way for the other scout");
                    break;
                }
                SpiritFor(scout, 1 + i, i, lead, spin, seconds, 0f, told.Told());
                GloomSpirits.Spirit spirit = GloomSpirits.Around.LastOrDefault();
                LookAtPoint(local, scout.Center + Vector3.up * 1.5f);
                float offMost = 0f, unevenMost = 0f, nearest = 99f, farthest = 0f, spun = 0f, backwards = 0f, highest = 0f;
                int frames = 0, rough = 0;
                Vector3 last = scout.Center, facing = Flat(scout.refs.hip.transform.forward), stood = scout.refs.hip.Rig.position, moves = Vector3.zero;
                float packet = 0f;
                bool pictured = false;
                while (spirit != null && spirit.Flight != null)
                {
                    yield return new WaitForEndOfFrame();
                    if (spirit == null || spirit.Flight == null)
                    {
                        break;
                    }
                    Vector3 now = scout.Center, faces = Flat(scout.refs.hip.transform.forward);
                    float turned = -Vector3.SignedAngle(facing, faces, Vector3.up) * Mathf.Sign(spin);
                    spun += turned;
                    backwards = Mathf.Min(backwards, turned);
                    facing = faces;
                    // How evenly it moves on the screen: each frame's speed against the way's own at that moment.
                    Vector3 speed = (now - last) / Mathf.Max(0.001f, Time.deltaTime), wanted = (told.At(spirit.Age) - told.At(spirit.Age - Time.deltaTime)) / Mathf.Max(0.001f, Time.deltaTime);
                    if (spirit.Age > 0.4f)
                    {
                        float uneven = (speed - wanted).magnitude;
                        unevenMost = Mathf.Max(unevenMost, uneven);
                        rough += uneven > 6f ? 1 : 0;
                        frames++;
                        float round = Flat(spirit.Face - now).magnitude;
                        nearest = Mathf.Min(nearest, round);
                        farthest = Mathf.Max(farthest, round);
                    }
                    last = now;
                    offMost = Mathf.Max(offMost, spirit.Flight.Off);
                    highest = Mathf.Max(highest, now.y - stood.y);
                    // What the game does to a copy whenever it is told where the scout is: it gets the speed the scout had then.
                    packet += Time.deltaTime;
                    if (packet > 0.1f)
                    {
                        packet = 0f;
                        foreach (Bodypart part in scout.refs.ragdoll.partList)
                        {
                            part.Rig.linearVelocity = moves;
                        }
                        moves = wanted;
                    }
                    if (!pictured && spirit.Age > 1.5f)
                    {
                        pictured = true;
                        Screenshot("flight-other-" + i);
                    }
                }
                yield return new WaitForSeconds(0.3f);
                Check($"another player's scout flies along the way told, and spins, evenly on this screen, the spirit round it ({(i == 0 ? "counterclockwise" : "clockwise")}, 17)",
                    offMost < 0.8f && rough < frames / 20 && backwards > -12f && Mathf.Abs(spun - Mathf.Abs(spin)) < 60f && nearest > 0.7f && farthest < 2.1f && Flat(scout.refs.hip.Rig.position - told.End).magnitude < 1.2f,
                    $"standing up {scout.data.currentRagdollControll:0.0}; at most {offMost:0.00} m off its way, {highest:0.0} m up; in {rough} of {frames} frames more than 6 m/s off the way's speed (at most {unevenMost:0.0}); turned by {spun:0} of {Mathf.Abs(spin):0} degrees, at most {-backwards:0} back in a frame; the spirit {nearest:0.0}-{farthest:0.0} m from its middle; set down {Flat(scout.refs.hip.Rig.position - told.End).magnitude:0.0} m from the place told");
                yield return new WaitForSeconds(1f);
            }
            other.Remove();
            other = null;
        }
        finally
        {
            running = false;
            mouse.UnpatchSelf();
            SpiritsGone();
            GloomSpirits.BlindUntil = 0f;
            Ascents._currentAscent = climbed;
            HostOptions.Invalidate();
            other?.Remove();
            Protect(true);
            calm();
        }
        yield return UntilUp(local);
    }
}
