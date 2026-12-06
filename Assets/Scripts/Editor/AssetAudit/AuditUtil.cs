using System;
using System.Collections.Generic;
using System.Reflection;
using UnityEditor;
using UnityEngine;

namespace WBG.AssetAudit
{
    public static class AuditUtil
    {
        static readonly Dictionary<Shader, bool?> s_SrpCache = new Dictionary<Shader, bool?>();
        static MethodInfo s_SrpMethod;
        static bool s_SrpResolved;

        public static void ResetCaches() => s_SrpCache.Clear();

        public static Mesh GetMesh(Renderer r)
        {
            if (r is SkinnedMeshRenderer smr) return smr.sharedMesh;
            if (r is MeshRenderer)
            {
                var mf = r.GetComponent<MeshFilter>();
                return mf != null ? mf.sharedMesh : null;
            }
            return null;
        }

        public static int TriangleCount(Mesh mesh)
        {
            if (mesh == null) return 0;
            long tris = 0;
            for (int i = 0; i < mesh.subMeshCount; i++)
            {
                uint indices = mesh.GetIndexCount(i);
                switch (mesh.GetTopology(i))
                {
                    case MeshTopology.Triangles: tris += indices / 3; break;
                    case MeshTopology.Quads: tris += indices / 2; break; // 4 indices = 2 triangles
                }
            }
            return (int)Math.Min(tris, int.MaxValue);
        }

        /// <summary>Largest world-space dimension of the renderer (mesh bounds x lossy scale).</summary>
        public static float MaxExtent(Renderer r)
        {
            var mesh = GetMesh(r);
            Vector3 size;
            if (mesh != null)
            {
                var s = r.transform.lossyScale;
                var b = mesh.bounds.size;
                size = new Vector3(b.x * Mathf.Abs(s.x), b.y * Mathf.Abs(s.y), b.z * Mathf.Abs(s.z));
            }
            else
            {
                size = r.bounds.size;
            }
            return Mathf.Max(size.x, Mathf.Max(size.y, size.z));
        }

        public static string HierarchyPath(GameObject go)
        {
            var path = go.name;
            var t = go.transform.parent;
            int guard = 0;
            while (t != null && guard++ < 32)
            {
                path = t.name + "/" + path;
                t = t.parent;
            }
            return path;
        }

        /// <summary>
        /// true = SRP Batcher compatible, false = not compatible, null = unknown.
        /// Uses Unity's internal check (same one as the Shader inspector) through reflection,
        /// and degrades gracefully if the API is not available in this Unity version.
        /// </summary>
        public static bool? IsSrpBatcherCompatible(Shader shader)
        {
            if (shader == null) return null;
            if (s_SrpCache.TryGetValue(shader, out var cached)) return cached;

            bool? result = null;
            try
            {
                if (!s_SrpResolved)
                {
                    s_SrpResolved = true;
                    s_SrpMethod = typeof(ShaderUtil).GetMethod("GetSRPBatcherCompatibilityCode",
                        BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public);
                }
                if (s_SrpMethod != null)
                    result = (int)s_SrpMethod.Invoke(null, new object[] { shader, 0 }) == 0;
            }
            catch (Exception)
            {
                result = null;
            }
            s_SrpCache[shader] = result;
            return result;
        }
    }
}
