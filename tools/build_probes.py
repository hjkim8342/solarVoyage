"""실제 탐사선 항로 (StreamingAssets/data/probes.bin · probes.json).

JPL Horizons의 위치 · 속도 기록을 받아 (horizons.py), 게임이 두 물체 궤도로 이어 그릴 수 있을 만큼만 점을 골라 담는다.
- 구간마다 중심 천체가 있다 (먼 길은 태양, 행성 영향권 안은 그 행성, 달 근처는 달).
- 두 점 사이: 앞 점에서 앞으로, 뒤 점에서 거꾸로 궤도를 이어 부드럽게 섞는다. 기록과의 차이가 허용 오차를 넘지 않게 점을 고른다.
- 최근접 시각 · 거리와 스윙바이 전후 속도는 기록에서 계산한다. 나머지 사건 시각은 공개된 임무 기록 (UTC).

먼저 build_ephemeris.py를 돌려야 한다.   python3 tools/build_probes.py [id ...]
"""
import json, os, pickle, struct, sys
import numpy as np
from horizons import vectors, sec, ROOT, CACHE

DATA = os.path.join(ROOT, "SolarVoyage", "Assets", "StreamingAssets", "data")
DAY, AU = 86400.0, 149597870.7
TDB = 69.184  # 2017년 이후 UTC → TDB. 옛날은 몇 초 ~ 25초 차이가 나지만 분 단위 표시에는 상관없다

# id: (Horizons 중심, GM km³/s², 반지름 km, 영향권 km, 부모)
BODY = {
    "sun": ("500@10", 132712440041.279, 695700, 1e12, None),
    "mercury": ("500@199", 22031.87, 2439.4, 1.1e5, "sun"), "venus": ("500@299", 324858.59, 6051.8, 6.2e5, "sun"),
    "earth": ("500@399", 398600.4355, 6371.0, 9.2e5, "sun"), "mars": ("500@499", 42828.376, 3389.5, 5.8e5, "sun"),
    "jupiter": ("500@599", 126686531.9, 69911, 4.8e7, "sun"), "saturn": ("500@699", 37931206.2, 58232, 5.4e7, "sun"),
    "uranus": ("500@799", 5793951.3, 25362, 5.2e7, "sun"), "neptune": ("500@899", 6835100.0, 24622, 8.7e7, "sun"),
    "mp_134340": ("500@999", 869.3, 1188.3, 3.1e6, "sun"),
    "sat_301": ("500@301", 4902.8, 1737.4, 6.6e4, "earth"),
    "comet_67P/Churyumov-Gerasimenko": ("500@1000012", 6.67e-7, 2.0, 2000, "sun"),
}
MOONS = {"sat_501": (5959.9, 1821.5), "sat_502": (3202.7, 1560.8), "sat_503": (9887.8, 2631.2), "sat_504": (7179.3, 2410.3),
         "sat_505": (.138, 83.5), "sat_601": (2.5, 198.2), "sat_602": (7.21, 252.1), "sat_603": (41.2, 531.1), "sat_604": (73.1, 561.4),
         "sat_605": (153.9, 763.5), "sat_606": (8978.1, 2574.8), "sat_607": (.37, 135), "sat_608": (120.5, 734.3), "sat_609": (.55, 106.5),
         "sat_701": (83.5, 578.9), "sat_702": (85.1, 584.7), "sat_703": (226.9, 788.9), "sat_704": (205.3, 761.4), "sat_705": (4.3, 235.8),
         "sat_801": (1428.5, 1352.6), "sat_901": (106.1, 606)}
PARENT = {"5": "jupiter", "6": "saturn", "7": "uranus", "8": "neptune", "9": "mp_134340"}


# ── 천체 위치 (ephemeris.bin) ──

def load_ephemeris():
    b = open(os.path.join(DATA, "ephemeris.bin"), "rb").read()
    n, = struct.unpack_from("<i", b, 4); at = 8; out = {}
    for _ in range(n):
        k = b[at]; id_ = b[at + 1:at + 1 + k].decode(); at += 1 + k
        m, = struct.unpack_from("<i", b, at); at += 4; ws = []
        for _ in range(m):
            t0, seg, ns, nc, wide = struct.unpack_from("<ddiiB", b, at); at += 25
            c = np.frombuffer(b, "<f8" if wide else "<f4", ns * 3 * nc, at).reshape(ns, 3, nc).astype(float)
            at += c.size * (8 if wide else 4); ws.append((t0, seg, ns, c))
        out[id_] = ws
    return out


EPH = None


def rel(id_, t):
    """부모 기준 위치 (n, 3) km. 자료가 없으면 nan."""
    if id_ == "sun":
        return np.zeros((len(t), 3))
    if id_ == "earth":
        return rel("emb", t) - rel("sat_301", t) * (4902.800118 / (398600.435507 + 4902.800118))
    r = np.full((len(t), 3), np.nan)
    for t0, seg, ns, c in EPH[id_]:
        ok = (t >= t0) & (t <= t0 + seg * ns)
        if not ok.any():
            continue
        s = np.clip(((t[ok] - t0) / seg).astype(int), 0, ns - 1)
        x = 2 * (t[ok] - t0 - s * seg) / seg - 1
        T = np.polynomial.chebyshev.chebvander(x, c.shape[2] - 1)
        r[ok] = np.einsum("ij,ikj->ik", T, c[s])
    return r


def helio(id_, t):
    p = BODY[id_][4] if id_ in BODY else PARENT[id_[4]] if id_.startswith("sat_") else "sun"
    return rel(id_, t) + (helio(p, t) if p else 0)


# ── 두 물체 궤도 ──

def stumpff(z):
    c = 0.5 - z / 24 + z * z / 720 - z ** 3 / 40320; s = 1 / 6 - z / 120 + z * z / 5040 - z ** 3 / 362880
    p = z > 1e-3; q = np.sqrt(z[p]); c[p] = (1 - np.cos(q)) / z[p]; s[p] = (q - np.sin(q)) / (q * z[p])
    n = z < -1e-3; q = np.sqrt(-z[n]); c[n] = (np.cosh(q) - 1) / -z[n]; s[n] = (np.sinh(q) - q) / (q * -z[n])
    return c, s


def propagate(r0, v0, mu, dt):
    """한 상태를 여러 시각으로. (n, 3), (n, 3)"""
    dt = np.atleast_1d(np.asarray(dt, float))
    R = np.linalg.norm(r0); sq = np.sqrt(mu); vr = r0 @ v0 / R; al = 2 / R - v0 @ v0 / mu
    d = dt.copy()
    if al > 1e-20:
        P = 2 * np.pi / (sq * al ** 1.5); d -= np.round(d / P) * P
    sg = np.where(d < 0, -1.0, 1.0)
    def F(x):
        z = al * x * x; c, s = stumpff(z); k = R * vr / sq
        return k * x * x * c + (1 - al * R) * x ** 3 * s + R * x - sq * d, k * x * (1 - z * s) + (1 - al * R) * x * x * c + R
    lo = np.zeros_like(d); hi = np.abs(d) * sq / R
    hi = np.minimum(hi, np.pi * 1.01 / np.sqrt(al) if al > 1e-20 else np.sqrt(R) + 1e-3 * np.sqrt(np.abs(d) * sq)) + 1e-12
    for _ in range(200):
        bad = sg * F(sg * hi)[0] < 0
        if not bad.any(): break
        lo[bad] = hi[bad]; hi[bad] *= 1.6
    x = hi.copy()
    for _ in range(80):
        f, rr = F(sg * x); f = f * sg
        hi = np.where(f > 0, x, hi); lo = np.where(f > 0, lo, x)
        nx = x - f / rr; nx = np.where((nx > lo) & (nx < hi), nx, (lo + hi) / 2)
        done = np.abs(nx - x) <= 1e-13 * np.abs(nx); x = nx
        if done.all(): break
    x = x * sg; z = al * x * x; c, s = stumpff(z)
    f = 1 - x * x / R * c; g = d - x ** 3 / sq * s
    r = f[:, None] * r0 + g[:, None] * v0; rm = np.linalg.norm(r, axis=1)
    fd = sq / (rm * R) * (z * s - 1) * x; gd = 1 - x * x / rm * c
    return r, fd[:, None] * r0 + gd[:, None] * v0


def between(a, b, mu, t):
    k = (t - a[0]) / (b[0] - a[0]); k = k * k * k * (10 + k * (6 * k - 15))
    ra, _ = propagate(a[1:4], a[4:7], mu, t - a[0]); rb, _ = propagate(b[1:4], b[4:7], mu, t - b[0])
    return ra * (1 - k)[:, None] + rb * k[:, None]


def thin(a, mu, tol, max_orbit=1.0):
    """기록 a (n, 7)에서 꼭 필요한 점만. tol: 점마다 허용 오차 (km). 한 바퀴보다 길게 건너뛰지 않는다."""
    n = len(a); keep = [0]; i = 0; step = 8
    R = np.linalg.norm(a[:, 1:4], axis=1); al = 2 / R - (a[:, 4:7] ** 2).sum(1) / mu
    period = np.where(al > 1e-20, 2 * np.pi / (np.sqrt(mu) * np.maximum(al, 1e-30) ** 1.5), 1e18)
    def ok(i, j):
        if j <= i + 1: return True
        if a[j, 0] - a[i, 0] > period[i] * max_orbit: return False
        m = np.arange(i + 1, j)
        if len(m) > 60: m = m[np.linspace(0, len(m) - 1, 60).astype(int)]
        e = np.linalg.norm(between(a[i], a[j], mu, a[m, 0]) - a[m, 1:4], axis=1)
        return bool((e <= tol[m]).all())
    while i < n - 1:
        good, bad = i + 1, None; j = min(n - 1, i + step)
        while True:
            if ok(i, j):
                good = max(good, j)
                if j == n - 1: break
                j = min(n - 1, i + (j - i) * 2)
                if bad is not None and j >= bad: break
            else:
                bad = j; break
        while bad is not None and bad - good > 1:
            m = (good + bad) // 2
            if ok(i, m): good = m
            else: bad = m
        step = max(2, good - i); i = good; keep.append(i)
    return a[keep]


# ── 기록 받기 ──

def moons_of(center):
    return [m for m in MOONS if m in EPH and center == PARENT.get(m[4])]


def wanted_step(a, center):
    """이 정도 간격이면 움직임을 놓치지 않는다: 중심 천체 둘레 시간 척도의 1/8, 큰 위성 옆은 더 촘촘히."""
    _, mu, radius, _, _ = BODY[center]
    r = np.linalg.norm(a[:, 1:4], axis=1); rmin = r.copy()
    vr = (a[:, 1:4] * a[:, 4:7]).sum(1)
    for i in np.where((vr[:-1] < 0) & (vr[1:] >= 0))[0]:  # 이 사이에 최근접
        h = np.cross(a[i, 1:4], a[i, 4:7]); e = np.cross(a[i, 4:7], h) / mu - a[i, 1:4] / r[i]
        rp = h @ h / mu / (1 + np.linalg.norm(e)); rmin[max(0, i - 1):i + 3] = np.minimum(rmin[max(0, i - 1):i + 3], rp)
    step = np.sqrt(np.maximum(rmin, radius * .9) ** 3 / mu) / 8
    for m in moons_of(center):
        gm, rad = MOONS[m]
        if gm < 50: continue
        d = np.linalg.norm(a[:, 1:4] - rel(m, a[:, 0]), axis=1)
        speed = np.linalg.norm(a[:, 4:7], axis=1); gap = np.median(np.diff(a[:, 0]))
        near = np.nan_to_num(d - speed * gap, nan=1e12)
        step = np.where(near < rad * 12, np.minimum(step, np.sqrt(np.maximum(near, rad) ** 3 / gm) / 6), step)
    return np.maximum(step, 20)


def dense(hid, center, t0, t1, base):
    """t0 ~ t1을 base 간격으로 받고, 빠르게 휘는 곳은 더 촘촘히 다시 받아 끼운다."""
    a = vectors(hid, BODY[center][0], t0, t1, base)
    w = wanted_step(a, center)
    out = [a]; levels = [s for s in (3600, 900, 240, 60, 20) if s < base * .6]
    prev = base
    for s in levels:
        hot = w < prev
        i = 0; runs = []
        while i < len(a):
            if not hot[i]: i += 1; continue
            j = i
            while j + 1 < len(a) and hot[j + 1]: j += 1
            runs.append([a[max(0, i - 1), 0], a[min(len(a) - 1, j + 1), 0]]); i = j + 1
        merged = []
        for r in runs:  # 요청 수를 줄인다
            if merged and r[0] - merged[-1][1] < 600 * s: merged[-1][1] = r[1]
            else: merged.append(r)
        for r0, r1 in merged:
            out.append(vectors(hid, BODY[center][0], r0, r1, s))
        prev = s
    a = np.concatenate(out); a = a[np.argsort(a[:, 0])]
    return a[np.concatenate([[True], np.diff(a[:, 0]) > .5])]


def split(a, outside, center, kids):
    """a(중심 center 기준)를 kids(자식 중심)의 영향권 안 · 밖으로 나눈다: [(중심, t0, t1)]"""
    who = np.zeros(len(a), int)
    for k, id_ in enumerate(kids, 1):
        d = np.linalg.norm(a[:, 1:4] - rel(id_, a[:, 0]), axis=1)
        who[np.nan_to_num(d, nan=1e15) < BODY[id_][3]] = k
    out = []; i = 0
    while i < len(a):
        j = i
        while j + 1 < len(a) and who[j + 1] == who[i]: j += 1
        out.append([center if who[i] == 0 else kids[who[i] - 1], a[i, 0], a[min(j + 1, len(a) - 1), 0]]); i = j + 1
    return [s for s in out if s[2] > s[1]]


def tolerance(a, center):
    d = np.linalg.norm(a[:, 1:4], axis=1) - BODY[center][2]
    for m in moons_of(center):
        d = np.fmin(d, np.linalg.norm(a[:, 1:4] - rel(m, a[:, 0]), axis=1) - MOONS[m][1])
    lo, hi = (.02, 1) if center.startswith("comet") else (.3, 300)
    return np.clip(d * 1e-3, lo, hi)


def record(p):
    """[(중심, (n, 7))] 구간들."""
    hid, t0, t1 = p["hid"], sec(p["from"]) , sec(p["to"])
    kids = p["bodies"]
    step = p.get("step", .25) * DAY
    far = sec(p["far"]) if "far" in p else t1
    coarse = vectors(hid, "500@10", t0, far, step)
    if far < t1: coarse = np.concatenate([coarse, vectors(hid, "500@10", far, t1, 10 * DAY)[1:]])
    segs = []
    for center, a0, a1 in split(coarse, None, "sun", [k for k in kids if BODY[k][4] == "sun"]):
        if center == "sun":
            a = coarse[(coarse[:, 0] >= a0 - 1) & (coarse[:, 0] <= a1 + 1)]
            segs.append((center, a)); continue
        base = 3600 if a1 - a0 > 3 * DAY else 900
        a = dense(hid, center, a0, a1, base)
        sub = [k for k in kids if BODY[k][4] == center]
        for c2, b0, b1 in split(a, None, center, sub):
            if c2 == center: segs.append((center, a[(a[:, 0] >= b0 - 1) & (a[:, 0] <= b1 + 1)]))
            else: segs.append((c2, dense(hid, c2, b0, b1, 900)))
    return segs


def pack(p, segs):
    out = []; worst = 0
    for center, a in segs:
        if len(a) < 2: continue
        s = thin(a, BODY[center][1], tolerance(a, center), 1.0)
        out.append((center, s))
    return out


def seal(segs):
    """태양 기준 구간의 양 끝을 행성 기준 구간에 맞춘다. 두 기록이 서로 다른 시기의 행성 위치표로 만들어져
    경계가 최대 1만 km쯤 어긋난다. 끝 60일에 걸쳐 조금씩 옮긴다 (먼 길 수억 km 가운데 1만 km)."""
    segs = [(c, a.copy()) for c, a in segs]
    for i in range(len(segs) - 1):
        (c, a), (d, b) = segs[i], segs[i + 1]
        if (c == "sun") == (d == "sun"): continue
        far, near, body = (a, b, d) if c == "sun" else (b, a, c)
        t = min(a[-1, 0], b[-1, 0]) if c == "sun" else a[-1, 0]
        def at(x, mu):
            k = int(np.clip(np.searchsorted(x[:, 0], t) - 1, 0, len(x) - 2)); return between(x[k], x[k + 1], mu, np.array([t]))[0]
        gap = at(near, BODY[body][1]) + helio(body, np.array([t]))[0] - at(far, BODY["sun"][1])
        if not np.linalg.norm(gap) < 5e4: print("   이음매가 너무 큼", c, d, gap); continue
        span = min(60 * DAY, (far[-1, 0] - far[0, 0]) * .45)
        s = 1 if c == "sun" else -1
        x = np.clip(1 - s * (t - far[:, 0]) / span, 0, 1)
        w = x ** 3 * (10 + x * (6 * x - 15)); dw = 30 * x * x * (1 - x) ** 2 * s / span
        far[:, 1:4] += gap * w[:, None]; far[:, 4:7] += gap * dw[:, None]
    return segs


# ── 기록에서 값 읽기 ──

class Track:
    def __init__(self, segs): self.segs = segs
    def span(self): return self.segs[0][1][0, 0], self.segs[-1][1][-1, 0]
    def state(self, t):
        for c, a in self.segs:
            if t <= a[-1, 0]: break
        i = int(np.clip(np.searchsorted(a[:, 0], t) - 1, 0, len(a) - 2))
        return c, between(a[i], a[i + 1], BODY[c][1], np.array([t]))[0]
    def helio(self, t):
        c, r = self.state(t); return r + helio(c, np.array([t]))[0]
    def speed(self, t): return np.linalg.norm(self.helio(t + 60) - self.helio(t - 60)) / 120
    def closest(self, body, t, span=3 * DAY):
        lo, hi = max(self.span()[0], t - span), min(self.span()[1], t + span)
        def d(x):
            c, r = self.state(x)
            if c == body: return np.linalg.norm(r)
            if body in MOONS and c == PARENT[body[4]]: return np.linalg.norm(r - rel(body, np.array([x]))[0])
            return np.linalg.norm(self.helio(x) - helio(body, np.array([x]))[0])
        for _ in range(6):
            x = np.linspace(lo, hi, 400); y = [d(v) for v in x]; i = int(np.argmin(y)); w = x[1] - x[0]
            lo, hi = x[i] - 2 * w, x[i] + 2 * w
            lo, hi = max(self.span()[0], lo), min(self.span()[1], hi)
        return x[i], y[i]


def radius_of(b): return BODY[b][2] if b in BODY else MOONS[b][1] if b in MOONS else SMALL[b]
SMALL = {"mp_951": 6.1, "mp_243": 15.7, "mp_2867": 2.6, "mp_21": 49.0, "mp_486958": 9.0}


def distance_text(km):
    return f"{km:,.0f} km" if km < 1e6 else f"{km / 1e4:,.0f}만 km"


def events(p, track):
    out = []
    t0, t1 = track.span()
    for e in p["events"]:
        if e[0] == "near":
            _, body, when, title, *rest = e
            text = rest[0] if rest else ""
            t, d = track.closest(body, sec(when), (rest[1] if len(rest) > 1 else 3) * DAY)
            alt = d - radius_of(body)
            line = f"표면에서 {distance_text(alt)}" if body not in ("jupiter", "saturn", "uranus", "neptune", "venus", "sun") else \
                   f"{'구름' if body != 'sun' else '태양 표면'} 위 {distance_text(alt)}"
            ev = dict(t=t, title=title, text=(text + " " if text else "") + line, body=body, flyby=0)
            if body in BODY and BODY[body][4] == "sun" and not p.get("orbits", {}).get(body):
                # 태양 기준 속도: 영향권에 들어갈 때와 나올 때
                seg = [a for c, a in track.segs if c == body and a[0, 0] <= t <= a[-1, 0]]
                if seg and seg[0][0, 0] > t0 + DAY and seg[0][-1, 0] < t1 - DAY:
                    v0, v1 = track.speed(seg[0][0, 0] + 600), track.speed(seg[0][-1, 0] - 600)  # 경계 안쪽에서 (중심이 바뀌는 곳을 건너지 않게)
                    ev.update(flyby=1, before=v0 * 1000, after=v1 * 1000)
            out.append(ev)
        else:
            when, title, *rest = e
            t = sec(when) + TDB
            out.append(dict(t=min(max(t, t0), t1), title=title, text=rest[0] if rest else "", body=rest[1] if len(rest) > 1 else "", flyby=0))
    out.sort(key=lambda x: x["t"])
    return out


C67 = "comet_67P/Churyumov-Gerasimenko"
from probe_list import PROBES  # noqa: E402


def main():
    global EPH
    EPH = load_ephemeris()
    only = sys.argv[1:]
    tmp = os.path.join(CACHE, "packed"); os.makedirs(tmp, exist_ok=True)
    blob = [b"SVPR", struct.pack("<i", len(PROBES))]; meta = []
    for p in PROBES:
        path = os.path.join(tmp, p["id"] + ".pkl")
        if os.path.exists(path) and p["id"] not in only:
            segs = pickle.load(open(path, "rb"))
        else:
            if "make" in p:
                import apollo
                segs = apollo.make(sys.modules[__name__])
            else:
                segs = pack(p, record(p))
            pickle.dump(segs, open(path, "wb"))
        if "make" not in p: segs = seal(segs)
        track = Track(segs)
        ev = events(p, track)
        n = sum(len(a) for _, a in segs)
        print(f"■ {p['name']}  점 {n:,}개  구간 {len(segs)}", flush=True)
        for e in ev:
            from datetime import datetime, timedelta
            print("   ", (datetime(2000, 1, 1, 12) + timedelta(seconds=e["t"] - TDB)).strftime("%Y-%m-%d %H:%M"), e["title"], "|", e["text"],
                  f"| {e['before'] / 1000:.1f} → {e['after'] / 1000:.1f} km/s" if e["flyby"] else "")
        blob.append(struct.pack("<i", len(segs)))
        for c, a in segs:
            b = c.encode(); blob.append(struct.pack("<B", len(b)) + b + struct.pack("<di", BODY[c][1], len(a)) + a.astype("<f8").tobytes())
        meta.append(dict(id=p["id"], name=p["name"], en=p["en"], subtitle=p["subtitle"], model=p["model"], size=p["size"], facing=p["facing"],
                         estimated=bool(p.get("make")), start=track.span()[0], end=track.span()[1],
                         predictedFrom=sec(p["predicted"]) if "predicted" in p else 1e18,
                         bodies=sorted({c for c, _ in segs} | {e["body"] for e in ev if e["body"]}), events=ev))
    open(os.path.join(DATA, "probes.bin"), "wb").write(b"".join(blob))
    json.dump({"source": "JPL Horizons", "probes": meta}, open(os.path.join(DATA, "probes.json"), "w"), ensure_ascii=False, indent=1)
    print(f"{sum(map(len, blob)) / 1e6:.1f} MB")


if __name__ == "__main__":
    main()
