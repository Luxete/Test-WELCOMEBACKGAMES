using System;
using UnityEditor;
using UnityEngine;

namespace WBG.AssetAudit
{
    /// <summary>
    /// Thresholds used by the audit rules. Persisted per-user in EditorPrefs so that
    /// the artist can tune them from the window without touching code.
    /// </summary>
    [Serializable]
    public sealed class AuditSettings
    {
        const string Key = "WBG.AssetAudit.Settings.v1";

        [Tooltip("A mesh above this triangle count should have LODs.")]
        public int lodTriangleThreshold = 1500;

        [Tooltip("A shadow caster above this triangle count is considered expensive.")]
        public int expensiveShadowTriangles = 5000;

        [Tooltip("Objects whose largest dimension (metres) is below this are 'tiny'.")]
        public float tinyObjectSize = 0.25f;

        [Tooltip("Minimum number of renderers sharing mesh + material to suggest GPU instancing.")]
        public int instancingMinCount = 2;

        [Tooltip("Largest allowed texture dimension (pixels).")]
        public int maxTextureSize = 2048;

        [Tooltip("A single texture above this memory (MB) is flagged.")]
        public float textureMemoryWarnMB = 8f;

        [Tooltip("A non-convex MeshCollider above this triangle count is flagged as expensive.")]
        public int meshColliderTriangleWarn = 500;

        [Tooltip("More colliders than this on one GameObject is flagged.")]
        public int maxCollidersPerObject = 3;

        public static AuditSettings Load()
        {
            var json = EditorPrefs.GetString(Key, string.Empty);
            if (!string.IsNullOrEmpty(json))
            {
                try
                {
                    var s = JsonUtility.FromJson<AuditSettings>(json);
                    if (s != null) return s;
                }
                catch (Exception)
                {
                    // corrupted prefs: fall back to defaults
                }
            }
            return new AuditSettings();
        }

        public void Save() => EditorPrefs.SetString(Key, JsonUtility.ToJson(this));
    }
}
