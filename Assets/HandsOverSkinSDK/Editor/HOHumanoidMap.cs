using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace HandsOverSkinSDK.Editor
{
    /// <summary>
    /// Unity Humanoid bones ↔ HANDS OVER rig bones.
    /// All six characters use the same Auto-Rig Pro export skeleton for the body
    /// (root/root.x/spine_01.x/…; arm_stretch.l, forearm_stretch.l, hand.l, c_index1.l, …).
    /// Lucas only differs in his face bones, which aren't part of the Humanoid definition.
    /// </summary>
    public static class HOHumanoidMap
    {
        public static readonly Dictionary<HumanBodyBones, string> ToRig = new Dictionary<HumanBodyBones, string>
        {
            { HumanBodyBones.Hips, "root.x" },
            { HumanBodyBones.Spine, "spine_01.x" },
            { HumanBodyBones.Chest, "spine_02.x" },
            { HumanBodyBones.UpperChest, "spine_03.x" },
            { HumanBodyBones.Neck, "neck.x" },
            { HumanBodyBones.Head, "head.x" },
            { HumanBodyBones.Jaw, "c_jawbone.x" },
            { HumanBodyBones.LeftEye, "c_eye.l" },
            { HumanBodyBones.RightEye, "c_eye.r" },

            { HumanBodyBones.LeftShoulder, "shoulder.l" },
            { HumanBodyBones.LeftUpperArm, "arm_stretch.l" },
            { HumanBodyBones.LeftLowerArm, "forearm_stretch.l" },
            { HumanBodyBones.LeftHand, "hand.l" },
            { HumanBodyBones.RightShoulder, "shoulder.r" },
            { HumanBodyBones.RightUpperArm, "arm_stretch.r" },
            { HumanBodyBones.RightLowerArm, "forearm_stretch.r" },
            { HumanBodyBones.RightHand, "hand.r" },

            { HumanBodyBones.LeftUpperLeg, "thigh_stretch.l" },
            { HumanBodyBones.LeftLowerLeg, "leg_stretch.l" },
            { HumanBodyBones.LeftFoot, "foot.l" },
            { HumanBodyBones.LeftToes, "toes_01.l" },
            { HumanBodyBones.RightUpperLeg, "thigh_stretch.r" },
            { HumanBodyBones.RightLowerLeg, "leg_stretch.r" },
            { HumanBodyBones.RightFoot, "foot.r" },
            { HumanBodyBones.RightToes, "toes_01.r" },

            { HumanBodyBones.LeftThumbProximal, "c_thumb1.l" }, { HumanBodyBones.LeftThumbIntermediate, "c_thumb2.l" }, { HumanBodyBones.LeftThumbDistal, "c_thumb3.l" },
            { HumanBodyBones.LeftIndexProximal, "c_index1.l" }, { HumanBodyBones.LeftIndexIntermediate, "c_index2.l" }, { HumanBodyBones.LeftIndexDistal, "c_index3.l" },
            { HumanBodyBones.LeftMiddleProximal, "c_middle1.l" }, { HumanBodyBones.LeftMiddleIntermediate, "c_middle2.l" }, { HumanBodyBones.LeftMiddleDistal, "c_middle3.l" },
            { HumanBodyBones.LeftRingProximal, "c_ring1.l" }, { HumanBodyBones.LeftRingIntermediate, "c_ring2.l" }, { HumanBodyBones.LeftRingDistal, "c_ring3.l" },
            { HumanBodyBones.LeftLittleProximal, "c_pinky1.l" }, { HumanBodyBones.LeftLittleIntermediate, "c_pinky2.l" }, { HumanBodyBones.LeftLittleDistal, "c_pinky3.l" },
            { HumanBodyBones.RightThumbProximal, "c_thumb1.r" }, { HumanBodyBones.RightThumbIntermediate, "c_thumb2.r" }, { HumanBodyBones.RightThumbDistal, "c_thumb3.r" },
            { HumanBodyBones.RightIndexProximal, "c_index1.r" }, { HumanBodyBones.RightIndexIntermediate, "c_index2.r" }, { HumanBodyBones.RightIndexDistal, "c_index3.r" },
            { HumanBodyBones.RightMiddleProximal, "c_middle1.r" }, { HumanBodyBones.RightMiddleIntermediate, "c_middle2.r" }, { HumanBodyBones.RightMiddleDistal, "c_middle3.r" },
            { HumanBodyBones.RightRingProximal, "c_ring1.r" }, { HumanBodyBones.RightRingIntermediate, "c_ring2.r" }, { HumanBodyBones.RightRingDistal, "c_ring3.r" },
            { HumanBodyBones.RightLittleProximal, "c_pinky1.r" }, { HumanBodyBones.RightLittleIntermediate, "c_pinky2.r" }, { HumanBodyBones.RightLittleDistal, "c_pinky3.r" },
        };

        /// <summary>
        /// Bones used to build the game rig's Avatar. Face and finger bones are left out on purpose:
        /// Unity derives finger muscle axes from the rest pose (it expects flat T-pose hands), and the game rig
        /// rests with relaxed, curled fingers, which made Humanoid clips twist the preview fingers sideways.
        /// In game the fingers are driven by the game's own animations, so this only affects editor previews;
        /// the retargeter still aligns fingers with its per-finger direction pass.
        /// </summary>
        public static IEnumerable<KeyValuePair<HumanBodyBones, string>> AvatarBones =>
            ToRig.Where(kv => kv.Key != HumanBodyBones.Jaw && kv.Key != HumanBodyBones.LeftEye && kv.Key != HumanBodyBones.RightEye && !IsFinger(kv.Key));

        public static bool IsFinger(HumanBodyBones b) => b >= HumanBodyBones.LeftThumbProximal && b <= HumanBodyBones.RightLittleDistal;

        /// <summary>Parent→child pairs used by the bone-direction pose matcher, in top-down order.</summary>
        public static readonly (HumanBodyBones bone, HumanBodyBones child)[] DirectionChain =
        {
            (HumanBodyBones.Spine, HumanBodyBones.Chest),
            (HumanBodyBones.Chest, HumanBodyBones.Neck),
            (HumanBodyBones.Neck, HumanBodyBones.Head),
            (HumanBodyBones.LeftShoulder, HumanBodyBones.LeftUpperArm),
            (HumanBodyBones.LeftUpperArm, HumanBodyBones.LeftLowerArm),
            (HumanBodyBones.LeftLowerArm, HumanBodyBones.LeftHand),
            (HumanBodyBones.LeftHand, HumanBodyBones.LeftMiddleProximal),
            (HumanBodyBones.RightShoulder, HumanBodyBones.RightUpperArm),
            (HumanBodyBones.RightUpperArm, HumanBodyBones.RightLowerArm),
            (HumanBodyBones.RightLowerArm, HumanBodyBones.RightHand),
            (HumanBodyBones.RightHand, HumanBodyBones.RightMiddleProximal),
            (HumanBodyBones.LeftUpperLeg, HumanBodyBones.LeftLowerLeg),
            (HumanBodyBones.LeftLowerLeg, HumanBodyBones.LeftFoot),
            (HumanBodyBones.LeftFoot, HumanBodyBones.LeftToes),
            (HumanBodyBones.RightUpperLeg, HumanBodyBones.RightLowerLeg),
            (HumanBodyBones.RightLowerLeg, HumanBodyBones.RightFoot),
            (HumanBodyBones.RightFoot, HumanBodyBones.RightToes),
            (HumanBodyBones.LeftThumbProximal, HumanBodyBones.LeftThumbIntermediate), (HumanBodyBones.LeftThumbIntermediate, HumanBodyBones.LeftThumbDistal),
            (HumanBodyBones.LeftIndexProximal, HumanBodyBones.LeftIndexIntermediate), (HumanBodyBones.LeftIndexIntermediate, HumanBodyBones.LeftIndexDistal),
            (HumanBodyBones.LeftMiddleProximal, HumanBodyBones.LeftMiddleIntermediate), (HumanBodyBones.LeftMiddleIntermediate, HumanBodyBones.LeftMiddleDistal),
            (HumanBodyBones.LeftRingProximal, HumanBodyBones.LeftRingIntermediate), (HumanBodyBones.LeftRingIntermediate, HumanBodyBones.LeftRingDistal),
            (HumanBodyBones.LeftLittleProximal, HumanBodyBones.LeftLittleIntermediate), (HumanBodyBones.LeftLittleIntermediate, HumanBodyBones.LeftLittleDistal),
            (HumanBodyBones.RightThumbProximal, HumanBodyBones.RightThumbIntermediate), (HumanBodyBones.RightThumbIntermediate, HumanBodyBones.RightThumbDistal),
            (HumanBodyBones.RightIndexProximal, HumanBodyBones.RightIndexIntermediate), (HumanBodyBones.RightIndexIntermediate, HumanBodyBones.RightIndexDistal),
            (HumanBodyBones.RightMiddleProximal, HumanBodyBones.RightMiddleIntermediate), (HumanBodyBones.RightMiddleIntermediate, HumanBodyBones.RightMiddleDistal),
            (HumanBodyBones.RightRingProximal, HumanBodyBones.RightRingIntermediate), (HumanBodyBones.RightRingIntermediate, HumanBodyBones.RightRingDistal),
            (HumanBodyBones.RightLittleProximal, HumanBodyBones.RightLittleIntermediate), (HumanBodyBones.RightLittleIntermediate, HumanBodyBones.RightLittleDistal),
        };

        /// <summary>Unity's internal human bone name ("LeftUpperArm", "Left Thumb Proximal", …).</summary>
        public static string HumanName(HumanBodyBones b) => HumanTrait.BoneName[(int)b];

        public static readonly Dictionary<string, HumanBodyBones> FromHumanName =
            System.Enum.GetValues(typeof(HumanBodyBones)).Cast<HumanBodyBones>()
                .Where(b => b != HumanBodyBones.LastBone)
                .ToDictionary(b => HumanTrait.BoneName[(int)b], b => b);
    }
}
