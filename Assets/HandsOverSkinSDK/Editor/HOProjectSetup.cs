using System;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace HandsOverSkinSDK.Editor
{
    /// <summary>
    /// First-open project setup: URP pipeline asset, linear color space, Windows bundle target.
    /// Skipped silently when the project is already configured (e.g. created from the "Universal 3D" template).
    /// </summary>
    [InitializeOnLoad]
    public static class HOProjectSetup
    {
        private const string Done = "HandsOverSkinSDK.SetupDone.v1";
        private const string PipelinePath = HOSDKSettings.SdkRoot + "/Settings/HOSkinSDK_URP.asset";
        private const string RendererPath = HOSDKSettings.SdkRoot + "/Settings/HOSkinSDK_URP_Renderer.asset";

        static HOProjectSetup()
        {
            EditorApplication.delayCall += () =>
            {
                if (SessionState.GetBool(Done, false)) return;
                SessionState.SetBool(Done, true);
                if (PlayerSettings.colorSpace != ColorSpace.Linear) PlayerSettings.colorSpace = ColorSpace.Linear;
                if (!(GraphicsSettings.defaultRenderPipeline is UniversalRenderPipelineAsset)) EnsureUrp();
            };
        }

        [MenuItem("HANDS OVER/Project Setup (URP, Linear)", priority = 40)]
        public static void EnsureUrp()
        {
            try
            {
                var asset = AssetDatabase.LoadAssetAtPath<UniversalRenderPipelineAsset>(PipelinePath);
                if (asset == null)
                {
                    System.IO.Directory.CreateDirectory(System.IO.Path.GetDirectoryName(PipelinePath));
                    var rendererData = ScriptableObject.CreateInstance<UniversalRendererData>();
                    AssetDatabase.CreateAsset(rendererData, RendererPath);
                    asset = UniversalRenderPipelineAsset.Create(rendererData);
                    AssetDatabase.CreateAsset(asset, PipelinePath);
                    AssetDatabase.SaveAssets();
                }
                GraphicsSettings.defaultRenderPipeline = asset;
                int current = QualitySettings.GetQualityLevel();
                for (int i = 0; i < QualitySettings.names.Length; i++)
                {
                    QualitySettings.SetQualityLevel(i, false);
                    QualitySettings.renderPipeline = asset;
                }
                QualitySettings.SetQualityLevel(current, false);
                PlayerSettings.colorSpace = ColorSpace.Linear;
                Debug.Log("[HOSkinSDK] URP configured for the HANDS OVER Skin SDK.");
            }
            catch (Exception e)
            {
                Debug.LogWarning("[HOSkinSDK] Automatic URP setup failed (" + e.Message + "). " +
                                 "Create the project from Unity Hub's 'Universal 3D' template instead, then copy Assets/HandsOverSkinSDK into it.");
            }
        }
    }
}
