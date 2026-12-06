using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;

namespace WBG.AssetAudit
{
    /// <summary>
    /// GPU instancing eligibility. In URP the SRP Batcher already batches compatible shaders, so instancing only
    /// matters when the shader is not SRP-compatible or when renderers use a MaterialPropertyBlock (which opts
    /// the renderer out of the SRP Batcher).
    /// </summary>
    public sealed class InstancingRule : IAuditRule
    {
        public string Id => "instancing";
        public string DisplayName => "GPU instancing";

        public void Run(AuditContext ctx)
        {
            var s = ctx.Settings;
            bool srpOn = GraphicsSettings.currentRenderPipeline != null
                         && GraphicsSettings.useScriptableRenderPipelineBatching;

            var groups = new Dictionary<(Mesh, Material), List<Renderer>>();
            var skinnedWithInstancing = new List<UnityEngine.Object>();
            var maxShare = new Dictionary<Material, int>();

            foreach (var r in ctx.Renderers)
            {
                if (r == null) continue;

                if (r is SkinnedMeshRenderer)
                {
                    if (r.sharedMaterials.Any(m => m != null && m.enableInstancing))
                        skinnedWithInstancing.Add(r.gameObject);
                    continue;
                }
                if (!(r is MeshRenderer)) continue;

                var mesh = AuditUtil.GetMesh(r);
                if (mesh == null) continue;

                foreach (var mat in r.sharedMaterials)
                {
                    if (mat == null) continue;
                    var key = (mesh, mat);
                    if (!groups.TryGetValue(key, out var list))
                        groups[key] = list = new List<Renderer>();
                    if (!list.Contains(r)) list.Add(r);
                }
            }

            foreach (var kv in groups)
            {
                var (mesh, mat) = kv.Key;
                var list = kv.Value;

                maxShare.TryGetValue(mat, out int best);
                if (list.Count > best) maxShare[mat] = list.Count;

                if (mat.enableInstancing) continue;

                // Statically batched renderers are merged at build time: instancing does not apply to them.
                var candidates = list
                    .Where(r => !GameObjectUtility.AreStaticEditorFlagsSet(r.gameObject, StaticEditorFlags.BatchingStatic))
                    .ToList();
                if (candidates.Count < s.instancingMinCount) continue;

                bool? srpCompatible = AuditUtil.IsSrpBatcherCompatible(mat.shader);
                bool anyBlock = candidates.Any(r => r.HasPropertyBlock());

                if (anyBlock)
                {
                    ctx.Add(AuditSeverity.Warning, AuditCategory.Instancing, Id,
                        $"'{mesh.name}' + '{mat.name}' x{candidates.Count}: MaterialPropertyBlock used but instancing is off",
                        "A MaterialPropertyBlock opts the renderer out of the SRP Batcher, so each one becomes its own draw. Enable GPU Instancing on the material.",
                        candidates.Select(r => r.gameObject)).WithFix("instancing.enable", null, new UnityEngine.Object[] { mat });
                    continue;
                }

                if (srpOn && srpCompatible == true) continue; // SRP Batcher already handles this group.

                string why = srpCompatible == false
                    ? "its shader is not SRP Batcher compatible"
                    : srpOn ? "SRP Batcher compatibility could not be verified" : "the SRP Batcher is disabled";
                ctx.Add(AuditSeverity.Info, AuditCategory.Instancing, Id,
                    $"GPU instancing eligible: '{mesh.name}' + '{mat.name}' x{candidates.Count} ({why})",
                    "Same mesh and same material on non-skinned, non-static renderers: tick 'Enable GPU Instancing' on the material.",
                    candidates.Select(r => r.gameObject)).WithFix("instancing.enable", null, new UnityEngine.Object[] { mat });
            }

            // Compatibility issues -------------------------------------------------
            if (skinnedWithInstancing.Count > 0)
                ctx.Add(AuditSeverity.Info, AuditCategory.Instancing, Id,
                    $"{skinnedWithInstancing.Count} skinned renderer(s) use a material with instancing enabled",
                    "Skinned meshes are never GPU-instanced. The flag has no effect there; it only adds a shader variant.",
                    skinnedWithInstancing);

            var uselessFlag = maxShare
                .Where(kv => kv.Key.enableInstancing && kv.Value < s.instancingMinCount)
                .Select(kv => (UnityEngine.Object)kv.Key)
                .ToList();
            if (uselessFlag.Count > 0)
                ctx.Add(AuditSeverity.Info, AuditCategory.Instancing, Id,
                    $"{uselessFlag.Count} material(s) have instancing enabled but nothing to instance",
                    "No two renderers share the same mesh with that material. The flag only doubles the shader variants; turn it off.",
                    uselessFlag);
        }
    }
}
