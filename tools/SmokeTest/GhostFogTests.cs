using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using Peak;
using UltimateAscent.Core;
using UltimateAscent.Features;
using UnityEngine;
using Zorro.Core;

namespace UltimateAscent.SmokeTest;

internal sealed partial class Runner
{
    /// <summary>
    /// The Gloom's upper fog (18) as a dead player sees it who watches another scout (the user, 2027-01-02: "appears above them as a
    /// blue sphere"): all round their own view, however far they zoom out and wherever that scout is, and as far beyond the scout as
    /// the scout sees. Each place is pictured as it was until 1.7.4 ("old") and as it is ("new"). "ghostfog", on a map with the Gloom.
    /// </summary>
    private IEnumerator GhostFogCheck()
    {
        yield return ToTheGloom();
        if (!Map.InGloom)
        {
            Info("the watched fog is skipped", $"no Gloom on this map ({Map.CurrentPlace})");
            yield break;
        }
        Character local = Local;
        MainCameraMovement view = Singleton<MainCameraMovement>.Instance;
        Action calm = CalmForMeasuring();
        Protect(true);
        DeathWatch death = null;
        try
        {
            float surface = Shader.GetGlobalFloat("HeightFogHeight");
            if (!AirOverTheSwamp(surface, out Vector3 ground, out float room))
            {
                Fail("open air over the swamp, from the ground to 8 m over the sleepy fog");
                yield break;
            }
            Info("the place", $"ground {surface - ground.y:0.0} m under the sleepy fog's surface, {room:0} m of air all round; the camera {view.spectateZoomMin:0.0} to {view.spectateZoomMax:0.0} m from the scout, {view.defaultSpectateZoom:0.0} m at first, view {MainCamera.instance.cam.fieldOfView:0} degrees");
            yield return WarpOnto(ground + Vector3.up * 1.1f);
            death = new DeathWatch(local);
            yield return MakeStandIn(death.Other, death.Place);
            death.Die();
            yield return death.WatchOther();
            Check("the player is dead and watches the other scout", death.Watching, $"dead {local.data.dead}, a ghost {local.IsGhost}, spectating {MainCameraMovement.IsSpectating}");
            GloomUpperFog.ForTests = true;
            yield return death.Wait(GloomUpperFog.FadeSeconds + 1f);

            float yaw = local.data.lookValues.x;
            void Place(float high, float zoom, float pitch)
            {
                death.Other.Put(new Vector3(ground.x, surface + high, ground.z));
                view.spectateZoom = local.data.spectateZoom = zoom;
                local.data.lookValues = new Vector2(yaw, pitch);
                local.RecalculateLookDirections();
            }
            Transform eye = MainCamera.instance.transform;
            float Off() => Vector3.Distance(eye.position, death.Other.Scout.GetSpectatePosition());
            float stands = Mathf.Max(ground.y + 1f - surface, -8f);
            List<string> wrong = new List<string>(), outside = new List<string>();
            int places = 0;
            foreach (float high in new[] { stands, -3f, -1f, 1.5f, 6f })
            {
                foreach (float zoom in new[] { view.defaultSpectateZoom, view.spectateZoomMax })
                {
                    foreach (float pitch in new[] { 35f, 0f, -35f })
                    {
                        string where = $"{(high == stands ? "ground" : high.ToString("+0.0;-0.0"))}-{zoom:0.0}-{(pitch > 0f ? "up" : pitch < 0f ? "down" : "level")}";
                        Place(high, zoom, pitch);
                        yield return death.Wait(0.3f);
                        foreach (bool old in new[] { true, false })
                        {
                            GloomUpperFog.RoundTheWatched = old;
                            yield return death.Wait(0.1f);
                            Screenshot($"ghostfog-{(old ? "old" : "new")}-{where}");
                            yield return death.Wait(0.15f);
                            if (old && Off() > GloomUpperFog.Radius)
                            {
                                outside.Add(where);
                            }
                        }
                        places++;
                        float off = Off(), middle = Vector3.Distance(GloomUpperFog.Centre, eye.position);
                        if (middle > 0.02f || Mathf.Abs(GloomUpperFog.Radius - GloomUpperFog.Sight - off) > 0.02f || !GloomUpperFog.WallShown)
                        {
                            wrong.Add($"{where}: the middle {middle:0.00} m from the eye, the scout {off:0.00} m, {GloomUpperFog.Radius:0.00} m of sight, wall {GloomUpperFog.WallShown}");
                        }
                    }
                }
            }
            Check("whoever watches a scout has the upper fog all round their own view, and the scout in clear air", wrong.Count == 0 && places == 30,
                $"{places} places, {(wrong.Count == 0 ? "right at all of them" : string.Join("; ", wrong))}; as it was, the camera stood outside the clear air at {outside.Count}: {string.Join(", ", outside)}");

            // Read off the picture: nothing shows through beyond it, as far out as one can zoom, and all is clear up to the scout and around.
            // (That far off the scout is 8 m away: clear up to 11 m, closed from 12 m on.)
            float[] distances = { 2f, 3f, 4f, 5f, 6f, 7f, 8f, 9f, 10f, 10.5f, 11f, 12.5f, 13f, 14f, 15f, 16f, 18f, 20f };
            // (The way with the fewest rocks before the cards.)
            int Readable(float turn)
            {
                Quaternion way = Quaternion.Euler(0f, turn, 0f);
                Vector3 from = new Vector3(ground.x, surface + 6f, ground.z) + way * new Vector3(0f, 0.5f, -view.spectateZoomMax);
                return Physics.CheckSphere(from, 0.5f, HelperFunctions.terrainMapMask) ? 0 : Enumerable.Range(0, distances.Length).Count(i =>
                    !Physics.Linecast(from, from + way * Quaternion.Euler((i / 6 - 1) * 9f - 4f, (i % 6 - 2.5f) * 9f, 0f) * Vector3.forward * distances[i], HelperFunctions.terrainMapMask));
            }
            yaw = Enumerable.Range(0, 24).Select(i => i * 15f).OrderByDescending(Readable).First();
            Place(6f, view.spectateZoomMax, 0f);
            GloomUpperFog.ForTests = false;
            yield return death.Wait(GloomUpperFog.FadeSeconds + 1f);
            Coroutine keeps = StartCoroutine(death.Wait(20f));
            yield return ReadCards(clear: true, "ghostfog-cards-off", distances);
            GloomUpperFog.ForTests = true;
            yield return new WaitForSeconds(GloomUpperFog.FadeSeconds + 1f);
            yield return ReadCards(clear: false, "ghostfog-cards-on", distances);
            Check("from as far off as one can zoom, all is clear up to the watched scout, and nothing shows through the fog beyond", CardsBetween(2f, 10.5f, 0.8f, 1.15f, 7) && CardsBetween(12.5f, 20f, -0.06f, 0.06f, 5),
                $"the scout {Off():0.0} m off, {GloomUpperFog.Radius:0.0} m of sight; left of the cards' difference, in %: {CardsText()}");
            StopCoroutine(keeps);

            // What drawing it takes while the camera circles the scout and goes up and down.
            foreach (bool old in new[] { true, false })
            {
                GloomUpperFog.RoundTheWatched = old;
                double took = 0.0;
                int frames = 0;
                for (float began = Time.time; Time.time < began + 3f; frames++)
                {
                    float into = Time.time - began;
                    Place(-1f, view.spectateZoomMax, 40f * Mathf.Sin(into * 2f));
                    local.data.lookValues = new Vector2(yaw + into * 120f, local.data.lookValues.y);
                    yield return death.Wait(0.001f);
                    took += GloomUpperFog.DrawMilliseconds;
                }
                Info($"drawing it while the camera circles the scout, as it {(old ? "was" : "is")}", $"{took / frames:0.000} ms a frame ({frames} frames)");
            }

            // Alive again: 4 m round one's own eyes.
            local.data.lookValues = new Vector2(yaw, 0f);
            yield return death.Revive();
            death.End();
            death = null;
            yield return new WaitForSeconds(0.5f);
            Check("alive again one sees 4 m round one's own eyes", MainCameraMovement.specCharacter == null && Vector3.Distance(GloomUpperFog.Centre, eye.position) < 0.3f && Mathf.Abs(GloomUpperFog.Radius - GloomUpperFog.Sight) < 0.02f,
                $"{GloomUpperFog.Radius:0.00} m, the middle {Vector3.Distance(GloomUpperFog.Centre, eye.position):0.00} m from the eye");
        }
        finally
        {
            GloomUpperFog.ForTests = null;
            GloomUpperFog.RoundTheWatched = false;
            death?.End();
            calm();
        }
    }

    /// <summary>
    /// Ground in the swamp with open air over it, all round as far as possible, from 1 m over the ground to 8 m over the sleepy fog's surface. It is on the
    /// way up: 350 m off to the side, where the swamp goes on, the game's own fog at the map's edge makes all that is near one flat colour.
    /// </summary>
    private static bool AirOverTheSwamp(float surface, out Vector3 ground, out float room)
    {
        const float Aside = 75f;
        List<Vector3> floors = new List<Vector3>();
        foreach (StatusFieldGloom field in FindObjectsByType<StatusFieldGloom>(FindObjectsSortMode.None).Where(f => f.isActiveAndEnabled))
        {
            for (float x = -field.size.x / 2f; x <= field.size.x / 2f; x += 7f)
            {
                for (float z = -field.size.z / 2f; z <= field.size.z / 2f; z += 7f)
                {
                    Vector3 over = new Vector3(field.transform.position.x + x, surface + 9f, field.transform.position.z + z);
                    if (Mathf.Abs(over.x) < Aside && Physics.Raycast(over, Vector3.down, out RaycastHit hit, 30f, HelperFunctions.terrainMapMask) && surface - hit.point.y > 2f && hit.normal.y > 0.8f)
                    {
                        floors.Add(hit.point);
                    }
                }
            }
        }
        for (room = 7f; room >= 4f; room -= 1f)
        {
            float wide = room;
            foreach (Vector3 floor in floors)
            {
                Vector3 low = new Vector3(floor.x, Mathf.Max(floor.y + 0.5f + wide, surface - 1f), floor.z), high = new Vector3(floor.x, surface + 8f, floor.z);
                if (!Physics.CheckCapsule(low, high, wide, HelperFunctions.terrainMapMask) && !Physics.CheckCapsule(floor + Vector3.up * 0.9f, low, 0.7f, HelperFunctions.terrainMapMask))
                {
                    ground = floor;
                    return true;
                }
            }
        }
        ground = Vector3.zero;
        return false;
    }
}
