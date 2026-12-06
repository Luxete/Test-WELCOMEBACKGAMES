#ifndef WBG_RSUV_INCLUDED
#define WBG_RSUV_INCLUDED

// =====================================================================================================================
// RSUV = Renderer Shader User Value  -  shader side of WBG.TechArt.RSUV (Assets/Scripts/Runtime/TechArt/RSUV.cs)
//
// Every MeshRenderer / SkinnedMeshRenderer carries one 32-bit uint (RSUV.Set... in C#). URP exposes it as
// unity_RendererUserValue, inside the per-object constant buffer (UnityPerDraw): renderers sharing ONE material keep
// the SRP Batcher and still get their own values.
//
// Include this file AFTER Core.hlsl (it needs unity_RendererUserValue):
//     #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
//     #include "Assets/Shader/HLSL/RSUV.hlsl"
//
// Every decoder below matches an encoder in RSUV.cs. Bit layouts:
//     float   : asfloat(v)
//     Vector2 : x bits 0-15, y bits 16-31                 (16 bits each, range [min,max])
//     Vector3 : x bits 0-10, y bits 11-21, z bits 22-31   (11/11/10 bits, range [min,max])
//     Vector4 : x,y,z,w = bytes 0,1,2,3                   (8 bits each, range [min,max])
//     Color   : r,g,b,a = bytes 0,1,2,3                   (authored/gamma value, see RSUV_ToLinear)
// =====================================================================================================================

// The raw value of the current renderer (0 in the Shader Graph preview, which has no renderer).
uint RSUV_Value()
{
#if defined(SHADERGRAPH_PREVIEW)
    return 0u;
#else
    return unity_RendererUserValue;
#endif
}

// ---- bit fields ----------------------------------------------------------------------------------------------------

uint RSUV_Mask(uint bits)
{
    return bits >= 32u ? 0xFFFFFFFFu : ((1u << bits) - 1u);
}

uint RSUV_Bits(uint v, uint offset, uint bits)
{
    return (v >> offset) & RSUV_Mask(bits);
}

// [0,1] on N bits
float RSUV_Norm(uint v, uint offset, uint bits)
{
    return (float)RSUV_Bits(v, offset, bits) / (float)RSUV_Mask(bits);
}

float RSUV_Range(uint v, uint offset, uint bits, float mn, float mx)
{
    return lerp(mn, mx, RSUV_Norm(v, offset, bits));
}

bool RSUV_Bool(uint v, uint bit)
{
    return ((v >> bit) & 1u) != 0u;
}

// ---- whole values --------------------------------------------------------------------------------------------------

float RSUV_Float(uint v)
{
    return asfloat(v);
}

float2 RSUV_Vector2(uint v, float mn, float mx)
{
    return lerp(mn.xx, mx.xx, float2(RSUV_Norm(v, 0u, 16u), RSUV_Norm(v, 16u, 16u)));
}

float3 RSUV_Vector3(uint v, float mn, float mx)
{
    return lerp(mn.xxx, mx.xxx, float3(RSUV_Norm(v, 0u, 11u), RSUV_Norm(v, 11u, 11u), RSUV_Norm(v, 22u, 10u)));
}

float4 RSUV_Vector4(uint v, float mn, float mx)
{
    return lerp(mn.xxxx, mx.xxxx, float4(RSUV_Norm(v, 0u, 8u), RSUV_Norm(v, 8u, 8u), RSUV_Norm(v, 16u, 8u), RSUV_Norm(v, 24u, 8u)));
}

// RGBA bytes -> 0..1. The bytes hold the colour as authored (gamma): use RSUV_ToLinear for lighting in a linear project.
float4 RSUV_Color(uint v)
{
    return float4(RSUV_Bits(v, 0u, 8u), RSUV_Bits(v, 8u, 8u), RSUV_Bits(v, 16u, 8u), RSUV_Bits(v, 24u, 8u)) / 255.0;
}

float3 RSUV_ToLinear(float3 c)
{
    float3 lo = c / 12.92;
    float3 hi = pow(max((c + 0.055) / 1.055, 0.0), 2.4);
    return lerp(hi, lo, step(c, 0.04045));
}

// ---- sequential reader (mirror of RSUV.Begin()...  /  RSUV.Read(...) in C#) ----------------------------------------
//     uint c = 0u;  float3 tint = RSUV_ReadColor24(v, c);  float damage = RSUV_ReadNorm(v, c, 8u);  bool sel = RSUV_ReadBool(v, c);

uint RSUV_ReadBits(uint v, inout uint cursor, uint bits)
{
    uint r = RSUV_Bits(v, cursor, bits);
    cursor += bits;
    return r;
}

float RSUV_ReadNorm(uint v, inout uint cursor, uint bits)
{
    float r = RSUV_Norm(v, cursor, bits);
    cursor += bits;
    return r;
}

float RSUV_ReadRange(uint v, inout uint cursor, uint bits, float mn, float mx)
{
    return lerp(mn, mx, RSUV_ReadNorm(v, cursor, bits));
}

bool RSUV_ReadBool(uint v, inout uint cursor)
{
    bool r = RSUV_Bool(v, cursor);
    cursor += 1u;
    return r;
}

// RGB on N bits per channel (mirror of RSUV.Begin().Color(c, N)). Gamma values: use RSUV_ToLinear() in a linear project.
float3 RSUV_ReadColor(uint v, inout uint cursor, uint bitsPerChannel)
{
    float r = RSUV_ReadNorm(v, cursor, bitsPerChannel);
    float g = RSUV_ReadNorm(v, cursor, bitsPerChannel);
    float b = RSUV_ReadNorm(v, cursor, bitsPerChannel);
    return float3(r, g, b);
}

float3 RSUV_ReadColor24(uint v, inout uint cursor)
{
    float r = (float)RSUV_ReadBits(v, cursor, 8u) / 255.0;
    float g = (float)RSUV_ReadBits(v, cursor, 8u) / 255.0;
    float b = (float)RSUV_ReadBits(v, cursor, 8u) / 255.0;
    return float3(r, g, b);
}

// ---- hash (same function as RSUV.Hash in C#): stable pseudo-random per object, no extra data needed -------------------

uint RSUV_Hash(uint x)
{
    x = x * 747796405u + 2891336453u;
    x = ((x >> ((x >> 28u) + 4u)) ^ x) * 277803737u;
    return (x >> 22u) ^ x;
}

float RSUV_Hash01(uint x)
{
    return (float)(RSUV_Hash(x) >> 8u) * (1.0 / 16777216.0);
}

// True when this renderer has a non-zero user value, i.e. RSUV.Set was called on it (0 = never set / cleared).
bool RSUV_IsSet()
{
    return RSUV_Value() != 0u;
}

// ---- Shader Graph: Custom Function nodes (Type: File, this file). Name = the function without the _float suffix. ------
//     Shader Graph has no uint port, so offsets / bit counts are floats. Every function reads the CURRENT renderer.

void RSUV_SG_Norm_float(float Offset, float Bits, out float Out)
{
    Out = RSUV_Norm(RSUV_Value(), (uint)Offset, (uint)Bits);
}

void RSUV_SG_Bool_float(float Bit, out float Out)
{
    Out = RSUV_Bool(RSUV_Value(), (uint)Bit) ? 1.0 : 0.0;
}

void RSUV_SG_Color24_float(float Offset, out float3 Out)
{
    uint c = (uint)Offset;
    Out = RSUV_ReadColor24(RSUV_Value(), c);
}

void RSUV_SG_Color_float(out float4 Out)
{
    Out = RSUV_Color(RSUV_Value());
}

void RSUV_SG_Float_float(out float Out)
{
    Out = RSUV_Float(RSUV_Value());
}

void RSUV_SG_Hash01_float(out float Out)
{
    Out = RSUV_Hash01(RSUV_Value());
}

void RSUV_SG_Norm_half(half Offset, half Bits, out half Out)
{
    Out = (half)RSUV_Norm(RSUV_Value(), (uint)Offset, (uint)Bits);
}

void RSUV_SG_Bool_half(half Bit, out half Out)
{
    Out = RSUV_Bool(RSUV_Value(), (uint)Bit) ? 1.0h : 0.0h;
}

void RSUV_SG_Color24_half(half Offset, out half3 Out)
{
    uint c = (uint)Offset;
    Out = (half3)RSUV_ReadColor24(RSUV_Value(), c);
}

void RSUV_SG_Hash01_half(out half Out)
{
    Out = (half)RSUV_Hash01(RSUV_Value());
}

void RSUV_SG_ColorBits_float(float Offset, float BitsPerChannel, out float3 Out)
{
    uint c = (uint) Offset;
    Out = RSUV_ReadColor(RSUV_Value(), c, (uint) BitsPerChannel);
}

void RSUV_SG_IsSet_float(out float Out)
{
    Out = RSUV_IsSet() ? 1.0 : 0.0;
}

void RSUV_SG_IsSet_half(out half Out)
{
    Out = RSUV_IsSet() ? 1.0h : 0.0h;
}

#endif // WBG_RSUV_INCLUDED
