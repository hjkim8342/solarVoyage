// 둥근 우주선 겉면 (10 문서). 판 이음매 · 나사 · 점검 문 · 흠집은 위치로 바로 그려서 아무리 가까이 가도 뭉개지지 않는다.
// 빛: 태양 + 가장 가까운 천체가 되비추는 빛(겉면에 그 천체가 비친다) + 엔진 + 폭발 섬광.
Shader "SolarVoyage/Ship"
{
    Properties
    {
        _BaseColor ("Base color", Color) = (0.8,0.82,0.86,1)
        _Metallic ("Metallic", Range(0,1)) = 0.8
        _Smoothness ("Smoothness", Range(0,1)) = 0.7
        _Emission ("Emission (HDR)", Color) = (0,0,0,0)
        _Panels ("Hull panels", Float) = 0
        _Door ("Missile door open 0-1", Float) = 0
        _Glass ("Glass", Float) = 0
        _Cabin ("Cabin light (HDR)", Color) = (0,0,0,0)
        [Enum(UnityEngine.Rendering.BlendMode)] _Src ("Src", Float) = 1
        [Enum(UnityEngine.Rendering.BlendMode)] _Dst ("Dst", Float) = 0
        _ZWrite ("ZWrite", Float) = 1
    }
    SubShader
    {
        Tags { "RenderType"="Opaque" "RenderPipeline"="UniversalPipeline" "Queue"="Geometry" }
        Pass
        {
            Tags { "LightMode"="UniversalForward" }
            Blend [_Src] [_Dst]
            ZWrite [_ZWrite]
            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "SVCommon.hlsl"
            CBUFFER_START(UnityPerMaterial)
                float4 _BaseColor, _Emission, _Cabin;
                float _Metallic, _Smoothness, _Panels, _Door, _Glass, _Src, _Dst, _ZWrite;
            CBUFFER_END
            // 우주선 둘레 (GameRoot → ShipView가 매 프레임): 가까운 천체 (카메라 기준 위치, 반지름)와 색, 엔진 빛.
            float4 _SV_ShipBody;      // xyz, w = 반지름 (0 = 없음)
            float4 _SV_ShipBodyColor;
            float4 _SV_ShipEngine;    // rgb = 엔진 빛 (우주선 뒤쪽)
            struct A { float4 p : POSITION; float3 n : NORMAL; };
            struct V { float4 cs : SV_POSITION; float3 ws : TEXCOORD0; float3 n : TEXCOORD1; float3 os : TEXCOORD2; };
            V vert(A a)
            {
                V o;
                o.ws = TransformObjectToWorld(a.p.xyz);
                o.cs = TransformWorldToHClip(o.ws);
                o.n = TransformObjectToWorldNormal(a.n);
                o.os = a.p.xyz;
                return o;
            }

            // 가까운 천체의 d 방향 밝기 (하늘에 비치는 모습). 방향만 쓰므로 선체 어디서나 같은 크기.
            float3 BodyIn(float3 ws, float3 d, float soft)
            {
                if (_SV_ShipBody.w <= 0) return 0;
                float3 c = _SV_ShipBody.xyz - ws;
                float dist = length(c);
                float3 cd = c / dist;
                float s = saturate(_SV_ShipBody.w / dist);
                float cosA = sqrt(max(1 - s * s, 0)), x = dot(d, cd);
                float edge = smoothstep(cosA - soft, cosA + soft * 0.4 + 1e-4, x);
                if (edge <= 0) return 0;
                // 그 방향으로 보이는 표면의 법선
                float b = dist * x, h = max(_SV_ShipBody.w * _SV_ShipBody.w - (dist * dist - b * b), 0);
                float3 hit = d * (b - sqrt(h)) - c;
                float3 n = normalize(hit + d * -1e-3 * _SV_ShipBody.w);
                float sun = saturate(dot(n, normalize(_SV_SunPos - _SV_ShipBody.xyz)) * 1.1 + 0.03);
                return _SV_ShipBodyColor.rgb * sun * edge * (0.85 + 0.3 * SV_Noise(n * 7));
            }

            float3 Sky(float3 d, float rough)
            {
                // 은하수의 옅은 띠 (은하 북극 방향에 수직)
                float band = exp(-pow(dot(d, normalize(float3(-0.868, 0.4977, -0.198))) * 3.0, 2));
                return (0.006 + 0.03 * band) * float3(0.85, 0.9, 1.0);
            }

            // 점 p(반지름 R 구)의 판 무늬: tone 밝기, seam 이음매 0~1, bump 법선 기울기 (theta, phi)
            void Panel(float3 p, out float tone, out float seam, out float3 tilt, out float detail, out float hole)
            {
                float R = length(p);
                float3 u = p / R;
                float th = acos(clamp(u.z, -1, 1));            // 앞 0 → 뒤 π
                float ph = atan2(u.y, u.x) / 6.2831853 + 0.5;  // 둘레 0~1
                float3 eTh = normalize(float3(u.xy * u.z / max(length(u.xy), 1e-4), -length(u.xy)));
                float3 ePh = normalize(float3(-u.y, u.x, 1e-5));
                float row = th / 0.2618; // 15°
                float ri = floor(row), rf = row - ri;
                float cols = max(4, floor(sin((ri + 0.5) * 0.2618) * 18 + 0.5)) ;
                float c = ph * cols + floor(ri / 3) * 0.37; // 세 줄씩 이음매가 이어진다 (벽돌처럼 엇갈리지 않게)
                float ci = fmod(floor(c), cols), cf = frac(c);
                float h = SV_Hash(float3(ri * 1.7 + 3.1, ci * 2.3 + 0.7, 5.5));
                float wTh = 0.2618 * R, wPh = 6.2831853 / cols * sin(clamp(th, 0.05, 3.09)) * R; // 판 크기 (m)
                // 어떤 판은 둘로 나뉜다
                if (h > 0.62) { float k = cf * 2; ci += 0.5 * floor(k); cf = frac(k); wPh *= 0.5; }
                else if (h < 0.2) { float k = rf * 2; ri += 0.5 * floor(k); rf = frac(k); wTh *= 0.5; }
                float h2 = SV_Hash(float3(ri * 3.3 + 1.2, ci * 1.9 + 8.1, 2.2));
                tone = 0.88 + 0.16 * h2;
                if (h2 > 0.9) tone = 0.62; // 어두운 판 몇 장
                float2 e = float2(min(rf, 1 - rf) * wTh, min(cf, 1 - cf) * wPh); // 가장자리까지 (m)
                float2 sgn = float2(rf < 0.5 ? -1 : 1, cf < 0.5 ? -1 : 1);
                float px = max(length(fwidth(p)), 1e-4);
                float w = 0.022;
                float2 line2 = 1 - smoothstep(w, w + max(px, 0.02), e);
                seam = max(line2.x, line2.y) * saturate(w * 3 / px);
                float2 bev = saturate(1 - e / 0.12) * saturate(0.12 / px);
                tilt = eTh * sgn.x * bev.x * 0.35 + ePh * sgn.y * bev.y * 0.35;
                detail = 0; hole = 0;
                // 나사: 이음매에서 25 cm 안쪽에 60 cm 간격
                if (px < 0.12)
                {
                    float2 a = float2(rf * wTh, cf * wPh);
                    float2 m = float2(min(a.x, wTh - a.x), min(a.y, wPh - a.y));
                    float2 q = m.x < m.y ? float2(m.x - 0.25, (frac(a.y / 0.6) - 0.5) * 0.6) : float2(m.y - 0.25, (frac(a.x / 0.6) - 0.5) * 0.6);
                    float r = length(q);
                    float fade = saturate(1 - px / 0.12);
                    detail += (smoothstep(0.045, 0.035, r) - 0.6 * smoothstep(0.065, 0.045, r) * step(0.045, r)) * fade;
                }
                // 점검 문 · 환기구: 판 가운데 몇 군데
                if (h2 > 0.35 && h2 < 0.62 && wPh > 2)
                {
                    float2 q = float2((rf - 0.5) * wTh, (cf - 0.5) * wPh);
                    float2 half2 = float2(0.55, 0.8);
                    float2 d2 = abs(q) - half2;
                    float box = length(max(d2, 0)) + min(max(d2.x, d2.y), 0) - 0.12;
                    float edge = 1 - smoothstep(0.02, 0.02 + max(px, 0.02), abs(box));
                    seam = max(seam, edge * saturate(0.1 / px) * 0.9);
                    if (h2 > 0.5 && box < 0) // 환기구 창살
                        tone *= lerp(1, 0.45 + 0.55 * smoothstep(0.3, 0.6, abs(frac(q.x / 0.16) - 0.5) * 2), saturate(0.1 / px));
                    else if (box < 0) tone *= 0.93;
                }
                // 아래쪽 미사일 문: 가로 3.4 m, 세로 4.6 m
                if (u.y < -0.7)
                {
                    float2 d3 = abs(p.xz - float2(0, 0.5)) - float2(1.7, 2.3);
                    float box = length(max(d3, 0)) + min(max(d3.x, d3.y), 0) - 0.15;
                    if (box < 0.35) { tone = lerp(tone, 0.8, step(box, 0)); detail *= step(0.1, box); seam *= step(0, box); tilt *= step(0.02, box); }
                    float edge = 1 - smoothstep(0.035, 0.035 + max(px, 0.02), abs(box));
                    edge = max(edge, (box < 0 ? 1 : 0) * (1 - smoothstep(0.03, 0.03 + max(px, 0.02), abs(p.x))));
                    seam = max(seam, edge * saturate(0.15 / px));
                    hole = (box < 0 && abs(p.x) < 1.85 * _Door) ? 1 : 0;
                }
            }

            float4 frag(V i) : SV_Target
            {
                float3 N = normalize(i.n), VDir = normalize(-i.ws);
                float3 base = _BaseColor.rgb;
                float metal = _Metallic, smooth1 = _Smoothness, occ = 1, hole = 0;
                if (_Panels > 0.5)
                {
                    float tone, seam, detail; float3 tilt;
                    Panel(i.os, tone, seam, tilt, detail, hole);
                    // 옅은 흠집 · 그을음
                    float grime = SV_Fbm(i.os * 0.55);
                    float scratch = smoothstep(0.80, 0.86, SV_Noise(float3(i.os.x * 0.9, i.os.y * 14, i.os.z * 1.3) + 4.2)) * 0.35
                                  + smoothstep(0.83, 0.88, SV_Noise(float3(i.os.x * 11, i.os.y * 0.8, i.os.z * 1.7) + 9.1)) * 0.3;
                    base *= tone * (0.86 + 0.22 * grime) * (1 - scratch * 0.25);
                    smooth1 = saturate(smooth1 + (tone - 0.9) * 0.5 - grime * 0.12 - scratch * 0.3);
                    // 뒤쪽은 엔진 열로 그을려 있다
                    float burn = smoothstep(-5.5, -10.5, i.os.z + grime * 2);
                    base *= lerp(1, float3(0.55, 0.5, 0.47), burn);
                    base = lerp(base, base * 0.3, seam);
                    smooth1 *= 1 - seam * 0.7;
                    occ = 1 - seam * 0.6;
                    N = normalize(N + TransformObjectToWorldDir(tilt, false) * 0.6);
                    base *= 1 + detail * 0.35;
                }
                float3 L = SV_SunDir(i.ws);
                float sun = SV_SunIntensity(i.ws);
                float rough = max(1 - smooth1, 0.06); rough *= rough;
                float3 f0 = lerp(0.04, base, metal);
                float3 diff = base * (1 - metal);
                float nv = max(dot(N, VDir), 1e-3);
                float3 col = 0;
                // 천체가 하늘을 가리면 햇빛이 들지 않는다 (밤 쪽으로 들어갔을 때)
                float lit = 1;
                if (_SV_ShipBody.w > 0)
                {
                    float3 c = _SV_ShipBody.xyz - i.ws;
                    float b = dot(c, L), m = sqrt(max(dot(c, c) - b * b, 0));
                    if (b > 0) lit = smoothstep(0.985, 1.0, m / _SV_ShipBody.w);
                }
                {
                    float3 H = normalize(L + VDir);
                    float nl = saturate(dot(N, L)), nh = saturate(dot(N, H)), vh = saturate(dot(VDir, H));
                    float a2 = rough * rough, dn = nh * nh * (a2 - 1) + 1;
                    float D = a2 / (3.14159 * dn * dn);
                    float k = rough * 0.5;
                    float G = 1 / ((nl * (1 - k) + k) * (nv * (1 - k) + k) * 4);
                    float3 F = f0 + (1 - f0) * pow(1 - vh, 5);
                    col += (diff + min(D * G, 60) * F) * nl * sun * lit * _SV_SunColor.rgb * 2.2;
                    // 금속도 살짝 퍼진 빛을 받는다 (완전한 거울이면 어두운 우주만 비쳐 너무 검다)
                    col += base * metal * 0.30 * nl * sun * lit * _SV_SunColor.rgb;
                }
                float3 R = reflect(-VDir, N);
                float fres = pow(1 - nv, 5);
                float3 envF = f0 + (max(smooth1, f0) - f0) * fres;
                float3 env = BodyIn(i.ws, R, 0.02 + rough * 0.9) + Sky(R, rough);
                col += env * envF * occ;
                // 천체가 되비추는 빛 (퍼진 빛)
                if (_SV_ShipBody.w > 0)
                {
                    float3 c = normalize(_SV_ShipBody.xyz - i.ws);
                    float s = saturate(_SV_ShipBody.w / length(_SV_ShipBody.xyz - i.ws));
                    float phase = saturate(dot(normalize(_SV_SunPos - _SV_ShipBody.xyz), -c) * 0.5 + 0.5);
                    col += (diff + base * metal * 0.4) * _SV_ShipBodyColor.rgb * saturate(dot(N, c) * 0.6 + 0.4 * s) * s * s * phase * 1.4;
                }
                col += (diff + base * metal * 0.5) * 0.06;
                // 엔진 빛: 뒤쪽 면만
                float3 nOs = normalize(mul((float3x3)unity_WorldToObject, N));
                col += (diff + base * 0.4) * _SV_ShipEngine.rgb * saturate(-nOs.z * 0.7 + 0.1) * saturate(-i.os.z / 12.0);
                col += (diff + base * 0.5) * SV_FlashLight(i.ws, N);
                col = lerp(col, float3(0.002, 0.002, 0.003), hole);
                col += _Emission.rgb;
                if (_Glass > 0.5)
                {
                    float a = saturate(0.10 + 0.75 * fres);
                    float3 g = env * (0.06 + 0.94 * fres) * 1.6;
                    float3 H = normalize(L + VDir);
                    g += pow(saturate(dot(N, H)), 2500) * 8 * sun * lit * _SV_SunColor.rgb;
                    return float4((g + float3(0.004, 0.009, 0.012)) * _SV_Exposure, a); // premultiplied
                }
                return float4(col * _SV_Exposure, 1);
            }
            ENDHLSL
        }
        Pass
        {
            Name "DepthOnly"
            Tags { "LightMode"="DepthOnly" }
            ZWrite [_ZWrite]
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
