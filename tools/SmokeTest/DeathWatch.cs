using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using Photon.Pun;
using UnityEngine;

namespace UltimateAscent.SmokeTest;

internal sealed partial class Runner
{
    /// <summary>
    /// The scout dies by the game's own call, its player watches another one (a stand-in kept well where it stands, with 60%
    /// of its stamina), and it is revived where it stood.
    /// </summary>
    private sealed class DeathWatch
    {
        internal const float Stamina = 0.6f;

        private static readonly System.Reflection.MethodInfo turnTo = AccessTools.PropertySetter(typeof(MainCameraMovement), "specCharacter");

        internal readonly StandIn Other = new StandIn();

        /// <summary>Noted down every frame while it waits.</summary>
        internal Action EachFrame = () => { };

        /// <summary>When the scout last died, whether its player then watched the other one, and how full the bar on the screen was.</summary>
        internal float Died;
        internal bool Watching;
        internal float Share;

        private readonly Character local;
        private readonly Vector3 beside;
        private readonly HashSet<Skelleton> bones = new HashSet<Skelleton>(Bones());

        internal DeathWatch(Character scout)
        {
            local = scout;
            beside = scout.Center;
        }

        /// <summary>Where the other one stands.</summary>
        internal Vector3 Place => beside + local.data.lookDirection_Flat.normalized * 3f + Vector3.up * 0.5f;

        private static Skelleton[] Bones() => UnityEngine.Object.FindObjectsByType<Skelleton>(FindObjectsSortMode.None);

        internal IEnumerator Wait(float seconds, Func<bool> until = null)
        {
            for (float end = Time.time + seconds; Time.time < end && (until == null || !until());)
            {
                Other.Stay();
                Array.Clear(Other.Scout.refs.afflictions.currentStatuses, 0, Other.Scout.refs.afflictions.currentStatuses.Length);
                Other.Scout.data.passedOut = Other.Scout.data.fullyPassedOut = false;
                Other.Scout.data.deathTimer = 0f;
                Other.Scout.data.currentStamina = Stamina;
                yield return null;
                EachFrame();
            }
        }

        internal void Die(bool zombie = false)
        {
            Died = Time.time;
            if (zombie)
            {
                local.FinishZombifying();
            }
            else
            {
                local.photonView.RPC("RPCA_Die", RpcTarget.All);
            }
        }

        /// <summary>Dead, the game's view stays with the scout for 2.5 s; then on to the other one.</summary>
        internal IEnumerator WatchOther()
        {
            yield return Wait(6f, () => !local.data.canBeSpectated);
            turnTo.Invoke(null, new object[] { Other.Scout });
            yield return Wait(3.5f);
            Watching = local.data.dead && local.IsGhost && MainCameraMovement.IsSpectating && Character.observedCharacter == Other.Scout;
            Share = GUIManager.instance.bar.staminaBar.sizeDelta.x / GUIManager.instance.bar.fullBar.sizeDelta.x;
        }

        internal IEnumerator Revive()
        {
            Back();
            yield return Wait(10f, () => local.data.fullyConscious && !local.warping && Character.observedCharacter == local);
            yield return Wait(1.5f);
        }

        private void Back() => local.photonView.RPC("RPCA_ReviveAtPosition", RpcTarget.All, beside, false, -1);

        /// <summary>The scout alive again, the other one and the bones of the deaths gone.</summary>
        internal void End()
        {
            if (local.data.dead)
            {
                Back();
            }
            Other.Remove();
            foreach (Skelleton left in Bones().Where(b => !bones.Contains(b)))
            {
                UnityEngine.Object.Destroy(left.gameObject);
            }
        }
    }
}
