using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using Newtonsoft.Json.Linq;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace HandsOverSkinSDK.Editor
{
    /// <summary>
    /// Rebuilds each character's game skeleton (exact rest pose extracted from the SK_&lt;Character&gt; prefab)
    /// and a Unity Humanoid Avatar for it. Used by the Humanoid retargeter, the workbench pose test,
    /// and to give modellers a skeleton-only reference rig (prefab or FBX) without ripping game assets.
    /// </summary>
    public static class HORigBuilder
    {
        public const string RigFolder = HOSDKSettings.SdkRoot + "/Rigs";

        public struct RestBone { public string Path; public Vector3 Position; public Quaternion Rotation; public Vector3 Scale; }

        private static Dictionary<HOCharacter, List<RestBone>> _rest;

        public static List<RestBone> GetRest(HOCharacter c)
        {
            if (_rest == null)
            {
                _rest = new Dictionary<HOCharacter, List<RestBone>>();
                var ta = AssetDatabase.LoadAssetAtPath<TextAsset>(HORigDatabase.DataPath);
                if (ta != null)
                    foreach (var prop in JObject.Parse(ta.text).Properties())
                    {
                        if (!Enum.TryParse(prop.Name, true, out HOCharacter ch)) continue;
                        if (!(prop.Value["rest"] is JObject rest)) continue;
                        var list = new List<RestBone>();
                        foreach (var b in rest.Properties())
                        {
                            var v = b.Value.Select(x => (float)x).ToArray();
                            list.Add(new RestBone
                            {
                                Path = b.Name,
                                Position = new Vector3(v[0], v[1], v[2]),
                                Rotation = new Quaternion(v[3], v[4], v[5], v[6]),
                                Scale = new Vector3(v[7], v[8], v[9]),
                            });
                        }
                        list.Sort((a, b2) => a.Path.Count(ch2 => ch2 == '/').CompareTo(b2.Path.Count(ch2 => ch2 == '/')));
                        _rest[ch] = list;
                    }
            }
            return _rest.TryGetValue(c, out var r) ? r : null;
        }

        public static void ClearCache() => _rest = null;

        /// <summary>Create the character's skeleton (root named like the game prefab, e.g. "SK_Ben") in rest pose.</summary>
        public static GameObject BuildSkeleton(HOCharacter c, string rootName = null)
        {
            var rest = GetRest(c);
            if (rest == null) throw new InvalidOperationException($"No rest pose data for {c} in {HORigDatabase.DataPath}. Re-import the SDK Data folder.");
            var rig = HORigDatabase.Get(c);
            var root = new GameObject(rootName ?? rig?.Prefab ?? ("SK_" + c));
            var byPath = new Dictionary<string, Transform>();
            foreach (var b in rest)
            {
                int slash = b.Path.LastIndexOf('/');
                Transform parent = slash < 0 ? root.transform : byPath[b.Path.Substring(0, slash)];
                var t = new GameObject(b.Path.Substring(slash + 1)).transform;
                t.SetParent(parent, false);
                t.localPosition = b.Position;
                t.localRotation = b.Rotation;
                t.localScale = b.Scale;
                byPath[b.Path] = t;
            }
            return root;
        }

        /// <summary>Build a Humanoid Avatar for a skeleton produced by <see cref="BuildSkeleton"/>.</summary>
        public static Avatar BuildAvatar(GameObject skeletonRoot)
        {
            var all = skeletonRoot.GetComponentsInChildren<Transform>(true);
            var names = new HashSet<string>(all.Select(t => t.name));
            var desc = new HumanDescription
            {
                skeleton = all.Select(t => new SkeletonBone
                {
                    name = t.name,
                    position = t.localPosition,
                    rotation = t.localRotation,
                    scale = t.localScale,
                }).ToArray(),
                human = HOHumanoidMap.AvatarBones.Where(kv => names.Contains(kv.Value)).Select(kv => new HumanBone
                {
                    humanName = HOHumanoidMap.HumanName(kv.Key),
                    boneName = kv.Value,
                    limit = new HumanLimit { useDefaultValues = true },
                }).ToArray(),
                upperArmTwist = 0.5f,
                lowerArmTwist = 0.5f,
                upperLegTwist = 0.5f,
                lowerLegTwist = 0.5f,
                armStretch = 0.05f,
                legStretch = 0.05f,
                feetSpacing = 0f,
                hasTranslationDoF = false,
            };
            var avatar = AvatarBuilder.BuildHumanAvatar(skeletonRoot, desc);
            if (avatar == null || !avatar.isValid || !avatar.isHuman)
                throw new InvalidOperationException("Unity could not build a Humanoid Avatar for the game rig.");
            avatar.name = skeletonRoot.name + "_HumanoidAvatar";
            return avatar;
        }

        /// <summary>Saved, reusable Avatar asset for a character (created on demand).</summary>
        public static Avatar GetOrCreateAvatarAsset(HOCharacter c)
        {
            string path = $"{RigFolder}/HO_{c}_Avatar_v2.asset"; // v2: no finger bones (see HOHumanoidMap.AvatarBones)
            var existing = AssetDatabase.LoadAssetAtPath<Avatar>(path);
            if (existing != null) return existing;
            Directory.CreateDirectory(RigFolder);
            var tmp = BuildSkeleton(c);
            try
            {
                var avatar = BuildAvatar(tmp);
                AssetDatabase.CreateAsset(avatar, path);
                AssetDatabase.SaveAssets();
                return avatar;
            }
            finally { Object.DestroyImmediate(tmp); }
        }

        /// <summary>Skeleton-only prefab with a Humanoid Animator, for previews and humanoid animation tests.</summary>
        public static GameObject CreateReferenceRigPrefab(HOCharacter c)
        {
            Directory.CreateDirectory(RigFolder);
            var avatar = GetOrCreateAvatarAsset(c);
            var go = BuildSkeleton(c, $"HO_{c}_Rig");
            try
            {
                var anim = go.AddComponent<Animator>();
                anim.avatar = avatar;
                anim.applyRootMotion = false;
                string path = $"{RigFolder}/HO_{c}_Rig.prefab";
                var prefab = PrefabUtility.SaveAsPrefabAsset(go, path);
                return prefab;
            }
            finally { Object.DestroyImmediate(go); }
        }

        [MenuItem("HANDS OVER/Reference Rigs/Create All Reference Rigs (Prefab + Avatar)", priority = 60)]
        public static void CreateAllReferenceRigs()
        {
            foreach (HOCharacter c in Enum.GetValues(typeof(HOCharacter))) CreateReferenceRigPrefab(c);
            AssetDatabase.SaveAssets();
            EditorUtility.RevealInFinder(RigFolder);
            Debug.Log($"[HOSkinSDK] Reference rigs written to {RigFolder}");
        }

        [MenuItem("HANDS OVER/Reference Rigs/Export Reference Rigs as FBX (needs FBX Exporter)", priority = 61)]
        public static void ExportAllFbx()
        {
            // com.unity.formats.fbx is optional; call it through reflection so the SDK compiles without it.
            var exporter = Type.GetType("UnityEditor.Formats.Fbx.Exporter.ModelExporter, Unity.Formats.Fbx.Editor");
            var method = exporter?.GetMethod("ExportObject", BindingFlags.Public | BindingFlags.Static, null,
                new[] { typeof(string), typeof(Object) }, null);
            if (method == null)
            {
                EditorUtility.DisplayDialog("FBX Exporter missing",
                    "Install the 'FBX Exporter' package (com.unity.formats.fbx) from the Package Manager, then run this again.", "OK");
                return;
            }
            Directory.CreateDirectory(RigFolder);
            foreach (HOCharacter c in Enum.GetValues(typeof(HOCharacter)))
            {
                var go = BuildSkeleton(c, $"HO_{c}_Rig");
                try { method.Invoke(null, new object[] { Path.GetFullPath($"{RigFolder}/HO_{c}_Rig.fbx"), go }); }
                finally { Object.DestroyImmediate(go); }
            }
            AssetDatabase.Refresh();
            EditorUtility.RevealInFinder(RigFolder);
        }
    }
}
