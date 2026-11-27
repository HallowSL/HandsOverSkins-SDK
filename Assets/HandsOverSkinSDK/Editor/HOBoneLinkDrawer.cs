using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEditor.IMGUI.Controls;
using UnityEngine;

namespace HandsOverSkinSDK.Editor
{
    /// <summary>
    /// Extra Links row: "model bone → game bone", each with a searchable dropdown listing the bones of the skin's
    /// Humanoid Source and of the selected character's game rig, grouped by body region. Free typing still works.
    /// </summary>
    [CustomPropertyDrawer(typeof(HOBoneLink))]
    public class HOBoneLinkDrawer : PropertyDrawer
    {
        private const float ButtonW = 20f, ArrowW = 18f;

        public override float GetPropertyHeight(SerializedProperty property, GUIContent label) => EditorGUIUtility.singleLineHeight;

        public override void OnGUI(Rect position, SerializedProperty property, GUIContent label)
        {
            var def = property.serializedObject.targetObject as HOSkinDefinition;
            var src = property.FindPropertyRelative("sourceBone");
            var game = property.FindPropertyRelative("gameBone");

            EditorGUI.BeginProperty(position, label, property);
            float half = (position.width - ArrowW) * 0.5f;
            var left = new Rect(position.x, position.y, half, position.height);
            var arrow = new Rect(left.xMax, position.y, ArrowW, position.height);
            var right = new Rect(arrow.xMax, position.y, half, position.height);

            var srcBones = def != null ? SourceBones(def.humanoidSource) : null;
            var gameBones = def != null ? GameBones(def.character) : null;

            BoneField(left, src, srcBones, "Model bone", def != null && def.humanoidSource != null
                ? $"Bones of {def.humanoidSource.name}" : "Set a Humanoid Source to list its bones");
            EditorGUI.LabelField(arrow, "→", EditorStyles.centeredGreyMiniLabel);
            BoneField(right, game, gameBones, "Game bone", def != null ? $"{def.character} game rig" : "Game rig");
            EditorGUI.EndProperty();
        }

        internal static void BoneField(Rect r, SerializedProperty prop, List<(string cat, string name)> bones, string placeholder, string title)
        {
            var text = new Rect(r.x, r.y, r.width - ButtonW - 2, r.height);
            var btn = new Rect(text.xMax + 2, r.y, ButtonW, r.height);

            string v = prop.stringValue ?? "";
            bool unknown = bones != null && v.Length > 0 && !bones.Any(b => b.name == v);
            var prev = GUI.color;
            if (unknown) GUI.color = new Color(1f, 0.6f, 0.6f);
            prop.stringValue = EditorGUI.TextField(text, new GUIContent("", unknown ? $"'{v}' isn't in the list ({title})." : title), v);
            GUI.color = prev;
            if (v.Length == 0 && Event.current.type == EventType.Repaint)
                EditorStyles.centeredGreyMiniLabel.Draw(text, placeholder, false, false, false, false);

            using (new EditorGUI.DisabledScope(bones == null || bones.Count == 0))
                if (GUI.Button(btn, EditorGUIUtility.IconContent("icon dropdown"), EditorStyles.iconButton))
                {
                    var so = prop.serializedObject;
                    var path = prop.propertyPath;
                    var target = so.targetObject;
                    new BoneDropdown(title, bones, picked =>
                    {
                        SerializedObject s = so;
                        try { s.Update(); } catch { s = new SerializedObject(target); }
                        var p = s.FindProperty(path);
                        if (p == null) return;
                        p.stringValue = picked;
                        s.ApplyModifiedProperties();
                    }).Show(btn);
                }
        }

        // ------------------------------------------------------------------ bone lists (cached)
        private static readonly Dictionary<int, List<(string, string)>> _srcCache = new Dictionary<int, List<(string, string)>>();
        private static readonly Dictionary<HOCharacter, List<(string, string)>> _gameCache = new Dictionary<HOCharacter, List<(string, string)>>();

        /// <summary>Bones of the source model that can be in the follow rig: skinned bones and their parents.</summary>
        internal static List<(string cat, string name)> SourceBones(GameObject model)
        {
            if (model == null) return null;
            int key = model.GetInstanceID();
            if (_srcCache.TryGetValue(key, out var cached)) return cached;

            var set = new HashSet<Transform>();
            foreach (var smr in model.GetComponentsInChildren<SkinnedMeshRenderer>(true))
            {
                foreach (var b in smr.bones) if (b != null) set.Add(b);
                if (smr.rootBone != null) set.Add(smr.rootBone);
            }
            foreach (var b in set.ToList())
                for (var p = b.parent; p != null && p != model.transform; p = p.parent) set.Add(p);
            set.Remove(model.transform);

            // regions from the Humanoid Avatar, when there is one
            var region = new Dictionary<Transform, string>();
            var anim = model.GetComponentInChildren<Animator>(true);
            var avatar = anim != null ? anim.avatar : null;
            if (avatar != null && avatar.isHuman)
            {
                var byName = model.GetComponentsInChildren<Transform>(true).GroupBy(t => t.name).ToDictionary(g => g.Key, g => g.First());
                foreach (var hb in avatar.humanDescription.human)
                    if (byName.TryGetValue(hb.boneName, out var t) && HOHumanoidMap.FromHumanName.TryGetValue(hb.humanName, out var b))
                        region[t] = RegionOf(b);
            }

            var list = new List<(string, string)>();
            foreach (var t in model.GetComponentsInChildren<Transform>(true)) // hierarchy order
            {
                if (!set.Contains(t)) continue;
                string cat = "Other";
                for (var a = t; a != null && a != model.transform; a = a.parent)
                    if (region.TryGetValue(a, out var c)) { cat = c; break; }
                if (region.Count == 0) cat = NameRegion(t);
                list.Add((cat, t.name));
            }
            list = Sorted(list);
            _srcCache[key] = list;
            return list;
        }

        internal static List<(string cat, string name)> GameBones(HOCharacter character)
        {
            if (_gameCache.TryGetValue(character, out var cached)) return cached;
            var rig = HORigDatabase.Get(character);
            if (rig == null) return null;

            var list = new List<(string, string)>();
            foreach (var path in rig.BonePaths)
            {
                var parts = path.Split('/');
                string name = parts[parts.Length - 1];
                string cat = "Body";
                for (int i = parts.Length - 1; i >= 0; i--)
                {
                    string c = GameRegion(parts[i]);
                    if (c != null) { cat = c; break; }
                }
                list.Add((cat, name));
            }
            // shortcuts for the bones people usually want
            string[] common = { "Cards_left", "Cards_right", "eyelid_top.l", "eyelid_top.r", "eyelid_bot.l", "eyelid_bot.r", "c_eye.l", "c_eye.r",
                                "c_jawbone.x", "c_eyebrow_full.l", "c_eyebrow_full.r", "head.x", "neck.x", "spine_03.x", "spine_01.x", "root.x" };
            foreach (var n in common) if (rig.Bones.Contains(n)) list.Add(("★ Common", n));
            list = Sorted(list);
            _gameCache[character] = list;
            return list;
        }

        private static readonly string[] CatOrder = { "★ Common", "Head & Face", "Body", "Left Arm", "Left Hand", "Right Arm", "Right Hand", "Left Leg", "Right Leg", "Other" };
        private static List<(string, string)> Sorted(List<(string cat, string name)> l) =>
            l.Select((x, i) => (x, i)).OrderBy(p => { int k = Array.IndexOf(CatOrder, p.x.cat); return k < 0 ? 99 : k; }).ThenBy(p => p.i)
             .Select(p => p.x).ToList();

        private static string RegionOf(HumanBodyBones b)
        {
            string n = b.ToString();
            if (n.Contains("Head") || n.Contains("Neck") || n.Contains("Eye") || n.Contains("Jaw")) return "Head & Face";
            bool l = n.StartsWith("Left"), r = n.StartsWith("Right");
            if (n.Contains("Thumb") || n.Contains("Index") || n.Contains("Middle") || n.Contains("Ring") || n.Contains("Little") || n.EndsWith("Hand"))
                return l ? "Left Hand" : "Right Hand";
            if (n.Contains("Shoulder") || n.Contains("Arm")) return l ? "Left Arm" : "Right Arm";
            if (n.Contains("Leg") || n.Contains("Foot") || n.Contains("Toes")) return l ? "Left Leg" : "Right Leg";
            return "Body";
        }

        /// <summary>Game (Auto-Rig Pro) region of a bone, decided by the nearest landmark ancestor.</summary>
        private static string GameRegion(string n)
        {
            switch (n)
            {
                case "head.x": case "neck.x": return "Head & Face";
                case "hand.l": return "Left Hand";
                case "hand.r": return "Right Hand";
                case "shoulder.l": case "arm_stretch.l": case "forearm_stretch.l": return "Left Arm";
                case "shoulder.r": case "arm_stretch.r": case "forearm_stretch.r": return "Right Arm";
                case "thigh_stretch.l": case "leg_stretch.l": case "foot.l": return "Left Leg";
                case "thigh_stretch.r": case "leg_stretch.r": case "foot.r": return "Right Leg";
            }
            return null;
        }

        /// <summary>Fallback for non-Humanoid sources: guess the region from the bone's own name.</summary>
        private static string NameRegion(Transform t)
        {
            string n = t.name.ToLowerInvariant();
            bool l = n.Contains("_l_") || n.EndsWith("_l") || n.EndsWith(".l") || n.Contains("left");
            bool r = n.Contains("_r_") || n.EndsWith("_r") || n.EndsWith(".r") || n.Contains("right");
            if (n.Contains("head") || n.Contains("eye") || n.Contains("lid") || n.Contains("jaw") || n.Contains("neck")) return "Head & Face";
            if (n.Contains("hand") || n.Contains("finger") || n.Contains("thumb")) return l ? "Left Hand" : r ? "Right Hand" : "Other";
            if (n.Contains("arm") || n.Contains("clavicle") || n.Contains("shoulder")) return l ? "Left Arm" : r ? "Right Arm" : "Other";
            if (n.Contains("leg") || n.Contains("thigh") || n.Contains("calf") || n.Contains("foot") || n.Contains("toe")) return l ? "Left Leg" : r ? "Right Leg" : "Other";
            return "Other";
        }

        [InitializeOnLoadMethod]
        private static void ClearOnChange()
        {
            EditorApplication.projectChanged += () => { _srcCache.Clear(); _gameCache.Clear(); };
        }

        // ------------------------------------------------------------------ searchable dropdown
        private class BoneDropdown : AdvancedDropdown
        {
            private readonly string _title;
            private readonly List<(string cat, string name)> _items;
            private readonly Action<string> _pick;

            public BoneDropdown(string title, List<(string cat, string name)> items, Action<string> pick) : base(new AdvancedDropdownState())
            {
                _title = title; _items = items; _pick = pick;
                minimumSize = new Vector2(280, 420);
            }

            protected override AdvancedDropdownItem BuildRoot()
            {
                var root = new AdvancedDropdownItem(_title);
                var cats = new Dictionary<string, AdvancedDropdownItem>();
                var seen = new HashSet<(string, string)>();
                int id = 1;
                foreach (var (cat, name) in _items)
                {
                    if (!seen.Add((cat, name))) continue;
                    if (!cats.TryGetValue(cat, out var c)) { c = new AdvancedDropdownItem(cat) { id = id++ }; cats[cat] = c; root.AddChild(c); }
                    c.AddChild(new BoneItem(name) { id = id++ });
                }
                return root;
            }

            protected override void ItemSelected(AdvancedDropdownItem item)
            {
                if (item is BoneItem b) _pick(b.Bone);
            }

            private class BoneItem : AdvancedDropdownItem
            {
                public readonly string Bone;
                public BoneItem(string bone) : base(bone) { Bone = bone; }
            }
        }
    }
}
