using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEngine;

namespace HandsOverSkinSDK.Editor
{
    /// <summary>Per-machine SDK settings (EditorPrefs).</summary>
    public static class HOSDKSettings
    {
        private const string Prefix = "HandsOverSkinSDK.";
        public const string SdkRoot = "Assets/HandsOverSkinSDK";
        public const string WorkbenchScenePath = SdkRoot + "/Scenes/HOSkinWorkbench.unity";
        public const string InstallFolderName = "HandsOverSkins_Custom";

        public static string GamePath
        {
            get => EditorPrefs.GetString(Prefix + "GamePath", @"D:\SteamGames\steamapps\common\HANDS OVER");
            set => EditorPrefs.SetString(Prefix + "GamePath", value ?? "");
        }

        /// <summary>
        /// BepInEx folder when it isn't the game's own (mod managers such as r2modman, Thunderstore Mod Manager or Gale keep
        /// one per profile). Empty = &lt;game&gt;/BepInEx.
        /// </summary>
        public static string BepInExOverride
        {
            get => EditorPrefs.GetString(Prefix + "BepInExPath", "");
            set => EditorPrefs.SetString(Prefix + "BepInExPath", NormalizeBepInEx(value));
        }

        /// <summary>Folder that holds HandsOverSkins.dll, when it isn't somewhere under BepInEx/plugins. Empty = search plugins.</summary>
        public static string PluginOverride
        {
            get => EditorPrefs.GetString(Prefix + "PluginPath", "");
            set => EditorPrefs.SetString(Prefix + "PluginPath", value ?? "");
        }

        public static string OutputFolder
        {
            get => EditorPrefs.GetString(Prefix + "OutputFolder", Path.GetFullPath(Path.Combine(Application.dataPath, "..", "Builds")));
            set => EditorPrefs.SetString(Prefix + "OutputFolder", value ?? "");
        }

        public static string DefaultAuthor
        {
            get => EditorPrefs.GetString(Prefix + "Author", "");
            set => EditorPrefs.SetString(Prefix + "Author", value ?? "");
        }

        /// <summary>Thunderstore dependency strings, one per line (e.g. BepInEx pack + HandsOverSkins).</summary>
        public static string ThunderstoreDependencies
        {
            get => EditorPrefs.GetString(Prefix + "TsDeps", "");
            set => EditorPrefs.SetString(Prefix + "TsDeps", value ?? "");
        }

        public static bool GamePathValid => File.Exists(Path.Combine(GamePath, "Hands Over.exe"));
        public static string BepInExPath => string.IsNullOrWhiteSpace(BepInExOverride) ? Path.Combine(GamePath, "BepInEx") : BepInExOverride;
        public static bool UsesExternalBepInEx => !string.IsNullOrWhiteSpace(BepInExOverride);
        public static bool BepInExInstalled => Directory.Exists(Path.Combine(BepInExPath, "core"));
        public static string InstallPath => Path.Combine(BepInExPath, "plugins", InstallFolderName);
        public static string DumpPath => Path.Combine(BepInExPath, "HandsOverSkins_Dump");

        private static string _dllCache, _dllKey;
        private static double _dllTime;

        /// <summary>Where HandsOverSkins.dll was found (null if nowhere). Cached for a couple of seconds (the window repaints often).</summary>
        public static string PluginDllPath
        {
            get
            {
                string key = BepInExPath + "|" + PluginOverride;
                if (key == _dllKey && EditorApplication.timeSinceStartup - _dllTime < 2.0) return _dllCache;
                _dllKey = key; _dllTime = EditorApplication.timeSinceStartup;
                return _dllCache = FindPluginDll();
            }
        }

        private static string FindPluginDll()
        {
            {
                try
                {
                    if (!string.IsNullOrWhiteSpace(PluginOverride))
                    {
                        string direct = File.Exists(PluginOverride) ? PluginOverride : Path.Combine(PluginOverride, "HandsOverSkins.dll");
                        if (File.Exists(direct)) return direct;
                        if (Directory.Exists(PluginOverride))
                            return Directory.EnumerateFiles(PluginOverride, "HandsOverSkins.dll", SearchOption.AllDirectories).FirstOrDefault();
                        return null;
                    }
                    string plugins = Path.Combine(BepInExPath, "plugins");
                    return Directory.Exists(plugins)
                        ? Directory.EnumerateFiles(plugins, "HandsOverSkins.dll", SearchOption.AllDirectories).FirstOrDefault()
                        : null;
                }
                catch { return null; }
            }
        }

        public static bool PluginInstalled => PluginDllPath != null;

        /// <summary>Accept a profile folder, a BepInEx folder or a folder inside BepInEx; store the BepInEx folder itself.</summary>
        public static string NormalizeBepInEx(string path)
        {
            if (string.IsNullOrWhiteSpace(path)) return "";
            path = path.Trim().TrimEnd('/', '\\');
            try
            {
                if (Directory.Exists(Path.Combine(path, "BepInEx", "core"))) return Path.Combine(path, "BepInEx");
                for (var d = new DirectoryInfo(path); d != null; d = d.Parent)
                    if (d.Name.Equals("BepInEx", StringComparison.OrdinalIgnoreCase)) return d.FullName;
            }
            catch { }
            return path;
        }

        // ------------------------------------------------------------------ mod manager profiles

        public struct Profile { public string Manager, Game, Name, BepInEx; public bool HasPlugin; }

        /// <summary>BepInEx folders of mod-manager profiles on this PC (HANDS OVER ones first).</summary>
        public static List<Profile> FindProfiles()
        {
            var found = new List<Profile>();
            string appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
            var roots = new (string manager, string path)[]
            {
                ("r2modman", Path.Combine(appData, "r2modmanPlus-local")),
                ("Thunderstore Mod Manager", Path.Combine(appData, "Thunderstore Mod Manager", "DataFolder")),
                ("Gale", Path.Combine(appData, "com.kesomannen.gale")),
            };
            foreach (var (manager, root) in roots)
            {
                if (!Directory.Exists(root)) continue;
                try
                {
                    foreach (var game in Directory.GetDirectories(root))
                    {
                        string profiles = Path.Combine(game, "profiles");
                        if (!Directory.Exists(profiles)) continue;
                        foreach (var prof in Directory.GetDirectories(profiles))
                        {
                            string bep = Path.Combine(prof, "BepInEx");
                            if (!Directory.Exists(bep)) continue;
                            bool hasPlugin = false;
                            try
                            {
                                string plugins = Path.Combine(bep, "plugins");
                                hasPlugin = Directory.Exists(plugins) &&
                                            Directory.EnumerateFiles(plugins, "HandsOverSkins.dll", SearchOption.AllDirectories).Any();
                            }
                            catch { }
                            found.Add(new Profile { Manager = manager, Game = Path.GetFileName(game), Name = Path.GetFileName(prof), BepInEx = bep, HasPlugin = hasPlugin });
                        }
                    }
                }
                catch { }
            }
            bool IsHandsOver(Profile p) => p.Game.Replace(" ", "").IndexOf("handsover", StringComparison.OrdinalIgnoreCase) >= 0;
            return found.OrderByDescending(p => p.HasPlugin).ThenByDescending(IsHandsOver).ThenBy(p => p.Manager).ThenBy(p => p.Name).ToList();
        }

        /// <summary>
        /// Command line that makes the game load BepInEx from an external folder (Doorstop 4, what mod managers pass).
        /// The game folder still needs Doorstop's winhttp.dll (mod managers put it there).
        /// </summary>
        public static string DoorstopArguments()
        {
            if (!UsesExternalBepInEx) return "";
            string target = Path.Combine(BepInExPath, "core", "BepInEx.Unity.IL2CPP.dll");
            return $"--doorstop-enabled true --doorstop-target-assembly \"{target}\"";
        }
    }
}
