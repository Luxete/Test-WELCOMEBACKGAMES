using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace WBG.AssetAudit
{
    /// <summary>What a fix is allowed to work on. Built from an issue stored in the AssetAuditStore.</summary>
    public sealed class FixContext
    {
        public string AssetPath;
        public string Arg;
        public AuditSettings Settings;
        public List<UnityEngine.Object> Targets = new List<UnityEngine.Object>();
    }

    /// <summary>The preview of a fix: nothing is modified while planning.</summary>
    public sealed class FixPlan
    {
        public bool Applicable;
        public string Reason;                                   // why it cannot be applied
        public List<string> Changes = new List<string>();       // human readable "before -> after" lines

        public static FixPlan No(string reason) => new FixPlan { Applicable = false, Reason = reason };
    }

    public sealed class FixResult
    {
        public bool Success;
        public string Message;
        public Action Revert;   // restores the previous state

        public static FixResult Fail(string message) => new FixResult { Success = false, Message = message };
        public static FixResult Ok(string message, Action revert) =>
            new FixResult { Success = true, Message = message, Revert = revert };
    }

    /// <summary>
    /// An automatic correction. Every fix first describes what it would change (<see cref="Plan"/>);
    /// it only modifies something in <see cref="Apply"/>, which the developer triggers explicitly.
    /// </summary>
    public interface IAuditFix
    {
        string Id { get; }
        string Title { get; }
        string Why { get; }
        FixPlan Plan(FixContext ctx);
        FixResult Apply(FixContext ctx);
    }

    public static class AuditIssueExtensions
    {
        /// <summary>Attach a fix to an issue. If no fix targets are given, the issue targets are used.</summary>
        public static AuditIssue WithFix(this AuditIssue issue, string fixId, string arg = null,
            IEnumerable<UnityEngine.Object> fixTargets = null)
        {
            issue.FixId = fixId;
            issue.FixArg = arg;
            if (fixTargets != null)
                issue.FixTargets.AddRange(fixTargets.Where(t => t != null));
            return issue;
        }
    }

    public static class AuditFixRegistry
    {
        static Dictionary<string, IAuditFix> s_Map;

        public static IAuditFix Get(string id)
        {
            if (string.IsNullOrEmpty(id)) return null;
            if (s_Map == null)
            {
                s_Map = new Dictionary<string, IAuditFix>();
                var all = new IAuditFix[]
                {
                    new TextureMaxSizeFix(),
                    new TextureReadWriteFix(),
                    new TextureCompressionFix(),
                    new TextureMipmapsFix(),
                    new TextureNpotFix(),
                    new DisableShadowsFix(),
                    new EnableInstancingFix(),
                    new ConvexColliderFix(),
                    new MergeMaterialsFix(),
                };
                foreach (var f in all) s_Map[f.Id] = f;
            }
            s_Map.TryGetValue(id, out var fix);
            return fix;
        }
    }
}
