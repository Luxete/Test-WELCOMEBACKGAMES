using System;
using System.Collections.Generic;
using UnityEngine;

namespace WBG.AssetAudit
{
    public enum AuditSeverity { Info = 0, Warning = 1, Error = 2 }

    public enum AuditCategory { Integrity, Lod, Shadows, Materials, Instancing, Textures, Colliders }

    /// <summary>One actionable finding. Targets are what the "Select" button will select/ping.</summary>
    public sealed class AuditIssue
    {
        public AuditSeverity Severity;
        public AuditCategory Category;
        public string RuleId;
        public string Message;
        public string Hint;
        public List<UnityEngine.Object> Targets = new List<UnityEngine.Object>();

        /// <summary>Id of the IAuditFix able to correct this issue (null = no automatic fix).</summary>
        public string FixId;
        public string FixArg;
        /// <summary>What the fix works on. Empty = the issue targets.</summary>
        public List<UnityEngine.Object> FixTargets = new List<UnityEngine.Object>();
    }

    public sealed class TextureEntry
    {
        public Texture Texture;
        public string Name;
        public string Path;
        public int Width;
        public int Height;
        public string Format;
        public long MemoryBytes;
        public bool HasMipmaps;
        public bool Readable;
        public bool Compressed;
        public bool IsTexture2D;
        public int UsedByMaterials;
    }

    public sealed class AuditStats
    {
        public int GameObjects;
        public int Renderers;
        public int SkinnedRenderers;
        public int LodGroups;
        public int Colliders;
        public int UniqueMeshes;
        public int UniqueMaterials;
        public int MaterialSlots;
        public int ShadowCasters;
        public long Vertices;           // all renderers, all LOD levels
        public long Triangles;          // all renderers, all LOD levels
        public long VerticesLod0;       // excludes renderers that only live in LOD1+
        public long TrianglesLod0;
        public int UniqueTextures;
        public long TextureMemoryBytes; // estimated from Profiler.GetRuntimeMemorySizeLong
    }

    public sealed class AuditReport
    {
        public string ScopeLabel;
        public double DurationMs;
        public string PipelineName;
        public bool SrpBatcherEnabled;
        public AuditStats Stats = new AuditStats();
        public List<AuditIssue> Issues = new List<AuditIssue>();
        public List<TextureEntry> Textures = new List<TextureEntry>();
    }

    /// <summary>A reusable validation rule. Add a new class implementing this to extend the audit.</summary>
    public interface IAuditRule
    {
        string Id { get; }
        string DisplayName { get; }
        void Run(AuditContext ctx);
    }

    /// <summary>Everything a rule needs: the collected scene data and a way to report issues.</summary>
    public sealed class AuditContext
    {
        public AuditSettings Settings;
        public AuditReport Report;
        public Action<string, float> Progress;

        public readonly List<GameObject> Objects = new List<GameObject>();
        public readonly List<Renderer> Renderers = new List<Renderer>();
        public readonly List<Collider> Colliders = new List<Collider>();
        public readonly List<LODGroup> LodGroups = new List<LODGroup>();
        public readonly HashSet<Material> Materials = new HashSet<Material>();

        /// <summary>Renderers referenced by any LOD level of a LODGroup in scope.</summary>
        public readonly HashSet<Renderer> LodRenderers = new HashSet<Renderer>();

        /// <summary>Renderers that only exist in LOD1 and above (never in LOD0).</summary>
        public readonly HashSet<Renderer> LowerLodRenderers = new HashSet<Renderer>();

        public AuditIssue Add(AuditSeverity severity, AuditCategory category, string ruleId,
            string message, string hint, IEnumerable<UnityEngine.Object> targets)
        {
            var issue = new AuditIssue
            {
                Severity = severity,
                Category = category,
                RuleId = ruleId,
                Message = message,
                Hint = hint,
            };
            if (targets != null)
            {
                foreach (var t in targets)
                    if (t != null) issue.Targets.Add(t);
            }
            Report.Issues.Add(issue);
            return issue;
        }

        public AuditIssue Add(AuditSeverity severity, AuditCategory category, string ruleId,
            string message, string hint, UnityEngine.Object target)
        {
            return Add(severity, category, ruleId, message, hint,
                target != null ? new[] { target } : null);
        }
    }
}
