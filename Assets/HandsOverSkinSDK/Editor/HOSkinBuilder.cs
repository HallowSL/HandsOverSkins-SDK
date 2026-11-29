using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using Newtonsoft.Json.Linq;
using UnityEditor;
using UnityEngine;

namespace HandsOverSkinSDK.Editor
{
    /// <summary>
    /// Turns skin definitions into a .hoskin AssetBundle the HandsOverSkins plugin loads.
    ///
    /// Bundle contents (per skin):
    ///   &lt;id&gt;.hoskin.json  TextAsset, the manifest (see HandsOverSkins.API.SkinManifest)
    ///   the skin prefab/FBX  + its meshes, materials, textures and shaders (pulled in as dependencies)
    ///   the portrait texture and any ghost/dead override materials
    /// </summary>
    public static class HOSkinBuilder
    {
        public const string TempRoot = "Assets/_HOSkinBuild";
        public const int ManifestFormat = 1;

        public class Result
        {
            public bool Success;
            public string BundlePath;
            public string InstalledPath;
            public string PackagePath;
            public List<HOIssue> Issues = new List<HOIssue>();
        }

        // ----------------------------------------------------------------------------------- API
        public static Result BuildSingle(HOSkinDefinition def, bool install, bool package)
        {
            var name = Regex.Replace(def.skinId ?? "skin", "[^a-zA-Z0-9_]+", "_");
            var pack = ScriptableObject.CreateInstance<HOSkinPack>();
            pack.packName = name;
            pack.author = string.IsNullOrWhiteSpace(def.author) ? "Unknown" : def.author;
            pack.version = string.IsNullOrWhiteSpace(def.version) ? "1.0.0" : def.version;
            pack.packDescription = $"{def.displayName}: a custom {def.character} skin for HANDS OVER.";
            pack.skins.Add(def);
            // the skin keeps its own changelog (the temporary pack shares the list)
            def.changelog ??= new List<HOChangelogEntry>();
            pack.changelog = def.changelog;
            pack.releaseNotes = def.releaseNotes;
            try { return BuildPack(pack, install, package); }
            finally
            {
                if (package && def.releaseNotes != pack.releaseNotes)
                {
                    Undo.RecordObject(def, "Changelog");
                    def.releaseNotes = pack.releaseNotes;
                }
                if (package) { EditorUtility.SetDirty(def); AssetDatabase.SaveAssets(); }
                UnityEngine.Object.DestroyImmediate(pack);
            }
        }

        public static Result BuildPack(HOSkinPack pack, bool install, bool package)
        {
            var result = new Result();
            var skins = pack.skins.Where(s => s != null).Distinct().ToList();
            if (skins.Count == 0) { result.Issues.Add(new HOIssue(HOSeverity.Error, "The pack has no skins.")); return result; }

            // 1) validate
            foreach (var s in skins)
                foreach (var i in HOSkinValidator.Validate(s))
                    result.Issues.Add(new HOIssue(i.Severity, $"[{s.skinId}] {i.Message}", i.Context));
            var dupes = skins.GroupBy(s => s.skinId).Where(g => g.Count() > 1).Select(g => g.Key).ToList();
            foreach (var d in dupes) result.Issues.Add(new HOIssue(HOSeverity.Error, $"Skin id '{d}' is used twice in this pack."));
            if (HOSkinValidator.HasErrors(result.Issues)) return result;

            string bundleName = SafeName(pack.packName).ToLowerInvariant();
            string tempDir = $"{TempRoot}/{bundleName}";
            try
            {
                EditorUtility.DisplayProgressBar("HANDS OVER Skin SDK", "Writing manifests…", 0.1f);
                if (AssetDatabase.IsValidFolder(tempDir)) AssetDatabase.DeleteAsset(tempDir);
                Directory.CreateDirectory(tempDir);

                var assets = new List<string>();
                foreach (var s in skins)
                {
                    s.SyncMaterialRows();
                    string manifestPath = $"{tempDir}/{SafeName(s.skinId)}.hoskin.json";
                    File.WriteAllText(manifestPath, BuildManifest(s).ToString(), new UTF8Encoding(false));
                    assets.Add(manifestPath);
                    assets.Add(AssetDatabase.GetAssetPath(s.skinPrefab));
                    if (s.portrait != null) assets.Add(AssetDatabase.GetAssetPath(s.portrait));
                    foreach (var m in s.materials.Where(m => m != null))
                    {
                        if (m.ghostOverride != null) assets.Add(AssetDatabase.GetAssetPath(m.ghostOverride));
                        if (m.deadOverride != null) assets.Add(AssetDatabase.GetAssetPath(m.deadOverride));
                    }
                    foreach (var v in s.materialVariants ?? new List<HOMaterialVariant>())
                        foreach (var sw in v?.swaps ?? new List<HOMaterialSwap>())
                            if (sw?.from != null && sw.to != null) assets.Add(AssetDatabase.GetAssetPath(sw.to));
                }
                AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);

                // 2) build
                EditorUtility.DisplayProgressBar("HANDS OVER Skin SDK", "Building AssetBundle (StandaloneWindows64)…", 0.35f);
                string buildDir = Path.GetFullPath(Path.Combine("Library", "HOSkinBuild", bundleName));
                if (Directory.Exists(buildDir)) Directory.Delete(buildDir, true);
                Directory.CreateDirectory(buildDir);

                var build = new AssetBundleBuild
                {
                    assetBundleName = bundleName + ".hoskin",
                    assetNames = assets.Where(a => !string.IsNullOrEmpty(a)).Distinct().ToArray(),
                };
                var manifest = BuildPipeline.BuildAssetBundles(buildDir, new[] { build },
                    BuildAssetBundleOptions.ChunkBasedCompression | BuildAssetBundleOptions.StrictMode,
                    BuildTarget.StandaloneWindows64);
                string built = Path.Combine(buildDir, bundleName + ".hoskin");
                if (manifest == null || !File.Exists(built))
                {
                    result.Issues.Add(new HOIssue(HOSeverity.Error, "BuildPipeline failed (see Console). Is 'Windows Build Support' installed for this editor?"));
                    return result;
                }

                // 3) output
                string outDir = Path.Combine(HOSDKSettings.OutputFolder, SafeName(pack.packName));
                Directory.CreateDirectory(outDir);
                result.BundlePath = Path.Combine(outDir, bundleName + ".hoskin");
                File.Copy(built, result.BundlePath, true);

                if (install)
                {
                    EditorUtility.DisplayProgressBar("HANDS OVER Skin SDK", "Installing into the game…", 0.8f);
                    if (!HOSDKSettings.BepInExInstalled)
                        result.Issues.Add(new HOIssue(HOSeverity.Warning, $"BepInEx not found at '{HOSDKSettings.BepInExPath}'. Set the BepInEx folder in Skin Creator ▸ Settings (mod manager profile?). Skipped install."));
                    else
                    {
                        Directory.CreateDirectory(HOSDKSettings.InstallPath);
                        result.InstalledPath = Path.Combine(HOSDKSettings.InstallPath, bundleName + ".hoskin");
                        File.Copy(built, result.InstalledPath, true);
                        if (!HOSDKSettings.PluginInstalled)
                            result.Issues.Add(new HOIssue(HOSeverity.Warning, "HandsOverSkins.dll wasn't found (BepInEx/plugins or the HandsOverSkins Folder setting). The skin won't load without it."));
                    }
                }

                if (package)
                {
                    EditorUtility.DisplayProgressBar("HANDS OVER Skin SDK", "Packaging for Thunderstore…", 0.9f);
                    result.PackagePath = WriteThunderstorePackage(pack, skins, built, outDir);
                }

                File.WriteAllText(Path.Combine(outDir, "build_report.txt"), Report(pack, skins, result));
                result.Success = true;
                return result;
            }
            catch (Exception e)
            {
                Debug.LogException(e);
                result.Issues.Add(new HOIssue(HOSeverity.Error, "Build failed: " + e.Message));
                return result;
            }
            finally
            {
                if (AssetDatabase.IsValidFolder(tempDir)) AssetDatabase.DeleteAsset(tempDir);
                if (AssetDatabase.IsValidFolder(TempRoot) && !AssetDatabase.GetSubFolders(TempRoot).Any() &&
                    Directory.GetFiles(TempRoot).All(f => f.EndsWith(".meta")))
                    AssetDatabase.DeleteAsset(TempRoot);
                EditorUtility.ClearProgressBar();
            }
        }

        // ------------------------------------------------------------------------------ manifest
        public static JObject BuildManifest(HOSkinDefinition s)
        {
            var root = s.skinPrefab.transform;
            var parts = new JArray();
            foreach (var g in s.bodyParts.Where(b => b != null).GroupBy(b => b.part))
            {
                var renderers = g.SelectMany(b => b.renderers ?? new List<SkinnedMeshRenderer>()).Where(r => r != null)
                    .Distinct().Select(r => (JToken)AnimationUtility.CalculateTransformPath(r.transform, root)).ToArray();
                if (renderers.Length > 0) parts.Add(new JObject { ["part"] = g.Key.ToString(), ["renderers"] = new JArray(renderers) });
            }

            var materials = new JArray();
            foreach (var m in s.materials.Where(m => m != null && m.material != null))
            {
                var o = new JObject { ["material"] = m.material.name, ["autoGhost"] = m.autoGhost, ["autoDead"] = m.autoDead };
                var shader = m.ResolveShaderName();
                if (!string.IsNullOrEmpty(shader)) o["shader"] = shader;
                if (m.ghostOverride != null) o["ghost"] = AssetDatabase.GetAssetPath(m.ghostOverride).ToLowerInvariant();
                if (m.deadOverride != null) o["dead"] = AssetDatabase.GetAssetPath(m.deadOverride).ToLowerInvariant();
                if (m.flattenGlossMap && GlossAverages(m.material, out float smooth, out float metal))
                    o["gloss"] = new JObject { ["smoothness"] = Math.Round(smooth, 3), ["metallic"] = Math.Round(metal, 3) };
                materials.Add(o);
            }

            var variants = new JArray();
            foreach (var v in (s.materialVariants ?? new List<HOMaterialVariant>()).Where(v => v != null))
            {
                var swaps = new JArray(v.swaps.Where(sw => sw != null && sw.from != null && sw.to != null)
                    .Select(sw =>
                    {
                        var e = new JObject { ["from"] = sw.from.name, ["to"] = AssetDatabase.GetAssetPath(sw.to).ToLowerInvariant() };
                        if (GlossAverages(sw.to, out float vs, out float vm))
                            e["gloss"] = new JObject { ["smoothness"] = Math.Round(vs, 3), ["metallic"] = Math.Round(vm, 3) };
                        return (object)e;
                    }).ToArray());
                if (swaps.Count > 0) variants.Add(new JObject { ["name"] = string.IsNullOrWhiteSpace(v.name) ? $"Variant {variants.Count + 1}" : v.name, ["swaps"] = swaps });
            }

            var names = new JObject();
            var descs = new JObject();
            foreach (var t in s.translations.Where(t => t != null && !string.IsNullOrWhiteSpace(t.localeCode)))
            {
                if (!string.IsNullOrWhiteSpace(t.displayName)) names[t.localeCode.Trim()] = t.displayName;
                if (!string.IsNullOrWhiteSpace(t.description)) descs[t.localeCode.Trim()] = t.description;
            }

            var j = new JObject
            {
                ["hoskinFormat"] = ManifestFormat,
                ["id"] = s.skinId,
                ["displayName"] = s.displayName,
                ["description"] = s.description ?? "",
                ["author"] = s.author ?? "",
                ["version"] = s.version ?? "1.0.0",
                ["character"] = s.character.ToString(),
                ["requiredLevel"] = Math.Max(1, s.requiredLevel),
                ["order"] = s.order,
                ["prefab"] = AssetDatabase.GetAssetPath(s.skinPrefab).ToLowerInvariant(),
                ["bodyParts"] = parts,
                ["hiddenParts"] = new JArray(s.hiddenDefaultParts.Distinct().Select(p => p.ToString()).ToArray()),
                ["heldItems"] = new JArray((s.heldItems ?? new List<HOHeldOffset>()).Where(h => h != null && !string.IsNullOrWhiteSpace(h.target))
                    .Select(h => (object)new JObject
                    {
                        ["target"] = h.target.Trim(),
                        ["p"] = F(h.position.x, h.position.y, h.position.z),
                        ["r"] = F(h.rotation.x, h.rotation.y, h.rotation.z),
                        ["s"] = Math.Round(Mathf.Max(0.01f, h.scale), 4),
                        ["followSkinHand"] = h.followSkinHand && s.followRig != null && s.followRig.bones.Count > 0,
                    }).ToArray()),
                ["materials"] = materials,
                ["materialVariants"] = variants,
                ["variantsIncludeOriginal"] = s.variantsIncludeOriginal,
                ["localizedNames"] = names,
                ["localizedDescriptions"] = descs,
                ["sdk"] = new JObject { ["unity"] = Application.unityVersion, ["builtUtc"] = DateTime.UtcNow.ToString("o") },
            };
            if (s.portrait != null) j["portrait"] = AssetDatabase.GetAssetPath(s.portrait).ToLowerInvariant();
            if (s.followRig != null && s.followRig.bones.Count > 0) j["followRig"] = FollowRigJson(s);
            return j;
        }

        private static JArray F(params float[] v) => new JArray(v.Select(x => (object)Math.Round(x, 6)).ToArray());

        /// <summary>Proxy skeleton for Follow Rig skins (see HandsOverSkins.API.FollowRigData).</summary>
        private static JObject FollowRigJson(HOSkinDefinition s)
        {
            var bones = new JArray();
            foreach (var b in s.followRig.bones)
                bones.Add(new JObject
                {
                    ["name"] = b.name,
                    ["parent"] = b.parent,
                    ["p"] = F(b.localPosition.x, b.localPosition.y, b.localPosition.z),
                    ["r"] = F(b.localRotation.x, b.localRotation.y, b.localRotation.z, b.localRotation.w),
                    ["gameBone"] = string.IsNullOrEmpty(b.gameBone) ? null : b.gameBone,
                    ["offset"] = F(b.offset.x, b.offset.y, b.offset.z, b.offset.w),
                });
            var root = s.skinPrefab.transform;
            var renderers = new JArray();
            foreach (var r in s.followRig.renderers)
            {
                var t = root.Find(r.renderer);
                string path = t != null ? AnimationUtility.CalculateTransformPath(t, root) : r.renderer;
                renderers.Add(new JObject { ["renderer"] = path, ["bones"] = new JArray(r.bones.Select(i => (object)i).ToArray()) });
            }
            var o = new JObject { ["bones"] = bones, ["renderers"] = renderers };
            var jiggle = JiggleJson(s, out _);
            if (jiggle.Count > 0) o["jiggle"] = jiggle;
            return o;
        }

        /// <summary>
        /// Resolve the skin's jiggle chains to follow-rig bone indices plus each bone's rest tip (child offset in its
        /// own local space). Bones that follow a game bone are skipped. Also used by the preview and the validator.
        /// </summary>
        public static JArray JiggleJson(HOSkinDefinition s, out List<string> problems)
        {
            problems = new List<string>();
            var arr = new JArray();
            if (s.followRig == null || s.jiggle == null) return arr;
            foreach (var g in HOJiggle.Resolve(s.followRig, s.jiggle, problems))
            {
                var tips = new JArray();
                foreach (var tip in g.tips) { tips.Add(Math.Round(tip.x, 6)); tips.Add(Math.Round(tip.y, 6)); tips.Add(Math.Round(tip.z, 6)); }
                arr.Add(new JObject
                {
                    ["bones"] = new JArray(g.bones.Select(i => (object)i).ToArray()),
                    ["tips"] = tips,
                    ["stiffness"] = g.chain.stiffness,
                    ["damping"] = g.chain.damping,
                    ["gravity"] = g.chain.gravity,
                });
            }
            return arr;
        }

        // --------------------------------------------------------------------------- thunderstore
        private static string WriteThunderstorePackage(HOSkinPack pack, List<HOSkinDefinition> skins, string bundleFile, string outDir)
        {
            string name = SafeName(pack.packName);
            string stage = Path.GetFullPath(Path.Combine("Library", "HOSkinBuild", "_ts_" + name));
            if (Directory.Exists(stage)) Directory.Delete(stage, true);
            string pluginDir = Path.Combine(stage, "plugins", name);
            Directory.CreateDirectory(pluginDir);
            File.Copy(bundleFile, Path.Combine(pluginDir, Path.GetFileName(bundleFile)), true);

            var deps = HOSDKSettings.ThunderstoreDependencies
                .Split(new[] { '\n', '\r', ',' }, StringSplitOptions.RemoveEmptyEntries).Select(d => d.Trim()).Where(d => d.Length > 0).ToArray();
            var ts = new JObject
            {
                ["name"] = name,
                ["version_number"] = NormalizeVersion(pack.version),
                ["website_url"] = pack.websiteUrl ?? "",
                ["description"] = Truncate(pack.packDescription ?? "Custom skins for HANDS OVER.", 250),
                ["dependencies"] = new JArray(deps),
            };
            File.WriteAllText(Path.Combine(stage, "manifest.json"), ts.ToString(), new UTF8Encoding(false));

            var md = new StringBuilder();
            md.AppendLine($"# {pack.packName}").AppendLine().AppendLine(pack.packDescription).AppendLine();
            md.AppendLine("Requires BepInEx 6 (IL2CPP) and the HandsOverSkins plugin.").AppendLine();
            md.AppendLine("| Skin | Character | Level | Description |").AppendLine("|---|---|---|---|");
            foreach (var s in skins)
                md.AppendLine($"| {s.displayName} | {s.character} | {s.requiredLevel} | {(s.description ?? "").Replace("\n", " ").Replace("|", "/")} |");
            File.WriteAllText(Path.Combine(stage, "README.md"), md.ToString());

            string changelog = UpdateChangelog(pack, skins);
            if (!string.IsNullOrEmpty(changelog)) File.WriteAllText(Path.Combine(stage, "CHANGELOG.md"), changelog, new UTF8Encoding(false));

            var icon = pack.icon != null ? pack.icon : skins.Select(s => s.portrait).FirstOrDefault(p => p != null);
            File.WriteAllBytes(Path.Combine(stage, "icon.png"), MakeIcon(icon));

            string zip = Path.Combine(outDir, $"{pack.author}-{name}-{NormalizeVersion(pack.version)}.zip");
            if (File.Exists(zip)) File.Delete(zip);
            ZipFile.CreateFromDirectory(stage, zip);
            Directory.Delete(stage, true);
            return zip;
        }

        /// <summary>
        /// Adds a changelog entry when the pack's version differs from the newest recorded one: the release notes plus
        /// the skins added, removed or re-versioned since then. Returns the full CHANGELOG.md (empty if there's nothing).
        /// </summary>
        internal static string UpdateChangelog(HOSkinPack pack, List<HOSkinDefinition> skins)
        {
            pack.changelog ??= new List<HOChangelogEntry>();
            string version = NormalizeVersion(pack.version);
            var snapshot = skins.Where(x => x != null).Select(x => $"{x.skinId}@{NormalizeVersion(x.version)}").OrderBy(x => x).ToList();
            var last = pack.changelog.FirstOrDefault();
            if (last == null || last.version != version)
            {
                var names = skins.Where(x => x != null).GroupBy(x => x.skinId).ToDictionary(g => g.Key, g => g.First());
                var before = (last?.snapshot ?? new List<string>()).Select(Split).Where(x => x.id != null).GroupBy(x => x.id).ToDictionary(g => g.Key, g => g.First().ver);
                var now = snapshot.Select(Split).Where(x => x.id != null).GroupBy(x => x.id).ToDictionary(g => g.Key, g => g.First().ver);
                var lines = new List<string>();
                foreach (var l in (pack.releaseNotes ?? "").Split('\n').Select(x => x.Trim()).Where(x => x.Length > 0))
                    lines.Add(l.StartsWith("-") || l.StartsWith("*") ? l : "- " + l);
                foreach (var kv in now.Where(kv => !before.ContainsKey(kv.Key)))
                    lines.Add($"- Added {Label(names, kv.Key)}");
                foreach (var kv in now.Where(kv => before.TryGetValue(kv.Key, out var b) && b != kv.Value))
                    lines.Add($"- Updated {Label(names, kv.Key)} ({before[kv.Key]} → {kv.Value})");
                foreach (var kv in before.Where(kv => !now.ContainsKey(kv.Key)))
                    lines.Add($"- Removed {kv.Key}");
                if (last == null && lines.Count == 0) lines.Add("- Initial release");
                if (lines.Count > 0 || last == null)
                {
                    pack.changelog.Insert(0, new HOChangelogEntry
                    {
                        version = version,
                        date = DateTime.Now.ToString("yyyy-MM-dd"),
                        text = string.Join("\n", lines),
                        snapshot = snapshot,
                    });
                    pack.releaseNotes = "";
                    EditorUtility.SetDirty(pack);
                    AssetDatabase.SaveAssets();
                }
            }
            else if (!(last.snapshot ?? new List<string>()).SequenceEqual(snapshot))
            {
                // same version rebuilt with different skins: keep the entry, refresh what it was built from
                last.snapshot = snapshot;
                EditorUtility.SetDirty(pack);
            }
            if (pack.changelog.Count == 0) return "";
            var md = new StringBuilder("# Changelog\n\n");
            foreach (var e in pack.changelog)
                md.Append($"## {e.version}" + (string.IsNullOrEmpty(e.date) ? "" : $" ({e.date})") + "\n\n").Append((e.text ?? "").Trim()).Append("\n\n");
            return md.ToString();

            (string id, string ver) Split(string s)
            {
                int at = s?.LastIndexOf('@') ?? -1;
                return at <= 0 ? (s, "") : (s.Substring(0, at), s.Substring(at + 1));
            }
            string Label(Dictionary<string, HOSkinDefinition> n, string id) =>
                n.TryGetValue(id, out var d) ? $"{d.displayName} ({d.character})" : id;
        }

        /// <summary>
        /// Average smoothness / metallic a URP/Lit material gets from its Metallic map (smoothness from the map's alpha or the
        /// base map's alpha, times Smoothness; metallic from the map's red channel). False if the material doesn't use a map.
        /// </summary>
        internal static bool GlossAverages(Material mat, out float smoothness, out float metallic)
        {
            smoothness = metallic = 0f;
            if (mat == null || !mat.HasProperty("_MetallicGlossMap") || !mat.HasProperty("_Smoothness")) return false;
            var map = mat.GetTexture("_MetallicGlossMap");
            if (map == null || !mat.IsKeywordEnabled("_METALLICSPECGLOSSMAP")) return false;
            bool fromAlbedo = mat.HasProperty("_SmoothnessTextureChannel") && mat.GetFloat("_SmoothnessTextureChannel") > 0.5f;
            var smoothSrc = fromAlbedo ? mat.GetTexture("_BaseMap") : map;
            var m = Average(map);
            var sm = smoothSrc == map ? m : Average(smoothSrc);
            smoothness = Mathf.Clamp01((smoothSrc != null ? sm.a : 1f) * mat.GetFloat("_Smoothness"));
            metallic = Mathf.Clamp01(m.r);
            return true;
        }

        private static Color Average(Texture tex)
        {
            if (tex == null) return Color.white;
            var rt = RenderTexture.GetTemporary(64, 64, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.Linear);
            var prev = RenderTexture.active;
            try
            {
                Graphics.Blit(tex, rt);
                RenderTexture.active = rt;
                var t = new Texture2D(64, 64, TextureFormat.RGBA32, false, true);
                t.ReadPixels(new Rect(0, 0, 64, 64), 0, 0);
                var px = t.GetPixels();
                UnityEngine.Object.DestroyImmediate(t);
                Color sum = Color.clear;
                foreach (var c in px) sum += c;
                return sum / px.Length;
            }
            finally { RenderTexture.active = prev; RenderTexture.ReleaseTemporary(rt); }
        }

        private static byte[] MakeIcon(Texture2D src)
        {
            var rt = RenderTexture.GetTemporary(256, 256, 0, RenderTextureFormat.ARGB32);
            var prev = RenderTexture.active;
            try
            {
                if (src != null)
                {
                    // center-crop the 288x512 portrait to a square around its upper half
                    float aspect = (float)src.width / src.height;
                    var scale = new Vector2(1f, aspect);
                    var offset = new Vector2(0f, 1f - aspect - (1f - aspect) * 0.35f);
                    Graphics.Blit(src, rt, scale, offset);
                }
                else
                {
                    RenderTexture.active = rt;
                    GL.Clear(true, true, new Color(0.12f, 0.08f, 0.06f, 1f));
                }
                RenderTexture.active = rt;
                var tex = new Texture2D(256, 256, TextureFormat.RGBA32, false);
                tex.ReadPixels(new Rect(0, 0, 256, 256), 0, 0);
                tex.Apply();
                var png = tex.EncodeToPNG();
                UnityEngine.Object.DestroyImmediate(tex);
                return png;
            }
            finally
            {
                RenderTexture.active = prev;
                RenderTexture.ReleaseTemporary(rt);
            }
        }

        // ------------------------------------------------------------------------------- helpers
        public static string SafeName(string s) => Regex.Replace(string.IsNullOrWhiteSpace(s) ? "skins" : s.Trim(), "[^A-Za-z0-9_]+", "_");

        private static string NormalizeVersion(string v)
        {
            var m = Regex.Match(v ?? "", @"(\d+)\.(\d+)\.(\d+)");
            return m.Success ? m.Value : "1.0.0";
        }

        private static string Truncate(string s, int n) => s.Length <= n ? s : s.Substring(0, n - 1) + "…";

        private static string Report(HOSkinPack pack, List<HOSkinDefinition> skins, Result r)
        {
            var sb = new StringBuilder();
            sb.AppendLine($"Pack: {pack.packName} v{pack.version} by {pack.author}");
            sb.AppendLine($"Built: {DateTime.Now:u} with Unity {Application.unityVersion}");
            sb.AppendLine($"Bundle: {r.BundlePath}");
            if (r.InstalledPath != null) sb.AppendLine($"Installed: {r.InstalledPath}");
            if (r.PackagePath != null) sb.AppendLine($"Package: {r.PackagePath}");
            sb.AppendLine();
            foreach (var s in skins)
                sb.AppendLine($"- {s.skinId}  \"{s.displayName}\"  {s.character}  lvl {s.requiredLevel}  parts: " +
                              string.Join(", ", s.bodyParts.Where(b => b != null).Select(b => $"{b.part}({b.renderers?.Count(x => x != null) ?? 0})")));
            if (r.Issues.Count > 0)
            {
                sb.AppendLine().AppendLine("Notes:");
                foreach (var i in r.Issues) sb.AppendLine($"  [{i.Severity}] {i.Message}");
            }
            return sb.ToString();
        }
    }
}
