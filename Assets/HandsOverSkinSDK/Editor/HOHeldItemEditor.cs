using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;

namespace HandsOverSkinSDK.Editor
{
    [CustomPropertyDrawer(typeof(HOHeldOffset))]
    public class HOHeldOffsetDrawer : PropertyDrawer
    {
        private static float Line => EditorGUIUtility.singleLineHeight + 2f;
        public override float GetPropertyHeight(SerializedProperty property, GUIContent label) => Line * 5f;

        public override void OnGUI(Rect position, SerializedProperty property, GUIContent label)
        {
            var def = property.serializedObject.targetObject as HOSkinDefinition;
            var r = new Rect(position.x, position.y, position.width, EditorGUIUtility.singleLineHeight);
            var labelW = EditorGUIUtility.labelWidth;
            EditorGUI.LabelField(new Rect(r.x, r.y, labelW, r.height), "Target");
            HOBoneLinkDrawer.BoneField(new Rect(r.x + labelW, r.y, r.width - labelW, r.height), property.FindPropertyRelative("target"),
                def != null ? HOBoneLinkDrawer.GameBones(def.character) : null, "Cards_left", def != null ? $"{def.character} game rig" : "Game rig");
            r.y += Line; EditorGUI.PropertyField(r, property.FindPropertyRelative("position"));
            r.y += Line; EditorGUI.PropertyField(r, property.FindPropertyRelative("rotation"));
            r.y += Line; EditorGUI.PropertyField(r, property.FindPropertyRelative("scale"));
            r.y += Line;
            using (new EditorGUI.DisabledScope(def != null && def.followRig == null))
                EditorGUI.PropertyField(r, property.FindPropertyRelative("followSkinHand"),
                    new GUIContent("Follow Model Hand", def != null && def.followRig == null
                        ? "Only used by Follow Rig skins (this skin is retargeted onto the game rig, so its hand IS the game hand)."
                        : "Place relative to the model's own hand (edited on its A-pose) instead of the game hand."));
        }
    }

    /// <summary>Held items section + scene handles to place them on the Workbench preview.</summary>
    [InitializeOnLoad]
    public static class HOHeldItemTools
    {
        private static HOSkinDefinition _editing;
        private static int _selected;

        static HOHeldItemTools() { SceneView.duringSceneGui += OnScene; }

        public static void DrawSection(HOSkinDefinition def, SerializedObject so)
        {
            if (def == null) return;
            EditorGUILayout.Space(4);
            EditorGUILayout.LabelField("Held Items (cards)", EditorStyles.miniBoldLabel);
            using (new EditorGUILayout.HorizontalScope())
            {
                if (GUILayout.Button(new GUIContent("Add Card Holders", "Adds Cards_left and Cards_right with no offset."), GUILayout.Height(20)))
                {
                    so.ApplyModifiedProperties();
                    Undo.RecordObject(def, "Add card holders");
                    foreach (var n in new[] { "Cards_left", "Cards_right" })
                        if (!def.heldItems.Any(h => h != null && h.target == n)) def.heldItems.Add(new HOHeldOffset { target = n });
                    EditorUtility.SetDirty(def);
                    so.Update();
                    Sync(def);
                }
                bool editing = _editing == def;
                bool now = GUILayout.Toggle(editing, new GUIContent("Edit Held Items in Scene",
                    "Shows card outlines on the Workbench preview with move/rotate handles (W / E switch tools)."), "Button", GUILayout.Height(20));
                if (now != editing)
                {
                    so.ApplyModifiedProperties();
                    if (now) StartEditing(def); else StopEditing();
                    SceneView.RepaintAll();
                }
            }
            if (_editing == def && def.followRig != null)
            {
                var fp = FollowPreview(def);
                if (fp != null)
                {
                    bool rest = GUILayout.Toggle(fp.holdRestPose, new GUIContent("Model A-pose (no animation needed)",
                        "Show the model in its own rest pose while placing the cards. Off = follow the game rig like in game."), "Button");
                    if (rest != fp.holdRestPose) { fp.holdRestPose = rest; Sync(def); }
                }
            }
            if (_editing == def && def.heldItems.Count > 1)
                _selected = EditorGUILayout.Popup("Handle on", Mathf.Clamp(_selected, 0, def.heldItems.Count - 1),
                    def.heldItems.Select((h, i) => $"{i}: {h?.target}").ToArray());
            EditorGUI.BeginChangeCheck();
            EditorGUILayout.PropertyField(so.FindProperty("heldItems"), new GUIContent("Held Item Offsets"), true);
            if (EditorGUI.EndChangeCheck()) { so.ApplyModifiedProperties(); Sync(def); }
        }

        private static HOFollowRigPreview FollowPreview(HOSkinDefinition def)
        {
            var wb = HOWorkbenchTools.FindWorkbench();
            if (wb == null || wb.definition != def || wb.previewInstance == null) return null;
            return wb.previewInstance.GetComponent<HOFollowRigPreview>();
        }

        private static void StopEditing()
        {
            if (_editing != null)
            {
                var fp = FollowPreview(_editing);
                if (fp != null) fp.holdRestPose = false;
            }
            _editing = null;
        }

        private static void StartEditing(HOSkinDefinition def)
        {
            var wb = HOWorkbenchTools.FindWorkbench();
            if (wb == null || wb.definition != def || wb.previewInstance == null) HOWorkbenchTools.Preview(def);
            wb = HOWorkbenchTools.FindWorkbench();
            if (wb == null || wb.previewInstance == null) return;
            _editing = def;
            var follow = wb.previewInstance.GetComponent<HOFollowRigPreview>();
            if (follow != null) { follow.holdRestPose = true; follow.ResetToRest(); }
            if (def.heldItems.Count == 0)
            {
                Undo.RecordObject(def, "Add card holders");
                def.heldItems.Add(new HOHeldOffset { target = "Cards_left" });
                def.heldItems.Add(new HOHeldOffset { target = "Cards_right" });
                EditorUtility.SetDirty(def);
            }
            Sync(def);
            Selection.activeGameObject = wb.previewInstance;
            SceneView.lastActiveSceneView?.FrameSelected();
        }

        /// <summary>Push the definition's offsets into the preview.</summary>
        public static void Sync(HOSkinDefinition def)
        {
            var p = Preview(def);
            if (p == null) return;
            p.offsets = def.heldItems;
            p.Apply();
            SceneView.RepaintAll();
        }

        private static HOHeldItemPreview Preview(HOSkinDefinition def)
        {
            var wb = HOWorkbenchTools.FindWorkbench();
            if (wb == null || wb.definition != def || wb.previewInstance == null) return null;
            var p = wb.previewInstance.GetComponent<HOHeldItemPreview>();
            if (p == null) p = wb.previewInstance.AddComponent<HOHeldItemPreview>();
            if (p.source == null) p.source = def.skinPrefab;
            return p;
        }

        private static void OnScene(SceneView view)
        {
            var def = _editing;
            if (def == null || def.heldItems == null || def.heldItems.Count == 0) return;
            var prev = Preview(def);
            if (prev == null) return;
            prev.offsets = def.heldItems;
            prev.Apply();

            for (int i = 0; i < def.heldItems.Count; i++)
            {
                var o = def.heldItems[i];
                if (o == null || !prev.TryGetRest(o.target, out var rest)) continue;
                var t = rest.t;
                Handles.color = new Color(1f, 0.85f, 0.2f);
                Handles.Label(t.position + Vector3.up * 0.05f, o.target);
                if (i != Mathf.Clamp(_selected, 0, def.heldItems.Count - 1))
                {
                    float size = HandleUtility.GetHandleSize(t.position) * 0.08f;
                    if (Handles.Button(t.position, Quaternion.identity, size, size, Handles.SphereHandleCap)) _selected = i;
                    continue;
                }

                var parent = t.parent;
                Quaternion parentRot = parent != null ? parent.rotation : Quaternion.identity;
                EditorGUI.BeginChangeCheck();
                Vector3 pos = t.position; Quaternion rot = t.rotation;
                if (Tools.current == Tool.Rotate) rot = Handles.RotationHandle(rot, pos);
                else pos = Handles.PositionHandle(pos, Tools.pivotRotation == PivotRotation.Local ? rot : Quaternion.identity);
                if (EditorGUI.EndChangeCheck())
                {
                    Undo.RecordObject(def, "Move held item");
                    // invert HOHeldItemPreview.Compose (and, on the model's hand, SkinHand.ToWorld)
                    Vector3 local; Quaternion localRot; Vector3 basePos = rest.p;
                    if (prev.TryGetSkinHand(o, rest, out var hand)) { hand.FromWorld(pos, rot, out local, out localRot); basePos = Vector3.zero; }
                    else
                    {
                        local = parent != null ? parent.InverseTransformPoint(pos) : pos;
                        localRot = Quaternion.Inverse(parentRot) * rot;
                    }
                    o.position = Quaternion.Inverse(rest.r) * (local - basePos);
                    o.rotation = (Quaternion.Inverse(rest.r) * localRot).eulerAngles;
                    EditorUtility.SetDirty(def);
                    prev.Apply();
                }
            }
        }
    }
}
