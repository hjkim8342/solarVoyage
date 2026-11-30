// 화면 크기로 그리는 점 (천체가 너무 작아서 안 보일 때의 점, 별).
// 정점마다: 위치 = 점 중심 (카메라 기준), uv = 모서리 (-1~1), uv2.x = 반지름(px), color = HDR 색.
Shader "SolarVoyage/Points"
{
    Properties
    {
        _AtInfinity ("Draw at far plane (stars)", Float) = 0
        _Intensity ("Intensity", Float) = 1
        [Enum(UnityEngine.Rendering.CompareFunction)] _ZTest ("ZTest", Float) = 4
    }
    SubShader
    {
        Tags { "RenderType"="Transparent" "Queue"="Transparent+5" "RenderPipeline"="UniversalPipeline" }
        Pass
        {
            Tags { "LightMode"="UniversalForward" }
            Blend One One
            ZWrite Off
            ZTest [_ZTest]
            Cull Off
            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "SVCommon.hlsl"
            CBUFFER_START(UnityPerMaterial)
                float _AtInfinity, _Intensity, _ZTest;
            CBUFFER_END
            struct A { float4 p : POSITION; float2 uv : TEXCOORD0; float2 uv2 : TEXCOORD1; float4 color : COLOR; };
            struct V { float4 cs : SV_POSITION; float2 uv : TEXCOORD0; float4 color : COLOR; };
            V vert(A a)
            {
                V o;
                float4 c;
                if (_AtInfinity > 0.5)
                {
                    // 방향만 쓴다 (무한히 먼 별): w = 0 으로 투영하고 깊이는 가장 먼 곳.
                    float3 dirWS = mul((float3x3)UNITY_MATRIX_M, a.p.xyz);
                    float3 dirVS = mul((float3x3)UNITY_MATRIX_V, dirWS);
                    c = mul(UNITY_MATRIX_P, float4(dirVS, 0));
                    #if UNITY_REVERSED_Z
                        c.z = 0;
                    #else
                        c.z = c.w;
                    #endif
                }
                else
                {
                    c = TransformWorldToHClip(TransformObjectToWorld(a.p.xyz));
                }
                o.cs = c;
                o.cs.xy += SV_PixelToClip(a.uv * a.uv2.x, c);
                o.uv = a.uv;
                o.color = a.color;
                return o;
            }
            float4 frag(V i) : SV_Target
            {
                float r2 = dot(i.uv, i.uv);
                if (r2 > 1) discard;
                float g = exp(-r2 * 4.5);
                return float4(i.color.rgb * g * _Intensity * _SV_Exposure, 0);
            }
            ENDHLSL
        }
    }
}
