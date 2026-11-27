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
        public static string BepInExPath => Path.Combine(GamePath, "BepInEx");
        public static bool BepInExInstalled => Directory.Exists(Path.Combine(BepInExPath, "core"));
        public static string InstallPath => Path.Combine(BepInExPath, "plugins", InstallFolderName);
        public static string DumpPath => Path.Combine(BepInExPath, "HandsOverSkins_Dump");

        public static bool PluginInstalled =>
            Directory.Exists(Path.Combine(BepInExPath, "plugins")) &&
            Directory.EnumerateFiles(Path.Combine(BepInExPath, "plugins"), "HandsOverSkins.dll", SearchOption.AllDirectories).Any();
    }
}
