using UnityEngine;

namespace ApexSingularity.Player
{
    /// <summary>
    /// Holds the hands in the front pocket of the hoodie while the walk keeps playing (patch 31).
    /// After the Animator has posed the body, each arm is bent so the wrist sits at the side opening of the pocket.
    /// The director calls SetInPocket(false) at the bump.
    /// </summary>
    [DisallowMultipleComponent]
    [DefaultExecutionOrder(200)]
    public class PocketHands : MonoBehaviour
    {
        public Animator animator;
        [Tooltip("Wrist targets at the sides of the pocket. Made by the builder. Move them to fine tune.")]
        public Transform leftAnchor;
        public Transform rightAnchor;
        public bool useLeftHand = true;
        public bool useRightHand = true;
        public float putInSeconds = 0.35f;
        public float takeOutSeconds = 0.15f;
        [Tooltip("The hands are drawn smaller while hidden, so no finger pokes through the cloth.")]
        [Range(0.2f, 1f)] public float handScaleInPocket = 0.6f;
        public float elbowOut = 0.35f;
        public float elbowBack = 0.25f;

        private class Arm
        {
            public Transform upper, lower, hand, finger, anchor;
            public Vector3 handScale;
            public float side; // -1 left, +1 right
        }

        private Arm left, right;
        private bool wanted = true;
        private float weight = 1f;

        public void SetInPocket(bool inPocket, bool instantly = false)
        {
            wanted = inPocket;
            if (instantly) weight = inPocket ? 1f : 0f;
        }

        private void Start()
        {
            if (animator == null) return;
            left = MakeArm(HumanBodyBones.LeftUpperArm, HumanBodyBones.LeftLowerArm, HumanBodyBones.LeftHand, HumanBodyBones.LeftMiddleProximal, leftAnchor, -1f);
            right = MakeArm(HumanBodyBones.RightUpperArm, HumanBodyBones.RightLowerArm, HumanBodyBones.RightHand, HumanBodyBones.RightMiddleProximal, rightAnchor, 1f);
        }

        private Arm MakeArm(HumanBodyBones upper, HumanBodyBones lower, HumanBodyBones hand, HumanBodyBones finger, Transform anchor, float side)
        {
            Arm arm = new Arm
            {
                upper = animator.GetBoneTransform(upper),
                lower = animator.GetBoneTransform(lower),
                hand = animator.GetBoneTransform(hand),
                finger = animator.GetBoneTransform(finger),
                anchor = anchor,
                side = side
            };
            if (arm.upper == null || arm.lower == null || arm.hand == null || anchor == null) return null;
            arm.handScale = arm.hand.localScale;
            return arm;
        }

        private void LateUpdate()
        {
            float seconds = wanted ? putInSeconds : takeOutSeconds;
            weight = Mathf.MoveTowards(weight, wanted ? 1f : 0f, Time.deltaTime / Mathf.Max(0.01f, seconds));
            float eased = weight * weight * (3f - 2f * weight);
            Reach(left, useLeftHand ? eased : 0f);
            Reach(right, useRightHand ? eased : 0f);
        }

        // Two-bone reach: bend the elbow so the wrist lands on the anchor, elbow out and back.
        private void Reach(Arm arm, float w)
        {
            if (arm == null) return;
            arm.hand.localScale = arm.handScale * Mathf.Lerp(1f, handScaleInPocket, w);
            if (w <= 0.001f) return;

            Quaternion upperBefore = arm.upper.localRotation;
            Quaternion lowerBefore = arm.lower.localRotation;
            Quaternion handBefore = arm.hand.localRotation;

            Vector3 shoulder = arm.upper.position;
            float upperLength = Vector3.Distance(shoulder, arm.lower.position);
            float lowerLength = Vector3.Distance(arm.lower.position, arm.hand.position);
            Vector3 toTarget = arm.anchor.position - shoulder;
            float reach = Mathf.Clamp(toTarget.magnitude, Mathf.Abs(upperLength - lowerLength) + 0.001f, upperLength + lowerLength - 0.001f);
            Vector3 direction = toTarget.normalized;

            Transform body = animator.transform;
            Vector3 hint = body.right * (arm.side * elbowOut) - body.forward * elbowBack;
            Vector3 bend = Vector3.ProjectOnPlane(hint, direction).normalized;
            float cos = (upperLength * upperLength + reach * reach - lowerLength * lowerLength) / (2f * upperLength * reach);
            cos = Mathf.Clamp(cos, -1f, 1f);
            Vector3 elbow = shoulder + (direction * cos + bend * Mathf.Sqrt(1f - cos * cos)) * upperLength;

            arm.upper.rotation = Quaternion.FromToRotation(arm.lower.position - shoulder, elbow - shoulder) * arm.upper.rotation;
            Vector3 wrist = shoulder + direction * reach;
            arm.lower.rotation = Quaternion.FromToRotation(arm.hand.position - arm.lower.position, wrist - arm.lower.position) * arm.lower.rotation;

            // Fingers point into the pocket: toward the middle and a little down.
            if (arm.finger != null)
            {
                Vector3 inward = (-body.right * arm.side - body.up * 0.25f).normalized;
                arm.hand.rotation = Quaternion.FromToRotation(arm.finger.position - arm.hand.position, inward) * arm.hand.rotation;
            }

            arm.upper.localRotation = Quaternion.Slerp(upperBefore, arm.upper.localRotation, w);
            arm.lower.localRotation = Quaternion.Slerp(lowerBefore, arm.lower.localRotation, w);
            arm.hand.localRotation = Quaternion.Slerp(handBefore, arm.hand.localRotation, w);
        }
    }
}
