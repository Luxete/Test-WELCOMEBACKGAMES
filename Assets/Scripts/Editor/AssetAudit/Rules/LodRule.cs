using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace WBG.AssetAudit
{
    /// <summary>Heavy meshes without LODs, and LOD groups that are broken or do not actually reduce cost.</summary>
    public sealed class LodRule : IAuditRule
    {
        public string Id => "lod";
        public string DisplayName => "LOD coverage";

        public void Run(AuditContext ctx)
        {
            MissingLods(ctx);
            LodGroupQuality(ctx);
        }

        void MissingLods(AuditContext ctx)
        {
            var heavy = new Dictionary<Mesh, List<Renderer>>();
            foreach (var r in ctx.Renderers)
            {
                if (r == null || ctx.LodRenderers.Contains(r)) continue;
                var mesh = AuditUtil.GetMesh(r);
                if (mesh == null) continue;
                if (AuditUtil.TriangleCount(mesh) < ctx.Settings.lodTriangleThreshold) continue;

                if (!heavy.TryGetValue(mesh, out var list))
                    heavy[mesh] = list = new List<Renderer>();
                list.Add(r);
            }

            foreach (var kv in heavy)
            {
                int tris = AuditUtil.TriangleCount(kv.Key);
                ctx.Add(AuditSeverity.Warning, AuditCategory.Lod, Id,
                    $"No LOD for mesh '{kv.Key.name}' ({tris:N0} tris) on {kv.Value.Count} renderer(s)",
                    $"Add a LOD Group with at least one lighter level (target < {tris / 2:N0} tris) and a culled level.",
                    kv.Value.Select(r => r.gameObject));
            }
        }

        void LodGroupQuality(AuditContext ctx)
        {
            foreach (var lg in ctx.LodGroups)
            {
                if (lg == null) continue;
                var lods = lg.GetLODs();

                if (lods.Length < 2)
                {
                    ctx.Add(AuditSeverity.Warning, AuditCategory.Lod, Id,
                        $"LOD Group on '{lg.name}' has only {lods.Length} level(s)",
                        "A single-level LOD Group only adds culling. Add lighter levels.", lg.gameObject);
                }

                int previous = -1;
                for (int i = 0; i < lods.Length; i++)
                {
                    var rs = lods[i].renderers ?? new Renderer[0];
                    int nulls = 0;
                    int tris = 0;
                    foreach (var r in rs)
                    {
                        if (r == null) { nulls++; continue; }
                        tris += AuditUtil.TriangleCount(AuditUtil.GetMesh(r));
                    }

                    if (nulls > 0)
                        ctx.Add(AuditSeverity.Error, AuditCategory.Lod, Id,
                            $"LOD{i} of '{lg.name}' has {nulls} missing renderer reference(s)",
                            "Re-assign the renderers in the LOD Group inspector.", lg.gameObject);

                    if (rs.Length == 0 && i < lods.Length - 1)
                        ctx.Add(AuditSeverity.Warning, AuditCategory.Lod, Id,
                            $"LOD{i} of '{lg.name}' has no renderer",
                            "An empty level in the middle makes the object pop out of existence. Fill it or remove it.",
                            lg.gameObject);

                    if (previous > 0 && tris > 0 && tris >= previous * 0.9f)
                        ctx.Add(AuditSeverity.Warning, AuditCategory.Lod, Id,
                            $"LOD{i} of '{lg.name}' ({tris:N0} tris) is not lighter than LOD{i - 1} ({previous:N0} tris)",
                            "Inefficient LOD: reduce the triangle count by at least ~40% per level.",
                            lg.gameObject);

                    if (tris > 0) previous = tris;
                }
            }
        }
    }
}
