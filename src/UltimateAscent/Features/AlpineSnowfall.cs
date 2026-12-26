using System.Collections.Generic;
using UltimateAscent.Core;
using UnityEngine;

namespace UltimateAscent.Features;

/// <summary>
/// A light snowfall in the Alps, on every run: small flakes drift slowly down around the view while the
/// ground below the view is the Alpine's (with no ground below, while the climb is in the Alpine; so not
/// yet at the campfire below the Alps, where the climb already counts as the Alpine). It is only for the look (no
/// cold, no wind) and thin enough to keep the view clear. Under a roof or an overhang it stops, and
/// flakes melt away where they meet the ground; it comes and goes over a few seconds. Each scout sees it
/// around themselves (the game's cooking smoke, made small and white, as the Kiln's ash flakes are).
/// <para>A flake's ground is looked up once, as it sets off (it falls straight on, at one speed, and only sways a little): the
/// engine's own way, asking for each of two thousand flakes again and again what they meet, took up to a fifth of a frame.</para>
/// </summary>
internal static class AlpineSnowfall
{
    /// <summary>Flakes a second around the view.</summary>
    internal const float Rate = 110f * 4f / 3f;

    /// <summary>Where they set off: so far to each side of the view, and so high above it, more or less.</summary>
    private const float Around = 15f, Above = 6f, MoreOrLess = 3f;

    /// <summary>How long one falls that meets no ground (s), how fast (m/s) and how far it may drift (m/s).</summary>
    private const float LifeMin = 11f, LifeMax = 15f, SpeedMin = 0.7f, SpeedMax = 1f, Drift = 0.15f;

    /// <summary>At most so many set off in one frame (after a long one).</summary>
    private const float AtOnce = 30f;

    /// <summary>They set off a few at a time, so often (s): for each lot the engine waits until the whole cloud's last step is worked out.</summary>
    private const float LotEvery = 0.06f;

    /// <summary>How long the snowfall takes to start or stop.</summary>
    private const float FadeSeconds = 3f;

    /// <summary>Anything this close above the view (rock, ice, a roof) keeps the snow off.</summary>
    private const float Cover = 30f;

    /// <summary>
    /// What is told of each corner of a flake: the smoke has its middle and its turn with it as well, half as much again. The engine keeps 1 MB ready for all the
    /// smoke, steam and flakes in view together and makes new room for them in every frame (0.7 ms) once they need more, which the Alps' geysers and this snowfall did.
    /// Without the two a flake is lit from another side, which nobody can see at its size.
    /// </summary>
    private static readonly List<ParticleSystemVertexStream> Told = new List<ParticleSystemVertexStream>
    {
        ParticleSystemVertexStream.Position, ParticleSystemVertexStream.Normal, ParticleSystemVertexStream.Color, ParticleSystemVertexStream.UV,
    };

    private static ParticleSystem snow;
    private static float amount;
    private static float owed;
    private static float nextLot;
    private static float lastLook = float.NegativeInfinity;
    private static bool overAlps;
    private static bool overGround;

    /// <summary>The view is under a roof or an overhang (looked at twice a second).</summary>
    internal static bool Covered { get; private set; }

    /// <summary>How thick the snowfall is right now, 0 to 1.</summary>
    internal static float Amount => amount;

    /// <summary>Flakes in the air around the view (for the tests).</summary>
    internal static int Flakes => snow != null ? snow.particleCount : 0;

    /// <summary>For the tests: no snowfall.</summary>
    internal static bool Off;

    internal static void Reset()
    {
        snow = null;
        amount = owed = nextLot = 0f;
        lastLook = float.NegativeInfinity;
        overAlps = false;
        overGround = false;
        Covered = false;
    }

    internal static void Tick()
    {
        Transform view = MainCamera.instance != null ? MainCamera.instance.transform : null;
        bool wanted = false;
        if (view != null && Map.Ready)
        {
            if (Time.time - lastLook >= 0.5f)
            {
                lastLook = Time.time;
                overGround = Map.TryGetGroundBiome(view.position, out Biome.BiomeType biome);
                overAlps = overGround && biome == Biome.BiomeType.Alpine;
                Covered = Physics.Raycast(view.position, Vector3.up, Cover, HelperFunctions.terrainMapMask, QueryTriggerInteraction.Ignore);
            }
            wanted = (overGround ? overAlps : Map.InAlpine) && !Covered;
        }
        amount = Mathf.MoveTowards(amount, wanted ? 1f : 0f, Time.deltaTime / FadeSeconds);
        if (Off && snow != null)
        {
            amount = 0f;
            snow.Clear();
        }
        if (amount <= 0f && snow == null)
        {
            return;
        }
        if (snow == null && !Make())
        {
            return;
        }
        if (amount <= 0f || view == null)
        {
            owed = 0f;
            return;
        }
        if (!snow.isPlaying)
        {
            snow.Play(true);
        }
        Vector3 from = view.position + Vector3.up * Above;
        snow.transform.position = from;
        owed = Mathf.Min(owed + Rate * amount * Time.deltaTime, AtOnce);
        if (Time.time < nextLot)
        {
            return;
        }
        for (nextLot = Time.time + LotEvery; owed >= 1f; owed -= 1f)
        {
            SetOff(from + new Vector3(Random.Range(-Around, Around), Random.Range(-MoreOrLess, MoreOrLess), Random.Range(-Around, Around)));
        }
    }

    /// <summary>One flake, on its way until it meets the ground (so none falls through rock into caves).</summary>
    private static void SetOff(Vector3 at)
    {
        Vector3 velocity = new Vector3(Random.Range(-Drift, Drift), -Random.Range(SpeedMin, SpeedMax), Random.Range(-Drift, Drift));
        float life = Random.Range(LifeMin, LifeMax), speed = velocity.magnitude;
        if (Physics.Raycast(at, velocity, out RaycastHit ground, speed * life, HelperFunctions.terrainMapMask, QueryTriggerInteraction.Ignore))
        {
            life = ground.distance / speed;
        }
        if (life > 0.5f)
        {
            snow.Emit(new ParticleSystem.EmitParams { position = at, velocity = velocity, startLifetime = life }, 1);
        }
    }

    private static bool Make()
    {
        ParticleSystem template = A23_HotSun.SmokeTemplate();
        if (template == null)
        {
            return false;
        }
        // Each is sent off by itself (see SetOff), its place, way and time with it.
        snow = KilnAsh.Particles(template, "UltimateAscent Alpine Snow", Vector3.one, 3200, LifeMin, LifeMax, 0.04f, 0.08f, 0f, 0f,
            new Color(0.9f, 0.93f, 0.97f, 0.9f), Color.white, 0f);
        ParticleSystem.ShapeModule shape = snow.shape;
        shape.enabled = false;
        // It comes out of the air within a second, and is there until just above the ground.
        ParticleSystem.ColorOverLifetimeModule fade = snow.colorOverLifetime;
        Gradient gradient = new Gradient();
        gradient.SetKeys(new[] { new GradientColorKey(Color.white, 0f), new GradientColorKey(Color.white, 1f) },
            new[] { new GradientAlphaKey(0f, 0f), new GradientAlphaKey(1f, 0.15f), new GradientAlphaKey(1f, 0.93f), new GradientAlphaKey(0f, 1f) });
        fade.color = new ParticleSystem.MinMaxGradient(gradient);
        // The smoke's shader colours its particles from its own three greys (dark smoke): snow-white ones
        // instead, on a copy of its material, and lightly shaded.
        ParticleSystemRenderer look = snow.GetComponent<ParticleSystemRenderer>();
        Material white = new Material(look.sharedMaterial) { name = "UltimateAscent Alpine Snow" };
        white.SetColor("_Color", new Color(0.84f, 0.88f, 0.93f, 1f));
        white.SetColor("_Color2", new Color(0.94f, 0.96f, 0.98f, 0f));
        white.SetColor("_Color3", new Color(1f, 1f, 1f, 0f));
        white.SetFloat("_ShadowStr", 0.2f);
        look.sharedMaterial = white;
        look.SetActiveVertexStreams(Told);
        // Falling at its own speed (see SetOff), swaying to the sides and hardly up and down: so it is on the ground when it was to be.
        ParticleSystem.VelocityOverLifetimeModule fall = snow.velocityOverLifetime;
        fall.enabled = false;
        ParticleSystem.NoiseModule sway = snow.noise;
        sway.enabled = true;
        sway.separateAxes = true;
        sway.strengthX = sway.strengthZ = 0.35f;
        sway.strengthY = 0.1f;
        sway.frequency = 0.4f;
        sway.scrollSpeed = 0.3f;
        sway.damping = true;
        // Nothing of the smoke's own growing, slowing or pushing.
        ParticleSystem.SizeOverLifetimeModule size = snow.sizeOverLifetime;
        size.enabled = false;
        ParticleSystem.LimitVelocityOverLifetimeModule limit = snow.limitVelocityOverLifetime;
        limit.enabled = false;
        ParticleSystem.ForceOverLifetimeModule force = snow.forceOverLifetime;
        force.enabled = false;
        ParticleSystem.InheritVelocityModule inherit = snow.inheritVelocity;
        inherit.enabled = false;
        ParticleSystem.CollisionModule meets = snow.collision;
        meets.enabled = false;
        return true;
    }
}
