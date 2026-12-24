using System.Collections;
using System.Collections.Generic;
using System.Linq;
using UltimateAscent.Core;
using UnityEngine;

namespace UltimateAscent.SmokeTest;

internal sealed partial class Runner
{
    /// <summary>
    /// The Citadel's swinging spike balls watched for 50 s ("ballcount", only when asked). The game takes a ball away after 21
    /// bumps into rock that came less than 1.75 s after the one before. From ascent 17 they swing 1.5 times as fast, and still
    /// only those may go that the plain game takes away too: a bump counts as too soon by the time it would have taken there.
    /// </summary>
    private IEnumerator BallCount()
    {
        Protect(true);
        yield return ToTheCitadel(_ => { });
        float speed = Rules.Enabled(17) ? 1.5f : 1f;
        List<SwingingAxe> balls = Object.FindObjectsByType<SwingingAxe>(FindObjectsSortMode.None).ToList();
        Dictionary<SwingingAxe, float> last = balls.ToDictionary(b => b, b => b._timeLastBounced);
        Dictionary<SwingingAxe, int> soon = balls.ToDictionary(b => b, b => b._numBadBounces);
        Dictionary<SwingingAxe, float> shortest = new Dictionary<SwingingAxe, float>();
        List<string> wrong = new List<string>();
        int bumps = 0;
        float start = Time.time;
        while (Time.time - start < 50f)
        {
            yield return null;
            foreach (SwingingAxe ball in balls)
            {
                if (ball == null || Mathf.Approximately(ball._timeLastBounced, last[ball]))
                {
                    continue;
                }
                float apart = (ball._timeLastBounced - last[ball]) * speed;
                last[ball] = ball._timeLastBounced;
                bumps++;
                shortest[ball] = shortest.TryGetValue(ball, out float s) ? Mathf.Min(s, apart) : apart;
                soon[ball] += apart < 1.75f ? 1 : 0;
                if (ball._numBadBounces != soon[ball])
                {
                    wrong.Add($"{apart:0.00} s after the last: counted {ball._numBadBounces}, not {soon[ball]}");
                    soon[ball] = ball._numBadBounces;
                }
            }
        }
        List<SwingingAxe> gone = balls.Where(b => b == null).ToList();
        string times = string.Join(" ", shortest.Values.OrderBy(v => v).Select(v => v.ToString("0.0", System.Globalization.CultureInfo.InvariantCulture)));
        Check("a spike ball's bump counts as too soon only when it would in the plain game too", bumps > 0 && wrong.Count == 0,
            $"{bumps} bumps, {wrong.Count} counted otherwise{(wrong.Count > 0 ? ": " + string.Join("; ", wrong.Take(5)) : "")}");
        Check("only spike balls the plain game takes away as well are gone", gone.All(b => soon[b] >= 20),
            $"ascent {target}: {balls.Count - gone.Count} of {balls.Count} left; too soon by the plain game's count, those gone: {string.Join(" ", gone.Select(b => soon[b]))}; "
            + $"shortest time between two bumps of each ball, at the plain game's speed: {times}");
    }
}
