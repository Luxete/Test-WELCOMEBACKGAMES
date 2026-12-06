using UnityEditor;
using UnityEngine;

namespace WBG.AssetAudit
{
    /// <summary>Texture resolution, memory, compression, mipmaps and Read/Write flags.</summary>
    public sealed class TextureRule : IAuditRule
    {
        public string Id => "textures";
        public string DisplayName => "Textures";

        public void Run(AuditContext ctx)
        {
            var s = ctx.Settings;
            long memoryLimit = (long)(s.textureMemoryWarnMB * 1024f * 1024f);

            foreach (var e in ctx.Report.Textures)
            {
                if (e.Texture == null) continue;
                int maxDim = Mathf.Max(e.Width, e.Height);
                string label = $"'{e.Name}' ({e.Width}x{e.Height}, {EditorUtility.FormatBytes(e.MemoryBytes)})";

                if (maxDim > s.maxTextureSize)
                    ctx.Add(AuditSeverity.Warning, AuditCategory.Textures, Id,
                        $"{label} exceeds {s.maxTextureSize}px",
                        "Lower Max Size in the texture import settings, or split the atlas. Each halving divides memory by 4.",
                        e.Texture).WithFix("tex.maxsize", s.maxTextureSize.ToString());

                if (e.MemoryBytes > memoryLimit)
                    ctx.Add(AuditSeverity.Warning, AuditCategory.Textures, Id,
                        $"{label} is heavy (> {s.textureMemoryWarnMB:0.#} MB)",
                        "Check resolution and compression. Consider a lower Max Size per platform.",
                        e.Texture);

                if (e.Readable)
                    ctx.Add(AuditSeverity.Warning, AuditCategory.Textures, Id,
                        $"{label} has Read/Write enabled",
                        "Read/Write keeps a second CPU copy in memory (x2). Disable it unless scripts read the pixels.",
                        e.Texture).WithFix("tex.readwrite");

                if (!e.Compressed && maxDim >= 128)
                    ctx.Add(AuditSeverity.Warning, AuditCategory.Textures, Id,
                        $"{label} is uncompressed ({e.Format})",
                        "Set Compression to Normal/High (ASTC/BC7). Keep uncompressed only for UI or precision-critical data.",
                        e.Texture).WithFix("tex.compress");

                if (e.IsTexture2D && !e.HasMipmaps && maxDim >= 64)
                    ctx.Add(AuditSeverity.Info, AuditCategory.Textures, Id,
                        $"{label} has no mipmaps",
                        "Fine for UI/sprites. On 3D surfaces, enable Generate Mip Maps to reduce shimmering and bandwidth.",
                        e.Texture).WithFix("tex.mipmaps");

                if (e.IsTexture2D && (e.Width % 4 != 0 || e.Height % 4 != 0))
                    ctx.Add(AuditSeverity.Warning, AuditCategory.Textures, Id,
                        $"{label} is not a multiple of 4",
                        "Block compression needs multiples of 4; Unity falls back to a larger/uncompressed format. Resize the source.",
                        e.Texture).WithFix("tex.npot");
                else if (e.IsTexture2D && (!Mathf.IsPowerOfTwo(e.Width) || !Mathf.IsPowerOfTwo(e.Height)))
                    ctx.Add(AuditSeverity.Info, AuditCategory.Textures, Id,
                        $"{label} is non power-of-two",
                        "Works, but power-of-two sizes are safer for mipmaps and atlasing.",
                        e.Texture);
            }
        }
    }
}
