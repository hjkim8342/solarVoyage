#ifndef SV_IMPACT_INCLUDED
#define SV_IMPACT_INCLUDED

// 공격 · 충돌 그림의 공용 함수 (09 문서). 천체 반지름 = 1 단위, 천체에 붙은 좌표.
#define SV_MAX_HITS 128
#define SV_MAX_BURNS 40
float4 _HitDir[SV_MAX_HITS]; // xyz 맞은 곳 방향, w 크레이터 반지름
float4 _HitA[SV_MAX_HITS];   // x 그을린 반지름, y 열 0 ~ 1, z 충격파가 간 거리 (라디안), w 충격파 세기
float4 _HitB[SV_MAX_HITS];   // x 갈라지고 녹은 반지름 (라디안, π 이상 = 전체), y 크레이터 깊이 배수, z 씨앗, w 되떨어지는 파편의 빛
float4 _HitC[SV_MAX_HITS];   // x 식고 남은 붉은빛 0 ~ 1, y 가스 행성의 자국이 남은 정도 0 ~ 1
float4 _Burn[SV_MAX_BURNS];  // 레이저: xyz 방향, w 반지름
float4 _BurnHeat[SV_MAX_BURNS]; // x 열
float _HitCount, _BurnCount;
float _Fluid; // 0 암석, 1 가스 행성, 2 별
float4 _CraterDepth; // x 큰 크레이터 깊이 계수 (km), y 반지름 (km). ImpactMath.CraterDepth와 같은 식
float _Relief; // 땅이 버틸 수 있는 가장 큰 높낮이 (반지름 = 1). 0이면 한도 없음

// 뜨거운 정도 h (0 = 식음, 0.3 = 검붉음, 0.6 = 주황, 1 = 흰빛) → 빛
float3 SV_Hot(float h)
{
    h = max(h, 0);
    return float3(h * h * 3.0, pow(h, 3.3) * 1.75, pow(h, 5.5) * 1.15);
}

// 두 방향 사이 각도 (작은 각도에서도 정밀하게)
float SV_Angle(float3 a, float3 b)
{
    return 2 * asin(saturate(length(a - b) * 0.5));
}

// 파인 높이 (반지름 1 단위). x = 거리 ÷ 크레이터 반지름
float SV_CraterHeight(float x)
{
    float floorPart = x < 1 ? -(1 - x * x) * 0.30 + (x < 0.22 ? (0.22 - x) * 0.35 : 0) : 0;
    float rim = exp(-abs(x - 1.04) * (x < 1.04 ? 9 : 3.2)) * 0.085;
    return floorPart + rim;
}

// 크레이터 깊이 · 테두리의 크기 (반지름 = 1): 작은 것은 지름에 비례하고, 큰 것은 무너져 납작해진다 (Pike 1980).
float SV_CraterScale(float rc)
{
    if (_CraterDepth.x <= 0) return rc;
    float deep = _CraterDepth.x * pow(2 * rc * _CraterDepth.y, 0.301) / _CraterDepth.y; // 반지름 = 1 단위
    return min(rc, deep / 0.30);
}

// 새 크레이터가 앞선 지형을 얼마나 남기는지: 안쪽은 새로 판다 (0), 테두리 밖은 그대로 (1).
float SV_CraterKeep(float x)
{
    return smoothstep(0.9, 1.5, x);
}

// 꼭짓점을 크레이터 모양으로 누른다 (큰 것만. 작은 것은 법선으로 그린다).
float3 SV_DentVertex(float3 p)
{
    float3 q = normalize(p);
    float h = 0;
    for (int i = 0; i < (int)_HitCount; i++) // 옛것부터: 새 크레이터 안은 새로 판 모양으로 덮는다
    {
        float rc = _HitDir[i].w;
        if (rc < 0.03) continue;
        float d = SV_Angle(q, _HitDir[i].xyz);
        if (d > rc * 3) continue;
        d *= 1 + (SV_Noise(q * (3.0 / rc) + _HitB[i].z) - 0.5) * 0.22;
        h = h * SV_CraterKeep(d / rc) + SV_CraterHeight(d / rc) * SV_CraterScale(rc) * _HitB[i].y;
    }
    if (_Relief > 0) h = clamp(h, -_Relief, _Relief);
    if (_Fluid > 0.5)
        for (int j = 0; j < (int)_HitCount; j++)
        {
            // 땅이 없으니 파이지 않고 출렁인다: 맞은 곳에서 퍼지는 물결
            float x = SV_Angle(q, _HitDir[j].xyz) - _HitA[j].z;
            h += sin(x * 14) * exp(-abs(x) * 2.2) * _HitA[j].w * 0.03;
        }
    return p * (1 + h);
}

// 가스 행성: 구름 띠가 맞은 곳 둘레로 말려 돈다. 그림을 읽을 방향을 바꾼다.
float3 SV_Swirl(float3 q)
{
    for (int i = 0; i < (int)_HitCount; i++)
    {
        float m = min(_HitB[i].x, 2.2) * _HitC[i].y;
        if (m <= 0) continue;
        float3 a = _HitDir[i].xyz;
        float d = SV_Angle(q, a);
        float t = 2.6 * exp(-d / (0.35 * m)) * saturate(m) + (SV_Fbm(q * 4 + _HitB[i].z) - 0.5) * 0.9 * saturate(m) * exp(-d / m);
        q = q * cos(t) + cross(a, q) * sin(t) + a * dot(a, q) * (1 - cos(t));
    }
    return normalize(q);
}

struct SV_Damage
{
    float3 slope;   // 법선에 더할 기울기 (천체 좌표)
    float scorch;   // 그을음 0 ~ 1
    float bright;   // 튀어 나온 밝은 흙 (공기 없는 천체의 방사 무늬)
    float melt;     // 녹아서 원래 무늬가 사라진 정도
    float3 glow;    // 스스로 내는 빛
};

// 표면 한 점의 손상. q = 천체에 붙은 방향.
SV_Damage SV_GetDamage(float3 q)
{
    SV_Damage o;
    o.slope = 0; o.scorch = 0; o.bright = 0; o.melt = 0; o.glow = 0;
    int n = (int)_HitCount;
    for (int i = 0; i < n; i++)
    {
        float3 dir = _HitDir[i].xyz;
        float rc = max(_HitDir[i].w, 1e-6), scorchR = _HitA[i].x, heat = _HitA[i].y, meltR = _HitB[i].x, seed = _HitB[i].z;
        float left = _HitC[i].x, soot = _HitC[i].y;
        float d = SV_Angle(q, dir);
        // 충격파 고리: 표면을 따라 퍼진다
        if (_HitA[i].w > 0.001)
        {
            float w = max(_HitA[i].z * 0.06, scorchR * 0.04);
            float ring = exp(-pow((d - _HitA[i].z) / max(w, 1e-5), 2)) * _HitA[i].w * (_Fluid > 0.5 ? 0.18 : 1);
            o.glow += ring * float3(1.0, 0.62, 0.34);
        }
        // 튀었다가 다시 떨어지는 암석이 공기 · 표면을 달군다
        if (_HitB[i].w > 0.001 && d < _HitA[i].z)
        {
            float sp = SV_Noise(q * 210 + seed + _HitB[i].w * 5) * SV_Noise(q * 30 - seed);
            float far = saturate(1.25 - d / 3.6);
            o.glow += SV_Hot(saturate(sp * 3.4 - 1.35) * _HitB[i].w * far) + float3(0.10, 0.028, 0.008) * _HitB[i].w * far;
        }
        float reach = max(max(scorchR * 2.2, rc * 4), meltR * 1.25);
        if (d > reach) continue;

        float3 away = q - dir * dot(q, dir);
        float al = length(away);
        away = al > 1e-7 ? away / al : 0;
        float fq = 1 / max(scorchR, 1e-6);
        float3 local = (q - dir) * fq; // 맞은 곳 둘레 좌표 (작은 자국도 자세히)
        float warp = SV_Fbm(local * 2.3 + seed) - 0.5;
        float sx = d / max(scorchR, 1e-6) * (1 + warp * 0.9);
        o.scorch = max(o.scorch, (1 - smoothstep(0.25, 1.0, sx)) * (_Fluid > 0.5 ? 0.92 : 0.6) * soot);

        // 방사 무늬: 맞은 곳에서 뻗는 밝고 어두운 줄기
        float3 u = normalize(cross(dir, abs(dir.y) < 0.9 ? float3(0, 1, 0) : float3(1, 0, 0)));
        float ang = atan2(dot(away, cross(dir, u)), dot(away, u));
        float ray = SV_Noise(float3(cos(ang) * 7, sin(ang) * 7, seed)) * SV_Noise(float3(cos(ang) * 17, sin(ang) * 17, seed + 5));
        o.bright = max(o.bright, saturate(ray * 2.4 - 0.25) * (1 - smoothstep(0.6, 2.2, d / max(scorchR, 1e-6))) * smoothstep(0.9, 1.4, d / rc));

        if (_Fluid > 0.5)
        {
            // 검은 자국 (슈메이커-레비 9처럼 가운데 점과 한쪽으로 퍼진 초승달) + 안쪽에서 새어 나오는 빛
            float n1 = SV_Fbm(q * 9 + seed), n2 = SV_Fbm(q * float3(5, 26, 5) - seed);
            float spot = exp(-pow(d / max(rc * 1.1, 1e-6), 2));
            o.glow += SV_Hot(left * heat * (0.95 * spot + 0.25 * exp(-d / (rc * 2.5))) * (0.7 + 0.6 * n1));
            if (meltR > 0)
            {
                float e2 = exp(-pow(d / (meltR * 0.75), 2));
                float tear = saturate((n2 * 0.6 + n1 * 0.6 - 0.62 + heat * 0.22) * 4) * e2;
                o.glow += SV_Hot(left * tear * (0.30 + 0.55 * heat));
                o.scorch = max(o.scorch, saturate(n1 * 1.8 - 0.6) * e2 * 0.6 * soot);
            }
            continue;
        }
        // 크레이터 모양
        float cw = SV_Noise((q - dir) / rc * 3 + seed) - 0.5;
        float x = d / rc * (1 + cw * 0.22);
        if (x < 4)
        {
            float e = 0.03;
            float flat = SV_CraterScale(rc) / rc; // 큰 크레이터는 납작하다
            float dh = (SV_CraterHeight(x + e) - SV_CraterHeight(max(x - e, 0))) / (2 * e) * _HitB[i].y * sqrt(flat); // 낮아도 테두리 그늘은 보인다
            float rough = (SV_Fbm((q - dir) / rc * 9 + seed) - 0.5) * smoothstep(3.0, 0.6, x) * sqrt(flat);
            o.slope = o.slope * SV_CraterKeep(x) - away * (dh * 1.5 + rough * 0.8);
            // 녹은 바닥: 가운데가 가장 뜨겁고, 식으면서 얼룩지고 금만 남는다
            float crust = SV_Fbm((q - dir) / rc * 6 - seed);
            float pool = saturate((1.12 - x) * 2.2);
            float hot = heat * 1.25 - crust * (1.15 - heat) * 1.1;
            o.glow += SV_Hot(left * saturate(hot) * pool);
            o.melt = max(o.melt, pool * 0.55);
        }

        // 넓게 갈라지고 녹은 땅 (3 · 4등급)
        if (meltR > 0)
        {
            float edge = 1 - smoothstep(meltR * 0.75, meltR * 1.1, d * (1 + warp * 0.35));
            if (meltR > 3.2) edge = 1;
            if (edge > 0.001)
            {
                float3 c = q * 7 + (SV_Fbm(q * 5 + seed) - 0.5) * 2.2;
                float f1 = abs(SV_Noise(c) * 2 - 1), f2 = abs(SV_Noise(c * 2.7 + 9) * 2 - 1), f3 = abs(SV_Noise(c * 7.1 - 4) * 2 - 1);
                float crack = max(max(1 - f1 * 5, (1 - f2 * 6) * 0.8), (1 - f3 * 5) * 0.55);
                float near = saturate(1 - d / max(min(meltR, 3.2), 1e-4));
                float lake = saturate((heat * 1.35 - 0.35 + near * 0.9 * heat - SV_Fbm(q * 4 - seed)) * 4);
                float hot = max(saturate(crack) * (0.35 + heat * 0.65), lake * heat * (0.75 + 0.35 * f2));
                o.glow += SV_Hot(left * hot * 0.86) * edge;
                o.melt = max(o.melt, edge);
            }
        }
    }
    int m = (int)_BurnCount;
    for (int j = 0; j < m; j++)
    {
        float r = _Burn[j].w;
        float d = length(q - _Burn[j].xyz) / max(r, 1e-7);
        if (d > 3.5) continue;
        float nz = SV_Noise((q - _Burn[j].xyz) / r * 3 + j);
        d *= 0.85 + nz * 0.4;
        o.scorch = max(o.scorch, (1 - smoothstep(0.7, 3.0, d)) * 0.85);
        o.glow += SV_Hot(_BurnHeat[j].x * (1 - smoothstep(0.3, 1.3, d)) * (0.75 + nz * 0.4));
        o.melt = max(o.melt, (1 - smoothstep(0.6, 1.1, d)) * 0.8);
    }
    return o;
}

// 충격파가 쓸고 지나간 하늘: 구름이 걷힌 정도 0 ~ 1
float SV_Cleared(float3 q)
{
    float c = 0;
    for (int i = 0; i < (int)_HitCount; i++)
    {
        float d = SV_Angle(q, _HitDir[i].xyz);
        float r = min(_HitA[i].z, max(_HitA[i].x * 2.5, _HitB[i].x));
        c = max(c, 1 - smoothstep(r * 0.7, r * 1.02 + 1e-6, d));
    }
    return c;
}
#endif
