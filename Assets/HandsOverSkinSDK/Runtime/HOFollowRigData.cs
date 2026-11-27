using System;
using System.Collections.Generic;
using UnityEngine;

namespace HandsOverSkinSDK
{
    /// <summary>
    /// Proxy skeleton of a Humanoid model retargeted in "Follow Rig" mode. Written into the skin manifest
    /// (followRig) and rebuilt by the plugin at runtime. Bones are parent-first; rest pose = the model
    /// posed into the game rig's rest pose, expressed under the game rig's "root" transform.
    /// </summary>
    public class HOFollowRigData : ScriptableObject
    {
        public HOCharacter character;
        public List<HOFollowBone> bones = new List<HOFollowBone>();
        public List<HOFollowRenderer> renderers = new List<HOFollowRenderer>();
    }

    [Serializable]
    public class HOFollowBone
    {
        public string name;
        [Tooltip("Parent proxy bone index, -1 = the game rig's 'root'.")]
        public int parent = -1;
        public Vector3 localPosition;
        public Quaternion localRotation = Quaternion.identity;
        [Tooltip("Game bone this bone follows (empty = keeps its rest rotation relative to its parent).")]
        public string gameBone;
        [Tooltip("proxy.rotation = gameBone.rotation * offset")]
        public Quaternion offset = Quaternion.identity;
    }

    [Serializable]
    public class HOFollowRenderer
    {
        [Tooltip("Renderer name (direct child of the skin prefab).")]
        public string renderer;
        [Tooltip("Mesh bone slot i → proxy bone index.")]
        public List<int> bones = new List<int>();
    }
}
