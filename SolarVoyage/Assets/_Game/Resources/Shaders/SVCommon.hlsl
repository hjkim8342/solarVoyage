#ifndef SV_COMMON_INCLUDED
#define SV_COMMON_INCLUDED

// 매 프레임 GameRoot가 넣는 전역 값. 위치는 모두 카메라 기준 (카메라 = 원점, floating origin).
float3 _SV_SunPos;        // 태양 중심 (카메라 기준, m)
float  _SV_SunRadius;     // 태양 반지름 (m)
float4 _SV_SunColor;      // 빛 색 · 세기 (HDR)
float  _SV_Exposure;      // 전체 노출

float4 _SV_FlashPos;      // 폭발 섬광 위치 (카메라 기준, m), w = 빛이 세기 1이 되는 거리 (0 = 없음)
float4 _SV_FlashColor;    // 섬광 색 · 세기 (HDR)

// 폭발 섬광이 비추는 빛 (거리 제곱에 반비례, 가까우면 한도)
float3 SV_FlashLight(float3 worldPos, float3 n)
{
    if (_SV_FlashPos.w <= 0) return 0;
    float3 d = _SV_FlashPos.xyz - worldPos;
    float r = max(length(d), 1);
    float k = _SV_FlashPos.w / r;
    return _SV_FlashColor.rgb * min(k * k, 4) * saturate(dot(n, d / r) * 0.9 + 0.1);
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
