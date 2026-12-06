using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace WBG.AssetAudit
{
    /// <summary>Invalid, expensive or probably unnecessary colliders.</summary>
    public sealed class ColliderRule : IAuditRule
    {
        public string Id => "colliders";
        public string DisplayName => "Colliders";

        public void Run(AuditContext ctx)
        {
            var s = ctx.Settings;

            var noMesh = new List<UnityEngine.Object>();
            var invalid = new List<UnityEngine.Object>();
            var needsConvex = new List<UnityEngine.Object>();
            var tiny = new List<UnityEngine.Object>();
            var onLowerLod = new List<UnityEngine.Object>();
            var disabled = new List<UnityEngine.Object>();
            var expensive = new Dictionary<Mesh, List<Collider>>();

            foreach (var c in ctx.Colliders)
            {
                if (c == null) continue;
                var go = c.gameObject;

                if (c is MeshCollider mc)
                {
                    if (mc.sharedMesh == null)
                    {
                        noMesh.Add(go);
                    }
                    else
                    {
                        var body = mc.GetComponentInParent<Rigidbody>(true); // true: prefab assets count as inactive
                        if (!mc.convex && body != null && !body.isKinematic)
                            needsConvex.Add(go);

                        if (!mc.convex && AuditUtil.TriangleCount(mc.sharedMesh) >= s.meshColliderTriangleWarn)
                        {
                            if (!expensive.TryGetValue(mc.sharedMesh, out var list))
                                expensive[mc.sharedMesh] = list = new List<Collider>();
                            list.Add(c);
                        }
                    }
                }
                else if (IsDegenerate(c))
                {
                    invalid.Add(go);
                }

                if (!c.enabled) disabled.Add(go);

                var r = go.GetComponent<Renderer>();
                if (r != null)
                {
                    if (ctx.LowerLodRenderers.Contains(r))
                        onLowerLod.Add(go);

                    bool dynamic = c.GetComponentInParent<Rigidbody>(true) != null;
                    if (!c.isTrigger && !dynamic && AuditUtil.GetMesh(r) != null
                        && AuditUtil.MaxExtent(r) < s.tinyObjectSize)
                        tiny.Add(go);
                }
            }

            if (noMesh.Count > 0)
                ctx.Add(AuditSeverity.Error, AuditCategory.Colliders, Id,
                    $"{noMesh.Count} MeshCollider(s) without a mesh",
                    "Assign a mesh or remove the collider.", noMesh);
            if (invalid.Count > 0)
                ctx.Add(AuditSeverity.Error, AuditCategory.Colliders, Id,
                    $"{invalid.Count} collider(s) with a zero or negative size",
                    "The collider cannot collide. Fix its size/radius/height.", invalid);
            if (needsConvex.Count > 0)
                ctx.Add(AuditSeverity.Error, AuditCategory.Colliders, Id,
                    $"{needsConvex.Count} non-convex MeshCollider(s) on a dynamic Rigidbody",
                    "Unity does not support this: tick Convex, use primitive colliders, or make the Rigidbody kinematic.",
                    needsConvex).WithFix("collider.convex");

            foreach (var kv in expensive)
            {
                ctx.Add(AuditSeverity.Warning, AuditCategory.Colliders, Id,
                    $"Expensive MeshCollider on '{kv.Key.name}' ({AuditUtil.TriangleCount(kv.Key):N0} tris) x{kv.Value.Count}",
                    "Replace with primitive colliders or a simplified collision mesh.",
                    kv.Value.Select(c => c.gameObject));
            }

            var crowded = ctx.Colliders
                .Where(c => c != null)
                .GroupBy(c => c.gameObject)
                .Where(g => g.Count() > s.maxCollidersPerObject)
                .Select(g => (UnityEngine.Object)g.Key)
                .ToList();
            if (crowded.Count > 0)
                ctx.Add(AuditSeverity.Warning, AuditCategory.Colliders, Id,
                    $"{crowded.Count} object(s) with more than {s.maxCollidersPerObject} colliders",
                    "Merge them into fewer primitives or split into child objects only if they must move independently.",
                    crowded);

            if (tiny.Count > 0)
                ctx.Add(AuditSeverity.Info, AuditCategory.Colliders, Id,
                    $"{tiny.Count} static tiny object(s) (< {s.tinyObjectSize:0.##} m) with a collider",
                    "Probably unnecessary for gameplay. Remove the collider to lighten the physics scene.",
                    tiny);
            if (onLowerLod.Count > 0)
                ctx.Add(AuditSeverity.Info, AuditCategory.Colliders, Id,
                    $"{onLowerLod.Count} collider(s) on lower LOD levels",
                    "Colliders should live once on the root, not once per LOD level.", onLowerLod);
            if (disabled.Count > 0)
                ctx.Add(AuditSeverity.Info, AuditCategory.Colliders, Id,
                    $"{disabled.Count} disabled collider(s)",
                    "Dead weight in the asset. Remove them unless a script re-enables them.", disabled);
        }

        static bool IsDegenerate(Collider c)
        {
            switch (c)
            {
                case BoxCollider b: return b.size.x <= 0f || b.size.y <= 0f || b.size.z <= 0f;
                case SphereCollider s: return s.radius <= 0f;
                case CapsuleCollider cap: return cap.radius <= 0f || cap.height <= 0f;
                default: return false;
            }
        }
    }
}
