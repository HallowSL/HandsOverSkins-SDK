using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Newtonsoft.Json.Linq;
using UnityEditor;
using UnityEngine;

namespace HandsOverSkinSDK.Editor
{
    /// <summary>
    /// Bone names of every character rig, extracted from the game's SK_&lt;Character&gt; prefabs.
    /// The game re-binds skin renderers to the character rig *by bone name* (CharacterSkinLogic.MapBones),
    /// so every bone used by a skin mesh must exist in this list.
    /// Accepts both the SDK format and the plugin's DumpGameData rigs.json.
    /// </summary>
    public static class HORigDatabase
    {
        public const string DataPath = HOSDKSettings.SdkRoot + "/Data/character_rigs.json";

        public class Rig
        {
            public string Prefab;
            public HashSet<string> Bones = new HashSet<string>(StringComparer.Ordinal);
            public List<string> BonePaths = new List<string>();
            public HashSet<string> DefaultMeshes = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        }

        private static Dictionary<HOCharacter, Rig> _cache;

        public static Rig Get(HOCharacter c)
        {
            if (_cache == null) Load();
            return _cache != null && _cache.TryGetValue(c, out var r) ? r : null;
        }

        public static void Reload() { _cache = null; Load(); }

        private static void Load()
        {
            _cache = new Dictionary<HOCharacter, Rig>();
            var ta = AssetDatabase.LoadAssetAtPath<TextAsset>(DataPath);
            if (ta == null) { Debug.LogError($"[HOSkinSDK] Missing {DataPath}"); return; }
            Parse(ta.text, _cache);
        }

        public static void Parse(string json, Dictionary<HOCharacter, Rig> into)
        {
            var root = JObject.Parse(json);
            foreach (var prop in root.Properties())
            {
                if (!Enum.TryParse(prop.Name, true, out HOCharacter ch)) continue;
                var o = (JObject)prop.Value;
                var rig = new Rig { Prefab = (string)o["prefab"] };

                if (o["bones"] is JArray bones)                      // SDK format
                    foreach (var b in bones) AddPath(rig, (string)b);
                else if (o["transforms"] is JArray transforms)       // plugin dump format
                    foreach (var t in transforms)
                    {
                        string p = (string)t;
                        int slash = p.IndexOf('/');
                        if (slash < 0) continue;                     // prefab root itself
                        string rel = p.Substring(slash + 1);
                        if (rel == "root" || rel.StartsWith("root/")) AddPath(rig, rel);
                        else if (!rel.Contains("/")) rig.DefaultMeshes.Add(rel);
                    }

                if (o["defaultMeshes"] is JArray meshes)
                    foreach (var m in meshes) rig.DefaultMeshes.Add((string)m);
                into[ch] = rig;
            }
        }

        private static void AddPath(Rig rig, string path)
        {
            if (string.IsNullOrEmpty(path)) return;
            rig.BonePaths.Add(path);
            rig.Bones.Add(path.Substring(path.LastIndexOf('/') + 1));
        }

        /// <summary>Import rigs.json written by the plugin (Developer/DumpGameData) after a game update.</summary>
        public static bool ImportFromGameDump(out string message)
        {
            string src = Path.Combine(HOSDKSettings.DumpPath, "rigs.json");
            if (!File.Exists(src)) { message = $"No dump found at {src}. Enable DumpGameData in BepInEx/config/com.handsover.customskins.cfg and start the game once."; return false; }
            var parsed = new Dictionary<HOCharacter, Rig>();
            Parse(File.ReadAllText(src), parsed);
            if (parsed.Count == 0) { message = "The dump contained no rigs."; return false; }

            // keep the rest poses (and any character the dump didn't have) from the current file: the dump only lists names
            JObject current = null;
            try { current = JObject.Parse(File.ReadAllText(Path.GetFullPath(DataPath))); } catch { }
            var outJson = current ?? new JObject();
            foreach (var kv in parsed)
            {
                var o = new JObject
                {
                    ["prefab"] = kv.Value.Prefab,
                    ["defaultMeshes"] = new JArray(kv.Value.DefaultMeshes.ToArray()),
                    ["bones"] = new JArray(kv.Value.BonePaths.ToArray()),
                };
                if (current?[kv.Key.ToString()] is JObject old && old["rest"] != null)
                {
                    o["restFormat"] = old["restFormat"];
                    o["rest"] = old["rest"];
                }
                outJson[kv.Key.ToString()] = o;
            }
            File.WriteAllText(Path.GetFullPath(DataPath), outJson.ToString());
            AssetDatabase.ImportAsset(DataPath);
            Reload();
            message = $"Imported rigs for {parsed.Count} characters.";
            return true;
        }
    }
}
