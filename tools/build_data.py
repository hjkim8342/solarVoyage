"""Build the game data pack (SolarVoyage/Assets/StreamingAssets/data) from raw public sources in _raw/.

Sources (download into _raw/ first, see tools/README.md):
  MPCORB.DAT.gz      Minor Planet Center orbit file (all numbered + unnumbered minor planets)
  sats_elem.json     JPL SSD planetary satellite mean elements (parsed from https://ssd.jpl.nasa.gov/sats/elem/)
  sats_phys.json     JPL SSD satellite physical parameters (https://ssd.jpl.nasa.gov/sats/phys_par/)
  hip2b.tsv          Hipparcos new reduction (VizieR I/311/hip2)
  sbdb_comets.json   JPL SBDB query API, all comets:
                     https://ssd-api.jpl.nasa.gov/sbdb_query.api?sb-kind=c&fields=full_name,pdes,name,prefix,epoch,e,a,q,i,om,w,ma,n,tp,per_y,diameter,rot_per,albedo

Run:  python3 tools/build_data.py
"""
import gzip, json, math, re, struct, os, sys

ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
RAW = os.path.join(ROOT, "_raw")
OUT = os.path.join(ROOT, "SolarVoyage", "Assets", "StreamingAssets", "data")
os.makedirs(OUT, exist_ok=True)
D2R = math.pi / 180


def unpack_epoch(s):
    # MPC packed date, e.g. K2669 -> 2026-06-09
    cent = {"I": 1800, "J": 1900, "K": 2000}[s[0]]
    year = cent + int(s[1:3])
    def v(c):
        return int(c) if c.isdigit() else ord(c) - ord("A") + 10
    month, day = v(s[3]), v(s[4])
    return jd(year, month, day)


def jd(y, m, d):
    if m <= 2:
        y -= 1; m += 12
    a = y // 100; b = 2 - a + a // 4
    return int(365.25 * (y + 4716)) + int(30.6001 * (m + 1)) + d + b - 1524.5


# ---------------------------------------------------------------- minor planets
NAMED = {  # number: (korean name, mean radius km, rotation period h, kind)
    1: ("세레스", 469.7, 9.074, "dwarf"), 2: ("팔라스", 256.0, 7.813, "asteroid"), 4: ("베스타", 262.7, 5.342, "asteroid"),
    10: ("히기에이아", 216.5, 13.83, "asteroid"), 21: ("루테티아", 49.0, 8.17, "asteroid"), 243: ("이다", 15.7, 4.63, "asteroid"),
    951: ("가스프라", 6.1, 7.04, "asteroid"), 433: ("에로스", 8.42, 5.27, "asteroid"), 25143: ("이토카와", 0.165, 12.13, "asteroid"),
    101955: ("베누", 0.245, 4.296, "asteroid"), 162173: ("류구", 0.448, 7.63, "asteroid"), 65803: ("디디모스", 0.39, 2.26, "asteroid"),
    134340: ("명왕성", 1188.3, -153.29, "dwarf"), 136199: ("에리스", 1163.0, 378.9, "dwarf"), 136108: ("하우메아", 780.0, 3.915, "dwarf"),
    136472: ("마케마케", 715.0, 22.83, "dwarf"), 225088: ("공공", 615.0, 22.4, "dwarf"), 50000: ("콰오아", 555.0, 17.68, "tno"),
    90377: ("세드나", 500.0, 10.27, "tno"), 90482: ("오르쿠스", 455.0, 10.5, "tno"), 20000: ("바루나", 330.0, 6.34, "tno"),
    486958: ("아로코스", 9.0, 15.92, "tno"),
}

def build_minor():
    path = os.path.join(RAW, "MPCORB.DAT.gz")
    recs, named, epochs = [], [], {}
    started = False
    with gzip.open(path, "rt", encoding="latin-1") as f:
        for line in f:
            if not started:
                started = line.startswith("-----")
                continue
            if len(line) < 104 or not line[0].strip():
                continue
            try:
                H = float(line[8:13]) if line[8:13].strip() else 18.0
                ep = unpack_epoch(line[20:25].strip())
                M, w, node, inc, e = (float(line[26:35]), float(line[37:46]), float(line[48:57]),
                                      float(line[59:68]), float(line[70:79]))
                n, a = float(line[80:91]), float(line[92:103])
            except ValueError:
                continue
            if e >= 1 or a <= 0:
                continue
            epochs[ep] = epochs.get(ep, 0) + 1
            recs.append((a, e, inc, node, w, M, n, ep, H))
            readable = line[166:194].strip()
            if readable.startswith("("):
                num = int(readable[1:readable.index(")")])
                if num in NAMED:
                    ko, r, rot, kind = NAMED[num]
                    named.append(dict(number=num, name=ko, en=readable[readable.index(")") + 1:].strip(), radiusKm=r,
                                      rotationHours=rot, kind=kind, H=H, epochJd=ep, aAu=a, e=e, iDeg=inc, nodeDeg=node,
                                      periDeg=w, meanAnomalyDeg=M, meanMotionDegPerDay=n))
    common = max(epochs, key=epochs.get)
    with open(os.path.join(OUT, "minor_planets.bin"), "wb") as out:
        out.write(b"SVMP")
        out.write(struct.pack("<id", len(recs), common))
        for a, e, inc, node, w, M, n, ep, H in recs:
            M0 = (M + n * (common - ep)) % 360.0
            out.write(struct.pack("<7f", a, e, inc * D2R, node * D2R, w * D2R, M0 * D2R, H))
    missing = set(NAMED) - {x["number"] for x in named}
    if missing:
        sys.exit(f"named minor planets missing from MPCORB: {missing}")
    named.sort(key=lambda x: x["aAu"])
    json.dump(dict(source="MPC MPCORB.DAT", bodies=named), open(os.path.join(OUT, "minor_named.json"), "w", encoding="utf-8"),
              ensure_ascii=False, indent=1)
    print(f"minor planets: {len(recs)} (common epoch JD {common}), named {len(named)}")


def build_catalog():
    """Named minor planets (MPC readable designation "(n) Name"): selectable in game. Orbit + H only;
    size is estimated from H in game. Curated ones (NAMED) also appear here so picking finds them."""
    path = os.path.join(RAW, "MPCORB.DAT.gz")
    rows = []
    started = False
    with gzip.open(path, "rt", encoding="latin-1") as f:
        for line in f:
            if not started:
                started = line.startswith("-----")
                continue
            if len(line) < 194 or not line[0].strip():
                continue
            readable = line[166:194].strip()
            if not readable.startswith("("):
                continue
            name = readable[readable.index(")") + 1:].strip()
            if not name or name[0].isdigit():  # provisional designation, not a name
                continue
            try:
                num = int(readable[1:readable.index(")")])
                H = float(line[8:13]) if line[8:13].strip() else 18.0
                ep = unpack_epoch(line[20:25].strip())
                M, w, node, inc, e = (float(line[26:35]), float(line[37:46]), float(line[48:57]),
                                      float(line[59:68]), float(line[70:79]))
                n, a = float(line[80:91]), float(line[92:103])
            except ValueError:
                continue
            if e >= 1 or a <= 0:
                continue
            rows.append((num, name, H, ep, a, e, inc, node, w, M, n))
    rows.sort(key=lambda r: r[0])
    with open(os.path.join(OUT, "minor_catalog.bin"), "wb") as out:
        out.write(b"SVMC")
        out.write(struct.pack("<i", len(rows)))
        for num, name, H, ep, a, e, inc, node, w, M, n in rows:
            nb = name.encode("utf-8")[:255]
            out.write(struct.pack("<if8dB", num, H, ep, a, e, inc, node, w, M, n, len(nb)))
            out.write(nb)
    print(f"named minor planets (selectable catalog): {len(rows)}")


# ---------------------------------------------------------------- comets
COMET_KO = {"1P": "핼리 혜성", "2P": "엔케 혜성", "9P": "템펠 1 혜성", "12P": "폰스-브룩스 혜성", "17P": "홈스 혜성",
            "19P": "보렐리 혜성", "21P": "자코비니-지너 혜성", "29P": "슈바스만-바흐만 1 혜성", "46P": "비르타넨 혜성",
            "55P": "템펠-터틀 혜성", "67P": "추류모프-게라시멘코 혜성", "81P": "빌트 2 혜성", "103P": "하틀리 2 혜성",
            "109P": "스위프트-터틀 혜성", "C/1995 O1": "헤일-밥 혜성", "C/1996 B2": "햐쿠타케 혜성",
            "C/2020 F3": "니오와이즈 혜성", "C/2023 A3": "쯔진산-아틀라스 혜성", "C/2013 A1": "사이딩 스프링 혜성"}


def build_comets():
    """Comets on closed (elliptic) orbits from JPL SBDB. Defunct (D/) and uncertain (X/) comets are dropped:
    they are not where the elements say. Hyperbolic / parabolic ones (e >= 1) pass once and are dropped too."""
    d = json.load(open(os.path.join(RAW, "sbdb_comets.json"), encoding="utf-8"))
    f = {k: i for i, k in enumerate(d["fields"])}
    rows = []
    for r in d["data"]:
        if r[f["prefix"]] not in ("P", "C") or not r[f["e"]] or not r[f["ma"]] or not r[f["n"]]:
            continue
        e = float(r[f["e"]])
        if e >= 1:
            continue
        pdes = r[f["pdes"]]
        full = r[f["full_name"]].strip()
        m = re.match(r"(\d+)P", pdes)  # 1P, 73P-B (분열 조각은 원래 혜성 다음)
        number = int(m.group(1)) if m else 0
        diam = float(r[f["diameter"]]) if r[f["diameter"]] else 0.0
        rot = float(r[f["rot_per"]]) if r[f["rot_per"]] else 0.0
        el = [float(r[f[k]]) for k in ("epoch", "a", "e", "i", "om", "w", "ma", "n")]
        rows.append((number, pdes, full, COMET_KO.get(pdes, ""), diam, rot, el))
    rows.sort(key=lambda r: (r[0] == 0, r[0], r[1]))
    with open(os.path.join(OUT, "comet_catalog.bin"), "wb") as out:
        out.write(b"SVCO")
        out.write(struct.pack("<i", len(rows)))
        for number, pdes, full, ko, diam, rot, el in rows:
            out.write(struct.pack("<iff8d", number, diam, rot, *el))
            for t in (ko, full):
                b = t.encode("utf-8")[:255]
                out.write(struct.pack("<B", len(b)))
                out.write(b)
    print(f"comets (elliptic, not defunct): {len(rows)}, with nucleus size: {sum(1 for r in rows if r[4] > 0)}")


# ---------------------------------------------------------------- satellites
KO = {"Moon": "달", "Phobos": "포보스", "Deimos": "데이모스", "Io": "이오", "Europa": "유로파", "Ganymede": "가니메데",
      "Callisto": "칼리스토", "Amalthea": "아말테아", "Himalia": "히말리아", "Thebe": "테베", "Metis": "메티스",
      "Adrastea": "아드라스테아", "Elara": "엘라라", "Pasiphae": "파시파에", "Carme": "카르메", "Sinope": "시노페",
      "Lysithea": "리시테아", "Ananke": "아난케", "Leda": "레다", "Mimas": "미마스", "Enceladus": "엔셀라두스",
      "Tethys": "테티스", "Dione": "디오네", "Rhea": "레아", "Titan": "타이탄", "Hyperion": "히페리온",
      "Iapetus": "이아페투스", "Phoebe": "포이베", "Janus": "야누스", "Epimetheus": "에피메테우스", "Pan": "판",
      "Atlas": "아틀라스", "Prometheus": "프로메테우스", "Pandora": "판도라", "Daphnis": "다프니스", "Helene": "헬레네",
      "Telesto": "텔레스토", "Calypso": "칼립소", "Miranda": "미란다", "Ariel": "아리엘", "Umbriel": "움브리엘",
      "Titania": "티타니아", "Oberon": "오베론", "Puck": "퍽", "Cordelia": "코델리아", "Ophelia": "오필리아",
      "Bianca": "비앙카", "Cressida": "크레시다", "Desdemona": "데스데모나", "Juliet": "줄리엣", "Portia": "포샤",
      "Rosalind": "로잘린드", "Belinda": "벨린다", "Sycorax": "시코락스", "Caliban": "칼리반", "Triton": "트리톤",
      "Nereid": "네레이드", "Proteus": "프로테우스", "Larissa": "라리사", "Galatea": "갈라테아", "Despina": "데스피나",
      "Thalassa": "탈라사", "Naiad": "나이아드", "Charon": "카론", "Nix": "닉스", "Hydra": "히드라",
      "Kerberos": "케르베로스", "Styx": "스틱스"}
# Mean radii (km) for moons not in JPL's physical-parameter table but with published sizes.
EXTRA_RADIUS = {"Amalthea": 83.5, "Thebe": 49.3, "Metis": 21.5, "Adrastea": 8.2, "Himalia": 69.8, "Elara": 39.9,
                "Pasiphae": 28.9, "Carme": 23.4, "Sinope": 17.5, "Lysithea": 18.2, "Ananke": 14.6, "Leda": 10.75,
                "Hyperion": 135.0, "Phoebe": 106.5, "Janus": 89.5, "Epimetheus": 58.1, "Pan": 14.1, "Atlas": 15.1,
                "Prometheus": 43.1, "Pandora": 40.7, "Daphnis": 3.8, "Helene": 18.0, "Telesto": 12.4, "Calypso": 10.7,
                "Puck": 81.0, "Proteus": 210.0, "Nereid": 178.5, "Larissa": 97.0, "Galatea": 87.4, "Despina": 75.0,
                "Thalassa": 41.0, "Naiad": 33.0, "Sycorax": 78.5, "Caliban": 21.0, "Portia": 67.6, "Juliet": 46.8,
                "Belinda": 40.3, "Cressida": 39.8, "Desdemona": 32.0, "Rosalind": 36.0, "Bianca": 25.7,
                "Ophelia": 21.4, "Cordelia": 20.1}
DEFAULT_SMALL_RADIUS = 2.0  # km, unknown small irregular moons (size estimated)


def num(x):
    try:
        return float(x)
    except ValueError:
        return 0.0


def epoch_jd(s):
    y, m, d = s.split("-")
    return jd(int(y), int(m), 0) + float(d)


def build_sats():
    rows = json.load(open(os.path.join(RAW, "sats_elem.json")))
    phys = json.load(open(os.path.join(RAW, "sats_phys.json")))["rows"]
    pr = {}
    for p in phys:
        gm = p[3].split()[0]; r = p[4].split()[0]
        pr[p[1]] = (num(gm) if gm != "n/a" else 0.0, num(r))
    out = []
    for r in rows:
        name = r[2]
        gm, rad = pr.get(name, (0.0, 0.0))
        est = False
        if rad <= 0:
            rad = EXTRA_RADIUS.get(name, 0.0)
        if rad <= 0:
            rad, est = DEFAULT_SMALL_RADIUS, True
        out.append(dict(parent=r[1], name=KO.get(name, name.replace("_", " ")), en=name.replace("_", " "), code=int(r[3]),
                        frame=r[5], epochJd=epoch_jd(r[6]), aKm=num(r[7]), e=num(r[8]), periDeg=num(r[9]),
                        meanAnomalyDeg=num(r[10]), iDeg=num(r[11]), nodeDeg=num(r[12]), periodDays=num(r[13]),
                        apsisPeriodYears=num(r[14]), nodePeriodYears=num(r[15]), poleRaDeg=num(r[16]),
                        poleDecDeg=num(r[17]), gmKm3s2=gm, radiusKm=rad, radiusEstimated=est))
    json.dump(dict(source="JPL SSD planetary satellite mean elements and physical parameters", satellites=out),
              open(os.path.join(OUT, "satellites.json"), "w", encoding="utf-8"), ensure_ascii=False, indent=1)
    print(f"satellites: {len(out)} ({sum(1 for x in out if x['radiusEstimated'])} with estimated size)")


# ---------------------------------------------------------------- stars
def build_stars():
    stars = []
    for line in open(os.path.join(RAW, "hip2b.tsv")):
        if line.startswith("#") or not line.strip():
            continue
        p = line.rstrip("\n").split("\t")
        if len(p) < 5:
            continue
        try:
            hip, ra, de, mag = int(p[0]), float(p[1]), float(p[2]), float(p[3])
        except ValueError:
            continue
        bv = float(p[4]) if p[4].strip() else 0.6
        x, y, z = math.cos(de) * math.cos(ra), math.cos(de) * math.sin(ra), math.sin(de)
        stars.append((x, y, z, mag, bv))
    stars.sort(key=lambda s: s[3])
    with open(os.path.join(OUT, "stars.bin"), "wb") as out:
        out.write(b"SVST")
        out.write(struct.pack("<i", len(stars)))
        for s in stars:
            out.write(struct.pack("<5f", *s))
    print(f"stars: {len(stars)}")


if __name__ == "__main__":
    if sys.argv[1:] == ["catalog"]:
        build_catalog()
    elif sys.argv[1:] == ["comets"]:
        build_comets()
    else:
        build_sats()
        build_stars()
        build_minor()
        build_catalog()
        build_comets()
