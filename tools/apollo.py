"""아폴로 11호 사령선 길 (추정).

사람이 탄 우주선의 위치 기록은 Horizons에 없다. 로켓 3단(S-IVB) 기록의 첫 상태에서 떠나, 알려진 시각
(달 궤도 진입 · 지구로 출발 · 대기권 진입 · 착수)과 장소에 맞는 두 물체 궤도를 이어 만든다.
"""
import numpy as np
from horizons import vectors, sec

MU_E, MU_M, SOI = 398600.4355, 4902.8, 66000.0
R_ORBIT = 1737.4 + 111


def unit(v): return v / np.linalg.norm(v)


def rotate(v, axis, a):
    return v * np.cos(a) + np.cross(axis, v) * np.sin(a) + axis * (axis @ v) * (1 - np.cos(a))


def lambert(B, r1, r2, tof, mu, normal):
    a, b = np.linalg.norm(r1), np.linalg.norm(r2); cos = r1 @ r2 / a / b
    sin = np.sqrt(1 - cos * cos) * (1 if np.cross(r1, r2) @ normal >= 0 else -1)
    A = sin * np.sqrt(a * b / (1 - cos))
    def f(z):
        c, s = (x[0] for x in B.stumpff(np.array([float(z)])))
        y = a + b + A * (z * s - 1) / np.sqrt(c)
        return (-1, y) if y < 0 else ((np.sqrt(y / c) ** 3 * s + A * np.sqrt(y)) / np.sqrt(mu), y)
    lo, hi = -64.0, 4 * np.pi ** 2 - 1e-9
    for _ in range(100):
        m = (lo + hi) / 2
        if f(m)[0] < tof: lo = m
        else: hi = m
    y = f(lo)[1]; F = 1 - y / a; g = A * np.sqrt(y / mu)
    return (r2 - F * r1) / g, ((1 - y / b) * r2 - r1) / g


def ecef(lat, lon, alt, t):
    """지구 위 한 점 (도, km) → J2000 황도 좌표."""
    d = t / 86400
    th = np.radians(280.46061837 + 360.98564736629 * d + lon); la = np.radians(lat); r = 6371 + alt
    x, y, z = r * np.cos(la) * np.cos(th), r * np.cos(la) * np.sin(th), r * np.sin(la)
    e = np.radians(23.4392794); return np.array([x, np.cos(e) * y + np.sin(e) * z, -np.sin(e) * y + np.cos(e) * z])


def make(B):
    moon = lambda t: B.rel("sat_301", np.array([t]))[0]
    moon_v = lambda t: (moon(t + 30) - moon(t - 30)) / 60
    T = B.TDB - 28  # 1969년 UTC → TDB 약 41초
    t0 = sec("1969-07-16 16:41"); loi = sec("1969-07-19 17:21:50") + T; tei = sec("1969-07-22 04:55:42") + T
    entry = sec("1969-07-24 16:35:05") + T; splash = sec("1969-07-24 16:50:35") + T
    s0 = vectors("-399110", "500@399", t0, t0 + 60, 60)[0]; r0, v0 = s0[1:4], s0[4:7]
    plane = unit(np.cross(r0, v0)); north = unit(np.cross(moon(loi), moon_v(loi)))

    def hyperbola(s, vinf2, n, incoming):
        e = 1 + R_ORBIT * vinf2 / MU_M; nu = np.arccos(-1 / e)
        p = rotate(-s, n, nu) if incoming else rotate(s, n, -nu)
        return p * R_ORBIT, np.cross(n, p) * np.sqrt(vinf2 + 2 * MU_M / R_ORBIT)

    def crossing(r, v, sign):  # 달 영향권 경계를 지나는 때 (최근접에서 몇 초)
        lo, hi = 0.0, 3 * 86400.0
        for _ in range(60):
            m = (lo + hi) / 2
            if np.linalg.norm(B.propagate(r, v, MU_M, sign * m)[0][0]) < SOI: lo = m
            else: hi = m
        return sign * lo

    def normal_for(s): return unit(-north + (north @ s) * s)  # 달 공전과 반대로 도는 (역행) 면

    # 가는 길
    ts = loi - 16 * 3600; target = moon(ts)
    for _ in range(40):
        va, vb = lambert(B, r0, target, ts - t0, MU_E, plane)
        rel = vb - moon_v(ts); d = target - moon(ts)
        vinf2 = rel @ rel - 2 * MU_M / SOI; s = unit(rel); n_in = normal_for(s)
        rp, vp = hyperbola(s, vinf2, n_in, True)
        dt = crossing(rp, vp, -1); rs, vs = (x[0] for x in B.propagate(rp, vp, MU_M, dt))
        # 영향권 경계에서의 속도 방향은 무한히 먼 곳의 방향과 조금 다르다: 실제 들어오는 방향에 맞춘다
        corr = unit(rel) - unit(vs); s = unit(s + corr); rp, vp = hyperbola(s, vinf2, normal_for(s), True)
        dt = crossing(rp, vp, -1); rs, vs = (x[0] for x in B.propagate(rp, vp, MU_M, dt))
        ts = loi + dt; target = moon(ts) + rs
    n_in = normal_for(s); p_in, v_in = rp, vp
    print(f"   아폴로: 떠나는 속도 차이 {np.linalg.norm(va - v0) * 1000:.0f} m/s, 달 경계 속도 차이 {np.linalg.norm(vs + moon_v(ts) - vb) * 1000:.0f} m/s")
    segs = []
    grid = lambda a, b, n: np.linspace(a, b, n)
    def arc(center, r, v, mu, base, a, b, n):
        t = grid(a, b, n); R, V = B.propagate(r, v, mu, t - base); segs.append((center, np.column_stack([t, R, V])))
    arc("earth", r0, va, MU_E, t0, t0, ts, 16); arc("sat_301", p_in, v_in, MU_M, loi, ts, loi, 12)

    # 오는 길
    land = ecef(-3.19, 171.96, 122, entry)
    te = tei + 16 * 3600; start = moon(te)
    for _ in range(40):
        wa, wb = lambert(B, start, land, entry - te, MU_E, plane)
        rel = wa - moon_v(te); vinf2 = rel @ rel - 2 * MU_M / SOI; s = unit(rel)
        rq, vq = hyperbola(s, vinf2, normal_for(s), False)
        dt = crossing(rq, vq, 1); rs, vs = (x[0] for x in B.propagate(rq, vq, MU_M, dt))
        s = unit(s + unit(rel) - unit(vs)); rq, vq = hyperbola(s, vinf2, normal_for(s), False)
        dt = crossing(rq, vq, 1); rs, vs = (x[0] for x in B.propagate(rq, vq, MU_M, dt))
        te = tei + dt; start = moon(te) + rs
    n_out = normal_for(s)
    fpa = np.degrees(np.arcsin(unit(land) @ unit(wb)))
    print(f"   지구로 출발 경계 속도 차이 {np.linalg.norm(vs + moon_v(te) - wa) * 1000:.0f} m/s, 대기권 진입 {np.linalg.norm(wb):.2f} km/s, 각도 {fpa:.1f}°")

    # 달 궤도: 들어온 곳에서 나갈 곳까지 정수 바퀴 + 각도. 면은 조금씩 옮겨 간다
    w = np.sqrt(MU_M / R_ORBIT ** 3); span = tei - loi
    a_out = np.arctan2(np.cross(unit(p_in), unit(rq)) @ n_in, unit(p_in) @ unit(rq)) % (2 * np.pi)
    turns = round((w * span - a_out) / (2 * np.pi)); total = turns * 2 * np.pi + a_out; rate = total / span
    radius = (MU_M / rate ** 2) ** (1 / 3)
    print(f"   달 궤도 {turns}바퀴, 반지름 {R_ORBIT:.0f} → {radius:.0f} km, 두 궤도면 차이 {np.degrees(np.arccos(n_in @ n_out)):.1f}°")
    rows = []
    tt = grid(loi, tei, int(span / 900) + 1)
    def at(t):
        x = (t - loi) / span; n = unit(n_in * (1 - x) + n_out * x)
        base = unit(p_in) - n * (unit(p_in) @ n); ang = rate * (t - loi)
        q = unit(rq) - n * (unit(rq) @ n)  # 끝에서 정확히 나갈 자리에 닿게 기준 방향도 옮긴다
        pa = rotate(unit(base), n, ang); pb = rotate(unit(q), n, ang - total)
        k = min(1, min(t - loi, tei - t) / 14400); k = k * k * (3 - 2 * k)
        return unit(pa * (1 - x) + pb * x) * (R_ORBIT + (radius - R_ORBIT) * k)
    for t in tt: rows.append(np.concatenate([[t], at(t), (at(min(t + 1, tei)) - at(max(t - 1, loi))) / (min(t + 1, tei) - max(t - 1, loi))]))
    segs.append(("sat_301", np.array(rows)))
    arc("sat_301", rq, vq, MU_M, tei, tei, te, 12); arc("earth", start, wa, MU_E, te, te, entry, 16)
    # 대기권: 진입 지점에서 착수 지점까지
    end = sec("1969-07-24 16:50:35") + T
    def down(t):
        x = np.clip((t - entry) / (end - entry), 0, 1); y = 1 - (1 - x) ** 2.2
        alt = 122 * (1 - x) ** 1.6
        a, b = unit(ecef(-3.19, 171.96, 0, t)), unit(ecef(13.30, -169.15, 0, t)); g = np.arccos(a @ b)
        return (a * np.sin((1 - y) * g) + b * np.sin(y * g)) / np.sin(g) * (6371 + alt + .05)
    segs.append(("earth", np.array([np.concatenate([[t], down(t), (down(min(t + .5, end)) - down(max(t - .5, entry))) / (min(t + .5, end) - max(t - .5, entry))]) for t in grid(entry, end, 94)])))
    return segs
