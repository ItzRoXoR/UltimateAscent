using UnityEngine;

namespace UltimateAscent.Features;

/// <summary>
/// Creatures about their own business, far from every scout, take turns: each is worked out in every so many frames, for the
/// time of all of them. One in view as often as it would be drawn a dot of the picture further on (a crawling snake 30 m off
/// in every frame, 60 m off in every third), one out of view as seldom as the farthest.
/// </summary>
internal static class Turns
{
    /// <summary>Another frame for every so many metres, up to this many frames.</summary>
    private const float Per = 16f;
    private const int Most = 6;

    /// <summary>With few frames a second none waits longer than this (s): its steps would grow too long for the ground it walks on.</summary>
    private const float Longest = 0.1f;

    /// <summary>All of this is for so many frames a second. With more of them it takes as many more frames, so that each is worked out as often.</summary>
    private const float Reckoned = 90f;

    /// <summary>So many frames, as they come now.</summary>
    internal static int Frames(int every) => (int)(every * Mathf.Max(1f, 1f / (Reckoned * Mathf.Max(Time.smoothDeltaTime, 0.002f))));

    /// <summary>A place in the order, so that they are not all worked out in the same frame.</summary>
    internal static int Place() => Random.Range(0, 60);

    /// <summary>The frame in which it is worked out next.</summary>
    internal static int Next(int place, bool inView, float distance) => Next(place, Frames(inView ? Mathf.Clamp((int)(distance / Per), 1, Most) : Most));

    /// <summary>The next frame that is one of every so many for it.</summary>
    internal static int Next(int place, int every)
    {
        int next = Time.frameCount + 1;
        return next + (every - (next + place) % every) % every;
    }

    /// <summary>Its turn has not come, and it has not waited too long.</summary>
    internal static bool Waits(int next, float waited) => Time.frameCount < next && waited < Longest;
}
