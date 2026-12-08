using System.Collections.Generic;
using UnityEngine;

namespace Shooter
{
    /// <summary>
    /// First-person arms: a headless soldier body attached to the camera whose hands are
    /// placed on the current weapon every frame, so the gun is visibly held.
    /// Each weapon has a right and left grip transform: its position is where the wrist goes,
    /// its forward axis is where the fingers point, and its up axis is the back of the hand.
    /// </summary>
    public class FirstPersonArms : MonoBehaviour
    {
        public Transform body;
        public Transform rightUpperArm, rightForearm, rightHand;
        public Transform leftUpperArm, leftForearm, leftHand;
        public Transform head;

        [Tooltip("How far the fingers curl around the weapon, in degrees per joint.")]
        public float fingerCurl = 48f;

        private readonly List<Transform> armBones = new List<Transform>();
        private readonly List<Quaternion> armBind = new List<Quaternion>();
        private readonly List<Transform> fingerBones = new List<Transform>();
        private readonly List<Quaternion> fingerBind = new List<Quaternion>();
        private readonly List<Vector3> fingerAxis = new List<Vector3>();
        private Quaternion rightHandBasis = Quaternion.identity;
        private Quaternion leftHandBasis = Quaternion.identity;

        private void Awake()
        {
            // The body is in its rest pose here (arms out, palms down), which defines the hand axes.
            Vector3 palmNormal = body != null ? -body.up : Vector3.down;
            rightHandBasis = HandBasis(rightHand, palmNormal);
            leftHandBasis = HandBasis(leftHand, palmNormal);
            Collect(rightUpperArm, palmNormal);
            Collect(leftUpperArm, palmNormal);

        }

        /// <summary>The hand's own orientation, expressed as "fingers forward, back of hand up" in its local space.</summary>
        private static Quaternion HandBasis(Transform hand, Vector3 palmNormal)
        {
            if (hand == null) return Quaternion.identity;
            Transform middle = null;
            foreach (Transform child in hand.GetComponentsInChildren<Transform>(true))
                if (child.name.EndsWith("Finger2")) { middle = child; break; }
            Vector3 fingers = middle != null ? (middle.position - hand.position).normalized : hand.right;
            Quaternion world = Quaternion.LookRotation(fingers, -palmNormal);
            return Quaternion.Inverse(hand.rotation) * world;
        }

        private void Collect(Transform root, Vector3 palmNormal)
        {
            if (root == null) return;
            foreach (Transform bone in root.GetComponentsInChildren<Transform>(true))
            {
                if (!bone.name.Contains("Finger"))
                {
                    armBones.Add(bone);
                    armBind.Add(bone.localRotation);
                    continue;
                }

                // Curl axis: turns the finger from pointing straight toward the palm.
                Vector3 along = bone.childCount > 0 ? bone.GetChild(0).position - bone.position : bone.position - bone.parent.position;
                Vector3 axis = Vector3.Cross(along.normalized, palmNormal);
                if (axis.sqrMagnitude < 1e-6f) axis = bone.forward;
                fingerBones.Add(bone);
                fingerBind.Add(bone.localRotation);
                fingerAxis.Add(bone.InverseTransformDirection(axis.normalized));
            }
        }

        private void LateUpdate()
        {
            // There is no animation on this body, so start from the rest pose every frame.
            for (int i = 0; i < armBones.Count; i++) armBones[i].localRotation = armBind[i];

            WeaponController weapons = WeaponController.Instance;
            WeaponController.Weapon weapon = weapons != null ? weapons.Current : null;
            if (weapon == null) return;

            Vector3 down = -transform.up;
            // While a grenade is held, the right hand leaves the weapon and holds it.
            Transform rightGrip = weapons.GrenadeGrip != null ? weapons.GrenadeGrip : weapon.rightGrip;
            if (rightGrip != null && rightHand != null)
            {
                SoldierRig.SolveArm(rightUpperArm, rightForearm, rightHand, rightGrip.position, down + transform.right * 0.7f - transform.forward * 0.2f);
                rightHand.rotation = rightGrip.rotation * Quaternion.Inverse(rightHandBasis);
            }
            if (weapon.leftGrip != null && leftHand != null)
            {
                SoldierRig.SolveArm(leftUpperArm, leftForearm, leftHand, weapon.leftGrip.position, down - transform.right * 0.7f - transform.forward * 0.2f);
                leftHand.rotation = weapon.leftGrip.rotation * Quaternion.Inverse(leftHandBasis);
            }

            // Curl the fingers around the grip; thumbs curl less.
            for (int i = 0; i < fingerBones.Count; i++)
            {
                float amount = fingerBones[i].name.Contains("Finger0") ? fingerCurl * 0.3f : fingerCurl;
                fingerBones[i].localRotation = fingerBind[i] * Quaternion.AngleAxis(amount, fingerAxis[i]);
            }
        }
    }
}
