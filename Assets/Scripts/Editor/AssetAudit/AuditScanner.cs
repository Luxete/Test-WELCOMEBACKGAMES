using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using UnityEditor;
using UnityEngine;
using UnityEngine.Experimental.Rendering;
using UnityEngine.Profiling;
using UnityEngine.Rendering;
using Debug = UnityEngine.Debug;

namespace WBG.AssetAudit
{
    /// <summary>
    /// Collects the data for a hierarchy / prefab / scene, computes the headline numbers,
    /// then runs every <see cref="IAuditRule"/>. Editor-only: nothing here ships in a build.
    /// </summary>
    public static class AuditScanner
    {
        public static List<IAuditRule> CreateDefaultRules() => new List<IAuditRule>
        {
            new IntegrityRule(),
            new LodRule(),
            new ShadowCasterRule(),
            new DuplicateMaterialRule(),
            new InstancingRule(),
            new TextureRule(),
            new ColliderRule(),
        };

        public static AuditReport Scan(IEnumerable<GameObject> roots, AuditSettings settings, string label,
            IEnumerable<IAuditRule> rules = null, Action<string, float> progress = null)
        {
            var sw = Stopwatch.StartNew();
            AuditUtil.ResetCaches();

            var ctx = new AuditContext
            {
                Settings = settings ?? new AuditSettings(),
                Report = new AuditReport { ScopeLabel = label },
                Progress = progress,
            };

            progress?.Invoke("Collecting objects", 0f);
            Collect(roots, ctx);
            ComputeStats(ctx);
            BuildTextures(ctx);
            RunRules(ctx, rules ?? CreateDefaultRules());
            Finish(ctx, sw);
            return ctx.Report;
        }

        /// <summary>Audit a single texture asset (used by the import postprocessor).</summary>
        public static AuditReport ScanTexture(Texture texture, AuditSettings settings)
        {
            var sw = Stopwatch.StartNew();
            var ctx = new AuditContext
            {
                Settings = settings ?? new AuditSettings(),
                Report = new AuditReport { ScopeLabel = texture != null ? texture.name : "texture" },
            };
            if (texture != null)
            {
                var entry = BuildTextureEntry(texture);
                ctx.Report.Textures.Add(entry);
                ctx.Report.Stats.UniqueTextures = 1;
                ctx.Report.Stats.TextureMemoryBytes = entry.MemoryBytes;
                RunRules(ctx, new IAuditRule[] { new TextureRule() });
            }
            Finish(ctx, sw);
            return ctx.Report;
        }

        // ------------------------------------------------------------------ collection

        static void Collect(IEnumerable<GameObject> roots, AuditContext ctx)
        {
            var distinct = roots.Where(r => r != null).Distinct().ToList();
            var set = new HashSet<GameObject>(distinct);
            var seen = new HashSet<GameObject>();

            foreach (var root in distinct)
            {
                if (HasAncestorIn(root, set)) continue; // avoid counting a child twice
                foreach (var t in root.GetComponentsInChildren<Transform>(true))
                    if (seen.Add(t.gameObject)) ctx.Objects.Add(t.gameObject);
            }

            foreach (var go in ctx.Objects)
            {
                var r = go.GetComponent<Renderer>();
                if (r != null) ctx.Renderers.Add(r);

                foreach (var c in go.GetComponents<Collider>())
                    if (c != null) ctx.Colliders.Add(c);

                var lg = go.GetComponent<LODGroup>();
                if (lg != null) ctx.LodGroups.Add(lg);
            }
        }

        static bool HasAncestorIn(GameObject go, HashSet<GameObject> set)
        {
            for (var p = go.transform.parent; p != null; p = p.parent)
                if (set.Contains(p.gameObject)) return true;
            return false;
        }

        static void ComputeStats(AuditContext ctx)
        {
            var st = ctx.Report.Stats;
            st.GameObjects = ctx.Objects.Count;
            st.Renderers = ctx.Renderers.Count;
            st.Colliders = ctx.Colliders.Count;
            st.LodGroups = ctx.LodGroups.Count;

            // LOD membership: lower = in LOD1+ only (not in LOD0).
            var lod0 = new HashSet<Renderer>();
            foreach (var lg in ctx.LodGroups)
            {
                var lods = lg.GetLODs();
                for (int i = 0; i < lods.Length; i++)
                {
                    var rs = lods[i].renderers;
                    if (rs == null) continue;
                    foreach (var r in rs)
                    {
                        if (r == null) continue;
                        ctx.LodRenderers.Add(r);
                        if (i == 0) lod0.Add(r); else ctx.LowerLodRenderers.Add(r);
                    }
                }
            }
            ctx.LowerLodRenderers.ExceptWith(lod0);

            var meshes = new HashSet<Mesh>();
            foreach (var r in ctx.Renderers)
            {
                if (r is SkinnedMeshRenderer) st.SkinnedRenderers++;
                if (r.shadowCastingMode != ShadowCastingMode.Off) st.ShadowCasters++;

                var mats = r.sharedMaterials;
                st.MaterialSlots += mats.Length;
                foreach (var m in mats)
                    if (m != null) ctx.Materials.Add(m);

                var mesh = AuditUtil.GetMesh(r);
                if (mesh == null) continue;
                meshes.Add(mesh);
                int tris = AuditUtil.TriangleCount(mesh);
                st.Vertices += mesh.vertexCount;
                st.Triangles += tris;
                if (!ctx.LowerLodRenderers.Contains(r))
                {
                    st.VerticesLod0 += mesh.vertexCount;
                    st.TrianglesLod0 += tris;
                }
            }
            st.UniqueMeshes = meshes.Count;
            st.UniqueMaterials = ctx.Materials.Count;
        }

        // ------------------------------------------------------------------ textures

        static void BuildTextures(AuditContext ctx)
        {
            var map = new Dictionary<Texture, TextureEntry>();
            foreach (var mat in ctx.Materials)
            {
                if (mat == null || mat.shader == null) continue;
                string[] names;
                try { names = mat.GetTexturePropertyNames(); }
                catch (Exception) { continue; }

                var usedHere = new HashSet<Texture>();
                foreach (var prop in names)
                {
                    var tex = mat.GetTexture(prop);
                    if (tex == null || tex is RenderTexture) continue;
                    if (!usedHere.Add(tex)) continue;
                    if (!map.TryGetValue(tex, out var entry))
                    {
                        entry = BuildTextureEntry(tex);
                        map[tex] = entry;
                    }
                    entry.UsedByMaterials++;
                }
            }

            ctx.Report.Textures.AddRange(map.Values.OrderByDescending(e => e.MemoryBytes));
            ctx.Report.Stats.UniqueTextures = map.Count;
            ctx.Report.Stats.TextureMemoryBytes = map.Values.Sum(e => e.MemoryBytes);
        }

        public static TextureEntry BuildTextureEntry(Texture tex)
        {
            var format = tex.graphicsFormat;
            return new TextureEntry
            {
                Texture = tex,
                Name = tex.name,
                Path = AssetDatabase.GetAssetPath(tex),
                Width = tex.width,
                Height = tex.height,
                Format = format.ToString(),
                MemoryBytes = Profiler.GetRuntimeMemorySizeLong(tex),
                HasMipmaps = tex.mipmapCount > 1,
                Readable = tex.isReadable,
                Compressed = GraphicsFormatUtility.IsCompressedFormat(format),
                IsTexture2D = tex is Texture2D,
            };
        }

        // ------------------------------------------------------------------ rules

        static void RunRules(AuditContext ctx, IEnumerable<IAuditRule> rules)
        {
            foreach (var rule in rules)
            {
                try
                {
                    ctx.Progress?.Invoke(rule.DisplayName, 0f);
                    rule.Run(ctx);
                }
                catch (Exception e)
                {
                    // One broken rule must never take the whole audit down.
                    Debug.LogException(e);
                    ctx.Add(AuditSeverity.Error, AuditCategory.Integrity, rule.Id,
                        $"Rule '{rule.DisplayName}' failed: {e.Message}",
                        "See the Console for the stack trace.", (UnityEngine.Object)null);
                }
            }
        }

        static void Finish(AuditContext ctx, Stopwatch sw)
        {
            var report = ctx.Report;
            report.Issues = report.Issues
                .OrderByDescending(i => (int)i.Severity)
                .ThenBy(i => (int)i.Category)
                .ToList();

            var pipeline = GraphicsSettings.currentRenderPipeline;
            report.PipelineName = pipeline != null ? pipeline.name : "Built-in";
            report.SrpBatcherEnabled = pipeline != null && GraphicsSettings.useScriptableRenderPipelineBatching;
            report.DurationMs = sw.Elapsed.TotalMilliseconds;
        }
    }
}
