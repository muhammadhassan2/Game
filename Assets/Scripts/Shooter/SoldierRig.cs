using UnityEngine;

namespace Shooter
{
    /// <summary>
    /// Visual rig for a soldier: keeps the animated body in place over the moving agent,
    /// rests the feet on the ground, raises the rifle to aim, places both hands on it,
    /// and turns the body into a physics ragdoll when the soldier is killed.
    /// </summary>
    public class SoldierRig : MonoBehaviour
    {
        [Header("Body")]
        public Animator animator;
        public SkinnedMeshRenderer body;
        public Transform model;
        /// <summary>Skeleton root. Its forward travel in the run clip is removed so the body does not slide away and snap back.</summary>
        public Transform rootBone;
        /// <summary>Ground speed the run clip was captured at, used to match foot speed to movement.</summary>
        public float runClipSpeed = 3.06f;

        [Header("Rifle hold")]
        public Transform rifle;
        public Transform rightGrip;
        public Transform leftGrip;
        public Transform rightUpperArm, rightForearm, rightHand;
        public Transform leftUpperArm, leftForearm, leftHand;

        [Header("Ragdoll bones")]
        public Transform pelvis, chest, head;
        public Transform rightThigh, rightCalf, rightFoot;
        public Transform leftThigh, leftCalf, leftFoot;

        private bool ragdolled;
        private bool aiming;
        private Vector3 aimPoint;
        private float aimWeight;
        private Vector3 carryLocalPosition;
        private Quaternion carryLocalRotation;
        private float groundOffset;

        private void Awake()
        {
            if (rifle != null)
            {
                carryLocalPosition = rifle.localPosition;
                carryLocalRotation = rifle.localRotation;
            }
        }

        /// <summary>Tells the rig whether to shoulder the rifle and where to point it.</summary>
        public void SetAim(bool aim, Vector3 point)
        {
            aiming = aim;
            aimPoint = point;
        }

        /// <summary>Plays the run clip faster or slower so the feet match the real movement speed.</summary>
        public void SetMoveSpeed(float speed, bool running)
        {
            if (animator == null || ragdolled) return;
            animator.speed = running ? Mathf.Clamp(speed / Mathf.Max(0.1f, runClipSpeed), 0.6f, 1.5f) : 1f;
        }

        private void LateUpdate()
        {
            if (ragdolled) return;

            // The animation clip carries forward travel on the skeleton root; movement is driven
            // by the navigation agent instead, so keep the skeleton centred over the soldier.
            if (rootBone != null)
            {
                Vector3 local = rootBone.localPosition;
                local.x = 0f;
                local.z = 0f;
                rootBone.localPosition = local;
            }

            // Rest the feet on the real ground under the soldier (the navigation mesh is only approximate).
            if (model != null)
            {
                float target = 0f;
                Vector3 origin = transform.position + Vector3.up * 1.2f;
                if (Physics.Raycast(origin, Vector3.down, out RaycastHit hit, 3f, 1, QueryTriggerInteraction.Ignore) &&
                    hit.collider.GetComponentInParent<Enemy>() == null && hit.collider.GetComponentInParent<PlayerController>() == null)
                    target = Mathf.Clamp(hit.point.y - transform.position.y, -0.5f, 0.5f);
                groundOffset = Mathf.Lerp(groundOffset, target, 10f * Time.deltaTime);
                model.localPosition = new Vector3(0f, groundOffset, 0f);
            }

            // Rifle: carried across the chest, or shouldered and pointed at the target.
            aimWeight = Mathf.MoveTowards(aimWeight, aiming ? 1f : 0f, 5f * Time.deltaTime);
            if (rifle != null && chest != null)
            {
                Vector3 carryPosition = chest.TransformPoint(carryLocalPosition);
                Quaternion carryRotation = chest.rotation * carryLocalRotation;

                Vector3 aimPosition = chest.position + transform.right * 0.11f + transform.up * 0.13f + transform.forward * 0.38f;
                Vector3 toTarget = aimPoint - aimPosition;
                Quaternion aimRotation = toTarget.sqrMagnitude > 0.01f ? Quaternion.LookRotation(toTarget) : transform.rotation;

                float w = Mathf.SmoothStep(0f, 1f, aimWeight);
                rifle.SetPositionAndRotation(Vector3.Lerp(carryPosition, aimPosition, w), Quaternion.Slerp(carryRotation, aimRotation, w));
            }

            Vector3 down = -transform.up;
            if (rightGrip != null) SolveArm(rightUpperArm, rightForearm, rightHand, rightGrip.position, down + transform.right * 0.6f - transform.forward * 0.3f);
            if (leftGrip != null) SolveArm(leftUpperArm, leftForearm, leftHand, leftGrip.position, down - transform.right * 0.6f - transform.forward * 0.2f);
        }

        /// <summary>Two-bone IK: bends the elbow so the hand reaches the target.</summary>
        public static void SolveArm(Transform upper, Transform lower, Transform end, Vector3 target, Vector3 elbowHint)
        {
            if (upper == null || lower == null || end == null) return;

            Vector3 a = upper.position, b = lower.position, c = end.position;
            float lengthAB = Vector3.Distance(a, b);
            float lengthCB = Vector3.Distance(c, b);
            float lengthAT = Mathf.Clamp(Vector3.Distance(target, a), 0.02f, lengthAB + lengthCB - 0.005f);

            float angleCAB0 = Mathf.Acos(Mathf.Clamp(Vector3.Dot((c - a).normalized, (b - a).normalized), -1f, 1f));
            float angleABC0 = Mathf.Acos(Mathf.Clamp(Vector3.Dot((a - b).normalized, (c - b).normalized), -1f, 1f));
            float angleCAB1 = Mathf.Acos(Mathf.Clamp((lengthCB * lengthCB - lengthAB * lengthAB - lengthAT * lengthAT) / (-2f * lengthAB * lengthAT), -1f, 1f));
            float angleABC1 = Mathf.Acos(Mathf.Clamp((lengthAT * lengthAT - lengthAB * lengthAB - lengthCB * lengthCB) / (-2f * lengthAB * lengthCB), -1f, 1f));

            // Bend plane: keep the animation's elbow direction, or use the hint when the arm is straight.
            Vector3 bendAxis = Vector3.Cross(c - a, b - a);
            if (bendAxis.sqrMagnitude < 1e-6f) bendAxis = Vector3.Cross(c - a, elbowHint);
            if (bendAxis.sqrMagnitude < 1e-6f) return;
            bendAxis.Normalize();

            lower.rotation = Quaternion.AngleAxis((angleABC1 - angleABC0) * Mathf.Rad2Deg, bendAxis) * lower.rotation;
            upper.rotation = Quaternion.AngleAxis((angleCAB1 - angleCAB0) * Mathf.Rad2Deg, bendAxis) * upper.rotation;

            // Swing the whole arm so the hand lands on the target.
            Vector3 toHand = end.position - upper.position;
            Vector3 toTarget = target - upper.position;
            upper.rotation = Quaternion.FromToRotation(toHand, toTarget) * upper.rotation;
        }

        /// <summary>Switches from animation to physics so the body collapses where it was hit.</summary>
        public void Ragdoll(Vector3 impulse)
        {
            if (ragdolled) return;
            ragdolled = true;
            if (animator != null) animator.enabled = false;
            if (body != null) body.updateWhenOffscreen = true;

            Rigidbody pelvisBody = AddBody(pelvis, chest, null, 0.15f, 14f);
            Rigidbody chestBody = AddBody(chest, head, pelvisBody, 0.16f, 18f);
            AddBody(head, null, chestBody, 0.11f, 5f);

            Rigidbody rightArm = AddBody(rightUpperArm, rightForearm, chestBody, 0.06f, 3f);
            AddBody(rightForearm, rightHand, rightArm, 0.05f, 2f);
            Rigidbody leftArm = AddBody(leftUpperArm, leftForearm, chestBody, 0.06f, 3f);
            AddBody(leftForearm, leftHand, leftArm, 0.05f, 2f);

            Rigidbody rightLeg = AddBody(rightThigh, rightCalf, pelvisBody, 0.09f, 8f);
            AddBody(rightCalf, rightFoot, rightLeg, 0.07f, 5f);
            Rigidbody leftLeg = AddBody(leftThigh, leftCalf, pelvisBody, 0.09f, 8f);
            AddBody(leftCalf, leftFoot, leftLeg, 0.07f, 5f);

            if (chestBody != null) chestBody.AddForce(impulse, ForceMode.VelocityChange);
            Effects.BodyFall(transform.position);
            if (pelvisBody != null) pelvisBody.AddForce(impulse * 0.5f, ForceMode.VelocityChange);
        }

        private static Rigidbody AddBody(Transform bone, Transform next, Rigidbody parent, float radius, float mass)
        {
            if (bone == null) return null;
            bone.gameObject.layer = 2; // Ignore Raycast: bodies do not block bullets.

            Rigidbody body = bone.gameObject.AddComponent<Rigidbody>();
            body.mass = mass;
            body.linearDamping = 0.2f;
            body.angularDamping = 1.5f;
            body.maxDepenetrationVelocity = 2f;
            body.interpolation = RigidbodyInterpolation.Interpolate;

            float scale = Mathf.Max(0.0001f, bone.lossyScale.x);
            if (next != null)
            {
                CapsuleCollider capsule = bone.gameObject.AddComponent<CapsuleCollider>();
                Vector3 local = bone.InverseTransformPoint(next.position);
                capsule.center = local * 0.5f;
                capsule.height = local.magnitude;
                capsule.radius = radius / scale;
                float x = Mathf.Abs(local.x), y = Mathf.Abs(local.y), z = Mathf.Abs(local.z);
                capsule.direction = x >= y && x >= z ? 0 : (y >= z ? 1 : 2);
            }
            else
            {
                SphereCollider sphere = bone.gameObject.AddComponent<SphereCollider>();
                sphere.radius = radius / scale;
            }

            if (parent != null)
            {
                CharacterJoint joint = bone.gameObject.AddComponent<CharacterJoint>();
                joint.connectedBody = parent;
                joint.enablePreprocessing = false;
                joint.enableProjection = true;
            }
            return body;
        }
    }
}
