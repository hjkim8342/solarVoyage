// 토성 고리. uv.x = 안쪽(0) → 바깥(1). 행성 그림자, 앞뒤 밝기 차이(뒤에서 보면 빛이 새어 나온다).
Shader "SolarVoyage/Ring"
{
    Properties
    {
        _RingTex ("Ring (RGBA)", 2D) = "white" {}
        _PlanetRadiusRatio ("Planet radius / ring outer", Float) = 0.43
        _PlanetFlattening ("Planet polar/equatorial", Float) = 0.902
        _Brightness ("Brightness", Float) = 1
    }
    SubShader
    {
        Tags { "RenderType"="Transparent" "Queue"="Transparent" "RenderPipeline"="UniversalPipeline" }
        Pass
        {
            Tags { "LightMode"="UniversalForward" }
            Blend SrcAlpha OneMinusSrcAlpha
            ZWrite Off
            Cull Off
            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "SVCommon.hlsl"
            TEXTURE2D(_RingTex); SAMPLER(sampler_RingTex);
            CBUFFER_START(UnityPerMaterial)
                float _PlanetRadiusRatio, _PlanetFlattening, _Brightness;
            CBUFFER_END
            struct A { float4 p : POSITION; float2 uv : TEXCOORD0; };
            struct V { float4 cs : SV_POSITION; float2 uv : TEXCOORD0; float3 ws : TEXCOORD1; float3 os : TEXCOORD2; };
            V vert(A a)
            {
                V o;
                VertexPositionInputs p = GetVertexPositionInputs(a.p.xyz);
                o.cs = p.positionCS; o.ws = p.positionWS; o.os = a.p.xyz; o.uv = a.uv;
                return o;
            }
            float4 frag(V i, bool front : SV_IsFrontFace) : SV_Target
            {
                float4 t = SAMPLE_TEXTURE2D(_RingTex, sampler_RingTex, float2(i.uv.x, 0.5));
                float3 L = SV_SunDir(i.ws);
                float3 Lo = normalize(TransformWorldToObjectDir(L));
                float3 Vo = normalize(TransformWorldToObjectDir(-i.ws));
                // 행성 그림자: 고리 점에서 태양 쪽 광선이 (납작한) 행성에 닿는지. 오브젝트 공간: 고리 바깥 반지름 = 1.
                float3 o = i.os;
                float3 d = Lo;
                float3 s = float3(1, 1 / _PlanetFlattening, 1) / _PlanetRadiusRatio;
                float3 os2 = o * s, ds2 = d * s;
                float a = dot(ds2, ds2), b = dot(os2, ds2), c = dot(os2, os2) - 1;
                float h = b * b - a * c;
                float shadow = (h > 0 && (-b - sqrt(h)) / a > 0) ? 0.04 : 1;
                // 빛이 오는 면과 보는 면이 같으면 반사, 다르면 투과 (뒤에서 보면 얇은 곳이 빛난다).
                bool sameSide = (Lo.y * Vo.y) > 0;
                float litAngle = abs(Lo.y);
                float3 col;
                float alpha = t.a;
                if (sameSide)
                    col = t.rgb * (0.35 + 0.65 * saturate(litAngle * 3));
                else
                    col = t.rgb * alpha * (1 - alpha) * 2.2 + t.rgb * 0.03;
                col *= shadow * SV_SunIntensity(i.ws) * _SV_SunColor.rgb * _Brightness;
                return float4(col * _SV_Exposure, alpha);
            }
            ENDHLSL
        }
    }
}
