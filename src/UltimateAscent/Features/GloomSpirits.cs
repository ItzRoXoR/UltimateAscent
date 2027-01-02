using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using Photon.Pun;
using UltimateAscent.Core;
using UnityEngine;
using GloomSafeZone = global::Peak.GloomSafeZone;

namespace UltimateAscent.Features;

/// <summary>
/// Ascent 17 (the user's, 2026-12-23): the small spirits of the Gloom's sleepy fog, only decoration in the game, come for
/// the scouts in it to make them dizzy. While the big ghost is not about, and has been gone for 10 s, there is a 65% chance every
/// 25-30 s that one appears beside a scout; after one the time starts anew once it has disappeared (the user, 2026-12-28 and 29).
/// It circles them for 3-4 s, one way round or the other, and chills them by 2.5 for every second of that. It spins the
/// scout round along with it, look and body, and flings them from side to side through the air (<see cref="SpiritFlight"/>),
/// so that they can tell neither which way they face at the end nor where they are. White fog closes in on them from halfway
/// on, until their player sees no farther than 2 m, or 4 m with a light close by; 1.5 s after they are back on their feet
/// it is gone (the user, 2027-01-02). A Cure-All clears it (<see cref="BlindnessCures"/>).
/// The first check comes at a random moment of the first 30 s a scout spends in the sleepy fog, so the spirits do not come
/// for everyone at once. From then on they find that scout out of the fog too, anywhere in this Gloom (the user, 2026-12-25).
/// Where a lit bell tower, Faerie Lantern or stove protects them, the time stands still. Whoever has reached the stairs up to
/// the Citadel is left alone until they come into the fog again (<see cref="GloomStairs"/>).
/// <para>Every player's game calls them for its own scout, and chills and blinds it. How one looks, sounds and flies, and what
/// it does with the scout, is picked there once and told to the others, so every player sees and hears the same.</para>
/// </summary>
internal static class GloomSpirits
{
    /// <summary>
    /// The first check comes within this much time in the fog, each next one this long after the one before or, if that brought
    /// a spirit, after it has disappeared, in the fog or not (seconds; the user, 2026-12-28 and 29: 60 and 15-20 before, in
    /// 1.7.3 30 and 20-25).
    /// </summary>
    internal const float FirstWithin = 30f;
    internal const float LeastWait = 25f;
    internal const float MostWait = 30f;

    /// <summary>A check brings none while the big ghost is about, nor within this long after it has gone (seconds; the user, 2026-12-29).</summary>
    internal const float AfterGhost = 10f;

    /// <summary>How likely a check brings one (the user, 2026-12-28; 35% at first, 50% from 2026-12-26 on); for the tests, every one of them can.</summary>
    internal const float Chance = 0.65f;
    internal static bool Sure;

    /// <summary>
    /// How long one circles a scout; how fast it spins them in that time; and how fast it gets ahead of them, which is how it
    /// passes before their eyes, evenly and always the same way round (degrees a second). It flies the sum of both: up to
    /// twice round every second.
    /// </summary>
    internal const float LeastSeconds = 3f;
    internal const float MostSeconds = 4f;
    internal const float LeastSpin = 275f;
    internal const float MostSpin = 415f;
    internal const float LeastLead = 205f;
    internal const float MostLead = 305f;

    /// <summary>The cold that lands on the bar for every second of it.</summary>
    internal const float ColdPerSecond = 0.025f;

    /// <summary>As it puts them down, their player sees only so far: white fog all around, on nobody else's screen.</summary>
    internal const float BlindSight = 2f;

    /// <summary>And so far with a lit lamp, a burning fire or a glowing scout close by, the same ones and as close as in the upper fog (the user, 2026-12-25).</summary>
    internal const float LampSight = 4f;

    /// <summary>How quickly the sight widens and narrows with it (metres a second).</summary>
    private const float LampPace = 2.5f;

    /// <summary>
    /// It closes in from this distance from halfway through the spirit's circling to its end. So long after the scout is back on
    /// their feet it is gone, and it clears within the last part of that (seconds; the user, 2027-01-02: whole for 6 s after the
    /// spirit had gone, and 0.8 s to clear, until 1.7.4).
    /// </summary>
    private const float BlindFrom = 15f;
    internal const float BlindAfter = 1.5f;
    internal const float BlindClears = 0.5f;

    /// <summary>The game's spirits are white with a breath of colour. These show theirs: pink, yellow, green, blue, violet.</summary>
    internal static readonly Color[] Colours =
    {
        new Color(1f, 0.60f, 0.78f),
        new Color(1f, 0.90f, 0.48f),
        new Color(0.58f, 1f, 0.62f),
        new Color(0.48f, 0.86f, 1f),
        new Color(0.76f, 0.62f, 1f),
    };

    /// <summary>
    /// Their voices: the user's two wails (2026-12-24), the takes of their recording cut apart and played as they are
    /// (mono, trimmed, both at the same loudness), one lower than the other.
    /// </summary>
    internal static readonly string[] Voices =
    {
        "UltimateAscent.Spirit_voice_1.wav",
        "UltimateAscent.Spirit_voice_2.wav",
    };

    /// <summary>How loud they are (the user, 2026-12-24: one and a half times the 0.6 they were at first).</summary>
    internal const float Volume = 0.9f;

    /// <summary>How far off every player hears them: as far as the big ghost.</summary>
    internal const float HeardWithin = 80f;

    private const string Message = "spirit";

    /// <summary>It has let go of its scout before the end of their flight.</summary>
    private const string LetGo = "spiritdrop";

    /// <summary>The time left until the next check, once the scout has been in the fog.</summary>
    internal static float? Wait;

    /// <summary>The Gloom in which this player's scout has had their first check (<see cref="GloomStairs.Gloom"/>).</summary>
    private static object known;

    /// <summary>The spirits there are on this game right now, for the tests.</summary>
    internal static readonly List<Spirit> Around = new List<Spirit>();

    /// <summary>How much of the white fog there is right now, 0 to 1, until when it stays, and how long it takes to close in.</summary>
    internal static float Blind { get; private set; }
    internal static float BlindUntil;
    internal static float BlindCloses = 1f;

    /// <summary>How far one sees in it, once it has closed in: more with a light close by.</summary>
    internal static float Sees { get; private set; } = BlindSight;
    internal static readonly DenseFog White = new DenseFog("Spirit Fog", new Vector4(1f, 1f, 1f, 1f), DrawWhite);

    private static Material look;
    private static readonly AudioClip[] voices = new AudioClip[Voices.Length];
    private static bool voicesFailed;

    /// <summary>How many of the voices were made beforehand, and when the next one is.</summary>
    private static int prepared;
    private static float preparing;

    /// <summary>This player's scout has been in the air with one and has not come to stand since: a fall does not hurt them, and the white fog stays.</summary>
    private static bool softly;

    /// <summary>They stand once they have been on their feet for so long since it let go of them, all in all (seconds).</summary>
    private const float StandsWithin = 0.2f;
    private static float stood;

    /// <summary>So long after leaving the ground a landing is no fall yet for the game (seconds).</summary>
    private const float NoFall = 0.45f;

    /// <summary>In a custom run they have a switch of their own, and without its sleepy fog there are none either.</summary>
    private static bool On => Rules.Enabled(Lvl.Hazards) && Rules.Hazard(CustomRunThreats.Spirits) && Rules.Hazard(RunSettings.SETTINGTYPE.Hazard_SleepyGloom) && Map.InGloom;

    internal static void Reset()
    {
        Wait = null;
        known = null;
        Around.Clear();
        White.Reset();
        Blind = BlindUntil = preparing = 0f;
        Sees = BlindSight;
        prepared = 0;
        stood = 0f;
        softly = false;
        if (look != null)
        {
            Object.Destroy(look);
        }
        look = null;
        for (int i = 0; i < voices.Length; i++)
        {
            if (voices[i] != null)
            {
                Object.Destroy(voices[i]);
            }
            voices[i] = null;
        }
    }

    internal static void Listen()
    {
        Net.Handle(Message, args =>
        {
            if (args.Length > 7 && args[0] is int id && args[1] is int colour && args[2] is int voice && args[3] is float lead && args[4] is float spin && args[5] is float seconds && args[6] is float from
                && args[7] is float[] way && Theirs(id) is Character scout)
            {
                Appear(scout, colour, voice, lead, spin, seconds, from, SpiritFlight.From(way, seconds, scout.Center));
            }
        });
        Net.Handle(LetGo, args =>
        {
            if (args.Length > 0 && args[0] is int id && Theirs(id) is Character scout)
            {
                foreach (Spirit spirit in Around.Where(s => s.Scout == scout))
                {
                    spirit.LetGo();
                }
            }
        });
    }

    /// <summary>The scout with this number, if it is the one of the player the message is from.</summary>
    private static Character Theirs(int id)
    {
        PhotonView view = PhotonView.Find(id);
        return view != null && view.OwnerActorNr == Net.Sender && view.TryGetComponent(out Character scout) ? scout : null;
    }

    /// <summary>
    /// The white fog clears from this player's eyes, as quickly as it does by itself, and a spirit that is still with them
    /// brings no more of it, though it goes on circling, chilling and spinning them.
    /// </summary>
    internal static void ClearWhiteFog()
    {
        BlindUntil = 0f;
        for (int i = 0; i < Around.Count; i++)
        {
            Around[i].Cured |= Rules.Owns(Around[i].Scout);
        }
    }

    /// <summary>Whether one is with this scout right now, until it has faded away.</summary>
    private static bool With(Character scout)
    {
        for (int i = 0; i < Around.Count; i++)
        {
            if (Around[i].Scout == scout)
            {
                return true;
            }
        }
        return false;
    }

    /// <summary>Whether a spirit has this scout in the air right now.</summary>
    internal static bool Carries(Character scout)
    {
        for (int i = 0; i < Around.Count; i++)
        {
            if (Around[i].Flight != null && Around[i].Scout == scout)
            {
                return true;
            }
        }
        return false;
    }

    internal static void Tick()
    {
        Character scout = Character.localCharacter;
        bool blind = Time.time < BlindUntil && scout != null && scout.data.fullyConscious;
        Blind = Mathf.MoveTowards(Blind, blind ? 1f : 0f, Time.deltaTime / (blind ? BlindCloses : BlindClears));
        Sees = Blind > 0f && scout != null ? Mathf.MoveTowards(Sees, Mathf.Lerp(BlindSight, LampSight, GloomUpperFog.Light(scout.Center)), LampPace * Time.deltaTime) : BlindSight;
        Softly(scout);
        if (!On || FastForward.On)
        {
            return;
        }
        Prepare();
        object gloom = GloomStairs.Gloom(scout);
        bool due = InTheFog(scout) || (known != null && known == gloom && Exposed(scout));
        if (!due || GloomStairs.Reached(scout) || With(scout))
        {
            return;
        }
        Wait = (Wait ?? Random.Range(0f, FirstWithin)) - Time.deltaTime;
        if (Wait > 0f)
        {
            return;
        }
        Wait = Random.Range(LeastWait, MostWait);
        known = gloom;
        if ((Sure || Random.value < Chance) && A17_GloomGhost.GoneFor >= AfterGhost && Look() != null)
        {
            Call(scout);
        }
    }

    /// <summary>
    /// However they come down from their flight, put down or dropped, it is no fall. (Knocked down or passed out they are limp:
    /// any part of them that touches a ledge on the way counts as the ground for the game, and they tumble on.)
    /// </summary>
    private static void Softly(Character scout)
    {
        bool flies = scout != null && Carries(scout);
        stood = flies ? 0f : OnTheirFeet(scout) ? stood + Time.deltaTime : stood;
        softly = flies || (softly && scout != null && stood < StandsWithin && !scout.data.isClimbingAnything && scout.data.carrier == null && !scout.data.dead);
        if (softly)
        {
            scout.data.sinceGrounded = Mathf.Min(scout.data.sinceGrounded, NoFall);
        }
    }

    private static bool OnTheirFeet(Character scout) => scout != null && scout.data.isGrounded && scout.data.fullyConscious && scout.data.fallSeconds <= 0f;

    /// <summary>What they need is made as the scouts come into the Gloom, a bit at a time, not as the first one appears: that would make the game stutter.</summary>
    private static void Prepare()
    {
        DenseFog.Weave();
        White.Run();
        if (prepared < Voices.Length && Time.time >= preparing)
        {
            preparing = Time.time + 0.5f;
            Voice(prepared++);
        }
    }

    private static void DrawWhite()
    {
        if (!White.Ready() || Blind <= 0f || MainCamera.instance == null)
        {
            White.Hide();
            return;
        }
        Transform eye = MainCamera.instance.transform;
        White.Show(eye.position, eye.forward, eye.position, Mathf.Lerp(BlindFrom, Sees, 1f - (1f - Blind) * (1f - Blind)), Mathf.Clamp01(Blind * 2.5f));
    }

    /// <summary>Awake, with no light protecting them, while there is a sleepy fog at all (True Final Ascent's Freeze clears it).</summary>
    private static bool Exposed(Character scout)
    {
        return scout != null && scout.data.fullyConscious && !Compat.Tfa.FreezeClearsFog && !GloomSafeZone.CharacterProtectedFromStatus(scout, out _, out _);
    }

    /// <summary>Awake and in the sleepy fog, with nothing keeping it off.</summary>
    internal static bool InTheFog(Character scout) => Exposed(scout) && GloomUpperFog.InSleepyFog(scout.Center);

    /// <summary>A spirit comes for a scout of this player's, seen by everyone.</summary>
    internal static void Call(Character scout)
    {
        // Either way round; but back again once the scout has been turned far one way: the game tells the others where a scout
        // looks as a short number, which is coarse for a large angle.
        float looks = scout.data.lookValues.x, way = Mathf.Abs(looks) > 1000f ? Mathf.Sign(looks) : Random.value < 0.5f ? 1f : -1f;
        float seconds = Random.Range(LeastSeconds, MostSeconds), lead = Random.Range(LeastLead, MostLead), spin = Random.Range(LeastSpin, MostSpin);
        // It flings the scout about as fast as it flies itself.
        SpiritFlight flight = SpiritFlight.Held(scout) ? null : SpiritFlight.Plan(scout, scout.refs.hip.Rig.position, seconds, (lead + spin) * Mathf.Deg2Rad * Spirit.Reach);
        Net.SendAll(Message, scout.photonView.ViewID, Random.Range(0, Colours.Length), Random.Range(0, Voices.Length), way * lead * seconds, way * spin * seconds, seconds, Random.Range(0f, 360f),
            flight != null ? flight.Told() : new float[0]);
    }

    private static void Appear(Character scout, int colour, int voice, float lead, float spin, float seconds, float from, SpiritFlight flight)
    {
        if (Look() != null && seconds > 0f)
        {
            new GameObject("UltimateAscent Spirit").AddComponent<Spirit>().Begin(scout, colour % Colours.Length, voice % Voices.Length, lead, spin, seconds, from, flight);
        }
    }

    /// <summary>What the game draws its small spirits with, known as the first of them wakes with its Gloom (looking through the whole map for it took 30 ms, in True Final Ascent's giant blocks 100).</summary>
    private static Material wild;

    private static Material LookOf(PlayerTrackParticles spirits)
    {
        Material drawn = spirits.fx != null && spirits.fx.TryGetComponent(out ParticleSystemRenderer renderer) ? renderer.trailMaterial : null;
        return drawn != null && drawn.name.StartsWith("Ghost") ? drawn : null;
    }

    [HarmonyPatch(typeof(PlayerTrackParticles), nameof(PlayerTrackParticles.Start))]
    private static class WildSpirits
    {
        private static void Postfix(PlayerTrackParticles __instance)
        {
            if (wild == null)
            {
                wild = LookOf(__instance);
            }
        }
    }

    /// <summary>The ghost with a face in front that their trail is.</summary>
    private static Material Look()
    {
        if (look == null)
        {
            if (wild == null)
            {
                wild = WholeMap.All<PlayerTrackParticles>().Where(spirits => spirits != null).Select(LookOf).FirstOrDefault(m => m != null);
            }
            if (wild != null)
            {
                look = new Material(wild) { name = "UltimateAscent Spirit", hideFlags = HideFlags.HideAndDontSave };
                // The game's fade within 2 m of anything solid: too soft for one this close to a scout.
                look.SetFloat("_DepthFade", 0.3f);
            }
        }
        return look;
    }

    private static AudioClip Voice(int which)
    {
        if (voices[which] == null && !voicesFailed)
        {
            try
            {
                voices[which] = ClimbingChalkItem.ReadWav(ClimbingChalkModel.Resource(Voices[which]), "UltimateAscent Spirit " + which);
            }
            catch (System.Exception ex)
            {
                voicesFailed = true;
                Plugin.Log.LogError("The Gloom spirits' voices could not be loaded: " + ex.Message);
            }
        }
        return voices[which];
    }

    /// <summary>Takes out what is lower than this share of the sample rate (a Butterworth high-pass of the second order; the smoke test listens for their voices with it).</summary>
    internal static void LowCut(float[] samples, float share)
    {
        float turn = 2f * Mathf.PI * share, cos = Mathf.Cos(turn), alpha = Mathf.Sin(turn) / Mathf.Sqrt(2f), whole = 1f + alpha;
        float x1 = 0f, x2 = 0f, y1 = 0f, y2 = 0f;
        for (int i = 0; i < samples.Length; i++)
        {
            float x = samples[i];
            float y = ((1f + cos) / 2f * (x - 2f * x1 + x2) + 2f * cos * y1 - (1f - alpha) * y2) / whole;
            (x2, x1, y2, y1) = (x1, x, y1, y);
            samples[i] = y;
        }
    }

    /// <summary>
    /// One of them, around a scout: a flat shape turned to the viewer, its face where it is now, its tail trailing behind it and
    /// hanging down their screen. So it leans one way, then the other, as it goes round; lying along its way, it would flip over
    /// from one frame to the next at both sides of its circle.
    /// It circles its own player's eyes, which it so passes evenly, and for the others the middle of the scout, without the
    /// body's sway. (After the camera has moved, in the frame.)
    /// </summary>
    [DefaultExecutionOrder(600)]
    internal sealed class Spirit : MonoBehaviour
    {
        /// <summary>How far its tail trails along its way, and how far it hangs down (more than the first, or it would go head over heels seen from above).</summary>
        private const float Trails = 0.6f;
        private const float Hangs = 0.9f;
        private const float Width = 0.6f;

        /// <summary>How far from the middle of its circle it flies, and how much it goes up and down; where that middle is: under the eyes, or over the middle of the body.</summary>
        internal const float Reach = 1.35f;
        private const float Swing = 0.2f;
        private const float UnderEyes = 0.1f;
        private const float OverMiddle = 0.45f;

        /// <summary>It swoops in from farther out within the first time, and up and away within the second (once it is done).</summary>
        private const float ComeSeconds = 0.4f;
        private const float ComeFrom = 0.9f;
        internal const float LeaveSeconds = 0.6f;
        private const float LeaveTo = 1.6f;

        private readonly Vector3[] points = new Vector3[20];
        private readonly Vector3[] corners = new Vector3[40];
        private readonly Color[] tints = new Color[40];
        private Mesh body;
        private AudioSource voice;
        private Color tint;
        private float start;
        private float planned;
        private Vector3 middle;

        /// <summary>For the others: how far the body is off its way, softly; and the way the scout looks as it is spun.</summary>
        private Vector3 off;
        private bool followed;
        private float looks;

        /// <summary>They were lying on the ground when it came; and for how long they have been stuck somewhere on their flight.</summary>
        private bool lying;
        private float stuck;

        internal Character Scout { get; private set; }

        /// <summary>Which of the colours it has; how far round it gets ahead of its scout, and spins them (degrees; both above 0 when counterclockwise, seen from above).</summary>
        internal int Colour { get; private set; }
        internal float Lead { get; private set; }
        internal float Spin { get; private set; }

        /// <summary>How long it circles the scout (less than planned if they pass out or die), and how long it has been there.</summary>
        internal float Seconds { get; private set; }
        internal float Age { get; private set; }

        /// <summary>The flight it has its scout on, until it puts them down (or lets go of them); none where there is no room.</summary>
        internal SpiritFlight Flight { get; private set; }

        /// <summary>Its scout has been cured since it came: it does not blind them any more.</summary>
        internal bool Cured;

        /// <summary>Where the tip of its face is, the middle of its head, and the end of its tail.</summary>
        internal Vector3 Face => points[0];
        internal Vector3 Head => points[3];
        internal Vector3 Tail => points[points.Length - 1];

        internal void Begin(Character scout, int colour, int voiced, float lead, float spin, float seconds, float from, SpiritFlight flight)
        {
            Scout = scout;
            Flight = flight;
            looks = scout.data.lookValues.x;
            lying = scout.data.fallSeconds > 0f;
            Colour = colour;
            // (A mesh's colours are taken as they are; a particle's trail turns them into the screen's own space.)
            tint = Colours[colour].linear;
            Seconds = planned = seconds;
            start = from;
            Lead = lead;
            Spin = spin;
            middle = Middle(out _);
            body = new Mesh { name = "UltimateAscent Spirit" };
            body.MarkDynamic();
            Draw();
            body.uv = Enumerable.Range(0, corners.Length).Select(i => new Vector2(i / 2 / (points.Length - 1f), i % 2)).ToArray();
            // From the tail to the face, which so lies over the rest; clockwise to the viewer, for its back is not drawn.
            body.triangles = Enumerable.Range(0, points.Length - 1).Reverse().SelectMany(i => new[] { 2 * i, 2 * i + 2, 2 * i + 1, 2 * i + 1, 2 * i + 2, 2 * i + 3 }).ToArray();
            body.bounds = new Bounds(Vector3.zero, Vector3.one * 6f);
            gameObject.AddComponent<MeshFilter>().sharedMesh = body;
            MeshRenderer drawn = gameObject.AddComponent<MeshRenderer>();
            drawn.sharedMaterial = look;
            drawn.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            drawn.receiveShadows = false;
            AudioClip says = Voice(voiced);
            if (says != null)
            {
                voice = CrabLook.Configure(gameObject.AddComponent<AudioSource>(), HeardWithin);
                voice.clip = says;
                // (Now higher, now lower, but the same for every player: they all start it from the same side.)
                voice.pitch = Mathf.Lerp(0.93f, 1.07f, from / 360f);
                voice.volume = Volume;
                voice.Play();
            }
            Around.Add(this);
        }

        private void OnDestroy()
        {
            Around.Remove(this);
            Destroy(body);
        }

        /// <summary>
        /// Spins its scout: the way they look, and with it the body. Their player's mouse still counts; the others' games spin
        /// their own copy, evenly (told a few times a second how the scout looks now, it would turn in jerks).
        /// </summary>
        private void Update()
        {
            if (Spin == 0f || Age >= Seconds || Scout == null)
            {
                return;
            }
            float turn = Spin * (Spun(Age + Time.deltaTime) - Spun(Age));
            looks = (Rules.Owns(Scout) ? Scout.data.lookValues.x : looks) - turn;
            Scout.data.lookValues.x = looks;
            Scout.RecalculateLookDirections();
        }

        /// <summary>How much of the spin is done after so many seconds, 0 to 1: it gathers pace and slows down within the first and last sixth.</summary>
        private float Spun(float at) => SpiritFlight.Ramped(Mathf.Clamp01(at / planned), 1f / 6f);

        /// <summary>Flies its scout on, in every step of the physics (after the game's own forces).</summary>
        private void FixedUpdate()
        {
            if (Flight == null || Scout == null || Age >= Seconds)
            {
                Flight = null;
                return;
            }
            CharacterData now = Scout.data;
            if (Rules.Owns(Scout))
            {
                stuck = Flight.Off > 2.5f ? stuck + Time.fixedDeltaTime : 0f;
                // Someone has knocked them down or pulls them away, something has hold of them, or the way is blocked.
                if (SpiritFlight.Held(Scout) || Scout.warping || (now.fallSeconds > 0f && !lying) || stuck > 0.2f)
                {
                    Net.SendAll(GloomSpirits.LetGo, Scout.photonView.ViewID);
                    return;
                }
                if (now.isClimbingAnything || now.currentClimbHandle != null)
                {
                    Scout.refs.climbing.StopAnyClimbing();
                }
            }
            if (!now.isGrounded)
            {
                // In the air as after a jump, neither falling yet nor able to jump off.
                now.sinceGrounded = Mathf.Clamp(now.sinceGrounded, NoFall - 0.1f, NoFall);
            }
            Flight.Fly(Scout);
        }

        internal void LetGo() => Flight = null;

        private void LateUpdate()
        {
            if (Scout == null)
            {
                Destroy(gameObject);
                return;
            }
            float before = Age;
            Age += Time.deltaTime;
            if (!Scout.data.fullyConscious)
            {
                Seconds = Mathf.Min(Seconds, before);
            }
            if (before < Seconds && Rules.Owns(Scout))
            {
                ExactStatus.Add(Scout.refs.afflictions, CharacterAfflictions.STATUSTYPE.Cold, ColdPerSecond * (Mathf.Min(Age, Seconds) - before), "spirit");
            }
            // Until they stand again: as it puts them down, or as they land, should it have let go of them before (at the latest as it has faded away).
            if (Rules.Owns(Scout) && Age > Seconds / 2f && (Age < Seconds || (softly && !OnTheirFeet(Scout))) && !Cured)
            {
                BlindCloses = Mathf.Max(0.1f, Seconds / 2f);
                BlindUntil = Time.time + Mathf.Max(0f, Seconds - Age) + BlindAfter - BlindClears;
            }
            if (Age >= Seconds + LeaveSeconds)
            {
                Destroy(gameObject);
                return;
            }
            // On their own screen it moves as their eyes do. For the others it follows the body softly, along the way of their
            // flight if there is one, and stays with one who falls.
            Vector3 now = Middle(out bool eyes), along = Flight != null ? Flight.At(Age) : Vector3.zero;
            Vector3 apart = now - along;
            bool jumped = (Flight != null) != followed || (apart - off).sqrMagnitude > 9f;
            off = jumped ? middle - along : off;
            followed = Flight != null;
            off = eyes || (apart - off).sqrMagnitude > 9f ? apart : Vector3.Lerp(off, apart, 1f - Mathf.Exp(-12f * Time.deltaTime));
            middle = along + off;
            Draw();
        }

        private Vector3 Middle(out bool eyes)
        {
            Vector3 body = Scout.Center;
            Transform camera = MainCamera.instance != null ? MainCamera.instance.transform : null;
            // (Their player may be looking on from elsewhere.)
            eyes = Rules.Owns(Scout) && camera != null && (camera.position - body).sqrMagnitude < 4f;
            return eyes ? camera.position + Vector3.down * UnderEyes : body + Vector3.up * OverMiddle;
        }

        private void Draw()
        {
            Transform camera = MainCamera.instance != null ? MainCamera.instance.transform : null;
            Vector3 face = middle + Way(0f), view = camera != null ? (camera.position - face).normalized : Vector3.back;
            Vector3 down = Vector3.ProjectOnPlane(camera != null ? -camera.up : Vector3.down, view).normalized * Hangs;
            for (int i = 0; i < points.Length; i++)
            {
                float share = i / (points.Length - 1f);
                points[i] = middle + Way(Trails * share) + down * share;
            }
            // One and the same width all along (turned point by point, it would fold where it bends towards the viewer).
            Vector3 wide = Vector3.Cross(face - points[points.Length / 2], view).normalized * (Width / 2f);
            float shown = Mathf.Clamp01(Age / ComeSeconds) * Mathf.Clamp01((Seconds + LeaveSeconds - Age) / LeaveSeconds);
            for (int i = 0; i < points.Length; i++)
            {
                corners[2 * i] = points[i] - face - wide;
                corners[2 * i + 1] = points[i] - face + wide;
                // (Fading out towards the tail, as the game's own do.)
                tints[2 * i] = tints[2 * i + 1] = new Color(tint.r, tint.g, tint.b, shown * (1f - i / (points.Length - 1f)));
            }
            transform.position = face;
            body.vertices = corners;
            body.colors = tints;
            if (voice != null)
            {
                voice.volume = Volume * Mathf.Clamp01((Seconds + LeaveSeconds - Age) / LeaveSeconds);
            }
        }

        /// <summary>Where it is now, from the middle of its circle, so far behind the tip of its face (metres along its way).</summary>
        private Vector3 Way(float behind)
        {
            float flown = Mathf.Abs(Lead) + Mathf.Abs(Spin), at = Age - behind / (Reach * flown * Mathf.Deg2Rad / planned);
            float gone = Mathf.Max(0f, at - Seconds) / LeaveSeconds;
            float reach = Reach + ComeFrom * (1f - Mathf.SmoothStep(0f, 1f, at / ComeSeconds)) + LeaveTo * gone * gone;
            float angle = (start + Lead * Age / planned + Spin * Spun(Age)) * Mathf.Deg2Rad - Mathf.Sign(Lead) * behind / Reach;
            return new Vector3(Mathf.Cos(angle) * reach, Swing * Mathf.Sin(at * 2.6f + start) + LeaveTo * gone * gone, Mathf.Sin(angle) * reach);
        }
    }
}
