using UnityEngine;

namespace HandsOverSkinSDK
{
    /// <summary>
    /// Lives in the HOSkinWorkbench scene. Holds the preview anchor and the portrait camera that
    /// the Skin Creator window uses to preview a skin and render its wardrobe card.
    /// </summary>
    [ExecuteAlways]
    [DisallowMultipleComponent]
    public class HOSkinWorkbench : MonoBehaviour
    {
        [Tooltip("Skin being previewed.")]
        public HOSkinDefinition definition;
        [Tooltip("Where the preview instance is spawned.")]
        public Transform previewAnchor;
        [Tooltip("Camera used for 288x512 wardrobe portraits.")]
        public Camera portraitCamera;
        [Tooltip("Optional reference model of the base character (e.g. imported SK_Ben.fbx) shown behind the skin.")]
        public GameObject referenceCharacter;
        [Tooltip("Card background. The base game's cards are a dark slate behind the character.")]
        public Color portraitBackground = new Color(0.13f, 0.14f, 0.16f, 1f);
        [Tooltip("Space around the model in the portrait (1 = touching the edges).")]
        [Range(1f, 2f)] public float portraitPadding = 1.1f;
        [Tooltip("Turn the camera around the model (degrees).")]
        [Range(-180f, 180f)] public float portraitYaw = 0f;
        [Tooltip("Look slightly down at the model (degrees).")]
        [Range(-30f, 30f)] public float portraitPitch = 5f;

        [Header("Pose Test")]
        [Tooltip("Any Humanoid AnimationClip (e.g. from Mixamo). Played on the preview through the game rig's Humanoid Avatar.")]
        public AnimationClip poseTestClip;
        [Range(0f, 1f)] public float poseTestTime;

        [HideInInspector] public GameObject previewInstance;

        private void OnDrawGizmos()
        {
            if (previewAnchor == null) return;
            Gizmos.color = new Color(1f, 0.6f, 0.1f, 0.8f);
            Gizmos.DrawWireCube(previewAnchor.position + Vector3.up * 0.9f, new Vector3(0.6f, 1.8f, 0.4f));
        }
    }
}
