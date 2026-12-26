using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;
using BepInEx.Bootstrap;
using HarmonyLib;
using Unity.Jobs.LowLevel.Unsafe;
using UnityEngine;
using UnityEngine.SceneManagement;
using AmuletStatues = global::Peak.PropSpawner_AmuletStatues;

namespace UltimateAscent.Features;

/// <summary>
/// "Smoother Game", the small things: work of the game's (and the engine's) that is done over and over for nothing.
/// <list type="bullet">
/// <item>Every sound that goes through the game's voice effects (six in one explosion of dynamite, two in each mushroom zombie)
/// looks through the whole scene, by name, for the Airport as it appears: 8 ms each. It is looked for once a scene.</item>
/// <item>The camera brings the overall volume up after loading, and then goes on setting it to what it is, every frame: 0.1-0.3 ms
/// each time, for the sound engine stops for it. Once it is all the way up, it is left alone.</item>
/// <item>The engine hands its small jobs out to a helper thread on every logical core. On a processor with many, waking them
/// takes longer than the jobs do: with one on every other core the game ran 6-7% faster in flight (a Ryzen 7 with 16: 15 of
/// them against 4-7). While a level loads, all of them are at work.</item>
/// <item>Whatever can sound through the game's voice effects (three things in each scout and each zombie) asks in every frame how far
/// off it is, how closed in, and what stands between, and sets a dozen effects by it, silent or not: a silent one does so four times
/// a second, for all the time since, and so is as it should be when it is heard.</item>
/// <item>Whenever a part of a scout or a zombie touches something (in each step of the physics, for as long as it does) the game has the
/// whole list of the spots it touches written out anew up to five times, to use the first: that alone is asked for, and leaves nothing to clean up.
/// And if what it touches can move, the game climbs up to whoever it belongs to, for one can stand on a crouching scout: only while anybody crouches.</item>
/// <item>Each plant that stings (500 in the Tropics) is called in every frame to count the time since it last did: they look at the clock
/// when somebody touches them.</item>
/// <item>Each spider that waits up in a tree near a scout has the forty points of its thread worked out anew in every frame: only while the
/// thread is in view.</item>
/// <item>What only has to be noticed some time soon is looked at in every frame all the same: whether a scout is near one of the Gloom's 235
/// perches for ravens, whether an item has come near the lava (each has its middle worked out for that, for 0.3 ms in the Citadel with its crucible),
/// whether anybody sees the Scoutmaster (who waits kilometres off), whether a zombie may rise, whether a sound of the place is within reach. These
/// take turns (see <see cref="Every"/>).</item>
/// <item>In first person the scout's own face is folded away, and still its eyes are turned and its mouth is shown shut or open in every frame,
/// and the engine looks at what has changed about them: not while it is folded away.</item>
/// <item>Each look at one of the run's settings first has the setting's name put together from its number: the names are kept.</item>
/// <item>The column of light over each amulet's statue, seen from all over that part of the mountain, is 75 ribbons, each metres wide and drawn through a
/// point every 6 cm: 12,000 points that are handed to the graphics card in every frame. With one every 15 cm they are where they were, to within a millimetre. (With one every 30 cm the fine lines where one is seen edge-on look different from close by.)</item>
/// <item>The engine has a ray go from the camera through the whole mountain in every frame, to tell whatever it meets of the mouse. Nothing
/// in the game listens, so there is no ray (unless some other mod does).</item>
/// </list>
/// </summary>
internal static class SmallSavings
{
    private const string AirportName = "Airport";

    /// <summary>With fewer helper threads than this there are none too many.</summary>
    private const int ManyHelpers = 8;
    private const int FewestHelpers = 4, MostHelpers = 8;

    private static GameObject airport;
    private static int lookedIn = -1;

    /// <summary>The number of helper threads this mod has set (0: the engine's own).</summary>
    private static int helpers;

    /// <summary>For the tests: how often the scene was looked through for the Airport, and how often it needn't be.</summary>
    internal static int LookedForAirport, KnewAirport;

    [HarmonyPatch]
    private static class AirportOnce
    {
        private static IEnumerable<MethodBase> TargetMethods()
        {
            yield return AccessTools.Method(typeof(VoiceObscuranceFilter), nameof(VoiceObscuranceFilter.Start));
            yield return AccessTools.Method(typeof(AmbienceAudio), nameof(AmbienceAudio.Start));
        }

        private static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
        {
            MethodInfo look = AccessTools.Method(typeof(GameObject), nameof(GameObject.Find), new[] { typeof(string) });
            return instructions.Select(i => i.Calls(look) ? new CodeInstruction(i) { operand = AccessTools.Method(typeof(SmallSavings), nameof(Find)) } : i);
        }
    }

    private static GameObject Find(string name)
    {
        if (name != AirportName || !Plugin.SmootherGame.Value)
        {
            return GameObject.Find(name);
        }
        int here = SceneManager.GetActiveScene().handle;
        if (here != lookedIn)
        {
            lookedIn = here;
            airport = GameObject.Find(name);
            LookedForAirport++;
        }
        else
        {
            KnewAirport++;
        }
        return airport;
    }

    [HarmonyPatch(typeof(MainCamera), nameof(MainCamera.Update))]
    private static class VolumeAllTheWayUp
    {
        private static bool Prefix()
        {
            if (!Plugin.SmootherGame.Value)
            {
                return true;
            }
            float volume = AudioListener.volume;
            if (volume != 1f && Mathf.Abs(1f - volume) < 0.002f)
            {
                // (It comes ever closer and never gets there; nobody hears a five-hundredth.)
                AudioListener.volume = volume = 1f;
            }
            return volume != 1f;
        }
    }

    /// <summary>How often a silent one is brought up to date (s).</summary>
    private const float SilentEvery = 0.25f;

    private sealed class Effects
    {
        internal AudioSource source;
        internal float waited;
    }

    private static readonly ConditionalWeakTable<VoiceObscuranceFilter, Effects> effects = new ConditionalWeakTable<VoiceObscuranceFilter, Effects>();

    /// <summary>The time the voice effects being worked out stand for.</summary>
    private static float elapsed;

    /// <summary>For the tests: these as in the game; and how often the effects of a silent one were left as they are.</summary>
    internal static bool EffectsOff, ContactsOff;
    internal static int SilentLeft;

    [HarmonyPatch(typeof(VoiceObscuranceFilter), nameof(VoiceObscuranceFilter.Update))]
    private static class HeardOnly
    {
        [HarmonyPriority(Priority.Last)]
        private static bool Prefix(VoiceObscuranceFilter __instance, bool __runOriginal)
        {
            elapsed = Time.deltaTime;
            if (!__runOriginal || !Plugin.SmootherGame.Value || EffectsOff)
            {
                return __runOriginal;
            }
            if (!effects.TryGetValue(__instance, out Effects known))
            {
                known = new Effects { source = (__instance.lowPass != null ? __instance.lowPass.gameObject : __instance.gameObject).GetComponent<AudioSource>() };
                effects.Add(__instance, known);
            }
            known.waited += elapsed;
            if (known.source != null && known.waited < SilentEvery && !known.source.isPlaying)
            {
                SilentLeft++;
                return false;
            }
            elapsed = known.waited;
            known.waited = 0f;
            return true;
        }
    }

    /// <summary>The voice effects go by the time since they were last worked out.</summary>
    [HarmonyPatch]
    private static class HeardAllTheTimeSince
    {
        private static IEnumerable<MethodBase> TargetMethods()
        {
            foreach (string name in new[] { nameof(VoiceObscuranceFilter.Update), nameof(VoiceObscuranceFilter.LerpLowPass), nameof(VoiceObscuranceFilter.LerpHighPass), nameof(VoiceObscuranceFilter.LerpToNoEcho) })
            {
                yield return AccessTools.Method(typeof(VoiceObscuranceFilter), name);
            }
        }

        private static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
        {
            MethodInfo time = AccessTools.PropertyGetter(typeof(Time), nameof(Time.deltaTime));
            return instructions.Select(i => i.Calls(time) ? new CodeInstruction(i) { operand = AccessTools.Method(typeof(SmallSavings), nameof(Elapsed)) } : i);
        }
    }

    private static float Elapsed() => elapsed;

    [HarmonyPatch(typeof(CharacterMovement), nameof(CharacterMovement.OnCollision))]
    private static class FirstContact
    {
        private static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
        {
            MethodInfo all = AccessTools.PropertyGetter(typeof(Collision), nameof(Collision.contacts));
            return instructions.Select(i => i.Calls(all) ? new CodeInstruction(i) { opcode = OpCodes.Call, operand = AccessTools.Method(typeof(SmallSavings), nameof(Contacts)) } : i);
        }
    }

    /// <summary>The physics step it was last looked at whether anybody crouches, and whether somebody did.</summary>
    private static float crouchingAsOf = -1f;
    private static bool somebodyCrouches;

    [HarmonyPatch(typeof(CharacterMovement), nameof(CharacterMovement.StandOnPlayer))]
    private static class NobodyToStandOn
    {
        private static bool Prefix(ref bool __result)
        {
            if (!Plugin.SmootherGame.Value || ContactsOff || SomebodyCrouches())
            {
                return true;
            }
            __result = false;
            return false;
        }
    }

    private static bool SomebodyCrouches()
    {
        if (Time.fixedTime != crouchingAsOf)
        {
            crouchingAsOf = Time.fixedTime;
            somebodyCrouches = AnyCrouches(Character.AllCharacters) || AnyCrouches(Character.AllBotCharacters);
        }
        return somebodyCrouches;
    }

    private static bool AnyCrouches(List<Character> characters)
    {
        foreach (Character character in characters)
        {
            if (character != null && character.data != null && character.data.isCrouching)
            {
                return true;
            }
        }
        return false;
    }

    /// <summary>For the tests: the scout's own face kept up to date, as in the game.</summary>
    internal static bool FaceOff;

    /// <summary>What folds a scout's looks away.</summary>
    private static readonly int FoldedAway = Shader.PropertyToID("_VertexGhost");
    private static bool ownFaceFolded;
    private static float ownFaceLookAgain;

    /// <summary>The face being worked out is folded away: its looks aren't told.</summary>
    private static bool folded;

    /// <summary>What the own mouth would show by now, were it not folded away.</summary>
    private static bool mouthBehind;
    private static int mouthTalks;
    private static Texture mouthPicture;

    private static bool OwnFaceFolded(Character character)
    {
        if (!Plugin.SmootherGame.Value || FaceOff || character == null || !character.IsLocal || character.refs.hideTheBody == null || character.refs.hideTheBody.isShowing)
        {
            return false;
        }
        if (Time.unscaledTime >= ownFaceLookAgain)
        {
            // (Another mod may show the body all the same.)
            ownFaceLookAgain = Time.unscaledTime + 0.5f;
            Renderer[] eyes = character.refs.customization != null && character.refs.customization.refs != null ? character.refs.customization.refs.EyeRenderers : null;
            Material looks = eyes != null && eyes.Length > 0 && eyes[0] != null ? eyes[0].sharedMaterial : null;
            ownFaceFolded = looks != null && looks.HasFloat(FoldedAway) && looks.GetFloat(FoldedAway) > 0.99f;
        }
        return ownFaceFolded;
    }

    /// <summary>Where they look is still worked out, so that they look there at once as they are seen.</summary>
    [HarmonyPatch(typeof(PlayerEyeLook), nameof(PlayerEyeLook.Update))]
    private static class OwnEyes
    {
        private static void Prefix(PlayerEyeLook __instance) => folded = OwnFaceFolded(__instance.localCharacter);

        private static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions) => UnlessFolded(instructions);
    }

    /// <summary>How loud the scout speaks is still worked out: other scouts look at whoever does.</summary>
    [HarmonyPatch(typeof(AnimatedMouth), nameof(AnimatedMouth.ProcessMicData))]
    private static class OwnMouth
    {
        private static void Prefix(AnimatedMouth __instance)
        {
            folded = !__instance.isGhost && OwnFaceFolded(__instance.character);
            if (mouthBehind && !folded && !__instance.isGhost && __instance.character != null && __instance.character.IsLocal && __instance.mouthRenderer != null)
            {
                // (Whoever passes out keeps the face they made.)
                mouthBehind = false;
                Material looks = __instance.mouthRenderer.material;
                looks.SetInt("_UseTalkSprites", mouthTalks);
                looks.SetTexture("_TalkSprite", mouthPicture);
            }
        }

        private static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions) => UnlessFolded(instructions);
    }

    private static IEnumerable<CodeInstruction> UnlessFolded(IEnumerable<CodeInstruction> instructions)
    {
        MethodInfo looks = AccessTools.PropertyGetter(typeof(Renderer), nameof(Renderer.material));
        MethodInfo look = AccessTools.Method(typeof(Material), nameof(Material.SetVector), new[] { typeof(int), typeof(Vector4) });
        MethodInfo number = AccessTools.Method(typeof(Material), nameof(Material.SetInt), new[] { typeof(string), typeof(int) });
        MethodInfo picture = AccessTools.Method(typeof(Material), nameof(Material.SetTexture), new[] { typeof(string), typeof(Texture) });
        foreach (CodeInstruction instruction in instructions)
        {
            string instead = instruction.Calls(looks) ? nameof(LooksOf) : instruction.Calls(look) ? nameof(TurnEye) : instruction.Calls(number) ? nameof(TellMouth) : instruction.Calls(picture) ? nameof(ShowMouth) : null;
            yield return instead == null ? instruction : new CodeInstruction(instruction) { opcode = OpCodes.Call, operand = AccessTools.Method(typeof(SmallSavings), instead) };
        }
    }

    private static Material LooksOf(Renderer part) => folded ? null : part.material;

    private static void TurnEye(Material looks, int what, Vector4 to)
    {
        if (!folded)
        {
            looks.SetVector(what, to);
        }
    }

    private static void TellMouth(Material looks, string name, int value)
    {
        if (!folded)
        {
            looks.SetInt(name, value);
            return;
        }
        mouthBehind = true;
        mouthTalks = value;
    }

    private static void ShowMouth(Material looks, string name, Texture picture)
    {
        if (!folded)
        {
            looks.SetTexture(name, picture);
            return;
        }
        mouthPicture = picture;
    }

    /// <summary>A sleeping creature (no scout within 50 m) is out of sight: it isn't put on the ground anew in every frame.</summary>
    [HarmonyPatch(typeof(Mob), nameof(Mob.LateUpdate))]
    private static class NotWhileAsleep
    {
        private static bool Prefix(Mob __instance) => !__instance.sleeping || !Plugin.SmootherGame.Value;
    }

    /// <summary>...nor looked at whether it has been cooked, but in every eighth.</summary>
    [HarmonyPatch(typeof(MobItem), nameof(MobItem.Update))]
    private static class SeldomWhileAsleep
    {
        private static bool Prefix(MobItem __instance) => __instance.mob == null || !__instance.mob.sleeping || __instance.syncer.shouldSync || (Time.frameCount + __instance.GetInstanceID() & 7) == 0 || !Plugin.SmootherGame.Value;
    }

    /// <summary>For the tests: what takes turns is looked at in every frame, as in the game; and the settings' names put together each time.</summary>
    internal static bool TurnsOff, NamesOff;

    /// <summary>What takes turns has its own in one of so many frames: at least eleven times a second. (Halves of each other, so that none is left out when the frames grow longer or shorter.)</summary>
    internal static int Every
    {
        get
        {
            float took = Time.deltaTime;
            return took < 0.011f ? 8 : took < 0.022f ? 4 : 2;
        }
    }

    private static bool Waits(UnityEngine.Object who) => ((Time.frameCount + (who.GetInstanceID() >> 1)) & (Every - 1)) != 0 && !TurnsOff && Plugin.SmootherGame.Value;

    /// <summary>A perch looks whether a scout comes near its raven, and whether another may settle there.</summary>
    [HarmonyPatch(typeof(Peak.Island.RavenPerch), nameof(Peak.Island.RavenPerch.Update))]
    private static class PerchesInTurns
    {
        private static bool Prefix(Peak.Island.RavenPerch __instance) => !Waits(__instance);
    }

    /// <summary>With something in it lava counts the time in every frame, as in the game.</summary>
    [HarmonyPatch(typeof(Lava), nameof(Lava.TryCookItems))]
    private static class LavaWithNothingInIt
    {
        private static bool Prefix(Lava __instance) => __instance.itemToCookTime.Count > 0 || !Waits(__instance);
    }

    [HarmonyPatch(typeof(ZombieManager), nameof(ZombieManager.Update))]
    private static class ZombiesRiseInTurns
    {
        [HarmonyPriority(Priority.First)]
        private static bool Prefix(ZombieManager __instance) => !Waits(__instance);
    }

    [HarmonyPatch(typeof(Peak.EnvironmentLoopHelper), nameof(Peak.EnvironmentLoopHelper.Update))]
    private static class SoundsOfThePlace
    {
        private static bool Prefix(Peak.EnvironmentLoopHelper __instance) => !Waits(__instance);
    }

    /// <summary>
    /// The Scoutmaster while after nobody, and more than a hundred metres from everybody: up to three rays for each scout, right through the
    /// mountain. (Nobody does, says each look left out; the game only goes by whether anybody has for half a second.)
    /// </summary>
    [HarmonyPatch]
    private static class NobodySeesTheScoutmaster
    {
        private static IEnumerable<MethodBase> TargetMethods()
        {
            yield return AccessTools.Method(typeof(Scoutmaster), nameof(Scoutmaster.AnyoneCanSeeMe));
            yield return AccessTools.Method(typeof(Scoutmaster), nameof(Scoutmaster.GetPlayerWhoSeesMe));
        }

        private static bool Prefix(Scoutmaster __instance) => !Waits(__instance) || __instance.currentTarget != null || !FarFromAll(__instance.character.Center);
    }

    private static bool FarFromAll(Vector3 place)
    {
        foreach (Character scout in Character.AllCharacters)
        {
            if (scout != null && !scout.isBot && (scout.Center - place).sqrMagnitude < 100f * 100f)
            {
                return false;
            }
        }
        return true;
    }

    /// <summary>(Their numbers go from 100 to 80030.)</summary>
    private static readonly Dictionary<int, string> names = Enum.GetValues(typeof(RunSettings.SETTINGTYPE)).Cast<RunSettings.SETTINGTYPE>().GroupBy(s => (int)s).ToDictionary(g => g.Key, g => g.First().ToString());

    [HarmonyPatch(typeof(RunSettings), nameof(RunSettings.GetValue), typeof(RunSettings.SETTINGTYPE), typeof(bool))]
    private static class SettingsByName
    {
        private static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
        {
            List<CodeInstruction> all = instructions.ToList();
            MethodInfo text = AccessTools.Method(typeof(object), nameof(ToString));
            for (int i = 1; i < all.Count; i++)
            {
                if (all[i].opcode == OpCodes.Callvirt && Equals(all[i].operand, text) && all[i - 1].opcode == OpCodes.Constrained)
                {
                    all[i - 1].opcode = OpCodes.Nop;
                    all[i - 1].operand = null;
                    all[i].opcode = OpCodes.Call;
                    all[i].operand = AccessTools.Method(typeof(SmallSavings), nameof(NameOf));
                }
            }
            return all;
        }
    }

    private static string NameOf(ref RunSettings.SETTINGTYPE setting) => !NamesOff && names.TryGetValue((int)setting, out string name) ? name : setting.ToString();

    /// <summary>For the tests: the spiders' threads as in the game; and how often one was left as it hangs.</summary>
    internal static bool ThreadsOff;
    internal static int ThreadsLeft;

    /// <summary>
    /// The thread of a spider that waits, out of view. (It ends where the spider is, so the engine knows whether any of it is in view; and
    /// whatever the spider does then, it is drawn as ever.)
    /// </summary>
    [HarmonyPatch(typeof(Spider), nameof(Spider.LateUpdate))]
    private static class UnseenThreads
    {
        private static bool Prefix(Spider __instance)
        {
            LineRenderer line = __instance.line;
            if (!Plugin.SmootherGame.Value || ThreadsOff || __instance.spiderState != Spider.SpiderState.Idle || __instance._stunnedTime > 0f || !line.enabled || line.isVisible
                || (line.GetPosition(line.positionCount - 1) - __instance.spiderButt.position).sqrMagnitude > 0.04f)
            {
                return true;
            }
            ThreadsLeft++;
            __instance.TestAchievement();
            return false;
        }
    }

    private static readonly ContactPoint[] first = new ContactPoint[1];

    /// <summary>The spots where they touch, as far as the game looks at them: the first.</summary>
    private static ContactPoint[] Contacts(Collision touch)
    {
        if (!Plugin.SmootherGame.Value || ContactsOff || touch.contactCount == 0)
        {
            return touch.contacts;
        }
        first[0] = touch.GetContact(0);
        return first;
    }

    /// <summary>For the tests: the ray for the mouse as in the game; and whether there is none now.</summary>
    internal static bool MouseOff;
    internal static bool NoRay => still != null;

    /// <summary>The camera whose ray is left out, and what it met before.</summary>
    private static Camera still;
    private static int met;
    private static bool? listened;

    private static void NoRayForTheMouse()
    {
        Camera view = MainCamera.instance != null && Plugin.SmootherGame.Value && !MouseOff ? MainCamera.instance.cam : null;
        if (view == still)
        {
            return;
        }
        if (still != null)
        {
            still.eventMask = met;
            still = null;
        }
        if (view != null && view.eventMask != 0 && !SomebodyListens())
        {
            met = view.eventMask;
            view.eventMask = 0;
            still = view;
        }
    }

    /// <summary>Whether a script of any mod's wants to be told of the mouse (OnMouseDown and its like). The game has none.</summary>
    private static bool SomebodyListens()
    {
        if (listened == null)
        {
            listened = false;
            foreach (Assembly mod in Chainloader.PluginInfos.Values.Where(p => p.Instance != null).Select(p => p.Instance.GetType().Assembly).Distinct())
            {
                foreach (Type type in AccessTools.GetTypesFromAssembly(mod))
                {
                    try
                    {
                        if (typeof(MonoBehaviour).IsAssignableFrom(type) && type.GetMethods(AccessTools.allDeclared).Any(m => m.Name.StartsWith("OnMouse", StringComparison.Ordinal)))
                        {
                            listened = true;
                            Plugin.Debug($"The ray for the mouse stays: {type.FullName} listens");
                            return true;
                        }
                    }
                    catch (Exception)
                    {
                        // (Written for a mod that isn't there.)
                    }
                }
            }
        }
        return listened.Value;
    }

    /// <summary>The plants that don't count by themselves, and since when.</summary>
    private static readonly Dictionary<StatusTrigger, float> plants = new Dictionary<StatusTrigger, float>();

    /// <summary>For the tests: the plants as in the game; and how many rest.</summary>
    internal static bool PlantsOff;
    internal static int PlantsAtRest => plants.Count;

    /// <summary>(The engine tells a script that rests of what touches it all the same.)</summary>
    [HarmonyPatch(typeof(StatusTrigger), nameof(StatusTrigger.Update))]
    private static class PlantsRest
    {
        private static void Postfix(StatusTrigger __instance)
        {
            if (Plugin.SmootherGame.Value && !PlantsOff)
            {
                LookAtTheClock(__instance);
                __instance.enabled = false;
                plants[__instance] = Time.time;
            }
        }
    }

    [HarmonyPatch(typeof(StatusTrigger), nameof(StatusTrigger.OnTriggerEnter))]
    private static class PlantsLookAtTheClock
    {
        [HarmonyPriority(Priority.First)]
        private static void Prefix(StatusTrigger __instance) => LookAtTheClock(__instance);
    }

    private static void LookAtTheClock(StatusTrigger plant)
    {
        if (plants.TryGetValue(plant, out float since))
        {
            plant.counter += Time.time - since;
            plants[plant] = Time.time;
        }
    }

    private static void WakePlants()
    {
        foreach (KeyValuePair<StatusTrigger, float> plant in plants)
        {
            if (plant.Key != null)
            {
                plant.Key.counter += Time.time - plant.Value;
                plant.Key.enabled = true;
            }
        }
        plants.Clear();
    }

    /// <summary>How far apart the points are at least that the light over an amulet's statue is drawn through (the game: 0.2; it is made small: 0.5 is 15 cm).</summary>
    internal const float LightPointsApart = 0.5f;

    /// <summary>The ribbons of light over the statues, and how far apart the game has their points.</summary>
    private static readonly List<(ParticleSystem light, float apart)> lights = new List<(ParticleSystem, float)>();
    private static bool lightsLean;

    /// <summary>For the tests: the light over the statues as in the game.</summary>
    internal static bool LightsOff;
    internal static IEnumerable<ParticleSystem> Lights => lights.Select(l => l.light).Where(l => l != null);

    internal static void Listen() => SceneManager.sceneLoaded += (scene, _) =>
    {
        try
        {
            lights.RemoveAll(l => l.light == null);
            foreach (AmuletStatues statues in UnityEngine.Object.FindObjectsByType<AmuletStatues>(FindObjectsInactive.Include, FindObjectsSortMode.None))
            {
                foreach (ParticleSystem light in statues.GetComponentsInChildren<ParticleSystem>(true))
                {
                    ParticleSystem.TrailModule ribbons = light.trails;
                    if (ribbons.enabled && ribbons.minVertexDistance < LightPointsApart && !lights.Exists(l => l.light == light))
                    {
                        lights.Add((light, ribbons.minVertexDistance));
                        lightsLean = false;
                    }
                }
            }
        }
        catch (Exception ex)
        {
            // (Others listen to the engine's word here too.)
            Plugin.Log.LogError($"Looking through '{scene.name}' for the light over the statues failed: {ex}");
        }
    };

    private static void LeanLights(bool lean)
    {
        lightsLean = lean;
        foreach ((ParticleSystem light, float apart) in lights)
        {
            if (light != null)
            {
                ParticleSystem.TrailModule ribbons = light.trails;
                ribbons.minVertexDistance = lean ? LightPointsApart : apart;
            }
        }
    }

    /// <summary>(The new map's may rest already: only what is gone goes.)</summary>
    internal static void Reset()
    {
        foreach (StatusTrigger gone in plants.Keys.Where(p => p == null).ToList())
        {
            plants.Remove(gone);
        }
    }

    /// <summary>Every frame.</summary>
    internal static void Tick()
    {
        if (plants.Count > 0 && (PlantsOff || !Plugin.SmootherGame.Value))
        {
            WakePlants();
        }
        if (lights.Count > 0 && lightsLean != (Plugin.SmootherGame.Value && !LightsOff))
        {
            LeanLights(!lightsLean);
        }
        NoRayForTheMouse();
        int wanted = 0;
        if (Plugin.SmootherGame.Value && !LoadingScreenHandler.loading && Character.localCharacter != null && JobsUtility.JobWorkerMaximumCount >= ManyHelpers)
        {
            wanted = Mathf.Clamp(Environment.ProcessorCount / 2 - 1, FewestHelpers, MostHelpers);
        }
        if (wanted == helpers)
        {
            return;
        }
        if (wanted > 0 && helpers == 0 && JobsUtility.JobWorkerCount != JobsUtility.JobWorkerMaximumCount)
        {
            // Somebody else has set it: it is theirs.
            return;
        }
        helpers = wanted;
        if (wanted > 0)
        {
            JobsUtility.JobWorkerCount = wanted;
        }
        else
        {
            JobsUtility.ResetJobWorkerCount();
        }
    }

    /// <summary>The engine's own number of helper threads again, and the plants count by themselves.</summary>
    internal static void GiveBack()
    {
        WakePlants();
        LeanLights(false);
        if (still != null)
        {
            still.eventMask = met;
            still = null;
        }
        if (helpers != 0)
        {
            helpers = 0;
            JobsUtility.ResetJobWorkerCount();
        }
    }
}
