// 파편 · 먼지 입자 수십만 개. 위치는 (번호, 지난 시간)만으로 계산한다 — 천체의 중력을 받는 실제 궤도.
// 단위: 천체 반지름 = 1, 시간 = √(R³/GM) (모드 0 · 2), 퍼지는 시간 (모드 1). 메시 없이 꼭짓점 번호로 그린다.
Shader "SolarVoyage/Debris"
{
    Properties
    {
        [Enum(UnityEngine.Rendering.BlendMode)] _Dst ("Dst", Float) = 10
        _El ("Ejection angle", Float) = 0.75
        _Soft ("Gas blobs instead of rocks", Float) = 0
        _Grow ("Size when fewer are drawn", Float) = 1
    }
    SubShader
    {
        Tags { "RenderType"="Transparent" "Queue"="Transparent+5" "RenderPipeline"="UniversalPipeline" }
        Pass
        {
            Tags { "LightMode"="UniversalForward" }
            Blend One [_Dst]
            ZWrite Off
            ZTest LEqual
            Cull Off
            HLSLPROGRAM
            #pragma target 4.5
            #pragma vertex vert
            #pragma fragment frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "SVCommon.hlsl"
            #include "Impact.hlsl"
            float _Mode;          // 0 튀어 오름, 1 통째로 흩어짐, 2 고리
            float4 _Center;       // 천체 중심 (카메라 기준, m), w = 반지름 (m)
            float4 _Dir;          // 맞은 곳 방향, w = 분출 각도 (라디안, 수직에서)
            float4 _Axis;         // 고리 축 · 밀려나는 방향, w = 고리 두께 · 밀리는 세기
            float4 _Time0;        // x 지난 시간, y 나오는 데 걸리는 시간, z 사라지기 시작, w 다 사라짐
            float4 _Speed;        // x 가장 느림, y 가장 빠름, z 느린 것이 많은 정도, w 각도 퍼짐
            float4 _Size;         // x 가장 작음, y 가장 큼 (반지름 단위), z 최소 화면 크기 (px), w 나오는 구멍 반지름
            float4 _Look;         // x 처음 열, y 식는 빠르기, z 진하기, w 햇빛 세기
            float4 _Tone;         // 식은 색
            float _SeedBase, _El, _Soft, _Grow;
            float4 _Exp[64];      // 흩어지는 배율 표 (x = 배율), 간격 _ExpStep
            float _ExpStep;

            struct V { float4 cs : SV_POSITION; float2 uv : TEXCOORD0; float4 col : TEXCOORD1; nointerpolation float4 rock : TEXCOORD2; nointerpolation float3 sun : TEXCOORD3; };

            float H(float n) { return frac(sin(n * 12.9898 + _SeedBase * 0.371) * 43758.5453); }
            float3 H3(uint id, float k)
            {
                uint3 v = uint3(id, id ^ 0x9E3779B9u, (uint)(k * 977) + id * 7u) * uint3(1664525u, 22695477u, 214013u) + 1013904223u + (uint)(_SeedBase * 131);
                v.x += v.y * v.z; v.y += v.z * v.x; v.z += v.x * v.y; v ^= v >> 16u;
                v.x += v.y * v.z; v.y += v.z * v.x; v.z += v.x * v.y;
                return float3(v >> 8u) / 16777216.0;
            }

            float Expand(float t)
            {
                float f = max(t, 0) / _ExpStep;
                int i = (int)f;
                if (i >= 62) return _Exp[62].x + (_Exp[63].x - _Exp[62].x) * (f - 62);
                return lerp(_Exp[i].x, _Exp[i + 1].x, f - i);
            }

            // 표면에서 v0으로 튀어 오른 것의 t초 뒤 위치 (중력 1). 다시 표면에 닿으면 alive = 0.
            float3 Ballistic(float3 p0, float3 v0, float t, out float alive)
            {
                alive = 1;
                float r0 = length(p0), vv = dot(v0, v0);
                if (vv > 60) return p0 + v0 * t;
                float eps = vv * 0.5 - 1 / r0;
                if (abs(eps) < 0.02) { v0 *= eps < 0 ? 0.985 : 1.015; vv = dot(v0, v0); eps = vv * 0.5 - 1 / r0; }
                float3 h = cross(p0, v0);
                if (dot(h, h) < 1e-8) { v0 += cross(p0, float3(0.01, 0.02, 0.015)); h = cross(p0, v0); }
                float3 ev = cross(v0, h) - p0 / r0;
                float e = max(length(ev), 1e-4);
                float3 P = ev / e, Q = cross(normalize(h), P);
                float rv = dot(p0, v0);
                if (eps < 0)
                {
                    float a = -0.5 / eps, sa = sqrt(a);
                    float E0 = atan2(rv / sa, 1 - r0 / a);
                    float M0 = E0 - rv / sa, n = 1 / (a * sa);
                    if (t > 2 * (PI - M0) / n) alive = 0;
                    float M = M0 + n * t;
                    float E = M + e * sin(M) / (1 - sin(M + e) + sin(M));
                    if (!(abs(E - M) < 2)) E = M;
                    for (int i = 0; i < 6; i++) E -= clamp((E - e * sin(E) - M) / max(1 - e * cos(E), 0.05), -0.7, 0.7);
                    return a * (cos(E) - e) * P + a * sqrt(max(1 - e * e, 0)) * sin(E) * Q;
                }
                float A = 0.5 / eps, sA = sqrt(A);
                float sh = rv / sA / e;
                float H0 = log(sh + sqrt(sh * sh + 1));
                float M = e * sh - H0 + t / (A * sA);
                float F = log(M / e * 2 + 1.8);
                for (int k = 0; k < 7; k++) F -= clamp((e * sinh(F) - F - M) / max(e * cosh(F) - 1, 0.02), -1.5, 1.5);
                return A * (e - cosh(F)) * P + A * sqrt(max(e * e - 1, 0)) * sinh(F) * Q;
            }

            V vert(uint vid : SV_VertexID)
            {
                V o;
                o.cs = float4(0, 0, -10, 1); o.uv = 0; o.col = 0; o.rock = 0; o.sun = 0;
                uint id = vid / 3;
                uint k = vid % 3;
                float3 a = H3(id, 1), b = H3(id, 2), c = H3(id, 3);
                float t = _Time0.x;
                float born = a.x * a.x * _Time0.y;
                float age = t - born;
                if (age <= 0) return o;
                float fade = 1 - smoothstep(_Time0.z, _Time0.w, t * (0.75 + 0.5 * b.x));
                if (fade <= 0) return o;

                float3 dir = _Dir.xyz;
                float3 u = normalize(cross(dir, abs(dir.y) < 0.9 ? float3(0, 1, 0) : float3(1, 0, 0)));
                float3 w = cross(dir, u);
                float3 p;
                float alive = 1;
                float small = pow(b.y, 3); // 큰 것은 드물다
                float size = lerp(_Size.x, _Size.y, small * small) * 1.2 * _Grow;
                float heatScale = 1;
                if (_Mode < 0.5)
                {
                    float az = a.y * 2 * PI;
                    // 덩어리지고 줄기진 분출 (고른 원뿔이 아니라)
                    float lobes = SV_Noise(float3(cos(az) * 3, sin(az) * 3, _SeedBase)) * 0.75 + SV_Noise(float3(cos(az) * 9, sin(az) * 9, _SeedBase + 3)) * 0.5;
                    float el = _El + (a.z - 0.5) * 2 * _Speed.w;
                    float3 outw = u * cos(az) + w * sin(az);
                    float speed = lerp(_Speed.x, _Speed.y, pow(b.z, _Speed.z)) * (0.55 + lobes * 0.8);
                    float3 p0 = normalize(dir + outw * _Size.w * sqrt(c.x));
                    p = Ballistic(p0 * 1.0005, (dir * cos(el) + outw * sin(el)) * speed, age, alive);
                    heatScale = 0.6 + 0.8 * b.z;
                }
                else if (_Mode < 1.5)
                {
                    float3 q = normalize(a * 2 - 1 + 1e-4) * pow(c.x, 0.4);
                    q = normalize(q + (b - 0.5) * 0.5) * length(q);
                    float lag = length(q - dir) * 0.25;
                    float m = 0.75 + c.y * c.y * 1.1 + exp(-lag * 8) * 0.8;
                    if (t <= lag) return o;
                    float s = Expand((t - lag) * m);
                    float3 jit = normalize(c - 0.5) * 0.16;
                    p = q * s + (jit + _Axis.xyz * _Axis.w) * (s - 1);
                    heatScale = 1.15 - length(q) * 0.75;
                    age = t - lag;
                }
                else
                {
                    float3 ax = _Axis.xyz;
                    float3 e1 = normalize(cross(ax, abs(ax.y) < 0.9 ? float3(0, 1, 0) : float3(1, 0, 0))), e2 = cross(ax, e1);
                    float r = lerp(_Speed.x, _Speed.y, pow(a.y, 1.2));
                    r *= 1 + 0.02 * sin(a.y * 90); // 잔물결처럼 성긴 틈
                    float th = a.z * 2 * PI + (t + 40) * pow(r, -1.5);
                    p = (e1 * cos(th) + e2 * sin(th)) * r + ax * (c.x - 0.5) * _Axis.w * r * (0.4 + 2.5 * exp(-t * 0.15));
                }
                if (alive <= 0) return o;

                float3 ws = _Center.xyz + p * _Center.w;
                float4 cs = TransformWorldToHClip(ws);
                if (cs.w <= 0) return o;
                float px = size * _Center.w / cs.w * abs(UNITY_MATRIX_P[1][1]) * _ScreenParams.y * 0.5;
                float want = max(px, _Size.z);
                float cover = min(1, pow(px / want, 1.1) + 0.06); // 최소 크기로 키운 만큼 옅게
                want = min(want, 160);
                float2 corner = k == 0 ? float2(-1.732, -1) : k == 1 ? float2(1.732, -1) : float2(0, 2);
                o.cs = cs;
                o.cs.xy += SV_PixelToClip(corner * want, cs);
                o.uv = corner;

                float heat = _Look.x * heatScale * exp(-age * _Look.y * (1.6 - 1.1 * small));
                // 햇빛: 그림자 (천체 뒤쪽이면 어둡다)
                float3 L = SV_SunDir(ws);
                float along = dot(p, L), side = length(p - L * along);
                float lit = along < 0 ? smoothstep(0.93, 1.03, side) : 1;
                if (_Mode > 0.5 && _Mode < 1.5) lit = 0.35 + 0.65 * smoothstep(0.2, 1.2, length(p));
                float3 cold = _Tone.rgb * (0.65 + 0.7 * c.z) * SV_SunIntensity(ws) * lit * _Look.w + _Tone.rgb * SV_FlashLight(ws, normalize(p));
                float op = _Look.z * fade * cover;
                o.col = float4(SV_Hot(heat) * op, op);
                o.rock = float4(cold * op, _Soft > 0.5 ? 0 : smoothstep(1.5, 5.0, want)); // 크게 보이는 것만 돌 모양으로
                float3 Lv = mul((float3x3)UNITY_MATRIX_V, L);
                float ca = cos(c.x * 6.28 + age * (a.x - 0.5) * 3), sa = sin(c.x * 6.28 + age * (a.x - 0.5) * 3);
                o.sun = Lv;
                o.uv = float2(corner.x * ca - corner.y * sa, corner.x * sa + corner.y * ca);
                o.sun.xy = float2(Lv.x * ca - Lv.y * sa, Lv.x * sa + Lv.y * ca);
                o.col.w = op + floor(c.y * 63) * 4; // 씨앗을 같이 싣는다
                return o;
            }

            float4 frag(V i) : SV_Target
            {
                float r2 = dot(i.uv, i.uv);
                if (r2 > 1) discard;
                float seed = floor(i.col.w / 4 + 0.01), op = i.col.w - seed * 4;
                float s = 1 - r2;
                float3 dot3 = (i.col.rgb + i.rock.rgb) * s * (1.5 - 0.5 * s);
                if (i.rock.w < 0.01)
                    return float4(dot3 * _SV_Exposure, op * s) * (_Soft > 0.5 ? s : 1);
                // 모난 돌: 평면 몇 개로 깎은 덩어리
                float3 n = float3(i.uv, sqrt(max(1 - r2, 0)));
                float best = -1; float3 fn = n;
                [unroll] for (int k = 0; k < 9; k++)
                {
                    float3 f = normalize(float3(frac(sin(seed * 3.1 + k * 12.9) * 4375.5), frac(sin(seed * 5.7 + k * 7.3) * 2841.3), frac(sin(seed * 1.9 + k * 4.1) * 9127.1)) * 2 - 1);
                    f.z = abs(f.z);
                    float h = dot(n, f);
                    if (h > best) { best = h; fn = f; }
                }
                float edge = 0.62 + 0.30 * best * best;
                float cut = 1 - smoothstep(edge - 0.05, edge, sqrt(r2));
                float lam = saturate(dot(normalize(fn + n * 0.4), i.sun)) * 1.25 + 0.06;
                float3 rock = (i.rock.rgb * lam + i.col.rgb * (0.55 + 0.6 * frac(best * 7 + seed * 0.37))) * cut;
                return lerp(float4(dot3 * _SV_Exposure, op * s), float4(rock * _SV_Exposure, op * cut), i.rock.w);
            }
            ENDHLSL
        }
    }
}
