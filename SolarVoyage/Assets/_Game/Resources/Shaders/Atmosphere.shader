// 대기 산란 (한 번 산란, Rayleigh + Mie). 행성 반지름 = 1 단위로 계산해서 float로도 정밀하다.
// 밖에서 볼 때: 앞면(대기 껍질 표면)에서 시작. 안에 있을 때: 뒷면을 그리고 카메라에서 시작 (_Inside = 1).
Shader "SolarVoyage/Atmosphere"
{
    Properties
    {
        _PlanetRadius ("Planet radius (m)", Float) = 6371000
        _AtmoRadius ("Atmosphere top (planet radii)", Float) = 1.0157
        _Rayleigh ("Rayleigh coefficient per planet radius", Vector) = (36.9, 86.0, 210.9, 0)
        _RayleighH ("Rayleigh scale height (planet radii)", Float) = 0.001256
        _Mie ("Mie coefficient per planet radius", Float) = 21.0
        _MieColor ("Mie color", Color) = (1,1,1,1)
        _MieH ("Mie scale height (planet radii)", Float) = 0.000188
        _MieG ("Mie g", Float) = 0.76
        _Intensity ("Sun intensity", Float) = 20
        _Inside ("Camera inside", Float) = 0
        [Enum(UnityEngine.Rendering.CullMode)] _Cull ("Cull", Float) = 2
    }
    SubShader
    {
        Tags { "RenderType"="Transparent" "Queue"="Transparent-10" "RenderPipeline"="UniversalPipeline" }
        Pass
        {
            Tags { "LightMode"="UniversalForward" }
            Blend One One
            ZWrite Off
            ZTest LEqual
            Cull [_Cull]
            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "SVCommon.hlsl"

            CBUFFER_START(UnityPerMaterial)
                float _PlanetRadius, _AtmoRadius, _RayleighH, _Mie, _MieH, _MieG, _Intensity, _Inside, _Cull;
                float4 _Rayleigh, _MieColor;
            CBUFFER_END

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float3 positionWS : TEXCOORD0;
            };

            Varyings vert(float4 positionOS : POSITION)
            {
                Varyings o;
                VertexPositionInputs p = GetVertexPositionInputs(positionOS.xyz);
                o.positionCS = p.positionCS;
                o.positionWS = p.positionWS;
                return o;
            }

            // 원점 중심 반지름 r 구와 광선의 교점 (t0, t1). 없으면 t1 < t0.
            float2 Sphere(float3 o, float3 d, float r)
            {
                float b = dot(o, d);
                float c = dot(o, o) - r * r;
                float h = b * b - c;
                if (h < 0) return float2(1, -1);
                h = sqrt(h);
                return float2(-b - h, -b + h);
            }

            float3 Extinction(float hR, float hM)
            {
                return _Rayleigh.xyz * hR + _Mie * 1.1 * hM;
            }

            float4 frag(Varyings i) : SV_Target
            {
                float3 center = TransformObjectToWorld(float3(0, 0, 0));
                float R = _PlanetRadius;
                float3 dir = normalize(i.positionWS);
                // 시작점: 밖이면 껍질 표면, 안이면 카메라.
                float3 start = _Inside > 0.5 ? (-center) / R : (i.positionWS - center) / R;
                float ra = _AtmoRadius;
                float2 tA = Sphere(start, dir, ra);
                float t0 = max(0, _Inside > 0.5 ? 0 : 0);
                float t1 = tA.y;
                if (t1 <= 0) return 0;
                float2 tP = Sphere(start, dir, 1.0);
                if (tP.y > tP.x && tP.x > 0) t1 = min(t1, tP.x);

                float3 sunDir = normalize(_SV_SunPos - center);
                const int STEPS = 16;
                const int LSTEPS = 6;
                float ds = (t1 - t0) / STEPS;
                float3 sumR = 0, sumM = 0;
                float odR = 0, odM = 0;
                [loop] for (int s = 0; s < STEPS; s++)
                {
                    float3 p = start + dir * (t0 + ds * (s + 0.5));
                    float h = length(p) - 1;
                    float hr = exp(-h / _RayleighH) * ds;
                    float hm = exp(-h / _MieH) * ds;
                    odR += hr; odM += hm;
                    // 태양 쪽으로 빛이 지나는 길
                    float2 lt = Sphere(p, sunDir, ra);
                    float2 lp = Sphere(p, sunDir, 1.0);
                    if (lp.y > lp.x && lp.x > 0) continue; // 행성 그림자
                    float lds = lt.y / LSTEPS;
                    float lR = 0, lM = 0;
                    [loop] for (int k = 0; k < LSTEPS; k++)
                    {
                        float3 q = p + sunDir * (lds * (k + 0.5));
                        float lh = max(length(q) - 1, 0);
                        lR += exp(-lh / _RayleighH) * lds;
                        lM += exp(-lh / _MieH) * lds;
                    }
                    float3 tau = _Rayleigh.xyz * (odR + lR) + _Mie * 1.1 * (odM + lM);
                    float3 att = exp(-tau);
                    sumR += att * hr;
                    sumM += att * hm;
                }
                float mu = dot(dir, sunDir);
                float phaseR = 3.0 / (16.0 * PI) * (1 + mu * mu);
                float g = _MieG;
                float phaseM = 3.0 / (8.0 * PI) * ((1 - g * g) * (1 + mu * mu)) / ((2 + g * g) * pow(max(1 + g * g - 2 * g * mu, 1e-4), 1.5));
                float3 col = (sumR * _Rayleigh.xyz * phaseR + sumM * _Mie * phaseM * _MieColor.rgb) * _Intensity;
                col *= SV_SunIntensity(center) * _SV_SunColor.rgb * _SV_Exposure;
                return float4(col, 0);
            }
            ENDHLSL
        }
    }
}
