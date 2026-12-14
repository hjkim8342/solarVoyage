// 소행성 (MPC 약 159만 개). 위치는 컴퓨트 셰이더가 매 프레임 계산 (태양 중심, float).
Shader "SolarVoyage/Asteroids"
{
    Properties
    {
        _Intensity ("Intensity", Float) = 1
        _PixelRadius ("Pixel radius", Float) = 1.6
    }
    SubShader
    {
        Tags { "RenderType"="Transparent" "Queue"="Transparent+4" "RenderPipeline"="UniversalPipeline" }
        Pass
        {
            Tags { "LightMode"="UniversalForward" }
            Blend One One
            ZWrite Off
            ZTest LEqual
            Cull Off
            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma target 4.5
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "SVCommon.hlsl"
            StructuredBuffer<float4> _Positions; // xyz = 태양 중심 위치 (m), w = 절대 등급 H
            float3 _CamHelioHi, _CamHelioLo;      // 카메라 태양 중심 위치 (hi + lo)
            float _Intensity, _PixelRadius;
            float _SV_ShellRadius; // 터진 태양의 껍질 (m, 0 = 없음)
            struct V { float4 cs : SV_POSITION; float2 uv : TEXCOORD0; float b : TEXCOORD1; };
            static const float2 Corners[6] = { float2(-1,-1), float2(1,-1), float2(1,1), float2(-1,-1), float2(1,1), float2(-1,1) };
            V vert(uint id : SV_VertexID)
            {
                V o;
                uint idx = id / 6;
                float2 corner = Corners[id % 6];
                float4 p = _Positions[idx];
                float3 rel = (p.xyz - _CamHelioHi) - _CamHelioLo;
                float4 c = TransformWorldToHClip(rel);
                float distAu = length(rel) / 1.495978707e11;
                float sunAu = length(p.xyz) / 1.495978707e11;
                // 겉보기 등급 (위상 무시) → 밝기
                float mag = p.w + 5 * log10(max(distAu * sunAu, 1e-9));
                // 실제 등급보다 완만하게 (보기 좋게): 멀리서는 수많은 점이 모여 빛나는 띠, 가까이서는 하나씩 밝게.
                float b = pow(10, -0.25 * (mag - 13.0));
                float px = _PixelRadius * clamp(sqrt(b), 1, 2.5);
                o.cs = c;
                o.cs.xy += SV_PixelToClip(corner * px, c);
                o.uv = corner;
                o.b = min(b, 6) * 0.45;
                if (b < 0.0004 || length(p.xyz) < _SV_ShellRadius) o.cs = float4(0, 0, -10, 1); // 너무 어두우면 버림
                return o;
            }
            float4 frag(V i) : SV_Target
            {
                float r2 = dot(i.uv, i.uv);
                if (r2 > 1) discard;
                float g = exp(-r2 * 4);
                return float4(float3(1.0, 0.93, 0.82) * g * i.b * _Intensity * _SV_Exposure, 0);
            }
            ENDHLSL
        }
    }
}
