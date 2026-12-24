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

/// <summary>Nothing shot inside the Gloom's sleepy fog gets out of it (15): the Rescue Claw, both rope cannons, the Chain Launcher, the Anti-Zooka, the Blowgun.</summary>
internal sealed partial class Runner
{
    /// <summary>What was shot since the list was cleared: with what, where to, and the scout it caught (-1: none).</summary>
    private static readonly List<(string what, Vector3 to, int whom)> shotsSeen = new List<(string, Vector3, int)>();
    private static RopeAnchorProjectile ropeShot;

    private static void ClawShot(bool hitNothing, Vector3 targetPos) => shotsSeen.Add((hitNothing ? "the claw into the air" : "the claw", targetPos, -1));

    private static void ClawCaught(PhotonView characterView) => shotsSeen.Add(("the claw on a scout", characterView.GetComponent<Character>().Center, characterView.ViewID));

    private static void RopeShot(RopeAnchorProjectile __instance, Vector3 to, float ropeLength)
    {
        ropeShot = __instance;
        shotsSeen.Add(($"a rope of {ropeLength:0.0} segments", to, -1));
    }

    private static bool KeptInFog(Character scout) => scout.GetComponents<MonoBehaviour>().Any(c => c.GetType().Name == "KeptInTheFog");

    private static void ChainShot(Vector3 to) => shotsSeen.Add(("a chain", to, -1));

    /// <summary>What the Anti-Zooka's view meets as it is fired (before the mod's own prefix).</summary>
    private static string zookaAim;

    private static void ZookaShot(Action_RaycastSpawnSomething __instance)
    {
        Vector3 from = __instance.rayOrigin.position, way = MainCamera.instance.transform.forward;
        Collider body = __instance.raycastResult.collider;
        zookaAim = $"aimed {Mathf.Asin(way.y) * Mathf.Rad2Deg:0} degrees up from {from.y - Shader.GetGlobalFloat("HeightFogHeight"):+0.0;-0.0} m, its view meets {(__instance.hitRecentRaycast && body != null ? $"{body.transform.root.name}/{body.name} ({LayerMask.LayerToName(body.gameObject.layer)}{(body.isTrigger ? ", a trigger" : "")}) after {__instance.raycastResult.distance:0.00} m" : "nothing")}";
    }

    private static void DartShot(int characterID, Vector3 endpoint) => shotsSeen.Add(("a dart", endpoint, characterID));

    /// <summary>
    /// Held and fired for real (the use button), from a stage in the fog at a wall that rises out of it: on 15 the four
    /// launchers can be fired at the part of the wall in the fog and not at the part over it, on 14 at both. The
    /// Anti-Rope Cannon's rope ends in the fog, a scout at its end with their head in there; the Anti-Zooka's bubble and
    /// the Blowgun's dart stay in it. From over the fog everything can be fired into it, a scout in there caught by the
    /// claw too. On the Shore, far below the height the fog has in the Gloom, nothing changes.
    /// </summary>
    private IEnumerator SleepyFogShotCheck()
    {
        Character local = Local;
        int climbed = Ascents._currentAscent;
        List<GameObject> made = new List<GameObject>();
        StandIn other = null;
        Harmony notes = new Harmony("UltimateAscent.SmokeTest.fogshots");
        void Note(Type type, string method, string by) => notes.Patch(AccessTools.Method(type, method), postfix: new HarmonyMethod(typeof(Runner), by));
        Note(typeof(CharacterInput), "Sample", nameof(UseInput));
        Note(typeof(RescueHook), nameof(RescueHook.RPCA_RescueWall), nameof(ClawShot));
        Note(typeof(RescueHook), nameof(RescueHook.RPCA_RescueCharacter), nameof(ClawCaught));
        Note(typeof(RopeAnchorProjectile), nameof(RopeAnchorProjectile.GetShot), nameof(RopeShot));
        Note(typeof(JungleVine), nameof(JungleVine.ForceBuildVine_RPC), nameof(ChainShot));
        Note(typeof(Action_RaycastDart), nameof(Action_RaycastDart.RPC_DartImpact), nameof(DartShot));
        notes.Patch(AccessTools.Method(typeof(Action_RaycastSpawnSomething), nameof(Action_RaycastSpawnSomething.RunAction)), prefix: new HarmonyMethod(typeof(Runner), nameof(ZookaShot)) { priority = Priority.First });
        Action calm = CalmForMeasuring();
        Protect(true);
        bool running = true;
        IEnumerator NoGhosts()
        {
            while (running)
            {
                if (GhostBallSpawner.Instance != null)
                {
                    GhostBallSpawner.Instance.tick = 0f;
                    if (GhostBallSpawner.Instance.currentGhostBall != null)
                    {
                        PhotonNetwork.Destroy(GhostBallSpawner.Instance.currentGhostBall.gameObject);
                    }
                }
                if (other?.Scout != null)
                {
                    other.Stay();
                }
                yield return null;
            }
        }
        void On(int ascent)
        {
            Ascents._currentAscent = ascent;
            HostOptions.Invalidate();
        }
        // Aimed at a point for this long.
        IEnumerator Aim(Func<Vector3> at, float seconds)
        {
            for (float until = Time.time + seconds; Time.time < until;)
            {
                LookAtPoint(local, at());
                yield return null;
            }
        }
        // The use button held for up to this long, until something is shot.
        IEnumerator Shoot(Func<Vector3> at, float seconds, Func<bool> done = null)
        {
            shotsSeen.Clear();
            ropeShot = null;
            yield return Aim(at, 0.8f);
            useButton = true;
            for (float until = Time.time + seconds; Time.time < until && !(done?.Invoke() ?? shotsSeen.Count > 0);)
            {
                LookAtPoint(local, at());
                yield return null;
            }
            useButton = false;
            yield return null;
            yield return null;
        }
        string Shots(float surface) => shotsSeen.Count == 0 ? "nothing shot" : string.Join(", ", shotsSeen.Select(s => $"{s.what} to {s.to.y - surface:+0.0;-0.0} m{(s.whom != -1 ? " (a scout hit)" : "")}"));
        string Left()
        {
            if (held == null)
            {
                return "used up";
            }
            RopeShooter cannon = held.GetComponent<RopeShooter>();
            OptionableIntItemData uses = held.GetData<OptionableIntItemData>(DataEntryKey.ItemUses);
            return cannon != null ? $"{(cannon.HasAmmo ? 1 : 0)} shots" : uses.HasData ? $"{uses.Value} uses" : "no count";
        }
        string chainPrefab = ItemByName("ChainShooter").GetComponent<VineShooter>().vinePrefab.name;
        void Tidy()
        {
            foreach (RopeAnchorWithRope anchor in FindObjectsByType<RopeAnchorProjectile>(FindObjectsSortMode.None).Select(p => p.GetComponent<RopeAnchorWithRope>()))
            {
                if (anchor.ropeInstance != null)
                {
                    PhotonNetwork.Destroy(anchor.ropeInstance);
                }
                PhotonNetwork.Destroy(anchor.gameObject);
            }
            foreach (JungleVine chain in FindObjectsByType<JungleVine>(FindObjectsSortMode.None).Where(v => v.name.StartsWith(chainPrefab)))
            {
                PhotonNetwork.Destroy(chain.gameObject);
            }
            foreach (AntiSphere bubble in FindObjectsByType<AntiSphere>(FindObjectsSortMode.None).Where(b => b.hasLifetime))
            {
                PhotonNetwork.Destroy(bubble.gameObject);
            }
        }
        try
        {
            Item clawItem = ItemByName("RescueHook"), ropeItem = ItemByName("RopeShooter"), antiItem = ItemByName("RopeShooterAnti"), chainItem = ItemByName("ChainShooter"),
                zookaItem = ItemByName("AntiZooka"), dartItem = ItemByName("HealingDart Variant");
            if (clawItem == null || ropeItem == null || antiItem == null || chainItem == null || zookaItem == null || dartItem == null)
            {
                Fail("the shooting items", "one of them is missing from the item database");
                yield break;
            }

            // On the Shore: over 700 m below the fog's height in the Gloom, and nothing to hold a shot back.
            if (!Map.InGloom)
            {
                On(15);
                yield return UntilUp(local);
                yield return new WaitForSeconds(1f);
                Vector3 eye = MainCamera.instance.transform.position;
                Vector3 high = Enumerable.Range(0, 24).Select(i => eye + Quaternion.Euler(0f, i * 15f, 0f) * Vector3.forward * 10f + Vector3.up * 4f)
                    .FirstOrDefault(p => !Physics.Linecast(eye, p, HelperFunctions.AllPhysicalExceptCharacter, QueryTriggerInteraction.Ignore));
                if (high != Vector3.zero)
                {
                    made.Add(TestBlock("shore wall", high, new Vector3(4f, 4f, 0.5f), high - eye));
                    yield return SpawnIntoHand(clawItem);
                    yield return Aim(() => high, 1.5f);
                    Transform view = MainCamera.instance.transform;
                    bool meets = Physics.Raycast(view.position, view.forward, out RaycastHit met, 60f, HelperFunctions.GetMask(HelperFunctions.LayerType.AllPhysicalExceptDefault), QueryTriggerInteraction.Ignore);
                    RescueHook claw = held != null ? held.GetComponent<RescueHook>() : null;
                    Check("outside the Gloom the Rescue Claw reaches up as before (15)", held != null && held.CanUsePrimary() && float.IsPositiveInfinity(SleepyFogShots.WayOut(view.position, Vector3.up)),
                        $"{Map.CurrentPlace}, the eye at {view.position.y:0} m, the fog's height as the game has it now {Shader.GetGlobalFloat("HeightFogHeight"):0}; aimed at a wall 4 m up and 10 m off: can be fired {held != null && held.CanUsePrimary()}; the view meets {(meets ? $"{met.collider.name} after {met.distance:0.0} m" : "nothing")}, up on their feet {local.data.fallSeconds <= 0f && local.data.fullyConscious}, the way out {SleepyFogShots.WayOut(view.position, Vector3.up):0.0} m");
                    if (claw != null)
                    {
                        Info("the Rescue Claw as the game has it", $"pulls with {claw.launchForce:0} (lift {claw.liftForce:0}, drag {claw.extraDragSelf:0.00} a step) for at most {claw.maxWallHookTime:0.0} s or up to {claw.stopPullDistance:0.0} m from a wall, {claw.maxScoutHookTime:0.0} s or {claw.stopPullFriendDistance:0.0} m with a scout; nothing nearer than {claw.minRaycastDistance:0.0} m; reach now {claw.range:0}/{claw.rangeDownward:0} m; a step takes {Time.fixedDeltaTime * 1000f:0.0} ms, gravity {Physics.gravity.y:0.0}");
                    }
                    yield return PutAway(clawItem);
                }
            }

            yield return ToTheGloom();
            if (!Map.InGloom)
            {
                Info("the checks of shots in the sleepy fog are skipped", $"no Gloom on this map ({Map.CurrentPlace}); run with -Biome MS");
                yield break;
            }
            StartCoroutine(NoGhosts());
            float surface = Shader.GetGlobalFloat("HeightFogHeight");

            // A stage in the fog (the eye about 3 m under its surface) and a wall 10 m off that rises out of it, nothing between.
            Vector3 floor = Vector3.zero, way = Vector3.zero, eyeOnStage = Vector3.zero;
            IEnumerable<Vector3> spots = FindObjectsByType<StatusFieldGloom>(FindObjectsSortMode.None).Where(f => f.isActiveAndEnabled).Select(f => f.transform.position)
                .Concat(FindObjectsByType<Item>(FindObjectsSortMode.None).Where(i => i.gameObject.name.StartsWith("Glizzy_CattailVariant")).Select(i => i.transform.position));
            foreach (Vector3 near in spots)
            {
                if (!GhostLane(near, 6f, out floor, out _, out _, at => at.y + 5f < surface))
                {
                    continue;
                }
                eyeOnStage = new Vector3(floor.x, surface - 3f, floor.z);
                bool Free(Vector3 from, Vector3 to) => !Physics.Linecast(from, to, HelperFunctions.AllPhysicalExceptCharacter, QueryTriggerInteraction.Collide);
                way = Enumerable.Range(0, 48).Select(i => Quaternion.Euler(0f, i * 7.5f, 0f) * Vector3.forward).FirstOrDefault(w =>
                    new[] { -3f, -2f, -1f, 0f, 1f, 2f, 3f, 5f }.All(h => Free(eyeOnStage, eyeOnStage + w * 10.5f + Vector3.up * (3f + h))
                        && Free(eyeOnStage + Vector3.up * 7.6f, eyeOnStage + w * 10.5f + Vector3.up * (3f + h)))
                    && !Physics.CheckSphere(eyeOnStage, 1.8f, HelperFunctions.AllPhysicalExceptCharacter, QueryTriggerInteraction.Ignore));
                if (way != Vector3.zero)
                {
                    break;
                }
            }
            if (way == Vector3.zero)
            {
                Fail("open room in the sleepy fog", "no clear line of 10 m found");
                yield break;
            }
            Info("the sleepy fog here", $"surface {surface:0.00}, the ground {surface - floor.y:0.0} m under it at {floor:F0}");
            Vector3 stageTop = new Vector3(floor.x, surface - 4.6f, floor.z);
            GameObject stage = TestBlock("fog stage", stageTop + Vector3.down * 0.25f, new Vector3(3f, 0.5f, 3f), way);
            made.Add(stage);
            Vector3 foot = new Vector3(floor.x, surface, floor.z) + way * 10f;
            GameObject wall = TestBlock("fog wall", foot + Vector3.up * 0.5f + way * 0.25f, new Vector3(5f, 11f, 0.5f), way);
            made.Add(wall);
            Collider wallBody = wall.GetComponent<Collider>();
            Vector3 OnWall(float high) => foot + Vector3.up * high;
            yield return WarpOnto(stageTop + Vector3.up * 1.1f);

            // The stand-in, no longer held where it was put.
            void LetGoOf()
            {
                StandIn free = other;
                other = null;
                foreach (Bodypart part in free.Scout.refs.ragdoll.partList)
                {
                    part.Rig.isKinematic = false;
                }
            }

            // Whether it can be fired, at each height of the wall, against where the view really meets it.
            string text = null;
            bool right = true;
            IEnumerator Read(int ascent, float limit)
            {
                List<string> read = new List<string>();
                right = true;
                foreach (float high in new[] { limit - 2f, limit - 0.4f, limit + 0.4f, limit + 2f })
                {
                    yield return Aim(() => OnWall(high), 0.8f);
                    int frames = 0, wrong = 0, can = 0;
                    float met = 0f;
                    for (float until = Time.time + 0.4f; Time.time < until;)
                    {
                        Transform eye = MainCamera.instance.transform;
                        if (held != null && wallBody.Raycast(new Ray(eye.position, eye.forward), out RaycastHit hit, 40f) && Mathf.Abs(hit.point.y - surface - limit) > 0.03f)
                        {
                            met = hit.point.y - surface;
                            frames++;
                            can += held.CanUsePrimary() ? 1 : 0;
                            wrong += held.CanUsePrimary() == (ascent < 15 || met < limit) ? 0 : 1;
                        }
                        LookAtPoint(local, OnWall(high));
                        yield return null;
                    }
                    right &= frames > 5 && wrong == 0;
                    read.Add($"{met:+0.0;-0.0} m {(can == 0 ? "no" : can == frames ? "yes" : $"{can} of {frames} frames")}");
                }
                text = string.Join(", ", read);
            }

            foreach (Item item in new[] { clawItem, ropeItem, antiItem, chainItem })
            {
                string name = item.GetName();
                float limit = item == clawItem ? 0f : -SleepyFogShots.LineEndsUnder;
                foreach (int ascent in new[] { 14, 15 })
                {
                    On(ascent);
                    yield return WarpOnto(stageTop + Vector3.up * 1.1f);
                    yield return SpawnIntoHand(item);
                    yield return Read(ascent, limit);
                    string aimed = text;
                    bool aimedRight = right;
                    if (item == clawItem)
                    {
                        yield return Aim(() => OnWall(2f), 0.5f);
                        Screenshot($"fogshots-claw-{ascent}");
                        yield return null;
                    }
                    string before = Left();
                    yield return Shoot(() => OnWall(2f), 3f);
                    string over = Shots(surface);
                    if (ascent < 15)
                    {
                        Check($"the {name} is fired out of the sleepy fog below 15 (14)", aimedRight && shotsSeen.Any(s => s.to.y > surface + 1f), $"can be fired at the wall: {aimed}; fired at it 2 m over the surface: {over}");
                    }
                    else
                    {
                        string after = Left();
                        bool kept = shotsSeen.Count == 0 && before == after;
                        yield return Shoot(() => OnWall(limit - 2f), 3f);
                        Check($"the {name} cannot be fired out of the sleepy fog, but inside it (15)", aimedRight && kept && shotsSeen.Count == 1 && Mathf.Abs(shotsSeen[0].to.y - surface - limit + 2f) < 0.5f,
                            $"can be fired at the wall: {aimed}; the button held, aimed 2 m over the surface: {over}, {before} before and {after} after; aimed 2 m under what it still reaches: {Shots(surface)}");
                    }
                    if (item == antiItem && ropeShot != null)
                    {
                        yield return new WaitForSeconds(8f);
                        yield return RopeEnd(ascent, "shot at the wall");
                    }
                    yield return PutAway(item);
                    Tidy();
                }
            }

            // How high the last shot rope reaches, and a scout at its end.
            IEnumerator RopeEnd(int ascent, string how, bool climb = false)
            {
                Rope rope = ropeShot != null ? ropeShot.GetComponent<RopeAnchorWithRope>().rope : null;
                if (rope == null || rope.SegmentCount == 0)
                {
                    Fail($"the Anti-Rope Cannon's rope ({ascent}, {how})", "none hangs there");
                    yield break;
                }
                float end = rope.GetRopeSegments().Max(s => s.position.y) - surface;
                string scout = "";
                bool headIn = true;
                if (climb)
                {
                    local.refs.items.EquipSlot(Optionable<byte>.None);
                    local.photonView.RPC("GrabRopeRpc", RpcTarget.All, rope.photonView, Mathf.Min(1, rope.SegmentCount - 1));
                    yield return new WaitForSeconds(3f);
                    float head = local.Head.y - surface, eye = MainCamera.instance.transform.position.y - surface;
                    headIn = local.data.isRopeClimbing && head < 0f && eye < 0f;
                    scout = $"; a scout at its end (holding on {local.data.isRopeClimbing}): head at {head:+0.0;-0.0} m, eye at {eye:+0.0;-0.0} m";
                    Screenshot($"fogshots-ropeend-{ascent}");
                    yield return null;
                    local.refs.ropeHandling.Stop();
                    yield return new WaitForSeconds(1f);
                }
                string found = $"{rope.SegmentCount} segments from {ropeShot.transform.position.y - surface:+0.0;-0.0} m up to {end:+0.0;-0.0} m{scout}";
                if (ascent < 15)
                {
                    Check($"the Anti-Rope Cannon's rope rises out of the sleepy fog below 15 ({ascent}, {how})", end > 1f, found);
                }
                else
                {
                    Check($"the Anti-Rope Cannon's rope ends 1 m under the sleepy fog's surface ({ascent}, {how})", Mathf.Abs(end + SleepyFogShots.LineEndsUnder) < 0.35f && headIn, found);
                }
            }

            // Pulled by the claw at the wall right under the surface: from the ground close by (steep) and from the stage. On 14
            // the scout flies out of the fog, on 15 no higher than its surface, but still up to it.
            // (The claw catches nothing nearer than 5 m.)
            Vector3 atWall = Enumerable.Range(0, 9).Select(i => GroundUnder(foot - way * (4f + i * 0.5f) + Vector3.down * 3f))
                .First(g => Vector3.Distance(g + Vector3.up * 1.6f, OnWall(-0.4f)) > 5.8f);
            foreach (bool steep in new[] { true, false })
            {
                foreach (int ascent in new[] { 14, 15 })
                {
                    On(ascent);
                    stage.SetActive(!steep);
                    yield return WarpOnto((steep ? atWall : stageTop) + Vector3.up * 1.1f);
                    yield return UntilUp(local);
                    yield return SpawnIntoHand(clawItem);
                    float from = local.Head.y - surface;
                    yield return Shoot(() => OnWall(-0.4f), 3f);
                    string shot = Shots(surface);
                    float head = float.MinValue, eye = float.MinValue, hip = float.MinValue, fast = 0f, limp = 0f, letGoAt = -1f, keptFor = 0f, risingAtLetGo = 0f;
                    RescueHook puller = held != null ? held.GetComponent<RescueHook>() : null;
                    bool pictured = false;
                    for (float until = Time.time + 4f; Time.time < until;)
                    {
                        yield return null;
                        head = Mathf.Max(head, local.Head.y - surface);
                        eye = Mathf.Max(eye, MainCamera.instance.transform.position.y - surface);
                        hip = Mathf.Max(hip, local.Center.y - surface);
                        fast = Mathf.Max(fast, local.refs.hip.Rig.linearVelocity.magnitude);
                        if (letGoAt < 0f && puller != null && !puller.isPulling)
                        {
                            letGoAt = Time.time;
                            risingAtLetGo = local.refs.hip.Rig.linearVelocity.y;
                        }
                        if (letGoAt >= 0f)
                        {
                            limp += local.data.fallSeconds > 0f ? Time.deltaTime : 0f;
                            keptFor += KeptInFog(local) ? Time.deltaTime : 0f;
                        }
                        if (!pictured && until - Time.time < 3.3f)
                        {
                            pictured = true;
                            Screenshot($"fogshots-swing-{(steep ? "steep" : "level")}-{ascent}");
                        }
                    }
                    string found = $"{shot}; the head from {from:+0.0;-0.0} m up to {head:+0.00;-0.00} m, the eye {eye:+0.00;-0.00} m, the hips {hip:+0.00;-0.00} m, at most {fast:0} m/s; let go while rising at {risingAtLetGo:0.0} m/s, then limp for {limp:0.0} s and kept in the fog for {keptFor:0.0} s";
                    string where = steep ? "from the ground beside the wall" : "from 10 m off";
                    if (steep && ascent < 15)
                    {
                        Info($"the Rescue Claw's pull ({ascent}, {where})", found);
                    }
                    else if (ascent < 15)
                    {
                        Check($"the Rescue Claw swings a scout out of the sleepy fog below 15 ({ascent}, {where})", shotsSeen.Count == 1 && head > 0.5f, found);
                    }
                    else
                    {
                        Check($"the Rescue Claw's pull does not swing a scout out of the sleepy fog ({ascent}, {where})", shotsSeen.Count == 1 && head < 0f && eye < 0f && head > -1.5f, found);
                    }
                    yield return UntilUp(local);
                    yield return PutAway(clawItem);
                }
            }

            // From here on the scout is on the ground: nothing over their head.
            stage.SetActive(false);

            // Shot at the ground of the fog, a few steps ahead.
            foreach (int ascent in new[] { 14, 15 })
            {
                On(ascent);
                yield return WarpOnto(floor + Vector3.up * 1.1f);
                yield return SpawnIntoHand(antiItem);
                Vector3 ground = Enumerable.Range(0, 24).Select(i => GroundUnder(floor + Quaternion.Euler(0f, i * 15f, 0f) * way * 4f))
                    .FirstOrDefault(g => g.y < surface - 5f && !Physics.Linecast(floor + Vector3.up * 1.6f, g + Vector3.up * 0.2f, HelperFunctions.AllPhysicalExceptCharacter, QueryTriggerInteraction.Ignore)
                        && !Physics.Raycast(g + Vector3.up * 0.3f, Vector3.up, 12f, HelperFunctions.terrainMapMask, QueryTriggerInteraction.Ignore));
                yield return Shoot(() => ground, 3f);
                Info($"the Anti-Rope Cannon shot at the fog's ground ({ascent})", Shots(surface));
                yield return new WaitForSeconds(9f);
                yield return RopeEnd(ascent, "shot at the ground", climb: ascent >= 15);
                yield return PutAway(antiItem);
                Tidy();
            }

            // The Anti-Zooka's bubble, aimed up out of the fog and level.
            foreach ((int ascent, float up) in new[] { (14, 50f), (15, 50f), (15, 0f) })
            {
                On(ascent);
                yield return WarpOnto(floor + Vector3.up * 1.1f);
                yield return SpawnIntoHand(zookaItem);
                HashSet<AntiSphere> before = new HashSet<AntiSphere>(FindObjectsByType<AntiSphere>(FindObjectsSortMode.None));
                AntiSphere bubble = null;
                zookaAim = "not fired";
                Vector3 to = MainCamera.instance.transform.position + Quaternion.LookRotation(way) * Quaternion.Euler(-up, 0f, 0f) * Vector3.forward * 30f;
                yield return Shoot(() => to, 4f, () => (bubble = FindObjectsByType<AntiSphere>(FindObjectsSortMode.None).FirstOrDefault(b => !before.Contains(b))) != null);
                if (bubble == null)
                {
                    Fail($"the Anti-Zooka's bubble ({ascent}, aimed {up:0} degrees up)", $"none came; can be fired {held != null && held.CanUsePrimary()}, {Left()}");
                }
                else
                {
                    float grown = 0f;
                    for (float until = Time.time + 4f; Time.time < until && bubble != null;)
                    {
                        yield return null;
                        grown = Mathf.Max(grown, bubble != null ? bubble.coll.radius * bubble.transform.lossyScale.x : 0f);
                    }
                    float middle = bubble != null ? bubble.transform.position.y - surface : float.NaN;
                    float off = bubble != null ? Vector3.ProjectOnPlane(bubble.transform.position - local.Center, Vector3.up).magnitude : float.NaN;
                    string found = $"{zookaAim}; its middle {middle:+0.0;-0.0} m from the surface and {off:0.0} m off, {grown:0.0} m to its edge: its top at {middle + grown:+0.0;-0.0} m";
                    Check(ascent < 15 ? $"the Anti-Zooka's bubble opens over the sleepy fog below 15 ({ascent})" : $"the Anti-Zooka's bubble stays in the sleepy fog ({ascent}, aimed {up:0} degrees up)",
                        ascent < 15 ? middle + grown > 2f : middle + grown < 0f && middle + grown > (up > 0f ? -1f : -7f), found);
                }
                yield return PutAway(zookaItem);
                Tidy();
            }

            // A teammate over the fog and in it: the Blowgun's dart and the claw.
            On(15);
            stage.SetActive(true);
            yield return WarpOnto(stageTop + Vector3.up * 1.1f);
            other = new StandIn();
            StandIn mate = other;
            yield return MakeStandIn(mate, OnWall(2.2f) - way * 1f);
            foreach ((int ascent, float high) in new[] { (14, 2.2f), (15, 2.2f), (15, -2.2f) })
            {
                On(ascent);
                mate.Put(OnWall(high) - way * 1f);
                int id = mate.Scout.photonView.ViewID;
                yield return WarpOnto(stageTop + Vector3.up * 1.1f);
                bool reaches = ascent < 15 || high < 0f;
                string where = $"a teammate {Mathf.Abs(high):0.0} m {(high > 0f ? "over" : "under")} the surface";
                yield return SpawnIntoHand(dartItem);
                yield return Shoot(() => mate.Scout.Center, 3f);
                Check($"the Blowgun's dart from the sleepy fog {(reaches ? "hits" : "does not reach")} {where} ({ascent})",
                    shotsSeen.Count == 1 && (reaches ? shotsSeen[0].whom == id : shotsSeen[0].whom == -1 && Mathf.Abs(shotsSeen[0].to.y - surface) < 0.05f), Shots(surface));
                yield return PutAway(dartItem);
                yield return SpawnIntoHand(clawItem);
                yield return Aim(() => mate.Scout.Center, 1f);
                bool can = held != null && held.CanUsePrimary(), marked = held != null && held.raycastingCharacter;
                Check($"the Rescue Claw in the sleepy fog {(reaches ? "can" : "cannot")} be fired at {where} ({ascent})", can == reaches && marked == reaches, $"can be fired {can}, the crosshair marks a scout {marked}");
                yield return PutAway(clawItem);
            }

            // A teammate on the ground, pulled up by a scout right under the surface.
            stage.SetActive(false);
            Vector3 ledgeTop = new Vector3(floor.x, surface - 2.4f, floor.z);
            GameObject ledge = TestBlock("fog ledge", ledgeTop + Vector3.down * 0.25f, new Vector3(1.6f, 0.5f, 1.6f), way);
            made.Add(ledge);
            Vector3 below = GroundUnder(new Vector3(floor.x, surface - 4f, floor.z) + way * 5f) + Vector3.up * 1f;
            foreach (int ascent in new[] { 14, 15 })
            {
                On(ascent);
                other = mate;
                mate.Put(below);
                yield return WarpOnto(ledgeTop + Vector3.up * 1.1f);
                yield return SpawnIntoHand(clawItem);
                yield return Shoot(() => mate.Scout.Center, 3f);
                bool hooked = shotsSeen.Count == 1 && shotsSeen[0].whom == mate.Scout.photonView.ViewID;
                float eye = MainCamera.instance.transform.position.y - surface, head = float.MinValue, hip = mate.Scout.Center.y - surface, from = hip;
                LetGoOf();
                for (float until = Time.time + 3f; Time.time < until;)
                {
                    yield return null;
                    head = Mathf.Max(head, mate.Scout.Head.y - surface);
                    hip = Mathf.Max(hip, mate.Scout.Center.y - surface);
                }
                string found = $"the claw fired from {eye:+0.0;-0.0} m, {Shots(surface)}; the teammate's hips from {from:+0.0;-0.0} m up to {hip:+0.00;-0.00} m, the head up to {head:+0.00;-0.00} m";
                if (ascent < 15)
                {
                    Info($"a teammate pulled inside the sleepy fog ({ascent})", found);
                }
                else
                {
                    Check($"a teammate pulled inside the sleepy fog stays in it ({ascent})", hooked && head < 0f && hip > from + 1f, found);
                }
                yield return PutAway(clawItem);
            }
            Destroy(ledge);

            // From over the fog into it: everything as in the game, a teammate in there pulled out.
            Vector3 upperTop = new Vector3(floor.x, surface + 3f, floor.z);
            made.Add(TestBlock("upper stage", upperTop + Vector3.down * 0.25f, new Vector3(2.4f, 0.5f, 2.4f), way));
            other = mate;
            mate.Put(OnWall(6f) + way * 6f);
            On(15);
            List<string> down = new List<string>();
            bool all = true;
            foreach (Item item in new[] { clawItem, ropeItem, antiItem, chainItem })
            {
                yield return WarpOnto(upperTop + Vector3.up * 1.1f);
                yield return SpawnIntoHand(item);
                yield return Aim(() => OnWall(-2f), 1f);
                bool can = held != null && held.CanUsePrimary();
                all &= can;
                down.Add($"{item.GetName()} {(can ? "yes" : "no")}");
                yield return PutAway(item);
            }
            Check("from over the sleepy fog everything can be fired into it (15)", all, $"the eye {MainCamera.instance.transform.position.y - surface:0.0} m over the surface, aimed at the wall 2 m under it: {string.Join(", ", down)}");
            // (They were just swung by a claw fired in the fog, which keeps them in it while they are limp: 20 s here.)
            mate.Put(OnWall(-2.2f) - way * 1f);
            yield return SpawnIntoHand(clawItem);
            stage.SetActive(true);
            yield return WarpOnto(stageTop + Vector3.up * 1.1f);
            yield return Shoot(() => mate.Scout.Center, 3f);
            mate.Scout.Fall(20f);
            yield return new WaitForSeconds(1.5f);
            bool keptBefore = KeptInFog(mate.Scout);
            yield return PutAway(clawItem);
            stage.SetActive(false);
            yield return WarpOnto(upperTop + Vector3.up * 1.1f);
            yield return SpawnIntoHand(clawItem);
            yield return Shoot(() => mate.Scout.Center, 4f);
            bool caught = shotsSeen.Count == 1 && shotsSeen[0].whom == mate.Scout.photonView.ViewID;
            string caughtText = Shots(surface);
            float lifted = mate.Scout.Center.y - surface, top = lifted;
            LetGoOf();
            for (float until = Time.time + 3f; Time.time < until;)
            {
                yield return null;
                top = Mathf.Max(top, mate.Scout.Center.y - surface);
            }
            Check("a scout over the sleepy fog still pulls a teammate out of it with the Rescue Claw, also one just swung in there (15)", caught && keptBefore && !KeptInFog(mate.Scout) && top > 0f,
                $"{caughtText}; kept in the fog before {keptBefore}, after {KeptInFog(mate.Scout)}; the teammate from {lifted:+0.0;-0.0} m up to {top:+0.0;-0.0} m");
            yield return PutAway(clawItem);
            mate.Remove();
        }
        finally
        {
            running = false;
            useButton = false;
            notes.UnpatchSelf();
            other?.Remove();
            Tidy();
            foreach (GameObject block in made)
            {
                Destroy(block);
            }
            On(climbed);
            calm();
            Protect(true);
        }
    }
}
