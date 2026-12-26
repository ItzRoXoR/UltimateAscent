using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using UnityEngine;
using UnityEngine.Rendering;
using Object = UnityEngine.Object;

namespace UltimateAscent.Features;

/// <summary>
/// The arrows of the rain in the Citadel (<see cref="ArrowRain"/>) as things to be seen: the traps' own arrow, hundreds in the
/// air at once and thousands stuck in the ground. An object for each, as the game makes for its traps, would be far too many to
/// draw, and the arrow's shading cannot draw many in one go (the game was built without that kind of it). So the arrows in the
/// air come out of quivers: one skinned model of 128 arrows each, every arrow hanging on a bone of its own, and the bones are all
/// that has to be moved. Once all of a quiver's arrows are down, they are copied as they stand into one plain model, which needs
/// no more work, and the quiver is free for the next ones.
/// <para>A trap's arrows stay where they hit for good. These all go as soon as the rain is over (the user, 2026-12-25: "any arrows
/// that didn't hit players should disappear to avoid impacting performance"), those that came first first.</para>
/// </summary>
internal static class RainArrows
{
    internal const int InQuiver = 128;

    /// <summary>So many quivers are made ahead, one a frame: what a whole rain has in the air at its height. More come as they are needed.</summary>
    private const int MadeAhead = 24;

    /// <summary>A quiver that is not full waits this long for more arrows.</summary>
    private const float WaitsForMore = 1f;

    /// <summary>Once the rain is over, its arrows are gone within this long.</summary>
    internal const float GoWithin = 1.5f;

    internal enum State : byte
    {
        None,

        /// <summary>Still to set off, or in the air.</summary>
        Flying,
        Stuck,
        Gone
    }

    internal struct Arrow
    {
        internal Vector3 from;
        internal Quaternion turn;

        /// <summary>When it sets off (game time), how far it falls until it sticks or is out of sight, and how far it has come.</summary>
        internal float sets;
        internal float down;
        internal float fallen;

        /// <summary>There is ground for it to stick in.</summary>
        internal bool lands;
        internal bool shown;
        internal State state;
    }

    internal sealed class Quiver
    {
        internal GameObject all;
        internal SkinnedMeshRenderer look;
        internal Transform[] bones;
        internal readonly Arrow[] arrows = new Arrow[InQuiver];

        /// <summary>What moves and will be hit by an arrow (rare).</summary>
        internal readonly Transform[] on = new Transform[InQuiver];
        internal Vector3 middle;
        internal int used;

        /// <summary>How many of them are still to set off or in the air, and when the last one was put in.</summary>
        internal int flying;
        internal float filled;
        internal Task<Corner[]> copying;
    }

    /// <summary>What a quiver's arrows have become: one plain model of all that stick somewhere.</summary>
    private sealed class Bundle
    {
        internal GameObject all;
        internal Mesh mesh;
        internal int arrows;
    }

    /// <summary>An arrow in something that moves goes along with it.</summary>
    private struct Rider
    {
        internal Transform on;
        internal Item item;
        internal Vector3 at;
        internal Quaternion turn;
        internal bool there;
    }

    /// <summary>A corner of the plain models: small, for there are many (<see cref="Layout"/>).</summary>
    [StructLayout(LayoutKind.Sequential)]
    internal struct Corner
    {
        internal Vector3 at;
        internal uint normal;
        internal uint tangent;
        internal uint colour;
        internal uint colourRest;
        internal uint picture;
    }

    private static readonly VertexAttributeDescriptor[] Layout =
    {
        new VertexAttributeDescriptor(VertexAttribute.Position, VertexAttributeFormat.Float32, 3),
        new VertexAttributeDescriptor(VertexAttribute.Normal, VertexAttributeFormat.SNorm8, 4),
        new VertexAttributeDescriptor(VertexAttribute.Tangent, VertexAttributeFormat.SNorm8, 4),
        new VertexAttributeDescriptor(VertexAttribute.Color, VertexAttributeFormat.Float16, 4),
        new VertexAttributeDescriptor(VertexAttribute.TexCoord0, VertexAttributeFormat.Float16, 2),
    };

    private const MeshUpdateFlags Quietly = MeshUpdateFlags.DontRecalculateBounds | MeshUpdateFlags.DontValidateIndices;

    /// <summary>The game's arrow as its model is made: its corners (as the arrow flies along z), and the faces of each of its materials.</summary>
    private sealed class Shape
    {
        internal Vector3[] at;
        internal Vector3[] normal;
        internal Vector4[] tangent;
        internal Color[] colour;
        internal Vector2[] picture;
        internal int[][] faces;
        internal int Corners => at.Length;
    }

    private static Shape shape;
    private static bool reading;

    /// <summary>The arrow's shape could not be had: there is no rain for this player then (nobody shall be hit by what cannot be seen).</summary>
    internal static bool Failed { get; private set; }

    private static GameObject root;
    private static Mesh quiverMesh;
    private static ushort[] bundleFaces;
    private static SubMeshDescriptor[] bundleParts;
    private static MeshRenderer pattern;

    private static readonly List<Quiver> free = new List<Quiver>();

    /// <summary>The quivers with arrows in the air or being copied, and the bundles that lie about.</summary>
    internal static readonly List<Quiver> Out = new List<Quiver>();
    private static readonly List<Bundle> bundles = new List<Bundle>();
    private static readonly Stack<Bundle> spareBundles = new Stack<Bundle>();
    private static readonly Stack<Corner[]> spareCorners = new Stack<Corner[]>();
    private static Quiver open;

    private static Quiver riding;
    private static readonly Rider[] riders = new Rider[InQuiver];
    private static int nextRider;
    private static int ridersThere;

    /// <summary>It rains now. While it does not, whatever arrows are left go (since when, and how many models there were then).</summary>
    internal static bool Raining;
    private static float over = float.NaN;
    private static int had;

    /// <summary>For the tests: whether the arrows that are down are copied into plain models.</summary>
    internal static bool Copying = true;

    /// <summary>All is made: arrows can be let go.</summary>
    internal static bool Ready => root != null && !Failed && free.Count + Out.Count >= MadeAhead;

    /// <summary>For the tests: how many arrows lie about, and in how many models; the quivers made.</summary>
    internal static int Lying => bundles.Sum(b => b.arrows) + Out.Sum(q => q.arrows.Count(a => a.state == State.Stuck));
    internal static int Bundles => bundles.Count;
    internal static int Quivers => free.Count + Out.Count;
    internal static int Riding => ridersThere;

    internal static void Reset()
    {
        if (root != null)
        {
            Object.Destroy(root);
        }
        foreach (Bundle bundle in bundles.Concat(spareBundles))
        {
            Object.Destroy(bundle.mesh);
        }
        root = null;
        pattern = null;
        riding = null;
        open = null;
        free.Clear();
        Out.Clear();
        bundles.Clear();
        spareBundles.Clear();
        Array.Clear(riders, 0, riders.Length);
        ridersThere = 0;
        nextRider = 0;
        Raining = false;
        over = float.NaN;
    }

    /// <summary>Gets the quivers ready, a step a frame. <paramref name="arrow"/> is what the game's traps shoot.</summary>
    internal static void Prepare(GameObject arrow)
    {
        if (Failed || arrow == null || Ready)
        {
            return;
        }
        if (shape == null)
        {
            if (!reading)
            {
                reading = true;
                try
                {
                    Read(arrow);
                }
                catch (Exception ex)
                {
                    GiveUp(ex.ToString());
                }
            }
            return;
        }
        if (root == null)
        {
            // (Nothing is left of the last climb's, should its scene have gone without a word.)
            Reset();
            pattern = arrow.GetComponentInChildren<MeshRenderer>(true);
            if (quiverMesh == null)
            {
                quiverMesh = MakeQuiverMesh();
                return;
            }
            if (bundleFaces == null)
            {
                MakeBundleFaces();
                return;
            }
            root = new GameObject("UltimateAscent Arrow Rain");
            riding = MakeQuiver();
            return;
        }
        free.Add(MakeQuiver());
    }

    private static void GiveUp(string why)
    {
        Failed = true;
        Plugin.Log.LogWarning($"There is no rain of arrows in the Citadel for you: the game's arrow could not be read ({why}).");
    }

    // ---- The arrow's shape ----

    /// <summary>
    /// The game keeps no copy of the arrow's shape that could be read: it is fetched back from the graphics card, which takes a few
    /// frames and holds nothing up.
    /// </summary>
    private static void Read(GameObject arrow)
    {
        MeshRenderer look = arrow.GetComponentInChildren<MeshRenderer>(true);
        Mesh mesh = look.GetComponent<MeshFilter>().sharedMesh;
        Matrix4x4 own = arrow.transform.worldToLocalMatrix * look.transform.localToWorldMatrix;
        int corners = mesh.vertexCount;
        VertexAttributeDescriptor[] attributes = mesh.GetVertexAttributes();
        int[] offsets = attributes.Select(a => mesh.GetVertexAttributeOffset(a.attribute)).ToArray();
        SubMeshDescriptor[] parts = Enumerable.Range(0, mesh.subMeshCount).Select(mesh.GetSubMesh).ToArray();
        int streams = mesh.vertexBufferCount;
        int[] strides = Enumerable.Range(0, streams).Select(mesh.GetVertexBufferStride).ToArray();
        bool wide = mesh.indexFormat == IndexFormat.UInt32;
        byte[][] raw = new byte[streams + 1][];
        int waiting = raw.Length;
        for (int i = 0; i < raw.Length; i++)
        {
            int which = i;
            GraphicsBuffer buffer = which < streams ? mesh.GetVertexBuffer(which) : mesh.GetIndexBuffer();
            void Got(byte[] bytes)
            {
                try
                {
                    if (bytes == null)
                    {
                        // At once, then, if it has to be.
                        bytes = new byte[buffer.count * buffer.stride];
                        buffer.GetData(bytes);
                    }
                    raw[which] = bytes;
                    if (--waiting == 0 && !Failed)
                    {
                        shape = Understand(own, corners, attributes, offsets, strides, parts, raw, wide);
                    }
                }
                catch (Exception ex)
                {
                    GiveUp(ex.ToString());
                }
                finally
                {
                    buffer.Dispose();
                }
            }
            if (SystemInfo.supportsAsyncGPUReadback)
            {
                AsyncGPUReadback.Request(buffer, answer => Got(answer.hasError ? null : answer.GetData<byte>().ToArray()));
            }
            else
            {
                Got(null);
            }
        }
    }

    private static Shape Understand(Matrix4x4 own, int corners, VertexAttributeDescriptor[] attributes, int[] offsets, int[] strides, SubMeshDescriptor[] parts, byte[][] raw, bool wide)
    {
        Shape read = new Shape
        {
            at = new Vector3[corners],
            normal = new Vector3[corners],
            tangent = new Vector4[corners],
            colour = Enumerable.Repeat(Color.white, corners).ToArray(),
            picture = new Vector2[corners],
        };
        for (int a = 0; a < attributes.Length; a++)
        {
            VertexAttributeDescriptor attribute = attributes[a];
            byte[] bytes = raw[attribute.stream];
            for (int i = 0; i < corners; i++)
            {
                Vector4 value = Value(bytes, i * strides[attribute.stream] + offsets[a], attribute.format, attribute.dimension);
                switch (attribute.attribute)
                {
                    case VertexAttribute.Position:
                        read.at[i] = own.MultiplyPoint3x4(value);
                        break;
                    case VertexAttribute.Normal:
                        read.normal[i] = own.MultiplyVector(value).normalized;
                        break;
                    case VertexAttribute.Tangent:
                        Vector3 along = own.MultiplyVector(value).normalized;
                        read.tangent[i] = new Vector4(along.x, along.y, along.z, value.w);
                        break;
                    case VertexAttribute.Color:
                        read.colour[i] = value;
                        break;
                    case VertexAttribute.TexCoord0:
                        read.picture[i] = value;
                        break;
                }
            }
        }
        byte[] faces = raw[raw.Length - 1];
        read.faces = parts.Select(part =>
        {
            int[] points = new int[part.indexCount];
            for (int i = 0; i < points.Length; i++)
            {
                int at = part.indexStart + i;
                points[i] = part.baseVertex + (wide ? BitConverter.ToInt32(faces, at * 4) : BitConverter.ToUInt16(faces, at * 2));
            }
            return points;
        }).ToArray();
        Bounds size = new Bounds(read.at[0], Vector3.zero);
        foreach (Vector3 corner in read.at)
        {
            size.Encapsulate(corner);
        }
        // An arrow is long and thin, and flies along z: anything else is not what it was taken for.
        if (!(size.size.z > 0.5f && size.size.z < 5f && size.size.x < 1f && size.size.y < 1f) || read.faces.Any(part => part.Any(i => i < 0 || i >= corners)))
        {
            throw new InvalidOperationException($"it makes no sense, {size.size:F2} m");
        }
        if (corners * InQuiver > ushort.MaxValue)
        {
            throw new InvalidOperationException($"it has {corners} corners, too many");
        }
        return read;
    }

    private static Vector4 Value(byte[] raw, int at, VertexAttributeFormat format, int dimension)
    {
        Vector4 value = new Vector4(0f, 0f, 0f, 1f);
        for (int i = 0; i < dimension; i++)
        {
            value[i] = format switch
            {
                VertexAttributeFormat.Float32 => BitConverter.ToSingle(raw, at + i * 4),
                VertexAttributeFormat.Float16 => Mathf.HalfToFloat(BitConverter.ToUInt16(raw, at + i * 2)),
                VertexAttributeFormat.UNorm8 => raw[at + i] / 255f,
                VertexAttributeFormat.SNorm8 => Mathf.Max((sbyte)raw[at + i] / 127f, -1f),
                VertexAttributeFormat.UNorm16 => BitConverter.ToUInt16(raw, at + i * 2) / 65535f,
                VertexAttributeFormat.SNorm16 => Mathf.Max(BitConverter.ToInt16(raw, at + i * 2) / 32767f, -1f),
                _ => throw new NotSupportedException($"a {format} in its shape"),
            };
        }
        return value;
    }

    // ---- The models ----

    private static T[] Repeated<T>(T[] one)
    {
        T[] all = new T[one.Length * InQuiver];
        for (int i = 0; i < InQuiver; i++)
        {
            Array.Copy(one, 0, all, i * one.Length, one.Length);
        }
        return all;
    }

    private static int[] RepeatedFaces(int[] one)
    {
        int[] all = new int[one.Length * InQuiver];
        for (int i = 0; i < all.Length; i++)
        {
            all[i] = one[i % one.Length] + i / one.Length * shape.Corners;
        }
        return all;
    }

    private static Mesh MakeQuiverMesh()
    {
        Mesh mesh = new Mesh { name = "UltimateAscent Quiver", hideFlags = HideFlags.DontUnloadUnusedAsset };
        mesh.vertices = Repeated(shape.at);
        mesh.normals = Repeated(shape.normal);
        mesh.tangents = Repeated(shape.tangent);
        mesh.colors = Repeated(shape.colour);
        mesh.uv = Repeated(shape.picture);
        BoneWeight[] hangs = new BoneWeight[shape.Corners * InQuiver];
        for (int i = 0; i < hangs.Length; i++)
        {
            hangs[i] = new BoneWeight { boneIndex0 = i / shape.Corners, weight0 = 1f };
        }
        mesh.boneWeights = hangs;
        mesh.bindposes = Enumerable.Repeat(Matrix4x4.identity, InQuiver).ToArray();
        mesh.subMeshCount = shape.faces.Length;
        for (int part = 0; part < shape.faces.Length; part++)
        {
            mesh.SetTriangles(RepeatedFaces(shape.faces[part]), part, false);
        }
        mesh.bounds = Around;
        return mesh;
    }

    /// <summary>A quiver's arrows can be this far from its middle: it is always drawn, for they are all round the scout anyway.</summary>
    private static readonly Bounds Around = new Bounds(Vector3.zero, new Vector3(160f, 200f, 160f));

    private static void MakeBundleFaces()
    {
        bundleFaces = new ushort[shape.faces.Sum(part => part.Length) * InQuiver];
        bundleParts = new SubMeshDescriptor[shape.faces.Length];
        for (int part = 0, at = 0; part < bundleParts.Length; part++)
        {
            int[] faces = RepeatedFaces(shape.faces[part]);
            bundleParts[part] = new SubMeshDescriptor(at, faces.Length) { firstVertex = 0, vertexCount = shape.Corners * InQuiver, bounds = Around };
            foreach (int face in faces)
            {
                bundleFaces[at++] = (ushort)face;
            }
        }
    }

    private static void Dress(Renderer look)
    {
        look.sharedMaterials = pattern.sharedMaterials;
        look.gameObject.layer = pattern.gameObject.layer;
        look.renderingLayerMask = pattern.renderingLayerMask;
        look.lightProbeUsage = pattern.lightProbeUsage;
        look.reflectionProbeUsage = pattern.reflectionProbeUsage;
        look.receiveShadows = pattern.receiveShadows;
        look.shadowCastingMode = ShadowCastingMode.Off;
        look.motionVectorGenerationMode = MotionVectorGenerationMode.Camera;
    }

    private static Quiver MakeQuiver()
    {
        Quiver quiver = new Quiver();
        if (riding == null)
        {
            quiver.all = new GameObject("Quiver");
            quiver.all.SetActive(false);
            quiver.all.transform.SetParent(root.transform, false);
            quiver.bones = new Transform[InQuiver];
            for (int i = 0; i < InQuiver; i++)
            {
                quiver.bones[i] = new GameObject("Arrow").transform;
                quiver.bones[i].SetParent(quiver.all.transform, false);
                quiver.bones[i].localScale = Vector3.zero;
            }
            quiver.look = quiver.all.AddComponent<SkinnedMeshRenderer>();
            Dress(quiver.look);
            quiver.look.quality = SkinQuality.Bone1;
            quiver.look.updateWhenOffscreen = false;
            quiver.look.skinnedMotionVectors = false;
            quiver.look.bones = quiver.bones;
            quiver.look.sharedMesh = quiverMesh;
            quiver.look.localBounds = Around;
            return quiver;
        }
        // The others are copies of the first, which is quicker. (It may have arrows by now.)
        quiver.all = Object.Instantiate(riding.all, root.transform, false);
        quiver.all.name = riding.all.name;
        quiver.all.SetActive(false);
        quiver.look = quiver.all.GetComponent<SkinnedMeshRenderer>();
        quiver.bones = quiver.look.bones;
        foreach (Transform bone in quiver.bones)
        {
            bone.localScale = Vector3.zero;
        }
        return quiver;
    }

    private static Bundle MakeBundle()
    {
        Bundle bundle = new Bundle { all = new GameObject("Arrows"), mesh = new Mesh { name = "UltimateAscent Arrows" } };
        bundle.all.SetActive(false);
        bundle.all.transform.SetParent(root.transform, false);
        bundle.mesh.SetVertexBufferParams(shape.Corners * InQuiver, Layout);
        bundle.mesh.SetIndexBufferParams(bundleFaces.Length, IndexFormat.UInt16);
        bundle.mesh.SetIndexBufferData(bundleFaces, 0, 0, bundleFaces.Length, Quietly);
        bundle.mesh.subMeshCount = bundleParts.Length;
        for (int part = 0; part < bundleParts.Length; part++)
        {
            bundle.mesh.SetSubMesh(part, bundleParts[part], Quietly);
        }
        bundle.mesh.bounds = Around;
        bundle.all.AddComponent<MeshFilter>().sharedMesh = bundle.mesh;
        Dress(bundle.all.AddComponent<MeshRenderer>());
        return bundle;
    }

    // ---- In the air ----

    /// <summary>
    /// An arrow for the rain: it sets off from there at that moment, turned like this, and falls this far, to what it sticks in or
    /// (<paramref name="lands"/> false) out of sight. <paramref name="on"/> is what it will hit there, if that can move.
    /// </summary>
    internal static void Launch(Vector3 from, Quaternion turn, float sets, float down, bool lands, Transform on)
    {
        if (open == null || open.used == InQuiver)
        {
            if (free.Count == 0)
            {
                free.Add(MakeQuiver());
            }
            open = free[free.Count - 1];
            free.RemoveAt(free.Count - 1);
            open.used = open.flying = 0;
            open.middle = from;
            open.all.transform.localPosition = from;
            open.all.SetActive(true);
            Out.Add(open);
        }
        int i = open.used++;
        open.arrows[i] = new Arrow { from = from, turn = turn, sets = sets, down = down, lands = lands, state = State.Flying };
        open.on[i] = on;
        open.bones[i].localRotation = turn;
        open.flying++;
        open.filled = Time.time;
    }

    /// <summary>Puts an arrow where it has come to.</summary>
    internal static void Move(Quiver quiver, int i)
    {
        ref Arrow arrow = ref quiver.arrows[i];
        Vector3 at = arrow.from - quiver.middle;
        at.y -= arrow.fallen;
        quiver.bones[i].localPosition = at;
        if (!arrow.shown)
        {
            arrow.shown = true;
            quiver.bones[i].localScale = Vector3.one;
        }
    }

    /// <summary>An arrow sticks where it is now.</summary>
    internal static void Stick(Quiver quiver, int i)
    {
        quiver.arrows[i].state = State.Stuck;
        quiver.flying--;
    }

    /// <summary>An arrow is no more (it hit a scout, or fell out of sight).</summary>
    internal static void Remove(Quiver quiver, int i)
    {
        quiver.arrows[i].state = State.Gone;
        quiver.bones[i].localScale = Vector3.zero;
        quiver.flying--;
    }

    /// <summary>An arrow sticks in something that moves, and goes with it from now on.</summary>
    internal static void Ride(Quiver quiver, int i, Transform on)
    {
        Arrow arrow = quiver.arrows[i];
        Vector3 at = arrow.from + Vector3.down * arrow.fallen;
        Remove(quiver, i);
        if (riding == null || on == null)
        {
            return;
        }
        ref Rider rider = ref riders[nextRider];
        if (!rider.there)
        {
            ridersThere++;
        }
        rider = new Rider { on = on, item = on.GetComponentInParent<Item>(), at = on.InverseTransformPoint(at), turn = Quaternion.Inverse(on.rotation) * arrow.turn, there = true };
        riding.bones[nextRider].localScale = Vector3.one;
        nextRider = (nextRider + 1) % InQuiver;
        riding.all.SetActive(true);
    }

    // ---- On the ground ----

    /// <summary>What has to be done for the arrows that are down, a little each frame.</summary>
    internal static void Tick()
    {
        if (root == null)
        {
            return;
        }
        float gone = Leave();
        GoAlong(gone);
        if (!Raining || !Copying)
        {
            return;
        }
        for (int i = Out.Count - 1; i >= 0; i--)
        {
            Quiver quiver = Out[i];
            if (quiver.flying > 0 || (quiver.used < InQuiver && Time.time - quiver.filled < WaitsForMore))
            {
                continue;
            }
            if (quiver.copying == null)
            {
                if (quiver == open)
                {
                    open = null;
                }
                if (!quiver.arrows.Take(quiver.used).Any(a => a.state == State.Stuck))
                {
                    PutAway(i);
                    continue;
                }
                Corner[] into = spareCorners.Count > 0 ? spareCorners.Pop() : new Corner[shape.Corners * InQuiver];
                Shape of = shape;
                quiver.copying = Task.Run(() => Copy(of, quiver, into));
            }
            else if (quiver.copying.IsCompleted)
            {
                if (quiver.copying.Status == TaskStatus.RanToCompletion)
                {
                    LayDown(quiver, quiver.copying.Result);
                }
                else
                {
                    Plugin.Log.LogWarning($"Some arrows of the rain could not be left lying: {quiver.copying.Exception?.GetBaseException().Message}");
                }
                PutAway(i);
                // One a frame.
                break;
            }
        }
    }

    /// <summary>The rain is over: what came down first goes first, a few models a frame. How much of the time for it has passed (0 while it rains).</summary>
    private static float Leave()
    {
        if (Raining)
        {
            over = float.NaN;
            return 0f;
        }
        if (float.IsNaN(over))
        {
            over = Time.time;
            had = bundles.Count + Out.Count;
        }
        float gone = Mathf.Clamp01((Time.time - over) / GoWithin);
        int keep = Mathf.FloorToInt(had * (1f - gone));
        while (bundles.Count + Out.Count > keep && bundles.Count > 0)
        {
            bundles[0].all.SetActive(false);
            spareBundles.Push(bundles[0]);
            bundles.RemoveAt(0);
        }
        for (int i = 0; i < Out.Count && bundles.Count + Out.Count > keep;)
        {
            // (One that is just being copied goes once that is done.)
            if (Out[i].copying != null && !Out[i].copying.IsCompleted)
            {
                i++;
                continue;
            }
            if (Out[i].copying != null && Out[i].copying.Status == TaskStatus.RanToCompletion)
            {
                spareCorners.Push(Out[i].copying.Result);
            }
            PutAway(i);
        }
        return gone;
    }

    private static void PutAway(int place)
    {
        Quiver quiver = Out[place];
        Out.RemoveAt(place);
        if (quiver == open)
        {
            open = null;
        }
        quiver.all.SetActive(false);
        for (int i = 0; i < quiver.used; i++)
        {
            quiver.bones[i].localScale = Vector3.zero;
            quiver.on[i] = null;
            quiver.arrows[i] = default;
        }
        quiver.copying = null;
        quiver.used = 0;
        free.Add(quiver);
    }

    /// <summary>The arrows of a quiver that stick somewhere, as corners of one plain model (beside the game: nothing of the engine's is touched).</summary>
    private static Corner[] Copy(Shape shape, Quiver quiver, Corner[] into)
    {
        Array.Clear(into, 0, into.Length);
        int corners = shape.Corners;
        for (int k = 0; k < quiver.used; k++)
        {
            Arrow arrow = quiver.arrows[k];
            if (arrow.state != State.Stuck)
            {
                continue;
            }
            Vector3 at = arrow.from - quiver.middle;
            at.y -= arrow.fallen;
            for (int i = 0; i < corners; i++)
            {
                Vector4 tangent = shape.tangent[i];
                Vector3 along = arrow.turn * new Vector3(tangent.x, tangent.y, tangent.z);
                Color colour = shape.colour[i];
                ref Corner corner = ref into[k * corners + i];
                corner.at = at + arrow.turn * shape.at[i];
                corner.normal = Packed(arrow.turn * shape.normal[i], 0f);
                corner.tangent = Packed(along, tangent.w);
                corner.colour = Halves(colour.r, colour.g);
                corner.colourRest = Halves(colour.b, colour.a);
                corner.picture = Halves(shape.picture[i].x, shape.picture[i].y);
            }
        }
        return into;
    }

    private static uint Packed(Vector3 way, float last) => Byte(way.x) | Byte(way.y) << 8 | Byte(way.z) << 16 | Byte(last) << 24;

    private static uint Byte(float value) => (byte)(sbyte)Math.Round(Math.Max(-1f, Math.Min(1f, value)) * 127f);

    private static uint Halves(float one, float other) => Mathf.FloatToHalf(one) | (uint)Mathf.FloatToHalf(other) << 16;

    private static void LayDown(Quiver quiver, Corner[] corners)
    {
        Bundle bundle = spareBundles.Count > 0 ? spareBundles.Pop() : MakeBundle();
        bundle.mesh.SetVertexBufferData(corners, 0, 0, corners.Length, 0, Quietly);
        spareCorners.Push(corners);
        bundle.arrows = quiver.arrows.Count(arrow => arrow.state == State.Stuck);
        bundle.all.transform.localPosition = quiver.middle;
        bundle.all.SetActive(true);
        bundles.Add(bundle);
    }

    /// <summary>The arrows in what moves follow it. One in an item that is put away or gone is gone with it, and all once the rain is over (<paramref name="gone"/>: this share of them by now).</summary>
    private static void GoAlong(float gone)
    {
        if (ridersThere == 0)
        {
            return;
        }
        for (int i = 0; i < InQuiver; i++)
        {
            ref Rider rider = ref riders[i];
            if (!rider.there)
            {
                continue;
            }
            if (rider.on == null || !rider.on.gameObject.activeInHierarchy || (rider.item != null && rider.item.itemState == ItemState.InBackpack) || i < gone * InQuiver)
            {
                rider = default;
                riding.bones[i].localScale = Vector3.zero;
                ridersThere--;
                continue;
            }
            riding.bones[i].SetPositionAndRotation(rider.on.TransformPoint(rider.at), rider.on.rotation * rider.turn);
        }
        if (ridersThere == 0)
        {
            riding.all.SetActive(false);
        }
        else
        {
            // (Its middle goes with what it holds, or it would be taken for out of view.)
            riding.look.localBounds = new Bounds(riding.all.transform.InverseTransformPoint(MainCamera.instance != null ? MainCamera.instance.transform.position : Vector3.zero), Around.size);
        }
    }
}
