using System;
using System.Collections.Generic;
using System.Text;
using UnityEngine;

namespace WBG.TechArt
{
    /// <summary>
    /// RSUV = Renderer Shader User Value: ONE 32-bit unsigned integer stored on each renderer (MeshRenderer or
    /// SkinnedMeshRenderer) and read in the shader as <c>unity_RendererUserValue</c> (URP).
    ///
    /// Why it matters: the value lives in the per-object constant buffer (UnityPerDraw), so renderers that share ONE
    /// material keep the SRP Batcher and still look different. No MaterialPropertyBlock (which disables SRP batching) and
    /// no material instance per object.
    ///
    /// Limits: 32 bits for everything (so values are quantized), per renderer (not per material slot), URP only.
    /// Shader side: Assets/Shader/HLSL/RSUV.hlsl decodes exactly the layouts written here.
    ///
    /// Three levels of use:
    ///   1. Whole value:  RSUV.SetColor(r, c), RSUV.SetFloat(r, f), RSUV.SetVector2/3/4(r, v)   (all 32 bits)
    ///   2. Shared bits:  RSUV.Begin().Color24(c).Norm(damage, 7).Bool(selected)  or  RSUV.SetNorm(r, offset, bits, t)
    ///   3. Many objects: RSUV.SetEach / Randomize / SetNormRamp / SetNormRandom
    /// </summary>
    public static class RSUV
    {
        public const int TotalBits = 32;

        // =====================================================================================================
        // 1. Read / write on renderers
        // =====================================================================================================

        /// <summary>Only MeshRenderer and SkinnedMeshRenderer expose the user value.</summary>
        public static bool IsSupported(Renderer renderer) => renderer is MeshRenderer || renderer is SkinnedMeshRenderer;

        /// <summary>Writes the raw 32 bits. Returns false when the renderer is null or of an unsupported type.</summary>
        public static bool Set(Renderer renderer, uint value)
        {
            if (renderer == null) return false;
            if (renderer is MeshRenderer mesh) { mesh.SetShaderUserValue(value); return true; }
            if (renderer is SkinnedMeshRenderer skinned) { skinned.SetShaderUserValue(value); return true; }
            return false;
        }

        /// <summary>Reads the raw 32 bits (0 when null or unsupported).</summary>
        public static uint Get(Renderer renderer)
        {
            if (renderer == null) return 0u;
            if (renderer is MeshRenderer mesh) return mesh.GetShaderUserValue();
            if (renderer is SkinnedMeshRenderer skinned) return skinned.GetShaderUserValue();
            return 0u;
        }

        public static void Clear(Renderer renderer) => Set(renderer, 0u);

        /// <summary>Read-modify-write: <c>RSUV.Modify(r, v => RSUV.WithNorm(v, 8, 8, damage))</c>.</summary>
        public static bool Modify(Renderer renderer, Func<uint, uint> edit) => Set(renderer, edit(Get(renderer)));

        // =====================================================================================================
        // 2. Whole value (uses all 32 bits)  -  float, Vector2, Vector3, Vector4, Color
        // =====================================================================================================

        // float: raw IEEE-754 bits.                      HLSL: asfloat(v)
        public static uint FromFloat(float value) => unchecked((uint)BitConverter.SingleToInt32Bits(value));
        public static float ToFloat(uint packed) => BitConverter.Int32BitsToSingle(unchecked((int)packed));

        // Vector2: x = bits 0-15, y = bits 16-31 (16 bits each, range [min, max]).
        public static uint FromVector2(Vector2 v, float min = 0f, float max = 1f)
        {
            uint p = WithRange(0u, 0, 16, v.x, min, max);
            return WithRange(p, 16, 16, v.y, min, max);
        }

        public static Vector2 ToVector2(uint packed, float min = 0f, float max = 1f) =>
            new Vector2(GetRange(packed, 0, 16, min, max), GetRange(packed, 16, 16, min, max));

        // Vector3: x = bits 0-10, y = bits 11-21 (11 bits each), z = bits 22-31 (10 bits). Range [min, max].
        public static uint FromVector3(Vector3 v, float min = 0f, float max = 1f)
        {
            uint p = WithRange(0u, 0, 11, v.x, min, max);
            p = WithRange(p, 11, 11, v.y, min, max);
            return WithRange(p, 22, 10, v.z, min, max);
        }

        public static Vector3 ToVector3(uint packed, float min = 0f, float max = 1f) =>
            new Vector3(GetRange(packed, 0, 11, min, max), GetRange(packed, 11, 11, min, max), GetRange(packed, 22, 10, min, max));

        // Vector4: x,y,z,w = 8 bits each (bits 0-7, 8-15, 16-23, 24-31). Range [min, max].
        public static uint FromVector4(Vector4 v, float min = 0f, float max = 1f)
        {
            uint p = WithRange(0u, 0, 8, v.x, min, max);
            p = WithRange(p, 8, 8, v.y, min, max);
            p = WithRange(p, 16, 8, v.z, min, max);
            return WithRange(p, 24, 8, v.w, min, max);
        }

        public static Vector4 ToVector4(uint packed, float min = 0f, float max = 1f) =>
            new Vector4(GetRange(packed, 0, 8, min, max), GetRange(packed, 8, 8, min, max),
                GetRange(packed, 16, 8, min, max), GetRange(packed, 24, 8, min, max));

        // Color: RGBA, 8 bits each (r = bits 0-7 ... a = bits 24-31). Values are clamped to [0,1] (no HDR) and
        // stored as the colour you author (gamma / sRGB). In a linear project, convert in the shader: RSUV_ToLinear().
        public static uint FromColor32(Color32 c) =>
            (uint)c.r | ((uint)c.g << 8) | ((uint)c.b << 16) | ((uint)c.a << 24);

        public static uint FromColor(Color c) => FromColor32(c);

        public static Color32 ToColor32(uint packed) =>
            new Color32((byte)(packed & 0xFFu), (byte)((packed >> 8) & 0xFFu), (byte)((packed >> 16) & 0xFFu), (byte)(packed >> 24));

        public static Color ToColor(uint packed) => ToColor32(packed);

        // ---- the same, directly on a renderer -------------------------------------------------------------

        public static bool SetFloat(Renderer r, float v) => Set(r, FromFloat(v));
        public static float GetFloat(Renderer r) => ToFloat(Get(r));

        public static bool SetVector2(Renderer r, Vector2 v, float min = 0f, float max = 1f) => Set(r, FromVector2(v, min, max));
        public static Vector2 GetVector2(Renderer r, float min = 0f, float max = 1f) => ToVector2(Get(r), min, max);

        public static bool SetVector3(Renderer r, Vector3 v, float min = 0f, float max = 1f) => Set(r, FromVector3(v, min, max));
        public static Vector3 GetVector3(Renderer r, float min = 0f, float max = 1f) => ToVector3(Get(r), min, max);

        public static bool SetVector4(Renderer r, Vector4 v, float min = 0f, float max = 1f) => Set(r, FromVector4(v, min, max));
        public static Vector4 GetVector4(Renderer r, float min = 0f, float max = 1f) => ToVector4(Get(r), min, max);

        public static bool SetColor(Renderer r, Color c) => Set(r, FromColor(c));
        public static Color GetColor(Renderer r) => ToColor(Get(r));

        // =====================================================================================================
        // 3. Bit fields (several values share the 32 bits)
        //    WithX(packed, ...) returns a modified copy; GetX(packed, ...) reads. Same names exist on a Renderer.
        // =====================================================================================================

        static uint Mask(int bits) => bits >= 32 ? uint.MaxValue : (1u << bits) - 1u;

        static void CheckField(int offset, int bits)
        {
            if (bits < 1 || offset < 0 || offset + bits > TotalBits)
                throw new ArgumentOutOfRangeException(nameof(bits),
                    $"RSUV field out of range: offset {offset} + {bits} bit(s) does not fit in {TotalBits} bits.");
        }

        /// <summary>Raw unsigned integer field (ids, palette index, enum value...). Extra high bits are dropped.</summary>
        public static uint WithBits(uint packed, int offset, int bits, uint field)
        {
            CheckField(offset, bits);
            uint mask = Mask(bits) << offset;
            return (packed & ~mask) | ((field << offset) & mask);
        }

        public static uint GetBits(uint packed, int offset, int bits)
        {
            CheckField(offset, bits);
            return (packed >> offset) & Mask(bits);
        }

        /// <summary>[0,1] -> integer on N bits (rounded). NaN counts as 0.</summary>
        public static uint Quantize(float t01, int bits)
        {
            if (bits < 1 || bits > TotalBits) throw new ArgumentOutOfRangeException(nameof(bits));
            if (!(t01 > 0f)) t01 = 0f;
            if (t01 > 1f) t01 = 1f;
            return (uint)Math.Round((double)t01 * Mask(bits));
        }

        public static float Dequantize(uint q, int bits)
        {
            if (bits < 1 || bits > TotalBits) throw new ArgumentOutOfRangeException(nameof(bits));
            return (float)((double)(q & Mask(bits)) / Mask(bits));
        }

        /// <summary>A value in [0,1] on N bits (8 bits = 256 steps, plenty for damage / dissolve / intensity).</summary>
        public static uint WithNorm(uint packed, int offset, int bits, float t01) =>
            WithBits(packed, offset, bits, Quantize(t01, bits));

        public static float GetNorm(uint packed, int offset, int bits) =>
            Dequantize(GetBits(packed, offset, bits), bits);

        /// <summary>A value in [min, max] on N bits.</summary>
        public static uint WithRange(uint packed, int offset, int bits, float value, float min, float max) =>
            WithNorm(packed, offset, bits, Mathf.InverseLerp(min, max, value));

        public static float GetRange(uint packed, int offset, int bits, float min, float max) =>
            Mathf.Lerp(min, max, GetNorm(packed, offset, bits));

        public static uint WithBool(uint packed, int bit, bool value) => WithBits(packed, bit, 1, value ? 1u : 0u);
        public static bool GetBool(uint packed, int bit) => GetBits(packed, bit, 1) != 0u;

        // ---- the same, directly on a renderer (other fields are kept) ---------------------------------------

        public static bool SetBits(Renderer r, int offset, int bits, uint field) => Set(r, WithBits(Get(r), offset, bits, field));
        public static uint GetBits(Renderer r, int offset, int bits) => GetBits(Get(r), offset, bits);

        public static bool SetNorm(Renderer r, int offset, int bits, float t01) => Set(r, WithNorm(Get(r), offset, bits, t01));
        public static float GetNorm(Renderer r, int offset, int bits) => GetNorm(Get(r), offset, bits);

        public static bool SetRange(Renderer r, int offset, int bits, float value, float min, float max) =>
            Set(r, WithRange(Get(r), offset, bits, value, min, max));

        public static float GetRange(Renderer r, int offset, int bits, float min, float max) =>
            GetRange(Get(r), offset, bits, min, max);

        public static bool SetBool(Renderer r, int bit, bool value) => Set(r, WithBool(Get(r), bit, value));
        public static bool GetBool(Renderer r, int bit) => GetBool(Get(r), bit);

        // =====================================================================================================
        // 4. Sequential Writer / Reader  -  no offsets to count by hand
        //    The shader reads the same fields in the same order (RSUV_Read* in RSUV.hlsl).
        //    uint v = RSUV.Begin().Bits(paletteIndex, 8).Norm(damage).Norm(dissolve).Bool(selected);   // 8+8+8+1 = 25 of 32 bits
        // =====================================================================================================

        public static Writer Begin(uint initial = 0u) => new Writer(initial, 0);
        public static Reader Read(uint packed) => new Reader(packed);

        /// <summary>Immutable, chainable. Implicitly converts to uint. Throws if more than 32 bits are written.</summary>
        public readonly struct Writer
        {
            public readonly uint Value;
            public readonly int Cursor;

            internal Writer(uint value, int cursor) { Value = value; Cursor = cursor; }

            public int BitsLeft => TotalBits - Cursor;

            public Writer Bits(uint field, int bits) => new Writer(WithBits(Value, Cursor, bits, field), Cursor + bits);
            public Writer Norm(float t01, int bits = 8) => new Writer(WithNorm(Value, Cursor, bits, t01), Cursor + bits);

            public Writer Range(float value, float min, float max, int bits = 8) =>
                new Writer(WithRange(Value, Cursor, bits, value, min, max), Cursor + bits);

            public Writer Bool(bool value) => new Writer(WithBool(Value, Cursor, value), Cursor + 1);

            /// <summary>RGB, 8 bits each (24 bits). Alpha is ignored.</summary>
            public Writer Color24(Color c)
            {
                Color32 b = c;
                return Bits(b.r, 8).Bits(b.g, 8).Bits(b.b, 8);
            }

            /// <summary>RGB on N bits per channel (3N bits). 6 bits = 18 bits, 64 levels per channel. Alpha is ignored.</summary>
            public Writer Color(Color c, int bitsPerChannel) => Norm(c.r, bitsPerChannel).Norm(c.g, bitsPerChannel).Norm(c.b, bitsPerChannel);

            /// <summary>Leave bits untouched (reserved for later).</summary>
            public Writer Skip(int bits)
            {
                CheckField(Cursor, bits);
                return new Writer(Value, Cursor + bits);
            }

            public static implicit operator uint(Writer w) => w.Value;
        }

        /// <summary>Mirror of <see cref="Writer"/>: read the fields back in the same order.</summary>
        public struct Reader
        {
            readonly uint _value;
            int _cursor;

            internal Reader(uint value) { _value = value; _cursor = 0; }

            public int Cursor => _cursor;

            public uint Bits(int bits) { uint r = GetBits(_value, _cursor, bits); _cursor += bits; return r; }
            public float Norm(int bits = 8) { float r = GetNorm(_value, _cursor, bits); _cursor += bits; return r; }

            public float Range(float min, float max, int bits = 8)
            {
                float r = GetRange(_value, _cursor, bits, min, max);
                _cursor += bits;
                return r;
            }

            public bool Bool() { bool r = GetBool(_value, _cursor); _cursor += 1; return r; }

            public Color Color24()
            {
                float r = Bits(8) / 255f, g = Bits(8) / 255f, b = Bits(8) / 255f;
                return new Color(r, g, b, 1f);
            }

            /// <summary>Mirror of Writer.Color: RGB on N bits per channel.</summary>
            public Color Color(int bitsPerChannel) { float r = Norm(bitsPerChannel), g = Norm(bitsPerChannel), b = Norm(bitsPerChannel); return new Color(r, g, b, 1f); }

            public void Skip(int bits) { CheckField(_cursor, bits); _cursor += bits; }
        }

        // =====================================================================================================
        // 5. Many objects (the 100 independent objects of Part B)
        // =====================================================================================================

        /// <summary>Same raw value on every renderer. Returns how many were written.</summary>
        public static int SetAll(IEnumerable<Renderer> renderers, uint value)
        {
            int n = 0;
            foreach (var r in renderers) if (Set(r, value)) n++;
            return n;
        }

        /// <summary>One value per renderer: <c>RSUV.SetEach(list, (i, r) => RSUV.FromFloat(i))</c>.</summary>
        public static int SetEach(IReadOnlyList<Renderer> renderers, Func<int, Renderer, uint> valueOf)
        {
            int n = 0;
            for (int i = 0; i < renderers.Count; i++)
                if (Set(renderers[i], valueOf(i, renderers[i]))) n++;
            return n;
        }

        /// <summary>Same raw value on every renderer under a root.</summary>
        public static int SetInChildren(GameObject root, uint value, bool includeInactive = true) =>
            SetAll(root.GetComponentsInChildren<Renderer>(includeInactive), value);

        /// <summary>
        /// Reproducible random values: the same seed always gives the same 100 objects. make(rng, index) builds the value.
        /// </summary>
        public static int Randomize(IReadOnlyList<Renderer> renderers, int seed, Func<System.Random, int, uint> make)
        {
            var rng = new System.Random(seed);
            int n = 0;
            for (int i = 0; i < renderers.Count; i++)
                if (Set(renderers[i], make(rng, i))) n++;
            return n;
        }

        /// <summary>Field in [0,1] going linearly from 'from' (first renderer) to 'to' (last). Other fields are kept.</summary>
        public static int SetNormRamp(IReadOnlyList<Renderer> renderers, int offset, int bits, float from, float to)
        {
            int n = 0, last = Math.Max(1, renderers.Count - 1);
            for (int i = 0; i < renderers.Count; i++)
                if (SetNorm(renderers[i], offset, bits, Mathf.Lerp(from, to, (float)i / last))) n++;
            return n;
        }

        /// <summary>Field with a random value in [min, max] per renderer. Other fields are kept.</summary>
        public static int SetNormRandom(IReadOnlyList<Renderer> renderers, int offset, int bits, float min, float max, int seed)
        {
            var rng = new System.Random(seed);
            int n = 0;
            for (int i = 0; i < renderers.Count; i++)
                if (SetNorm(renderers[i], offset, bits, Mathf.Lerp(min, max, (float)rng.NextDouble()))) n++;
            return n;
        }

        /// <summary>Random colour in HSV ranges (nicer than random RGB: no muddy greys).</summary>
        public static Color RandomColor(System.Random rng, float hueMin = 0f, float hueMax = 1f,
            float satMin = 0.5f, float satMax = 1f, float valMin = 0.6f, float valMax = 1f)
        {
            float h = Mathf.Lerp(hueMin, hueMax, (float)rng.NextDouble());
            float s = Mathf.Lerp(satMin, satMax, (float)rng.NextDouble());
            float v = Mathf.Lerp(valMin, valMax, (float)rng.NextDouble());
            return Color.HSVToRGB(Mathf.Repeat(h, 1f), s, v);
        }

        // =====================================================================================================
        // 6. Hash: a stable pseudo-random number from an id, so the shader can vary an object (noise offset, phase...)
        //    without storing anything but a seed. Same function in RSUV.hlsl (RSUV_Hash).
        // =====================================================================================================

        public static uint Hash(uint x)
        {
            unchecked
            {
                x = x * 747796405u + 2891336453u;
                x = ((x >> (int)((x >> 28) + 4u)) ^ x) * 277803737u;
                return (x >> 22) ^ x;
            }
        }

        /// <summary>[0,1) from a 32-bit value (24 bits of precision).</summary>
        public static float Hash01(uint x) => (Hash(x) >> 8) * (1f / 16777216f);

        // =====================================================================================================
        // 7. Debug
        // =====================================================================================================

        /// <summary>"0x9A3C00FF  10011010 00111100 00000000 11111111" (byte 3 ... byte 0).</summary>
        public static string Describe(uint packed)
        {
            var sb = new StringBuilder(48);
            sb.Append("0x").Append(packed.ToString("X8")).Append("  ");
            for (int b = 3; b >= 0; b--)
            {
                sb.Append(Convert.ToString((packed >> (b * 8)) & 0xFFu, 2).PadLeft(8, '0'));
                if (b > 0) sb.Append(' ');
            }
            return sb.ToString();
        }
    }
}
