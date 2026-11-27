using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEngine;

namespace HandsOverSkinSDK.Editor
{
    /// <summary>
    /// HANDS OVER ▸ Create Test Humanoid Clip
    /// Builds a Humanoid (muscle-space) AnimationClip that exercises the poses HANDS OVER uses, for the
    /// workbench Pose Test. Timeline (seconds):
    ///   0  rest
    ///   1  hanging: both arms straight up (lobby rope pose)
    ///   2  T-pose: arms out sideways
    ///   3  seated at the table: legs bent, forearms forward
    ///   4  reaching: right arm forward, left arm down, torso twist, head turn
    ///   5  walk step + jaw open + head nod
    ///   6  rest
    /// </summary>
    public static class HOTestClipBuilder
    {
        public const string ClipPath = HOSDKSettings.SdkRoot + "/Animations/HO_TestPoses.anim";

        private static readonly float[] Times = { 0, 1, 2, 3, 4, 5, 6 };

        // muscle name → value at each key time (-1..1, 0 = neutral)
        private static readonly Dictionary<string, float[]> Keys = new Dictionary<string, float[]>
        {
            //                                   rest  hang   T    seat  reach walk  rest
            { "Left Arm Down-Up",         new[] { 0f,  1.0f, 0.4f, -0.2f, -0.6f, -0.3f, 0f } },
            { "Right Arm Down-Up",        new[] { 0f,  1.0f, 0.4f, -0.2f,  0.3f, -0.3f, 0f } },
            { "Left Arm Front-Back",      new[] { 0f,  0.1f, 0f,   0.6f,  0f,    0.4f, 0f } },
            { "Right Arm Front-Back",     new[] { 0f,  0.1f, 0f,   0.6f,  1.0f, -0.4f, 0f } },
            { "Left Forearm Stretch",     new[] { 0f,  1.0f, 1.0f, -0.2f, 0.8f,  0.6f, 0f } },
            { "Right Forearm Stretch",    new[] { 0f,  1.0f, 1.0f, -0.2f, 1.0f,  0.6f, 0f } },
            { "Left Hand Down-Up",        new[] { 0f,  0f,   0f,   0.3f,  0f,    0f,   0f } },
            { "Right Hand Down-Up",       new[] { 0f,  0f,   0f,   0.3f,  0.4f,  0f,   0f } },
            { "Left Shoulder Down-Up",    new[] { 0f,  0.6f, 0f,   0f,    0f,    0f,   0f } },
            { "Right Shoulder Down-Up",   new[] { 0f,  0.6f, 0f,   0f,    0.3f,  0f,   0f } },

            { "Left Upper Leg Front-Back",  new[] { 0f, 0f, 0f, 1.0f, 0f,  0.6f, 0f } },
            { "Right Upper Leg Front-Back", new[] { 0f, 0f, 0f, 1.0f, 0f, -0.6f, 0f } },
            { "Left Lower Leg Stretch",     new[] { 0f, 0f, 0f, -1.0f, 0f, 0.2f, 0f } },
            { "Right Lower Leg Stretch",    new[] { 0f, 0f, 0f, -1.0f, 0f, -0.6f, 0f } },

            { "Spine Twist Left-Right",   new[] { 0f, 0f, 0f, 0f,  0.6f, 0f,   0f } },
            { "Spine Front-Back",         new[] { 0f, 0f, 0f, 0.2f, 0.3f, 0f,  0f } },
            { "Chest Left-Right",         new[] { 0f, 0f, 0f, 0f,  0.3f, 0f,   0f } },
            { "Head Turn Left-Right",     new[] { 0f, 0f, 0f, 0f, -0.8f, 0f,   0f } },
            { "Head Nod Down-Up",         new[] { 0f, 0.4f, 0f, -0.3f, 0f, -0.6f, 0f } },
            { "Jaw Close",                new[] { 0f, 0f, 0f, 0f,  0f,  -1.0f, 0f } },

            { "LeftHand.Index.1 Stretched",  new[] { 0f, -1f, 0f, -0.5f, 0f, 0f, 0f } },
            { "RightHand.Index.1 Stretched", new[] { 0f, -1f, 0f, -0.5f, 1f, 0f, 0f } },
            { "LeftHand.Middle.1 Stretched", new[] { 0f, -1f, 0f, -0.5f, 0f, 0f, 0f } },
            { "RightHand.Middle.1 Stretched",new[] { 0f, -1f, 0f, -0.5f, 1f, 0f, 0f } },
        };

        [MenuItem("HANDS OVER/Create Test Humanoid Clip", priority = 22)]
        public static AnimationClip Create()
        {
            var valid = new HashSet<string>(HumanTrait.MuscleName);
            var clip = new AnimationClip { name = "HO_TestPoses", frameRate = 30f };

            int added = 0;
            foreach (var kv in Keys)
            {
                bool finger = kv.Key.StartsWith("LeftHand.") || kv.Key.StartsWith("RightHand."); // finger curves use this binding name
                if (!finger && !valid.Contains(kv.Key)) { Debug.LogWarning($"[HOSkinSDK] Unknown muscle '{kv.Key}' skipped."); continue; }
                var curve = new AnimationCurve(Times.Select((t, i) => new Keyframe(t, kv.Value[i])).ToArray());
                for (int i = 0; i < curve.length; i++) AnimationUtility.SetKeyLeftTangentMode(curve, i, AnimationUtility.TangentMode.ClampedAuto);
                for (int i = 0; i < curve.length; i++) AnimationUtility.SetKeyRightTangentMode(curve, i, AnimationUtility.TangentMode.ClampedAuto);
                AnimationUtility.SetEditorCurve(clip, EditorCurveBinding.FloatCurve("", typeof(Animator), kv.Key), curve);
                added++;
            }

            var settings = AnimationUtility.GetAnimationClipSettings(clip);
            settings.loopTime = true;
            settings.keepOriginalPositionY = true;
            settings.keepOriginalPositionXZ = true;
            settings.keepOriginalOrientation = true;
            settings.loopBlendOrientation = true;
            settings.loopBlendPositionY = true;
            settings.loopBlendPositionXZ = true;
            AnimationUtility.SetAnimationClipSettings(clip, settings);

            Directory.CreateDirectory(Path.GetDirectoryName(ClipPath));
            var existing = AssetDatabase.LoadAssetAtPath<AnimationClip>(ClipPath);
            if (existing != null)
            {
                EditorUtility.CopySerialized(clip, existing);
                Object.DestroyImmediate(clip);
                clip = existing;
            }
            else AssetDatabase.CreateAsset(clip, ClipPath);
            AssetDatabase.SaveAssets();

            var wb = HOWorkbenchTools.FindWorkbench();
            if (wb != null)
            {
                Undo.RecordObject(wb, "Assign test clip");
                wb.poseTestClip = clip;
                EditorUtility.SetDirty(wb);
            }

            Debug.Log($"[HOSkinSDK] Test clip written to {ClipPath} ({added} muscle curves, humanMotion={clip.isHumanMotion}). " +
                      "Poses by time: 0 rest · 1 hanging (arms up) · 2 T-pose · 3 seated · 4 reach/twist · 5 walk/jaw · 6 rest.");
            EditorGUIUtility.PingObject(clip);
            return clip;
        }
    }
}
