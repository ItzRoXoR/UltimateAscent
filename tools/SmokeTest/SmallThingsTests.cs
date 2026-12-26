using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using Peak.Island;
using Photon.Pun;
using UltimateAscent.Core;
using UltimateAscent.Features;
using UnityEngine;

namespace UltimateAscent.SmokeTest;

/// <summary>Two of "Smoother Game"'s small savings: the scout's own face, folded away in first person, and the ravens on the Gloom's perches.</summary>
internal sealed partial class Runner
{
    /// <summary>
    /// "ownface": in first person nobody sees the scout's own face, so its eyes aren't turned nor its mouth moved. Both are as in the game as soon as the
    /// body shows, which it does when the scout passes out: whoever does while they speak keeps their mouth open.
    /// </summary>
    private IEnumerator OwnFaceCheck()
    {
        Character local = Local;
        PlayerEyeLook look = local.GetComponentInChildren<PlayerEyeLook>();
        AnimatedMouth mouth = local.refs.animatedMouth;
        if (look == null || mouth == null || look.eyeRenderers.Length == 0)
        {
            Fail("the scout's own eyes and mouth", $"eyes {look != null}, mouth {mouth != null}");
            yield break;
        }
        int eyes = Shader.PropertyToID("_EyePosition"), foldedAway = Shader.PropertyToID("_VertexGhost");
        Vector2 Shown() => look.eyeRenderers[0].sharedMaterial.GetVector(eyes);
        float Folded() => look.eyeRenderers[0].sharedMaterial.GetFloat(foldedAway);
        bool Talks() => mouth.mouthRenderer.sharedMaterial.GetInt("_UseTalkSprites") == 1;
        Texture Picture() => mouth.mouthRenderer.sharedMaterial.GetTexture("_TalkSprite");
        float[] loud = Enumerable.Repeat(0.6f, 128).ToArray();
        Vector2 straight = local.data.lookValues;

        // How far the eyes that are drawn move, how far those worked out do, and how far apart the two are at most.
        float drawn = 0f, workedOut = 0f, apart = 0f;
        int spoke = 0, frames = 0;
        IEnumerator LookRound(float seconds)
        {
            drawn = workedOut = apart = 0f;
            spoke = frames = 0;
            Vector2 was = Shown(), were = look.eyePos;
            for (float began = Time.time; Time.time < began + seconds;)
            {
                float t = Time.time - began;
                local.data.lookValues = straight + new Vector2(Mathf.Sin(t * 6f) * 50f, Mathf.Sin(t * 4f) * 30f);
                mouth.m_lastSentLocalBuffer = loud;
                yield return new WaitForEndOfFrame();
                frames++;
                drawn = Mathf.Max(drawn, (Shown() - was).magnitude);
                workedOut = Mathf.Max(workedOut, (look.eyePos - were).magnitude);
                apart = Mathf.Max(apart, (Shown() - look.eyePos).magnitude);
                spoke += mouth.isSpeaking ? 1 : 0;
            }
            local.data.lookValues = straight;
        }

        Protect(true);
        yield return new WaitForSeconds(1f);
        yield return LookRound(2f);
        Check("in first person the scout's own eyes are worked out but not turned, for nobody sees them", Folded() > 0.99f && drawn < 0.0001f && workedOut > 0.02f,
            $"folded away {Folded():0.0}; {frames} frames: those drawn moved {drawn:0.0000}, those worked out {workedOut:0.000}; it spoke in {spoke} of them, its mouth shown open {Talks()}");
        SmallSavings.FaceOff = true;
        yield return LookRound(2f);
        Check("with the saving off they turn in every frame, as in the game", drawn > 0.02f && apart < 0.0001f, $"{frames} frames: those drawn moved {drawn:0.000}, at most {apart:0.0000} from those worked out; it spoke in {spoke} of them, its mouth shown open {Talks()}");
        SmallSavings.FaceOff = false;
        yield return LookRound(1f);

        bool spokeLast = false;
        int opened = 0;
        Protect(false);
        try
        {
            local.photonView.RPC("RPCA_PassOut", RpcTarget.All);
            for (float until = Time.time + 8f; Time.time < until && !local.data.fullyPassedOut;)
            {
                if (!local.data.passedOut)
                {
                    mouth.m_lastSentLocalBuffer = loud;
                }
                yield return null;
            }
            spokeLast = mouth.isSpeaking;
            opened = mouth.amplitudeIndex;
            yield return FramesPass(3);
            yield return new WaitForEndOfFrame();
            bool lies = local.data.fullyPassedOut;
            Check("the body of a scout who has passed out shows with its eyes where they look and its mouth as it was, as in the game", lies && Folded() < 0.01f && (Shown() - look.eyePos).magnitude < 0.0001f && Talks() == spokeLast && Picture() == mouth.mouthTextures[opened],
                $"passed out {lies}, folded away {Folded():0.0}; eyes {(Shown() - look.eyePos).magnitude:0.0000} off; it {(spokeLast ? "spoke" : "was silent")}, its mouth shown {(Talks() ? "open" : "shut")} with picture '{(Picture() != null ? Picture().name : "none")}', worked out '{mouth.mouthTextures[opened].name}'");
        }
        finally
        {
            SmallSavings.FaceOff = false;
            Protect(true);
        }

        // A scout alone who lies there for ten seconds is dead.
        ClearStatuses(Afflictions);
        local.photonView.RPC("RPCA_UnPassOut", RpcTarget.All);
        for (float until = Time.time + 6f; Time.time < until && !local.data.fullyConscious;)
        {
            yield return null;
        }
        yield return UntilUp(local);
        yield return new WaitForSeconds(1f);
        yield return LookRound(1f);
        Check("awake again it is folded away as before", Folded() > 0.99f && drawn < 0.0001f, $"folded away {Folded():0.0}; those drawn moved {drawn:0.0000}, those worked out {workedOut:0.000}");
        mouth.m_lastSentLocalBuffer = new float[128];
        yield return new WaitForSeconds(0.5f);
    }

    /// <summary>How often the animations far off are worked out here.</summary>
    private IEnumerator WorkedOutInTurns(string where)
    {
        int all = FarAnimations.Worked;
        float began = Time.time;
        yield return new WaitForSeconds(3f);
        Info($"animations: {where}: worked out in turns", $"{(FarAnimations.Worked - all) / (Time.time - began):0} times a second, of {FarAnimations.Known} known {FarAnimations.Over} over and {FarAnimations.InTurns} in turns");
    }

    /// <summary>
    /// "perchedravens" (a Gloom map): the ravens on the perches far off are worked out in turns and still move; one that a scout comes near flies off with
    /// the engine at it in every frame, and is gone.
    /// </summary>
    private IEnumerator PerchedRavens()
    {
        yield return ToTheGloom();
        VoiceThief[] all = FindObjectsByType<VoiceThief>(FindObjectsSortMode.None);
        if (!Map.InGloom || all.Length == 0)
        {
            Info("the ravens on their perches are skipped", $"{all.Length} in {Map.CurrentPlace}");
            yield break;
        }
        yield return new WaitForSeconds(3f);
        VoiceThief[] far = all.Where(r => r != null && Vector3.Distance(r.transform.position, Local.Center) > 60f).ToArray();
        Transform[] Bones(VoiceThief of) => of.anim.GetComponentsInChildren<Transform>();
        Dictionary<VoiceThief, Quaternion[]> were = far.ToDictionary(r => r, r => Bones(r).Select(b => b.localRotation).ToArray());
        int inTurns = far.Count(r => !r.anim.enabled);
        yield return new WaitForSeconds(2f);
        int move = far.Count(r => r != null && Bones(r).Zip(were[r], (b, q) => Quaternion.Angle(b.localRotation, q)).Any(a => a > 0.05f));
        Check("ravens far off take turns, and still move", far.Length > 5 && inTurns >= far.Length * 0.9f && move >= far.Length * 0.9f, $"{all.Length} ravens, {far.Length} farther than 60 m, {inTurns} of them in turns, {move} moved within 2 s; {FarAnimations.Known} animations known, {FarAnimations.Over} over, {FarAnimations.InTurns} in turns");

        // One with air beside it to come to.
        VoiceThief one = null;
        Vector3 beside = default;
        foreach (VoiceThief raven in all.Where(r => r != null && !r.IsLeaving).OrderBy(r => Vector3.Distance(r.transform.position, Local.Center)))
        {
            foreach (int angle in Enumerable.Range(0, 12))
            {
                Vector3 at = raven.transform.position + Quaternion.Euler(0f, angle * 30f, 0f) * Vector3.forward * 3f + Vector3.up * 1.2f;
                if (!Physics.CheckSphere(at, 1f, HelperFunctions.terrainMapMask, QueryTriggerInteraction.Ignore) && !Physics.Linecast(at, raven.transform.position + Vector3.up * 0.6f, HelperFunctions.terrainMapMask, QueryTriggerInteraction.Ignore))
                {
                    one = raven;
                    beside = at;
                    break;
                }
            }
            if (one != null)
            {
                break;
            }
        }
        if (one == null)
        {
            Fail("a raven with room beside it", $"none of {all.Length}");
            yield break;
        }
        Transform[] body = Bones(one);
        Vector3 sat = one.transform.position;
        Vector3[] places = body.Select(b => b.position).ToArray();
        bool wasInTurns = !one.anim.enabled, leaves = false, plays = false, eachFrame = true, shot = false;
        float went = 0f, left = 0f;
        int seen = 0;
        Local.photonView.RPC("WarpPlayerRPC", RpcTarget.All, beside, false);
        for (float until = Time.time + 12f; Time.time < until && one != null;)
        {
            yield return null;
            if (one == null || !one.IsLeaving)
            {
                continue;
            }
            left = leaves ? left : Time.time;
            leaves = true;
            // (The animation is changed in the frame after it says that it leaves.)
            if (Time.time - left < 0.1f)
            {
                continue;
            }
            seen++;
            plays |= one.anim.GetCurrentAnimatorStateInfo(0).IsName("FlyAway");
            eachFrame &= one.anim.enabled;
            went = Mathf.Max(went, body.Where(b => b != null).Select((b, i) => Vector3.Distance(b.position, places[i])).Max());
            if (!shot && Time.time - left > 0.5f)
            {
                shot = true;
                Screenshot("raven-off-its-perch");
            }
        }
        Check("a raven flies off its perch as a scout comes near, worked out in every frame, and is gone", leaves && plays && eachFrame && seen > 20 && went > 1f && one == null,
            $"at {sat:F0}, in turns before {wasInTurns}; left {leaves}, its flight played {plays}, in every one of {seen} frames {eachFrame}, up to {went:0.0} m off; gone {one == null}, {Time.time - left:0.0} s after it left");
        yield return HangFree();
    }
}
