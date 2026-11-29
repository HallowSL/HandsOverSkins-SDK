using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;

namespace HandsOverSkinSDK.Editor
{
    /// <summary>Skin Creator section for random material variants, with a Workbench preview of each one.</summary>
    public static class HOMaterialVariantTools
    {
        private static int _previewIndex; // 0 = the skin's own materials

        public static void DrawSection(HOSkinDefinition def, SerializedObject so)
        {
            if (def == null) return;
            EditorGUILayout.Space(4);
            EditorGUILayout.LabelField("Material Variants (random)", EditorStyles.miniBoldLabel);
            EditorGUILayout.PropertyField(so.FindProperty("materialVariants"), new GUIContent("Variants",
                "Alternative material sets. One is picked at random when the skin is selected and for each match; everyone sees the same pick."), true);
            if (def.materialVariants == null || def.materialVariants.Count == 0) return;
            EditorGUILayout.PropertyField(so.FindProperty("variantsIncludeOriginal"), new GUIContent("Include Original",
                "The skin's own materials are one of the random choices too."));

            using (new EditorGUILayout.HorizontalScope())
            {
                if (GUILayout.Button(new GUIContent("Add Variant From Skin Materials", "New variant with a row for every material the skin uses; fill in the To column."), GUILayout.Height(18)))
                {
                    so.ApplyModifiedProperties();
                    Undo.RecordObject(def, "Add material variant");
                    def.materialVariants.Add(new HOMaterialVariant
                    {
                        name = $"Variant {def.materialVariants.Count + 1}",
                        swaps = def.AllMaterials.Select(m => new HOMaterialSwap { from = m }).ToList(),
                    });
                    EditorUtility.SetDirty(def);
                    so.Update();
                }
                var names = new List<string> { "Original" };
                names.AddRange(def.materialVariants.Select((v, i) => v == null ? $"{i + 1}" : $"{i + 1}: {v.name}"));
                _previewIndex = Mathf.Clamp(_previewIndex, 0, names.Count - 1);
                int next = EditorGUILayout.Popup(_previewIndex, names.ToArray(), GUILayout.Width(150));
                if (GUILayout.Button("Preview", GUILayout.Width(60), GUILayout.Height(18)) || next != _previewIndex)
                {
                    _previewIndex = next;
                    so.ApplyModifiedProperties();
                    Preview(def, _previewIndex);
                }
            }
        }

        /// <summary>Put variant <paramref name="index"/> (0 = original) on the Workbench preview's renderers.</summary>
        public static void Preview(HOSkinDefinition def, int index)
        {
            var wb = HOWorkbenchTools.FindWorkbench();
            if (wb == null || wb.definition != def || wb.previewInstance == null) HOWorkbenchTools.Preview(def);
            wb = HOWorkbenchTools.FindWorkbench();
            if (wb == null || wb.previewInstance == null || def.skinPrefab == null) return;

            // the prefab's own materials per renderer, so switching between variants always starts from the original
            var original = def.skinPrefab.GetComponentsInChildren<Renderer>(true)
                .GroupBy(r => r.name).ToDictionary(g => g.Key, g => g.First().sharedMaterials);
            var swap = new Dictionary<Material, Material>();
            if (index > 0 && index <= def.materialVariants.Count && def.materialVariants[index - 1] != null)
                foreach (var sw in def.materialVariants[index - 1].swaps)
                    if (sw != null && sw.from != null && sw.to != null) swap[sw.from] = sw.to;

            foreach (var r in wb.previewInstance.GetComponentsInChildren<Renderer>(true))
            {
                if (!original.TryGetValue(r.name, out var mats)) continue;
                r.sharedMaterials = mats.Select(m => m != null && swap.TryGetValue(m, out var to) ? to : m).ToArray();
            }
            SceneView.RepaintAll();
        }
    }
}
