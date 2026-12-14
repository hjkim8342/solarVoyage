// 부피가 있는 폭발: 광선을 따라가며 연기 · 불덩어리를 쌓는다. 상자 = 중심 둘레의 구, 좌표 단위 = 장면 크기 _Scale (m).
// y축 = 맞은 곳의 수직 방향, 땅 = 천체 (깊이로 잘린다).
// _Mode 0 = 버섯구름 (공기 있음), 1 = 진공에서 퍼지는 증기, 2 = 흩어지는 천체의 뜨거운 먼지구름, 3 = 터진 별의 껍질 · 성운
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
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/DeclareDepthTexture.hlsl"
            #include "SVCommon.hlsl"
            #include "Impact.hlsl"
            TEXTURE3D(_SV_NoiseVol); SAMPLER(sampler_SV_NoiseVol);
            float _Mode;
            float4 _Cam;      // 카메라 (장면 좌표)
            float4 _AxX, _AxY, _AxZ; // 장면 축 (세계 방향)
            float4 _Bounds;   // xyz 중심 (장면 좌표), w 반지름
            float4 _T;        // x 지난 시간 (장면 단위), y 열, z 진하기, w 씨앗
            float4 _P;        // 모드마다 다른 값
            float4 _Dust;     // 연기 색
            float4 _Ball;     // 천체: 중심까지 거리(장면 단위, −y 방향), w 햇빛 세기
            float _Scale;

            struct V { float4 cs : SV_POSITION; float3 ws : TEXCOORD0; float4 sp : TEXCOORD1; };
            V vert(float4 p : POSITION)
            {
                V o;
                o.ws = TransformObjectToWorld(p.xyz);
                o.cs = TransformWorldToHClip(o.ws);
                o.sp = ComputeScreenPos(o.cs);
                return o;
            }
            float2 N2(float3 p) { return SAMPLE_TEXTURE3D_LOD(_SV_NoiseVol, sampler_SV_NoiseVol, p, 0).rg; }

            static float3 gTint = 0; // 모드 3: 성운이 스스로 내는 빛
            // 밀도 (x) · 열 (y)
            float2 Field(float3 p)
            {
                float t = _T.x;
                if (_Mode < 0.5)
                {
                    float rise = _P.x, ring = _P.y, thick = _P.z;
                    float3 c = p - float3(0, rise, 0);
                    float rho = length(p.xz);
                    // 머리: 안쪽은 올라가고 바깥은 말려 내려가는 소용돌이
                    float2 tor = float2(rho - ring, c.y * 1.25);
                    float a = atan2(tor.y, tor.x);
                    float roll = t * 0.9;
                    float az = atan2(p.z, p.x);
                    float3 np = float3(cos(a + roll) * 0.22 + cos(az) * 0.6, sin(a + roll) * 0.22 + t * 0.02, sin(az) * 0.6) * 0.9 + _T.w;
                    float2 n = N2(np) * 0.6 + N2(p * 2.1 / (0.35 + ring) + float3(0, -t * 0.12, 0) + _T.w) * 0.4;
                    float head = thick - length(tor) + (n.x - 0.5) * thick * 1.5;
                    float cap = thick * 0.85 - length(float2(rho * 0.55, c.y * 1.4 - thick * 0.1)) + (n.y - 0.5) * thick * 1.1;
                    head = max(head, cap);
                    // 기둥 · 바닥에 퍼지는 먼지
                    float2 ns = N2(float3(p.x * 1.7, p.y * 1.1 - t * 0.35, p.z * 1.7) + _T.w);
                    float h01 = saturate(p.y / max(rise, 0.02));
                    float sr = _P.w * (1 + 1.6 * pow(1 - h01, 6) + 0.35 * h01);
                    float stem = p.y < rise ? sr - rho + (ns.x - 0.5) * sr * 1.5 : -1;
                    float skirtR = _P.w * 2.2 + ring * 0.9;
                    float skirt = min(skirtR - rho, 0.07 * (1 + ring) - p.y) * 0.7 + (ns.y - 0.5) * 0.09;
                    float d = max(max(head / thick, stem / max(sr, 1e-3)), skirt * 6);
                    float dens = saturate(d * 2.0);
                    float hot = _T.y * saturate(1.25 - length(float2(rho, c.y)) / (ring + thick) + (n.x - 0.5) * 0.9);
                    hot = max(hot, _T.y * 0.75 * saturate(stem / max(sr, 1e-3) + 0.2) * h01);
                    return float2(dens * (0.35 + 0.65 * smoothstep(-0.05, 0.02, p.y)), hot);
                }
                if (_Mode < 1.5)
                {
                    float r = length(p);
                    float R = _P.x;
                    float3 u = p / max(r, 1e-4);
                    float2 n = N2(u * 0.55 + float3(0, r / R * 0.35 - t * 0.04, 0) + _T.w) * 0.6 + N2(u * 1.7 + r / R * 0.5 - _T.w) * 0.4;
                    float x = r / R;
                    float lump = 0.72 + (n.x - 0.5) * 1.25;
                    float up = saturate(u.y * 1.3 + 0.35);
                    float dens = saturate((lump - x) * 3.5) * smoothstep(0.0, 0.5, x + 0.25) * up;
                    dens *= 0.35 + 0.9 * saturate(n.y * 1.7 - 0.45);
                    return float2(dens, _T.y * saturate(1.15 - x * 0.75 + (n.y - 0.5)));
                }
                if (_Mode > 2.5)
                {
                    // 터진 별: 바깥 껍질 + 실가닥 + 안쪽의 푸른 빛. _P.y = 성운이 된 정도 0 ~ 1
                    float r = length(p);
                    float x = r / _P.x;
                    float3 u = p / max(r, 1e-4);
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
                {
                    float r = length(p);
                    float x = r / _P.x;
                    float3 u = p / max(r, 1e-4);
                    float2 n = N2(u * 0.7 + x * 0.25 + _T.w) * 0.55 + N2(u * 2.0 - x * 0.2 + _T.w * 2) * 0.45;
                    float dens = saturate((0.95 + (n.x - 0.5) * 1.5 - x) * 2.2) * saturate(n.y * 2.2 - 0.62);
                    return float2(dens, _T.y * saturate(1.2 - x * 0.85 + (n.y - 0.5) * 0.8));
                }
            }

            float4 frag(V i) : SV_Target
            {
                float3 w = normalize(i.ws);
                float3 d = float3(dot(w, _AxX.xyz), dot(w, _AxY.xyz), dot(w, _AxZ.xyz));
                float3 o = _Cam.xyz;
                float3 oc = o - _Bounds.xyz;
                float b = dot(oc, d), h = b * b - dot(oc, oc) + _Bounds.w * _Bounds.w;
                if (h <= 0) discard;
                h = sqrt(h);
                float t0 = max(-b - h, 0), t1 = -b + h;
                float2 uv = i.sp.xy / i.sp.w;
                float raw = SampleSceneDepth(uv);
                if (raw > 0)
                {
                    float eye = LinearEyeDepth(raw, _ZBufferParams);
                    float3 fwd = -UNITY_MATRIX_V[2].xyz;
                    t1 = min(t1, eye / max(dot(w, fwd), 0.01) / _Scale);
                }
                // 천체 표면 (깊이가 거칠 때도 깨끗하게 잘리게)
                if (_Ball.y > 0)
                {
                    float3 bc = o + float3(0, _Ball.y, 0);
                    float bb = dot(bc, d), bh = bb * bb - dot(bc, bc) + _Ball.y * _Ball.y;
                    if (bh > 0 && _Ball.y < 400)
                    {
                        float ts = -bb - sqrt(bh);
                        if (ts > 0) t1 = min(t1, ts);
                    }
                    else if (_Ball.y >= 400 && d.y < -1e-5)
                        t1 = min(t1, max(-o.y / d.y, 0));
                }
                if (t1 <= t0) discard;

                float3 Lw = normalize(_SV_SunPos - TransformObjectToWorld(float3(0, 0, 0)));
                float3 L = float3(dot(Lw, _AxX.xyz), dot(Lw, _AxY.xyz), dot(Lw, _AxZ.xyz));
                const int STEPS = 40;
                float shade = 1;
                float ds = (t1 - t0) / STEPS;
                float jitter = frac(52.9829189 * frac(dot(i.cs.xy, float2(0.06711056, 0.00583715))));
                float3 sum = 0;
                float trans = 1;
                float inv = 1 / _Bounds.w;
                [loop] for (int s = 0; s < STEPS; s++)
                {
                    float3 p = o + d * (t0 + ds * (s + jitter));
                    float2 f = Field(p);
                    if (f.x < 0.004) continue;
                    float sigma = f.x * _T.z * inv * 9;
                    float a = 1 - exp(-sigma * ds);
                    if (_Mode > 2.5)
                    {
                        float3 e = gTint * _P.z + SV_Hot(f.y) * 1.3;
                        sum += trans * a * e;
                        trans *= 1 - a;
                        if (trans < 0.01) break;
                        continue;
                    }
                    if (_Ball.w > 0.01 && (s & 1) == 0)
                        shade = exp(-Field(p + L * _Bounds.w * 0.09).x * min(_T.z, 2.5) * 0.45) * 0.72 + 0.28;
                    float3 c = _Dust.rgb * shade * _Ball.w * _SV_SunColor.rgb + SV_Hot(f.y) * (1.4 - 0.5 * f.x);
                    sum += trans * a * c;
                    trans *= 1 - a;
                    if (trans < 0.01) break;
                }
                return float4(sum * _SV_Exposure, 1 - trans);
            }
            ENDHLSL
        }
    }
}
