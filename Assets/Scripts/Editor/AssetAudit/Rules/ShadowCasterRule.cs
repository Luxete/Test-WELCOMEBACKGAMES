using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using UnityEngine.Rendering;

namespace WBG.AssetAudit
{
    /// <summary>Shadow casters that cost more than they bring: tiny props, heavy meshes, transparent objects.</summary>
    public sealed class ShadowCasterRule : IAuditRule
    {
        public string Id => "shadows";
        public string DisplayName => "Shadow casters";

        public void Run(AuditContext ctx)
        {
            var s = ctx.Settings;
            var tiny = new List<UnityEngine.Object>();
            var transparent = new List<UnityEngine.Object>();
            var heavy = new Dictionary<Mesh, List<Renderer>>();

            foreach (var r in ctx.Renderers)
            {
                if (r == null || r.shadowCastingMode == ShadowCastingMode.Off) continue;

                var mesh = AuditUtil.GetMesh(r);
                if (mesh != null)
                {
                    if (AuditUtil.MaxExtent(r) < s.tinyObjectSize) tiny.Add(r.gameObject);

                    if (AuditUtil.TriangleCount(mesh) >= s.expensiveShadowTriangles)
                    {
                        if (!heavy.TryGetValue(mesh, out var list))
                            heavy[mesh] = list = new List<Renderer>();
                        list.Add(r);
                    }
                }

                var mats = r.sharedMaterials;
                if (mats.Length > 0 && mats.All(m => m != null && m.renderQueue >= 3000))
                    transparent.Add(r.gameObject);
            }

            if (tiny.Count > 0)
                ctx.Add(AuditSeverity.Warning, AuditCategory.Shadows, Id,
                    $"{tiny.Count} tiny object(s) (< {s.tinyObjectSize:0.##} m) cast shadows",
                    "Set Cast Shadows = Off: the shadow is barely visible but each caster costs a shadow-pass draw.",
                    tiny).WithFix("shadow.off");

            foreach (var kv in heavy)
            {
                ctx.Add(AuditSeverity.Warning, AuditCategory.Shadows, Id,
                    $"Expensive shadow caster '{kv.Key.name}' ({AuditUtil.TriangleCount(kv.Key):N0} tris) x{kv.Value.Count}",
                    "The mesh is rendered again in every shadow cascade. Use a lighter LOD for shadows or disable shadows on it.",
                    kv.Value.Select(r => r.gameObject));
            }

            if (transparent.Count > 0)
                ctx.Add(AuditSeverity.Info, AuditCategory.Shadows, Id,
                    $"{transparent.Count} transparent object(s) cast shadows",
                    "Transparent materials rarely need to cast shadows (glass, particles, decals). Consider Cast Shadows = Off.",
                    transparent).WithFix("shadow.off");
        }
    }
}
