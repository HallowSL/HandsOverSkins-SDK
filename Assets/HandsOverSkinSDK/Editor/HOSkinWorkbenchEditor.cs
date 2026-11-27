using UnityEditor;
using UnityEngine;

namespace HandsOverSkinSDK.Editor
{
    /// <summary>Workbench inspector: preview/portrait buttons and a Humanoid pose test (scrub any Humanoid clip on the skin).</summary>
    [CustomEditor(typeof(HOSkinWorkbench))]
    public class HOSkinWorkbenchEditor : UnityEditor.Editor
    {
        private bool _posing;
        // Cached at Start so cleanup never has to touch `target` (it may already be gone when the editor is disabled).
        private GameObject _posedInstance;

        private void OnDisable()
        {
            try { StopPose(); }
            catch (System.Exception e) { Debug.LogWarning("[HOSkinSDK] Pose test cleanup: " + e.Message); }
        }

        /// <summary>Safety valve if the editor ever gets stuck in animation (pose test) mode.</summary>
        [MenuItem("HANDS OVER/Stop Pose Test", priority = 23)]
        public static void ForceStop()
        {
            if (AnimationMode.InAnimationMode()) AnimationMode.StopAnimationMode();
            SceneView.RepaintAll();
            Debug.Log("[HOSkinSDK] Pose test stopped.");
        }

        public override void OnInspectorGUI()
        {
            var wb = (HOSkinWorkbench)target;
            EditorGUI.BeginChangeCheck();
            DrawDefaultInspector();
            bool changed = EditorGUI.EndChangeCheck();

            EditorGUILayout.Space(6);
            using (new EditorGUILayout.HorizontalScope())
            {
                using (new EditorGUI.DisabledScope(wb.definition == null))
                {
                    if (GUILayout.Button("Preview Definition")) { StopPose(); HOWorkbenchTools.Preview(wb.definition); }
                    if (GUILayout.Button("Render Portrait")) { StopPose(); HOWorkbenchTools.RenderPortrait(wb.definition); }
                }
                if (GUILayout.Button("Clear")) { StopPose(); HOWorkbenchTools.ClearPreview(wb); }
            }

            EditorGUILayout.Space(6);
            EditorGUILayout.LabelField("Pose Test", EditorStyles.boldLabel);
            bool canPose = wb.previewInstance != null && wb.poseTestClip != null && wb.poseTestClip.isHumanMotion;
            if (wb.poseTestClip != null && !wb.poseTestClip.isHumanMotion)
                EditorGUILayout.HelpBox("The clip is not Humanoid. Set its model's Rig ▸ Animation Type to Humanoid.", MessageType.Warning);
            using (new EditorGUI.DisabledScope(!canPose))
            {
                if (!_posing && GUILayout.Button("Start Pose Test")) StartPose(wb);
                else if (_posing && GUILayout.Button("Stop (restore rest pose)")) StopPose();
            }
            if (_posing && changed) Sample(wb);
        }

        private void StartPose(HOSkinWorkbench wb)
        {
            var inst = wb.previewInstance;
            var anim = inst.GetComponent<Animator>();
            if (anim == null) anim = inst.AddComponent<Animator>();
            // Always use the SDK's current game-rig Avatar for this character (preview instance only, not saved).
            var c = wb.definition != null ? wb.definition.character : HOCharacter.Ben;
            anim.avatar = HORigBuilder.GetOrCreateAvatarAsset(c);
            AnimationMode.StartAnimationMode();
            _posing = true;
            _posedInstance = inst;
            Sample(wb);
        }

        private void Sample(HOSkinWorkbench wb)
        {
            if (!_posing || wb.previewInstance == null || wb.poseTestClip == null) return;
            AnimationMode.BeginSampling();
            AnimationMode.SampleAnimationClip(wb.previewInstance, wb.poseTestClip, wb.poseTestTime * wb.poseTestClip.length);
            AnimationMode.EndSampling();
            var fp = wb.previewInstance.GetComponent<HOFollowRigPreview>();
            if (fp != null) fp.Drive();
            SceneView.RepaintAll();
        }

        private void StopPose()
        {
            if (!_posing) return;
            _posing = false;
            if (AnimationMode.InAnimationMode()) AnimationMode.StopAnimationMode();
            var fp = _posedInstance != null ? _posedInstance.GetComponent<HOFollowRigPreview>() : null;
            if (fp != null) fp.Drive();
            _posedInstance = null;
            SceneView.RepaintAll();
        }
    }
}
