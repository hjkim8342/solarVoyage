// 터진 별의 껍질 · 성운: 광선을 따라가며 부피를 쌓는다. 좌표 단위 = 껍질 반지름 _Scale (m), 가운데 = 별.
Shader "SolarVoyage/Blast"
{
    SubShader
    {
        Tags { "RenderType"="Transparent" "Queue"="Transparent+8" "RenderPipeline"="UniversalPipeline" }
        Pass
        {
            Tags { "LightMode"="BlastLow" } // BlastPass가 작은 화면에 그린다
            Blend One OneMinusSrcAlpha
            ZWrite Off
            ZTest Always
            Cull Front
            HLSLPROGRAM
            #pragma target 4.5
            #pragma vertex vert
            #pragma fragment frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            TEXTURE2D_FLOAT(_SV_Depth); // 불투명한 것들의 깊이 (BlastPass가 넣는다)
            float Eye(float2 uv)
            {
                float2 size;
                _SV_Depth.GetDimensions(size.x, size.y);
                float r = LOAD_TEXTURE2D(_SV_Depth, min(uv * size, size - 1)).r;
                return r > 0 ? LinearEyeDepth(r, _ZBufferParams) : 1e18;
            }
            #include "SVCommon.hlsl"
            #include "Impact.hlsl"
            TEXTURE3D(_SV_NoiseVol); SAMPLER(sampler_SV_NoiseVol);
            float4 _Cam;      // 카메라 (장면 좌표)
            #define BOUND 1.32 // 성운을 감싸는 구 (껍질 = 1)
            float4 _T;        // y 열, z 진하기, w 씨앗
            float4 _P;        // x 껍질 반지름, y 성운이 된 정도, z 성운의 빛
            float _Scale;
            float4 _SV_LowSize;

            struct V { float4 cs : SV_POSITION; float3 ws : TEXCOORD0; };
            V vert(float4 p : POSITION)
            {
                V o;
                o.ws = TransformObjectToWorld(p.xyz);
                o.cs = TransformWorldToHClip(o.ws);
                return o;
            }
            float2 N2(float3 p) { return SAMPLE_TEXTURE3D_LOD(_SV_NoiseVol, sampler_SV_NoiseVol, p, 0).rg; }

            static float3 gTint = 0; // 성운이 스스로 내는 빛
            // 밀도 (x) · 열 (y). 바깥 껍질 + 실가닥 + 안쪽의 푸른 빛. _P.y = 성운이 된 정도 0 ~ 1
            float2 Field(float3 p)
            {
                float r = length(p);
                float x = r / _P.x;
                float3 k = p * 0.62;
                float2 n0 = N2(k * 0.9 + _T.w), n1 = N2(k * 2.3 - _T.w + n0.x * 0.35), n3 = N2(k * 5.5 + n1.y * 0.25);
                float bump = 1 + (n0.x - 0.5) * 0.42 * _P.y;
                float y = x / bump;
                float shell = exp(-pow((y - 0.90) / lerp(0.10, 0.055, _P.y), 2));
                // 가늘게 얽힌 실가닥: 두 무늬의 가운데 면이 만나는 선
                float2 c1 = n1 - 0.5, c3 = n3 - 0.5;
                float line1 = exp(-dot(c1, c1) * 900), line3 = exp(-dot(c3, c3) * 800);
                float sheet = exp(-c1.x * c1.x * 2500) * 0.12;
                float patchy = smoothstep(0.34, 0.62, n0.y * 0.5 + n0.x * 0.5);
                float body = smoothstep(1.0, 0.8, y);
                float knots = (line1 + line3 * 0.7 + sheet) * (0.25 + 0.75 * patchy) * max(shell, body * smoothstep(0.25, 0.8, y));
                float rim = shell * (0.10 + 0.22 * patchy);
                float haze = smoothstep(0.95, 0.1, y) * (0.03 + 0.10 * n0.y);
                float early = (shell + body * 0.55) * (0.5 + n1.y);
                float3 red = float3(1.0, 0.13, 0.06), orange = float3(1.0, 0.48, 0.14), teal = float3(0.10, 0.75, 0.62), blue = float3(0.14, 0.28, 1.0);
                float3 fc = lerp(lerp(red, orange, saturate(n3.y * 2 - 0.5)), teal, smoothstep(0.50, 0.66, n0.y));
                float total = knots * 1.6 + rim + haze;
                float dens = lerp(early, total, _P.y);
                gTint = (fc * knots * 3.4 + lerp(red, teal, 0.25) * rim * 0.7 + blue * haze * 1.5) / max(total, 1e-3);
                return float2(saturate(dens), _T.y * saturate(1.15 - 0.35 * y + (n1.y - 0.5) * 0.7));
            }

            float4 frag(V i) : SV_Target
            {
                float3 d = normalize(i.ws);
                float3 o = _Cam.xyz;
                float b = dot(o, d), h = b * b - dot(o, o) + BOUND * BOUND;
                if (h <= 0) discard;
                h = sqrt(h);
                float t0 = max(-b - h, 0), t1 = -b + h;
                float2 uv = i.cs.xy / _SV_LowSize.xy; // 화면 칸 번호로 읽는다 (위아래가 뒤집힐 일이 없다)
                float3 fwd = -UNITY_MATRIX_V[2].xyz;
                float eye = Eye(uv);
                if (eye < 1e18)
                    t1 = min(t1, eye / max(dot(d, fwd), 0.01) / _Scale);
                if (t1 <= t0) discard;

                const int STEPS = 40;
                float ds = (t1 - t0) / STEPS;
                float jitter = frac(52.9829189 * frac(dot(i.cs.xy, float2(0.06711056, 0.00583715))));
                float3 sum = 0;
                float trans = 1;
                float inv = 1 / BOUND;
                [loop] for (int s = 0; s < STEPS; s++)
                {
                    float3 p = o + d * (t0 + ds * (s + jitter));
                    float2 f = Field(p);
                    if (f.x < 0.004) continue;
                    float sigma = f.x * _T.z * inv * 9;
                    float a = 1 - exp(-sigma * ds);
                    sum += trans * a * (gTint * _P.z + SV_Hot(f.y) * 1.3);
                    trans *= 1 - a;
                    if (trans < 0.01) break;
                }
                return float4(sum, 1 - trans);
            }
            ENDHLSL
        }
    }
}
