using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using UltimateAscent.Core;
using UltimateAscent.Features.Fixes;
using UnityEngine;
using Zorro.Core;
using Status = CharacterAfflictions.STATUSTYPE;

namespace UltimateAscent.SmokeTest;

/// <summary>A dead scout keeps what they died with (the user, 2027-01-02; deadill, only when asked, every ascent).</summary>
internal sealed partial class Runner
{
    /// <summary>
    /// A scout with 20 injury dies, lies dead for a while and is revived: with the rising fog there (its circle round everybody alive) on 18 and on 16, through a night on 16 and by day
    /// on 22, whose injuries grow. Each first as in the game, then with the fix: what came on the bar meanwhile, and what they come back with. Then what still has to reach them: what is
    /// put back after rejoining, and the fog once they are alive again. (The curse of a teammate's death: deathcurse.)
    /// </summary>
    private IEnumerator DeadIllCheck()
    {
        const float Dead = 9f;
        Character local = Local;
        OrbFogHandler fog = Singleton<OrbFogHandler>.Instance;
        FogSphere sphere = fog != null ? fog.sphere : null;
        DayNightManager clock = DayNightManager.instance;
        if (sphere == null || !sphere.isActiveAndEnabled || clock == null)
        {
            Fail("there is a rising fog, and a time of day", $"fog {sphere != null}, clock {clock != null}");
            yield break;
        }
        int climb = Ascents._currentAscent;
        float hour = clock.timeOfDay, size = fog.currentSize, shown = sphere.ENABLE;
        DeathWatch watch = null;
        Action calm = CalmForMeasuring();
        float Has(Status type) => Afflictions.GetCurrentStatus(type) * 100f;
        Dictionary<Status, float> came = new Dictionary<Status, float>();
        void Comes(Status type, float amount) => came[type] = (came.TryGetValue(type, out float had) ? had : 0f) + amount * 100f;
        float Came(Status type) => came.TryGetValue(type, out float much) ? much : 0f;
        void Climb(int ascent)
        {
            Ascents._currentAscent = ascent;
            HostOptions.Invalidate();
        }
        void Clean()
        {
            ClearStatuses(Afflictions);
            Afflictions.SetStatus(Status.Curse, 0f);
            Afflictions.SetStatus(Status.Hunger, 0f);
        }
        try
        {
            Protect(true);
            expectingDeath = true;
            yield return UntilUp(local);
            watch = new DeathWatch(local);
            yield return MakeStandIn(watch.Other, watch.Place);
            float round = Vector3.Distance(sphere.fogPoint, local.Center) + 80f;
            // (Nothing held back from the scout: neither the fog nor the night.)
            Protect(false, sky: true);
            foreach ((string name, int ascent, float at, bool there, Status type, float least) in new[]
            {
                ("the rising fog on 18", 18, 12f, true, Status.Poison, 40f), ("the rising fog on 16", 16, 12f, true, Status.Cold, 11f),
                ("a night on 16", 16, 1f, false, Status.Cold, 3.5f), ("injuries that grow, on 22", 22, 12f, false, Status.Injury, 0.2f),
            })
            {
                foreach (bool old in new[] { true, false })
                {
                    DeadScouts.AsInTheGame = old;
                    Climb(ascent);
                    clock.timeOfDay = at;
                    sphere.ENABLE = 0f;
                    Clean();
                    Afflictions.SetStatus(Status.Injury, 0.2f);
                    watch.Die();
                    yield return watch.Wait(3f, () => local.data.dead && !local.warping && !local.statusesLocked);
                    bool gone = local.data.dead && Vector3.Distance(local.Center, Character.DeathPos()) < 50f;
                    came.Clear();
                    Afflictions.OnAddedIncrementalStatus += Comes;
                    sphere.ENABLE = there ? 1f : 0f;
                    fog.currentSize = round;
                    float since = Time.time;
                    yield return watch.Wait(Dead, () =>
                    {
                        clock.timeOfDay = at;
                        return false;
                    });
                    float lay = Time.time - since, bar = Has(type);
                    Afflictions.OnAddedIncrementalStatus -= Comes;
                    sphere.ENABLE = 0f;
                    clock.timeOfDay = 12f;
                    yield return watch.Revive();
                    float back = Has(type), injury = Has(Status.Injury);
                    string what = $"dead for {lay:0.0} s, lying off the mountain {gone}: {(came.Count == 0 ? "nothing" : string.Join(", ", came.Select(c => $"{c.Value:0.00} {c.Key}")))} came; on the bar then {bar:0.0} {type}; revived with {back:0.0}"
                        + (type == Status.Injury ? "" : $", and {injury:0.0} of the 20 injury they died with");
                    bool quarter = type == Status.Injury || Mathf.Abs(injury - 5f) < 0.1f;
                    if (old)
                    {
                        Check($"as in the game, a dead scout falls ill: {name} (the bug)", gone && !local.data.dead && Came(type) > least, what);
                    }
                    else
                    {
                        Check($"a dead scout keeps what they died with: {name}", gone && !local.data.dead && came.Count == 0 && quarter && (type == Status.Injury ? Mathf.Abs(back - 5f) < 0.1f : back == 0f), what);
                    }
                }
            }

            // What is put back on a dead scout's bar, as after rejoining.
            Climb(18);
            Clean();
            watch.Die();
            yield return watch.Wait(3f, () => local.data.dead && !local.warping && !local.statusesLocked);
            float[] kept = new float[Afflictions.currentStatuses.Length];
            kept[(int)Status.Injury] = 0.3f;
            kept[(int)Status.Poison] = 0.25f;
            kept[(int)Status.Curse] = 0.1f;
            Afflictions.SetAll(kept, ignoreSkeleton: true);
            string put = $"{Has(Status.Injury):0.0} injury, {Has(Status.Poison):0.0} poison, {Has(Status.Curse):0.0} curse";
            Check("what is put back on a dead scout's bar after rejoining still lands", local.data.dead && Mathf.Abs(Has(Status.Injury) - 30f) < 0.1f && Mathf.Abs(Has(Status.Poison) - 25f) < 0.1f && Mathf.Abs(Has(Status.Curse) - 10f) < 0.1f,
                $"30 injury, 25 poison, 10 curse put back: {put}");
            yield return watch.Revive();

            // Alive again, in the fog.
            Clean();
            came.Clear();
            Afflictions.OnAddedIncrementalStatus += Comes;
            sphere.ENABLE = 1f;
            fog.currentSize = Mathf.Max(1f, Vector3.Distance(sphere.fogPoint, local.Center) - 8f);
            float alive = Time.time;
            yield return watch.Wait(3f);
            alive = Time.time - alive;
            Afflictions.OnAddedIncrementalStatus -= Comes;
            sphere.ENABLE = 0f;
            Check("once alive again the fog poisons them as ever", !local.data.dead && Came(Status.Poison) / alive > 5f && Came(Status.Poison) / alive < 6.2f, $"{Came(Status.Poison) / alive:0.00} poison a second");
        }
        finally
        {
            DeadScouts.AsInTheGame = false;
            Afflictions.OnAddedIncrementalStatus -= Comes;
            sphere.ENABLE = shown;
            fog.currentSize = size;
            clock.timeOfDay = hour;
            Climb(climb);
            watch?.End();
            Clean();
            calm();
            Protect(true);
            expectingDeath = false;
        }
        yield return UntilUp(local);
    }
}
