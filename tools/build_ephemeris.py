"""천체 정밀 위치 (StreamingAssets/data/ephemeris.bin): JPL Horizons 위치를 체비쇼프 다항식으로 줄여 담는다.

- 행성 · 명왕성 · 지구-달 질량 중심: 태양 기준, 달: 지구 기준 (1968 ~ 2051년)
- 탐사선이 들른 위성: 행성 기준, 탐사선이 머문 기간
- 탐사선이 지나간 소행성 · 혜성: 태양 기준, 그때만
이 기간 밖은 게임이 예전 방식(근사 궤도 요소)으로 부드럽게 넘어간다.

  python3 tools/build_ephemeris.py        (numpy 필요)
"""
import os, struct, sys
import numpy as np
from horizons import vectors, sec, ROOT

OUT = os.path.join(ROOT, "SolarVoyage", "Assets", "StreamingAssets", "data", "ephemeris.bin")
DAY = 86400.0
ALL = [("1968-01-01", "2051-01-01")]
JUP = [("1973-06-01", "1980-01-01"), ("1995-06-01", "2003-10-15"), ("2007-01-01", "2007-05-01"), ("2016-05-01", "2028-09-15")]
SAT = [("1979-07-01", "1981-11-01"), ("2004-03-01", "2017-10-01")]

# (게임 id, Horizons 대상, 중심, 구간들, 조각 길이(일), 계수 수, 8바이트 저장?)
BODIES = [
    ("mercury", "199", "500@10", ALL, 8, 14, True), ("venus", "299", "500@10", ALL, 16, 11, True),
    ("emb", "3", "500@10", ALL, 16, 12, True), ("mars", "499", "500@10", ALL, 32, 11, True),
    ("jupiter", "5", "500@10", ALL, 32, 8, True), ("saturn", "6", "500@10", ALL, 32, 8, True),
    ("uranus", "7", "500@10", ALL, 32, 8, True), ("neptune", "8", "500@10", ALL, 32, 8, True),
    ("mp_134340", "9", "500@10", ALL, 32, 8, True),
    ("sat_301", "301", "500@399", ALL, 4, 11, False),
    ("sat_501", "501", "500@599", JUP, .9, 10, False), ("sat_502", "502", "500@599", JUP, 1.8, 10, False),
    ("sat_503", "503", "500@599", JUP, 3.6, 10, False), ("sat_504", "504", "500@599", JUP, 5, 10, False),
    ("sat_505", "505", "500@599", JUP, .25, 10, False),
    ("sat_601", "601", "500@699", SAT, .47, 10, False), ("sat_602", "602", "500@699", SAT, .68, 10, False),
    ("sat_603", "603", "500@699", SAT, .94, 10, False), ("sat_604", "604", "500@699", SAT, 1.37, 10, False),
    ("sat_605", "605", "500@699", SAT, 2.25, 10, False), ("sat_606", "606", "500@699", SAT, 8, 11, False),
    ("sat_607", "607", "500@699", SAT, 8, 12, False), ("sat_608", "608", "500@699", SAT, 16, 10, False),
    ("sat_609", "609", "500@699", [("2004-03-01", "2005-06-01")], 16, 10, False),
] + [(f"sat_{c}", str(c), "500@799", [("1985-11-01", "1986-04-01")], s, 10, False)
     for c, s in ((701, 1.25), (702, 2), (703, 4), (704, 6), (705, .7))] + [
    ("sat_801", "801", "500@899", [("1989-06-01", "1989-12-01")], 2.9, 10, False),
    ("sat_901", "901", "500@999", [("2015-05-01", "2015-10-01")], 3.2, 10, False),
    ("mp_951", "951;", "500@10", [("1991-08-01", "1992-01-01")], 32, 9, True),
    ("mp_243", "243;", "500@10", [("1993-06-01", "1993-12-01")], 32, 9, True),
    ("mp_2867", "2867;", "500@10", [("2008-07-01", "2008-12-01")], 32, 9, True),
    ("mp_21", "21;", "500@10", [("2010-05-01", "2010-10-01")], 32, 9, True),
    ("comet_67P/Churyumov-Gerasimenko", "1000012", "500@10", [("2014-01-15", "2016-10-01")], 16, 12, True),
    ("mp_486958", "2486958", "500@10", [("2018-09-01", "2019-06-01")], 32, 8, True),
]


def fit(a, t0, seg, nseg, n):
    """위치와 속도를 함께 최소제곱으로 맞춘다. 조각 끝은 이웃과 같은 자료를 써서 거의 이어진다."""
    coef = np.empty((nseg, 3, n)); worst = 0
    for s in range(nseg):
        lo, hi = t0 + s * seg, t0 + (s + 1) * seg
        i, j = np.searchsorted(a[:, 0], [lo - 1, hi + 1])
        r = a[i:j]
        x = np.clip(2 * (r[:, 0] - lo) / seg - 1, -1, 1)
        P = np.polynomial.chebyshev.chebvander(x, n - 1)
        D = np.stack([np.polynomial.chebyshev.chebval(x, np.polynomial.chebyshev.chebder(np.eye(n)[k])) if k else 0 * x for k in range(n)], 1)
        w = np.ones(len(x)); w[[0, -1]] = 30
        A = np.concatenate([P * w[:, None], D * 0.2])
        for k in range(3):
            b = np.concatenate([r[:, 1 + k] * w, r[:, 4 + k] * seg / 2 * 0.2])
            coef[s, k] = np.linalg.lstsq(A, b, rcond=None)[0]
        worst = max(worst, np.abs(P @ coef[s].T - r[:, 1:4]).max())
    return coef, worst


def main():
    out = [b"SVEP", struct.pack("<i", len(BODIES))]
    for id_, target, center, windows, seg_days, n, wide in BODIES:
        name = id_.encode()
        out.append(struct.pack("<B", len(name)) + name + struct.pack("<i", len(windows)))
        seg = seg_days * DAY
        for w0, w1 in windows:
            t0 = sec(w0); nseg = int(np.ceil((sec(w1) - t0) / seg))
            a = vectors(target, center, t0, t0 + nseg * seg, seg / 10)
            coef, worst = fit(a, t0, seg, nseg, n)
            out.append(struct.pack("<ddiiB", t0, seg, nseg, n, 1 if wide else 0))
            out.append(coef.astype("<f8" if wide else "<f4").tobytes())
            print(f"{id_:34s} {w0} ~ {w1}  조각 {nseg:6d}  오차 {worst:9.3f} km", flush=True)
    data = b"".join(out)
    with open(OUT, "wb") as f:
        f.write(data)
    print(f"{len(data) / 1e6:.1f} MB")


if __name__ == "__main__":
    main()
