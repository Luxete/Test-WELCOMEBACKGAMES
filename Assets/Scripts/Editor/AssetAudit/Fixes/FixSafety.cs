using System.Collections.Generic;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace WBG.AssetAudit
{
    /// <summary>Guards shared by every fix: what must never be touched automatically, and how changes are saved.</summary>
    public static class FixSafety
    {
        static readonly HashSet<string> NetworkTypeNames = new HashSet<string>
        {
            "NetworkBehaviour", "NetworkIdentity", "NetworkObject",
        };

        /// <summary>
        /// true if the fix must leave this object alone. Networked objects are always protected (Mirror, Netcode,
        /// Fusion, FishNet); animated objects are protected from physics changes.
        /// </summary>
        public static bool IsProtected(GameObject go, bool physics, out string reason)
        {
            reason = null;
            if (go == null) return false;

            if (PrefabUtility.IsPartOfImmutablePrefab(go))
            {
                reason = "part of a model/package asset (change its import settings instead)";
                return true;
            }

            foreach (var c in go.GetComponents<Component>())
            {
                if (c == null) continue;
                for (var t = c.GetType(); t != null && t != typeof(MonoBehaviour) && t != typeof(Component); t = t.BaseType)
                {
                    if (!NetworkTypeNames.Contains(t.Name)) continue;
                    reason = $"networked object ({c.GetType().Name}): its state may be driven by the network";
                    return true;
                }
            }

            if (physics && (go.GetComponentInParent<Animator>(true) != null || go.GetComponentInParent<Animation>(true) != null))
            {
                reason = "animated object: its colliders may be driven by animation";
                return true;
            }
            return false;
        }

        /// <summary>Mark an edited object dirty and save it (prefab asset, project asset, or scene).</summary>
        public static void Persist(UnityEngine.Object o)
        {
            if (o == null) return;
            EditorUtility.SetDirty(o);

            var owner = o is Component c ? c.gameObject : o as GameObject;

            if (!EditorUtility.IsPersistent(o))
            {
                if (owner != null && owner.scene.IsValid()) EditorSceneManager.MarkSceneDirty(owner.scene);
                return;
            }

            if (owner != null && PrefabUtility.IsPartOfPrefabAsset(owner))
                PrefabUtility.SavePrefabAsset(owner.transform.root.gameObject);
            else
                AssetDatabase.SaveAssetIfDirty(o);
        }
    }
}
