// 부서진 천체의 조각. 메시 하나에 모든 조각이 들어 있고, 조각마다 위치 · 회전을 배열로 받는다.
// 바깥면 = 원래 표면 그림, 잘린 면 = 지각 → 맨틀 → 핵 층과 빛나는 용암.
Shader "SolarVoyage/Chunks"
{
    Properties
    {
        _MainTex ("Albedo", 2D) = "white" {}
        _Tint ("Tint", Color) = (1,1,1,1)
    }
    SubShader
    {
        Tags { "RenderType"="Opaque" "RenderPipeline"="UniversalPipeline" "Queue"="Geometry" }
        HLSLINCLUDE
        #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
        #include "SVCommon.hlsl"
        #include "Impact.hlsl"
        TEXTURE2D(_MainTex); SAMPLER(sampler_MainTex);
        float4 _MainTex_ST, _Tint;
        float4 _ChunkPos[256];  // xyz 중심 (처음 자리 기준 옮긴 뒤), w 크기 배율
        float4 _ChunkRot[256];  // 쿼터니언
        float4 _ChunkSeed[256]; // 처음 중심
        float4 _Heat;           // x 안쪽 열 0 ~ 1, y 식은 정도 0 ~ 1, z 층이 있으면 1 (작은 소행성 0), w 맞은 곳 열
        float4 _Core;           // 천체 중심 (카메라 기준, m), w 반지름
        float4 _HitAt;
        float _Albedo, _ProcNoise, _NoiseScale, _Airless;
        struct A { float3 p : POSITION; float3 n : NORMAL; float2 id : TEXCOORD0; };
        struct V { float4 cs : SV_POSITION; float3 ws : TEXCOORD0; float3 os : TEXCOORD1; float3 n : TEXCOORD2; float2 id : TEXCOORD3; float3 no : TEXCOORD4; };
        float3 Rot(float4 q, float3 v) { float3 t = 2 * cross(q.xyz, v); return v + q.w * t + cross(q.xyz, t); }
        V vert(A a)
        {
            V o;
            int id = (int)(a.id.x + 0.5);
            float3 l = Rot(_ChunkRot[id], (a.p - _ChunkSeed[id].xyz) * _ChunkPos[id].w) + _ChunkPos[id].xyz;
            o.ws = TransformObjectToWorld(l);
            o.cs = TransformWorldToHClip(o.ws);
            o.os = a.p;
            o.no = a.n;
            o.n = normalize(TransformObjectToWorldDir(Rot(_ChunkRot[id], a.n), false));
            o.id = a.id;
            return o;
        }
        ENDHLSL
        Pass
        {
            Tags { "LightMode"="UniversalForward" }
            Cull Back
            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            TEXTURE3D(_SV_NoiseVol); SAMPLER(sampler_SV_NoiseVol);
            float Vol(float3 q) { return SAMPLE_TEXTURE3D_LOD(_SV_NoiseVol, sampler_SV_NoiseVol, q * 3.2, 0).r; }
            float4 frag(V i) : SV_Target
            {
                int id = (int)(i.id.x + 0.5);
                float3 N = normalize(i.n);
                float3 V0 = normalize(-i.ws);
                float3 q = i.os;
                float r = length(q);
                float3 dir = q / max(r, 1e-5);
                float outer = smoothstep(0.55, 0.9, i.id.y); // 1 = 원래 표면
                float seed = id * 3.17;

                // 원래 표면 그림 (경도 이음매에서 줄이 생기지 않게 미분을 바로잡는다)
                float2 uv = float2(atan2(dir.z, dir.x) / (2 * PI) + 0.5, asin(clamp(dir.y, -1, 1)) / PI + 0.5);
                float2 dx = ddx(uv), dy = ddy(uv);
                dx.x -= round(dx.x); dy.x -= round(dy.x);
                float3 surf = SAMPLE_TEXTURE2D_GRAD(_MainTex, sampler_MainTex, uv, dx, dy).rgb * _Tint.rgb;
                if (_ProcNoise > 0)
                {
                    float3 k = dir * _NoiseScale;
                    surf *= lerp(1.0, 0.55 + (SV_Fbm(k) * 0.65 + SV_Fbm(k * 4.1) * 0.35) * 0.9, _ProcNoise);
                }

                // 잘린 면: 거친 암석 + 깊이에 따른 층
                float rough = SV_Fbm(q * 9 + seed), fine = SV_Fbm(q * 31 - seed);
                float wr = r + (rough - 0.5) * 0.05;
                float3 crust = lerp(float3(0.20, 0.16, 0.13), float3(0.33, 0.28, 0.23), fine);
                float3 mantle = lerp(float3(0.16, 0.085, 0.05), float3(0.26, 0.16, 0.08), fine);
                float3 core = lerp(float3(0.30, 0.27, 0.24), float3(0.42, 0.38, 0.33), fine);
                float3 cut = lerp(core, mantle, smoothstep(0.53, 0.57, wr));
                cut = lerp(cut, crust, smoothstep(0.955, 0.975, wr));
                cut = lerp(surf * (0.45 + 0.5 * fine), cut, _Heat.z);
                float3 alb = lerp(cut, surf, outer);

                // 결 (잘린 면의 잔 굴곡)
                float e = 0.012;
                float3 g = (float3(Vol(q + float3(e, 0, 0)), Vol(q + float3(0, e, 0)), Vol(q + float3(0, 0, e))) - Vol(q)) / (e * 16);
                float3 gw = TransformObjectToWorldDir(Rot(_ChunkRot[id], g), false) / _Core.w;
                N = normalize(N - gw * lerp(1.5, 0.35, outer));

                float3 L = SV_SunDir(i.ws);
                float sun = SV_SunIntensity(i.ws);
                float3 col = alb * saturate(dot(N, L)) * sun * _SV_SunColor.rgb;
                col += alb * SV_FlashLight(i.ws, N);

                // 열: 깊을수록 뜨겁고, 겉부터 검게 굳으며 틈으로 빛이 샌다
                float deep = saturate((1.02 - wr) * 2.4);
                float temp = (0.30 + 0.62 * deep) * _Heat.x;
                float skin = smoothstep(_Heat.y * 1.35 - 0.45, _Heat.y * 1.35 + 0.05, SV_Fbm(q * 6.5 + seed * 2) * 0.75 + (1 - abs(SV_Noise(q * 13 + seed) * 2 - 1)) * 0.35);
                float glow = temp * lerp(0.30, 1, skin) * (1 - 0.35 * _Heat.y);
                float inner = glow * (1 - outer) * (0.8 + 0.35 * rough);
                // 바깥면: 금 간 자리와 맞은 쪽이 달아오른다
                float edge = saturate(1 - i.id.y) * 2;
                float hit = saturate(1 - length(dir - _HitAt.xyz) * 1.1) * _Heat.w;
                float outGlow = saturate(edge * 0.8 + hit * (0.5 + rough) - 0.1) * _Heat.x * 0.8;
                col += SV_Hot(lerp(inner, outGlow, outer));
                // 가운데 뜨거운 구름이 조각 안쪽을 비춘다
                float3 toC = _Core.xyz - i.ws;
                float dc = length(toC) / _Core.w;
                col += alb * float3(1.0, 0.40, 0.12) * saturate(dot(N, normalize(toC)) * 0.8 + 0.2) * _Heat.x * _Heat.z * 0.9 / (0.6 + dc * dc);
                return float4(col * _SV_Exposure, 1);
            }
            ENDHLSL
        }
        Pass
        {
            Tags { "LightMode"="DepthOnly" }
            ColorMask 0
            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment f
            half4 f() : SV_Target { return 0; }
            ENDHLSL
        }
    }
}
