using System.Collections;
using System.Collections.Generic;
using System.Linq;
using UltimateAscent.Core;
using UltimateAscent.Features;
using UnityEngine;

namespace UltimateAscent.SmokeTest;

/// <summary>The search for a snake's way up compared over many places at once (snakeways, 17, only when asked).</summary>
internal sealed partial class Runner
{
    /// <summary>
    /// For places up trees and on vines, with the snake put near the ground below (nothing crawls, nobody is up there): how
    /// many places the search looks at, how long the way is and how much work that was, the distance left weighed less and more.
    /// </summary>
    private IEnumerator SnakeWaysCheck()
    {
        yield return ToTheSnakes();
        Snake snake = Snakes.All.FirstOrDefault(s => s != null && !s.IsTree);
        if (Map.CurrentPlace != Place.Tropics || snake == null)
        {
            Info("the searches for a way are not compared", $"no ground snakes ({Map.CurrentPlace})");
            yield break;
        }
        List<HighSpot> perches = TreePerches(Snakes.All.Where(s => s != null).Select(s => s.Home).ToList(), 24, out _);
        yield return null;
        perches.AddRange(VinePerches(12));
        float[] weights = { 1f, 1.3f, 1.6f, 2f };
        List<(int looked, int places, float far, double work)>[] rows = weights.Select(_ => new List<(int, int, float, double)>()).ToArray();
        int n = 0;
        foreach (HighSpot perch in perches)
        {
            Vector3? start = StandNear(perch.under, 3f, 6f) ?? StandNear(perch.under, 2f, 6f, firm: false);
            if (!start.HasValue)
            {
                continue;
            }
            List<string> line = new List<string>();
            for (int w = 0; w < weights.Length; w++)
            {
                testSearch.Limit = 24000;
                testSearch.Weight = weights[w];
                testSearch.Begin(start.Value + Vector3.up * snake.radius, Vector3.up, null, perch.at + (perch.vine != null ? Vector3.down * 0.9f : Vector3.up), snake.radius, snake.Length * 0.85f);
                double work = 0.0;
                while (!testSearch.Finished)
                {
                    System.Diagnostics.Stopwatch clock = System.Diagnostics.Stopwatch.StartNew();
                    while (!testSearch.Finished && clock.ElapsedMilliseconds < 40)
                    {
                        testSearch.Step();
                    }
                    work += clock.Elapsed.TotalMilliseconds;
                    yield return null;
                }
                float far = testSearch.Whole ? Length(testSearch) : float.PositiveInfinity;
                rows[w].Add((testSearch.Looked, testSearch.Places, far, work));
                line.Add($"x{weights[w]:0.0} {testSearch.Looked} looked at, {testSearch.Places} places, {(testSearch.Whole ? $"{far:0} m" : testSearch.Found ? "part" : "none")}, {work:0} ms");
            }
            Info($"the way to place {++n}", $"{perch.on.Split('(')[0].Trim()} at {perch.at:F0}, {perch.High:0.0} m up: {string.Join(" | ", line)}");
        }
        for (int w = 0; w < weights.Length; w++)
        {
            List<(int looked, int places, float far, double work)> whole = rows[w].Where(r => !float.IsInfinity(r.far)).ToList();
            Info($"the searches with the distance left weighed x{weights[w]:0.0}", $"a way to {whole.Count} of {n}; within 4000 looked at {whole.Count(r => r.looked <= 4000)}, 8000 {whole.Count(r => r.looked <= 8000)}, 12000 {whole.Count(r => r.looked <= 12000)}, 16000 {whole.Count(r => r.looked <= 16000)}; "
                + $"those up to 40 m long: {whole.Count(r => r.far <= 40f)}, the most looked at for one {whole.Where(r => r.far <= 40f).Select(r => r.looked).DefaultIfEmpty(0).Max()}; work for all found {whole.Sum(r => r.work):0} ms, for all {rows[w].Sum(r => r.work):0} ms; the most places kept {rows[w].Select(r => r.places).DefaultIfEmpty(0).Max()}");
        }
    }
}
