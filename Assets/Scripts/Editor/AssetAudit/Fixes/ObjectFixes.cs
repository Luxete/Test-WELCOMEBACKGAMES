using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;

namespace WBG.AssetAudit
{
    /// <summary>Turn off shadow casting on the renderers of the issue (visual-only change).</summary>
    public sealed class DisableShadowsFix : IAuditFix
    {
        public string Id => "shadow.off";
        public string Title => "Disable shadow casting";
        public string Why =>
            "Each shadow caster is drawn again in every shadow cascade. Tiny or transparent objects leave almost no visible " +
            "shadow, so turning Cast Shadows off saves draw calls and triangles for no visible loss. Gameplay is not affected.";

        public FixPlan Plan(FixContext ctx)
        {
            var plan = new FixPlan();
            var skipped = new List<string>();
            foreach (var go in ctx.Targets.OfType<GameObject>())
            {
                var r = go.GetComponent<Renderer>();
                if (r == null || r.shadowCastingMode == ShadowCastingMode.Off) continue;
                if (FixSafety.IsProtected(go, false, out var reason))
                {
                    skipped.Add($"{AuditUtil.HierarchyPath(go)}: {reason}");
                    continue;
                }
                plan.Changes.Add($"{AuditUtil.HierarchyPath(go)}: Cast Shadows {r.shadowCastingMode} -> Off");
            }
            plan.Applicable = plan.Changes.Count > 0;
            if (!plan.Applicable)
                plan.Reason = skipped.Count > 0 ? "Protected: " + string.Join("; ", skipped) : "Already fixed, nothing to change.";
            else if (skipped.Count > 0)
                plan.Changes.Add($"({skipped.Count} protected object(s) skipped, e.g. {skipped[0]})");
            return plan;
        }

        public FixResult Apply(FixContext ctx)
        {
            var reverts = new List<Action>();
            foreach (var go in ctx.Targets.OfType<GameObject>())
            {
                var r = go.GetComponent<Renderer>();
                if (r == null || r.shadowCastingMode == ShadowCastingMode.Off) continue;
                if (FixSafety.IsProtected(go, false, out _)) continue;

                Undo.RecordObject(r, "Disable shadow casting");
                var old = r.shadowCastingMode;
                r.shadowCastingMode = ShadowCastingMode.Off;
                FixSafety.Persist(r);
                reverts.Add(() =>
                {
                    if (r == null) return;
                    r.shadowCastingMode = old;
                    FixSafety.Persist(r);
                });
            }
            if (reverts.Count == 0) return FixResult.Fail("Nothing to change.");
            return FixResult.Ok($"{reverts.Count} renderer(s) updated", () => reverts.ForEach(a => a()));
        }
    }

    /// <summary>Enable GPU instancing on a shared material (the flag is per material).</summary>
    public sealed class EnableInstancingFix : IAuditFix
    {
        public string Id => "instancing.enable";
        public string Title => "Enable GPU Instancing on the material";
        public string Why =>
            "Renderers sharing the same mesh and material are then drawn in one instanced call instead of one call each. " +
            "The flag has no visual effect (it only adds an instancing shader variant). It is stored on the shared material, " +
            "so every renderer using it benefits.";

        public FixPlan Plan(FixContext ctx)
        {
            var plan = new FixPlan();
            foreach (var m in ctx.Targets.OfType<Material>())
            {
                var path = AssetDatabase.GetAssetPath(m);
                if (!path.StartsWith("Assets/", StringComparison.Ordinal)) continue; // built-in / package materials
                if (!m.enableInstancing)
                    plan.Changes.Add($"Material '{m.name}' ({path}): GPU Instancing off -> on");
            }
            plan.Applicable = plan.Changes.Count > 0;
            if (!plan.Applicable) plan.Reason = "Already enabled, or the material is not a project asset.";
            return plan;
        }

        public FixResult Apply(FixContext ctx)
        {
            var reverts = new List<Action>();
            foreach (var m in ctx.Targets.OfType<Material>())
            {
                var path = AssetDatabase.GetAssetPath(m);
                if (!path.StartsWith("Assets/", StringComparison.Ordinal) || m.enableInstancing) continue;

                Undo.RecordObject(m, "Enable GPU Instancing");
                m.enableInstancing = true;
                FixSafety.Persist(m);
                reverts.Add(() =>
                {
                    if (m == null) return;
                    m.enableInstancing = false;
                    FixSafety.Persist(m);
                });
            }
            if (reverts.Count == 0) return FixResult.Fail("Nothing to change.");
            return FixResult.Ok($"{reverts.Count} material(s) updated", () => reverts.ForEach(a => a()));
        }
    }

    /// <summary>Make a non-convex MeshCollider valid on a dynamic Rigidbody by ticking Convex.</summary>
    public sealed class ConvexColliderFix : IAuditFix
    {
        public string Id => "collider.convex";
        public string Title => "Make the MeshCollider convex";
        public string Why =>
            "Unity does not support a non-convex MeshCollider on a dynamic Rigidbody: the body does not collide correctly and " +
            "errors are logged. Convex makes Unity use the convex hull of the mesh (at most 255 polygons), which is cheap and valid. " +
            "The collision shape becomes the hull: check concave objects.";

        static bool NeedsFix(MeshCollider mc)
        {
            if (mc == null || mc.convex || mc.sharedMesh == null) return false;
            var body = mc.GetComponentInParent<Rigidbody>(true);
            return body != null && !body.isKinematic;
        }

        public FixPlan Plan(FixContext ctx)
        {
            var plan = new FixPlan();
            var skipped = new List<string>();
            foreach (var go in ctx.Targets.OfType<GameObject>())
            {
                foreach (var mc in go.GetComponents<MeshCollider>())
                {
                    if (!NeedsFix(mc)) continue;
                    if (FixSafety.IsProtected(go, true, out var reason))
                    {
                        skipped.Add($"{AuditUtil.HierarchyPath(go)}: {reason}");
                        continue;
                    }
                    plan.Changes.Add($"{AuditUtil.HierarchyPath(go)}: MeshCollider Convex off -> on");
                }
            }
            plan.Applicable = plan.Changes.Count > 0;
            if (!plan.Applicable)
                plan.Reason = skipped.Count > 0 ? "Protected: " + string.Join("; ", skipped) : "Already fixed, nothing to change.";
            else if (skipped.Count > 0)
                plan.Changes.Add($"({skipped.Count} protected object(s) skipped, e.g. {skipped[0]})");
            return plan;
        }

        public FixResult Apply(FixContext ctx)
        {
            var reverts = new List<Action>();
            foreach (var go in ctx.Targets.OfType<GameObject>())
            {
                foreach (var mc in go.GetComponents<MeshCollider>())
                {
                    if (!NeedsFix(mc) || FixSafety.IsProtected(go, true, out _)) continue;
                    var collider = mc;
                    Undo.RecordObject(collider, "Make MeshCollider convex");
                    collider.convex = true;
                    FixSafety.Persist(collider);
                    reverts.Add(() =>
                    {
                        if (collider == null) return;
                        collider.convex = false;
                        FixSafety.Persist(collider);
                    });
                }
            }
            if (reverts.Count == 0) return FixResult.Fail("Nothing to change.");
            return FixResult.Ok($"{reverts.Count} collider(s) updated", () => reverts.ForEach(a => a()));
        }
    }

    /// <summary>
    /// Re-point the renderers of a prefab from duplicate materials to one canonical material.
    /// No material asset is modified or deleted, so other prefabs are never affected.
    /// </summary>
    public sealed class MergeMaterialsFix : IAuditFix
    {
        public string Id => "material.merge";
        public string Title => "Use a single shared material";
        public string Why =>
            "Equivalent materials split batches and add SetPass calls. The renderers of this prefab are re-pointed to one material " +
            "(the first by asset path). No material asset is changed or deleted, so nothing else in the project is affected; " +
            "the unused duplicates can be deleted afterwards.";

        sealed class Slot
        {
            public Renderer Renderer;
            public int Index;
            public Material From;
        }

        bool TryBuild(FixContext ctx, out Material canonical, out List<Slot> slots, out List<string> skipped, out string error)
        {
            canonical = null;
            slots = new List<Slot>();
            skipped = new List<string>();
            error = null;

            var mats = ctx.Targets.OfType<Material>()
                .Where(m => AssetDatabase.GetAssetPath(m).StartsWith("Assets/", StringComparison.Ordinal))
                .Distinct()
                .OrderBy(m => AssetDatabase.GetAssetPath(m), StringComparer.Ordinal)
                .ThenBy(m => m.name, StringComparer.Ordinal)
                .ToList();
            if (mats.Count < 2)
            {
                error = "Needs at least two project materials (instances and built-in materials are never merged).";
                return false;
            }
            if (string.IsNullOrEmpty(ctx.AssetPath) || !ctx.AssetPath.EndsWith(".prefab", StringComparison.OrdinalIgnoreCase))
            {
                error = "Merging applies to prefab assets: open the prefab and merge there.";
                return false;
            }
            var root = AssetDatabase.LoadAssetAtPath<GameObject>(ctx.AssetPath);
            if (root == null)
            {
                error = "The prefab could not be loaded.";
                return false;
            }

            canonical = mats[0];
            var duplicates = new HashSet<Material>(mats.Skip(1));
            foreach (var r in root.GetComponentsInChildren<Renderer>(true))
            {
                var shared = r.sharedMaterials;
                for (int i = 0; i < shared.Length; i++)
                {
                    if (shared[i] == null || !duplicates.Contains(shared[i])) continue;
                    if (FixSafety.IsProtected(r.gameObject, false, out var reason))
                    {
                        skipped.Add($"{AuditUtil.HierarchyPath(r.gameObject)}: {reason}");
                        break;
                    }
                    slots.Add(new Slot { Renderer = r, Index = i, From = shared[i] });
                }
            }
            return true;
        }

        public FixPlan Plan(FixContext ctx)
        {
            if (!TryBuild(ctx, out var canonical, out var slots, out var skipped, out var error))
                return FixPlan.No(error);

            var plan = new FixPlan();
            foreach (var s in slots)
                plan.Changes.Add($"{AuditUtil.HierarchyPath(s.Renderer.gameObject)}: slot {s.Index} '{s.From.name}' -> '{canonical.name}'");
            plan.Applicable = plan.Changes.Count > 0;
            if (!plan.Applicable)
                plan.Reason = skipped.Count > 0 ? "Protected: " + string.Join("; ", skipped) : "No renderer uses the duplicate materials.";
            return plan;
        }

        public FixResult Apply(FixContext ctx)
        {
            if (!TryBuild(ctx, out var canonical, out var slots, out _, out var error)) return FixResult.Fail(error);
            if (slots.Count == 0) return FixResult.Fail("Nothing to change.");

            var before = new Dictionary<Renderer, Material[]>();
            foreach (var group in slots.GroupBy(s => s.Renderer))
            {
                var r = group.Key;
                Undo.RecordObject(r, "Merge materials");
                var shared = r.sharedMaterials;
                before[r] = (Material[])shared.Clone();
                foreach (var s in group) shared[s.Index] = canonical;
                r.sharedMaterials = shared;
                FixSafety.Persist(r);
            }

            return FixResult.Ok($"{slots.Count} material slot(s) re-pointed to '{canonical.name}'", () =>
            {
                foreach (var kv in before)
                {
                    if (kv.Key == null) continue;
                    kv.Key.sharedMaterials = kv.Value;
                    FixSafety.Persist(kv.Key);
                }
            });
        }
    }
}
