using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using UltimateAscent.Core;
using UnityEngine;
using UnityEngine.Rendering;
using Object = UnityEngine.Object;

namespace UltimateAscent.SmokeTest;

/// <summary>
/// "-Only rainprobe" (on a Citadel map): what a rain of arrows would meet there. How far the next solid is over the floors of the
/// Citadel (where arrows could fall from, and what would keep them off), the game's own arrow (its model, how its trap shows a
/// shot), how big a scout is seen from above, what a ray costs, and what thousands of arrows cost, drawn in different ways.
/// </summary>
internal sealed partial class Runner
{
    private sealed class RainFloor
    {
        internal Vector3 at;
        internal float room;
        internal string over;
    }

    private static readonly float[] RoomSteps = { 2f, 4f, 6f, 8f, 10f, 15f, 20f, 30f, 50f, 100f, 400f };

    private static string Rooms(ICollection<RainFloor> floors)
    {
        if (floors.Count == 0)
        {
            return "none";
        }
        List<string> parts = new List<string>();
        for (int i = 0; i + 1 < RoomSteps.Length; i++)
        {
            float from = RoomSteps[i], to = RoomSteps[i + 1];
            parts.Add($"{from:0}-{to:0} m {floors.Count(f => f.room >= from && f.room < to) * 100f / floors.Count:0.0}%");
        }
        parts.Add($"nothing within 400 m {floors.Count(f => f.room >= 400f) * 100f / floors.Count:0.0}%");
        return $"{floors.Count}: {string.Join(", ", parts)}";
    }

    private IEnumerator RainProbe()
    {
        bool there = false;
        yield return ToTheCitadel(t => there = t);
        if (!there)
        {
            Info("the arrow rain probe is skipped", $"no Citadel here ({Map.CurrentPlace})");
            yield break;
        }
        // (The fog stays where it is meanwhile, and nothing can wear the scout down.)
        Protect(true);
        foreach (LavaRising rising in LavaRising.ALL_LAVA.ToArray())
        {
            rising.enabled = false;
        }
        yield return new WaitForSeconds(4f);
        Character local = Local;
        int mask = HelperFunctions.terrainMapMask;

        // The announcement of the rising fog, and the arrows' colour on the stamina bar.
        GameObject said = GUIManager.instance.gloomRises;
        foreach (Component part in said.GetComponentsInChildren<Component>(true))
        {
            Info("the fog's announcement", $"{part.name}: {part.GetType().Name}"
                + (part is TMPro.TMP_Text text ? $" '{text.text}', colour #{ColorUtility.ToHtmlStringRGBA(text.color)}, size {text.fontSize}, gradient {text.enableVertexGradient} (#{ColorUtility.ToHtmlStringRGBA(text.colorGradient.topLeft)} to #{ColorUtility.ToHtmlStringRGBA(text.colorGradient.bottomLeft)}), face #{(text.fontSharedMaterial.HasProperty("_FaceColor") ? ColorUtility.ToHtmlStringRGBA(text.fontSharedMaterial.GetColor("_FaceColor")) : "none")}, material '{text.fontSharedMaterial.name}'" : "")
                + (part is AudioSource sound ? $" '{(sound.clip != null ? sound.clip.name : "none")}' {(sound.clip != null ? sound.clip.length : 0f):0.0} s, volume {sound.volume}, on awake {sound.playOnAwake}, in space {sound.spatialBlend}" : "")
                + (part is Animator swing && swing.runtimeAnimatorController != null ? $" {string.Join(", ", swing.runtimeAnimatorController.animationClips.Select(c => $"'{c.name}' {c.length:0.0} s"))}" : ""));
        }
        foreach (BarAffliction bar in FindObjectsByType<BarAffliction>(FindObjectsInactive.Include, FindObjectsSortMode.None).Where(b => b.afflictionType == CharacterAfflictions.STATUSTYPE.Arrow && !b.isPetrify))
        {
            Info("the arrows' part of the stamina bar", $"{bar.name}: " + string.Join("; ", bar.GetComponentsInChildren<UnityEngine.UI.Graphic>(true).Select(g => $"{g.name} {g.GetType().Name} #{ColorUtility.ToHtmlStringRGBA(g.color)}{(g.mainTexture != null ? $" '{g.mainTexture.name}'" : "")}{(g is UnityEngine.UI.Image i && i.sprite != null ? $" sprite '{i.sprite.name}'" : "")} material '{(g.material != null ? g.material.name : "none")}'")));
        }

        // The game's own arrow and how a trap shows its shot.
        ArrowShooter[] traps = FindObjectsByType<ArrowShooter>(FindObjectsSortMode.None).Where(t => t != null && t.isActiveAndEnabled).ToArray();
        ArrowShooter one = traps.First();
        GameObject arrow = one.arrowPrefab;
        foreach (Component part in arrow.GetComponentsInChildren<Component>(true))
        {
            Info("the arrow's model", $"{part.name}: {part.GetType().Name}" + (part is MeshFilter f && f.sharedMesh != null ? $" '{f.sharedMesh.name}', {f.sharedMesh.vertexCount} vertices, {f.sharedMesh.subMeshCount} parts, readable {f.sharedMesh.isReadable}, box {f.sharedMesh.bounds.size:F2} about {f.sharedMesh.bounds.center:F2}" : "")
                + (part is Renderer r ? $" on {r.enabled}, shadows {r.shadowCastingMode}, {string.Join("; ", r.sharedMaterials.Select(m => m == null ? "none" : $"'{m.name}' shader '{m.shader.name}', instancing {m.enableInstancing}, passes {m.passCount}, queue {m.renderQueue}, keyword INSTANCING_ON {m.shader.keywordSpace.keywordNames.Contains("INSTANCING_ON")}"))}" : "")
                + (part is Transform t ? $" at {t.localPosition:F2}, turned {t.localEulerAngles:F0}, scale {t.localScale:F2}, layer {LayerMask.LayerToName(t.gameObject.layer)}" : "")
                + (part is Collider c ? $" trigger {c.isTrigger}" : ""));
        }
        ParticleSystem.MainModule trail = one.trailParticles.main;
        Info("how a trap shows its shot", $"reload {one.reloadTime} s, range {one.range} m, push {one.knockback}; trail '{one.trailParticles.name}': speed {trail.startSpeed.constantMin}-{trail.startSpeed.constantMax} (mode {trail.startSpeed.mode}), life {trail.startLifetime.constantMin}-{trail.startLifetime.constantMax} s, "
            + $"velocity over life {one.trailParticles.velocityOverLifetime.enabled}, sounds {string.Join(", ", one.shotSFX.Select(s => s != null ? s.name : "none"))}");
        List<Transform> stuck = traps.SelectMany(t => t.GetComponentsInChildren<Transform>()).Where(t => t.name.StartsWith(arrow.name)).ToList();
        Info("arrows stuck in the walls from the start", $"{stuck.Count}, from {traps.Length} traps");

        // How big a scout is from above.
        Vector3 middle = local.Center;
        int body = 0, wide = 0;
        for (float x = -1.2f; x <= 1.2f; x += 0.04f)
        {
            for (float z = -1.2f; z <= 1.2f; z += 0.04f)
            {
                if (Physics.Raycast(new Vector3(middle.x + x, middle.y + 2.5f, middle.z + z), Vector3.down, out RaycastHit on, 4f, LayerMask.GetMask("Character"), QueryTriggerInteraction.Ignore))
                {
                    body++;
                    wide = Mathf.Max(wide, Mathf.RoundToInt(new Vector2(x, z).magnitude * 100f));
                }
            }
        }
        Info("a scout from above", $"{body * 0.0016f:0.00} m2, at most {wide} cm from the middle; standing at {middle:F1}");

        // Floors and what is over them, through the whole Citadel; and the ones by its traps and luggage, where the way leads.
        List<Vector3> marks = traps.Select(t => t.pos).Concat(FindObjectsByType<Luggage>(FindObjectsSortMode.None).Where(l => l != null).Select(l => l.transform.position))
            .Concat(FindObjectsByType<Peak.SpikeTrap>(FindObjectsSortMode.None).Where(s => s != null).Select(s => s.transform.position)).Where(p => p.z > 2015f && p.y > 800f).ToList();
        Vector3 low = marks.Aggregate(Vector3.Min) - new Vector3(12f, 12f, 12f), high = marks.Aggregate(Vector3.Max) + new Vector3(12f, 12f, 12f);
        List<RainFloor> floors = new List<RainFloor>();
        Stopwatch slice = Stopwatch.StartNew();
        const float Grid = 2f;
        for (float x = low.x; x <= high.x; x += Grid)
        {
            for (float z = low.z; z <= high.z; z += Grid)
            {
                float y = 1180f;
                for (int n = 0; n < 60 && y > 798f && Physics.Raycast(new Vector3(x, y, z), Vector3.down, out RaycastHit down, y - 798f, mask, QueryTriggerInteraction.Ignore); n++)
                {
                    if (down.normal.y > 0.7f)
                    {
                        bool any = Physics.Raycast(down.point + Vector3.up * 0.15f, Vector3.up, out RaycastHit up, 400f, mask, QueryTriggerInteraction.Ignore);
                        float room = any ? up.distance + 0.15f : 400f;
                        if (room >= 2f)
                        {
                            floors.Add(new RainFloor { at = down.point, room = room, over = any ? up.collider.name : "nothing" });
                        }
                    }
                    y = down.point.y - 0.05f;
                }
                if (slice.ElapsedMilliseconds > 8)
                {
                    yield return null;
                    slice.Restart();
                }
            }
        }
        Info("the Citadel", $"{marks.Count} traps, chests and spikes between {low:F0} and {high:F0}");
        Info("room over all its floors (2 m grid)", Rooms(floors));
        for (float y = 800f; y < 1160f; y += 60f)
        {
            Info($"...{y:0}-{y + 60f:0} m up", Rooms(floors.Where(f => f.at.y >= y && f.at.y < y + 60f).ToList()));
        }
        List<RainFloor> way = floors.Where(f => marks.Any(m => Mathf.Abs(m.x - f.at.x) < 6f && Mathf.Abs(m.z - f.at.z) < 6f && m.y - f.at.y > -3f && m.y - f.at.y < 7f)).ToList();
        yield return null;
        Info("room over the floors by traps, chests and spikes", Rooms(way));
        for (float y = 800f; y < 1160f; y += 60f)
        {
            Info($"...{y:0}-{y + 60f:0} m up", Rooms(way.Where(f => f.at.y >= y && f.at.y < y + 60f).ToList()));
        }
        Info("what is over them", string.Join(", ", way.GroupBy(f => f.over).OrderByDescending(g => g.Count()).Take(25).Select(g => $"{g.Key} x{g.Count()} ({g.Average(f => f.room):0} m)")));

        yield return LookingUp(way);

        // Round a scout on such a floor: how much of the ground 8 m about gets arrows, if they start from the next solid over it (at
        // least so high, at most so high), and if they had to come from higher up.
        System.Random dice = new System.Random(5);
        List<RainFloor> spots = way.Where(f => f.room >= 6f).OrderBy(_ => dice.Next()).Take(250).ToList();
        int columns = 0, walls = 0, roofed = 0, rained = 0, below = 0;
        int[] fromHigher = new int[4];
        float[] higher = { 12f, 20f, 35f, 60f };
        List<float> shares = new List<float>(), drops = new List<float>();
        foreach (RainFloor spot in spots)
        {
            int ownOpen = 0, own = 0;
            for (float x = -8f; x <= 8f; x += 1f)
            {
                for (float z = -8f; z <= 8f; z += 1f)
                {
                    if (x * x + z * z > 64f)
                    {
                        continue;
                    }
                    Vector3 head = spot.at + new Vector3(x, 2.2f, z);
                    columns++;
                    // Behind a wall as seen from the scout: not their ground.
                    if (Physics.Linecast(spot.at + Vector3.up * 1.6f, head, mask, QueryTriggerInteraction.Ignore))
                    {
                        walls++;
                        continue;
                    }
                    own++;
                    float room = Physics.Raycast(head, Vector3.up, out RaycastHit up, 400f, mask, QueryTriggerInteraction.Ignore) ? up.distance : 400f;
                    if (room < 4f)
                    {
                        roofed++;
                        continue;
                    }
                    rained++;
                    ownOpen++;
                    drops.Add(Mathf.Min(room, 30f));
                    for (int i = 0; i < higher.Length; i++)
                    {
                        fromHigher[i] += room >= higher[i] ? 1 : 0;
                    }
                    below += Physics.Raycast(head, Vector3.down, out RaycastHit ground, 60f, mask, QueryTriggerInteraction.Ignore) && ground.distance < 5f ? 1 : 0;
                }
            }
            shares.Add(own > 0 ? ownOpen / (float)own : 0f);
            if (slice.ElapsedMilliseconds > 8)
            {
                yield return null;
                slice.Restart();
            }
        }
        drops.Sort();
        shares.Sort();
        float Of(List<float> sorted, float share) => sorted.Count == 0 ? 0f : sorted[Mathf.Clamp((int)(share * sorted.Count), 0, sorted.Count - 1)];
        int seen = Mathf.Max(1, columns - walls);
        Info($"the 8 m round a scout, on {spots.Count} floors by traps, chests and spikes", $"{columns} columns, {walls * 100f / columns:0}% behind walls; of the rest {roofed * 100f / seen:0.0}% under a roof lower than 4 m over the head, {rained * 100f / seen:0.0}% open to arrows from the next solid up "
            + $"(per spot: a tenth below {Of(shares, 0.1f) * 100f:0}%, half below {Of(shares, 0.5f) * 100f:0}%); of those the way down is {Of(drops, 0.1f):0}/{Of(drops, 0.25f):0}/{Of(drops, 0.5f):0}/{Of(drops, 0.75f):0}/{Of(drops, 0.9f):0} m (10/25/50/75/90%, at most 30), {below * 100f / Mathf.Max(1, rained):0}% have ground within 5 m; "
            + $"if they had to come from at least 12/20/35/60 m over the head: {string.Join("/", fromHigher.Select(n => $"{n * 100f / seen:0}%"))}");

        // What a ray costs here.
        List<RainFloor> tried = way.OrderBy(_ => dice.Next()).Take(1500).ToList();
        yield return null;
        Stopwatch rays = Stopwatch.StartNew();
        int hits = 0;
        foreach (RainFloor f in tried)
        {
            hits += Physics.Raycast(f.at + Vector3.up * 2.2f, Vector3.up, out RaycastHit _, 60f, mask, QueryTriggerInteraction.Ignore) ? 1 : 0;
            hits += Physics.Raycast(f.at + Vector3.up * 2.2f, Vector3.down, out RaycastHit _, 60f, mask, QueryTriggerInteraction.Ignore) ? 1 : 0;
        }
        rays.Stop();
        Info("what a ray costs", $"{rays.Elapsed.TotalMilliseconds * 1000.0 / Math.Max(1, tried.Count * 2):0.0} us each ({tried.Count * 2} rays, {hits} hits)");

    }

    /// <summary>Pictures from the floor up, where the next solid over it is near, farther off, and out of sight.</summary>
    private IEnumerator LookingUp(List<RainFloor> way)
    {
        GameObject holder = new GameObject("UltimateAscentTestCamera");
        try
        {
            Camera camera = holder.AddComponent<Camera>();
            camera.depth = (Camera.main != null ? Camera.main.depth : 0f) + 10f;
            camera.fieldOfView = 75f;
            camera.nearClipPlane = 0.05f;
            camera.farClipPlane = 800f;
            foreach ((float from, float to) in new[] { (6f, 9f), (12f, 18f), (25f, 45f), (100f, 500f) })
            {
                List<RainFloor> such = way.Where(f => f.room >= from && f.room < to).ToList();
                if (such.Count == 0)
                {
                    continue;
                }
                RainFloor floor = such[such.Count / 2];
                holder.transform.position = floor.at + Vector3.up * 1.7f;
                float best = -1f;
                Vector3 toward = Vector3.forward;
                for (int a = 0; a < 16; a++)
                {
                    Vector3 dir = Quaternion.Euler(-35f, a * 22.5f, 0f) * Vector3.forward;
                    float far = Physics.Raycast(holder.transform.position, dir, out RaycastHit wall, 80f, HelperFunctions.terrainMapMask, QueryTriggerInteraction.Ignore) ? wall.distance : 80f;
                    if (far > best)
                    {
                        best = far;
                        toward = dir;
                    }
                }
                holder.transform.rotation = Quaternion.LookRotation(toward);
                yield return new WaitForSeconds(0.4f);
                Info("a look up", $"from {floor.at:F0}: {floor.room:0} m of room, over it '{floor.over}'");
                Screenshot($"rain-up-{from:0}");
                yield return new WaitForSeconds(0.3f);
            }
        }
        finally
        {
            Destroy(holder);
        }
    }

    /// <summary>
    /// "-Only rainlook": whether the game's arrow can be drawn many at once (beside ones made as the trap makes them), whether its
    /// shape can be read back, what thousands of them cost in the scout's own view (with and without them by turns), and the
    /// Citadel's top room, where the way to the Peak begins: its floors, and pictures of it.
    /// </summary>
    private IEnumerator RainLook()
    {
        bool there = false;
        yield return ToTheCitadel(t => there = t);
        if (!there)
        {
            Info("the arrows' look is skipped", $"no Citadel here ({Map.CurrentPlace})");
            yield break;
        }
        Protect(true);
        foreach (LavaRising rising in LavaRising.ALL_LAVA.ToArray())
        {
            rising.enabled = false;
        }
        yield return new WaitForSeconds(3f);
        yield return TopRoom();
        Character local = Local;
        int mask = HelperFunctions.terrainMapMask;
        ArrowShooter[] traps = FindObjectsByType<ArrowShooter>(FindObjectsSortMode.None).Where(t => t != null && t.isActiveAndEnabled).ToArray();
        GameObject arrow = traps[0].arrowPrefab;
        List<Vector3> dangers = FindObjectsByType<Peak.SpikeTrap>(FindObjectsSortMode.None).Select(s => s.transform.position)
            .Concat(FindObjectsByType<Peak.SpikeRoller>(FindObjectsSortMode.None).Select(s => s.transform.position))
            .Concat(FindObjectsByType<SwingingAxe>(FindObjectsSortMode.None).Select(s => s.transform.position))
            .Concat(FindObjectsByType<Peak.MovingSawBlade>(FindObjectsSortMode.None).Select(s => s.transform.position)).ToList();

        // A wide floor with nothing on it that moves the scout.
        Vector3 stage = Vector3.zero;
        int widest = -1;
        System.Random dice = new System.Random(5);
        Stopwatch slice = Stopwatch.StartNew();
        for (int tries = 0; tries < 6000; tries++)
        {
            Vector3 from = new Vector3(7f + (float)(dice.NextDouble() - 0.5) * 80f, 806f + (float)dice.NextDouble() * 300f, 2092.5f + (float)(dice.NextDouble() - 0.5) * 80f);
            if (!Physics.Raycast(from, Vector3.down, out RaycastHit floor, 30f, mask, QueryTriggerInteraction.Ignore) || floor.normal.y < 0.98f
                || dangers.Any(d => Vector3.Distance(d, floor.point) < 14f) || Physics.Raycast(floor.point + Vector3.up * 0.2f, Vector3.up, 12f, mask, QueryTriggerInteraction.Ignore)
                || traps.Any(t => Vector3.Dot(floor.point + Vector3.up - t.pos, t.forward) is float ahead && ahead > 0f && ahead < 80f && Vector3.Distance(floor.point + Vector3.up, t.pos + t.forward * ahead) < 2.5f))
            {
                continue;
            }
            int open = 0;
            for (int a = 0; a < 16; a++)
            {
                Vector3 dir = Quaternion.Euler(0f, a * 22.5f, 0f) * Vector3.forward;
                for (float far = 1f; far <= 13f; far += 3f)
                {
                    Vector3 over = floor.point + dir * far + Vector3.up * 1.6f;
                    open += !Physics.Linecast(floor.point + Vector3.up * 1.6f, over, mask, QueryTriggerInteraction.Ignore) && Physics.Raycast(over, Vector3.down, out RaycastHit g, 2.2f, mask, QueryTriggerInteraction.Ignore) && g.normal.y > 0.9f ? (far < 5f ? 3 : 1) : 0;
                }
            }
            if (open > widest)
            {
                widest = open;
                stage = floor.point;
            }
            if (slice.ElapsedMilliseconds > 10)
            {
                yield return null;
                slice.Restart();
            }
        }
        if (widest < 0)
        {
            Info("the arrows' look is skipped", "no safe floor found");
            yield break;
        }
        yield return WarpOnto(stage + Vector3.up * 1.2f);
        yield return new WaitForSeconds(2f);
        float best = -1f, turn = 0f;
        for (int a = 0; a < 24; a++)
        {
            int floorAhead = Enumerable.Range(1, 12).Count(far => !Physics.Linecast(stage + Vector3.up * 1.6f, stage + Vector3.up * 1.6f + Quaternion.Euler(0f, a * 15f, 0f) * Vector3.forward * far, mask, QueryTriggerInteraction.Ignore)
                && Physics.Raycast(stage + Vector3.up * 1.6f + Quaternion.Euler(0f, a * 15f, 0f) * Vector3.forward * far, Vector3.down, 2.5f, mask, QueryTriggerInteraction.Ignore));
            if (floorAhead > best)
            {
                best = floorAhead;
                turn = a * 15f;
            }
        }
        local.data.lookValues = new Vector2(turn, -12f);
        yield return new WaitForSeconds(1f);
        Info("the stage", $"{stage:F0}, {widest} of 112 open about it, {best} m of floor ahead; the scout at {local.Center:F1}");

        // The arrow's shape, read back from the graphics card (the game keeps none for itself).
        MeshRenderer look = arrow.GetComponentInChildren<MeshRenderer>(true);
        Mesh shape = look.GetComponent<MeshFilter>().sharedMesh;
        Matrix4x4 own = arrow.transform.worldToLocalMatrix * look.transform.localToWorldMatrix;
        Step("read the arrow's shape back", () =>
        {
            string layout = string.Join(", ", shape.GetVertexAttributes().Select(v => $"{v.attribute} {v.format}x{v.dimension} in {v.stream}"));
            using (GraphicsBuffer corners = shape.GetVertexBuffer(0))
            using (GraphicsBuffer faces = shape.GetIndexBuffer())
            {
                byte[] raw = new byte[corners.count * corners.stride];
                corners.GetData(raw);
                Vector3 least = Vector3.one * 1e9f, most = Vector3.one * -1e9f;
                for (int i = 0; i < corners.count; i++)
                {
                    Vector3 v = new Vector3(BitConverter.ToSingle(raw, i * corners.stride), BitConverter.ToSingle(raw, i * corners.stride + 4), BitConverter.ToSingle(raw, i * corners.stride + 8));
                    least = Vector3.Min(least, v);
                    most = Vector3.Max(most, v);
                }
                Info("the arrow's shape read back", $"{corners.count} corners of {corners.stride} bytes ({layout}), {faces.count} indices of {faces.stride} bytes; from {least:F2} to {most:F2}, the game says {shape.bounds.min:F2} to {shape.bounds.max:F2}; parts {string.Join(", ", Enumerable.Range(0, shape.subMeshCount).Select(i => shape.GetSubMesh(i).indexCount))}");
            }
        });

        List<Matrix4x4> places = new List<Matrix4x4>();
        Quaternion facing = Quaternion.Euler(0f, turn, 0f);
        for (int tries = 0; tries < 60000 && places.Count < 12000; tries++)
        {
            Vector3 off = facing * new Vector3((float)(dice.NextDouble() - 0.5) * 24f, 0f, (float)dice.NextDouble() * 24f + 0.8f);
            if (Physics.Raycast(stage + off + Vector3.up * 2.2f, Vector3.down, out RaycastHit g, 40f, mask, QueryTriggerInteraction.Ignore))
            {
                Quaternion lean = Quaternion.LookRotation(Vector3.down, Vector3.forward) * Quaternion.Euler(dice.Next(-5, 6), dice.Next(-5, 6), dice.Next(-180, 180));
                places.Add(Matrix4x4.TRS(g.point, lean, Vector3.one));
            }
            if (tries % 2000 == 1999)
            {
                yield return null;
            }
        }
        Material[] skins = look.sharedMaterials.Select(m => new Material(m) { enableInstancing = true }).ToArray();
        Matrix4x4[] all = places.Select(p => p * own).ToArray();
        int first = 0, count = 0;
        ShadowCastingMode shadows = ShadowCastingMode.Off;
        IEnumerator Draw()
        {
            while (true)
            {
                for (int part = 0; part < shape.subMeshCount && count > 0; part++)
                {
                    RenderParams how = new RenderParams(skins[Mathf.Min(part, skins.Length - 1)]) { shadowCastingMode = shadows, receiveShadows = true, worldBounds = new Bounds(stage, Vector3.one * 100f), layer = arrow.layer };
                    for (int from = 0; from < count; from += 1000)
                    {
                        Graphics.RenderMeshInstanced(how, shape, part, all, Mathf.Min(1000, count - from), first + from);
                    }
                }
                yield return null;
            }
        }
        int savedRate = Application.targetFrameRate, savedSync = QualitySettings.vSyncCount;
        Application.targetFrameRate = -1;
        QualitySettings.vSyncCount = 0;
        Coroutine drawing = StartCoroutine(Draw());
        List<GameObject> objects = new List<GameObject>();
        try
        {
            // Beside each other: as the trap makes them (left), many at once (right).
            Matrix4x4[] kept = all;
            Vector3 ahead = facing * Vector3.forward, right = facing * Vector3.right;
            List<Matrix4x4> few = new List<Matrix4x4>();
            for (int i = 0; i < 12; i++)
            {
                Vector3 at = stage + ahead * (2.5f + i / 3 * 0.8f) + right * (0.4f + i % 3 * 0.6f), mirrored = stage + ahead * (2.5f + i / 3 * 0.8f) - right * (0.4f + i % 3 * 0.6f);
                Quaternion lean = Quaternion.LookRotation(Vector3.down, Vector3.forward) * Quaternion.Euler(0f, 0f, i * 40f);
                few.Add(Matrix4x4.TRS(at, lean, Vector3.one) * own);
                objects.Add(Object.Instantiate(arrow, mirrored, lean));
            }
            all = few.ToArray();
            count = few.Count;
            yield return new WaitForSecondsRealtime(0.5f);
            Screenshot("rain-beside");
            yield return new WaitForSecondsRealtime(0.5f);
            yield return LookFrom(stage + ahead * 0.8f + Vector3.up * 1.5f, stage + ahead * 3.5f + Vector3.up * 0.4f, "rain-beside-close", 60f);
            foreach (GameObject g in objects)
            {
                Destroy(g);
            }
            objects.Clear();
            all = kept;
            count = 0;
            IEnumerator Turns(string what, int most, int rounds, Action<bool> put)
            {
                List<float>[] took = { new List<float>(), new List<float>() };
                for (int round = 0; round < rounds * 2; round++)
                {
                    bool on = round % 2 == 1;
                    put(on);
                    yield return new WaitForSecondsRealtime(0.4f);
                    for (float until = Time.realtimeSinceStartup + 1.5f; Time.realtimeSinceStartup < until;)
                    {
                        yield return null;
                        took[on ? 1 : 0].Add(Time.unscaledDeltaTime * 1000f);
                    }
                }
                put(false);
                float Middle(List<float> times) => times.OrderBy(t => t).ElementAt(times.Count / 2);
                float Mean(List<float> times) => times.OrderBy(t => t).Take(Mathf.Max(1, times.Count * 95 / 100)).Average();
                Info($"what {most} arrows cost, {what}", $"by turns {rounds} times: a frame without them {Mean(took[0]):0.00} ms ({1000f / Mean(took[0]):0} FPS; middle {Middle(took[0]):0.00}), with them {Mean(took[1]):0.00} ms ({1000f / Mean(took[1]):0} FPS; middle {Middle(took[1]):0.00}): {Mean(took[1]) - Mean(took[0]):+0.00;-0.00} ms; the scout {Vector3.Distance(local.Center, stage):0.0} m from the stage");
            }
            yield return Turns("many at once", 1000, 4, on => count = on ? 1000 : 0);
            yield return Turns("many at once", 4000, 4, on => count = on ? 4000 : 0);
            yield return Turns("many at once, with shadows", 4000, 4, on =>
            {
                shadows = ShadowCastingMode.On;
                count = on ? 4000 : 0;
            });
            shadows = ShadowCastingMode.Off;
            yield return Turns("many at once", Mathf.Min(12000, all.Length), 4, on => count = on ? Mathf.Min(12000, all.Length) : 0);
            count = 4000;
            yield return new WaitForSecondsRealtime(0.5f);
            Screenshot("rain-4000");
            yield return new WaitForSecondsRealtime(0.5f);
            count = 0;
            for (int i = 0; i < 4000 && i < places.Count; i++)
            {
                objects.Add(Object.Instantiate(arrow, places[i].GetColumn(3), places[i].rotation));
                if (i % 100 == 99)
                {
                    yield return null;
                }
            }
            yield return new WaitForSecondsRealtime(0.5f);
            Screenshot("rain-4000-objects");
            yield return new WaitForSecondsRealtime(0.5f);
            Renderer[] seen = objects.SelectMany(g => g.GetComponentsInChildren<Renderer>()).ToArray();
            yield return Turns("an object each, as the trap's", seen.Length, 4, on =>
            {
                foreach (Renderer r in seen)
                {
                    r.enabled = on;
                }
            });
        }
        finally
        {
            StopCoroutine(drawing);
            Application.targetFrameRate = savedRate;
            QualitySettings.vSyncCount = savedSync;
            foreach (GameObject g in objects)
            {
                Destroy(g);
            }
        }
    }

    /// <summary>
    /// "-Only rainout": the Citadel's outside (the ring of broken floors round its middle tower and the walls one climbs there, and
    /// what lies past the outer wall) beside the tower's inside: how much room there is over a scout's head, standing and
    /// climbing, what is over them, how much of what is over them and of the 8 m about them arrows reach, and how far they fly.
    /// </summary>
    private IEnumerator RainOutside()
    {
        bool there = false;
        yield return ToTheCitadel(t => there = t);
        if (!there)
        {
            Info("the look at the Citadel's outside is skipped", $"no Citadel here ({Map.CurrentPlace})");
            yield break;
        }
        Protect(true);
        foreach (LavaRising rising in LavaRising.ALL_LAVA.ToArray())
        {
            rising.enabled = false;
        }
        yield return new WaitForSeconds(3f);
        int mask = HelperFunctions.terrainMapMask;
        Transform top = FindObjectsByType<Transform>(FindObjectsSortMode.None).FirstOrDefault(t => t.name == "Central Tower Exit");
        Vector3 axis = top != null ? top.position : new Vector3(7f, 1145f, 2092.5f);
        float Of(List<float> sorted, float share) => sorted.Count == 0 ? 0f : sorted[Mathf.Clamp((int)(share * sorted.Count), 0, sorted.Count - 1)];

        // Where the walls are, from the middle of the ring.
        for (float y = 815f; y < 1175f; y += 45f)
        {
            List<float> inward = new List<float>(), outward = new List<float>();
            int gapsIn = 0, gapsOut = 0;
            for (int a = 0; a < 72; a++)
            {
                Vector3 dir = Quaternion.Euler(0f, a * 5f, 0f) * Vector3.forward, from = new Vector3(axis.x, y, axis.z) + dir * 29f;
                if (Physics.Raycast(from, -dir, out RaycastHit wall, 28f, mask, QueryTriggerInteraction.Ignore)) { inward.Add(29f - wall.distance); } else { gapsIn++; }
                if (Physics.Raycast(from, dir, out wall, 60f, mask, QueryTriggerInteraction.Ignore)) { outward.Add(29f + wall.distance); } else { gapsOut++; }
            }
            inward.Sort();
            outward.Sort();
            Info($"the walls at {y:0} m, from the ring's middle", $"the tower's at {Of(inward, 0.1f):0}/{Of(inward, 0.5f):0}/{Of(inward, 0.9f):0} m from the axis (10/50/90%), {gapsIn} of 72 with none; the outer one at {Of(outward, 0.1f):0}/{Of(outward, 0.5f):0}/{Of(outward, 0.9f):0} m, {gapsOut} with none within 60 m");
        }

        System.Random dice = new System.Random(7);
        Stopwatch slice = Stopwatch.StartNew();
        List<RainFloor> forPictures = new List<RainFloor>();
        foreach ((string zone, float near, float far) in new[] { ("inside the tower", 0f, 17f), ("in the ring round it", 19f, 39f), ("past the outer wall", 41f, 75f) })
        {
            foreach (bool climbing in new[] { false, true })
            {
                List<RainFloor> spots = new List<RainFloor>();
                int tries = 0, inRock = 0;
                for (; tries < 20000 && spots.Count < 400; tries++)
                {
                    float r = Mathf.Sqrt(Mathf.Lerp(near * near, far * far, (float)dice.NextDouble())), turn = (float)dice.NextDouble() * 360f;
                    Vector3 p = new Vector3(axis.x, 806f + (float)dice.NextDouble() * 360f, axis.z) + Quaternion.Euler(0f, turn, 0f) * Vector3.forward * r;
                    if (slice.ElapsedMilliseconds > 8)
                    {
                        yield return null;
                        slice.Restart();
                    }
                    if (Physics.CheckSphere(p, 0.35f, mask, QueryTriggerInteraction.Ignore))
                    {
                        continue;
                    }
                    Physics.queriesHitBackfaces = true;
                    bool within = Physics.Raycast(p, Vector3.up, out RaycastHit inside, 200f, mask, QueryTriggerInteraction.Ignore) && inside.normal.y > 0f;
                    Physics.queriesHitBackfaces = false;
                    if (within)
                    {
                        inRock++;
                        continue;
                    }
                    Vector3 side = Quaternion.Euler(0f, (float)dice.NextDouble() * 360f, 0f) * Vector3.forward;
                    if (!Physics.Raycast(p, climbing ? side : Vector3.down, out RaycastHit on, climbing ? 10f : 25f, mask, QueryTriggerInteraction.Ignore) || climbing != on.normal.y < 0.7f || on.normal.y < -0.6f)
                    {
                        continue;
                    }
                    Vector3 head = climbing ? on.point + on.normal * 0.45f + Vector3.up * 0.5f : on.point + Vector3.up * 1.7f;
                    if (Physics.CheckSphere(head, 0.2f, mask, QueryTriggerInteraction.Ignore) || !climbing && Physics.Linecast(on.point + Vector3.up * 0.1f, head, mask, QueryTriggerInteraction.Ignore))
                    {
                        continue;
                    }
                    bool any = Physics.Raycast(head, Vector3.up, out RaycastHit up, 400f, mask, QueryTriggerInteraction.Ignore);
                    spots.Add(new RainFloor { at = head, room = any ? up.distance : 400f, over = any ? up.collider.name : "nothing" });
                }
                string what = $"{zone}, {(climbing ? "climbing" : "standing")}";
                Info($"room over a scout's head, {what}", $"{Rooms(spots)} ({tries} tries, {inRock} in rock); under 2 m: {spots.Count(s => s.room < 2f) * 100f / Mathf.Max(1, spots.Count):0}%");
                Info($"what is over a scout, {what}", string.Join(", ", spots.GroupBy(f => f.over).OrderByDescending(g => g.Count()).Take(12).Select(g => $"{g.Key} x{g.Count()} ({g.Average(f => f.room):0} m)")));
                if (!climbing)
                {
                    forPictures.AddRange(spots.OrderByDescending(s => s.room).Take(near > 0f ? 40 : 10));
                }

                // How much of the scout itself arrows from above reach (columns over the body, with 4 m of room at least), and of the 8 m about.
                float body = 0f, open = 0f, seen = 0f, all = 0f, none = 0f;
                List<float> flights = new List<float>();
                foreach (RainFloor spot in spots.Take(200))
                {
                    int over = 0, reached = 0;
                    for (float x = -0.4f; x <= 0.41f; x += 0.2f)
                    {
                        for (float z = -0.4f; z <= 0.41f; z += 0.2f)
                        {
                            if (x * x + z * z > 0.17f || Physics.Linecast(spot.at, spot.at + new Vector3(x, 0f, z), mask, QueryTriggerInteraction.Ignore))
                            {
                                continue;
                            }
                            over++;
                            reached += Physics.Raycast(spot.at + new Vector3(x, 0f, z), Vector3.up, 4f, mask, QueryTriggerInteraction.Ignore) ? 0 : 1;
                        }
                    }
                    body += over > 0 ? reached / (float)over : 0f;
                    none += reached == 0 ? 1f : 0f;
                    for (float x = -8f; x <= 8f; x += 1f)
                    {
                        for (float z = -8f; z <= 8f; z += 1f)
                        {
                            if (x * x + z * z > 64f)
                            {
                                continue;
                            }
                            all++;
                            Vector3 head = spot.at + new Vector3(x, 0.3f, z);
                            if (Physics.Linecast(spot.at, head, mask, QueryTriggerInteraction.Ignore))
                            {
                                continue;
                            }
                            seen++;
                            float room = Physics.Raycast(head, Vector3.up, out RaycastHit up, 25f, mask, QueryTriggerInteraction.Ignore) ? up.distance : 25f;
                            if (room < 4f)
                            {
                                continue;
                            }
                            open++;
                            flights.Add(room + (Physics.Raycast(head, Vector3.down, out RaycastHit ground, 150f, mask, QueryTriggerInteraction.Ignore) ? ground.distance : 150f));
                        }
                    }
                    if (slice.ElapsedMilliseconds > 8)
                    {
                        yield return null;
                        slice.Restart();
                    }
                }
                flights.Sort();
                int tested = Mathf.Max(1, Mathf.Min(200, spots.Count));
                Info($"arrows from the next solid up, or from 25 m up in the open, {what}", $"{body * 100f / tested:0}% of a scout's own columns reached (4 m of room at least), {none * 100f / tested:0}% of the scouts under a full roof; the 8 m about: {(all - seen) * 100f / Mathf.Max(1f, all):0}% behind walls, {open * 100f / Mathf.Max(1f, seen):0}% of the rest open; "
                    + $"an arrow there flies {Of(flights, 0.1f):0}/{Of(flights, 0.25f):0}/{Of(flights, 0.5f):0}/{Of(flights, 0.75f):0}/{Of(flights, 0.9f):0} m (10/25/50/75/90%), {flights.Count(f => f >= 60f) * 100f / Mathf.Max(1, flights.Count):0}% over 60 m, {flights.Count(f => f >= 150f) * 100f / Mathf.Max(1, flights.Count):0}% over 150 m");
            }
        }

        // Pictures of the outside: from its floors with the most room, along the ring and up.
        int shot = 0;
        foreach (RainFloor floor in forPictures.Where(f => new Vector2(f.at.x - axis.x, f.at.z - axis.z).magnitude > 18f).OrderBy(_ => dice.Next()).Take(4))
        {
            Vector3 best = Vector3.forward;
            float farthest = -1f;
            for (int a = 0; a < 24; a++)
            {
                Vector3 dir = Quaternion.Euler(-14f, a * 15f, 0f) * Vector3.forward;
                float free = Physics.Raycast(floor.at, dir, out RaycastHit wall, 90f, mask, QueryTriggerInteraction.Ignore) ? wall.distance : 90f;
                if (free > farthest)
                {
                    farthest = free;
                    best = dir;
                }
            }
            yield return LookFrom(floor.at, floor.at + best * 10f, $"outside-{shot}", 80f);
            yield return LookFrom(floor.at, floor.at + (best * 0.5f + Vector3.up).normalized * 10f, $"outside-{shot}-up", 80f);
            Info("a look at the outside", $"{shot}: from {floor.at:F0}, {new Vector2(floor.at.x - axis.x, floor.at.z - axis.z).magnitude:0} m from the axis, {floor.room:0} m of room, over it '{floor.over}', {farthest:0} m of view");
            shot++;
        }
    }

    /// <summary>The Citadel's top room: the parts of it, the heights of its floors from its middle outwards, and pictures of it.</summary>
    private IEnumerator TopRoom()
    {
        int mask = HelperFunctions.terrainMapMask;
        Transform top = FindObjectsByType<Transform>(FindObjectsSortMode.None).FirstOrDefault(t => t.name == "Central Tower Exit");
        if (top == null)
        {
            Info("the Citadel's top room", "no 'Central Tower Exit' awake");
            yield break;
        }
        foreach (Collider part in top.GetComponentsInChildren<Collider>().OrderByDescending(c => c.bounds.size.sqrMagnitude).Take(12))
        {
            Info("a part of the top room", $"{part.transform.parent.name}/{part.name} ({part.GetType().Name}, {LayerMask.LayerToName(part.gameObject.layer)}): {part.bounds.min:F1} to {part.bounds.max:F1}");
        }
        LavaRising fog = LavaRising.ALL_LAVA.FirstOrDefault(l => l.risingFieldType == LavaRising.RisingFieldType.Gloom);
        Info("the top room", $"'{top.name}' at {top.position:F1}; the fog rises up to {(fog != null ? fog.topTransform.position.y : 0f):0.0}");
        Vector3 axis = top.position;
        for (float r = 0f; r <= 46f; r += r < 24f ? 2f : 4f)
        {
            Dictionary<int, int> heights = new Dictionary<int, int>();
            int around = r < 1f ? 1 : 24;
            for (int a = 0; a < around; a++)
            {
                Vector3 at = axis + Quaternion.Euler(0f, a * 360f / around, 0f) * Vector3.forward * r;
                foreach (RaycastHit hit in Physics.RaycastAll(new Vector3(at.x, axis.y + 70f, at.z), Vector3.down, 110f, mask, QueryTriggerInteraction.Ignore).Where(h => h.normal.y > 0.7f))
                {
                    int y = Mathf.RoundToInt(hit.point.y);
                    heights[y] = heights.TryGetValue(y, out int n) ? n + 1 : 1;
                }
            }
            Info($"floors {r:0} m from the middle", string.Join(", ", heights.OrderByDescending(h => h.Key).Select(h => $"{h.Key} m x{h.Value}")) + $" (of {around})");
        }
        for (int a = 0; a < 4; a++)
        {
            Vector3 dir = Quaternion.Euler(0f, a * 90f, 0f) * Vector3.forward;
            Vector3 on = axis + dir * 14f;
            RaycastHit floor = Physics.RaycastAll(new Vector3(on.x, axis.y + 14f, on.z), Vector3.down, 30f, mask, QueryTriggerInteraction.Ignore).OrderBy(h => h.distance).FirstOrDefault();
            Vector3 eye = floor.collider != null ? floor.point + Vector3.up * 1.7f : on + Vector3.up * 2f;
            yield return LookFrom(eye, axis - dir * 14f + Vector3.up * (eye.y - axis.y + 6f), $"top-room-{a}", 80f);
            Info("a look across the top room", $"{a}: from {eye:F1}");
        }
        yield return LookFrom(axis + new Vector3(34f, 62f, -40f), axis + Vector3.up * 12f, "top-room-above", 60f);
        yield return LookFrom(axis + new Vector3(-6f, 45f, 6f), axis + new Vector3(0f, 30f, 60f), "top-room-to-the-peak", 70f);
    }
}
