using System;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using UltimateAscent.Core;
using UnityEngine;
using UnityEngine.Rendering;
using Zorro.Core;
using Object = UnityEngine.Object;

namespace UltimateAscent.Features;

/// <summary>
/// Dense fog, drawn as what it looks like from inside: a ball of clear air (cut off at a height below which there is none),
/// and beyond it a wall nothing shows through. The wall is solid, so the game's own fogs, water and particles behind it are
/// gone too; soft layers in front of the wall make things fade into it. The swirls are the rising fog's own. The Gloom's
/// upper fog (<see cref="GloomUpperFog"/>) and the fog its small spirits bring (<see cref="GloomSpirits"/>).
/// </summary>
internal sealed class DenseFog
{
    /// <summary>The soft layers in front of the wall: where each begins (as a share of the sight), how much it hides, and within what depth.</summary>
    private static readonly float[] LayerAt = { 0.80f, 0.85f, 0.89f, 0.925f, 0.96f };
    private static readonly float[] LayerHides = { 0.20f, 0.35f, 0.55f, 0.80f, 1f };
    private const float LayerDepth = 0.075f;

    /// <summary>The wall stands just behind the last layer.</summary>
    private const float WallAt = 1.03f;

    /// <summary>How fast the swirls drift around (turns a second).</summary>
    private const float Drift = 0.008f;

    /// <summary>The swirls' picture is this bright on average, to leave room for the bright ones.</summary>
    private const float SwirlLevel = 0.8f;

    /// <summary>How strongly the noise shows in the fog's colour.</summary>
    private const float SwirlContrast = 1.1f;

    private static readonly int BaseColour = Shader.PropertyToID("_BaseColor");
    private static readonly int SoftEdges = Shader.PropertyToID("_SoftParticleFadeParams");

    private static Texture2D swirls;
    private static Task<Color32[]> weaving;

    private readonly string name;
    private readonly Action draw;
    private Veil[] layers;
    private Veil wall;
    private Material layerLook;
    private Material wallLook;
    private bool failed;
    private LastInTheFrame drawer;

    /// <summary>For the tests: its parts in the drawer's list, as anything else.</summary>
    internal static bool InTheList;

    /// <summary>Its colour, as the materials take it (linear light, before the game's grading).</summary>
    internal Vector4 Tint;

    /// <summary><paramref name="draw"/> is called last in every frame once it runs: it shows the fog as it is then, or hides it.</summary>
    internal DenseFog(string name, Vector4 tint, Action draw)
    {
        this.name = name;
        this.draw = draw;
        Tint = tint;
    }

    internal bool WallShown => wall != null && wall.Shown;
    internal bool LayersShown => layers != null && layers[0].Shown;

    /// <summary>Its lowest point as drawn (for the tests).</summary>
    internal float Lowest
    {
        get
        {
            float lowest = wall != null ? wall.Lowest : float.PositiveInfinity;
            for (int i = 0; layers != null && i < layers.Length; i++)
            {
                lowest = Mathf.Min(lowest, layers[i].Lowest);
            }
            return lowest;
        }
    }

    internal void Run()
    {
        if (drawer == null)
        {
            drawer = new GameObject("UltimateAscent " + name).AddComponent<LastInTheFrame>();
            drawer.Fog = this;
        }
    }

    internal void Reset()
    {
        Clear();
        if (drawer != null)
        {
            Object.Destroy(drawer.gameObject);
        }
        failed = false;
    }

    private void Clear()
    {
        wall?.Remove();
        for (int i = 0; layers != null && i < layers.Length; i++)
        {
            layers[i].Remove();
        }
        if (wall != null)
        {
            Object.Destroy(wallLook);
            Object.Destroy(layerLook);
        }
        wall = null;
        layers = null;
    }

    /// <summary>
    /// Draws it last in the frame: by then the camera stands where it will be, and so does the sleepy fog's surface (True
    /// Final Ascent puts it at the height of its Builder's block at 30000).
    /// </summary>
    [DefaultExecutionOrder(31000)]
    private sealed class LastInTheFrame : MonoBehaviour
    {
        internal DenseFog Fog;

        private void LateUpdate()
        {
            try
            {
                Fog.draw();
            }
            catch (Exception ex)
            {
                // Better without the fog than an error every frame.
                Fog.failed = true;
                Fog.Clear();
                Plugin.Log.LogError($"The {Fog.name.ToLowerInvariant()} failed and is off for this climb: {ex}");
            }
        }
    }

    /// <summary>
    /// Shows it around <paramref name="centre"/>, clear within <paramref name="radius"/>, for an eye there or beside it that
    /// looks <paramref name="ahead"/>; <paramref name="open"/> is how much of it there is (the wall only comes with all of it).
    /// It starts at the height <paramref name="floor"/>, its wall <paramref name="rise"/> over that, with an underside for an
    /// eye below; an eye in the sleepy fog (<paramref name="sunk"/>, 0 to 1) sees it through that. All of it is
    /// <paramref name="wider"/> farther off, as soft as ever (for an eye that watches a scout from outside).
    /// </summary>
    internal void Show(Vector3 eye, Vector3 ahead, Vector3 centre, float radius, float open, float floor = float.NegativeInfinity, float rise = 0f, bool under = false, float sunk = 0f, float opening = 0f, float wider = 0f)
    {
        float depth = LayerDepth * radius;
        Vector4 colour = Tint / SwirlLevel;
        colour.w = 1f;
        layerLook.SetVector(BaseColour, colour);
        layerLook.SetVector(SoftEdges, new Vector4(0f, 1f / depth, 0f, 0f));
        for (int i = 0; i < layers.Length; i++)
        {
            layers[i].Shape(centre, wider + radius * LayerAt[i], depth, floor + rise * i / layers.Length, under, LayerHides[i] * open, sunk, opening);
            layers[i].Turn(Time.time * (i % 2 == 0 ? Drift : -0.75f * Drift) + i * 0.37f);
            layers[i].SortAt(eye + ahead * (Vector3.Distance(eye, centre) + wider + radius * LayerAt[i]));
        }
        // Behind the layers in full, the wall comes and goes unseen.
        bool solid = open >= 1f;
        if (solid)
        {
            wallLook.SetVector(BaseColour, colour);
            wall.Shape(centre, wider + radius * WallAt, 0f, floor + rise, under, 1f, 0f, 0f);
            wall.Turn(Time.time * 0.5f * Drift);
        }
        wall.Shown = solid;
        wall.Listed = InTheList;
        foreach (Veil layer in layers)
        {
            layer.Shown = true;
            layer.Listed = InTheList;
        }
    }

    internal void Hide()
    {
        if (wall == null)
        {
            return;
        }
        wall.Shown = false;
        foreach (Veil layer in layers)
        {
            layer.Shown = false;
        }
    }

    /// <summary>Whether it can be drawn now: made at first, once its swirls are.</summary>
    internal bool Ready()
    {
        if (wall != null && wall.Lost)
        {
            // Gone with the scene they were in.
            Clear();
        }
        if (wall != null || failed || swirls == null)
        {
            return wall != null;
        }
        Shader solid = Shader.Find("Universal Render Pipeline/Unlit");
        Shader soft = Shader.Find("Universal Render Pipeline/Particles/Unlit");
        if (solid == null || soft == null)
        {
            failed = true;
            Plugin.Log.LogWarning($"The {name.ToLowerInvariant()} cannot be drawn: the game has no {(solid == null ? "unlit" : "soft unlit")} shader.");
            return false;
        }
        wallLook = new Material(solid) { name = $"UltimateAscent {name} Wall" };
        wallLook.SetTexture("_BaseMap", swirls);
        wallLook.SetFloat("_Cull", (float)CullMode.Back);
        // Drawn before anything else, so nothing behind it needs drawing.
        wallLook.renderQueue = (int)RenderQueue.Background + 10;
        layerLook = new Material(soft) { name = "UltimateAscent " + name };
        layerLook.SetTexture("_BaseMap", swirls);
        layerLook.SetFloat("_Surface", 1f);
        layerLook.SetFloat("_SrcBlend", (float)BlendMode.SrcAlpha);
        layerLook.SetFloat("_DstBlend", (float)BlendMode.OneMinusSrcAlpha);
        layerLook.SetFloat("_SrcBlendAlpha", (float)BlendMode.One);
        layerLook.SetFloat("_DstBlendAlpha", (float)BlendMode.OneMinusSrcAlpha);
        layerLook.SetFloat("_ZWrite", 0f);
        layerLook.SetFloat("_Cull", (float)CullMode.Back);
        layerLook.SetVector("_BaseColorAddSubDiff", Vector4.zero);
        layerLook.SetColor("_EmissionColor", Color.black);
        layerLook.SetVector("_CameraFadeParams", new Vector4(0f, 1000f, 0f, 0f));
        // The one kind of this shader with soft edges the game was built with.
        foreach (string keyword in new[] { "_SURFACE_TYPE_TRANSPARENT", "_SOFTPARTICLES_ON", "_FADING_ON", "_EMISSION", "_COLORADDSUBDIFF_ON" })
        {
            layerLook.EnableKeyword(keyword);
        }
        layerLook.SetOverrideTag("RenderType", "Transparent");
        // After the game's two fogs (2998 and 2999), among its water and other see-through things by distance, before its flames (3001 on).
        layerLook.renderQueue = (int)RenderQueue.Transparent;
        layers = new Veil[LayerAt.Length];
        for (int i = 0; i < layers.Length; i++)
        {
            layers[i] = new Veil($"UltimateAscent {name} Layer {i}", layerLook);
        }
        wall = new Veil($"UltimateAscent {name} Wall", wallLook);
        return true;
    }

    /// <summary>
    /// The rising fog's swirls laid round a ball without a seam: a picture as wide as once around and as high as from
    /// straight down to straight up. Made in the background as the scouts come into the Gloom (at ascent 25, as a climb begins), once a session.
    /// </summary>
    internal static void Weave()
    {
        if (swirls != null)
        {
            return;
        }
        const int Side = 512, Wide = 1024, High = 512;
        if (weaving == null)
        {
            if (WarmUp.ScoutToCome)
            {
                // (Read back from the graphics card, which has its hands full with the level now.)
                return;
            }
            byte[] noise = Noise(Side);
            weaving = Task.Run(() => Swirls(noise, Side, Wide, High));
        }
        else if (weaving.IsCompleted)
        {
            if (weaving.Status == TaskStatus.RanToCompletion)
            {
                swirls = new Texture2D(Wide, High, TextureFormat.RGBA32, true, true)
                {
                    name = "UltimateAscent Fog Swirls", wrapModeU = TextureWrapMode.Repeat, wrapModeV = TextureWrapMode.Clamp,
                    filterMode = FilterMode.Trilinear, anisoLevel = 4, hideFlags = HideFlags.HideAndDontSave,
                };
                swirls.SetPixels32(weaving.Result);
                swirls.Apply(true, true);
            }
            else
            {
                Plugin.Log.LogWarning($"The dense fog goes without its swirls: {weaving.Exception?.GetBaseException().Message}");
                swirls = Texture2D.whiteTexture;
            }
            weaving = null;
        }
    }

    /// <summary>The rising fog's noise as the game's material has it (nothing, should it have none).</summary>
    private static byte[] Noise(int side)
    {
        byte[] noise = new byte[side * side];
        FogSphere sphere = FogSphereRules.Rising();
        Renderer drawn = sphere != null ? sphere.GetComponent<Renderer>() : null;
        Texture texture = drawn != null && drawn.sharedMaterial != null ? drawn.sharedMaterial.GetTexture("_Innernoise") : null;
        if (texture == null)
        {
            return noise;
        }
        RenderTexture small = RenderTexture.GetTemporary(side, side, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.Linear);
        RenderTexture before = RenderTexture.active;
        Graphics.Blit(texture, small);
        RenderTexture.active = small;
        Texture2D copy = new Texture2D(side, side, TextureFormat.RGBA32, false, true);
        copy.ReadPixels(new Rect(0f, 0f, side, side), 0, 0);
        RenderTexture.active = before;
        RenderTexture.ReleaseTemporary(small);
        Color32[] read = copy.GetPixels32();
        Object.Destroy(copy);
        for (int i = 0; i < noise.Length; i++)
        {
            noise[i] = read[i].r;
        }
        return noise;
    }

    private static Color32[] Swirls(byte[] noise, int side, int wide, int high)
    {
        double sum = 0.0;
        foreach (byte value in noise)
        {
            sum += value;
        }
        float mean = (float)(sum / noise.Length);
        float At(float x, float y)
        {
            x = (x - Mathf.Floor(x)) * side;
            y = (y - Mathf.Floor(y)) * side;
            int left = Mathf.Min((int)x, side - 1), low = Mathf.Min((int)y, side - 1), right = (left + 1) % side, top = (low + 1) % side;
            float across = x - left, up = y - low;
            float bottom = noise[low * side + left] + (noise[low * side + right] - noise[low * side + left]) * across;
            return bottom + (noise[top * side + left] + (noise[top * side + right] - noise[top * side + left]) * across - bottom) * up;
        }
        Color32[] pixels = new Color32[wide * high];
        for (int row = 0; row < high; row++)
        {
            float lift = ((row + 0.5f) / high - 0.5f) * Mathf.PI;
            float flat = Mathf.Cos(lift), y = Mathf.Sin(lift);
            for (int column = 0; column < wide; column++)
            {
                float round = (column + 0.5f) / wide * 2f * Mathf.PI;
                float x = flat * Mathf.Cos(round), z = flat * Mathf.Sin(round);
                float fromX = x * x * x * x, fromY = y * y * y * y, fromZ = z * z * z * z;
                float swirl = (fromX * At(z * 0.5f + 0.13f, y * 0.5f) + fromY * At(x * 0.5f + 0.57f, z * 0.5f + 0.31f) + fromZ * At(x * 0.5f + 0.79f, y * 0.5f + 0.5f)) / (fromX + fromY + fromZ);
                float by = (swirl - mean) / 255f;
                byte light = (byte)(255f * Mathf.Clamp01(SwirlLevel * (1f + SwirlContrast * by)));
                pixels[row * wide + column] = new Color32(light, light, light, (byte)(255f * Mathf.Clamp01(0.93f + 0.5f * by)));
            }
        }
        return pixels;
    }

    /// <summary>How much the sleepy fog hides at this distance from an eye in it (as the game draws it).</summary>
    private static float Sleepy(float distance, float opening)
    {
        float hidden = Mathf.Clamp01((Mathf.Pow(distance + 1f, 0.2f) - 0.1f * opening - 0.75f) * 0.8f);
        return hidden * hidden * (3f - 2f * hidden);
    }

    /// <summary>
    /// A surface the fog is seen on: the inside of a ball cut off at the sleepy fog's surface, and for an eye in the sleepy
    /// fog the upper fog's underside around it. Visible only from the clear side.
    /// </summary>
    private sealed class Veil
    {
        [StructLayout(LayoutKind.Sequential)]
        private struct Corner
        {
            internal Vector3 At;
            internal Color32 Cover;
            internal Vector2 Picture;
        }

        private const int Around = 32;
        private const int Dome = 10;
        private const int Under = 4;
        private const int Rows = Dome + Under;
        private const float Far = 400f;

        private static readonly Vector2[] Ring = MakeRing();

        private readonly GameObject holder;
        private readonly MeshRenderer renderer;
        private readonly DisallowGPUDrivenRendering unlisted;
        private readonly Mesh mesh;
        private readonly Corner[] corners = new Corner[Rows * (Around + 1)];
        // The surface as it was last made.
        private Vector4 size;
        private Vector4 hiding;
        private float lowest;

        internal bool Lost => holder == null;

        internal float Lowest => holder != null ? holder.transform.position.y + lowest : float.PositiveInfinity;

        internal bool Shown
        {
            get => renderer != null && renderer.enabled;
            set
            {
                if (renderer != null && renderer.enabled != value)
                {
                    renderer.enabled = value;
                }
            }
        }

        /// <summary>
        /// The engine draws what there is many of from a list, and whatever is changed is taken out of it and put in again, with the whole list of the
        /// mountain's 13,000 parts sorted anew. The layers change in every frame (see <see cref="SortAt"/>): half a millisecond. So they are not in it.
        /// </summary>
        internal bool Listed
        {
            set
            {
                if (unlisted != null && unlisted.enabled == value)
                {
                    unlisted.enabled = !value;
                }
            }
        }

        private static Vector2[] MakeRing()
        {
            Vector2[] ring = new Vector2[Around + 1];
            for (int i = 0; i <= Around; i++)
            {
                float round = i % Around * 2f * Mathf.PI / Around;
                ring[i] = new Vector2(Mathf.Cos(round), Mathf.Sin(round));
            }
            return ring;
        }

        internal Veil(string name, Material look)
        {
            ushort[] faces = new ushort[(Rows - 1) * Around * 6];
            int at = 0;
            for (int row = 0; row < Rows - 1; row++)
            {
                for (int side = 0; side < Around; side++)
                {
                    int a = row * (Around + 1) + side, b = a + Around + 1;
                    faces[at++] = (ushort)a;
                    faces[at++] = (ushort)(a + 1);
                    faces[at++] = (ushort)b;
                    faces[at++] = (ushort)(a + 1);
                    faces[at++] = (ushort)(b + 1);
                    faces[at++] = (ushort)b;
                }
            }
            mesh = new Mesh { name = name };
            mesh.MarkDynamic();
            mesh.SetVertexBufferParams(corners.Length, new VertexAttributeDescriptor(VertexAttribute.Position), new VertexAttributeDescriptor(VertexAttribute.Color, VertexAttributeFormat.UNorm8, 4),
                new VertexAttributeDescriptor(VertexAttribute.TexCoord0, VertexAttributeFormat.Float32, 2));
            mesh.SetVertexBufferData(corners, 0, 0, corners.Length);
            mesh.SetTriangles(faces, 0, false);
            mesh.bounds = new Bounds(Vector3.zero, Vector3.one * 2f * Far);
            holder = new GameObject(name);
            holder.AddComponent<MeshFilter>().sharedMesh = mesh;
            renderer = holder.AddComponent<MeshRenderer>();
            renderer.sharedMaterial = look;
            renderer.shadowCastingMode = ShadowCastingMode.Off;
            renderer.receiveShadows = false;
            renderer.lightProbeUsage = LightProbeUsage.Off;
            renderer.reflectionProbeUsage = ReflectionProbeUsage.Off;
            renderer.motionVectorGenerationMode = MotionVectorGenerationMode.Camera;
            renderer.allowOcclusionWhenDynamic = false;
            renderer.enabled = false;
            unlisted = holder.AddComponent<DisallowGPUDrivenRendering>();
        }

        /// <summary>
        /// The surface: a ball of this radius around the middle, cut off at the height <paramref name="floor"/>, its underside
        /// only for an eye below it. Where a line of sight goes into the sleepy fog within <paramref name="depth"/> behind the
        /// ball, the ball hides less, as it does before solid things. The scout's small ups and downs only move it: its middle
        /// may be 5 cm off, its floor never.
        /// </summary>
        internal void Shape(Vector3 middle, float radius, float depth, float floor, bool under, float hides, float sunk, float opening)
        {
            // Far enough over the sleepy fog, how far does not matter.
            float level = Mathf.Max(floor - middle.y, -(radius + depth) - 0.05f);
            Vector4 newSize = new Vector4(radius, depth, level, under ? 1f : 0f), newHiding = new Vector4(hides, sunk, opening);
            if (!Near(newSize, size, new Vector4(0.01f, 0.005f, 0.05f, 0f)) || !Near(newHiding, hiding, new Vector4(0.004f, 0.01f, 0.02f, 0f)))
            {
                size = newSize;
                hiding = newHiding;
                Build(radius, depth, level, under, hides, sunk, opening);
            }
            holder.transform.position = new Vector3(middle.x, level > -(radius + depth) ? floor - size.z : middle.y, middle.z);
        }

        private static bool Near(Vector4 one, Vector4 other, Vector4 within) =>
            Mathf.Abs(one.x - other.x) <= within.x && Mathf.Abs(one.y - other.y) <= within.y && Mathf.Abs(one.z - other.z) <= within.z && Mathf.Abs(one.w - other.w) <= within.w;

        private void Build(float radius, float depth, float level, bool under, float hides, float sunk, float opening)
        {
            float from = Mathf.Asin(Mathf.Clamp(level / radius, -1f, 1f));
            float full = !under && level < 0f && depth > 0f ? Mathf.Asin(Mathf.Clamp(level / (radius + depth), -1f, 1f)) : from;
            float rim = radius * Mathf.Cos(from);
            lowest = float.PositiveInfinity;
            int at = 0;
            for (int row = 0; row < Rows; row++)
            {
                float away, up, seen = 1f;
                if (row < Under)
                {
                    float share = 1f - (float)row / Under;
                    away = under ? rim + (Far - rim) * share * share * share * share : rim;
                    up = Mathf.Max(level, -radius);
                    seen = full > from ? Mathf.Clamp01((-level - radius) / depth) : 1f;
                }
                else
                {
                    float lift = Mathf.Lerp(full, Mathf.PI / 2f, (row - Under) / (Dome - 1f));
                    away = radius * Mathf.Cos(lift);
                    up = Mathf.Max(radius * Mathf.Sin(lift), level);
                }
                lowest = Mathf.Min(lowest, up);
                if (sunk > 0f)
                {
                    seen *= 1f - sunk * Sleepy(Mathf.Sqrt(away * away + up * up), opening);
                }
                float high = 0.5f + Mathf.Atan2(up, away) / Mathf.PI;
                Color32 shade = new Color32(0, 0, 0, (byte)(255f * hides * seen + 0.5f));
                for (int side = 0; side <= Around; side++, at++)
                {
                    corners[at].At = new Vector3(away * Ring[side].x, up, away * Ring[side].y);
                    corners[at].Cover = shade;
                    corners[at].Picture = new Vector2((float)side / Around, high);
                }
            }
            mesh.SetVertexBufferData(corners, 0, 0, corners.Length, 0, MeshUpdateFlags.DontRecalculateBounds | MeshUpdateFlags.DontValidateIndices | MeshUpdateFlags.DontNotifyMeshUsers);
        }

        internal void Turn(float turns) => holder.transform.rotation = Quaternion.Euler(0f, Mathf.Repeat(turns, 1f) * 360f, 0f);

        /// <summary>Among the see-through things it is drawn as if it was here: after those farther off, before the nearer ones.</summary>
        internal void SortAt(Vector3 point) => renderer.bounds = new Bounds(point, Vector3.one * 2f * Far);

        internal void Remove()
        {
            Object.Destroy(holder);
            Object.Destroy(mesh);
        }
    }
}
