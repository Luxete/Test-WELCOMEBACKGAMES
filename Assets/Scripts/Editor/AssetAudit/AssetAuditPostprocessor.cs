using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;

namespace WBG.AssetAudit
{
    /// <summary>
    /// Audits prefabs, models and textures as soon as they are imported and records the problems in
    /// <see cref="AssetAuditStore"/>. Work is deferred with delayCall so the import itself stays fast.
    /// If something can be corrected automatically, the fix popup opens: the developer decides, nothing is changed alone.
    /// </summary>
    public sealed class AssetAuditPostprocessor : AssetPostprocessor
    {
        static readonly HashSet<string> Extensions = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            ".prefab", ".fbx", ".obj", ".blend", ".dae", ".glb", ".gltf",
            ".png", ".jpg", ".jpeg", ".tga", ".psd", ".tif", ".tiff", ".exr", ".hdr", ".bmp",
        };

        static readonly HashSet<string> s_Pending = new HashSet<string>();
        static readonly HashSet<string> s_Removed = new HashSet<string>();
        static bool s_Queued;

        static void OnPostprocessAllAssets(string[] importedAssets, string[] deletedAssets,
            string[] movedAssets, string[] movedFromAssetPaths, bool didDomainReload)
        {
            if (!AssetAuditStore.AutoAudit) return;

            foreach (var p in deletedAssets.Concat(movedFromAssetPaths))
                if (IsAuditable(p)) s_Removed.Add(p);
            foreach (var p in importedAssets.Concat(movedAssets))
                if (IsAuditable(p)) { s_Pending.Add(p); s_Removed.Remove(p); }

            if ((s_Pending.Count == 0 && s_Removed.Count == 0) || s_Queued) return;
            s_Queued = true;
            EditorApplication.delayCall += Flush;
        }

        static void Flush()
        {
            s_Queued = false;
            var store = AssetAuditStore.instance;
            var settings = AuditSettings.Load();

            foreach (var p in s_Removed) store.Remove(p);
            var paths = s_Pending.ToList();
            s_Pending.Clear();
            s_Removed.Clear();

            foreach (var path in paths)
                AuditInto(store, path, settings);
            store.Commit();

            // Propose the corrections: the developer validates them in the popup.
            AssetFixWindow.OpenIfNeeded();
        }

        /// <summary>Audit specific assets now (used after a fix was applied or reverted).</summary>
        public static void AuditPaths(IEnumerable<string> paths)
        {
            var store = AssetAuditStore.instance;
            var settings = AuditSettings.Load();
            foreach (var p in paths.Where(IsAuditable).Distinct())
                AuditInto(store, p, settings);
            store.Commit();
        }

        /// <summary>Manual full-project pass (button in the window). Never opens the fix popup by itself.</summary>
        public static void ScanProject()
        {
            var guids = AssetDatabase.FindAssets("t:Prefab t:Model t:Texture2D", new[] { "Assets" });
            var paths = guids.Select(AssetDatabase.GUIDToAssetPath).Where(IsAuditable).Distinct().ToList();

            var store = AssetAuditStore.instance;
            var settings = AuditSettings.Load();
            try
            {
                for (int i = 0; i < paths.Count; i++)
                {
                    if (i % 10 == 0 &&
                        EditorUtility.DisplayCancelableProgressBar("Asset Audit - scanning project",
                            paths[i], (float)i / paths.Count))
                        break;
                    AuditInto(store, paths[i], settings);
                }
            }
            finally
            {
                EditorUtility.ClearProgressBar();
                store.Commit();
            }
        }

        static void AuditInto(AssetAuditStore store, string path, AuditSettings settings)
        {
            try
            {
                store.SetIssues(path, AuditAsset(path, settings));
            }
            catch (Exception e)
            {
                Debug.LogWarning($"[AssetAudit] Could not audit '{path}': {e.Message}");
            }
        }

        static IEnumerable<AuditIssue> AuditAsset(string path, AuditSettings settings)
        {
            var importer = AssetImporter.GetAtPath(path);

            if (importer is TextureImporter)
            {
                var tex = AssetDatabase.LoadAssetAtPath<Texture>(path);
                if (tex != null) return AuditScanner.ScanTexture(tex, settings).Issues;
            }
            else if (importer is ModelImporter || path.EndsWith(".prefab", StringComparison.OrdinalIgnoreCase))
            {
                var go = AssetDatabase.LoadAssetAtPath<GameObject>(path);
                if (go != null) return AuditScanner.Scan(new[] { go }, settings, path).Issues;
            }
            return Array.Empty<AuditIssue>();
        }

        static bool IsAuditable(string path)
        {
            if (string.IsNullOrEmpty(path) || !path.StartsWith("Assets/", StringComparison.Ordinal)) return false;
            var dot = path.LastIndexOf('.');
            return dot >= 0 && Extensions.Contains(path.Substring(dot));
        }
    }
}
