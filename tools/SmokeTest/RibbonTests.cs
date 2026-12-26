using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using UltimateAscent.Features;
using UnityEngine;
using Status = CharacterAfflictions.STATUSTYPE;

namespace UltimateAscent.SmokeTest;

internal sealed partial class Runner
{
    /// <summary>A gust in the Tropics by turns, a whole one each time: as it is, with everything told of ribbons that only glow, as in the game, and with the light over the statues drawn through half the points.</summary>
    private IEnumerator RibbonsInAGust(string where, (string name, Action begin, Action end) gust)
    {
        yield return InTurns($"{where}, wind", new List<(string, Action, Action)>
        {
            ("calm", null, null),
            gust,
            ($"{gust.name}, ribbons with everything told of their points, as in the game", () => { LeanPoints.Off = true; gust.begin(); }, () => { gust.end(); LeanPoints.Off = false; }),
            ($"{gust.name}, the light over the statues through half the points", () => { LightPoints(1f); gust.begin(); }, () => { gust.end(); LightPoints(SmallSavings.LightPointsApart); }),
        }, 4, 4f, 5.5f);
    }

    private static bool OfAGeyser(Component one, string part) => one != null && one.name == part && one.transform.parent != null && one.transform.parent.name.StartsWith("Geyser", StringComparison.Ordinal);

    /// <summary>
    /// "steamcost" (with "arrival" on a map with 500 geysers): what the geysers take, by turns as the mod leaves them and as the game does; that far-off ones rest and near ones don't, that
    /// they hiss as often as in the game, still warm a scout, steam through binoculars farther off, and look the same from here and from close by.
    /// </summary>
    private IEnumerator GeysersAtRest(string where)
    {
        Vector3 eye = costEye.At, to = costEye.To;
        ParticleSystemRenderer[] steam = FindObjectsByType<ParticleSystemRenderer>(FindObjectsSortMode.None).Where(r => OfAGeyser(r, "Idle")).ToArray();
        StatusEmitter[] warm = FindObjectsByType<StatusEmitter>(FindObjectsSortMode.None).Where(z => OfAGeyser(z, "Heat")).ToArray();
        if (steam.Length == 0)
        {
            Info($"geysers: {where}", "none here");
            yield break;
        }
        float Away(Component one, Vector3 from) => Vector3.Distance(one.transform.position, from);
        RealCalm(true);
        yield return new WaitForSeconds(3f);
        CloudBytes(where);
        Info($"geysers: {where}", $"{FarGeysers.Count} known of {steam.Length}, {FarGeysers.Steaming} steaming; within 60, 100, 150, 200 and 250 m: {string.Join(", ", new[] { 60f, 100f, 150f, 200f, 250f }.Select(m => steam.Count(r => Away(r, eye) < m)))}");

        // Who rests. (Some metres either way: the eye sways, and each is looked at in every eighth frame.)
        int Wrong() => steam.Count(r => Mathf.Abs(Away(r, eye) - FarGeysers.Seen) > 3f && (Away(r, eye) > FarGeysers.Seen) != (r.forceRenderingOff && r.GetComponent<ParticleSystem>().isPaused));
        int Cold() => warm.Count(z => Mathf.Abs(Away(z, Local.Center) - 30f) > 3f && (Away(z, Local.Center) < 30f) != z.enabled);
        int hidden = steam.Count(r => r.forceRenderingOff), asleep = warm.Count(z => !z.enabled), wrong = Wrong(), cold = Cold();
        FarGeysers.Off = true;
        yield return FramesPass(3);
        int stillHidden = steam.Count(r => r.forceRenderingOff || !r.GetComponent<ParticleSystem>().isPlaying), stillAsleep = warm.Count(z => !z.enabled);
        FarGeysers.Off = false;
        yield return FramesPass(12);
        Check($"geysers: {where}: only those far off rest, and all are given back", FarGeysers.Count == steam.Length && wrong == 0 && cold == 0 && Wrong() == 0 && Cold() == 0 && stillHidden == 0 && stillAsleep == 0,
            $"{FarGeysers.Count} of {steam.Length} known; the steam of {hidden} rests, the warmth of {asleep}; wrongly {wrong} and {cold}; with the option off {stillHidden} and {stillAsleep} still rest; on again wrongly {Wrong()} and {Cold()}");

        // How often they hiss. (All that ask for the sound: the game's player leaves out what is too far off.)
        int[] hisses = new int[2];
        float[] listened = new float[2];
        for (int turn = 0; turn < 4; turn++)
        {
            FarGeysers.Off = turn % 2 == 1;
            yield return new WaitForSeconds(1f);
            SoundsTimed.Heard.Clear();
            SoundsTimed.Listening = true;
            float since = Time.time;
            yield return new WaitForSeconds(10f);
            SoundsTimed.Listening = false;
            hisses[turn % 2] += SoundsTimed.Heard.Count(h => h.name.IndexOf("Geyser", StringComparison.OrdinalIgnoreCase) >= 0 && steam.Any(r => Vector3.Distance(r.transform.position, h.where) < 3f));
            listened[turn % 2] += Time.time - since;
        }
        FarGeysers.Off = false;
        float ours = hisses[0] / listened[0], games = hisses[1] / listened[1];
        Check($"geysers: {where}: they hiss as often as in the game", games > 0f && Mathf.Abs(ours / games - 1f) < Mathf.Max(0.12f, 4f / Mathf.Sqrt(hisses[1])), $"{ours:0.0} sounds a second against {games:0.0}, of {steam.Length} geysers");

        // Through binoculars.
        yield return FramesPass(20);
        int before = FarGeysers.Steaming, through = 0;
        CameraOverride glass = new GameObject("Binoculars").AddComponent<CameraOverride>();
        glass.fov = 15f;
        for (int frame = 0; frame < 20; frame++)
        {
            glass.transform.SetPositionAndRotation(eye, Quaternion.LookRotation(to - eye));
            MainCamera.instance.SetCameraOverride(glass);
            yield return null;
            through = FarGeysers.Steaming;
        }
        Destroy(glass.gameObject);
        yield return new WaitForSeconds(1f);
        int within = steam.Count(r => Away(r, eye) < FarGeysers.Seen * 0.7f / Mathf.Tan(7.5f * Mathf.Deg2Rad));
        Check($"geysers: {where}: through binoculars those farther off steam too", before < within && through >= within - 1 && Mathf.Abs(FarGeysers.Steaming - before) <= 3, $"{before} steam, {through} through binoculars ({within} within their reach), {FarGeysers.Steaming} after that");

        if (AskedFor("glassonly"))
        {
            RealCalm(false);
            yield break;
        }
        yield return InTurns($"{where}, geysers", new List<(string, Action, Action)>
        {
            ("as it is", null, null),
            ("the geysers as in the game", () => FarGeysers.Off = true, () => FarGeysers.Off = false),
            ("with everything told of their steam", () => FarGeysers.ToldAll = true, () => FarGeysers.ToldAll = false),
            ($"their steam only within 150 m ({steam.Count(r => Away(r, eye) < 150f)})", () => FarGeysers.Seen = 150f, () => FarGeysers.Seen = 200f),
            ("without any steam", () => FarGeysers.Seen = 0f, () => FarGeysers.Seen = 200f),
            ("without any of 1.7.1's savings", () => Savings(false), () => Savings(true)),
        }, 10, 0.5f, 0.7f);
        RealCalm(false);
        yield return new WaitForSeconds(3f);

        List<(string, Vector3, Vector3)> places = Enumerable.Range(0, 8).Select(i => ($"way {i}", eye, eye + Quaternion.Euler(-20f, 45f * i, 0f) * Vector3.forward * 10f)).Prepend(("the way up", eye, to)).ToList();
        FarGeysers.ToldAll = true;
        yield return SameFrom(where, places, game => FarGeysers.Off = game, "the picture without steam far off", 10, true);
        FarGeysers.ToldAll = false;
        yield return SameFrom(where, NearThose(steam, eye, 6, 1.5f).Prepend(("the way up", eye, to)).ToList(), game => FarGeysers.Off = game, "the picture of the geysers", 10, true, 8);

        // One of them warms whoever hangs beside it (without breaking out, for once).
        StatusEmitter near = warm.OrderBy(z => Away(z, eye)).First();
        Collider[] steps = near.transform.parent.GetComponents<Collider>().Where(c => c.enabled).ToArray();
        foreach (Collider step in steps)
        {
            step.enabled = false;
        }
        yield return HangAt(near.transform.position + Vector3.up * 1.2f, to - eye);
        float[] lost = new float[2];
        bool awake = near.enabled;
        Protect(false);
        for (int turn = 0; turn < 2; turn++)
        {
            FarGeysers.Off = turn == 1;
            Afflictions.SetStatus(Status.Cold, 0.5f);
            yield return null;
            float had = Afflictions.GetCurrentStatus(Status.Cold);
            yield return new WaitForSeconds(2.7f);
            lost[turn] = had - Afflictions.GetCurrentStatus(Status.Cold);
            ClearStatuses(Afflictions);
        }
        FarGeysers.Off = false;
        Protect(true);
        Check($"geysers: {where}: one still warms a scout", awake && lost[0] > 0.07f && Mathf.Abs(lost[0] - lost[1]) < 0.03f, $"at work {awake}, {Vector3.Distance(near.transform.position, Local.Center):0.0} m off; cold lost in 2.7 s: {lost[0] * 100f:0.0}, in the game's way {lost[1] * 100f:0.0}");
        foreach (Collider step in steps)
        {
            step.enabled = true;
        }
        yield return HangAt(eye - Vector3.up * 0.6f, to - eye);
        costEye.At = eye;
        costEye.To = to;
        yield return new WaitForSeconds(2f);
    }

    /// <summary>Spots to look at the nearest of these from.</summary>
    private static List<(string, Vector3, Vector3)> NearThose(IEnumerable<ParticleSystemRenderer> these, Vector3 eye, int most, float up)
    {
        System.Random dice = new System.Random(77);
        List<(string, Vector3, Vector3)> places = new List<(string, Vector3, Vector3)>();
        foreach (ParticleSystemRenderer one in these.OrderBy(r => Vector3.Distance(r.transform.position, eye)))
        {
            if (places.Count < most && PlaceToLookFrom(one.transform.position, dice, out Vector3 from))
            {
                places.Add(($"'{one.name}'", from, one.transform.position + Vector3.up * up));
            }
        }
        return places;
    }

    /// <summary>"ribbons": whether the ribbons that only glow, and the geysers, look the same with less told of their points: from close by, from afar, and on the way up.</summary>
    private IEnumerator RibbonsLook(string where)
    {
        ParticleSystemRenderer[] all = FindObjectsByType<ParticleSystemRenderer>(FindObjectsSortMode.None).Where(r => r.enabled).ToArray();
        Info($"ribbons: {where}", $"{LeanPoints.Count} ribbons on this map told less of; ribbons awake: "
            + string.Join(", ", all.Where(r => !r.forceRenderingOff && r.trailMaterial != null && r.GetComponent<ParticleSystem>().trails.enabled).GroupBy(r => $"'{r.name}' ({r.trailMaterial.name}, {r.trailMaterial.shader.name})").Select(g => $"{g.Count()}x {g.Key}")));
        Vector3 eye = costEye.At, to = costEye.To;
        int solid = HelperFunctions.GetMask(HelperFunctions.LayerType.TerrainMap);
        List<(string, Vector3, Vector3)> glows = new List<(string, Vector3, Vector3)> { ("the way up", eye, to) };
        ParticleSystem light = SmallSavings.Lights.Where(l => l.gameObject.activeInHierarchy).OrderBy(l => Vector3.Distance(l.transform.position, eye)).FirstOrDefault();
        if (light != null)
        {
            foreach (float away in new[] { 5f, 10f, 20f, 40f })
            {
                for (int side = 0; side < 24; side++)
                {
                    Vector3 at = light.transform.position + Vector3.up * (2f + away * 0.3f), from = at + Quaternion.Euler(0f, side * 15f, 0f) * Vector3.forward * away;
                    if (!Physics.CheckSphere(from, 0.4f, solid, QueryTriggerInteraction.Ignore) && !Physics.Linecast(from, at, solid, QueryTriggerInteraction.Ignore))
                    {
                        glows.Add(($"the light over the statue from {away:0} m", from, at));
                        break;
                    }
                }
            }
        }
        glows.AddRange(NearThose(all.Where(r => !r.forceRenderingOff && r.name == "Fireflies" && r.GetComponent<ParticleSystem>().trails.enabled), eye, 3, 0f));
        yield return SameFrom(where, glows, game => LeanPoints.Off = game, "the picture of the ribbons told less of", 5);
        ParticleSystemRenderer[] steam = all.Where(r => OfAGeyser(r, "Idle")).ToArray();
        if (steam.Length > 0)
        {
            yield return SameFrom(where, NearThose(steam, eye, 5, 1.5f).Prepend(("the way up", eye, to)).ToList(), game => FarGeysers.Off = game, "the picture of the geysers", 10, true, 8);
        }
        costEye.At = eye;
        costEye.To = to;
        yield return StatueLightLooksTheSame(where);
        costEye.At = eye;
        costEye.To = to;
        yield return new WaitForSeconds(2f);
    }
}
