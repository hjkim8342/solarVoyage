// 지구 구름 층 (표면보다 조금 큰 구). 낮 쪽만 밝고, 가장자리로 갈수록 대기에 묻힌다.
Shader "SolarVoyage/Clouds"
{
    Properties
    {
        _CloudTex ("Clouds", 2D) = "black" {}
        _Offset ("U offset", Float) = 0
        _Opacity ("Opacity", Float) = 0.95
        _HitCount ("Hits", Float) = 0
        _Fade ("Fade (evaporated)", Float) = 1
    }
    SubShader
    {
        Tags { "RenderType"="Transparent" "Queue"="Transparent-20" "RenderPipeline"="UniversalPipeline" }
        Pass
        {
            Tags { "LightMode"="UniversalForward" }
            Blend SrcAlpha OneMinusSrcAlpha
            ZWrite Off
            Cull Back
            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "SVCommon.hlsl"
            #include "Impact.hlsl"
            TEXTURE2D(_CloudTex); SAMPLER(sampler_CloudTex);
            CBUFFER_START(UnityPerMaterial)
                float _Offset, _Opacity, _Fade;
            CBUFFER_END
            struct A { float4 p : POSITION; float3 n : NORMAL; float2 uv : TEXCOORD0; };
            struct V { float4 cs : SV_POSITION; float2 uv : TEXCOORD0; float3 ws : TEXCOORD1; float3 n : TEXCOORD2; float3 os : TEXCOORD3; };
            V vert(A a)
            {
                V o;
                VertexPositionInputs p = GetVertexPositionInputs(a.p.xyz);
                o.cs = p.positionCS; o.ws = p.positionWS;
                o.n = TransformObjectToWorldNormal(a.n);
                o.uv = a.uv; o.os = a.p.xyz;
                return o;
            }
            float4 frag(V i) : SV_Target
            {
                float c = SAMPLE_TEXTURE2D(_CloudTex, sampler_CloudTex, i.uv + float2(_Offset, 0)).r;
                float3 N = normalize(i.n);
                float3 L = SV_SunDir(i.ws);
                float ndl = dot(N, L);
                float lit = saturate(ndl) * smoothstep(-0.05, 0.1, ndl);
                float mu = saturate(dot(N, normalize(-i.ws)));
                float3 col = c * (lit * 1.05 + 0.01) * SV_SunIntensity(i.ws) * _SV_SunColor.rgb;
                // 해질녘 붉은 기운
                col *= lerp(float3(1, 0.55, 0.35), 1, smoothstep(0.0, 0.25, ndl));
                col += c * SV_FlashLight(i.ws, N);
                float keep = _Fade;
                if (_HitCount > 0) keep *= 1 - SV_Cleared(normalize(i.os));
                float a = c * keep * _Opacity * smoothstep(0.0, 0.08, mu + 0.02);
                return float4(col * _SV_Exposure, a); // 색은 a로 섞는다
            }
            ENDHLSL
        }
    }
}
