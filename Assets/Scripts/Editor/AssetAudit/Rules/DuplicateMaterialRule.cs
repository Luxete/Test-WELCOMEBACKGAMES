using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Text;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;

namespace WBG.AssetAudit
{
    /// <summary>Materials that are distinct assets but render identically, and unsaved material instances.</summary>
    public sealed class DuplicateMaterialRule : IAuditRule
    {
        public string Id => "materials";
        public string DisplayName => "Duplicate materials";

        public void Run(AuditContext ctx)
        {
            var bySignature = new Dictionary<string, List<Material>>();
            var instances = new List<UnityEngine.Object>();

            foreach (var m in ctx.Materials)
            {
                if (m == null || m.shader == null) continue;

                // A material that is not an asset is an instance (renderer.material) or was built in code.
                if (string.IsNullOrEmpty(AssetDatabase.GetAssetPath(m)) && !EditorUtility.IsPersistent(m))
                    instances.Add(m);

                var sig = Signature(m);
                if (!bySignature.TryGetValue(sig, out var list))
                    bySignature[sig] = list = new List<Material>();
                list.Add(m);
            }

            foreach (var group in bySignature.Values)
            {
                if (group.Count < 2) continue;
                var names = string.Join(", ", group.Take(3).Select(m => $"'{m.name}'"));
                if (group.Count > 3) names += ", ...";
                ctx.Add(AuditSeverity.Warning, AuditCategory.Materials, Id,
                    $"{group.Count} equivalent materials ({group[0].shader.name}): {names}",
                    "Same shader, keywords and values: merge them into one shared material to cut SetPass calls and memory.",
                    group).WithFix("material.merge", null, group);
            }

            if (instances.Count > 0)
                ctx.Add(AuditSeverity.Info, AuditCategory.Materials, Id,
                    $"{instances.Count} material instance(s) that are not assets",
                    "Usually created by renderer.material at edit/run time. They break sharing; use sharedMaterial or a MaterialPropertyBlock.",
                    instances);
        }

        /// <summary>Everything that makes two materials render differently, flattened to a string.</summary>
        static string Signature(Material m)
        {
            var sb = new StringBuilder(256);
            var shader = m.shader;
            sb.Append(shader.name).Append('|').Append(m.renderQueue).Append('|').Append(m.enableInstancing);

            var keywords = m.enabledKeywords.Select(k => k.name).OrderBy(n => n);
            foreach (var k in keywords) sb.Append('|').Append(k);

            int count = shader.GetPropertyCount();
            for (int i = 0; i < count; i++)
            {
                var name = shader.GetPropertyName(i);
                sb.Append(';').Append(name).Append('=');
                switch (shader.GetPropertyType(i))
                {
                    case ShaderPropertyType.Color:
                        sb.Append(m.GetColor(name).ToString("F4", CultureInfo.InvariantCulture));
                        break;
                    case ShaderPropertyType.Vector:
                        sb.Append(m.GetVector(name).ToString("F4", CultureInfo.InvariantCulture));
                        break;
                    case ShaderPropertyType.Float:
                    case ShaderPropertyType.Range:
                        sb.Append(m.GetFloat(name).ToString("R", CultureInfo.InvariantCulture));
                        break;
                    case ShaderPropertyType.Int:
                        sb.Append(m.GetInteger(name));
                        break;
                    case ShaderPropertyType.Texture:
                        var tex = m.GetTexture(name);
                        if (tex == null) sb.Append("none");
                        else
                        {
                            var path = AssetDatabase.GetAssetPath(tex);
                            sb.Append(string.IsNullOrEmpty(path) ? "rt" + RuntimeHelpers.GetHashCode(tex) : path + "#" + tex.name);
                        }
                        sb.Append(m.GetTextureScale(name).ToString("F4", CultureInfo.InvariantCulture));
                        sb.Append(m.GetTextureOffset(name).ToString("F4", CultureInfo.InvariantCulture));
                        break;
                }
            }
            return sb.ToString();
        }
    }
}
