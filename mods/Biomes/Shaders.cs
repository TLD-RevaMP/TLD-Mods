using System;
using System.IO;
using BepInEx;
using UnityEngine;

namespace Biomes
{
    /// Biomes' own shaders, built in the Unity editor (2022.3.12f1, the game's version) into one asset bundle shipped
    /// next to the plugin as Biomes.shaders (source: mods/Biomes/Shaders/, build: Tools/shaders).
    ///
    /// TreeCut: leaves with the game's Standard look for Biomes' matte trees, drawn from both sides from ONE copy of the
    /// triangles. The game's Standard shader draws one side only, so Biomes duplicated every leaf triangle for its back
    /// (same normals both sides, so one copy drawn from both sides looks the same; the far cards keep their two sides,
    /// each lit with its own normal); at 4K with shadows on tree shadows were the largest single cost of
    /// a forest frame (bench, 2026-12-15: ~4.9 of 15.8 ms), and shadows draw every triangle into each of 4 cascades.
    ///
    /// Without the file (or on hardware that can't run it) everything stays as before: Standard and duplicated backs.
    public static class Shaders
    {
        public static Shader TreeCut, Billboard, ImpostorNormal, TreeBatch, TreeViews, River;
        public static string Status = "not loaded";
        static bool _tried;

        public static bool Ready => TreeCut != null;

        /// Once, before the first tree is made (PackTrees, Impostors).
        public static void Load()
        {
            if (_tried) return;
            _tried = true;
            try
            {
                if (!Settings.OwnShaders) { Status = "off (setting)"; return; }
                byte[] data;
                using (var s = Art.Data("Biomes.shaders", out _))
                {
                    if (s == null) { Status = "no Biomes.shaders"; return; }
                    using (var m = new MemoryStream()) { s.CopyTo(m); data = m.ToArray(); }
                }
                var ab = AssetBundle.LoadFromMemory(data);
                if (ab == null) { Status = "bundle did not load"; return; }
                var sh = ab.LoadAsset<Shader>("Assets/Shaders/BiomesTreeCut.shader");
                if (sh == null) foreach (var s in ab.LoadAllAssets<Shader>()) if (s.name == "Biomes/TreeCut") sh = s;
                if (sh == null) { Status = "no Biomes/TreeCut in the bundle"; return; }
                if (!sh.isSupported) { Status = "Biomes/TreeCut not supported here"; return; }
                TreeCut = sh;
                foreach (var s2 in ab.LoadAllAssets<Shader>())
                {
                    if (s2.name == "Biomes/CardBillboard" && s2.isSupported) Billboard = s2;
                    if (s2.name == "Biomes/ImpostorNormal" && s2.isSupported) ImpostorNormal = s2;
                    if (s2.name == "Biomes/TreeBatch" && s2.isSupported) TreeBatch = s2;
                    if (s2.name == "Biomes/TreeViews" && s2.isSupported) TreeViews = s2;
                    if (s2.name == "Biomes/River" && s2.isSupported) River = s2;
                }
                Status = "Biomes/TreeCut ready";
                Plugin.Log.LogInfo("shaders: " + Status);
            }
            catch (Exception e) { Status = "failed: " + e.Message; Plugin.Once("shaders", e); }
        }

        /// The far trees' billboard material (one picture a tree, turned to the camera), the pictures' texture.
        public static Material Board(Texture2D atlas)
        {
            var m = new Material(Billboard) { color = Color.white, enableInstancing = false, mainTexture = atlas };
            m.SetFloat("_Cutoff", 0.4f);
            m.renderQueue = (int)UnityEngine.Rendering.RenderQueue.AlphaTest;
            return m;
        }

        /// A tree material for batches (GPU trees): the same look, lit by the sun there too (Biomes/TreeBatch); the material
        /// itself without the shader.
        public static Material Batch(Material m)
        {
            if (TreeBatch == null) return m;
            bool cut = m.shader == TreeCut || m.IsKeywordEnabled("_ALPHATEST_ON");
            var b = new Material(TreeBatch) { name = m.name + " batch", enableInstancing = true, color = m.color, mainTexture = m.mainTexture, mainTextureScale = m.mainTextureScale, mainTextureOffset = m.mainTextureOffset };
            if (cut) { b.EnableKeyword("_ALPHATEST_ON"); b.SetFloat("_Cutoff", m.GetFloat("_Cutoff")); }
            b.SetFloat("_Cull", m.shader == TreeCut ? (float)UnityEngine.Rendering.CullMode.Off : (float)UnityEngine.Rendering.CullMode.Back);
            b.renderQueue = cut ? (int)UnityEngine.Rendering.RenderQueue.AlphaTest : (int)UnityEngine.Rendering.RenderQueue.Geometry;
            return b;
        }

        /// A leaf (or card) material: the texture, alpha cut at `cutoff`, both sides, instanced.
        public static Material Cut(Texture tex, float cutoff)
        {
            var m = new Material(TreeCut) { color = Color.white, enableInstancing = true };
            if (tex != null) m.mainTexture = tex;
            m.SetFloat("_Cutoff", cutoff);
            m.renderQueue = (int)UnityEngine.Rendering.RenderQueue.AlphaTest;
            return m;
        }
    }
}
