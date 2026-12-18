using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using UnityEditor;
using UnityEngine;

namespace HandsOverSkinSDK.Editor
{
    /// <summary>
    /// Guesses body parts from renderer names, following the base game's naming
    /// (Ben_skin_2_Cowboy, Ben_skin_2_Cowboy_head, Lisa_skin_2_cat_hand_L, Livia_skin_2_mime_glove_R, ...).
    /// Note: in the base game a skin mesh called "*_head" is headwear and is mapped to Hat (sometimes Hat+Hair).
    /// </summary>
    public static class HOSkinAutoMapper
    {
        private static readonly Regex Splitter = new Regex(@"[_\.\s\-]+|(?<=[a-z])(?=[A-Z])|\d+");

        private static bool Any(HashSet<string> tokens, params string[] words) => words.Any(tokens.Contains);

        public static HOBodyPart Guess(string rendererName)
        {
            var tokenList = Splitter.Split(rendererName).Where(t => t.Length > 0).Select(t => t.ToLowerInvariant()).ToList();
            var tokens = new HashSet<string>(tokenList);
            string last = tokenList.LastOrDefault() ?? "";
            bool left = Any(tokens, "l", "left", "lft");
            bool right = Any(tokens, "r", "right", "rgt");
            bool isRight = right && !left;

            if (Any(tokens, "glove", "gloves", "mitt", "mitten", "gauntlet")) return isRight ? HOBodyPart.GloveR : HOBodyPart.GloveL;
            if (Any(tokens, "hand", "hands", "arm", "arms", "forearm")) return isRight ? HOBodyPart.HandR : HOBodyPart.HandL;
            if (Any(tokens, "hair", "wig", "ponytail", "bangs")) return HOBodyPart.Hair;
            if (Any(tokens, "hat", "cap", "helmet", "hood", "crown", "beanie", "headwear", "bandana") || last == "head")
                return HOBodyPart.Hat;
            if (Any(tokens, "face", "mask") && !tokens.Contains("outfit")) return HOBodyPart.Head;
            if (tokens.Contains("body") && !tokens.Contains("outfit")) return HOBodyPart.Body;
            return HOBodyPart.Outfit;
        }

        /// <summary>Body part of a piece the Humanoid retargeter split off (exact suffixes it writes), or null.</summary>
        public static HOBodyPart? RegionPart(string rendererName)
        {
            if (rendererName.EndsWith("_StumpL", System.StringComparison.Ordinal)) return HOBodyPart.StumpL;
            if (rendererName.EndsWith("_StumpR", System.StringComparison.Ordinal)) return HOBodyPart.StumpR;
            if (rendererName.EndsWith("_Head", System.StringComparison.Ordinal)) return HOBodyPart.Head;
            if (rendererName.EndsWith("_HandL", System.StringComparison.Ordinal)) return HOBodyPart.HandL;
            if (rendererName.EndsWith("_HandR", System.StringComparison.Ordinal)) return HOBodyPart.HandR;
            return null;
        }

        /// <summary>Rebuild <see cref="HOSkinDefinition.bodyParts"/> from the prefab's renderers.</summary>
        public static int AutoMap(HOSkinDefinition def)
        {
            if (def == null || def.skinPrefab == null) return 0;
            Undo.RecordObject(def, "Auto-map body parts");

            var rig = HORigDatabase.Get(def.character);
            // Retarget output names its split pieces "<mesh>_Head" / "_HandL" / "_HandR". Those are the character's
            // head and hands, not headwear like the base game's "*_head" hat meshes.
            bool retargeted = def.humanoidSource != null || def.followRig != null;
            var groups = new Dictionary<HOBodyPart, List<SkinnedMeshRenderer>>();
            int count = 0;
            foreach (var smr in def.skinPrefab.GetComponentsInChildren<SkinnedMeshRenderer>(true))
            {
                // If the model still contains the base character's meshes, don't remap them.
                if (rig != null && rig.DefaultMeshes.Contains(smr.name)) continue;
                if (smr.name.EndsWith("_cutted") || smr.name.StartsWith("Rope_doll")) continue;

                var part = retargeted && RegionPart(smr.name) is HOBodyPart rp ? rp : Guess(smr.name);
                if (!groups.TryGetValue(part, out var list)) groups[part] = list = new List<SkinnedMeshRenderer>();
                list.Add(smr);
                count++;
            }

            def.bodyParts = groups.OrderBy(g => (int)g.Key)
                .Select(g => new HOBodyPartMapping { part = g.Key, renderers = g.Value }).ToList();
            def.SyncMaterialRows();
            EditorUtility.SetDirty(def);
            return count;
        }

        /// <summary>True when every bone of every skinned mesh already exists in the character's game rig.</summary>
        public static bool UsesGameRig(GameObject model, HOCharacter character)
        {
            var rig = HORigDatabase.Get(character);
            var smrs = model.GetComponentsInChildren<SkinnedMeshRenderer>(true);
            if (rig == null || smrs.Length == 0) return false;
            var bones = smrs.SelectMany(r => r.bones).Where(b => b != null).Select(b => b.name).Distinct().ToList();
            return bones.Count > 0 && bones.All(rig.Bones.Contains);
        }

        /// <summary>Create a definition next to a model/prefab and auto-map it (or retarget it when it's a foreign Humanoid rig).</summary>
        public static HOSkinDefinition CreateFromModel(GameObject model)
        {
            string modelPath = AssetDatabase.GetAssetPath(model);
            string folder = string.IsNullOrEmpty(modelPath) ? "Assets" : System.IO.Path.GetDirectoryName(modelPath).Replace('\\', '/');
            var def = ScriptableObject.CreateInstance<HOSkinDefinition>();
            def.skinPrefab = model;
            def.displayName = ObjectNames.NicifyVariableName(model.name.Replace("SK_", "").Replace("_", " "));
            def.author = HOSDKSettings.DefaultAuthor;
            string authorSlug = string.IsNullOrWhiteSpace(def.author) ? "yourname" : Regex.Replace(def.author.ToLowerInvariant(), "[^a-z0-9]+", "");
            def.skinId = authorSlug + "." + Regex.Replace(model.name.ToLowerInvariant(), "[^a-z0-9]+", "_").Trim('_');

            foreach (HOCharacter c in System.Enum.GetValues(typeof(HOCharacter)))
            {
                bool match = c == HOCharacter.Cj
                    // "cj" is short: only as its own word (SK_Cj_skin, CJ outfit), not inside other names
                    ? Regex.IsMatch(model.name, @"(^|[^a-zA-Z])cj([^a-zA-Z]|$)", RegexOptions.IgnoreCase)
                    : model.name.IndexOf(c.ToString(), System.StringComparison.OrdinalIgnoreCase) >= 0 ||
                      (c == HOCharacter.Lucas && model.name.IndexOf("Lukas", System.StringComparison.OrdinalIgnoreCase) >= 0);
                if (match) { def.character = c; break; }
            }

            string path = AssetDatabase.GenerateUniqueAssetPath($"{folder}/{model.name}_Skin.asset");
            AssetDatabase.CreateAsset(def, path);

            if (!UsesGameRig(model, def.character) && HOHumanoidRetargeter.FindHumanoidAvatar(model) != null)
            {
                // Any other Humanoid rig (Mixamo, VRoid, custom…): bake it onto the game rig.
                def.humanoidSource = model;
                def.skinPrefab = null;
                try { HOHumanoidRetargeter.RetargetInto(def); }
                catch (System.Exception e) { Debug.LogError("[HOSkinSDK] Humanoid retarget failed: " + e.Message); }
            }
            else AutoMap(def);
            AssetDatabase.SaveAssets();
            return def;
        }
    }
}
