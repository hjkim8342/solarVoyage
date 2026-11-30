// 엔진 분사 불꽃 (더하기). 관 모양 메시: UV.y = 0 분사구 → 1 끝.
// 가운데(시선과 마주 보는 면)가 밝고 가장자리는 옅다. 충격파 무늬(shock diamonds)와 떨림이 흐른다.
Shader "SolarVoyage/EnginePlume"
{
    Properties
    {
        _Core ("Core color (HDR)", Color) = (2.5, 3.5, 5, 1)
        _Edge ("Edge color (HDR)", Color) = (0.2, 0.45, 1.6, 1)
        _Intensity ("Intensity", Float) = 1
        _Diamonds ("Shock diamonds count", Float) = 5
        _DiamondStrength ("Shock diamonds strength", Float) = 0.35
        _Falloff ("Length falloff", Float) = 1.6
        _Flicker ("Flicker", Float) = 0.12
    }
    SubShader
    {
        Tags { "RenderType"="Transparent" "Queue"="Transparent+20" "RenderPipeline"="UniversalPipeline" }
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
            CBUFFER_START(UnityPerMaterial)
                float4 _Core, _Edge;
                float _Intensity, _Diamonds, _DiamondStrength, _Falloff, _Flicker;
            CBUFFER_END
            struct A { float4 p : POSITION; float3 n : NORMAL; float2 uv : TEXCOORD0; };
            struct V { float4 cs : SV_POSITION; float2 uv : TEXCOORD0; float3 nws : TEXCOORD1; float3 vws : TEXCOORD2; };
            V vert(A a)
            {
                V o;
                float3 ws = TransformObjectToWorld(a.p.xyz);
                o.cs = TransformWorldToHClip(ws);
                o.uv = a.uv;
                o.nws = TransformObjectToWorldNormal(a.n);
                o.vws = GetWorldSpaceViewDir(ws);
                return o;
            }
            float4 frag(V i, bool front : SV_IsFrontFace) : SV_Target
            {
                float3 n = normalize(i.nws);
                float3 v = normalize(i.vws);
                // 시선과 마주 볼수록 1 (관의 가운데 줄기), 옆으로 갈수록 0 (가장자리).
                float facing = abs(dot(n, v));
                float core = pow(facing, 3);
                float body = pow(facing, 1.2);
                float y = i.uv.y;
                float t = _Time.y;
                // 길이 방향: 분사구에서 밝고 끝으로 사라진다. 시작 부분은 부드럽게.
                float along = pow(saturate(1 - y), _Falloff) * smoothstep(0, 0.04, y + 0.01);
                // 충격파 무늬: 길이를 따라 밝은 마디가 줄지어 흐른다.
                float d = 0.5 + 0.5 * cos((y * _Diamonds - t * 0.6) * 6.2831853);
                float diamonds = 1 + _DiamondStrength * (pow(d, 6) * 2 - 0.4) * saturate(1 - y * 1.3);
                // 떨림
                float fl = 1 + _Flicker * (sin(t * 37 + y * 13) * 0.5 + sin(t * 61 - y * 29) * 0.5);
                float3 col = lerp(_Edge.rgb * body, _Core.rgb, core * saturate(1 - y * 2.2));
                // 분사구 바로 뒤는 하얗게 뜨겁다.
                col += float3(1, 1, 1) * pow(core, 2) * pow(saturate(1 - y * 8), 2) * 1.5;
                float a = along * diamonds * fl * _Intensity * (front ? 1 : 0.55);
                return float4(col * a, 0);
            }
            ENDHLSL
        }
    }
}
