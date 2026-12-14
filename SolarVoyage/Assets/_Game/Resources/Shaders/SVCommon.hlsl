#ifndef SV_COMMON_INCLUDED
#define SV_COMMON_INCLUDED

// 매 프레임 GameRoot가 넣는 전역 값. 위치는 모두 카메라 기준 (카메라 = 원점, floating origin).
float3 _SV_SunPos;        // 태양 중심 (카메라 기준, m)
float  _SV_SunRadius;     // 태양 반지름 (m)
float4 _SV_SunColor;      // 빛 색 · 세기 (HDR)

float4 _SV_FlashPos;      // 충돌의 빛: 위치 (카메라 기준, m), w = 가장 클 때 반지름 (m, 0 = 없음)
float4 _SV_FlashColor;    // 빛 색 × (빛나는 크기의 제곱 ÷ 거리의 제곱)이 1일 때의 세기
float4 _SV_FlashTime;     // 닿고 나서 지난 시간, 가장 밝은 때, 식는 시간 (초), w = 대기 속 핵이면 1 (ImpactFlash와 같은 곡선)

// 충돌의 빛이 비추는 세기. 빛은 광속으로 간다: 먼 곳에는 거리 ÷ c 만큼 늦게 닿는다.
float3 SV_FlashLight(float3 worldPos, float3 n)
{
    if (_SV_FlashPos.w <= 0) return 0;
    float3 d = _SV_FlashPos.xyz - worldPos;
    float r = max(length(d), 1);
    float s = _SV_FlashTime.x - r / 2.99792458e8;
    if (s <= 0) return 0;
    float x = s / _SV_FlashTime.y, x2 = min(x * x, 1e8);
    float power = x <= 1 || _SV_FlashTime.w > 0.5 ? 2 * x2 / (1 + x2 * x2) : exp(-(s - _SV_FlashTime.y) / _SV_FlashTime.z);
    float size = _SV_FlashPos.w * min(_SV_FlashTime.w > 0.5 ? pow(x, 0.4) : x, 1) / r;
    // 비스듬한 정도는 누른 뒤에 곱한다 (먼저 곱하면 밝을 때 명암 경계가 칼로 자른 듯해진다).
    // 가까이에서는 햇빛의 수천 배다: 눈처럼 로그로 눌러서, 한도에 잘려 경계가 생기지 않게
    float suns = power * size * size * _SV_FlashColor.w;
    return _SV_FlashColor.rgb * (log2(1 + suns) * 0.55 * sqrt(power) * saturate(dot(n, d / r)));
}

// 태양이 화면에서 크게 보이는 정도 (0 = 멀다, 1 = 가깝다). 가까우면 눈부심을 줄여 표면이 보이게 한다.
float SV_SunNear()
{
    return smoothstep(0.015, 0.2, _SV_SunRadius / max(length(_SV_SunPos), 1));
}

float3 SV_SunDir(float3 worldPos)
{
    return normalize(_SV_SunPos - worldPos);
}

// 태양에서 멀어질수록 조금 어두워지게 (실제 1/r² 대신 보기 좋게 완만하게).
float SV_SunIntensity(float3 worldPos)
{
    float au = length(_SV_SunPos - worldPos) / 1.495978707e11;
    return clamp(pow(max(au, 0.05), -0.5), 0.3, 2.0);
}

// 값 잡음 (3D) — 데이터가 없는 천체 표면을 조금 울퉁불퉁하게.
float SV_Hash(float3 p)
{
    p = frac(p * 0.3183099 + 0.1);
    p *= 17.0;
    return frac(p.x * p.y * p.z * (p.x + p.y + p.z));
}

float SV_Noise(float3 x)
{
    float3 i = floor(x);
    float3 f = frac(x);
    f = f * f * (3.0 - 2.0 * f);
    return lerp(lerp(lerp(SV_Hash(i + float3(0, 0, 0)), SV_Hash(i + float3(1, 0, 0)), f.x),
                     lerp(SV_Hash(i + float3(0, 1, 0)), SV_Hash(i + float3(1, 1, 0)), f.x), f.y),
                lerp(lerp(SV_Hash(i + float3(0, 0, 1)), SV_Hash(i + float3(1, 0, 1)), f.x),
                     lerp(SV_Hash(i + float3(0, 1, 1)), SV_Hash(i + float3(1, 1, 1)), f.x), f.y), f.z);
}

float SV_Fbm(float3 p)
{
    float v = 0.0, a = 0.5;
    [unroll] for (int i = 0; i < 5; i++)
    {
        v += a * SV_Noise(p);
        p = p * 2.03 + 11.7;
        a *= 0.5;
    }
    return v;
}

// 화면 픽셀 크기 → 클립 공간 오프셋.
float2 SV_PixelToClip(float2 px, float4 clipPos)
{
    return px * 2.0 / _ScreenParams.xy * clipPos.w;
}

#endif
