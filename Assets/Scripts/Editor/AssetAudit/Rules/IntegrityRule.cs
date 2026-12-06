using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

namespace WBG.AssetAudit
{
    /// <summary>Missing scripts / references, empty material slots, broken shaders, invalid scales.</summary>
    public sealed class IntegrityRule : IAuditRule
    {
        public string Id => "integrity";
        public string DisplayName => "Missing references & invalid configuration";

        static readonly List<Component> s_Components = new List<Component>();

        public void Run(AuditContext ctx)
        {
            var zeroScale = new List<UnityEngine.Object>();
            var negativeScale = new List<UnityEngine.Object>();

            int count = ctx.Objects.Count;
            for (int i = 0; i < count; i++)
            {
                var go = ctx.Objects[i];
                if (go == null) continue;
                if ((i & 15) == 0) ctx.Progress?.Invoke("Checking references", (float)i / count);

                int missing = GameObjectUtility.GetMonoBehavioursWithMissingScriptCount(go);
                if (missing > 0)
                {
                    ctx.Add(AuditSeverity.Error, AuditCategory.Integrity, Id,
                        $"'{go.name}' has {missing} missing script(s)",
                        "Remove the broken component (Component > Remove Missing Scripts) or restore the script.",
                        go);
                }

                CheckSerializedReferences(ctx, go);

                if (go.GetComponent<Renderer>() != null || go.GetComponent<Collider>() != null)
                {
                    var s = go.transform.lossyScale;
                    if (s.x == 0f || s.y == 0f || s.z == 0f) zeroScale.Add(go);
                    else if (s.x * s.y * s.z < 0f) negativeScale.Add(go);
                }
            }

            CheckRenderers(ctx);
            CheckMaterials(ctx);

            if (zeroScale.Count > 0)
                ctx.Add(AuditSeverity.Warning, AuditCategory.Integrity, Id,
                    $"{zeroScale.Count} object(s) with a zero scale on an axis",
                    "A zero-scale renderer or collider is invisible/degenerate. Fix the scale or remove the object.",
                    zeroScale);
            if (negativeScale.Count > 0)
                ctx.Add(AuditSeverity.Info, AuditCategory.Integrity, Id,
                    $"{negativeScale.Count} object(s) with a negative scale",
                    "Negative scale flips triangle winding and prevents batching/instancing with positive-scale copies. Mirror the mesh in the DCC instead.",
                    negativeScale);
        }

        /// <summary>
        /// A reference that resolves to null but still stores an id points to an asset that no longer exists
        /// ("Missing"), as opposed to a field that was simply left unassigned.
        /// </summary>
        static bool IsBrokenReference(SerializedProperty p)
        {
            return p.propertyType == SerializedPropertyType.ObjectReference
                   && p.objectReferenceValue == null
                   && !p.objectReferenceEntityIdValue.Equals(default(EntityId));
        }

        static void CheckSerializedReferences(AuditContext ctx, GameObject go)
        {
            go.GetComponents(s_Components);
            foreach (var c in s_Components)
            {
                if (c == null || c is Transform) continue; // missing scripts are reported above

                try
                {
                    var so = new SerializedObject(c);
                    var it = so.GetIterator();
                    bool enter = true;
                    while (it.NextVisible(enter))
                    {
                        enter = true;
                        if (!IsBrokenReference(it)) continue;

                        ctx.Add(AuditSeverity.Error, AuditCategory.Integrity, "integrity",
                            $"'{go.name}': {c.GetType().Name}.{it.displayName} points to a missing asset",
                            "Re-assign the field, or clear it if the reference is no longer needed.",
                            go);
                    }
                }
                catch (System.Exception)
                {
                    // Some built-in components refuse to be wrapped; ignore them.
                }
            }
        }

        void CheckRenderers(AuditContext ctx)
        {
            var noMesh = new List<UnityEngine.Object>();
            var emptySlot = new List<UnityEngine.Object>();
            var extraSlots = new List<UnityEngine.Object>();
            var missingSlots = new List<UnityEngine.Object>();

            foreach (var r in ctx.Renderers)
            {
                if (r == null) continue;

                if (r is MeshRenderer)
                {
                    var mf = r.GetComponent<MeshFilter>();
                    if (mf == null || mf.sharedMesh == null) noMesh.Add(r.gameObject);
                }
                else if (r is SkinnedMeshRenderer smr && smr.sharedMesh == null)
                {
                    noMesh.Add(r.gameObject);
                }

                var mats = r.sharedMaterials;
                bool hasEmpty = false;
                foreach (var m in mats)
                    if (m == null) { hasEmpty = true; break; }
                if (hasEmpty) emptySlot.Add(r.gameObject);

                var mesh = AuditUtil.GetMesh(r);
                if (mesh != null && mats.Length > 0)
                {
                    if (mats.Length > mesh.subMeshCount) extraSlots.Add(r.gameObject);
                    else if (mats.Length < mesh.subMeshCount) missingSlots.Add(r.gameObject);
                }
            }

            if (noMesh.Count > 0)
                ctx.Add(AuditSeverity.Error, AuditCategory.Integrity, Id,
                    $"{noMesh.Count} renderer(s) without a mesh",
                    "The renderer draws nothing. Assign a mesh or remove the component.", noMesh);
            if (emptySlot.Count > 0)
                ctx.Add(AuditSeverity.Error, AuditCategory.Integrity, Id,
                    $"{emptySlot.Count} renderer(s) with an empty material slot",
                    "Empty slots render pink/invisible. Assign a material or remove the slot.", emptySlot);
            if (extraSlots.Count > 0)
                ctx.Add(AuditSeverity.Warning, AuditCategory.Integrity, Id,
                    $"{extraSlots.Count} renderer(s) with more material slots than sub-meshes",
                    "Extra slots re-draw the last sub-mesh: wasted draw calls. Remove the extra materials.", extraSlots);
            if (missingSlots.Count > 0)
                ctx.Add(AuditSeverity.Warning, AuditCategory.Integrity, Id,
                    $"{missingSlots.Count} renderer(s) with fewer material slots than sub-meshes",
                    "Some sub-meshes have no material and are not rendered. Add the missing materials.", missingSlots);
        }

        void CheckMaterials(AuditContext ctx)
        {
            var badShader = new List<UnityEngine.Object>();
            var unsupported = new List<UnityEngine.Object>();
            var missingTex = new List<UnityEngine.Object>();

            foreach (var m in ctx.Materials)
            {
                if (m == null) continue;
                var sh = m.shader;
                if (sh == null || sh.name == "Hidden/InternalErrorShader") badShader.Add(m);
                else if (!sh.isSupported) unsupported.Add(m);

                if (HasMissingTexture(m)) missingTex.Add(m);
            }

            if (badShader.Count > 0)
                ctx.Add(AuditSeverity.Error, AuditCategory.Integrity, Id,
                    $"{badShader.Count} material(s) use a missing or broken shader",
                    "They render magenta. Pick a valid shader (e.g. Universal Render Pipeline/Lit).", badShader);
            if (unsupported.Count > 0)
                ctx.Add(AuditSeverity.Warning, AuditCategory.Integrity, Id,
                    $"{unsupported.Count} material(s) use a shader not supported on this platform",
                    "Check the shader's target level / SubShader tags.", unsupported);
            if (missingTex.Count > 0)
                ctx.Add(AuditSeverity.Error, AuditCategory.Integrity, Id,
                    $"{missingTex.Count} material(s) reference a missing texture",
                    "Re-assign the texture slot or clear it.", missingTex);
        }

        static bool HasMissingTexture(Material m)
        {
            try
            {
                var so = new SerializedObject(m);
                var envs = so.FindProperty("m_SavedProperties.m_TexEnvs");
                if (envs == null || !envs.isArray) return false;
                for (int i = 0; i < envs.arraySize; i++)
                {
                    var tex = envs.GetArrayElementAtIndex(i).FindPropertyRelative("second.m_Texture");
                    if (tex != null && IsBrokenReference(tex)) return true;
                }
            }
            catch (System.Exception)
            {
                // ignore: built-in materials may not expose this layout
            }
            return false;
        }
    }
}
