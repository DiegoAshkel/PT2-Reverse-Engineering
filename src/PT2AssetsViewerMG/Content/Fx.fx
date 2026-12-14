#if OPENGL
    #define SV_POSITION POSITION
    #define VS_SHADERMODEL vs_3_0
    #define PS_SHADERMODEL ps_3_0
#else
    #define VS_SHADERMODEL vs_4_0_level_9_1
    #define PS_SHADERMODEL ps_4_0_level_9_1
#endif

float4x4 ViewProj;
texture Tex;
sampler TexS = sampler_state { Texture = <Tex>; AddressU = Clamp; AddressV = Clamp; MinFilter = Linear; MagFilter = Linear; MipFilter = Linear; };

struct VSIn { float4 Pos : POSITION0; float4 Col : COLOR0; float2 Uv : TEXCOORD0; };
struct VSOut { float4 Pos : SV_POSITION; float4 Col : COLOR0; float2 Uv : TEXCOORD0; };

VSOut VS(VSIn i) { VSOut o; o.Pos = mul(i.Pos, ViewProj); o.Col = i.Col; o.Uv = i.Uv; return o; }

// Premultiplied output; the blend state (additive / brighten / darken / alpha) is chosen on the CPU.
float4 PS(VSOut i) : COLOR0
{
    float4 t = tex2D(TexS, i.Uv);
    float a = t.a * i.Col.a;
    return float4(t.rgb * i.Col.rgb * a, a);
}

technique Fx { pass P0 { VertexShader = compile VS_SHADERMODEL VS(); PixelShader = compile PS_SHADERMODEL PS(); } }
