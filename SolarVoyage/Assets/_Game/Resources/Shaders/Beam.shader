// 레이저 빛줄기: 두 점을 잇는 띠 (화면에서 늘 정면). 메시 없이 꼭짓점 번호로 그린다.
Shader "SolarVoyage/Beam"
{
    SubShader
    {
        Tags { "RenderType"="Transparent" "Queue"="Transparent+15" "RenderPipeline"="UniversalPipeline" }
        Pass
        {
            Tags { "LightMode"="UniversalForward" }
            Blend One One
            ZWrite Off
            ZTest LEqual
            Cull Off
            HLSLPROGRAM
            #pragma target 4.5
            #pragma vertex vert
            #pragma fragment frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "SVCommon.hlsl"
            float4 _From[8];
            float4 _To;      // w = 세기
            float4 _Color;
            float4 _Width;   // x 시작 굵기 (m), y 끝 굵기 (m), z 최소 굵기 (px)
            float _Clock;
            struct V { float4 cs : SV_POSITION; float2 uv : TEXCOORD0; };
            V vert(uint vid : SV_VertexID)
            {
                static const float2 C[6] = { float2(0, -1), float2(1, -1), float2(1, 1), float2(0, -1), float2(1, 1), float2(0, 1) };
                V o;
                float2 c = C[vid % 6];
                uint seg = vid / 6 % 24; // 앞쪽이 잘리지 않게 여러 토막으로
                float3 a = _From[vid / 144].xyz, b = _To.xyz;
                float f = (seg + c.x) / 24; f = f * f * f; // 우주선 가까이는 촘촘하게
                float3 p = lerp(a, b, f);
                float4 cs = TransformWorldToHClip(p);
                float3 side = normalize(cross(b - a, p) + 1e-9);
                float m = lerp(_Width.x, _Width.y, f);
                float pxm = cs.w / (abs(UNITY_MATRIX_P[1][1]) * _ScreenParams.y * 0.5);
                m = max(m, _Width.z * pxm);
                o.cs = TransformWorldToHClip(p + side * m * c.y * 3);
                o.uv = float2(f, c.y);
                return o;
            }
            float4 frag(V i) : SV_Target
            {
                float y = abs(i.uv.y) * 3;
                float core = exp(-y * y * 5), halo = exp(-y * 1.7) * 0.22 * saturate(3 - y);
                float flick = 0.9 + 0.1 * sin(_Clock * 91) * sin(_Clock * 37 + i.uv.x * 40);
                float3 col = (core * core * float3(0.9, 0.55, 0.4) + _Color.rgb * (core * 1.3 + halo)) * flick * _To.w;
                return float4(col, 0);
            }
            ENDHLSL
        }
    }
}
