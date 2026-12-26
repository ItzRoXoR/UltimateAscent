using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using UltimateAscent.Core;
using UltimateAscent.Features;
using UnityEngine;
using Zorro.Core;

namespace UltimateAscent.SmokeTest;

internal sealed partial class Runner
{
    /// <summary>The scout on the wall climbs up and down, or hangs where they are.</summary>
    private bool wallMoves;

    /// <summary>
    /// "-Only climbcost": what a frame costs while a scout climbs a wall of the mountain, up and down, the stamina going as it does, against one
    /// hanging on it; with 1.7.1's savings and without. (All other measurements have a scout who hangs in the air and does nothing.)
    /// </summary>
    private IEnumerator ClimbCost()
    {
        MapHandler map = Singleton<MapHandler>.Instance;
        yield return BeginBook();
        Harmony keys = new Harmony("UltimateAscent.SmokeTest.climbcost");
        keys.Patch(AccessTools.Method(typeof(CharacterInput), "Sample"), postfix: new HarmonyMethod(typeof(Runner), nameof(ClimbInput)));
        Coroutine care = StartCoroutine(NoNeedlesLeft());
        try
        {
            foreach (int part in PartsAsked())
            {
                if (map.currentSegment != part)
                {
                    MapHandler.JumpToSegment((Segment)part);
                }
                yield return new WaitForSeconds(9f);
                string where = $"{Map.CurrentPlace} climb";
                Protect(true);
                RealCalm(true);
                if (!WallNear(Local.Center, out Vector3 face, out Vector3 normal))
                {
                    Info(where, "no wall found to climb");
                    continue;
                }
                climbKeys = true;
                holdUp = holdDown = holdGrab = heldGrab = pressJump = false;
                yield return OnTheFace(face, normal);
                Info(where, $"on the wall at ({face.x:0},{face.y:0},{face.z:0}), {(Local.data.isClimbing ? "holding on" : "not holding on")}");
                Coroutine climbing = StartCoroutine(UpAndDown(face, normal));
                yield return new WaitForSeconds(3f);
                float from = Local.Center.y, least = from, most = from;
                wallMoves = true;
                for (float until = Time.time + 6f; Time.time < until;)
                {
                    least = Mathf.Min(least, Local.Center.y);
                    most = Mathf.Max(most, Local.Center.y);
                    yield return null;
                }
                wallMoves = false;
                Check($"{where}: the scout climbs", most - least > 0.8f, $"{most - least:0.0} m up and down in 6 s, stamina {Local.data.currentStamina:P0}");
                Screenshot($"climb-{Map.CurrentPlace}");
                (string, Action, Action) Climbing(string what, Action begin, Action end) => (what, () => { begin?.Invoke(); wallMoves = true; }, () => { wallMoves = false; end?.Invoke(); });
                yield return InTurns($"{where}", new List<(string, Action, Action)>
                {
                    ("hanging on the wall", null, null),
                    Climbing("climbing", null, null),
                    Climbing("climbing, the bar as in the game", () => BarAsBefore(true), () => BarAsBefore(false)),
                    Climbing("climbing without the mod's rules for every frame", () => RulesRest.On = true, () => RulesRest.On = false),
                    Climbing("climbing without any of 1.7.1's savings", () => Savings(false), () => Savings(true)),
                }, 6, 2f, 4f);
                wallMoves = true;
                yield return HoldStill(where);
                wallMoves = false;
                yield return HoldStill($"{Map.CurrentPlace} hang");
                StopCoroutine(climbing);
                climbKeys = false;
                Local.refs.climbing.StopAnyClimbing();
                RealCalm(false);
            }
        }
        finally
        {
            StopCoroutine(care);
            climbKeys = holdUp = holdDown = holdGrab = wallMoves = false;
            keys.UnpatchSelf();
            RealCalm(false);
            HeldWeather.Hold(false);
            Protect(false);
            EndBook("climb");
        }
    }

    /// <summary>Up for two seconds and down for as long, looking at the wall; back on it whenever the hands have let go.</summary>
    private IEnumerator UpAndDown(Vector3 face, Vector3 normal)
    {
        while (true)
        {
            Character local = Local;
            if (!local.data.isClimbing)
            {
                yield return OnTheFace(face, normal);
            }
            float since = Mathf.Repeat(Time.time, 4f);
            holdGrab = true;
            holdUp = wallMoves && since < 2f;
            holdDown = wallMoves && since >= 2f;
            local.data.lookValues = HelperFunctions.DirectionToLook((-normal + Vector3.up * 0.3f).normalized);
            if (local.data.currentStamina < 0.3f)
            {
                local.data.currentStamina = 0.9f;
            }
            yield return null;
        }
    }

    /// <summary>A steep, even piece of the mountain near here, open to the sky, some metres high all round.</summary>
    private static bool WallNear(Vector3 around, out Vector3 face, out Vector3 normal)
    {
        int solid = HelperFunctions.terrainMapMask;
        System.Random dice = new System.Random(20261225);
        float Any(float from, float to) => from + (float)dice.NextDouble() * (to - from);
        (float worth, Vector3 face, Vector3 normal) best = (0f, default, default);
        for (int i = 0; i < 6000; i++)
        {
            Vector3 along = Quaternion.Euler(0f, Any(0f, 360f), 0f) * Vector3.forward;
            Vector3 from = around + Quaternion.Euler(0f, Any(0f, 360f), 0f) * Vector3.forward * Any(3f, 60f) + Vector3.up * Any(4f, 40f);
            if (Physics.CheckSphere(from, 1f, solid) || Physics.Raycast(from, Vector3.up, 200f, solid) || !Physics.Raycast(from, along, out RaycastHit hit, 12f, solid)
                || Mathf.Abs(hit.normal.y) > 0.25f || Vector3.Dot(hit.normal, -along) < 0.6f || hit.collider.attachedRigidbody != null)
            {
                continue;
            }
            // The same wall 3 m below and above, and a metre to either side.
            Vector3 side = Vector3.Cross(Vector3.up, hit.normal).normalized;
            Vector3[] near = { Vector3.down * 3f, Vector3.down * 1.5f, Vector3.up * 1.5f, Vector3.up * 3f, Vector3.up * 4.5f, side, -side };
            int even = near.Count(step => Physics.Raycast(from + step, along, out RaycastHit next, 14f, solid) && Mathf.Abs(next.distance - hit.distance) < 1.2f && Mathf.Abs(next.normal.y) < 0.45f);
            if (even > best.worth)
            {
                best = (even, hit.point, hit.normal);
                if (even == near.Length)
                {
                    break;
                }
            }
        }
        face = best.face;
        normal = Vector3.ProjectOnPlane(best.normal, Vector3.up).normalized;
        return best.worth >= 5f;
    }
}
