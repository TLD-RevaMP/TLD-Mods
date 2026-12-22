using UnityEditor;
using UnityEngine;
public static class Build
{
    // batchmode: -executeMethod Build.Bundles  -> Bundles/biomesshaders (StandaloneWindows64)
    public static void Bundles()
    {
        // A bundle with only shaders and no scene: Unity would strip the fog, lightmap and instancing variants no scene
        // of this project uses, and the game then has no variant for its fog (Biomes' leaves drew nothing). Keep all.
        var gs = AssetDatabase.LoadAllAssetsAtPath("ProjectSettings/GraphicsSettings.asset");
        if (gs != null && gs.Length > 0)
        {
            var so = new SerializedObject(gs[0]);
            void SetInt(string n, int v) { var p = so.FindProperty(n); if (p != null) p.intValue = v; else Debug.Log("BIOMES no " + n); }
            void SetBool(string n, bool v) { var p = so.FindProperty(n); if (p != null) p.boolValue = v; else Debug.Log("BIOMES no " + n); }
            SetInt("m_LightmapStripping", 1); SetBool("m_LightmapKeepPlain", true); SetBool("m_LightmapKeepDirCombined", true);
            SetBool("m_LightmapKeepDynamicPlain", true); SetBool("m_LightmapKeepDynamicDirCombined", true); SetBool("m_LightmapKeepShadowMask", true); SetBool("m_LightmapKeepSubtractive", true);
            SetInt("m_FogStripping", 1); SetBool("m_FogKeepLinear", true); SetBool("m_FogKeepExp", true); SetBool("m_FogKeepExp2", true);
            SetInt("m_InstancingStripping", 2);
            so.ApplyModifiedPropertiesWithoutUndo();
            AssetDatabase.SaveAssets();
        }
        var b = new AssetBundleBuild { assetBundleName = "biomesshaders", assetNames = AssetDatabase.FindAssets("t:Shader t:ComputeShader", new[] { "Assets/Shaders" }) };
        for (int i = 0; i < b.assetNames.Length; i++) b.assetNames[i] = AssetDatabase.GUIDToAssetPath(b.assetNames[i]);
        System.IO.Directory.CreateDirectory("Bundles");
        var m = BuildPipeline.BuildAssetBundles("Bundles", new[] { b }, BuildAssetBundleOptions.ForceRebuildAssetBundle, BuildTarget.StandaloneWindows64);
        Debug.Log("BIOMES BUILD " + (m != null ? "OK " + string.Join(",", b.assetNames) : "FAILED"));
    }
}
