using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;

namespace WBG.AssetAudit
{
    /// <summary>
    /// Result of the <see cref="AssetAuditPostprocessor"/>: the issues found at import time (with the fix that can
    /// correct each of them), the list of every audited asset, and which proposals the developer already saw.
    /// Stored in Library/ (never versioned, rebuilt on demand) so it survives domain reloads.
    /// </summary>
    [FilePath("Library/WBG_AssetAuditImports.asset", FilePathAttribute.Location.ProjectFolder)]
    public sealed class AssetAuditStore : ScriptableSingleton<AssetAuditStore>
    {
        const string AutoKey = "WBG.AssetAudit.AutoAuditImports";
        const string PopupKey = "WBG.AssetAudit.AutoFixPopup";

        [Serializable]
        public sealed class Entry
        {
            public string assetPath;
            public int severity;
            public int category;
            public string message;
            public string hint;

            // Optional automatic correction (validated by the developer in the fix popup).
            public string fixId;
            public string fixArg;
            public List<string> fixTargetIds = new List<string>();

            /// <summary>Stable identity of the problem, used to remember what was already shown.</summary>
            public string Key => assetPath + "|" + fixId + "|" + fixArg + "|" + message;
        }

        [SerializeField] List<Entry> _entries = new List<Entry>();
        [SerializeField] List<string> _audited = new List<string>();
        [SerializeField] List<string> _acknowledged = new List<string>();
        [SerializeField] string _lastAuditedPath;
        [SerializeField] string _lastAuditedTime;

        public IReadOnlyList<Entry> Entries => _entries;

        /// <summary>Every asset audited so far, with or without issues.</summary>
        public IReadOnlyList<string> Audited => _audited;

        public string LastAuditedPath => _lastAuditedPath;
        public string LastAuditedTime => _lastAuditedTime;

        /// <summary>Raised after the store changed (UI listens to refresh itself).</summary>
        public static event Action Changed;

        public static bool AutoAudit
        {
            get => EditorPrefs.GetBool(AutoKey, true);
            set => EditorPrefs.SetBool(AutoKey, value);
        }

        /// <summary>Open the fix popup after an import that found something fixable.</summary>
        public static bool AutoPopup
        {
            get => EditorPrefs.GetBool(PopupKey, true);
            set => EditorPrefs.SetBool(PopupKey, value);
        }

        public void SetIssues(string assetPath, IEnumerable<AuditIssue> issues)
        {
            _entries.RemoveAll(e => e.assetPath == assetPath);
            foreach (var i in issues)
            {
                var entry = new Entry
                {
                    assetPath = assetPath,
                    severity = (int)i.Severity,
                    category = (int)i.Category,
                    message = i.Message,
                    hint = i.Hint,
                    fixId = i.FixId,
                    fixArg = i.FixArg,
                };

                if (!string.IsNullOrEmpty(i.FixId))
                {
                    var source = i.FixTargets.Count > 0 ? i.FixTargets : i.Targets;
                    foreach (var t in source)
                    {
                        if (t == null || !EditorUtility.IsPersistent(t)) continue;
                        entry.fixTargetIds.Add(GlobalObjectId.GetGlobalObjectIdSlow(t).ToString());
                    }
                }
                _entries.Add(entry);
            }

            // A problem that disappeared is forgotten: if it comes back, the developer is told again.
            var alive = new HashSet<string>(_entries.Where(e => e.assetPath == assetPath).Select(e => e.Key));
            string prefix = assetPath + "|";
            _acknowledged.RemoveAll(k => k.StartsWith(prefix, StringComparison.Ordinal) && !alive.Contains(k));

            if (!_audited.Contains(assetPath)) _audited.Add(assetPath);
            _lastAuditedPath = assetPath;
            _lastAuditedTime = DateTime.Now.ToString("HH:mm:ss");
        }

        public void Remove(string assetPath)
        {
            _entries.RemoveAll(e => e.assetPath == assetPath);
            _audited.Remove(assetPath);
            string prefix = assetPath + "|";
            _acknowledged.RemoveAll(k => k.StartsWith(prefix, StringComparison.Ordinal));
        }

        public bool IsAcknowledged(string key) => _acknowledged.Contains(key);

        public void Acknowledge(IEnumerable<string> keys)
        {
            foreach (var k in keys)
                if (!_acknowledged.Contains(k)) _acknowledged.Add(k);
            Save(true);
        }

        public void AcknowledgeAssets(IEnumerable<string> assetPaths)
        {
            var set = new HashSet<string>(assetPaths);
            Acknowledge(_entries.Where(e => set.Contains(e.assetPath)).Select(e => e.Key).ToList());
        }

        public void Clear()
        {
            _entries.Clear();
            _audited.Clear();
            _acknowledged.Clear();
            _lastAuditedPath = null;
            _lastAuditedTime = null;
            Commit();
        }

        public void Commit()
        {
            Save(true);
            Changed?.Invoke();
        }
    }
}
