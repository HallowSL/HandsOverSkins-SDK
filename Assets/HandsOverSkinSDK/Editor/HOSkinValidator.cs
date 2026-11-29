using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;

namespace HandsOverSkinSDK.Editor
{
    public enum HOSeverity { Info, Warning, Error }

    public class HOIssue
    {
        public HOSeverity Severity;
        public string Message;
        public Object Context;
        public HOIssue(HOSeverity s, string m, Object c = null) { Severity = s; Message = m; Context = c; }
        public MessageType UnityType => Severity == HOSeverity.Error ? MessageType.Error : Severity == HOSeverity.Warning ? MessageType.Warning : MessageType.Info;
    }

    /// <summary>Checks a skin against everything the game/plugin needs before building.</summary>
    public static class HOSkinValidator
    {
        private static readonly HashSet<string> KnownGameShaders = new HashSet<string>(HOGameShaders.Names.Values);

        public static bool HasErrors(IEnumerable<HOIssue> issues) => issues.Any(i => i.Severity == HOSeverity.Error);

        public static List<HOIssue> Validate(HOSkinDefinition d)
        {
            var list = new List<HOIssue>();
            void Err(string m, Object c = null) => list.Add(new HOIssue(HOSeverity.Error, m, c));
            void Warn(string m, Object c = null) => list.Add(new HOIssue(HOSeverity.Warning, m, c));
            void Info(string m, Object c = null) => list.Add(new HOIssue(HOSeverity.Info, m, c));

            if (d == null) { Err("No skin definition."); return list; }

            // ---- identity -----------------------------------------------------------------------
            if (string.IsNullOrWhiteSpace(d.skinId) || !HOSkinDefinition.IdPattern.IsMatch(d.skinId))
                Err("Skin Id must be 3-64 chars: lowercase letters, digits, '.', '_' or '-' (e.g. yourname.ben_pirate).", d);
            else if (!d.skinId.Contains("."))
                Warn("Prefix the Skin Id with your name (yourname.skin) so it can't clash with other authors.", d);
            if (string.IsNullOrWhiteSpace(d.displayName)) Err("Display Name is empty.", d);
            if (string.IsNullOrWhiteSpace(d.description)) Warn("Description is empty. Base game skins all have a 1-3 sentence description.", d);
            else if (d.description.Length > 400) Warn("Description is long; the wardrobe panel fits about 300 characters.", d);
            if (string.IsNullOrWhiteSpace(d.author)) Warn("Author is empty.", d);
            foreach (var t in d.translations)
                if (t == null || string.IsNullOrWhiteSpace(t.localeCode)) Warn("A translation has no locale code.", d);

            // ---- portrait -----------------------------------------------------------------------
            if (d.portrait == null) Warn("No portrait: the character's default card will be shown. Use 'Render Portrait'.", d);
            else if (d.portrait.width != HOGameShaders.PortraitWidth || d.portrait.height != HOGameShaders.PortraitHeight)
                Warn($"Portrait is {d.portrait.width}x{d.portrait.height}; the game's cards are {HOGameShaders.PortraitWidth}x{HOGameShaders.PortraitHeight}.", d.portrait);

            // ---- humanoid source --------------------------------------------------------------
            if (d.humanoidSource != null)
            {
                string herr = HOHumanoidRetargeter.CheckSource(d.humanoidSource);
                if (herr != null) Err(herr, d.humanoidSource);
                else if (d.skinPrefab == null) Err("A Humanoid source is set but not baked yet. Click 'Retarget Humanoid'.", d);
                else if (d.skinPrefab.name.Contains("_HO_") && !d.skinPrefab.name.EndsWith("_HO_" + d.character))
                    Err($"'{d.skinPrefab.name}' was retargeted for another character. Retarget again for {d.character}.", d.skinPrefab);
            }

            if (d.followRig != null)
            {
                if (d.followRig.character != d.character)
                    Err($"The follow rig was generated for {d.followRig.character}. Retarget again for {d.character}.", d.followRig);
                if (d.skinPrefab != null)
                    foreach (var fr in d.followRig.renderers)
                        if (d.skinPrefab.transform.Find(fr.renderer) == null)
                            Err($"Follow rig renderer '{fr.renderer}' is missing from the skin prefab. Retarget again.", d.followRig);
            }

            // ---- model --------------------------------------------------------------------------
            if (d.skinPrefab == null) { Err("Skin Prefab is not set.", d); return list; }
            if (string.IsNullOrEmpty(AssetDatabase.GetAssetPath(d.skinPrefab)))
            { Err("Skin Prefab must be a prefab/model asset from the Project window, not a scene object.", d); return list; }

            foreach (var c in d.skinPrefab.GetComponentsInChildren<Component>(true))
            {
                if (c == null) { Err("The prefab has a missing script. Remove it.", d.skinPrefab); continue; }
                if (c is MonoBehaviour mb)
                    Err($"'{mb.GetType().Name}' on '{mb.name}': custom scripts can't run in the IL2CPP game. Remove them from the skin prefab.", mb);
            }

            var rig = HORigDatabase.Get(d.character);
            if (rig == null) Warn($"No rig data for {d.character}; bone names can't be checked.");

            if (d.bodyParts == null || !d.bodyParts.Any(b => b != null && b.renderers != null && b.renderers.Any(r => r != null)))
                Err("No body part has a renderer. Click 'Auto-Map Body Parts'.", d);

            var partsSeen = new HashSet<HOBodyPart>();
            var prefabRenderers = new HashSet<SkinnedMeshRenderer>(d.skinPrefab.GetComponentsInChildren<SkinnedMeshRenderer>(true));
            foreach (var bp in d.bodyParts ?? new List<HOBodyPartMapping>())
            {
                if (bp == null) continue;
                if (!partsSeen.Add(bp.part)) Warn($"Body part {bp.part} is listed twice; the entries will be merged.", d);
                foreach (var r in bp.renderers ?? new List<SkinnedMeshRenderer>())
                {
                    if (r == null) { Err($"{bp.part} has an empty renderer slot.", d); continue; }
                    if (!prefabRenderers.Contains(r)) { Err($"Renderer '{r.name}' ({bp.part}) is not part of the Skin Prefab.", r); continue; }
                    if ((d.humanoidSource != null || d.followRig != null) && HOSkinAutoMapper.RegionPart(r.name) is HOBodyPart want && want != bp.part)
                        Warn($"'{r.name}' is the retargeted {want} piece but is mapped to {bp.part}. The character's own {want} will still show (e.g. the default head poking through). Click Auto-Map or move it to {want}.", r);
                    if (r.sharedMesh == null) Err($"Renderer '{r.name}' has no mesh.", r);
                    else if (r.sharedMesh.vertexCount > 60000) Warn($"'{r.name}' has {r.sharedMesh.vertexCount} vertices; base skins are far lighter.", r);

                    var bones = r.bones;
                    if (bones == null || bones.Length == 0) { Err($"'{r.name}' is not skinned (no bones). Skin it to the {d.character} rig.", r); continue; }
                    if (bones.Any(b => b == null)) Err($"'{r.name}' has missing bone references.", r);
                    if (r.rootBone == null) Warn($"'{r.name}' has no root bone.", r);

                    if (rig != null)
                    {
                        var missing = bones.Where(b => b != null && !rig.Bones.Contains(b.name)).Select(b => b.name).Distinct().ToList();
                        if (missing.Count > 0)
                            Err($"'{r.name}' uses {missing.Count} bone(s) that {d.character}'s rig doesn't have: {string.Join(", ", missing.Take(8))}{(missing.Count > 8 ? ", …" : "")}. " +
                                "The game maps skin bones by name onto the character rig.", r);
                        if (r.rootBone != null && !rig.Bones.Contains(r.rootBone.name))
                            Err($"Root bone '{r.rootBone.name}' of '{r.name}' is not in {d.character}'s rig.", r);
                    }

                    var mats = r.sharedMaterials;
                    if (mats.Length == 0 || mats.Any(m => m == null)) Warn($"'{r.name}' has empty material slots.", r);
                    if (mats.Length != r.sharedMesh?.subMeshCount) Info($"'{r.name}': {mats.Length} material(s) for {r.sharedMesh?.subMeshCount} sub-mesh(es).", r);
                }
            }

            foreach (var h in d.hiddenDefaultParts)
                if (h == HOBodyPart.StumpL || h == HOBodyPart.StumpR) Warn($"{h} isn't a game part and can't be hidden; remove it from Hidden Default Parts.", d);
                else if (partsSeen.Contains(h)) Info($"{h} is hidden and also mapped. Mapping a part already hides the default one.", d);

            // ---- materials ----------------------------------------------------------------------
            var used = d.AllMaterials.ToList();
            foreach (var m in used)
            {
                var row = d.materials.FirstOrDefault(x => x != null && x.material == m);
                string shaderName = row?.ResolveShaderName() ?? (m.shader != null ? m.shader.name : null);
                if (string.IsNullOrEmpty(shaderName)) { Err($"Material '{m.name}' has no shader.", m); continue; }
                if (shaderName.StartsWith("Hidden/") || shaderName.Contains("InternalErrorShader"))
                    Err($"Material '{m.name}' uses an error shader ({shaderName}).", m);
                else if (!KnownGameShaders.Contains(shaderName))
                {
                    if (shaderName.StartsWith("Universal Render Pipeline/"))
                        Info($"'{m.name}' uses '{shaderName}'. It is resolved against the game first and shipped in the bundle otherwise.", m);
                    else
                        Warn($"'{m.name}' uses '{shaderName}', which isn't a known game shader. It will be shipped in the bundle; it must be URP-compatible.", m);
                }
                if (row != null && row.gameShader == HOGameShader.Custom && string.IsNullOrWhiteSpace(row.customShaderName))
                    Err($"'{m.name}': Game Shader is Custom but no shader name is set.", d);
            }
            if (d.materials.Any(r => r != null && r.material != null && !used.Contains(r.material)))
                Info("Some material rows are not used by any mapped renderer (click 'Sync Materials').", d);

            if (d.followRig != null && d.jiggle != null && d.jiggle.Count > 0)
            {
                var jp = new List<string>();
                HOJiggle.Resolve(d.followRig, d.jiggle, jp);
                foreach (var m in jp) Warn(m, d);
            }
            else if (d.followRig == null && d.jiggle != null && d.jiggle.Count > 0)
                Warn("Jiggle chains only work on Follow Rig skins; they'll be ignored.", d);

            // material variants
            if (d.materialVariants != null && d.materialVariants.Count > 0)
            {
                var own = new HashSet<Material>(d.AllMaterials);
                for (int vi = 0; vi < d.materialVariants.Count; vi++)
                {
                    var v = d.materialVariants[vi];
                    if (v == null) continue;
                    string vn = string.IsNullOrWhiteSpace(v.name) ? $"Variant {vi + 1}" : v.name;
                    if (v.swaps == null || v.swaps.Count(sw => sw != null && sw.from != null && sw.to != null) == 0)
                        Warn($"Material variant '{vn}' has no complete swaps (From and To); it will be left out.", d);
                    foreach (var sw in v.swaps ?? new List<HOMaterialSwap>())
                    {
                        if (sw == null || sw.from == null) continue;
                        if (!own.Contains(sw.from)) Warn($"Material variant '{vn}': '{sw.from.name}' isn't used by the skin's renderers, so swapping it does nothing.", sw.from);
                        if (sw.to != null && sw.to.shader != null && !sw.to.shader.name.StartsWith("Universal Render Pipeline") && !sw.to.shader.name.Contains("/"))
                            Info($"Material variant '{vn}': '{sw.to.name}' uses shader '{sw.to.shader.name}'; only URP and the game's shaders render in game.", sw.to);
                    }
                }
                if (!d.variantsIncludeOriginal && d.materialVariants.Count(v => v != null && v.swaps != null && v.swaps.Any(sw => sw != null && sw.from != null && sw.to != null)) == 0)
                    Warn("Variants Include Original is off but there are no usable variants: the skin's own materials are used.", d);
            }
            return list;
        }
    }
}
