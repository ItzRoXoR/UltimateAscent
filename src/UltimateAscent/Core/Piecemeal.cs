using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using Photon.Pun;

namespace UltimateAscent.Core;

/// <summary>
/// The host's long searches of the map (places for the snakes, the goats and the new nests), done a little every frame, one
/// after another: all at once each stopped the game for up to a second or more as its part of the map began. A search
/// looks at <see cref="FrameUsedUp"/> every so often and goes on in the next frame ("yield return null") once its share
/// of this one is used up; a part of it with stops of its own is handed over ("yield return Part()") and run to its end first.
/// </summary>
internal static class Piecemeal
{
    /// <summary>A frame's share (ms) with the climb to be seen; before that it is as large as <see cref="Features.WarmUp"/>'s.</summary>
    private const double Seen = 5.0;

    private static double share = Seen;

    private sealed class Search
    {
        internal string what;
        internal Func<bool> wanted;
        internal readonly Stack<IEnumerator> parts = new Stack<IEnumerator>();
    }

    private static readonly Queue<Search> searches = new Queue<Search>();
    private static readonly Stopwatch thisFrame = new Stopwatch();

    /// <summary>This frame's share is used up.</summary>
    internal static bool FrameUsedUp => thisFrame.Elapsed.TotalMilliseconds > share;

    /// <summary>For the tests: a search is under way, or waits for its turn (or for its part of the map).</summary>
    internal static bool Busy => searches.Count > 0 || Features.SmoothArrival.Busy;

    /// <summary>The loading screen is up: a search holds nobody up now, and done at once what it lays out is there as the scouts wake.</summary>
    internal static bool Unseen => LoadingScreenHandler.loading;

    /// <summary>Starts with the next frame, and is dropped once it is no longer wanted (its part of the map is gone) or this player is no longer the host.</summary>
    internal static void Begin(string what, IEnumerator search, Func<bool> wanted)
    {
        Search added = new Search { what = what, wanted = wanted };
        added.parts.Push(search);
        searches.Enqueue(added);
    }

    internal static void Reset() => searches.Clear();

    internal static void Tick()
    {
        // (What is looked through has to be there, and its items.)
        if (searches.Count == 0 || Features.SmoothArrival.Busy)
        {
            return;
        }
        thisFrame.Restart();
        share = Features.WarmUp.UnseenFor <= 0.1f ? Seen : Features.WarmUp.UnseenShare;
        while (searches.Count > 0 && !FrameUsedUp)
        {
            Search search = searches.Peek();
            try
            {
                if (PhotonNetwork.IsMasterClient && search.wanted() && !GoOn(search.parts))
                {
                    return;
                }
            }
            catch (Exception ex)
            {
                Plugin.Log.LogError($"Looking for places for {search.what} failed: {ex}");
            }
            searches.Dequeue();
        }
    }

    /// <summary>On until it stops for this frame (false) or is done (true).</summary>
    private static bool GoOn(Stack<IEnumerator> parts)
    {
        while (parts.Count > 0)
        {
            IEnumerator part = parts.Peek();
            if (!part.MoveNext())
            {
                parts.Pop();
            }
            else if (part.Current is IEnumerator inner)
            {
                parts.Push(inner);
            }
            else
            {
                return false;
            }
        }
        return true;
    }

    /// <summary>All of a search at once.</summary>
    internal static void AtOnce(IEnumerator search)
    {
        Stack<IEnumerator> parts = new Stack<IEnumerator>();
        parts.Push(search);
        while (!GoOn(parts))
        {
        }
    }
}
