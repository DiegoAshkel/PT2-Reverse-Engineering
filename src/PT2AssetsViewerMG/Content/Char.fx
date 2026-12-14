#if OPENGL
    #define SV_POSITION POSITION
    #define VS_SHADERMODEL vs_3_0
    #define PS_SHADERMODEL ps_3_0
#else
    #define VS_SHADERMODEL vs_4_0_level_9_1
    #define PS_SHADERMODEL ps_4_0_level_9_1
#endif

float4x4 ViewProj;
float3 EyePos;
float3 Light0Dir; float3 Light0Col;
float3 Light1Dir; float3 Light1Col;
float3 Ambient;
float AlphaRef;      // <0 : no alpha test
float UseAlpha;      // 1 = output texture alpha (blend)
float HasSpec;       // 1 = SpecTex is a specular mask
float SpecPower;
float SpecGain;
float HasEnv;        // 1 = EnvCube is bound
float HasOv;         // 1 = animated aging surface layer
float OvTime;
float2 OvPan1; float2 OvPan2;

texture Tex;
sampler TexS = sampler_state { Texture = <Tex>; AddressU = Wrap; AddressV = Wrap; MinFilter = Anisotropic; MagFilter = Linear; MipFilter = Linear; };
texture SpecTex;
sampler SpecS = sampler_state { Texture = <SpecTex>; AddressU = Wrap; AddressV = Wrap; MinFilter = Linear; MagFilter = Linear; MipFilter = Linear; };

texture EnvTex;
samplerCUBE EnvS = sampler_state { Texture = <EnvTex>; MinFilter = Linear; MagFilter = Linear; MipFilter = Linear; AddressU = Clamp; AddressV = Clamp; };
texture Ov1Tex;
sampler Ov1S = sampler_state { Texture = <Ov1Tex>; AddressU = Wrap; AddressV = Wrap; MinFilter = Linear; MagFilter = Linear; MipFilter = Linear; };
texture Ov2Tex;
sampler Ov2S = sampler_state { Texture = <Ov2Tex>; AddressU = Wrap; AddressV = Wrap; MinFilter = Linear; MagFilter = Linear; MipFilter = Linear; };

struct VSIn { float4 Pos : POSITION0; float3 Nrm : NORMAL0; float2 Uv : TEXCOORD0; };
struct VSOut { float4 Pos : SV_POSITION; float3 Nrm : TEXCOORD1; float3 WPos : TEXCOORD2; float2 Uv : TEXCOORD0; };

VSOut VS(VSIn i)
{
    VSOut o; o.Pos = mul(i.Pos, ViewProj); o.Nrm = i.Nrm; o.WPos = i.Pos.xyz; o.Uv = i.Uv; return o;
}

float4 PS(VSOut i) : COLOR0
{
    float4 t = tex2D(TexS, i.Uv);
    float outA = 1.0;
    if (AlphaRef >= 0)
    {
        // antialiased alpha test: sharpen the (bilinear) alpha around AlphaRef over ~1 pixel instead of a hard clip
        float fw = max(abs(ddx(t.a)) + abs(ddy(t.a)), 0.0001);
        outA = saturate((t.a - AlphaRef) / fw + 0.5);
        clip(outA - 0.004);
    }
    float3 V = normalize(EyePos - i.WPos);
    float3 N = normalize(i.Nrm); if (dot(N, V) < 0) N = -N;   // two-sided
    float3 lit = Ambient + Light0Col * saturate(dot(N, -Light0Dir)) + Light1Col * saturate(dot(N, -Light1Dir));
    float3 col = t.rgb * lit;
    if (HasSpec > 0.5)
    {
        float m = dot(tex2D(SpecS, i.Uv).rgb, float3(0.3, 0.59, 0.11));
        float3 H = normalize(-Light0Dir + V);
        float s = pow(saturate(dot(N, H)), SpecPower);
        float3 R = reflect(-V, N);
        float3 env = lerp(0.1, 1.0, saturate(R.y * 0.5 + 0.5)).xxx;   // fallback when no envmap is bound
        if (HasEnv > 0.5) env = texCUBE(EnvS, float3(R.x, R.z, R.y)).rgb;   // viewer (x,y,z) -> UE world (x,z,y)
        col += m * (s * 0.6 * SpecGain + env * 0.9) * float3(1.0, 0.97, 0.9);
    }
    if (HasOv > 0.5)
    {
        float4 o1 = tex2D(Ov1S, i.Uv + OvPan1 * OvTime), o2 = tex2D(Ov2S, i.Uv + OvPan2 * OvTime);
        float cov = saturate(sqrt(o1.a * o2.a) * 2.0);
        col += sqrt(o1.rgb * o2.rgb) * 1.0 * cov;
    }
    return float4(col, UseAlpha > 0.5 ? t.a : outA);
}

technique Char { pass P0 { VertexShader = compile VS_SHADERMODEL VS(); PixelShader = compile PS_SHADERMODEL PS(); } }
