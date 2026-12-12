"""JPL Horizons (https://ssd-api.jpl.nasa.gov/doc/horizons.html) 벡터 표를 받아 _raw/horizons/에 저장해 두고 다시 쓴다.

좌표: J2000 황도, km · km/s. 시각: TDB, J2000.0부터 흐른 초.
"""
import hashlib, os, re, subprocess, time, urllib.parse
import numpy as np

ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
CACHE = os.path.join(ROOT, "_raw", "horizons")
URL = "https://ssd.jpl.nasa.gov/api/horizons.api"
MAX_ROWS = 80000
J2000 = 2451545.0


def jd(s):
    """'1977-09-05 14:00' → 율리우스일."""
    m = re.match(r"(\d+)-(\d+)-(\d+)(?:[ T](\d+):(\d+)(?::([\d.]+))?)?$", s)
    y, mo, d = (int(x) for x in m.groups()[:3])
    h, mi, se = int(m[4] or 0), int(m[5] or 0), float(m[6] or 0)
    if mo <= 2:
        y -= 1; mo += 12
    a = y // 100
    return int(365.25 * (y + 4716)) + int(30.6001 * (mo + 1)) + d + 2 - a + a // 4 - 1524.5 + (h + mi / 60 + se / 3600) / 24


def sec(s):
    return (jd(s) - J2000) * 86400.0


def _query(params):
    key = hashlib.sha1(repr(sorted(params.items())).encode()).hexdigest()[:20]
    path = os.path.join(CACHE, key + ".npy")
    if os.path.exists(path):
        return np.load(path)
    q = urllib.parse.urlencode(params)
    for attempt in range(8):
        try:
            # 파이썬 대신 curl: 맥의 시스템 인증서를 그대로 쓴다
            text = subprocess.run(["curl", "-sS", "-m", "300", URL + "?" + q], check=True, capture_output=True).stdout.decode("utf-8", "replace")
            if "$$SOE" in text:
                break
            if "No ephemeris" in text or "Cannot" in text or "No matches" in text or "Multiple major" in text:
                raise SystemExit(f"Horizons: {params['COMMAND']} {params['CENTER']} {params['START_TIME']}\n" + text[-1500:])
            print("  다시:", text[-300:].strip(), flush=True)
        except subprocess.CalledProcessError as e:
            print("  다시:", e, flush=True)
        time.sleep(5 * (attempt + 1))
    else:
        raise SystemExit("Horizons 응답 없음")
    body = text[text.index("$$SOE") + 5:text.index("$$EOE")]
    rows = []
    for line in body.strip().splitlines():
        f = line.split(",")
        rows.append([(float(f[0]) - J2000) * 86400.0] + [float(x) for x in f[2:8]])
    a = np.array(rows)
    os.makedirs(CACHE, exist_ok=True)
    np.save(path, a)
    time.sleep(0.3)
    return a


def vectors(target, center, t0, t1, step):
    """t0 ~ t1 (초)을 step(초) 간격으로. (n, 7): t, x, y, z, vx, vy, vz."""
    n = max(1, int(round((t1 - t0) / step)))
    out = []
    i = 0
    while i < n or not out:
        k = min(n - i, MAX_ROWS)
        a, b = t0 + i * (t1 - t0) / n, t0 + (i + k) * (t1 - t0) / n
        out.append(_query({
            "format": "text", "COMMAND": f"'{target}'", "OBJ_DATA": "'NO'", "MAKE_EPHEM": "'YES'", "EPHEM_TYPE": "'VECTORS'",
            "CENTER": f"'{center}'", "START_TIME": f"'JD{a / 86400 + J2000:.9f}'", "STOP_TIME": f"'JD{b / 86400 + J2000:.9f}'",
            "STEP_SIZE": f"'{k}'", "REF_PLANE": "'ECLIPTIC'", "OUT_UNITS": "'KM-S'", "VEC_TABLE": "'2'", "CSV_FORMAT": "'YES'",
            "TIME_DIGITS": "'FRACSEC'"}))
        i += k
    a = np.concatenate(out)
    keep = np.concatenate([[True], np.diff(a[:, 0]) > 1e-3])
    return a[keep]
