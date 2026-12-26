using System.Collections.Generic;
using System.Linq;
using Photon.Pun;
using UltimateAscent.Core;
using UnityEngine;

namespace UltimateAscent.Features;

/// <summary>
/// The wind's debris for who watches another scout (a ghost, or a scout knocked out). Every game makes the debris round
/// its own scout only, so the watcher's game tells the watched scout's that it is watching, every two seconds while the
/// wind blows there; that game then sends it the pieces it has in the air, the new ones ten times a second, and at once
/// what becomes of one at the scout: it hit them and drops off them, it bounced off an item they hold, it is gone (a
/// needle stuck in, a rock shattered). The watcher's game flies them on itself, meeting the same land, and they hit nobody
/// there. Nothing is sent while nobody watches.
/// </summary>
internal static partial class WindDebris
{
    private const string WatchMessage = "winddebriswatch";
    private const string PiecesMessage = "winddebrispieces";

    /// <summary>The watcher says so again this often; after this long without a word they no longer watch.</summary>
    internal const float WatchEvery = 2f;
    internal const float WatchLasts = 5f;

    /// <summary>New pieces go to the watchers together, this often.</summary>
    private const float TellEvery = 0.1f;

    /// <summary>A piece in a message: its number, its kind, where it is (3), its velocity (3), how hard it sinks.</summary>
    internal const int Fields = 9;

    /// <summary>Who watches the local scout (actor numbers), each until when.</summary>
    private static readonly Dictionary<int, float> watchers = new Dictionary<int, float>();
    private static readonly List<Piece> toTell = new List<Piece>();
    private static readonly List<int> ended = new List<int>();
    private static bool tellNow;
    private static float tellNext;
    private static int lastId;

    /// <summary>The scout this game watches and has told so, and when.</summary>
    private static Character watched;
    private static float watchSaidAt;

    /// <summary>For the tests: the pieces in the air or lying (number, whether another's, kind, place, whether it has landed).</summary>
    internal static IEnumerable<(int id, bool seen, Kind kind, Vector3 at, bool landed)> All => pieces.Select(p => (p.id, p.seen, p.kind, p.at, p.landedAt >= 0f));

    private static void ForgetWatching()
    {
        watchers.Clear();
        toTell.Clear();
        ended.Clear();
        tellNow = false;
        watched = null;
    }

    private static void ListenForWatching()
    {
        Net.Handle(WatchMessage, args =>
        {
            Character local = Character.localCharacter;
            if (args.Length > 1 && args[0] is int view && args[1] is bool afresh && local != null && local.photonView.ViewID == view)
            {
                bool known = watchers.TryGetValue(Net.Sender, out float until) && until > Time.time;
                watchers[Net.Sender] = Time.time + WatchLasts;
                if (afresh || !known)
                {
                    SendPieces(new[] { Net.Sender }, pieces.Where(p => !p.seen), new int[0]);
                }
            }
        });
        Net.Handle(PiecesMessage, args =>
        {
            PhotonView found = args.Length > 2 && args[0] is int view ? PhotonView.Find(view) : null;
            Character scout = found != null ? found.GetComponent<Character>() : null;
            if (scout != null && args[1] is float[] flying && args[2] is int[] gone)
            {
                Show(scout, flying, gone);
            }
        });
    }

    /// <summary>On the watcher's game: the scout watched is told so, at once and then every <see cref="WatchEvery"/> seconds while the wind blows there.</summary>
    private static void Watch(Character local, Character shown, WindChillZone wind)
    {
        if (wind == null || shown == local)
        {
            watched = null;
            return;
        }
        bool afresh = shown != watched;
        if (afresh || Time.time - watchSaidAt >= WatchEvery)
        {
            watched = shown;
            watchSaidAt = Time.time;
            Net.SendTo(shown.photonView.Owner, WatchMessage, shown.photonView.ViewID, afresh);
        }
    }

    /// <summary>A piece round the local scout that the watchers do not know yet, or (at once) that flies on another way than it did.</summary>
    private static void Changed(Piece piece, bool now)
    {
        if (watchers.Count > 0 && !toTell.Contains(piece))
        {
            toTell.Add(piece);
        }
        tellNow |= now;
    }

    /// <summary>A piece gone at the local scout (the watchers' games see themselves what the land stops).</summary>
    private static void Ended(Piece piece)
    {
        if (watchers.Count > 0)
        {
            ended.Add(piece.id);
            tellNow = true;
        }
    }

    /// <summary>On the watched scout's game: what there is to tell goes to the watchers.</summary>
    private static void Tell()
    {
        if (watchers.Count > 0 && (tellNow || (toTell.Count > 0 && Time.time >= tellNext)))
        {
            int[] watching = watchers.Where(w => w.Value > Time.time).Select(w => w.Key).ToArray();
            if (watching.Length == 0)
            {
                watchers.Clear();
            }
            else
            {
                SendPieces(watching, toTell, ended.ToArray());
            }
            toTell.Clear();
            ended.Clear();
            tellNext = Time.time + TellEvery;
        }
        tellNow = false;
    }

    private static void SendPieces(int[] to, IEnumerable<Piece> which, int[] gone)
    {
        Character local = Character.localCharacter;
        if (local == null || PhotonNetwork.CurrentRoom == null)
        {
            return;
        }
        List<float> flying = new List<float>();
        foreach (Piece piece in which)
        {
            if (!piece.over && piece.landedAt < 0f)
            {
                flying.AddRange(new[] { piece.id, (int)piece.kind, piece.at.x, piece.at.y, piece.at.z, piece.velocity.x, piece.velocity.y, piece.velocity.z, piece.sink });
            }
        }
        if (flying.Count == 0 && gone.Length == 0)
        {
            return;
        }
        foreach (int actor in to)
        {
            Photon.Realtime.Player player = PhotonNetwork.CurrentRoom.GetPlayer(actor);
            if (player != null)
            {
                Net.SendTo(player, PiecesMessage, local.photonView.ViewID, flying.ToArray(), gone);
            }
        }
    }

    /// <summary>On the watcher's game: the watched scout's pieces, new or flying on another way, and those gone.</summary>
    private static void Show(Character scout, float[] flying, int[] gone)
    {
        for (int i = pieces.Count - 1; i >= 0; i--)
        {
            if (pieces[i].seen && pieces[i].of == scout && System.Array.IndexOf(gone, pieces[i].id) >= 0)
            {
                Remove(i);
            }
        }
        for (int i = 0; i + Fields <= flying.Length; i += Fields)
        {
            int id = (int)flying[i];
            Kind kind = (Kind)(int)flying[i + 1];
            Vector3 at = new Vector3(flying[i + 2], flying[i + 3], flying[i + 4]);
            Vector3 velocity = new Vector3(flying[i + 5], flying[i + 6], flying[i + 7]);
            Piece piece = pieces.Find(p => p.seen && p.id == id && p.of == scout);
            if (piece != null)
            {
                piece.at = at;
                piece.velocity = velocity;
                piece.sink = flying[i + 8];
                piece.landedAt = -1f;
                piece.free = 0f;
                continue;
            }
            if (scout != Character.observedCharacter || kind < Kind.Needle || kind > Kind.Rock || pieces.Count(p => p.seen) >= MostNeedles + MostPieces)
            {
                continue;
            }
            GameObject look = Look(kind);
            if (look != null)
            {
                // One already by the scout when the watcher turns to them does not whoosh again.
                Add(scout, kind, look, at, velocity, flying[i + 8], id, true).whooshed = Vector3.Distance(at, scout.Center) < WhooshFrom;
            }
        }
    }
}
