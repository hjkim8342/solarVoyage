// 행성 · 위성 표면. 빛은 태양 위치에서 천체마다 따로 계산한다 (멀리 있는 천체도 위상이 맞다).
Shader "SolarVoyage/Planet"
{
    Properties
    {
        _MainTex ("Albedo", 2D) = "white" {}
        _Tint ("Tint", Color) = (1,1,1,1)
        _NightTex ("Night lights", 2D) = "black" {}
        _NightStrength ("Night strength", Float) = 0
        _SpecTex ("Specular mask", 2D) = "black" {}
        _SpecStrength ("Specular strength", Float) = 0
        _NormalTex ("Normal map", 2D) = "bump" {}
        _NormalStrength ("Normal strength", Float) = 0
        _CloudTex ("Cloud map (shadows)", 2D) = "black" {}
        _CloudShadow ("Cloud shadow", Float) = 0
        _CloudOffset ("Cloud u offset", Float) = 0
        _Airless ("Airless (Lommel-Seeliger)", Float) = 0
        _Limb ("Limb darkening", Float) = 0
        _AtmoColor ("Atmosphere rim color", Color) = (0,0,0,0)
        _ProcNoise ("Procedural noise", Float) = 0
        _NoiseScale ("Noise scale", Float) = 6
        _Emission ("Emission (sun)", Float) = 0
        _RingTex ("Ring texture", 2D) = "black" {}
        _RingInner ("Ring inner (eq radii)", Float) = 0
        _RingOuter ("Ring outer (eq radii)", Float) = 0
    }
    SubShader
    {
        Tags { "RenderType"="Opaque" "RenderPipeline"="UniversalPipeline" "Queue"="Geometry" }
        Pass
        {
            Name "Planet"
            Tags { "LightMode"="UniversalForward" }
            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "SVCommon.hlsl"

            TEXTURE2D(_MainTex); SAMPLER(sampler_MainTex);
            TEXTURE2D(_NightTex); SAMPLER(sampler_NightTex);
            TEXTURE2D(_SpecTex); SAMPLER(sampler_SpecTex);
            TEXTURE2D(_NormalTex); SAMPLER(sampler_NormalTex);
            TEXTURE2D(_CloudTex); SAMPLER(sampler_CloudTex);
            TEXTURE2D(_RingTex); SAMPLER(sampler_RingTex);

            CBUFFER_START(UnityPerMaterial)
                float4 _MainTex_ST;
                float4 _Tint;
                float _NightStrength, _SpecStrength, _NormalStrength, _CloudShadow, _CloudOffset;
                float _Airless, _Limb, _ProcNoise, _NoiseScale, _Emission, _RingInner, _RingOuter;
                float4 _AtmoColor;
            CBUFFER_END

            struct Attributes
            {
                float4 positionOS : POSITION;
                float3 normalOS : NORMAL;
                float4 tangentOS : TANGENT;
                float2 uv : TEXCOORD0;
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float2 uv : TEXCOORD0;
                float3 positionWS : TEXCOORD1;
                float3 normalWS : TEXCOORD2;
                float4 tangentWS : TEXCOORD3;
                float3 positionOS : TEXCOORD4;
            };

            Varyings vert(Attributes v)
            {
                Varyings o;
                VertexPositionInputs p = GetVertexPositionInputs(v.positionOS.xyz);
                VertexNormalInputs n = GetVertexNormalInputs(v.normalOS, v.tangentOS);
                o.positionCS = p.positionCS;
                o.positionWS = p.positionWS;
                o.normalWS = n.normalWS;
                o.tangentWS = float4(n.tangentWS, v.tangentOS.w * GetOddNegativeScale());
                o.uv = v.uv;
                o.positionOS = v.positionOS.xyz;
                return o;
            }

            float RingShadow(float3 posOS, float3 lightOS)
            {
                if (_RingOuter <= 0 || abs(lightOS.y) < 1e-4) return 1;
                float t = -posOS.y / lightOS.y;
                if (t <= 0) return 1;
                float3 hit = posOS + lightOS * t;
                float r = length(hit.xz);
                if (r < _RingInner || r > _RingOuter) return 1;
                float a = SAMPLE_TEXTURE2D_LOD(_RingTex, sampler_RingTex, float2((r - _RingInner) / (_RingOuter - _RingInner), 0.5), 0).a;
                return 1 - a * 0.85;
            }

            float4 frag(Varyings i) : SV_Target
            {
                float3 V = normalize(-i.positionWS);
                float3 Ng = normalize(i.normalWS);
                float3 L = SV_SunDir(i.positionWS);
                float sun = SV_SunIntensity(i.positionWS);

                float3 albedo = SAMPLE_TEXTURE2D(_MainTex, sampler_MainTex, i.uv).rgb * _Tint.rgb;
                if (_ProcNoise > 0)
                {
                    float3 q = normalize(i.positionOS) * _NoiseScale;
                    float n = SV_Fbm(q) * 0.65 + SV_Fbm(q * 4.1) * 0.35;
                    albedo *= lerp(1.0, 0.55 + n * 0.9, _ProcNoise);
                }

                if (_Emission > 0)
                {
                    // 태양: 주변 감광 (limb darkening)
                    float mu = saturate(dot(Ng, V));
                    float limb = 1 - 0.6 * (1 - pow(mu, 0.5));
                    float near = SV_SunNear();
                    float heat = dot(albedo, float3(0.4, 0.4, 0.2));
                    albedo = lerp(lerp(albedo, float3(1, 0.96, 0.88), 0.3), // 멀리서는 흰빛 (둘레 빛 번짐보다 어둡지 않게)
                                  lerp(float3(1, 0.36, 0.07), float3(1, 0.8, 0.42), saturate(heat * 1.6 - 0.2)), near);
                    float3 q = normalize(i.positionOS);
                    float grain = SV_Fbm(q * 60) * 0.6 + SV_Fbm(q * 190) * 0.4; // 쌀알 무늬 (가까이서만)
                    limb *= lerp(1, 0.7 + grain * 0.6, near);
                    return float4(albedo * lerp(_Emission, 1.9, near) * limb, 1);
                }

                float3 N = Ng;
                if (_NormalStrength > 0)
                {
                    float3 tn = UnpackNormalScale(SAMPLE_TEXTURE2D(_NormalTex, sampler_NormalTex, i.uv), _NormalStrength);
                    float3 T = normalize(i.tangentWS.xyz);
                    float3 B = cross(Ng, T) * i.tangentWS.w;
                    N = normalize(tn.x * T + tn.y * B + tn.z * Ng);
                }

                float ndlGeo = dot(Ng, L);
                float ndl = dot(N, L);
                float mu0 = saturate(ndl);
                float mu = saturate(dot(Ng, V));
                float diffuse;
                if (_Airless > 0)
                {
                    // 대기 없는 천체: Lommel-Seeliger (보름달처럼 가장자리까지 밝다)와 Lambert를 섞는다.
                    float ls = mu0 / max(mu0 + mu, 1e-4) * 2.0;
                    diffuse = lerp(mu0, ls * smoothstep(0.0, 0.05, ndlGeo), 0.75);
                }
                else
                {
                    diffuse = mu0 * smoothstep(-0.02, 0.08, ndlGeo);
                }

                float shadow = 1;
                float3 lightOS = TransformWorldToObjectDir(L);
                shadow *= RingShadow(i.positionOS, lightOS);
                if (_CloudShadow > 0)
                {
                    float c = SAMPLE_TEXTURE2D(_CloudTex, sampler_CloudTex, i.uv + float2(_CloudOffset, 0)).r;
                    shadow *= 1 - c * _CloudShadow;
                }

                float3 col = albedo * diffuse * shadow * sun * _SV_SunColor.rgb;

                if (_Limb > 0)
                    col *= lerp(1, pow(max(mu, 0.02), 0.35), _Limb);

                if (_SpecStrength > 0)
                {
                    float mask = SAMPLE_TEXTURE2D(_SpecTex, sampler_SpecTex, i.uv).r;
                    float3 H = normalize(L + V);
                    float spec = pow(saturate(dot(Ng, H)), 600) * 1.6 + pow(saturate(dot(Ng, H)), 60) * 0.05;
                    float fres = 0.04 + 0.96 * pow(1 - mu, 5);
                    col += spec * mask * _SpecStrength * saturate(ndlGeo * 4) * shadow * sun * (0.6 + fres) * _SV_SunColor.rgb;
                }

                if (_NightStrength > 0)
                {
                    float night = 1 - smoothstep(-0.12, 0.05, ndlGeo);
                    float3 lights = SAMPLE_TEXTURE2D(_NightTex, sampler_NightTex, i.uv).rgb;
                    col += lights * lights * night * _NightStrength * float3(1.0, 0.82, 0.55);
                }

                if (_AtmoColor.a > 0)
                {
                    // 가장자리 대기 빛 (낮 쪽만)
                    float rim = pow(1 - mu, 3);
                    col += _AtmoColor.rgb * _AtmoColor.a * rim * saturate(ndlGeo + 0.25) * sun;
                    col = lerp(col, col * (1 - _AtmoColor.a * 0.3) + _AtmoColor.rgb * _AtmoColor.a * 0.12 * saturate(ndlGeo) * sun, 0.5);
                }

                return float4(col * _SV_Exposure, 1);
            }
            ENDHLSL
        }

        Pass
        {
            Name "DepthOnly"
            Tags { "LightMode"="DepthOnly" }
            ColorMask 0
            HLSLPROGRAM
            #pragma vertex v
            #pragma fragment f
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            float4 v(float4 p : POSITION) : SV_POSITION { return TransformObjectToHClip(p.xyz); }
            half4 f() : SV_Target { return 0; }
            ENDHLSL
        }
    }
}
