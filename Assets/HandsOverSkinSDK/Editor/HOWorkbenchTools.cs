using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;

namespace HandsOverSkinSDK.Editor
{
    /// <summary>Workbench scene automation: open/create the scene, preview a skin, render its wardrobe portrait.</summary>
    public static class HOWorkbenchTools
    {
        public static HOSkinWorkbench FindWorkbench() => Object.FindFirstObjectByType<HOSkinWorkbench>();

        [MenuItem("HANDS OVER/Open Workbench Scene", priority = 20)]
        public static HOSkinWorkbench OpenWorkbench()
        {
            var wb = FindWorkbench();
            if (wb != null) return wb;
            if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return null;
            if (File.Exists(HOSDKSettings.WorkbenchScenePath))
                EditorSceneManager.OpenScene(HOSDKSettings.WorkbenchScenePath, OpenSceneMode.Single);
            wb = FindWorkbench();
            return wb != null ? wb : CreateWorkbenchScene();
        }

        [MenuItem("HANDS OVER/Rebuild Workbench Scene", priority = 21)]
        public static HOSkinWorkbench CreateWorkbenchScene()
        {
            var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);

            RenderSettings.ambientMode = AmbientMode.Trilight;
            RenderSettings.ambientSkyColor = new Color(0.55f, 0.52f, 0.5f);
            RenderSettings.ambientEquatorColor = new Color(0.32f, 0.29f, 0.27f);
            RenderSettings.ambientGroundColor = new Color(0.12f, 0.1f, 0.09f);

            var key = new GameObject("Key Light", typeof(Light));
            var kl = key.GetComponent<Light>();
            kl.type = LightType.Directional; kl.intensity = 1.3f; kl.color = new Color(1f, 0.93f, 0.84f); kl.shadows = LightShadows.Soft;
            key.transform.rotation = Quaternion.Euler(35f, 150f, 0f);

            var rim = new GameObject("Rim Light", typeof(Light));
            var rl = rim.GetComponent<Light>();
            rl.type = LightType.Directional; rl.intensity = 0.6f; rl.color = new Color(0.75f, 0.82f, 1f); rl.shadows = LightShadows.None;
            rim.transform.rotation = Quaternion.Euler(20f, -30f, 0f);

            var root = new GameObject("HOSkin Workbench");
            var wb = root.AddComponent<HOSkinWorkbench>();
            var anchor = new GameObject("Preview Anchor").transform;
            anchor.SetParent(root.transform, false);
            anchor.localRotation = Quaternion.Euler(0f, 180f, 0f);
            wb.previewAnchor = anchor;

            var camGo = new GameObject("Portrait Camera", typeof(Camera));
            camGo.transform.SetParent(root.transform, false);
            camGo.transform.localPosition = new Vector3(0f, 1.35f, -1.6f);
            var cam = camGo.GetComponent<Camera>();
            cam.fieldOfView = 30f; cam.nearClipPlane = 0.05f; cam.farClipPlane = 50f;
            cam.clearFlags = CameraClearFlags.SolidColor; cam.backgroundColor = new Color(0.13f, 0.14f, 0.16f, 1f);
            cam.tag = "MainCamera";
            wb.portraitCamera = cam;

            var floor = GameObject.CreatePrimitive(PrimitiveType.Plane);
            floor.name = "Floor (not rendered in portraits)";
            floor.transform.localScale = Vector3.one * 0.4f;
            floor.layer = 2; // Ignore Raycast; excluded from the portrait camera below
            cam.cullingMask &= ~(1 << 2);

            Directory.CreateDirectory(Path.GetDirectoryName(HOSDKSettings.WorkbenchScenePath));
            EditorSceneManager.SaveScene(scene, HOSDKSettings.WorkbenchScenePath);
            Selection.activeObject = root;
            return wb;
        }

        /// <summary>Spawn the definition's prefab under the preview anchor.</summary>
        public static GameObject Preview(HOSkinDefinition def)
        {
            var wb = OpenWorkbench();
            if (wb == null || def == null || def.skinPrefab == null) return null;
            wb.definition = def;
            ClearPreview(wb);

            var inst = (GameObject)PrefabUtility.InstantiatePrefab(def.skinPrefab, wb.previewAnchor);
            if (inst == null) inst = Object.Instantiate(def.skinPrefab, wb.previewAnchor);
            else PrefabUtility.UnpackPrefabInstance(inst, PrefabUnpackMode.Completely, InteractionMode.AutomatedAction);
            inst.name = "[Preview] " + def.skinPrefab.name;
            inst.transform.localPosition = Vector3.zero;
            inst.transform.localRotation = Quaternion.identity;

            // Show only what the definition maps, so the preview matches what the game will add.
            // Stumps only show in game while a hand is cut off.
            var stumps = def.bodyParts.Where(b => b != null && (b.part == HOBodyPart.StumpL || b.part == HOBodyPart.StumpR))
                .SelectMany(b => b.renderers ?? new List<SkinnedMeshRenderer>()).Where(r => r != null).Select(r => r.name).ToHashSet();
            var mapped = def.AllRenderers.Select(r => r.name).Where(n => !stumps.Contains(n)).ToHashSet();
            foreach (var r in inst.GetComponentsInChildren<SkinnedMeshRenderer>(true))
                r.enabled = mapped.Contains(r.name);

            // Follow Rig skins: rebuild the model's own skeleton and drive it from the game rig, like the plugin does.
            if (def.followRig != null)
            {
                var fp = inst.AddComponent<HOFollowRigPreview>();
                fp.data = def.followRig;
                fp.jiggle = def.jiggle;
                fp.Build();
            }

            var held = inst.AddComponent<HOHeldItemPreview>();
            held.offsets = def.heldItems;
            held.source = def.skinPrefab;
            held.Apply();

            wb.previewInstance = inst;
            EditorUtility.SetDirty(wb);
            FrameCamera(wb);
            Selection.activeGameObject = inst;
            SceneView.lastActiveSceneView?.FrameSelected();
            return inst;
        }

        public static void ClearPreview(HOSkinWorkbench wb)
        {
            if (wb.previewInstance != null) Object.DestroyImmediate(wb.previewInstance);
            foreach (Transform t in wb.previewAnchor.Cast<Transform>().ToList())
                if (t.name.StartsWith("[Preview]")) Object.DestroyImmediate(t.gameObject);
        }

        /// <summary>Frame the whole model like the game's wardrobe cards (full body, centred).</summary>
        public static void FrameCamera(HOSkinWorkbench wb)
        {
            var cam = wb.portraitCamera;
            if (cam == null) return;
            var fp = wb.previewInstance != null ? wb.previewInstance.GetComponent<HOFollowRigPreview>() : null;
            if (fp != null) fp.Drive();

            Bounds b = new Bounds(wb.previewAnchor.position + Vector3.up * 0.9f, new Vector3(0.6f, 1.8f, 0.4f));
            if (wb.previewInstance != null)
            {
                var rs = wb.previewInstance.GetComponentsInChildren<Renderer>().Where(r => r.enabled && r.gameObject.activeInHierarchy).ToList();
                if (rs.Count > 0) { b = rs[0].bounds; foreach (var r in rs) b.Encapsulate(r.bounds); }
            }

            float aspect = (float)HOGameShaders.PortraitWidth / HOGameShaders.PortraitHeight;
            float halfV = Mathf.Tan(cam.fieldOfView * 0.5f * Mathf.Deg2Rad);
            float halfH = halfV * aspect;
            float h = b.size.y * 0.5f * wb.portraitPadding;
            float w = Mathf.Max(b.size.x, b.size.z) * 0.5f * wb.portraitPadding;
            float dist = Mathf.Max(h / halfV, w / halfH) + Mathf.Max(b.extents.x, b.extents.z);

            var dir = Quaternion.Euler(wb.portraitPitch, wb.portraitYaw, 0f) * wb.previewAnchor.forward;
            cam.transform.position = b.center + dir * dist;
            cam.transform.LookAt(b.center);
            cam.nearClipPlane = Mathf.Max(0.01f, dist * 0.05f);
            cam.farClipPlane = dist * 4f + 10f;
        }

        private static bool LooksEmpty(Texture2D tex, Color bg)
        {
            var px = tex.GetPixels32();
            Color32 b = bg;
            int different = 0;
            for (int i = 0; i < px.Length; i += 7)
                if (Mathf.Abs(px[i].r - b.r) + Mathf.Abs(px[i].g - b.g) + Mathf.Abs(px[i].b - b.b) + Mathf.Abs(px[i].a - b.a) > 24) different++;
            return different < px.Length / 7 / 200; // < 0.5% of samples
        }

        /// <summary>Render a 288x512 portrait, save it next to the definition as a Sprite (20 ppu) and assign it.</summary>
        public static Texture2D RenderPortrait(HOSkinDefinition def)
        {
            var wb = FindWorkbench();
            if (wb == null || wb.previewInstance == null || wb.definition != def)
            {
                Preview(def);
                wb = FindWorkbench();
            }
            if (wb == null || wb.portraitCamera == null) { Debug.LogError("[HOSkinSDK] Workbench has no portrait camera."); return null; }
            FrameCamera(wb);

            int w = HOGameShaders.PortraitWidth, h = HOGameShaders.PortraitHeight;
            var cam = wb.portraitCamera;
            var rt = new RenderTexture(w, h, 24, RenderTextureFormat.ARGB32) { antiAliasing = 8 };
            var prevTarget = cam.targetTexture;
            var prevActive = RenderTexture.active;
            var prevColor = cam.backgroundColor;
            var prevFlags = cam.clearFlags;
            Texture2D tex;
            try
            {
                cam.targetTexture = rt;
                cam.clearFlags = CameraClearFlags.SolidColor;
                cam.backgroundColor = wb.portraitBackground;
                var request = new RenderPipeline.StandardRequest { destination = rt };
                if (RenderPipeline.SupportsRenderRequest(cam, request)) RenderPipeline.SubmitRenderRequest(cam, request);
                else cam.Render();
                RenderTexture.active = rt;
                tex = new Texture2D(w, h, TextureFormat.RGBA32, false);
                tex.ReadPixels(new Rect(0, 0, w, h), 0, 0);
                tex.Apply();
                if (LooksEmpty(tex, wb.portraitBackground))
                    Debug.LogWarning("[HOSkinSDK] The portrait came out empty (only background). Check that the preview is visible in the Scene view, " +
                                     "then adjust Portrait Padding/Yaw/Pitch on the HOSkin Workbench and render again.");
            }
            finally
            {
                cam.targetTexture = prevTarget;
                cam.backgroundColor = prevColor;
                cam.clearFlags = prevFlags;
                RenderTexture.active = prevActive;
                Object.DestroyImmediate(rt);
            }

            string defPath = AssetDatabase.GetAssetPath(def);
            string folder = string.IsNullOrEmpty(defPath) ? "Assets" : Path.GetDirectoryName(defPath).Replace('\\', '/');
            string png = $"{folder}/{HOSkinBuilder.SafeName(def.skinId)}_portrait.png";
            File.WriteAllBytes(png, tex.EncodeToPNG());
            Object.DestroyImmediate(tex);
            AssetDatabase.ImportAsset(png, ImportAssetOptions.ForceSynchronousImport);

            var importer = (TextureImporter)AssetImporter.GetAtPath(png);
            importer.textureType = TextureImporterType.Sprite;
            importer.spriteImportMode = SpriteImportMode.Single;
            importer.spritePixelsPerUnit = HOGameShaders.PortraitPixelsPerUnit;
            importer.alphaIsTransparency = true;
            importer.mipmapEnabled = false;
            importer.npotScale = TextureImporterNPOTScale.None;
            importer.textureCompression = TextureImporterCompression.CompressedHQ;
            importer.SaveAndReimport();

            var result = AssetDatabase.LoadAssetAtPath<Texture2D>(png);
            Undo.RecordObject(def, "Assign portrait");
            def.portrait = result;
            EditorUtility.SetDirty(def);
            AssetDatabase.SaveAssets();
            return result;
        }
    }
}
