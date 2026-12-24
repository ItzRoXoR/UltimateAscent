using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using HarmonyLib;
using Photon.Pun;
using UltimateAscent.Core;
using UnityEngine;

namespace UltimateAscent.Features;

/// <summary>
/// Ascent 17: thirteen arrow traps in the narrow corridor that leads from the last campfire into the Citadel's great hall
/// (38 m long, 2.4-3 m wide, 10 m high; the game has none there). The corridor is cut into thirteen equal stretches with one
/// trap in each: at a random spot of its stretch, six in one wall and seven in the other, all at different heights. Two out
/// of three shoot at the height of a standing scout, 35% over their head, up to a little over half the corridor's height.
/// They are copies of the game's own arrow trap, so whatever holds for arrow traps holds for them (endless arrows, the
/// green warning line, a custom run's switch...). The host picks the places as the climb begins, anew each time, clear of
/// the rubble the map strews about, and shares them in a room property together with the numbers the traps speak to each
/// other by: every player has the same ones, those who join later too.
/// </summary>
internal static class CitadelCorridor
{
    internal const string RoomKey = Net.Prefix + "corridor";
    internal const string HolderName = "UltimateAscent.CorridorTraps";
    internal const int Count = 13;

    private const string TempleName = "Gloom Temple";
    private const string ModelName = "Temple_Model";
    private const string CitadelName = "Temple_Segment";

    /// <summary>A trap's stone plate: half its width and half its height, with a little room round it; and how far off the floor it ends.</summary>
    internal const float HalfWide = 0.45f;
    internal const float HalfTall = 0.9f;
    private const float OffFloor = 0.05f;

    /// <summary>How much of the corridor's height the traps may take up from the floor: its lower half and 15% more.</summary>
    internal const float Reaching = 0.5f * 1.15f;

    /// <summary>The share of the traps that shoot over a standing scout's head (at those who jump or climb).</summary>
    internal const float OverHead = 0.35f;

    /// <summary>
    /// A standing scout's height (the top of the body, measured; it bobs between 1.94 and 2.13 m walking and running, crouched
    /// it is at 1.5-1.6 m), and how far a trap's line stays off it: it surely hits the head or surely passes over it.
    /// </summary>
    internal const float ScoutTall = 2.04f;
    private const float OffHead = 0.1f;

    /// <summary>How far a trap may stand out of its wall (its mouth reaches 0.28 m), and from where rubble counts (the walls lean a little).</summary>
    private const float Deep = 0.5f;
    private const float OffWall = 0.1f;

    /// <summary>The corridor's walls are at most this far from its middle (1.5 m where it is widest).</summary>
    private const float HalfWidest = 2f;

    /// <summary>From the middle of the great hall (where the temple's model stands, on the floor) back to the middle of the corridor.</summary>
    private const float HallToCorridor = 58f;

    /// <summary>The places are picked this long after the climb has begun.</summary>
    private const float Settle = 1f;

    private const float Look = 0.5f;
    private const float TryAgain = 10f;

    /// <summary>The temples of this map (one; True Final Ascent may have more), known from their traps waking.</summary>
    private static readonly List<Transform> temples = new List<Transform>();

    /// <summary>When a temple's places are to be picked (host).</summary>
    private static readonly Dictionary<Transform, float> due = new Dictionary<Transform, float>();

    /// <summary>One trap: where on the wall, which way it shoots, and its network number.</summary>
    internal struct Record
    {
        internal Vector3 at;
        internal Vector3 way;
        internal int view;
    }

    /// <summary>The traps' places as this game knows them: its own choice (host) or the room's.</summary>
    private static readonly List<Record> known = new List<Record>();

    /// <summary>The room property last read.</summary>
    private static string read;

    /// <summary>The traps standing on this game, by number (null: one that could not be built).</summary>
    internal static readonly Dictionary<int, ArrowShooter> Built = new Dictionary<int, ArrowShooter>();

    private static float next;

    private static bool On => Rules.Enabled(Lvl.Hazards);

    internal static void Reset()
    {
        // The temples are kept: their traps wake before a climb starts; gone ones drop out in the tick.
        known.Clear();
        Built.Clear();
        due.Clear();
        read = null;
        next = 0f;
    }

    /// <summary>A map with the Citadel makes itself known as its traps wake.</summary>
    [HarmonyPatch(typeof(ArrowShooter), nameof(ArrowShooter.OnEnable))]
    private static class KnownTemples
    {
        private static void Postfix(ArrowShooter __instance)
        {
            Transform temple = TempleOf(__instance.transform);
            if (temple != null && !temples.Contains(temple))
            {
                temples.Add(temple);
            }
        }
    }

    /// <summary>The temple a trap belongs to: the one it stands in, or the one beside its Citadel.</summary>
    private static Transform TempleOf(Transform part)
    {
        for (Transform t = part.parent; t != null; t = t.parent)
        {
            string name = t.name;
            if (name == TempleName)
            {
                return t;
            }
            if (name == CitadelName)
            {
                return t.parent != null ? t.parent.Find(TempleName) : null;
            }
        }
        return null;
    }

    /// <summary>The host picks the places once the map is ready; every game puts the traps up.</summary>
    internal static void Tick()
    {
        if (temples.Count == 0 || Time.time < next)
        {
            return;
        }
        next = Time.time + Look;
        temples.RemoveAll(t => t == null);
        bool on = On && MapHandler.ExistsAndInitialized && PhotonNetwork.InRoom;
        Show(on);
        // The climb gets its name a few seconds after the map is ready; the places are kept under that name.
        if (!on || Net.RunKey == null)
        {
            return;
        }
        if (ReadRoom())
        {
            // Traps were taken away: their numbers are free from the next frame on.
            return;
        }
        if (PhotonNetwork.IsMasterClient)
        {
            int before = known.Count;
            foreach (Transform temple in temples.ToArray())
            {
                if (IsDue(temple) && !known.Any(r => Nearest(r.at) == temple))
                {
                    Place(temple);
                }
            }
            if (known.Count > before)
            {
                read = Text(known);
                Net.SetRoom(RoomKey, read);
            }
        }
        foreach (Record record in known)
        {
            if (Built.ContainsKey(record.view))
            {
                continue;
            }
            Transform temple = Nearest(record.at);
            if (temple != null && temple.gameObject.activeInHierarchy)
            {
                Built[record.view] = Build(temple, record);
            }
        }
    }

    /// <summary>The traps are there while the rule is on.</summary>
    private static void Show(bool on)
    {
        foreach (Transform temple in temples)
        {
            Transform holder = temple.Find(HolderName);
            if (holder == null || holder.gameObject.activeSelf == on)
            {
                continue;
            }
            holder.gameObject.SetActive(on);
            foreach (ArrowShooter trap in holder.GetComponentsInChildren<ArrowShooter>(true))
            {
                // One put away while it reloaded would wait for ever.
                trap.reloading = false;
            }
        }
    }

    private static Transform Nearest(Vector3 at) => temples.Where(t => t != null).OrderBy(t => (t.position - at).sqrMagnitude).FirstOrDefault();

    /// <summary>The temple has stood for a moment (its walls are there from the start of the climb, unlike the Citadel's parts).</summary>
    private static bool IsDue(Transform temple)
    {
        if (!temple.gameObject.activeInHierarchy)
        {
            due.Remove(temple);
            return false;
        }
        if (!due.TryGetValue(temple, out float at))
        {
            due[temple] = Time.time + Settle;
            return false;
        }
        return Time.time >= at;
    }

    internal struct Corridor
    {
        /// <summary>The temple's walls, floor and ceiling (what else stands there is rubble).</summary>
        internal Transform model;
        /// <summary>On the floor, in the middle, at the campfire's end; and the way to the great hall.</summary>
        internal Vector3 start;
        internal Vector3 along;
        internal float length;
        internal float height;
        /// <summary>The Citadel's bricks and slabs in it, as far as they still sleep.</summary>
        internal List<Collider> rubble;
    }

    /// <summary>The corridor as it stands on this map: from its middle both ways for as long as both walls are close.</summary>
    internal static bool Measure(Transform temple, out Corridor corridor)
    {
        corridor = default;
        Transform model = temple.Find(ModelName);
        if (model == null || !model.gameObject.activeInHierarchy)
        {
            return false;
        }
        Vector3 along = temple.forward;
        Vector3 side = temple.right;
        Vector3 chest = model.position - along * HallToCorridor + Vector3.up;
        bool Narrow(float at) => Temple(model, chest + along * at, side, HalfWidest, out _) && Temple(model, chest + along * at, -side, HalfWidest, out _);
        if (!Narrow(0f) || !Temple(model, chest, Vector3.down, 5f, out RaycastHit floor) || !Temple(model, chest, Vector3.up, 60f, out RaycastHit ceiling))
        {
            return false;
        }
        const float Step = 0.25f;
        const float Farthest = 60f;
        float from = 0f, to = 0f;
        while (from > -Farthest && Narrow(from - Step))
        {
            from -= Step;
        }
        while (to < Farthest && Narrow(to + Step))
        {
            to += Step;
        }
        corridor.model = model;
        corridor.start = floor.point + along * from;
        corridor.along = along;
        corridor.length = to - from;
        corridor.height = ceiling.point.y - floor.point.y;
        corridor.rubble = Rubble(temple, corridor);
        return corridor.length >= Count * 2f * HalfWide * 1.5f && corridor.height * Reaching - HalfTall > ScoutTall + OffHead;
    }

    /// <summary>
    /// What the map strews about that may reach into the corridor. The Citadel's parts are put away until the last campfire is
    /// lit: they are looked up, for nothing of them can be felt yet.
    /// </summary>
    private static List<Collider> Rubble(Transform temple, Corridor corridor)
    {
        Transform citadel = temple.parent != null ? temple.parent.Find(CitadelName) : null;
        if (citadel == null)
        {
            return new List<Collider>();
        }
        Vector3 middle = corridor.start + corridor.along * corridor.length / 2f + Vector3.up * corridor.height / 2f;
        Vector3 side = Vector3.Cross(Vector3.up, corridor.along);
        return citadel.GetComponentsInChildren<Collider>(true).Where(solid =>
        {
            if (solid.isTrigger || !solid.enabled || solid.gameObject.activeInHierarchy)
            {
                return false;
            }
            Bounds shape = solid switch
            {
                MeshCollider mesh when mesh.sharedMesh != null => mesh.sharedMesh.bounds,
                BoxCollider box => new Bounds(box.center, box.size),
                SphereCollider ball => new Bounds(ball.center, Vector3.one * ball.radius * 2f),
                CapsuleCollider capsule => new Bounds(capsule.center, Vector3.one * Mathf.Max(capsule.height, capsule.radius * 2f)),
                _ => default,
            };
            Vector3 off = solid.transform.TransformPoint(shape.center) - middle;
            float reach = Vector3.Scale(shape.extents, solid.transform.lossyScale).magnitude;
            return Mathf.Abs(Vector3.Dot(off, corridor.along)) <= corridor.length / 2f + reach && Mathf.Abs(Vector3.Dot(off, side)) <= HalfWidest + reach && Mathf.Abs(off.y) <= corridor.height / 2f + reach
                // The game's own mark that nothing be put there, a big ball over the corridor's end: gone as soon as the Citadel wakes.
                && solid.GetComponent<Peak.SpawnZone>() == null;
        }).ToList();
    }

    /// <summary>
    /// The sleeping rubble's shapes, awake where it will lie, so that it can be felt like the walls. Only for the moment it takes
    /// to pick the places: nobody ever meets them.
    /// </summary>
    private static GameObject StandIns(Corridor corridor)
    {
        GameObject all = new GameObject("UltimateAscent Rubble");
        int layer = LayerMask.NameToLayer("Map");
        foreach (Collider solid in corridor.rubble)
        {
            if (solid == null)
            {
                continue;
            }
            GameObject one = new GameObject(solid.name) { layer = layer };
            one.transform.SetParent(all.transform, false);
            one.transform.SetPositionAndRotation(solid.transform.position, solid.transform.rotation);
            one.transform.localScale = solid.transform.lossyScale;
            switch (solid)
            {
                case MeshCollider mesh when mesh.sharedMesh != null:
                    MeshCollider shape = one.AddComponent<MeshCollider>();
                    shape.cookingOptions = mesh.cookingOptions;
                    shape.convex = mesh.convex;
                    shape.sharedMesh = mesh.sharedMesh;
                    break;
                case BoxCollider box:
                    BoxCollider cuboid = one.AddComponent<BoxCollider>();
                    cuboid.center = box.center;
                    cuboid.size = box.size;
                    break;
                case SphereCollider ball:
                    SphereCollider sphere = one.AddComponent<SphereCollider>();
                    sphere.center = ball.center;
                    sphere.radius = ball.radius;
                    break;
                case CapsuleCollider capsule:
                    CapsuleCollider pill = one.AddComponent<CapsuleCollider>();
                    pill.center = capsule.center;
                    pill.radius = capsule.radius;
                    pill.height = capsule.height;
                    pill.direction = capsule.direction;
                    break;
            }
        }
        Physics.SyncTransforms();
        return all;
    }

    /// <summary>How high one walks at that spot: on the floor, or on a slab lying on it.</summary>
    private static float Ground(Corridor corridor, float along)
    {
        const float Highest = 2f;
        Vector3 above = corridor.start + corridor.along * along + Vector3.up * Highest;
        return Physics.Raycast(above, Vector3.down, out RaycastHit hit, Highest + 0.5f, HelperFunctions.terrainMapMask, QueryTriggerInteraction.Ignore) ? Mathf.Max(0f, hit.point.y - corridor.start.y) : 0f;
    }

    /// <summary>The nearest of the temple's own walls, floors or ceilings that way (looking through rubble).</summary>
    private static bool Temple(Transform model, Vector3 from, Vector3 way, float far, out RaycastHit nearest)
    {
        nearest = default;
        bool found = false;
        foreach (RaycastHit hit in Physics.RaycastAll(from, way, far, HelperFunctions.terrainMapMask, QueryTriggerInteraction.Ignore))
        {
            if (hit.collider.transform.IsChildOf(model) && (!found || hit.distance < nearest.distance))
            {
                nearest = hit;
                found = true;
            }
        }
        return found;
    }

    private static List<int> Shuffled() => Enumerable.Range(0, Count).OrderBy(_ => Random.value).ToList();

    /// <summary>
    /// The places: the corridor's length cut into as many equal parts as there are traps, one in each, shared out evenly between
    /// the walls. So are the heights over a scout's head and those below it, each for its share of the traps. Which height goes
    /// where is random. Heights count from where one walks.
    /// </summary>
    internal static List<Record> Choose(Corridor corridor)
    {
        GameObject rubble = StandIns(corridor);
        try
        {
            return Deal(corridor);
        }
        finally
        {
            Object.DestroyImmediate(rubble);
        }
    }

    private static List<Record> Deal(Corridor corridor)
    {
        const int Spots = 40, Anywhere = 200;
        float stretch = corridor.length / Count;
        float lowest = HalfTall + OffFloor;
        float highest = corridor.height * Reaching - HalfTall;
        // (35% of thirteen are four and a half: four or five of them, 35% over the climbs.)
        int over = Mathf.FloorToInt(Count * OverHead + Random.value);
        List<int> heights = Shuffled();
        List<int> walls = Shuffled();
        // Which wall gets the odd one.
        bool swapped = Random.value < 0.5f;
        float Up(int height, float ground) => height < over
            ? Mathf.Lerp(ground + ScoutTall + OffHead, highest, (height + Random.value) / over)
            : ground + Mathf.Lerp(lowest, ScoutTall - OffHead, (height - over + Random.value) / (Count - over));
        bool Try(int part, int height, bool right, bool clear, out Record place)
        {
            float along = part * stretch + Random.Range(HalfWide, stretch - HalfWide);
            return Fits(corridor, along, Up(height, Ground(corridor, along)), right, clear, out place);
        }
        bool Room(int part, int height, out Record place)
        {
            place = default;
            for (int spot = 0; spot < Spots; spot++)
            {
                if (Try(part, height, (walls[part] % 2 == 0) ^ swapped, true, out place))
                {
                    return true;
                }
            }
            return false;
        }

        Record?[] places = new Record?[Count];
        for (int i = 0; i < Count; i++)
        {
            places[i] = Room(i, heights[i], out Record place) ? place : (Record?)null;
        }
        // Rubble in the way of that height there: swapped with another's.
        for (int i = 0; i < Count; i++)
        {
            foreach (int other in places[i] == null ? Shuffled() : new List<int>())
            {
                if (places[other] != null && Room(i, heights[other], out Record mine) && Room(other, heights[i], out Record theirs))
                {
                    (heights[i], heights[other]) = (heights[other], heights[i]);
                    places[i] = mine;
                    places[other] = theirs;
                    break;
                }
            }
        }
        // More rubble than that: wherever there is room in its stretch, and at the last over the rubble.
        for (int i = 0; i < Count; i++)
        {
            for (int attempt = 0; attempt <= Anywhere && places[i] == null; attempt++)
            {
                if (Try(i, Random.Range(0, Count), Random.value < 0.5f, attempt < Anywhere, out Record place))
                {
                    places[i] = place;
                }
            }
        }
        return places.Where(p => p != null).Select(p => p.Value).ToList();
    }

    /// <summary>A place on the wall: the wall flat behind it, no rubble (or other trap) over it, and its line free up to the wall across.</summary>
    private static bool Fits(Corridor corridor, float along, float up, bool right, bool clear, out Record place)
    {
        place = default;
        Vector3 side = Vector3.Cross(Vector3.up, corridor.along) * (right ? 1f : -1f);
        if (!Temple(corridor.model, corridor.start + corridor.along * along + Vector3.up * up, side, HalfWidest, out RaycastHit wall) || Vector3.Dot(wall.normal, -side) < 0.95f)
        {
            return false;
        }
        place.at = wall.point;
        place.way = wall.normal;
        if (!clear)
        {
            return true;
        }
        // Nothing over the trap, and nothing along its line up to the wall across.
        return !Physics.CheckBox(wall.point + wall.normal * (OffWall + Deep) / 2f, new Vector3(HalfWide, HalfTall, (Deep - OffWall) / 2f), Quaternion.LookRotation(wall.normal), HelperFunctions.terrainMapMask, QueryTriggerInteraction.Ignore)
            && Physics.Raycast(wall.point + wall.normal * OffWall, wall.normal, out RaycastHit across, HalfWidest * 2f, HelperFunctions.terrainMapMask, QueryTriggerInteraction.Ignore)
            && across.collider.transform.IsChildOf(corridor.model);
    }

    /// <summary>The host's choice for a temple.</summary>
    private static void Place(Transform temple)
    {
        due[temple] = Time.time + TryAgain;
        Physics.SyncTransforms();
        if (!Measure(temple, out Corridor corridor))
        {
            Plugin.Debug("Citadel corridor: no corridor to be found in this temple; no traps there.");
            return;
        }
        List<Record> places = Choose(corridor);
        List<int> numbers = FreeNumbers(places.Count);
        if (places.Count == 0 || numbers.Count < places.Count)
        {
            Plugin.Debug($"Citadel corridor: {places.Count} places and {numbers.Count} free numbers; no traps there.");
            return;
        }
        for (int i = 0; i < places.Count; i++)
        {
            Record place = places[i];
            place.view = numbers[i];
            known.Add(place);
        }
        Plugin.Log.LogInfo($"Citadel corridor: {places.Count} arrow traps over its {corridor.length:F0} m, {places.Min(r => r.at.y) - corridor.start.y:F1}-{places.Max(r => r.at.y) - corridor.start.y:F1} m up of its {corridor.height:F1} m.");
    }

    /// <summary>
    /// Network numbers for the traps, from the top of the room's range down: the game gives out numbers from the bottom up
    /// and never comes near these.
    /// </summary>
    private static List<int> FreeNumbers(int count)
    {
        // (Those of another temple picked just now are not standing yet.)
        HashSet<int> taken = new HashSet<int>(known.Select(r => r.view));
        foreach (PhotonView view in Resources.FindObjectsOfTypeAll<PhotonView>())
        {
            taken.Add(view.ViewID);
            taken.Add(view.sceneViewId);
        }
        List<int> free = new List<int>();
        for (int number = PhotonNetwork.MAX_VIEW_IDS - 1; number > 0 && free.Count < count; number--)
        {
            if (!taken.Contains(number) && PhotonNetwork.GetPhotonView(number) == null)
            {
                free.Add(number);
            }
        }
        return free;
    }

    /// <summary>
    /// A trap in its place: a copy of the temple's own one. It is made asleep and wakes only where it belongs and with its own
    /// number (a trap remembers where it woke, and a copy waking with the number of the one it was made from would push that
    /// one out of the game).
    /// </summary>
    private static ArrowShooter Build(Transform temple, Record record)
    {
        ArrowShooter model = Model(temple);
        if (model == null || PhotonNetwork.GetPhotonView(record.view) != null)
        {
            Plugin.Log.LogWarning($"Citadel corridor: a trap could not be put up ({(model == null ? "no trap to copy" : $"number {record.view} is taken")}).");
            return null;
        }
        Transform holder = Holder(temple);
        GameObject asleep = new GameObject("UltimateAscent Asleep");
        asleep.SetActive(false);
        GameObject copy = Object.Instantiate(model.gameObject, asleep.transform);
        copy.name = "UltimateAscent Corridor Arrow Shooter";
        // Arrows stuck in the wall across hang on the trap that shot them.
        foreach (Transform arrow in copy.transform.Cast<Transform>().Where(t => t.name.EndsWith("(Clone)")).ToList())
        {
            Object.DestroyImmediate(arrow.gameObject);
        }
        ArrowShooter trap = copy.GetComponent<ArrowShooter>();
        PhotonView view = copy.GetComponent<PhotonView>();
        view.sceneViewId = 0;
        view.ViewID = record.view;
        if (PhotonNetwork.GetPhotonView(record.view) != view)
        {
            Plugin.Log.LogWarning($"Citadel corridor: a trap did not get its number ({record.view}).");
            Object.Destroy(asleep);
            return null;
        }
        // Its back to the wall, its muzzle the other way (the muzzle is turned against the trap itself).
        Quaternion muzzle = Quaternion.Inverse(model.transform.rotation) * model.shooter.rotation;
        copy.transform.SetPositionAndRotation(record.at, Quaternion.LookRotation(record.way) * Quaternion.Inverse(muzzle));
        copy.transform.localScale = model.transform.lossyScale;
        // The one it was made from may be resting (nobody near it).
        trap.enabled = true;
        trap.lineRenderer.enabled = true;
        copy.SetActive(true);
        copy.transform.SetParent(holder, true);
        Object.Destroy(asleep);
        return trap;
    }

    /// <summary>The trap to copy: the one in the campfire's room, else any other of this temple's or its Citadel's.</summary>
    private static ArrowShooter Model(Transform temple)
    {
        bool Own(ArrowShooter trap) => trap.shooter != null && trap.lineRenderer != null && trap.GetComponent<PhotonView>() != null && trap.transform.parent.name != HolderName;
        ArrowShooter model = temple.GetComponentsInChildren<ArrowShooter>(true).FirstOrDefault(Own);
        Transform citadel = model == null && temple.parent != null ? temple.parent.Find(CitadelName) : null;
        return model != null || citadel == null ? model : citadel.GetComponentsInChildren<ArrowShooter>(true).FirstOrDefault(Own);
    }

    /// <summary>The traps stand in the temple, so they show and hide with it.</summary>
    private static Transform Holder(Transform temple)
    {
        Transform holder = temple.Find(HolderName);
        if (holder == null)
        {
            holder = new GameObject(HolderName).transform;
            holder.SetParent(temple, false);
        }
        return holder;
    }

    // The room property: "run|scene", then one "number,x,y,z,wayx,wayy,wayz" per trap.

    private static string RunTag => Net.RunKey + "|" + UnityEngine.SceneManagement.SceneManager.GetActiveScene().name;

    private static string Text(List<Record> records)
    {
        StringBuilder text = new StringBuilder(RunTag);
        foreach (Record r in records)
        {
            text.Append(';').Append(r.view.ToString(CultureInfo.InvariantCulture));
            foreach (float part in new[] { r.at.x, r.at.y, r.at.z, r.way.x, r.way.y, r.way.z })
            {
                text.Append(',').Append(part.ToString("R", CultureInfo.InvariantCulture));
            }
        }
        return text.ToString();
    }

    /// <summary>
    /// The room's places are the ones that count: a trap it no longer names, or names elsewhere, goes (true then). The host's
    /// own are what the room will have as soon as it hears of them.
    /// </summary>
    private static bool ReadRoom()
    {
        if (!(Net.GetRoom(RoomKey) is string value) || value == read || (PhotonNetwork.IsMasterClient && known.Count > 0))
        {
            return false;
        }
        string[] parts = value.Split(';');
        if (parts[0] != RunTag)
        {
            return false;
        }
        read = value;
        known.Clear();
        foreach (string part in parts.Skip(1))
        {
            string[] f = part.Split(',');
            if (f.Length != 7)
            {
                continue;
            }
            float N(int k) => float.Parse(f[k], CultureInfo.InvariantCulture);
            known.Add(new Record { view = int.Parse(f[0], CultureInfo.InvariantCulture), at = new Vector3(N(1), N(2), N(3)), way = new Vector3(N(4), N(5), N(6)) });
        }
        bool gone = false;
        foreach (int number in Built.Keys.ToList())
        {
            ArrowShooter trap = Built[number];
            if (known.Any(r => r.view == number && (trap == null || (trap.transform.position - r.at).sqrMagnitude < 0.0001f)))
            {
                continue;
            }
            if (trap != null)
            {
                Object.Destroy(trap.gameObject);
                gone = true;
            }
            Built.Remove(number);
        }
        return gone;
    }
}
