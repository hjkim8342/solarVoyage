// 태양 코로나 · 빛 번짐 (화면을 향한 사각형, 더하기). 멀리서도 최소 크기를 유지해 밝은 별처럼 보인다.
Shader "SolarVoyage/Glow"
{
    Properties
    {
        _Color ("Color (HDR)", Color) = (1, 0.9, 0.75, 1)
        _WorldRadius ("World radius (m)", Float) = 7000000000
        _MinPixels ("Min radius (px)", Float) = 40
        _Falloff ("Falloff", Float) = 3
        _SunDim ("Dim when the Sun is near", Float) = 0
        _Pull ("Pull toward camera (radii)", Float) = 0
    }
    SubShader
    {
        Tags { "RenderType"="Transparent" "Queue"="Transparent+10" "RenderPipeline"="UniversalPipeline" }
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
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "SVCommon.hlsl"
            CBUFFER_START(UnityPerMaterial)
                float4 _Color;
                float _WorldRadius, _MinPixels, _Falloff, _SunDim, _Pull;
            CBUFFER_END
            struct A { float4 p : POSITION; float2 uv : TEXCOORD0; };
            struct V { float4 cs : SV_POSITION; float2 uv : TEXCOORD0; float scale : TEXCOORD1; };
            V vert(A a)
            {
                V o;
                float3 center = TransformObjectToWorld(float3(0, 0, 0));
                float4 c = TransformWorldToHClip(center);
                float2 corner = a.uv * 2 - 1;
                // 실제 크기 (클립 공간)
                float worldPx = _WorldRadius / max(c.w, 1e-3) * abs(UNITY_MATRIX_P[1][1]) * _ScreenParams.y * 0.5;
                float px = max(worldPx, _MinPixels);
                o.cs = c;
                o.cs.xy += SV_PixelToClip(corner * px, c);
                // 깊이: 중심 깊이로 (가려지면 사라진다). 뒤쪽 반은 태양 몸체가 가린다.
                if (_Pull > 0)
                {
                    // 표면 위의 빛: 둥근 땅에 반쯤 묻히지 않게 깊이만 카메라 쪽으로 당긴다
                    float rw = px * c.w / (abs(UNITY_MATRIX_P[1][1]) * _ScreenParams.y * 0.5) * _Pull;
                    float d = length(center);
                    float4 c2 = TransformWorldToHClip(center * max(1 - rw / d, 0.05));
                    o.cs.z = c2.z / c2.w * c.w;
                }
                o.uv = corner;
                o.scale = worldPx / px;
                return o;
            }
            float4 frag(V i) : SV_Target
            {
                float r = length(i.uv);
                if (r > 1) discard;
                float g = exp(-r * _Falloff * 2.5) * 1.2 + pow(saturate(1 - r), 6) * 0.6;
                float edge = 1 - r * r;
                g *= edge * edge; // 사각형 끝에서 빛이 끊겨 테두리가 보이지 않게
                g *= lerp(1, 0.22, _SunDim * SV_SunNear());
                return float4(_Color.rgb * g * _SV_Exposure, 0);
            }
            ENDHLSL
        }
    }
}
