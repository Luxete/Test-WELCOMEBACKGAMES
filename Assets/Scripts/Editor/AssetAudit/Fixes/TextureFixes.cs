using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

namespace WBG.AssetAudit
{
    /// <summary>
    /// Base for fixes that only change a texture's import settings. The source file is never touched,
    /// and the previous importer state is captured so the change can be reverted exactly.
    /// </summary>
    public abstract class TextureImporterFix : IAuditFix
    {
        protected static readonly string[] Platforms = { "Standalone", "Android", "iPhone", "WebGL" };

        public abstract string Id { get; }
        public abstract string Title { get; }
        public abstract string Why { get; }

        protected abstract bool Needs(TextureImporter importer, string path, FixContext ctx, out string line);
        protected abstract void Change(TextureImporter importer, string path, FixContext ctx);

        /// <summary>Every importer setting a texture fix may touch, captured before the change so it can be restored exactly.</summary>
        sealed class Snapshot
        {
            readonly int _maxSize;
            readonly bool _readable;
            readonly TextureImporterCompression _compression;
            readonly bool _mipmaps;
            readonly TextureImporterNPOTScale _npot;
            readonly Dictionary<string, TextureImporterPlatformSettings> _platforms =
                new Dictionary<string, TextureImporterPlatformSettings>();

            public Snapshot(TextureImporter imp)
            {
                _maxSize = imp.maxTextureSize;
                _readable = imp.isReadable;
                _compression = imp.textureCompression;
                _mipmaps = imp.mipmapEnabled;
                _npot = imp.npotScale;
                foreach (var pf in Platforms) _platforms[pf] = imp.GetPlatformTextureSettings(pf);
            }

            public void Restore(TextureImporter imp)
            {
                imp.maxTextureSize = _maxSize;
                imp.isReadable = _readable;
                imp.textureCompression = _compression;
                imp.mipmapEnabled = _mipmaps;
                imp.npotScale = _npot;
                foreach (var kv in _platforms) imp.SetPlatformTextureSettings(kv.Value);
            }
        }

        static bool Supported(TextureImporter imp) =>
            imp.textureType == TextureImporterType.Default || imp.textureType == TextureImporterType.NormalMap;

        static IEnumerable<string> Paths(FixContext ctx)
        {
            var seen = new HashSet<string>();
            foreach (var t in ctx.Targets)
            {
                var p = AssetDatabase.GetAssetPath(t);
                if (!string.IsNullOrEmpty(p) && p.StartsWith("Assets/", StringComparison.Ordinal) && seen.Add(p))
                    yield return p;
            }
            if (seen.Count == 0 && !string.IsNullOrEmpty(ctx.AssetPath) &&
                ctx.AssetPath.StartsWith("Assets/", StringComparison.Ordinal))
                yield return ctx.AssetPath;
        }

        public FixPlan Plan(FixContext ctx)
        {
            var plan = new FixPlan();
            var skipped = new List<string>();

            foreach (var path in Paths(ctx))
            {
                var imp = AssetImporter.GetAtPath(path) as TextureImporter;
                if (imp == null) continue;
                if (!Supported(imp))
                {
                    skipped.Add($"{path}: texture type '{imp.textureType}' is left untouched (sprites/UI/lightmaps)");
                    continue;
                }
                if (Needs(imp, path, ctx, out var line)) plan.Changes.Add($"{path}: {line}");
            }

            plan.Applicable = plan.Changes.Count > 0;
            if (!plan.Applicable)
                plan.Reason = skipped.Count > 0 ? string.Join("; ", skipped) : "Already fixed, nothing to change.";
            return plan;
        }

        public FixResult Apply(FixContext ctx)
        {
            var reverts = new List<Action>();
            foreach (var path in Paths(ctx))
            {
                var imp = AssetImporter.GetAtPath(path) as TextureImporter;
                if (imp == null || !Supported(imp) || !Needs(imp, path, ctx, out _)) continue;

                var before = new Snapshot(imp);
                Change(imp, path, ctx);
                imp.SaveAndReimport();

                var p = path;
                reverts.Add(() =>
                {
                    var current = AssetImporter.GetAtPath(p) as TextureImporter;
                    if (current == null) return;
                    before.Restore(current);
                    current.SaveAndReimport();
                });
            }

            if (reverts.Count == 0) return FixResult.Fail("Nothing to change.");
            return FixResult.Ok($"{reverts.Count} texture(s) updated", () =>
            {
                for (int i = reverts.Count - 1; i >= 0; i--) reverts[i]();
            });
        }
    }

    public sealed class TextureMaxSizeFix : TextureImporterFix
    {
        public override string Id => "tex.maxsize";
        public override string Title => "Reduce the texture Max Size";
        public override string Why =>
            "Texture memory grows with the square of the resolution: halving Max Size divides memory and bandwidth by 4. " +
            "The source file is untouched and the setting can be raised again at any time.";

        static int Target(FixContext ctx)
        {
            if (!int.TryParse(ctx.Arg, out int v) || v <= 0)
                v = ctx.Settings != null ? ctx.Settings.maxTextureSize : 2048;
            int p = 32;
            while (p * 2 <= v && p < 16384) p *= 2;
            return p;
        }

        protected override bool Needs(TextureImporter imp, string path, FixContext ctx, out string line)
        {
            int target = Target(ctx);
            int worst = imp.maxTextureSize;
            bool needs = worst > target;
            foreach (var pf in Platforms)
            {
                var s = imp.GetPlatformTextureSettings(pf);
                if (s.overridden && s.maxTextureSize > target)
                {
                    needs = true;
                    worst = Mathf.Max(worst, s.maxTextureSize);
                }
            }
            float ratio = (float)worst / target;
            line = $"Max Size {worst} -> {target} (about {ratio * ratio:0.#}x less memory)";
            return needs;
        }

        protected override void Change(TextureImporter imp, string path, FixContext ctx)
        {
            int target = Target(ctx);
            if (imp.maxTextureSize > target) imp.maxTextureSize = target;
            foreach (var pf in Platforms)
            {
                var s = imp.GetPlatformTextureSettings(pf);
                if (!s.overridden || s.maxTextureSize <= target) continue;
                s.maxTextureSize = target;
                imp.SetPlatformTextureSettings(s);
            }
        }
    }

    public sealed class TextureReadWriteFix : TextureImporterFix
    {
        public override string Id => "tex.readwrite";
        public override string Title => "Disable Read/Write";
        public override string Why =>
            "Read/Write keeps a second copy of the pixels in CPU memory (about x2). Only scripts that read the pixels need it.";

        protected override bool Needs(TextureImporter imp, string path, FixContext ctx, out string line)
        {
            line = "Read/Write enabled -> disabled (frees the CPU copy)";
            return imp.isReadable;
        }

        protected override void Change(TextureImporter imp, string path, FixContext ctx) => imp.isReadable = false;
    }

    public sealed class TextureCompressionFix : TextureImporterFix
    {
        public override string Id => "tex.compress";
        public override string Title => "Enable texture compression";
        public override string Why =>
            "GPU block compression (BC/ASTC) makes textures 4-8x smaller in memory and faster to sample, with a small quality cost. " +
            "Uncompressed formats are only needed for UI or precision-critical data.";

        protected override bool Needs(TextureImporter imp, string path, FixContext ctx, out string line)
        {
            bool needs = imp.textureCompression == TextureImporterCompression.Uncompressed;
            var where = new List<string>();
            if (needs) where.Add("default");
            foreach (var pf in Platforms)
            {
                var s = imp.GetPlatformTextureSettings(pf);
                if (s.overridden && s.textureCompression == TextureImporterCompression.Uncompressed)
                {
                    needs = true;
                    where.Add(pf);
                }
            }
            line = $"Compression Uncompressed -> Compressed ({string.Join(", ", where)})";
            return needs;
        }

        protected override void Change(TextureImporter imp, string path, FixContext ctx)
        {
            imp.textureCompression = TextureImporterCompression.Compressed;
            foreach (var pf in Platforms)
            {
                var s = imp.GetPlatformTextureSettings(pf);
                if (!s.overridden || s.textureCompression != TextureImporterCompression.Uncompressed) continue;
                s.textureCompression = TextureImporterCompression.Compressed;
                s.format = TextureImporterFormat.Automatic;
                imp.SetPlatformTextureSettings(s);
            }
        }
    }

    public sealed class TextureMipmapsFix : TextureImporterFix
    {
        public override string Id => "tex.mipmaps";
        public override string Title => "Generate mipmaps";
        public override string Why =>
            "Mipmaps are pre-filtered smaller versions of the texture: they remove shimmering and cut memory bandwidth on " +
            "surfaces seen from far away (+33% texture memory). Not needed for UI or screen-aligned VFX.";

        protected override bool Needs(TextureImporter imp, string path, FixContext ctx, out string line)
        {
            line = "Generate Mip Maps off -> on (+33% memory, less aliasing at distance)";
            return !imp.mipmapEnabled && imp.textureShape == TextureImporterShape.Texture2D;
        }

        protected override void Change(TextureImporter imp, string path, FixContext ctx) => imp.mipmapEnabled = true;
    }

    public sealed class TextureNpotFix : TextureImporterFix
    {
        public override string Id => "tex.npot";
        public override string Title => "Rescale to the nearest power of two";
        public override string Why =>
            "Block compression works on 4x4 pixel blocks. With a size that is not a multiple of 4, Unity keeps the texture " +
            "uncompressed. Rescaling at import (the source file is untouched) makes compression possible. " +
            "The image is stretched slightly: check it still looks right.";

        protected override bool Needs(TextureImporter imp, string path, FixContext ctx, out string line)
        {
            line = null;
            var tex = AssetDatabase.LoadAssetAtPath<Texture2D>(path);
            if (tex == null) return false;
            bool bad = tex.width % 4 != 0 || tex.height % 4 != 0;
            if (!bad || imp.npotScale != TextureImporterNPOTScale.None) return false;
            line = $"Non-Power-of-Two None -> To Nearest ({tex.width}x{tex.height} -> " +
                   $"{Mathf.ClosestPowerOfTwo(tex.width)}x{Mathf.ClosestPowerOfTwo(tex.height)})";
            return true;
        }

        protected override void Change(TextureImporter imp, string path, FixContext ctx) =>
            imp.npotScale = TextureImporterNPOTScale.ToNearest;
    }
}
