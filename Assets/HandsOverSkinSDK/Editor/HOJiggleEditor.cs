using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using UnityEditor;
using UnityEngine;

namespace HandsOverSkinSDK.Editor
{
    /// <summary>Jiggle chain row: bone (with dropdown) + children toggle, preset, and the three sliders.</summary>
    [CustomPropertyDrawer(typeof(HOJiggleChain))]
    public class HOJiggleChainDrawer : PropertyDrawer
    {
        private static float Line => EditorGUIUtility.singleLineHeight + 2f;

        public override float GetPropertyHeight(SerializedProperty property, GUIContent label) => Line * 5f;

        public override void OnGUI(Rect position, SerializedProperty property, GUIContent label)
        {
            var def = property.serializedObject.targetObject as HOSkinDefinition;
            var bone = property.FindPropertyRelative("rootBone");
            var kids = property.FindPropertyRelative("includeChildren");
            var preset = property.FindPropertyRelative("preset");
            var stiff = property.FindPropertyRelative("stiffness");
            var damp = property.FindPropertyRelative("damping");
            var grav = property.FindPropertyRelative("gravity");

            EditorGUI.BeginProperty(position, label, property);
            var r = new Rect(position.x, position.y, position.width, EditorGUIUtility.singleLineHeight);

            // line 1: bone + children
            float toggleW = 90f;
            var boneRect = new Rect(r.x, r.y, r.width - toggleW - 4, r.height);
            HOBoneLinkDrawer.BoneField(boneRect, bone, def != null ? HOBoneLinkDrawer.SourceBones(def.humanoidSource) : null,
                "Bone (hair, tail, ear…)", def != null && def.humanoidSource != null ? $"Bones of {def.humanoidSource.name}" : "Set a Humanoid Source to list its bones");
            kids.boolValue = EditorGUI.ToggleLeft(new Rect(boneRect.xMax + 4, r.y, toggleW, r.height), "+ children", kids.boolValue);

            // line 2: preset
            r.y += Line;
            EditorGUI.BeginChangeCheck();
            EditorGUI.PropertyField(r, preset);
            if (EditorGUI.EndChangeCheck() && preset.enumValueIndex != (int)HOJigglePreset.Custom)
            {
                var tmp = new HOJiggleChain { preset = (HOJigglePreset)preset.enumValueIndex };
                tmp.ApplyPreset();
                stiff.floatValue = tmp.stiffness; damp.floatValue = tmp.damping; grav.floatValue = tmp.gravity;
            }

            // lines 3-5: values (editing one switches the preset to Custom)
            EditorGUI.BeginChangeCheck();
            r.y += Line; EditorGUI.Slider(r, stiff, 0f, 1f);
            r.y += Line; EditorGUI.Slider(r, damp, 0f, 1f);
            r.y += Line; EditorGUI.Slider(r, grav, 0f, 1f);
            if (EditorGUI.EndChangeCheck()) preset.enumValueIndex = (int)HOJigglePreset.Custom;
            EditorGUI.EndProperty();
        }
    }

    public static class HOJiggleTools
    {
        private static readonly Regex Splitter = new Regex(@"[^A-Za-z0-9]+|(?<=[a-z])(?=[A-Z])|(?<=[A-Za-z])(?=[0-9])");

        private static readonly (string[] words, HOJigglePreset preset)[] Kinds =
        {
            (new[] { "hair", "ponytail", "braid", "bang", "bangs", "fringe", "pigtail", "twintail", "ahoge" }, HOJigglePreset.Soft),
            (new[] { "breast", "boob", "boobs", "bust", "belly", "fat", "butt", "glute" }, HOJigglePreset.Bouncy),
            (new[] { "tail", "tentacle" }, HOJigglePreset.Soft),
            (new[] { "ear", "ears", "antenna", "antennae", "whisker" }, HOJigglePreset.Stiff),
            (new[] { "skirt", "cape", "cloak", "coat", "ribbon", "tie", "scarf", "tassel", "earring", "chain", "cloth", "sleeve" }, HOJigglePreset.Floppy),
            (new[] { "jiggle", "spring", "dyn", "dynamic", "physics", "phys", "swing" }, HOJigglePreset.Soft),
        };

        /// <summary>Add jiggle chains for follow-rig bones whose names look like hair, tails, ears, breasts, skirts, …</summary>
        public static int FindChains(HOSkinDefinition def, List<string> log = null)
        {
            if (def == null || def.followRig == null) return 0;
            var bones = def.followRig.bones;
            var hits = new Dictionary<int, HOJigglePreset>();
            for (int i = 0; i < bones.Count; i++)
            {
                if (!string.IsNullOrEmpty(bones[i].gameBone)) continue;
                var tokens = Splitter.Split(bones[i].name).Where(s => s.Length > 0).Select(s => s.ToLowerInvariant()).ToList();
                foreach (var (words, preset) in Kinds)
                    if (words.Any(tokens.Contains)) { hits[i] = preset; break; }
            }
            var existing = new HashSet<string>((def.jiggle ?? new List<HOJiggleChain>()).Where(c => c != null).Select(c => c.rootBone));
            Undo.RecordObject(def, "Find jiggle bones");
            if (def.jiggle == null) def.jiggle = new List<HOJiggleChain>();
            int added = 0;
            foreach (var kv in hits.OrderBy(k => k.Key))
            {
                // topmost of each chain only; "+ children" covers the rest
                bool nested = false;
                for (int p = bones[kv.Key].parent; p >= 0; p = bones[p].parent) if (hits.ContainsKey(p)) { nested = true; break; }
                if (nested || existing.Contains(bones[kv.Key].name)) continue;
                var c = new HOJiggleChain { rootBone = bones[kv.Key].name, preset = kv.Value, includeChildren = true };
                c.ApplyPreset();
                def.jiggle.Add(c);
                log?.Add($"Jiggle: {c.rootBone} ({c.preset})");
                added++;
            }
            EditorUtility.SetDirty(def);
            return added;
        }

        /// <summary>Jiggle section for the Skin Creator / definition inspector.</summary>
        public static void DrawSection(HOSkinDefinition def, SerializedObject so)
        {
            if (def == null) return;
            EditorGUILayout.Space(4);
            EditorGUILayout.LabelField("Jiggle (Follow Rig skins)", EditorStyles.miniBoldLabel);
            if (def.followRig == null)
            {
                EditorGUILayout.HelpBox("Jiggle bones need a Follow Rig skin: retarget a Humanoid Source in Follow Rig mode first.", MessageType.None);
                return;
            }
            using (new EditorGUILayout.HorizontalScope())
            {
                if (GUILayout.Button(new GUIContent("Find Jiggle Bones", "Adds hair, tails, ears, breasts, skirts, … found by bone name."), GUILayout.Height(20)))
                {
                    so.ApplyModifiedProperties();
                    int n = FindChains(def);
                    so.Update();
                    EditorWindow.focusedWindow?.ShowNotification(new GUIContent(n > 0 ? $"Added {n} jiggle chain(s)" : "No jiggle bones found by name"));
                }
                if (GUILayout.Button(new GUIContent("Refresh Preview", "Rebuild the workbench preview with the current jiggle settings."), GUILayout.Height(20)))
                {
                    so.ApplyModifiedProperties();
                    HOWorkbenchTools.Preview(def);
                }
            }
            EditorGUILayout.PropertyField(so.FindProperty("jiggle"), new GUIContent("Jiggle Chains"), true);
            var problems = new List<string>();
            HOJiggle.Resolve(def.followRig, def.jiggle, problems);
            foreach (var p in problems) EditorGUILayout.HelpBox(p, MessageType.Warning);
        }
    }
}
