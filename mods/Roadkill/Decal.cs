using System.Collections.Generic;
using UnityEngine;

namespace Roadkill
{
    /// A road stain as a small mesh lying on the ground, instead of a projector. A projector draws every renderer it
    /// touches again, whole: for a stain that is the road's and the terrain's chunk meshes, once per stain (48 stains
    /// cost ~0.6 ms). A stain never moves, so a grid of points dropped onto the ground and drawn with the game's
    /// Multiply particle shader (Blend DstColor Zero: the same multiply as the projector) costs next to nothing.
    /// The texture is the projector's, baked (Shade): what it multiplies by on the ground is the same.
    internal static class Decal
    {
        internal static bool Enabled = true;     // off: projectors (for an A/B); also when the shader is missing
        internal const int Grid = 7;             // points per side
        internal const float Lift = 0.03f;       // above the ground, along its normal
        private static Shader _shader;
        private static bool _looked;
        private static readonly Dictionary<Texture, Material> Mats = new Dictionary<Texture, Material>();
        internal static long Made, Missed;

        internal static bool Usable => Enabled && Shader != null;

        private static Shader Shader
        {
            get
            {
                if (_looked) return _shader;
                _looked = true;
                foreach (var n in new[] { "Legacy Shaders/Particles/Multiply", "Particles/Multiply", "Mobile/Particles/Multiply" })
                {
                    _shader = UnityEngine.Shader.Find(n);
                    if (_shader != null) break;
                }
                if (_shader == null)
                    foreach (var sh in Resources.FindObjectsOfTypeAll<Shader>())
                        if (sh != null && sh.name.EndsWith("Particles/Multiply")) { _shader = sh; break; }
                Plugin.Log.LogInfo(_shader != null ? "roadkill: road stains drawn as ground meshes (" + _shader.name + ")" : "roadkill: no Multiply particle shader, road stains drawn by projectors");
                return _shader;
            }
        }

        /// The stain's mesh under `parent` (which Place keeps over the spot): `halfLong` along `heading`, `halfShort`
        /// across; only on the ground in `mask`. False if too little ground was under it (left to a projector).
        internal static bool Make(GameObject parent, Vector3 center, Vector3 heading, float halfLong, float halfShort, int mask, int layer, Material projectorMat)
        {
            var tex = projectorMat != null && projectorMat.HasProperty("_ShadowTex") ? projectorMat.GetTexture("_ShadowTex") : null;
            if (tex == null || Shader == null) return false;
            if (!Mats.TryGetValue(tex, out var mat) || mat == null)
            {
                mat = new Material(Shader) { name = "roadkillstain", mainTexture = tex, renderQueue = 2460 };   // after the ground, before see-through things
                if (mat.HasProperty("_TintColor")) mat.SetColor("_TintColor", Color.white);
                Mats[tex] = mat;
            }
            heading.y = 0f; heading = heading.sqrMagnitude > 1e-4f ? heading.normalized : Vector3.forward;
            var across = Vector3.Cross(Vector3.up, heading);
            var t = parent.transform;
            var verts = new Vector3[Grid * Grid]; var uvs = new Vector2[Grid * Grid]; var cols = new Color[Grid * Grid];
            int ground = 0;
            for (int j = 0; j < Grid; j++)
                for (int i = 0; i < Grid; i++)
                {
                    float u = i / (Grid - 1f), v = j / (Grid - 1f);
                    var p = center + across * ((u - 0.5f) * 2f * halfShort) + heading * ((v - 0.5f) * 2f * halfLong);
                    Vector3 at;
                    if (Physics.Raycast(p + Vector3.up * 1.2f, Vector3.down, out var h, 2.6f, mask, QueryTriggerInteraction.Ignore)) { at = h.point + h.normal * Lift; ground++; }
                    else at = new Vector3(p.x, center.y + Lift, p.z);
                    int k = j * Grid + i;
                    verts[k] = t.InverseTransformPoint(at);
                    uvs[k] = new Vector2(u, v);
                    cols[k] = Color.white;
                }
            if (ground < Grid * Grid / 2) { Missed++; return false; }
            var tris = new int[(Grid - 1) * (Grid - 1) * 6];
            int n = 0;
            for (int j = 0; j < Grid - 1; j++)
                for (int i = 0; i < Grid - 1; i++)
                {
                    int a = j * Grid + i, b = a + 1, c = a + Grid, d = c + 1;
                    tris[n++] = a; tris[n++] = c; tris[n++] = b;
                    tris[n++] = b; tris[n++] = c; tris[n++] = d;
                }
            var mesh = new Mesh { name = "roadkillstain", vertices = verts, uv = uvs, colors = cols, triangles = tris };
            mesh.RecalculateBounds();
            var go = new GameObject("Decal") { layer = layer };
            go.transform.SetParent(t, false);
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            var r = go.AddComponent<MeshRenderer>();
            r.sharedMaterial = mat;
            r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            r.receiveShadows = false;
            r.lightProbeUsage = UnityEngine.Rendering.LightProbeUsage.Off;
            r.reflectionProbeUsage = UnityEngine.Rendering.ReflectionProbeUsage.Off;
            go.AddComponent<Owned>().Mesh = mesh;
            Made++;
            return true;
        }

        /// The mesh goes with its stain.
        private sealed class Owned : MonoBehaviour
        {
            public Mesh Mesh;
            private void OnDestroy() { if (Mesh != null) Destroy(Mesh); }
        }
    }
}
