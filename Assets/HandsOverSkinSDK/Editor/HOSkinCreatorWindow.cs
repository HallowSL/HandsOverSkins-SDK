using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;
using Debug = UnityEngine.Debug;

namespace HandsOverSkinSDK.Editor
{
    /// <summary>HANDS OVER ▸ Skin Creator: one window for the whole create → validate → portrait → build → install loop.</summary>
    public class HOSkinCreatorWindow : EditorWindow
    {
        [SerializeField] private HOSkinDefinition _skin;
        [SerializeField] private HOSkinPack _pack;
        private List<HOIssue> _issues = new List<HOIssue>();
        private Vector2 _scroll;
        private bool _showSettings;
        private string _lastBuild;

        [MenuItem("HANDS OVER/Skin Creator", priority = 0)]
        public static void Open() => GetWindow<HOSkinCreatorWindow>("HANDS OVER Skins").minSize = new Vector2(420, 520);

        public static void Open(HOSkinDefinition def)
        {
            var w = GetWindow<HOSkinCreatorWindow>("HANDS OVER Skins");
            w._skin = def;
            w._issues = HOSkinValidator.Validate(def);
        }

        [MenuItem("Assets/HANDS OVER/Create Skin From Model", true)]
        private static bool CanCreateFromModel() => Selection.activeObject is GameObject go && !string.IsNullOrEmpty(AssetDatabase.GetAssetPath(go));

        [MenuItem("Assets/HANDS OVER/Create Skin From Model", false, 0)]
        private static void CreateFromModelMenu()
        {
            var def = HOSkinAutoMapper.CreateFromModel((GameObject)Selection.activeObject);
            Selection.activeObject = def;
            Open(def);
        }

        private void OnSelectionChange()
        {
            if (Selection.activeObject is HOSkinDefinition d) { _skin = d; _issues = HOSkinValidator.Validate(d); Repaint(); }
            if (Selection.activeObject is HOSkinPack p) { _pack = p; Repaint(); }
        }

        private void OnGUI()
        {
            _scroll = EditorGUILayout.BeginScrollView(_scroll);
            DrawStatus();
            EditorGUILayout.Space(8);
            DrawSkin();
            EditorGUILayout.Space(8);
            DrawPack();
            EditorGUILayout.Space(8);
            DrawSettings();
            EditorGUILayout.EndScrollView();
        }

        // ------------------------------------------------------------------------------- status
        private void DrawStatus()
        {
            EditorGUILayout.LabelField("Environment", EditorStyles.boldLabel);
            bool urp = GraphicsSettings.defaultRenderPipeline != null &&
                       GraphicsSettings.defaultRenderPipeline.GetType().Name.Contains("Universal");
            Row(urp, "URP is the active render pipeline", "HANDS OVER uses URP.", "Fix", HOProjectSetup.EnsureUrp);
            Row(Application.unityVersion.StartsWith("6000.3"), $"Unity {Application.unityVersion}",
                "The game runs Unity 6000.3.12f1. Bundles from newer editors may not load.", null, null);
            Row(EditorUserBuildSettings.activeBuildTarget == BuildTarget.StandaloneWindows64 ||
                BuildPipeline.IsBuildTargetSupported(BuildTargetGroup.Standalone, BuildTarget.StandaloneWindows64),
                "Windows 64-bit build support", "Install 'Windows Build Support' for this editor in Unity Hub.", null, null);
            Row(HOSDKSettings.GamePathValid, "Game folder found", "Set the game folder in Settings below.", null, null);
            Row(HOSDKSettings.BepInExInstalled,
                HOSDKSettings.UsesExternalBepInEx ? "BepInEx found (mod manager / custom folder)" : "BepInEx installed",
                "Install BepInEx 6 (IL2CPP x64) into the game folder, or set the BepInEx folder in Settings (mod manager profile).",
                "Find", PickProfile);
            Row(HOSDKSettings.PluginInstalled, "HandsOverSkins plugin installed",
                "HandsOverSkins.dll wasn't found under BepInEx/plugins. Install it, or set its folder in Settings.", null, null);
        }

        private static void Row(bool ok, string label, string fix, string button, System.Action action)
        {
            using (new EditorGUILayout.HorizontalScope())
            {
                var icon = EditorGUIUtility.IconContent(ok ? "TestPassed" : "console.warnicon.sml");
                GUILayout.Label(icon, GUILayout.Width(18), GUILayout.Height(18));
                EditorGUILayout.LabelField(new GUIContent(label, ok ? null : fix));
                if (!ok && button != null && GUILayout.Button(button, GUILayout.Width(50))) action();
            }
        }

        // --------------------------------------------------------------------------------- skin
        private void DrawSkin()
        {
            EditorGUILayout.LabelField("Skin", EditorStyles.boldLabel);
            using (new EditorGUILayout.HorizontalScope())
            {
                var next = (HOSkinDefinition)EditorGUILayout.ObjectField(_skin, typeof(HOSkinDefinition), false);
                if (next != _skin) { _skin = next; _issues = HOSkinValidator.Validate(_skin); }
                if (GUILayout.Button("New", GUILayout.Width(50))) CreateNewDefinition();
            }

            if (_skin == null)
            {
                EditorGUILayout.HelpBox("Select a model and use Assets ▸ HANDS OVER ▸ Create Skin From Model, or click New.\n" +
                                        "• Skinned to a game rig (SK_Ben bone names): used as-is.\n" +
                                        "• Any Humanoid model (Rig ▸ Animation Type = Humanoid): retargeted onto the game rig automatically.", MessageType.Info);
                return;
            }

            var so = new SerializedObject(_skin);
            so.Update();
            EditorGUILayout.PropertyField(so.FindProperty("skinId"));
            EditorGUILayout.PropertyField(so.FindProperty("displayName"));
            EditorGUILayout.PropertyField(so.FindProperty("description"));
            EditorGUILayout.PropertyField(so.FindProperty("author"));
            EditorGUILayout.PropertyField(so.FindProperty("character"));
            using (new EditorGUILayout.HorizontalScope())
            {
                EditorGUILayout.PropertyField(so.FindProperty("requiredLevel"));
                EditorGUILayout.PropertyField(so.FindProperty("order"));
            }
            EditorGUILayout.Space(4);
            EditorGUILayout.LabelField("Humanoid model (optional)", EditorStyles.miniBoldLabel);
            EditorGUILayout.PropertyField(so.FindProperty("humanoidSource"), new GUIContent("Humanoid Source"));
            if (_skin.humanoidSource != null)
            {
                EditorGUILayout.PropertyField(so.FindProperty("retarget"), new GUIContent("Retarget Settings"), true);
                if (GUILayout.Button(new GUIContent("Suggest Extra Links (tongue, jaw, ears, brows…)",
                        "Match model bones the Avatar doesn't map to the game rig's face/extra bones by name. They are added to Extra Links for you to review."), GUILayout.Height(18)))
                {
                    so.ApplyModifiedProperties();
                    var found = new System.Collections.Generic.List<string>();
                    int n = HOLinkSuggester.Suggest(_skin, found);
                    so.Update();
                    ShowNotification(new GUIContent(n == 0 ? "No new links found" : $"Added {n} link(s)"));
                    if (n > 0) Debug.Log("[HOSkinSDK] Suggested extra links: " + string.Join(", ", found));
                }
                string err = HOHumanoidRetargeter.CheckSource(_skin.humanoidSource);
                if (err != null) EditorGUILayout.HelpBox(err, MessageType.Error);
                using (new EditorGUI.DisabledScope(err != null))
                    if (GUILayout.Button($"Retarget Humanoid → {_skin.character} game rig", GUILayout.Height(24)))
                    {
                        so.ApplyModifiedProperties();
                        try
                        {
                            var r = HOHumanoidRetargeter.RetargetInto(_skin);
                            _lastBuild = string.Join("\n", r.Log);
                            ShowNotification(new GUIContent("Retargeted"));
                        }
                        catch (System.Exception e) { _lastBuild = "Retarget failed: " + e.Message; Debug.LogException(e); }
                        _issues = HOSkinValidator.Validate(_skin);
                        GUIUtility.ExitGUI();
                    }
                HOJiggleTools.DrawSection(_skin, so);
            }
            EditorGUILayout.Space(4);

            EditorGUILayout.PropertyField(so.FindProperty("skinPrefab"));
            EditorGUILayout.PropertyField(so.FindProperty("portrait"));
            HOHeldItemTools.DrawSection(_skin, so);
            HOMaterialVariantTools.DrawSection(_skin, so);
            if (so.ApplyModifiedProperties()) _issues = HOSkinValidator.Validate(_skin);

            if (_skin.portrait != null)
            {
                var r = GUILayoutUtility.GetRect(72, 128, GUILayout.Width(72), GUILayout.Height(128));
                EditorGUI.DrawTextureTransparent(r, _skin.portrait, ScaleMode.ScaleToFit);
            }

            EditorGUILayout.Space(4);
            using (new EditorGUILayout.HorizontalScope())
            {
                if (GUILayout.Button("Auto-Map Body Parts"))
                {
                    int n = HOSkinAutoMapper.AutoMap(_skin);
                    ShowNotification(new GUIContent($"Mapped {n} renderer(s)"));
                    _issues = HOSkinValidator.Validate(_skin);
                }
                if (GUILayout.Button("Sync Materials")) { Undo.RecordObject(_skin, "Sync"); _skin.SyncMaterialRows(); EditorUtility.SetDirty(_skin); }
                if (GUILayout.Button("Validate")) _issues = HOSkinValidator.Validate(_skin);
            }
            using (new EditorGUILayout.HorizontalScope())
            {
                if (GUILayout.Button("Preview in Workbench")) HOWorkbenchTools.Preview(_skin);
                if (GUILayout.Button("Render Portrait")) { HOWorkbenchTools.RenderPortrait(_skin); _issues = HOSkinValidator.Validate(_skin); }
                if (GUILayout.Button("Edit Details…")) Selection.activeObject = _skin;
            }

            DrawIssues();

            EditorGUILayout.Space(4);
            using (new EditorGUI.DisabledScope(HOSkinValidator.HasErrors(_issues)))
            using (new EditorGUILayout.HorizontalScope())
            {
                if (GUILayout.Button("Build", GUILayout.Height(28))) Report(HOSkinBuilder.BuildSingle(_skin, false, false));
                if (GUILayout.Button("Build & Install", GUILayout.Height(28))) Report(HOSkinBuilder.BuildSingle(_skin, true, false));
                if (GUILayout.Button("Build Thunderstore Zip", GUILayout.Height(28))) Report(HOSkinBuilder.BuildSingle(_skin, false, true));
            }
            if (!string.IsNullOrEmpty(_lastBuild)) EditorGUILayout.HelpBox(_lastBuild, MessageType.None);
        }

        private void DrawIssues()
        {
            if (_issues == null || _issues.Count == 0)
            {
                EditorGUILayout.HelpBox("No problems found.", MessageType.Info);
                return;
            }
            foreach (var i in _issues.OrderByDescending(i => i.Severity))
            {
                using (new EditorGUILayout.HorizontalScope())
                {
                    EditorGUILayout.HelpBox(i.Message, i.UnityType);
                    if (i.Context != null && GUILayout.Button("Ping", GUILayout.Width(40), GUILayout.Height(38)))
                        EditorGUIUtility.PingObject(i.Context);
                }
            }
        }

        // --------------------------------------------------------------------------------- pack
        private void DrawPack()
        {
            EditorGUILayout.LabelField("Skin Pack (several skins in one bundle)", EditorStyles.boldLabel);
            using (new EditorGUILayout.HorizontalScope())
            {
                _pack = (HOSkinPack)EditorGUILayout.ObjectField(_pack, typeof(HOSkinPack), false);
                if (GUILayout.Button("New", GUILayout.Width(50)))
                {
                    var p = CreateInstance<HOSkinPack>();
                    p.author = string.IsNullOrWhiteSpace(HOSDKSettings.DefaultAuthor) ? "YourName" : HOSDKSettings.DefaultAuthor;
                    if (_skin != null) p.skins.Add(_skin);
                    string path = AssetDatabase.GenerateUniqueAssetPath("Assets/NewSkinPack.asset");
                    AssetDatabase.CreateAsset(p, path);
                    _pack = p;
                    Selection.activeObject = p;
                }
            }
            if (_pack == null) return;
            EditorGUILayout.LabelField($"{_pack.skins.Count(s => s != null)} skin(s) · v{_pack.version} · by {_pack.author}", EditorStyles.miniLabel);
            using (new EditorGUILayout.HorizontalScope())
            {
                if (GUILayout.Button("Build Pack")) Report(HOSkinBuilder.BuildPack(_pack, false, false));
                if (GUILayout.Button("Build & Install Pack")) Report(HOSkinBuilder.BuildPack(_pack, true, false));
                if (GUILayout.Button("Pack Thunderstore Zip")) Report(HOSkinBuilder.BuildPack(_pack, false, true));
            }
        }

        // ----------------------------------------------------------------------------- settings
        private void DrawSettings()
        {
            _showSettings = EditorGUILayout.Foldout(_showSettings, "Settings & Tools", true);
            if (!_showSettings) return;
            using (new EditorGUILayout.HorizontalScope())
            {
                HOSDKSettings.GamePath = EditorGUILayout.TextField("Game Folder", HOSDKSettings.GamePath);
                if (GUILayout.Button("…", GUILayout.Width(24)))
                {
                    var p = EditorUtility.OpenFolderPanel("HANDS OVER folder (contains 'Hands Over.exe')", HOSDKSettings.GamePath, "");
                    if (!string.IsNullOrEmpty(p)) HOSDKSettings.GamePath = p;
                }
            }
            using (new EditorGUILayout.HorizontalScope())
            {
                string bep = EditorGUILayout.TextField(new GUIContent("BepInEx Folder",
                    "Leave empty when BepInEx is in the game folder. Mod managers (r2modman, Thunderstore Mod Manager, Gale) keep a " +
                    "BepInEx folder per profile: pick it here, or use the profile button."), HOSDKSettings.BepInExOverride);
                if (bep != HOSDKSettings.BepInExOverride) HOSDKSettings.BepInExOverride = bep;
                if (GUILayout.Button("…", GUILayout.Width(24)))
                {
                    var p = EditorUtility.OpenFolderPanel("BepInEx folder (or the mod manager profile folder that contains it)",
                        string.IsNullOrEmpty(HOSDKSettings.BepInExOverride) ? HOSDKSettings.GamePath : HOSDKSettings.BepInExOverride, "");
                    if (!string.IsNullOrEmpty(p)) HOSDKSettings.BepInExOverride = p;
                }
                if (GUILayout.Button(new GUIContent("Profiles…", "Pick a mod manager profile found on this PC."), GUILayout.Width(70))) PickProfile();
            }
            EditorGUILayout.LabelField(" ", $"Using: {HOSDKSettings.BepInExPath}", EditorStyles.miniLabel);
            using (new EditorGUILayout.HorizontalScope())
            {
                string plug = EditorGUILayout.TextField(new GUIContent("HandsOverSkins Folder",
                    "Optional: the folder with HandsOverSkins.dll, if it isn't under the BepInEx folder's plugins (only used to check it's installed)."),
                    HOSDKSettings.PluginOverride);
                if (plug != HOSDKSettings.PluginOverride) HOSDKSettings.PluginOverride = plug;
                if (GUILayout.Button("…", GUILayout.Width(24)))
                {
                    var p = EditorUtility.OpenFolderPanel("Folder containing HandsOverSkins.dll", HOSDKSettings.BepInExPath, "");
                    if (!string.IsNullOrEmpty(p)) HOSDKSettings.PluginOverride = p;
                }
            }
            if (HOSDKSettings.PluginDllPath is string dll) EditorGUILayout.LabelField(" ", $"Plugin: {dll}", EditorStyles.miniLabel);
            EditorGUILayout.LabelField(" ", $"Skins install to: {HOSDKSettings.InstallPath}", EditorStyles.miniLabel);
            using (new EditorGUILayout.HorizontalScope())
            {
                HOSDKSettings.OutputFolder = EditorGUILayout.TextField("Output Folder", HOSDKSettings.OutputFolder);
                if (GUILayout.Button("…", GUILayout.Width(24)))
                {
                    var p = EditorUtility.OpenFolderPanel("Build output", HOSDKSettings.OutputFolder, "");
                    if (!string.IsNullOrEmpty(p)) HOSDKSettings.OutputFolder = p;
                }
            }
            HOSDKSettings.DefaultAuthor = EditorGUILayout.TextField("Default Author", HOSDKSettings.DefaultAuthor);
            EditorGUILayout.LabelField("Thunderstore dependencies (one per line)");
            HOSDKSettings.ThunderstoreDependencies = EditorGUILayout.TextArea(HOSDKSettings.ThunderstoreDependencies, GUILayout.MinHeight(40));

            using (new EditorGUILayout.HorizontalScope())
            {
                if (GUILayout.Button("Open Output")) Reveal(HOSDKSettings.OutputFolder);
                if (GUILayout.Button("Open Installed Skins")) Reveal(HOSDKSettings.InstallPath);
                if (GUILayout.Button("Launch Game")) LaunchGame();
            }
            using (new EditorGUILayout.HorizontalScope())
            {
                if (GUILayout.Button("Import Rig Data From Game Dump"))
                {
                    HORigDatabase.ImportFromGameDump(out var msg);
                    EditorUtility.DisplayDialog("Rig data", msg, "OK");
                }
                if (GUILayout.Button("Open Workbench")) HOWorkbenchTools.OpenWorkbench();
            }
            if (GUILayout.Button("Create Reference Rigs (skeleton prefab + Humanoid Avatar per character)"))
                HORigBuilder.CreateAllReferenceRigs();
        }

        // ------------------------------------------------------------------------------ helpers
        private void CreateNewDefinition()
        {
            var sel = Selection.activeObject as GameObject;
            if (sel != null && !string.IsNullOrEmpty(AssetDatabase.GetAssetPath(sel)))
            {
                _skin = HOSkinAutoMapper.CreateFromModel(sel);
            }
            else
            {
                var d = CreateInstance<HOSkinDefinition>();
                d.author = HOSDKSettings.DefaultAuthor;
                string path = AssetDatabase.GenerateUniqueAssetPath("Assets/NewSkin.asset");
                AssetDatabase.CreateAsset(d, path);
                _skin = d;
            }
            Selection.activeObject = _skin;
            _issues = HOSkinValidator.Validate(_skin);
        }

        private void Report(HOSkinBuilder.Result r)
        {
            _issues = r.Issues.Count > 0 ? r.Issues : HOSkinValidator.Validate(_skin);
            if (!r.Success)
            {
                _lastBuild = "Build failed. See the messages above.";
                return;
            }
            _lastBuild = $"Built {Path.GetFileName(r.BundlePath)}" +
                         (r.InstalledPath != null ? $"\nInstalled → {r.InstalledPath}" : "") +
                         (r.PackagePath != null ? $"\nPackage → {r.PackagePath}" : "");
            Debug.Log("[HOSkinSDK] " + _lastBuild.Replace("\n", " | "));
            ShowNotification(new GUIContent("Build complete"));
        }

        private static void Reveal(string path)
        {
            if (!Directory.Exists(path)) Directory.CreateDirectory(path);
            EditorUtility.RevealInFinder(path);
        }

        private static void LaunchGame()
        {
            string exe = Path.Combine(HOSDKSettings.GamePath, "Hands Over.exe");
            if (!File.Exists(exe)) { EditorUtility.DisplayDialog("HANDS OVER", "Game executable not found. Check the game folder.", "OK"); return; }
            // with a mod manager profile, start the game the way the manager does: Doorstop pointed at the profile's BepInEx
            string args = HOSDKSettings.DoorstopArguments();
            Process.Start(new ProcessStartInfo(exe) { WorkingDirectory = HOSDKSettings.GamePath, UseShellExecute = true, Arguments = args });
        }

        /// <summary>Menu of mod manager profiles found on this PC; picking one sets the BepInEx folder.</summary>
        private static void PickProfile()
        {
            var profiles = HOSDKSettings.FindProfiles();
            var menu = new GenericMenu();
            menu.AddItem(new GUIContent("Game folder (no mod manager)"), !HOSDKSettings.UsesExternalBepInEx, () => HOSDKSettings.BepInExOverride = "");
            if (profiles.Count == 0) menu.AddDisabledItem(new GUIContent("No r2modman / Thunderstore / Gale profiles found"));
            else menu.AddSeparator("");
            foreach (var p in profiles)
            {
                string label = $"{p.Manager} ▸ {p.Game} ▸ {p.Name}{(p.HasPlugin ? "  (HandsOverSkins installed)" : "")}".Replace("/", "∕");
                var path = p.BepInEx;
                menu.AddItem(new GUIContent(label), string.Equals(HOSDKSettings.BepInExPath, path, System.StringComparison.OrdinalIgnoreCase),
                    () => HOSDKSettings.BepInExOverride = path);
            }
            menu.AddSeparator("");
            menu.AddItem(new GUIContent("Browse…"), false, () =>
            {
                var p = EditorUtility.OpenFolderPanel("BepInEx folder (or the profile folder that contains it)", HOSDKSettings.GamePath, "");
                if (!string.IsNullOrEmpty(p)) HOSDKSettings.BepInExOverride = p;
            });
            menu.ShowAsContext();
        }
    }
}
