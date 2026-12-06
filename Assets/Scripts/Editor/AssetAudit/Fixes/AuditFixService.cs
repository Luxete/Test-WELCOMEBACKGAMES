using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;

namespace WBG.AssetAudit
{
    /// <summary>One issue stored by the postprocessor, paired with the fix that can correct it.</summary>
    public sealed class FixProposal
    {
        public AssetAuditStore.Entry Entry;
        public IAuditFix Fix;
        public FixContext Context;
        public FixPlan Plan;

        public string Key => Entry.Key;
        public string AssetPath => Entry.assetPath;
    }

    public sealed class FixBatchResult
    {
        public int Applied;
        public int Failed;
        public readonly List<string> Lines = new List<string>();
    }

    /// <summary>
    /// Builds fix proposals from the AssetAuditStore and applies the ones the developer validated.
    /// Nothing is ever applied without an explicit call from the popup.
    /// </summary>
    public static class AuditFixService
    {
        sealed class AppliedBatch
        {
            public readonly List<Action> Reverts = new List<Action>();
            public readonly HashSet<string> Assets = new HashSet<string>();
        }

        // In-memory journal of the last batches (lost on domain reload, by design).
        static readonly List<AppliedBatch> s_History = new List<AppliedBatch>();
        const int MaxHistory = 5;

        public static bool CanUndo => s_History.Count > 0;

        // ------------------------------------------------------------------ proposals

        public static List<FixProposal> BuildProposals(bool includeAcknowledged)
        {
            var store = AssetAuditStore.instance;
            var settings = AuditSettings.Load();
            var list = new List<FixProposal>();

            foreach (var e in store.Entries)
            {
                if (string.IsNullOrEmpty(e.fixId)) continue;
                if (!includeAcknowledged && store.IsAcknowledged(e.Key)) continue;

                var fix = AuditFixRegistry.Get(e.fixId);
                if (fix == null) continue;

                var ctx = new FixContext { AssetPath = e.assetPath, Arg = e.fixArg, Settings = settings };
                foreach (var id in e.fixTargetIds)
                {
                    var o = Resolve(id);
                    if (o != null) ctx.Targets.Add(o);
                }

                FixPlan plan;
                try { plan = fix.Plan(ctx); }
                catch (Exception ex) { plan = FixPlan.No("Could not be evaluated: " + ex.Message); }

                list.Add(new FixProposal { Entry = e, Fix = fix, Context = ctx, Plan = plan });
            }
            return list;
        }

        static UnityEngine.Object Resolve(string id)
        {
            if (string.IsNullOrEmpty(id) || !GlobalObjectId.TryParse(id, out var gid)) return null;
            return GlobalObjectId.GlobalObjectIdentifierToObjectSlow(gid);
        }

        // ------------------------------------------------------------------ apply / undo

        public static FixBatchResult Apply(IList<FixProposal> chosen)
        {
            var result = new FixBatchResult();
            if (chosen == null || chosen.Count == 0) return result;

            Undo.IncrementCurrentGroup();
            Undo.SetCurrentGroupName("Asset Audit fixes");
            int undoGroup = Undo.GetCurrentGroup();

            var batch = new AppliedBatch();
            AssetDatabase.StartAssetEditing();
            try
            {
                foreach (var p in chosen)
                {
                    batch.Assets.Add(p.AssetPath);
                    try
                    {
                        var r = p.Fix.Apply(p.Context);
                        if (r.Success)
                        {
                            result.Applied++;
                            if (r.Revert != null) batch.Reverts.Add(r.Revert);
                        }
                        else
                        {
                            result.Failed++;
                        }
                        result.Lines.Add($"{(r.Success ? "OK" : "FAILED")}: {p.Fix.Title} ({p.AssetPath}) - {r.Message}");
                    }
                    catch (Exception ex)
                    {
                        Debug.LogException(ex);
                        result.Failed++;
                        result.Lines.Add($"FAILED: {p.Fix.Title} ({p.AssetPath}) - {ex.Message}");
                    }
                }
            }
            finally
            {
                AssetDatabase.StopAssetEditing();
            }

            Undo.CollapseUndoOperations(undoGroup);
            AssetDatabase.SaveAssets();

            if (batch.Reverts.Count > 0)
            {
                s_History.Add(batch);
                if (s_History.Count > MaxHistory) s_History.RemoveAt(0);
            }

            Reaudit(batch.Assets, true);
            return result;
        }

        /// <summary>Reverts the last applied batch, in reverse order.</summary>
        public static string UndoLast()
        {
            if (!CanUndo) return "Nothing to undo.";

            var batch = s_History[s_History.Count - 1];
            s_History.RemoveAt(s_History.Count - 1);

            int failed = 0;
            AssetDatabase.StartAssetEditing();
            try
            {
                for (int i = batch.Reverts.Count - 1; i >= 0; i--)
                {
                    try { batch.Reverts[i](); }
                    catch (Exception ex) { failed++; Debug.LogException(ex); }
                }
            }
            finally
            {
                AssetDatabase.StopAssetEditing();
            }
            AssetDatabase.SaveAssets();

            Reaudit(batch.Assets, false); // corrected issues come back, so the dev sees them again
            return failed == 0
                ? $"Reverted {batch.Reverts.Count} change(s)."
                : $"Reverted with {failed} error(s), see the Console.";
        }

        /// <summary>Re-audit the touched assets, and do not nag the developer again about what remains.</summary>
        static void Reaudit(IEnumerable<string> paths, bool acknowledgeRemaining)
        {
            var list = paths.ToList();
            AssetAuditPostprocessor.AuditPaths(list);
            if (acknowledgeRemaining) AssetAuditStore.instance.AcknowledgeAssets(list);
        }

        // ------------------------------------------------------------------ acknowledgement

        /// <summary>Mark proposals as seen: they stay listed under "Review fixes" but never pop up again.</summary>
        public static void Acknowledge(IEnumerable<FixProposal> proposals)
        {
            AssetAuditStore.instance.Acknowledge(proposals.Select(p => p.Key));
        }
    }
}
