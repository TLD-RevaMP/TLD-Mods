using System;
using System.Collections.Generic;
using System.Text;
using System.Globalization;
using UnityEngine;

namespace CarUpgrades
{
    /// The mod's parts take the game's own materials (the exact material assets its cars, engines, wheels and
    /// interiors are made of), keeping their albedo, normal, metallic/gloss and occlusion maps and only tinting or
    /// modulating them. Nothing here clears a texture or switches a map off: a part gets the same lighting, fog and
    /// wear response as the game's own objects.
    ///
    /// Sources (all on the game's own car prefabs, see the probe `cup mats` and the research notes):
    ///   Aluminium  fem3                brushed aluminium (Car wheels, rims, radiators)
    ///   Steel      Metal2_0New         brushed steel (Car07/08 trim and engine parts)
    ///   Chrome     Metal0New           worn bright metal (Lada bumpers, handles, coolant tank)
    ///   CastIron   Metal2_2Middle      worn cast/damaged steel (Bike03 engine, tools)
    ///   RustyIron  Metal2_3Old         old rusted steel (Car06/Car07 engines, exhausts)
    ///   Rubber     TireRubber          tyre rubber albedo + tread normal + AO
    ///   Plastic    darkmetal0New       bakelite/plastic (dashboard, steering column, cooling fans)
    ///   Black      darkmetal0New x0.35 dark plastic/rubber (switch bodies, fan blades, trim)
    ///   Gold       femgolmetal         gold anodised metal (Fury Car10 trim)
    ///   Disc       Metal2_1Used        scratched steel (brake rotor)
    ///   PaintRed   Metal0New tinted   Race red painted metal
    ///   PaintBlue  Metal0New tinted   Sport blue painted metal
    ///   LampOff    LightSmallOrangeOff game indicator lamp, amber off
    /// The tyre variant's slick tread swaps the tread normal for the game's own smooth damaged-rubber normal
    /// (TexturesCom_DamagedRubber_0.5x0.5_512_normal, used on darkmetal3Old / seat leather).
    internal static class GameMaterials
    {
        static readonly Dictionary<string, Material> Cache = new Dictionary<string, Material>();
        static readonly Dictionary<string, string> Sources = new Dictionary<string, string>();
        static GameObject _fallback;
        static Texture _smoothNormal;

        internal static void SetFallback(GameObject like) { if (like != null) _fallback = like; }

        internal static Material Aluminium => Role("aluminium", "fem3", "AluminumBrushed2", Color.white, 0.85f, 0.3f);
        internal static Material Steel => Role("steel", "Metal2_0New", "SteelBrushed", new Color(0.78f, 0.79f, 0.82f), 0.8f, 0.65f);
        internal static Material Chrome => Role("chrome", "Metal0New", "kanna", new Color(0.95f, 0.96f, 0.98f), 0.95f, 0.8f);
        internal static Material CastIron => Role("castiron", "Metal2_2Middle", "Metal_Damaged", new Color(0.5f, 0.5f, 0.52f), 0.55f, 0.35f);
        internal static Material RustyIron => Role("rustyiron", "Metal2_3Old", "OldRustedMetal", new Color(0.8f, 0.74f, 0.68f), 0.2f, 0.2f);
        internal static Material Rubber => Role("rubber", "TireRubber", "TireCar_1K_albedo", new Color(0.52f, 0.52f, 0.54f), 0f, 0.32f);
        internal static Material Plastic => Role("plastic", "darkmetal0New", "Bakelite2_512_roughness", (Color?)null, (float?)null, (float?)null);
        internal static Material Black => Role("black", "darkmetal0New", "Bakelite2_512_roughness", new Color(0.35f, 0.35f, 0.37f), 0.25f, 0.3f);
        internal static Material Gold => Role("gold", "femgolmetal", "SteelBrushed", (Color?)null, (float?)null, (float?)null);
        internal static Material Disc => Role("disc", "Metal2_1Used", "SteelScratched", new Color(0.7f, 0.7f, 0.73f), 0.75f, 0.45f);
        internal static Material PaintRed => Role("paintred", "Metal0New", "kanna", new Color(1.0f, 0.16f, 0.10f), 0.35f, 0.5f);
        internal static Material PaintBlue => Role("paintblue", "Metal0New", "kanna", new Color(0.25f, 0.5f, 1.0f), 0.35f, 0.5f);
        internal static Material LampOff => Role("lampoff", "LightSmallOrangeOff", null, (Color?)null, (float?)null, (float?)null);

        /// The game's smooth rubber normal (slick tread) or null.
        internal static Texture SmoothRubberNormal()
        {
            if (_smoothNormal != null) return _smoothNormal;
            var texs = Resources.FindObjectsOfTypeAll<Texture2D>();
            for (int i = 0; i < texs.Length; i++)
            {
                var t = texs[i];
                if (t != null && t.name == "TexturesCom_DamagedRubber_0.5x0.5_512_normal") return _smoothNormal = t;
            }
            var m = FindSource("darkmetal3Old", "DamagedRubber");
            if (m != null && m.HasProperty("_BumpMap")) return _smoothNormal = m.GetTexture("_BumpMap");
            return null;
        }

        /// A cached tinted clone of a game material, with every map it has still on.
        static Material Role(string key, string matName, string texHint, Color? tint, float? metal, float? gloss)
        {
            if (Cache.TryGetValue(key, out var have) && have != null) return have;
            var src = FindSource(matName, texHint);
            Material m;
            if (src != null)
            {
                m = new Material(src);   // keeps the shader, all textures/maps and the original keywords
                Sources[key] = src.name;
                if (tint.HasValue && m.HasProperty("_Color")) m.color = tint.Value;
                if (metal.HasValue && m.HasProperty("_Metallic")) m.SetFloat("_Metallic", metal.Value);
                if (gloss.HasValue && m.HasProperty("_Glossiness")) m.SetFloat("_Glossiness", gloss.Value);
            }
            else
            {
                // should never happen in game; keep the part visible and report it
                m = new Material(Shader.Find("Standard"));
                Sources[key] = "MISSING " + matName;
                if (m.HasProperty("_Color")) m.color = tint ?? Color.white;
                if (metal.HasValue && m.HasProperty("_Metallic")) m.SetFloat("_Metallic", metal.Value);
                if (gloss.HasValue && m.HasProperty("_Glossiness")) m.SetFloat("_Glossiness", gloss.Value);
            }
            m.name = matName;
            Cache[key] = m;
            return m;
        }

        internal static Material FindSource(string name, string texHint)
        {
            Material loose = null;
            var all = Resources.FindObjectsOfTypeAll<Material>();
            for (int i = 0; i < all.Length; i++)
            {
                var m = all[i];
                if (m == null || m.name != name) continue;
                if (m.shader == null || !m.shader.name.StartsWith("Standard", StringComparison.Ordinal)) continue;
                if (string.IsNullOrEmpty(texHint)) return m;
                var t = m.HasProperty("_MainTex") ? m.GetTexture("_MainTex") : null;
                if (t != null && t.name.IndexOf(texHint, StringComparison.OrdinalIgnoreCase) >= 0) return m;
                if (loose == null) loose = m;
            }
            if (loose != null) return loose;
            if (itemdatabase.s != null && itemdatabase.s.items != null)
            {
                foreach (var g in itemdatabase.s.items)
                {
                    if (g == null) continue;
                    foreach (var r in g.GetComponentsInChildren<MeshRenderer>(true))
                    {
                        var mats = r.sharedMaterials;
                        for (int i = 0; i < mats.Length; i++)
                        {
                            var m = mats[i];
                            if (m == null || m.name != name) continue;
                            if (string.IsNullOrEmpty(texHint)) return m;
                            var t = m.HasProperty("_MainTex") ? m.GetTexture("_MainTex") : null;
                            if (t != null && t.name.IndexOf(texHint, StringComparison.OrdinalIgnoreCase) >= 0) return m;
                            if (loose == null) loose = m;
                        }
                    }
                }
            }
            if (loose != null) return loose;
            // last resort: a Standard material from the item we are modelling for (textures still kept)
            if (_fallback != null)
                foreach (var r in _fallback.GetComponentsInChildren<MeshRenderer>(true))
                    foreach (var m in r.sharedMaterials)
                        if (m != null && m.shader != null && m.shader.name.StartsWith("Standard", StringComparison.Ordinal)) return m;
            return null;
        }

        internal static Material FirstStandard(GameObject like)
        {
            if (like != null)
                foreach (var r in like.GetComponentsInChildren<MeshRenderer>(true))
                    if (r.sharedMaterial != null && r.sharedMaterial.shader != null && r.sharedMaterial.shader.name.StartsWith("Standard", StringComparison.Ordinal))
                        return r.sharedMaterial;
            return FindSource("Metal2_0New", "SteelBrushed") ?? FindSource("TireRubber", "TireCar");
        }

        internal static string Esc(string s) => (s ?? "").Replace("\\", "\\\\").Replace("\"", "\\\"");
        internal static string TexName(Material m, string prop)
        {
            if (m == null || !m.HasProperty(prop)) return null;
            var t = m.GetTexture(prop);
            return t != null ? t.name : null;
        }

        /// Evidence for `cup mats`: each role's source material and the maps it kept, plus every loaded Standard material.
        internal static string Report(out int found, out int missing)
        {
            var sb = new StringBuilder(); found = 0; missing = 0;
            sb.Append("{\"roles\":[");
            bool first = true;
            foreach (var kv in Cache)
            {
                if (!first) sb.Append(","); first = false;
                var m = kv.Value;
                bool ok = Sources.TryGetValue(kv.Key, out var src) && !(src ?? "").StartsWith("MISSING");
                if (ok) found++; else missing++;
                sb.Append("{\"role\":\"" + Esc(kv.Key) + "\",\"ok\":" + (ok ? "true" : "false") + ",\"source\":\"" + Esc(src ?? "none") + "\",\"shader\":\"" + Esc(m != null && m.shader != null ? m.shader.name : "") + "\"");
                if (m != null)
                {
                    sb.Append(",\"color\":" + (m.HasProperty("_Color") ? "[" + m.color.r.ToString("R", CultureInfo.InvariantCulture) + "," + m.color.g.ToString("R", CultureInfo.InvariantCulture) + "," + m.color.b.ToString("R", CultureInfo.InvariantCulture) + "]" : "null"));
                    sb.Append(",\"metallic\":" + (m.HasProperty("_Metallic") ? m.GetFloat("_Metallic").ToString("R", CultureInfo.InvariantCulture) : "null"));
                    sb.Append(",\"gloss\":" + (m.HasProperty("_Glossiness") ? m.GetFloat("_Glossiness").ToString("R", CultureInfo.InvariantCulture) : "null"));
                    sb.Append(",\"maps\":{");
                    string[] props = { "_MainTex", "_BumpMap", "_MetallicGlossMap", "_SpecGlossMap", "_OcclusionMap", "_DetailAlbedoMap", "_DetailNormalMap", "_ParallaxMap" };
                    for (int i = 0; i < props.Length; i++)
                    {
                        if (i > 0) sb.Append(",");
                        sb.Append("\"" + props[i] + "\":\"" + Esc(TexName(m, props[i]) ?? "") + "\"");
                    }
                    sb.Append("},\"keywords\":\"" + Esc(string.Join(" ", m.shaderKeywords ?? new string[0])) + "\"");
                }
                sb.Append("}");
            }
            sb.Append("],\"found\":" + found + ",\"missing\":" + missing + ",\"smoothRubberNormal\":\"" + Esc(SmoothRubberNormal() != null ? SmoothRubberNormal().name : "") + "\"}");
            return sb.ToString();
        }
    }
}
