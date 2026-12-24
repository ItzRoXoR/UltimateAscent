using System.Collections;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using Photon.Pun;
using UltimateAscent.Compat;
using UltimateAscent.Core;
using UltimateAscent.Features;
using UnityEngine;
using Zorro.Core;

namespace UltimateAscent.SmokeTest;

/// <summary>The narrow corridor between the last campfire and the Citadel's great hall, and the arrow traps in it.</summary>
internal sealed partial class Runner
{
    private static string Spot(Vector3 v) => $"({v.x:0.0}, {v.y:0.0}, {v.z:0.0})";

    /// <summary>A picture from a place towards another, by a camera of its own.</summary>
    private IEnumerator LookFrom(Vector3 from, Vector3 at, string picture, float view = 70f)
    {
        GameObject holder = new GameObject("UltimateAscentTestCamera");
        try
        {
            Camera camera = holder.AddComponent<Camera>();
            camera.depth = (Camera.main != null ? Camera.main.depth : 0f) + 10f;
            camera.fieldOfView = view;
            camera.nearClipPlane = 0.05f;
            camera.farClipPlane = 600f;
            holder.transform.position = from;
            holder.transform.LookAt(at);
            yield return new WaitForSeconds(0.5f);
            Screenshot(picture);
            // The picture is taken at the end of the frame: the camera stays till then.
            yield return new WaitForSeconds(0.3f);
        }
        finally
        {
            Destroy(holder);
        }
    }

    /// <summary>
    /// The corridor measured ("-Only corridorprobe"): floor, ceiling and both walls metre by metre from the campfire's room
    /// to the great hall; how the game's own traps sit in their walls; pictures.
    /// </summary>
    private IEnumerator CitadelCorridorProbe()
    {
        bool there = false;
        yield return ToTheCitadel(t => there = t);
        if (!there)
        {
            Info("the corridor probe is skipped", $"no arrow traps ({Map.CurrentPlace}); run with -Biome MS");
            yield break;
        }
        int mask = HelperFunctions.terrainMapMask;
        const float X = 7f;
        List<string> rows = new List<string>();
        for (float z = 1960f; z <= 2070f; z += 1f)
        {
            Vector3 from = new Vector3(X, 811f, z);
            if (!Physics.Raycast(from, Vector3.down, out RaycastHit floor, 60f, mask, QueryTriggerInteraction.Ignore))
            {
                rows.Add($"z {z:0}: no floor");
                continue;
            }
            string up = Physics.Raycast(floor.point + Vector3.up * 0.5f, Vector3.up, out RaycastHit ceiling, 400f, mask, QueryTriggerInteraction.Ignore) ? $"{ceiling.point.y - floor.point.y:0.0} ({ceiling.collider.name})" : "open";
            string Wall(float high, Vector3 way) => Physics.Raycast(floor.point + Vector3.up * high, way, out RaycastHit wall, 80f, mask, QueryTriggerInteraction.Ignore) ? $"{wall.distance:0.00}{(high == 1f ? "[" + wall.collider.name + " n " + wall.normal.x.ToString("0.00") + "," + wall.normal.y.ToString("0.00") + "," + wall.normal.z.ToString("0.00") + "]" : "")}" : "-";
            rows.Add($"z {z:0}: floor {floor.point.y:0.00} ({floor.collider.name}), up {up}, left {string.Join("/", new[] { 1f, 3f, 6f, 9f, 12f }.Select(h => Wall(h, Vector3.left)))}, right {string.Join("/", new[] { 1f, 3f, 6f, 9f, 12f }.Select(h => Wall(h, Vector3.right)))}");
        }
        for (int i = 0; i < rows.Count; i += 10)
        {
            Info($"the corridor, metre by metre ({i})", string.Join(" | ", rows.Skip(i).Take(10)));
        }

        ArrowShooter[] traps = Resources.FindObjectsOfTypeAll<ArrowShooter>().Where(s => s != null && s.gameObject.scene.IsValid()).ToArray();
        string Path(Transform tr, int most) => tr == null || most == 0 ? "" : Path(tr.parent, most - 1) + "/" + tr.name;
        foreach (ArrowShooter trap in traps.Where(t => t.transform.parent != null && (t.transform.parent.name == "Treasure Room Spawners" || t.transform.parent.name == "Central Tower Entrance")).Concat(traps.Where(t => t.isActiveAndEnabled && t.transform.parent != null && t.transform.parent.name == "Arrow Shooter").Take(6)))
        {
            Vector3 out3 = trap.transform.position + trap.shooter.forward * 3f;
            RaycastHit[] hits = Physics.RaycastAll(out3, -trap.shooter.forward, 6f, mask, QueryTriggerInteraction.Ignore).OrderBy(h => h.distance).ToArray();
            Collider own = trap.GetComponentInChildren<Collider>();
            MeshRenderer look = trap.GetComponentInChildren<MeshRenderer>();
            PhotonView view = trap.GetComponent<PhotonView>();
            global::Peak.GenericOptimizer sleeps = trap.GetComponent<global::Peak.GenericOptimizer>();
            DisableBasedOnRunSettings off = trap.GetComponent<DisableBasedOnRunSettings>();
            Info($"a game's trap: {Path(trap.transform, 3)}", $"active {trap.isActiveAndEnabled}, at {Spot(trap.transform.position)}, muzzle {Path(trap.shooter, 2)} {Spot(trap.shooter.position)} way {trap.shooter.forward:0.00}; "
                + $"along its line from 3 m out back, seen from its place (+ is out): {string.Join(", ", hits.Select(h => $"{3f - h.distance:0.00} {(h.collider.GetComponentInParent<ArrowShooter>() == trap ? "itself" : h.collider.name)}"))}; "
                + $"its collider {own?.GetType().Name} {(own != null ? own.bounds.size.ToString("0.00") : "-")}, look {(look != null ? look.bounds.size.ToString("0.00") + " centre " + (look.bounds.center - trap.transform.position).ToString("0.00") : "-")}, size {trap.transform.lossyScale:0.00}; "
                + $"range {trap.range}, reload {trap.reloadTime}, knockback {trap.knockback}, ammo {trap.ammo}; view {(view != null ? $"{view.ViewID} (scene {view.sceneViewId}, sync {view.Synchronization}, owner {view.OwnershipTransfer}, watches {string.Join(",", view.ObservedComponents.Select(c => c == null ? "null" : c.GetType().Name))}, group {view.Group}, prefix {view.Prefix})" : "none")}; "
                + $"sleeps {(sleeps != null ? $"past {sleeps.rangeToDisableScripts} m: {string.Join(",", sleeps.scriptsToDisable.Select(c => c == null ? "null" : c.GetType().Name))}" : "no")}; off by {(off != null ? off.disableIfSettingDisabled.ToString() : "-")}");
        }
        MapHandler map = Singleton<MapHandler>.Instance;
        Info("the parts of the map", string.Join(" | ", map.segments.Select((s, i) => $"{i}: {(s.segmentParent != null ? Path(s.segmentParent.transform, 3) + (s.segmentParent.activeInHierarchy ? " on" : " off") : "-")}, campfire {(s.segmentCampfire != null ? Path(s.segmentCampfire.transform, 4) + (s.segmentCampfire.activeInHierarchy ? " on" : " off") : "-")}, wall next {(s.wallNext != null ? Path(s.wallNext.transform, 3) : "-")}")) + $"; view numbers up to {PhotonNetwork.MAX_VIEW_IDS}; the scout at {Spot(Local.Center)}");

        float ground = Physics.Raycast(new Vector3(X, 811f, 2010f), Vector3.down, out RaycastHit under, 60f, mask, QueryTriggerInteraction.Ignore) ? under.point.y : 805f;
        yield return LookFrom(new Vector3(X, ground + 2f, 1992f), new Vector3(X, ground + 4f, 2050f), "corridor-from-the-campfire");
        yield return LookFrom(new Vector3(X, ground + 2f, 2020f), new Vector3(X, ground + 6f, 2060f), "corridor-middle");
        yield return LookFrom(new Vector3(X, ground + 2f, 2050f), new Vector3(X, ground + 4f, 1990f), "corridor-from-the-hall");
        ArrowShooter shown = traps.FirstOrDefault(t => t.transform.parent != null && t.transform.parent.name == "Treasure Room Spawners");
        if (shown != null)
        {
            Vector3 way = shown.shooter.forward;
            Vector3 side = Vector3.Cross(Vector3.up, way).normalized;
            yield return LookFrom(shown.transform.position + way * 3f + side * 1.5f + Vector3.up * 0.8f, shown.transform.position, "corridor-a-trap");
        }
    }

    /// <summary>
    /// The thirteen arrow traps in the corridor (17) ("-Only corridortraps"). At the beach, before the Citadel's parts are there:
    /// all stand already, spread over the whole length and over the lower 57.5% of the height, each like a trap of the
    /// game's own, with a number of its own; two hundred more choices are rolled. At the Citadel: none of those places is
    /// covered by the bricks and slabs that are there now; each of them hits a scout in its line; walking and running
    /// straight through. Gone on 16, back on 17. Forgotten, as by a game that has just joined: the same ones again.
    /// </summary>
    private IEnumerator CitadelCorridorCheck()
    {
        const int Wanted = 13;
        for (float until = Time.time + 15f; Time.time < until && CitadelCorridor.Built.Count < CitadelCorridor.Count;)
        {
            yield return null;
        }
        Transform temple = CitadelCorridor.temples.FirstOrDefault(t => t != null);
        if (temple == null || !CitadelCorridor.Measure(temple, out CitadelCorridor.Corridor corridor))
        {
            Info("the corridor trap check is skipped", $"temple {temple != null} ({Map.CurrentPlace}); run with -Biome 88");
            yield break;
        }
        Character local = Local;
        int mask = HelperFunctions.terrainMapMask;
        // Half the corridor's height and 15% more.
        float top = corridor.height * 0.575f;
        float stretch = corridor.length / CitadelCorridor.Count;
        float Along(Vector3 at) => Vector3.Dot(at - corridor.start, corridor.along);
        float Up(Vector3 at) => at.y - corridor.start.y;
        bool Right(Vector3 way) => Vector3.Dot(way, Vector3.Cross(Vector3.up, corridor.along)) < 0f;
        List<ArrowShooter> Traps() => CitadelCorridor.known.Select(r => CitadelCorridor.Built.TryGetValue(r.view, out ArrowShooter t) ? t : null).ToList();
        string Describe(CitadelCorridor.Record r) => $"{Along(r.at):0.0} m in, {Up(r.at):0.0} m up {(Right(r.way) ? "right" : "left")} #{r.view}";
        List<CitadelCorridor.Record> first = CitadelCorridor.known.ToList();
        List<ArrowShooter> traps = Traps();
        // Heights count from where one walks (the floor, or a slab on it). For each place: that ground, the height over it, and how
        // far up its range that is (at a scout's height, or over their head).
        (float ground, float over, float share)[] Heights(List<CitadelCorridor.Record> places) => places.Select(p =>
        {
            float ground = CitadelCorridor.Ground(corridor, Along(p.at)), over = Up(p.at) - ground, tall = CitadelCorridor.ScoutTall;
            return (ground, over, over > tall ? (over - tall - 0.1f) / (top - 0.9f - ground - tall - 0.1f) : (over - 0.95f) / (tall - 0.1f - 0.95f));
        }).ToArray();
        GameObject lying = CitadelCorridor.StandIns(corridor);
        string stands = string.Join(", ", lying.GetComponentsInChildren<Collider>().Where(c => Along(c.bounds.max) > 0f && Along(c.bounds.min) < corridor.length && Up(c.bounds.min) < corridor.height).Select(c => $"{c.name} {Along(c.bounds.min):0.0}-{Along(c.bounds.max):0.0} m in, {Up(c.bounds.min):0.0}-{Up(c.bounds.max):0.0} m up, {Mathf.Abs(Vector3.Dot(c.bounds.center - corridor.start, Vector3.Cross(Vector3.up, corridor.along))):0.0} m aside"));
        (float ground, float over, float share)[] standing = Heights(first);
        DestroyImmediate(lying);
        int Head((float ground, float over, float share)[] of) => of.Count(h => h.over > CitadelCorridor.ScoutTall);
        Info("the rubble in the corridor, by its shapes", stands == "" ? "none" : stands);
        bool allStand = traps.Count == Wanted && traps.All(t => t != null && t.gameObject.activeInHierarchy);
        Check("thirteen arrow traps stand in the corridor into the Citadel from the start of the climb (17)", allStand,
            $"{traps.Count(t => t != null)} of {first.Count}; the corridor {corridor.length:0.0} m long, {corridor.height:0.0} m high; {string.Join("; ", first.Select(Describe))}");
        if (!allStand)
        {
            yield break;
        }

        // Spread: over the length, the walls and the heights.
        float[] along = first.Select(r => Along(r.at)).ToArray();
        float nearest = Enumerable.Range(1, along.Length - 1).Min(i => along[i] - along[i - 1]);
        float farthest = Enumerable.Range(1, along.Length - 1).Max(i => along[i] - along[i - 1]);
        Check("...one in every thirteenth of its length, shared out between both walls (17)",
            Enumerable.Range(0, along.Length).All(i => (int)(along[i] / stretch) == i) && nearest >= 0.89f && (first.Count(r => Right(r.way)) == 6 || first.Count(r => Right(r.way)) == 7),
            $"stretches of {stretch:0.0} m: {string.Join(" ", along.Select(a => (int)(a / stretch)))}; neighbours {nearest:0.0}-{farthest:0.0} m apart; {first.Count(r => Right(r.way))} on the right");
        Bounds[] plates = traps.Select(t => t.GetComponentInChildren<MeshRenderer>().bounds).ToArray();
        float[] heights = standing.Select(h => h.over).OrderBy(h => h).ToArray();
        Check("...all at different heights, each trap whole within the lower 57.5% of the corridor, four or five over a standing scout's head (17)",
            Head(standing) >= 4 && Head(standing) <= 5 && plates.All(b => Up(b.min) >= 0f && Up(b.max) <= top) && Enumerable.Range(1, heights.Length - 1).All(i => heights[i] > heights[i - 1]),
            $"{Head(standing)} over the head; over the ground there {string.Join(" ", heights.Select(h => h.ToString("0.00")))} m; the ground {string.Join(" ", standing.Select(h => h.ground.ToString("0.0")))} m up; the stones from {plates.Min(b => Up(b.min)):0.00} to {plates.Max(b => Up(b.max)):0.00} m of {top:0.00} m");

        // Each set in its wall like the game's own trap by the campfire.
        ArrowShooter own = temple.GetComponentsInChildren<ArrowShooter>(true).First(t => t.transform.parent.name != CitadelCorridor.HolderName);
        PhotonView ownView = own.GetComponent<PhotonView>();
        float MuzzleOut(ArrowShooter t) => Vector3.Dot(t.pos - t.transform.position, t.forward);
        List<string> crooked = new List<string>();
        for (int i = 0; i < traps.Count; i++)
        {
            ArrowShooter trap = traps[i];
            RaycastHit? wall = Physics.RaycastAll(trap.transform.position + trap.forward * 0.6f, -trap.forward, 1f, mask, QueryTriggerInteraction.Ignore).Where(h => h.collider.transform.IsChildOf(corridor.model)).OrderBy(h => h.distance).Select(h => (RaycastHit?)h).FirstOrDefault();
            float gap = wall.HasValue ? wall.Value.distance - 0.6f : 99f;
            if (Mathf.Abs(gap) > 0.02f || Vector3.Distance(trap.pos, trap.shooter.position) > 0.001f || Vector3.Angle(trap.forward, first[i].way) > 0.1f || Mathf.Abs(MuzzleOut(trap) - MuzzleOut(own)) > 0.01f
                || Vector3.Distance(trap.transform.lossyScale, own.transform.lossyScale) > 0.001f || Vector3.Angle(trap.transform.up, Vector3.up) > 5f)
            {
                crooked.Add($"{Describe(first[i])}: {gap:0.00} m off its wall, muzzle {MuzzleOut(trap):0.00} m out ({MuzzleOut(own):0.00}), remembered {Vector3.Distance(trap.pos, trap.shooter.position):0.000} m off, shoots {Vector3.Angle(trap.forward, first[i].way):0.0} degrees off, size {trap.transform.lossyScale:0.000} ({own.transform.lossyScale:0.000}), leans {Vector3.Angle(trap.transform.up, Vector3.up):0.0}");
            }
        }
        Check("...each flat on its wall, as large as the game's own and shooting straight across (17)", crooked.Count == 0, crooked.Count == 0 ? $"muzzles {MuzzleOut(own):0.00} m out of the wall, as the game's" : string.Join(" | ", crooked));
        PhotonView[] views = Resources.FindObjectsOfTypeAll<PhotonView>().Where(v => v != null && v.gameObject.scene.IsValid() && v.ViewID != 0).ToArray();
        string twice = string.Join(" ", views.GroupBy(v => v.ViewID).Where(g => g.Count() > 1).Select(g => $"{g.Key} x{g.Count()}"));
        Check("...each with a network number of its own; the trap they are made from keeps its number (17)",
            twice == "" && traps.Select((t, i) => PhotonNetwork.GetPhotonView(first[i].view) == t.GetComponent<PhotonView>()).All(same => same) && own != null && ownView.ViewID == ownView.sceneViewId && PhotonNetwork.GetPhotonView(ownView.ViewID) == ownView,
            $"numbers {string.Join(" ", first.Select(r => r.view))}; {views.Length} numbers in use, twice: {(twice == "" ? "none" : twice)}; the game's own #{ownView.ViewID} (scene {ownView.sceneViewId})");

        // Two hundred more choices with the corridor empty, as the host's was; and as many blind to the rubble.
        Transform holder = temple.Find(CitadelCorridor.HolderName);
        Collider[] stones = holder.GetComponentsInChildren<Collider>(true);
        List<List<CitadelCorridor.Record>> rolls = new List<List<CitadelCorridor.Record>>();
        List<List<CitadelCorridor.Record>> blind = new List<List<CitadelCorridor.Record>>();
        CitadelCorridor.Corridor bare = corridor;
        bare.rubble = new List<Collider>();
        float took = 0f, slowest = 0f;
        foreach (Collider stone in stones)
        {
            stone.enabled = false;
        }
        Physics.SyncTransforms();
        for (int i = 0; i < 200; i++)
        {
            System.Diagnostics.Stopwatch watch = System.Diagnostics.Stopwatch.StartNew();
            rolls.Add(CitadelCorridor.Choose(corridor));
            float ms = (float)watch.Elapsed.TotalMilliseconds;
            took += ms;
            slowest = Mathf.Max(slowest, ms);
            blind.Add(CitadelCorridor.Choose(bare));
            if (i % 4 == 3)
            {
                yield return null;
            }
        }
        lying = CitadelCorridor.StandIns(corridor);
        List<(float ground, float over, float share)[]> dealt = rolls.Select(Heights).ToList();
        DestroyImmediate(lying);
        System.Diagnostics.Stopwatch measuring = System.Diagnostics.Stopwatch.StartNew();
        CitadelCorridor.Measure(temple, out _);
        float measured = (float)measuring.Elapsed.TotalMilliseconds;
        foreach (Collider stone in stones)
        {
            stone.enabled = true;
        }
        Physics.SyncTransforms();
        bool Spread(List<CitadelCorridor.Record> places) => places.Count == Wanted
            && Enumerable.Range(0, places.Count).All(i => (int)(Along(places[i].at) / stretch) == i && Up(places[i].at) >= CitadelCorridor.HalfTall && Up(places[i].at) + CitadelCorridor.HalfTall <= top + 0.001f && (i == 0 || Along(places[i].at) - Along(places[i - 1].at) >= 2f * CitadelCorridor.HalfWide - 0.001f));
        List<CitadelCorridor.Record> every = rolls.SelectMany(r => r).ToList();
        // Dealt out in full: four or five over a scout's head, the others at their height, one in every part of its range; seven and
        // six to the walls (rubble may rarely leave no room for that).
        // (A wall's point comes back a fraction of a millimetre off: one right at the edge of its part counts for either.)
        bool Parts(float[] shares) => shares.OrderBy(u => u).Select((u, k) => u * shares.Length >= k - 0.02f && u * shares.Length <= k + 1.02f).All(own => own);
        int RightOnes(List<CitadelCorridor.Record> r) => r.Count(p => Right(p.way));
        bool Dealt(int i) => (Head(dealt[i]) == 4 || Head(dealt[i]) == 5) && (RightOnes(rolls[i]) == 6 || RightOnes(rolls[i]) == 7)
            && Parts(dealt[i].Where(h => h.over > CitadelCorridor.ScoutTall).Select(h => h.share).ToArray()) && Parts(dealt[i].Where(h => h.over <= CitadelCorridor.ScoutTall).Select(h => h.share).ToArray());
        int full = Enumerable.Range(0, rolls.Count).Count(Dealt);
        float above = (float)dealt.Average(Head) / Wanted;
        Check("two hundred choices: always thirteen, one in every thirteenth of the length, whole within the lower 57.5%, 35% of them over a standing scout's head, seven and six to the walls (17)", rolls.All(Spread) && full >= 195 && Mathf.Abs(above - 0.35f) < 0.015f,
            $"{rolls.Count(Spread)} of {rolls.Count}, {full} of them dealt out in full (the right wall has seven in {rolls.Count(r => RightOnes(r) == 7)}); over a scout's head {above * 100f:0.0}% (five in {dealt.Count(d => Head(d) == 5)}, four in {dealt.Count(d => Head(d) == 4)}); muzzles {every.Min(r => Up(r.at)):0.00}-{every.Max(r => Up(r.at)):0.00} m up; "
            + $"spots within their stretch {every.Min(r => Along(r.at) % stretch):0.00}-{every.Max(r => Along(r.at) % stretch):0.00} of {stretch:0.00} m; "
            + $"a choice takes {took / rolls.Count:0.0} ms (the slowest {slowest:0.0}), measuring {measured:0.0} ms");

        bool there = false;
        yield return ToTheCitadel(t => there = t);
        if (!there)
        {
            Info("the rest of the corridor trap check is skipped", $"no arrow traps about ({Map.CurrentPlace})");
            yield break;
        }
        // The rubble is there now: felt, not looked up.
        string Covered(CitadelCorridor.Record r)
        {
            bool Rubble(Collider c) => !c.transform.IsChildOf(corridor.model) && !c.transform.IsChildOf(holder);
            Collider over = Physics.OverlapBox(r.at + r.way * 0.3f, new Vector3(0.42f, 0.89f, 0.18f), Quaternion.LookRotation(r.way), mask, QueryTriggerInteraction.Ignore).FirstOrDefault(Rubble);
            if (over != null)
            {
                return over.name + " over it";
            }
            RaycastHit[] line = Physics.RaycastAll(r.at + r.way * 0.05f, r.way, 4f, mask, QueryTriggerInteraction.Ignore).Where(h => !h.collider.transform.IsChildOf(holder)).OrderBy(h => h.distance).ToArray();
            return line.Length > 0 && Rubble(line[0].collider) ? line[0].collider.name + " in its line" : null;
        }
        int coveredNow = every.Count(r => Covered(r) != null);
        int coveredBlind = blind.SelectMany(r => r).Count(r => Covered(r) != null);
        Collider[] inside = Physics.OverlapBox(corridor.start + corridor.along * corridor.length / 2f + Vector3.up * top / 2f, new Vector3(1.6f, top / 2f, corridor.length / 2f), Quaternion.LookRotation(corridor.along), mask, QueryTriggerInteraction.Ignore)
            .Where(c => !c.transform.IsChildOf(corridor.model) && !c.transform.IsChildOf(holder)).ToArray();
        Check("the Citadel's bricks and slabs, not there yet when the places are picked, never cover a trap or its line (17)",
            coveredNow == 0 && first.All(r => Covered(r) == null) && (inside.Length == 0 || coveredBlind > 0),
            $"{coveredNow} of {every.Count} places covered, {coveredBlind} of {blind.Sum(r => r.Count)} when chosen blind to them; in that part of the corridor: {(inside.Length == 0 ? "nothing" : string.Join(", ", inside.Select(c => $"{c.name} {Along(c.bounds.center):0.0} m in, {Up(c.bounds.center):0.0} m up")))}");
        traps = Traps();
        List<string> dumb = new List<string>();
        for (int i = 0; i < traps.Count; i++)
        {
            ArrowShooter trap = traps[i];
            float across = Physics.RaycastAll(trap.pos, trap.forward, 5f, mask, QueryTriggerInteraction.Ignore).Where(h => h.collider.transform.IsChildOf(corridor.model)).Select(h => h.distance).DefaultIfEmpty(-1f).Min();
            float reach = Vector3.Dot(LineEnds(trap).end - trap.pos, trap.forward);
            if (!trap.isActiveAndEnabled || GameFixes.Bore(trap).buried || !trap.lineRenderer.enabled || Mathf.Abs(reach - across) > 0.05f)
            {
                dumb.Add($"{Describe(first[i])}: awake {trap.isActiveAndEnabled}, buried {GameFixes.Bore(trap).buried}, line {trap.lineRenderer.enabled}, {reach:0.00} m of {across:0.00} m");
            }
        }
        Check("...all awake, their green lines drawn right across the corridor (17)", dumb.Count == 0 && first.SequenceEqual(CitadelCorridor.known), dumb.Count == 0 ? $"{traps.Count} traps, their places as before" : string.Join(" | ", dumb));

        Vector3 eye = corridor.start + Vector3.up * 1.7f;
        yield return LookFrom(eye - corridor.along * 1f, eye + corridor.along * 20f + Vector3.up * 0.5f, "corridor-traps-from-the-campfire");
        yield return LookFrom(eye + corridor.along * 12f, eye + corridor.along * 30f + Vector3.up * 0.5f, "corridor-traps-middle");
        yield return LookFrom(eye + corridor.along * (corridor.length + 1f), eye + corridor.along * 18f + Vector3.up * 0.5f, "corridor-traps-from-the-hall");
        int low = Enumerable.Range(0, first.Count).OrderBy(i => Up(first[i].at)).First();
        yield return LookFrom(first[low].at + first[low].way * 1.6f - corridor.along * 1.6f + Vector3.up * 0.6f, first[low].at + first[low].way * 0.3f, "corridor-traps-one");

        List<GameObject> blocks = new List<GameObject>();
        Vector3 home = local.Center;
        int climbed = Ascents._currentAscent;
        Harmony keys = new Harmony("UltimateAscent.SmokeTest.corridorkeys");
        keys.Patch(AccessTools.Method(typeof(CharacterInput), "Sample"), postfix: new HarmonyMethod(typeof(Runner), nameof(ForceInput)));
        keys.Patch(AccessTools.Method(typeof(CharacterInput), "Sample"), postfix: new HarmonyMethod(typeof(Runner), nameof(ForceCrouch)));
        System.Action calm = CalmForMeasuring();
        Protect(true);
        try
        {
            int HitsOf(ArrowShooter trap) => ArrowShots.HitsBy.TryGetValue(trap, out int n) ? n : 0;
            // On a test floor 0.9 m under the line, in the middle of the corridor (the line crosses their chest).
            IEnumerator StandBefore(ArrowShooter trap, float seconds, System.Action<int> hits)
            {
                float across = Physics.RaycastAll(trap.pos, trap.forward, 5f, mask, QueryTriggerInteraction.Ignore).Where(h => h.collider.transform.IsChildOf(corridor.model)).Select(h => h.distance).DefaultIfEmpty(2.4f).Min();
                Vector3 at = trap.pos + trap.forward * (across / 2f);
                GameObject floor = TestBlock("Corridor Floor", at + Vector3.down * 1.1f, new Vector3(1.4f, 0.4f, across - 0.4f), trap.forward);
                blocks.Add(floor);
                local.refs.afflictions.RemoveAllThorns();
                int before = HitsOf(trap);
                Vector3 shift = Vector3.zero;
                // (A scout comes to stand up to 0.3 m beside where they were put: put again until their body is in the line.)
                for (int go = 0; go < 4 && HitsOf(trap) == before; go++)
                {
                    local.photonView.RPC("WarpPlayerRPC", RpcTarget.All, at + shift + Vector3.up * 0.2f, false);
                    yield return new WaitForSeconds(0.1f);
                    for (float until = Time.time + 3f; Time.time < until && local.warping;)
                    {
                        yield return null;
                    }
                    for (float until = Time.time + seconds / 2f; Time.time < until && HitsOf(trap) == before;)
                    {
                        yield return null;
                    }
                    shift -= corridor.along * (Along(local.Center) - Along(at));
                }
                hits(HitsOf(trap) - before);
                blocks.Remove(floor);
                Destroy(floor);
            }
            List<string> misses = new List<string>();
            for (int i = 0; i < traps.Count; i++)
            {
                int hits = 0;
                yield return StandBefore(traps[i], 2f, h => hits = h);
                if (hits == 0)
                {
                    misses.Add($"{Describe(first[i])}, the scout at {Along(local.Center):0.0} m in, {Up(local.Center):0.0} m up");
                }
            }
            Check("each of them shoots a scout in its line (17)", misses.Count == 0, misses.Count == 0 ? $"{traps.Count} of {traps.Count}" : "missed: " + string.Join(" | ", misses));

            // Straight through, as somebody who does not look.
            float yaw = Quaternion.LookRotation(corridor.along).eulerAngles.y;
            int jumps = 0;
            // Where a slab of the map's lies under the line, a scout may be hopping: that trap says nothing about heights.
            int[] plain = Enumerable.Range(0, traps.Count).Where(i => standing[i].ground < 0.1f).ToArray();
            HashSet<int> shotBy = new HashSet<int>();
            float arrows = 0f, ends = -1f;
            IEnumerator Through(bool sprint, bool crouch, bool jumping, System.Action<int, float, bool, string> done)
            {
                jumps = 0;
                shotBy.Clear();
                arrows = 0f;
                ends = -1f;
                forcedCrouch = crouch;
                local.refs.afflictions.RemoveAllThorns();
                Vector3 mouth = corridor.start - corridor.along * 1.2f + Vector3.up * 1.1f, aside = Vector3.Cross(Vector3.up, corridor.along) * 0.5f;
                int idle = 0;
                local.photonView.RPC("WarpPlayerRPC", RpcTarget.All, mouth, false);
                yield return new WaitForSeconds(1.5f);
                Dictionary<ArrowShooter, int> before = traps.ToDictionary(t => t, HitsOf);
                forcedMove = new Vector2(0f, 1f);
                forcedSprint = sprint;
                forcingInput = true;
                float began = Time.time;
                bool pictured = false;
                float got = Along(local.Center), gotAt = Time.time;
                // What the arrows in the scout take of the bar. They are pulled out by threes: with seven a scout is down.
                ThornOnMe[] Stuck() => local.refs.afflictions.physicalThorns.Where(t => t != null && t.isArrow && t.gameObject.activeInHierarchy).ToArray();
                float Taken(ThornOnMe[] stuck) => stuck.Sum(t => t.GetThornDamage() * 2.5f);
                while (Time.time - began < 60f && Along(local.Center) < corridor.length + 0.5f)
                {
                    // A slab of the map's lying in the way: hopped onto, as a player does.
                    if (Along(local.Center) > got + 0.3f)
                    {
                        got = Along(local.Center);
                        gotAt = Time.time;
                        idle = 0;
                    }
                    else if (Time.time - gotAt > 0.7f)
                    {
                        gotAt = Time.time;
                        jumps++;
                        local.refs.movement.TryToJump();
                        // Wedged in beside a slab at the mouth: from there once more, a step to one side, then to the other.
                        if (++idle % 6 == 0 && got < 1f)
                        {
                            local.photonView.RPC("WarpPlayerRPC", RpcTarget.All, mouth + aside * (idle % 12 == 0 ? -1f : 1f), false);
                        }
                    }
                    ThornOnMe[] stuck = Stuck();
                    if (ends < 0f && arrows + Taken(stuck) >= 99.9f)
                    {
                        ends = Along(local.Center);
                    }
                    if (stuck.Length >= 3)
                    {
                        arrows += Taken(stuck);
                        local.refs.afflictions.RemoveAllThorns();
                    }
                    if (jumping && local.data.isGrounded)
                    {
                        local.refs.movement.TryToJump();
                    }
                    local.data.lookValues = new Vector2(yaw, 0f);
                    local.data.currentStamina = 1f;
                    if (!pictured && !sprint && !crouch && Along(local.Center) > corridor.length * 0.3f)
                    {
                        pictured = true;
                        Screenshot("corridor-traps-walking");
                    }
                    yield return null;
                }
                forcingInput = false;
                forcedCrouch = false;
                shotBy.UnionWith(Enumerable.Range(0, traps.Count).Where(i => HitsOf(traps[i]) > before[traps[i]]));
                arrows += Taken(Stuck());
                done(traps.Sum(t => HitsOf(t) - before[t]), Time.time - began, Along(local.Center) >= corridor.length + 0.5f,
                    string.Join(", ", traps.Select((t, i) => (t, i)).Where(p => HitsOf(p.t) > before[p.t]).Select(p => $"{standing[p.i].over:0.00} m up x{HitsOf(p.t) - before[p.t]}")));
            }
            List<string> goes = new List<string>();
            bool allThrough = true, lowsHit = true, highsMiss = true;
            int[] lows = plain.Where(i => standing[i].over <= CitadelCorridor.ScoutTall).ToArray();
            int[] highs = plain.Where(i => standing[i].over > CitadelCorridor.ScoutTall).ToArray();
            foreach (string how in new[] { "walking", "sprinting", "crouched", "jumping" })
            {
                yield return Through(how == "sprinting" || how == "jumping", how == "crouched", how == "jumping", (hits, time, out_, which) =>
                {
                    allThrough &= out_;
                    if (how == "walking" || how == "sprinting")
                    {
                        lowsHit &= lows.All(shotBy.Contains);
                        highsMiss &= !highs.Any(shotBy.Contains);
                    }
                    goes.Add($"{how}: {hits} hits in {time:0.0} s, {arrows:0} on the bar{(ends >= 0f ? $" (down {ends:0} m in, had they stayed)" : "")}, {jumps} hops{(out_ ? "" : $", STUCK {Along(local.Center):0.0} m in")} ({(which == "" ? "none" : which)})");
                });
            }
            string Told(int[] some) => $"{some.Length} ({string.Join(" ", some.Select(i => standing[i].over).OrderBy(u => u).Select(u => u.ToString("0.00")))})";
            string where = $"{plain.Length} of {traps.Count} over the bare floor: at a scout's height {Told(lows)}, over the head {Told(highs)}";
            Check("walking or sprinting straight through, a scout is shot by every trap at their height and by none of those over their head (17)", lows.Length >= 5 && highs.Length >= 2 && lowsHit && highsMiss, $"{where}; {string.Join("; ", goes)}");
            Check("...and comes out at the other end, their arrows pulled out on the way (17)", allThrough, string.Join("; ", goes.Select(g => g.Substring(0, g.IndexOf(" hits") + 5))));

            // Off below 17, the same ones back on it.
            ArrowShooter target = traps[low];
            Ascents._currentAscent = 16;
            HostOptions.Invalidate();
            yield return new WaitForSeconds(1.2f);
            bool gone = traps.All(t => t != null && !t.gameObject.activeInHierarchy);
            int off = 0, on = 0;
            yield return StandBefore(target, 1.5f, h => off = h);
            Ascents._currentAscent = 17;
            HostOptions.Invalidate();
            yield return new WaitForSeconds(1.2f);
            bool back = Traps().SequenceEqual(traps) && traps.All(t => t.isActiveAndEnabled) && first.SequenceEqual(CitadelCorridor.known);
            yield return StandBefore(target, 2f, h => on = h);
            Check("the corridor's traps are there from ascent 17 only (17)", gone && off == 0 && back && on > 0, $"on 16: gone {gone}, {off} hits; on 17 again: the same ones {back}, {on} hits");

            // This game forgets them, as one that has just joined knows nothing: the room's places again, nothing new.
            string room = Net.GetRoom(CitadelCorridor.RoomKey) as string;
            List<Vector3> places = traps.Select(t => t.pos).ToList();
            foreach (ArrowShooter trap in traps)
            {
                Destroy(trap.gameObject);
            }
            CitadelCorridor.Reset();
            for (float until = Time.time + 5f; Time.time < until && (CitadelCorridor.Built.Count < CitadelCorridor.Count || Traps().Any(t => t == null));)
            {
                yield return null;
            }
            List<ArrowShooter> again = Traps();
            bool same_ = again.Count == places.Count && again.All(t => t != null) && Enumerable.Range(0, again.Count).All(i => Vector3.Distance(again[i].pos, places[i]) < 0.001f && again[i].GetComponent<PhotonView>().ViewID == first[i].view);
            bool untouched = room != null && room == Net.GetRoom(CitadelCorridor.RoomKey) as string;
            int rebuilt = 0;
            if (same_)
            {
                yield return StandBefore(again[low], 2f, h => rebuilt = h);
            }
            Check("a game that knows nothing yet (just joined) puts up the room's traps in the same places (17)", same_ && untouched && rebuilt > 0,
                $"{again.Count(t => t != null)} traps, the same places and numbers {same_}, the room's list untouched {untouched} ({(room != null ? room.Length : 0)} characters), {rebuilt} hits from a rebuilt one");
        }
        finally
        {
            forcingInput = false;
            forcedCrouch = false;
            keys.UnpatchSelf();
            Ascents._currentAscent = climbed;
            HostOptions.Invalidate();
            foreach (GameObject block in blocks.Where(b => b != null))
            {
                Destroy(block);
            }
            local.refs.afflictions.RemoveAllThorns();
            local.photonView.RPC("WarpPlayerRPC", RpcTarget.All, home + Vector3.up, false);
            calm();
            Protect(false);
        }
        yield return new WaitForSeconds(1f);
    }

    /// <summary>A Citadel block of a Builder chain has a corridor with thirteen arrow traps of its own (17), wherever it stands and however it is turned.</summary>
    private IEnumerator BlockCitadel(Tfa.Stage stage, string name)
    {
        if (!Rules.Enabled(Lvl.Hazards))
        {
            yield break;
        }
        Transform temple = CitadelCorridor.temples.Where(t => t != null && t.gameObject.activeInHierarchy).OrderBy(t => (t.position - stage.Terrain.transform.position).sqrMagnitude).FirstOrDefault();
        ArrowShooter[] Own() => temple == null || temple.Find(CitadelCorridor.HolderName) == null ? new ArrowShooter[0] : temple.Find(CitadelCorridor.HolderName).GetComponentsInChildren<ArrowShooter>();
        for (float until = Time.time + 12f; Time.time < until && Own().Length < CitadelCorridor.Count;)
        {
            yield return null;
        }
        ArrowShooter[] traps = Own();
        CitadelCorridor.Corridor corridor = default;
        bool measured = temple != null && CitadelCorridor.Measure(temple, out corridor);
        string Off(ArrowShooter t)
        {
            float along = Vector3.Dot(t.transform.position - corridor.start, corridor.along), up = t.pos.y - corridor.start.y;
            bool set = Vector3.Distance(t.pos, t.shooter.position) < 0.001f && Vector3.Angle(t.forward, t.shooter.forward) < 0.1f && along > 0f && along < corridor.length && up > 0.9f && up + 0.85f < corridor.height * 0.575f
                && !GameFixes.Bore(t).buried && PhotonNetwork.GetPhotonView(t.GetComponent<PhotonView>().ViewID) == t.GetComponent<PhotonView>();
            return set ? null : $"#{t.GetComponent<PhotonView>().ViewID} {along:0.0} m in, {up:0.0} m up, remembered {Vector3.Distance(t.pos, t.shooter.position):0.00} m off, buried {GameFixes.Bore(t).buried}";
        }
        string[] wrong = measured ? traps.Select(Off).Where(o => o != null).ToArray() : new string[0];
        Check($"{name}: thirteen arrow traps in a corridor of its own (17)", measured && traps.Length == 13 && wrong.Length == 0,
            $"{traps.Length} traps in the temple at {(temple != null ? Spot(temple.position) : "none")} (the block at {Spot(stage.Terrain.transform.position)}, {CitadelCorridor.temples.Count(t => t != null)} temples known, {CitadelCorridor.known.Count} places); corridor "
            + $"{(measured ? $"{corridor.length:0.0} m long, {corridor.height:0.0} m high, towards {corridor.along:0.0}" : "not found")}; numbers {string.Join(" ", traps.Select(t => t.GetComponent<PhotonView>().ViewID))}{(wrong.Length > 0 ? "; wrong: " + string.Join(" | ", wrong) : "")}");
        if (measured)
        {
            Vector3 eye = corridor.start + Vector3.up * 1.7f;
            yield return LookFrom(eye - corridor.along, eye + corridor.along * 20f + Vector3.up * 0.5f, "corridor-block-" + name.Substring(6, 1));
        }
    }

    /// <summary>The top of a scout's body over the ground under them (what an arrow trap's line can hit), as it is now.</summary>
    private static float BodyTop(Character scout, float ground)
    {
        int layer = LayerMask.NameToLayer("Character");
        return scout.GetComponentsInChildren<Collider>().Where(c => c.enabled && !c.isTrigger && c.gameObject.layer == layer).Select(c => c.bounds.max.y).DefaultIfEmpty(ground).Max() - ground;
    }

    private static bool forcedCrouch;

    private static void ForceCrouch(CharacterInput __instance)
    {
        Character local = Character.localCharacter;
        if (forcingInput && local != null && local.input == __instance)
        {
            __instance.crouchIsPressed = forcedCrouch;
        }
    }

    /// <summary>
    /// How tall a scout is to an arrow trap (its line hits their body, hats do not count): the top of the body over a flat test
    /// floor high over the beach, standing, walking, sprinting and crouching.
    /// </summary>
    private IEnumerator ScoutHeights(System.Action<Dictionary<string, (float least, float mean, float most)>> done)
    {
        Character local = Local;
        Vector3 home = local.Center;
        Vector3 middle = home + Vector3.up * 40f;
        GameObject floor = TestBlock("Height Floor", middle, new Vector3(6f, 0.5f, 60f), Vector3.forward);
        float ground = middle.y + 0.25f;
        Dictionary<string, (float, float, float)> heights = new Dictionary<string, (float, float, float)>();
        Harmony keys = new Harmony("UltimateAscent.SmokeTest.heightkeys");
        keys.Patch(AccessTools.Method(typeof(CharacterInput), "Sample"), postfix: new HarmonyMethod(typeof(Runner), nameof(ForceInput)));
        keys.Patch(AccessTools.Method(typeof(CharacterInput), "Sample"), postfix: new HarmonyMethod(typeof(Runner), nameof(ForceCrouch)));
        Protect(true);
        try
        {
            foreach (string way in new[] { "standing", "walking", "sprinting", "crouching", "walking crouched" })
            {
                local.photonView.RPC("WarpPlayerRPC", RpcTarget.All, new Vector3(middle.x, ground + 1.1f, middle.z - 22f), false);
                yield return new WaitForSeconds(1.2f);
                forcedMove = way == "standing" || way == "crouching" ? Vector2.zero : new Vector2(0f, 1f);
                forcedSprint = way == "sprinting";
                forcedCrouch = way.Contains("crouch");
                forcingInput = true;
                List<float> tops = new List<float>();
                for (float since = 0f; since < 3f; since += Time.deltaTime)
                {
                    local.data.lookValues = Vector2.zero;
                    local.data.currentStamina = 1f;
                    yield return null;
                    if (since > 0.8f && local.data.isGrounded)
                    {
                        tops.Add(BodyTop(local, ground));
                    }
                }
                forcingInput = false;
                forcedCrouch = false;
                heights[way] = tops.Count == 0 ? (0f, 0f, 0f) : (tops.Min(), tops.Average(), tops.Max());
            }
        }
        finally
        {
            forcingInput = false;
            forcedCrouch = false;
            keys.UnpatchSelf();
            local.photonView.RPC("WarpPlayerRPC", RpcTarget.All, home + Vector3.up, false);
            Destroy(floor);
            Protect(false);
        }
        yield return new WaitForSeconds(1f);
        Info("a scout's height to an arrow trap (the top of the body over the ground)", string.Join("; ", heights.Select(h => $"{h.Key} {h.Value.Item2:0.00} m ({h.Value.Item1:0.00}-{h.Value.Item3:0.00})")));
        done(heights);
    }

    /// <summary>The scout's height on its own ("-Only scoutheight").</summary>
    private IEnumerator ScoutHeightProbe()
    {
        yield return ScoutHeights(_ => { });
    }
}
