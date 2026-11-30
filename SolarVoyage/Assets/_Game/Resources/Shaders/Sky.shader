// 하늘 배경: NASA SVS Deep Star Maps 2020 (은하수, 적도 좌표 J2000). 게임 방향 → 적도 → 적경 · 적위.
Shader "SolarVoyage/Sky"
{
    Properties
    {
        _MainTex ("Milky Way (equirect, equatorial)", 2D) = "black" {}
        _Exposure ("Exposure", Float) = 0.25
    }
    SubShader
    {
        Tags { "Queue"="Background" "RenderType"="Background" "RenderPipeline"="UniversalPipeline" }
        Cull Off ZWrite Off ZTest Always
        Pass
        {
            Tags { "LightMode"="UniversalForward" }
            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "SVCommon.hlsl"
            TEXTURE2D(_MainTex); SAMPLER(sampler_MainTex);
            float4x4 _SV_GameToEquatorial;
            float _Exposure;
            struct V { float4 cs : SV_POSITION; float3 dir : TEXCOORD0; };
            V vert(float4 p : POSITION)
            {
                V o;
                // 방향만 (무한히 먼 하늘). 다른 모든 것보다 먼저, 깊이 비교 없이 그린다 —
                // 아주 먼 천체의 깊이가 "끝"과 같아져도 하늘이 그 위를 덮지 않게.
                float3 dirVS = mul((float3x3)UNITY_MATRIX_V, p.xyz);
                o.cs = mul(UNITY_MATRIX_P, float4(dirVS, 0));
                #if UNITY_REVERSED_Z
                    o.cs.z = 0;
                #else
                    o.cs.z = o.cs.w;
                #endif
                o.dir = p.xyz;
                return o;
            }
            float4 frag(V i) : SV_Target
            {
                float3 d = normalize(i.dir);
                float3 q = mul((float3x3)_SV_GameToEquatorial, d);
                float ra = atan2(q.y, q.x);           // -π ~ π
                float dec = asin(clamp(q.z, -1, 1));
                // 지도 가운데 = 적경 0h, 적경은 왼쪽으로 커진다.
                float u = frac(0.5 - ra / (2 * PI));
                float v = 0.5 + dec / PI;
                float3 c = SAMPLE_TEXTURE2D_LOD(_MainTex, sampler_MainTex, float2(u, v), 0).rgb;
                return float4(c * _Exposure * _SV_Exposure, 1);
            }
            ENDHLSL
        }
    }
}
