using UnityEditor;
using UnityEngine;

namespace HandsOverSkinSDK.Editor
{
    [CustomEditor(typeof(HOSkinDefinition))]
    public class HOSkinDefinitionEditor : UnityEditor.Editor
    {
        public override void OnInspectorGUI()
        {
            var def = (HOSkinDefinition)target;
            using (new EditorGUILayout.HorizontalScope())
            {
                if (GUILayout.Button("Open in Skin Creator", GUILayout.Height(24))) HOSkinCreatorWindow.Open(def);
                if (GUILayout.Button("Auto-Map", GUILayout.Height(24))) HOSkinAutoMapper.AutoMap(def);
                if (GUILayout.Button("Preview", GUILayout.Height(24))) HOWorkbenchTools.Preview(def);
            }
            if (def.humanoidSource != null && GUILayout.Button($"Retarget Humanoid → {def.character} rig", GUILayout.Height(22)))
            {
                try { HOHumanoidRetargeter.RetargetInto(def); }
                catch (System.Exception e) { Debug.LogException(e); }
                GUIUtility.ExitGUI();
            }
            if (def.humanoidSource != null && GUILayout.Button(new GUIContent("Suggest Extra Links (tongue, jaw, ears, brows…)",
                    "Match model bones the Avatar doesn't map to the game rig's face/extra bones by name. Review them, then retarget."), GUILayout.Height(20)))
            {
                var found = new System.Collections.Generic.List<string>();
                int n = HOLinkSuggester.Suggest(def, found);
                Debug.Log(n == 0 ? $"[HOSkinSDK] No new extra links found for {def.name}."
                                 : $"[HOSkinSDK] Added {n} extra link(s) to {def.name}: " + string.Join(", ", found));
            }
            if (def.followRig != null && GUILayout.Button("Find Jiggle Bones", GUILayout.Height(20)))
            {
                int n = HOJiggleTools.FindChains(def);
                Debug.Log($"[HOSkinSDK] Added {n} jiggle chain(s) to {def.name}.");
            }
            EditorGUILayout.Space(4);

            int skinType = SkinTypeFor(def.skinId);
            EditorGUILayout.HelpBox(
                $"Network skin number: {skinType}  (derived from the Skin Id; every player with this skin computes the same number).\n" +
                "Mapping a body part replaces the character's default part (Hair, Head, Outfit, HandL, HandR). " +
                "Hat, GloveL, GloveR and Body are extra slots.", MessageType.None);

            DrawDefaultInspector();
        }

        /// <summary>Same FNV-1a hash the plugin uses (HandsOverSkins.API.SkinAPI.ComputeSkinType).</summary>
        public static int SkinTypeFor(string id)
        {
            if (string.IsNullOrEmpty(id)) return 0;
            unchecked
            {
                uint h = 2166136261;
                foreach (char c in id.ToLowerInvariant()) { h ^= c; h *= 16777619; }
                return 1000 + (int)(h & 0x3FFFFFFF);
            }
        }
    }

    [CustomEditor(typeof(HOSkinPack))]
    public class HOSkinPackEditor : UnityEditor.Editor
    {
        public override void OnInspectorGUI()
        {
            var pack = (HOSkinPack)target;
            using (new EditorGUILayout.HorizontalScope())
            {
                if (GUILayout.Button("Build & Install", GUILayout.Height(24))) Log(HOSkinBuilder.BuildPack(pack, true, false));
                if (GUILayout.Button("Thunderstore Zip", GUILayout.Height(24))) Log(HOSkinBuilder.BuildPack(pack, false, true));
            }
            EditorGUILayout.Space(4);
            DrawDefaultInspector();
        }

        private static void Log(HOSkinBuilder.Result r)
        {
            foreach (var i in r.Issues)
                if (i.Severity == HOSeverity.Error) Debug.LogError("[HOSkinSDK] " + i.Message, i.Context);
                else if (i.Severity == HOSeverity.Warning) Debug.LogWarning("[HOSkinSDK] " + i.Message, i.Context);
            if (r.Success) Debug.Log($"[HOSkinSDK] Built {r.BundlePath}{(r.InstalledPath != null ? " → " + r.InstalledPath : "")}{(r.PackagePath != null ? " | " + r.PackagePath : "")}");
        }
    }
}
