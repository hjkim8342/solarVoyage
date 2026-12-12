"""탐사선 3D 모양 → Assets/_Game/Resources/Probes/<이름>.bytes · .jpg

NASA 3D Resources (https://github.com/nasa/NASA-3D-Resources, 저작권 없음)의 GLB를 _raw/models/에 받아 바꾼다.
뉴허라이즌스와 다누리는 공개 GLB가 없어 실제 크기에 맞춰 여기서 직접 만든다.
좌표: Unity (왼손), +z = 안테나 · 태양을 향하는 쪽, 단위 m.
  python3 tools/convert_models.py     (numpy trimesh pillow DracoPy 필요)
"""
import os, struct, subprocess, sys, urllib.parse
import numpy as np, trimesh
from PIL import Image

ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
RAW = os.path.join(ROOT, "_raw", "models"); OUT = os.path.join(ROOT, "SolarVoyage", "Assets", "_Game", "Resources", "Probes")
BASE = "https://raw.githubusercontent.com/nasa/NASA-3D-Resources/master/3D%20Models/"

# 이름: (GLB, 앞쪽 축, 위쪽 축, 배율, 남길 조각 조건)
MODELS = {
    "voyager": ("Voyager Probe (B)/Voyager Probe (B).glb", "+y", "+z", 1, None),
    "pioneer": ("Pioneer 10/Pioneer 10.glb", "-z", "+y", 1, None),
    "galileo": ("Galileo/Galileo.glb", "+z", "+y", .057, None),
    "cassini": ("Cassini-Huygens (A)/Cassini-Huygens (A) (without Hyugens).glb", "+y", "-z", 1, None),
    "juno": ("Juno (B)/Juno (B).glb", "+y", "-x", .87, None),
    "parker": ("Parker Solar Probe/Parker Solar Probe.glb", "-z", "+y", 1, None),
    "rosetta": ("Rosetta/Rosetta.glb", "+z", "+y", 1, None),
    "csm": ("Apollo Soyuz/Apollo Soyuz.glb", "+x", "+y", 1, lambda c: c[:, 0] < -1.9),
    "lm": ("Apollo Lunar Module/Apollo Lunar Module.glb", "-y", "+z", 1.4, None),
}


def axis(a): v = np.zeros(3); v["xyz".index(a[1])] = 1 if a[0] == "+" else -1; return v


def fetch(rel):
    path = os.path.join(RAW, os.path.basename(rel)); os.makedirs(RAW, exist_ok=True)
    if not os.path.exists(path):
        subprocess.run(["curl", "-sSfL", "-o", path, BASE + urllib.parse.quote(rel)], check=True)
    return path


# 원본 재질 색이 실물과 다른 것 (갈릴레오: 검은 단열재가 파랑으로 들어 있다)
COLORS = {("galileo", "bus:black"): (.06, .06, .07, 1), ("galileo", "gold_fo"): (.83, .6, .22, 1), ("rosetta", "black_krinkle"): (.05, .05, .055, 1)}

# 텍스처에 곱하는 색 (로제타 전지판 그림은 거의 검다)
TINTS = {("rosetta", "shiny_panel"): (1.9, 2.1, 3.1, 1)}


def look(name, color):
    """재질 이름 · 색 → (금속성, 매끈함)"""
    n = (name or "").lower()
    if "foil" in n or "gold" in n or "bronze" in n: return .75, .55
    if "silver" in n or "metal" in n or "alumin" in n: return .8, .5
    if "solar" in n or "panel" in n: return .4, .7
    if "dish" in n or "white" in n: return .05, .35
    return .2, .4


def save(name, parts, textures):
    """parts: [(색 4, 텍스처 번호, 금속성, 매끈함, 위치, 법선, uv, 삼각형)]"""
    out = [b"SVPM", struct.pack("<ii", len(parts), len(textures))]
    tri = 0
    for color, tex, metal, smooth, v, n, uv, f in parts:
        out.append(struct.pack("<4fi2fii", *color, tex, metal, smooth, len(v), len(f) * 3))
        out += [v.astype("<f4").tobytes(), n.astype("<f4").tobytes(), uv.astype("<f4").tobytes(), f.astype("<i4").tobytes()]; tri += len(f)
    open(os.path.join(OUT, name + ".bytes"), "wb").write(b"".join(out))
    for i, im in enumerate(textures):
        im = im.convert("RGB"); im.thumbnail((1024, 1024)); im.save(os.path.join(OUT, f"{name}_{i}.jpg"), quality=88)
    allv = np.concatenate([p[4] for p in parts])
    print(f"{name:12s} 조각 {len(parts):3d}  삼각형 {tri:6d}  텍스처 {len(textures)}  크기 {np.round(np.ptp(allv, axis=0), 1)} m")


def merge(items):
    """같은 재질끼리 합친다. items: [(키, 색, 텍스처, 금속성, 매끈함, v, n, uv, f)]"""
    by = {}
    for it in items: by.setdefault(it[0], []).append(it)
    parts = []
    for g in by.values():
        off = 0; V, N, U, F = [], [], [], []
        for *_, v, n, uv, f in g: V.append(v); N.append(n); U.append(uv); F.append(f + off); off += len(v)
        parts.append((*g[0][1:5], np.concatenate(V), np.concatenate(N), np.concatenate(U), np.concatenate(F)))
    return parts


def convert(name):
    rel, fwd, up, scale, keep = MODELS[name]
    z = axis(fwd); y = axis(up); x = np.cross(y, z)
    R = np.stack([-x, y, z])  # 오른손 → 왼손: x를 뒤집는다 (삼각형 순서도 뒤집는다)
    s = trimesh.load(fetch(rel)); items = []; textures = []; seen = {}
    for node in s.graph.nodes_geometry:
        M, g = s.graph[node]; m = s.geometry[g]
        if not hasattr(m, "faces") or (len(m.faces) <= 12 and node == "_root"): continue
        v = trimesh.transform_points(m.vertices, M); f = np.asarray(m.faces)
        if keep is not None:
            f = f[keep(v[f].mean(1))]
            if len(f) == 0: continue
        n = np.asarray(m.vertex_normals) @ np.linalg.inv(M[:3, :3]); n = n / (np.linalg.norm(n, axis=1)[:, None] + 1e-12)
        mat = getattr(m.visual, "material", None); tex = -1; color = (.75, .75, .75, 1)
        if mat is not None:
            c = getattr(mat, "baseColorFactor", None)
            if c is not None: color = tuple(np.asarray(c, float) / 255)
            if "solar" in (getattr(mat, "name", "") or "").lower(): color = (*(x ** (1 / 1.5) for x in color[:3]), 1)  # 원본 전지판이 너무 어둡다
            for (model, part), c in COLORS.items():
                if model == name and part in (getattr(mat, "name", "") or ""): color = c
            im = getattr(mat, "baseColorTexture", None)
            if im is not None:
                key = (im.size, hash(im.tobytes()))
                if key not in seen: seen[key] = len(textures); textures.append(im)
                tex = seen[key]; color = TINTS.get((name, getattr(mat, "name", "")), (1, 1, 1, 1))
        uv = getattr(m.visual, "uv", None); uv = np.zeros((len(v), 2)) if uv is None else np.asarray(uv)
        mn = getattr(mat, "name", ""); metal, smooth = look(mn, color)
        if np.linalg.det(M[:3, :3]) < 0: f = f[:, ::-1]
        items.append(((color, tex, metal), color, tex, metal, smooth, v @ R.T * scale, n @ R.T, uv, f[:, ::-1]))
    parts = merge(items)
    if name in ("csm", "lm"):  # 도킹 면이 원점
        allv = np.concatenate([p[4] for p in parts]); top = allv[:, 2].max() if name == "csm" else allv[:, 2].min()
        c = (allv.max(0) + allv.min(0)) / 2; shift = np.array([c[0], c[1], top])
        if name == "lm": shift[2] = np.percentile(allv[:, 2], .5)
        parts = [(*p[:4], p[4] - shift, *p[5:]) for p in parts]
    save(name, parts, textures)


# ── 직접 만드는 모양 ──

GOLD, WHITE, DARK, PANEL, GREY = ((.83, .6, .22, 1), .75, .55), ((.88, .88, .86, 1), .05, .35), ((.07, .07, .08, 1), .3, .4), ((.05, .07, .2, 1), .4, .75), ((.55, .56, .58, 1), .7, .5)


def piece(mesh, look_):
    color, metal, smooth = look_
    mesh = mesh.copy(); mesh.unmerge_vertices() if mesh.metadata.get("flat") else None
    f = mesh.faces; v = mesh.vertices; n = mesh.vertex_normals
    flip = np.array([-1, 1, 1])
    return ((color, metal), color, -1, metal, smooth, v * flip, n * flip, np.zeros((len(v), 2)), f[:, ::-1])


def flat(m): m.metadata["flat"] = True; return m


def box(size, at): m = flat(trimesh.creation.box(size)); m.apply_translation(at); return m


def rod(a, b, r, n=12):
    return trimesh.creation.cylinder(radius=r, segment=[a, b], sections=n)


def cyl(r, h, at, n=32, axis_=(0, 0, 1)):
    m = trimesh.creation.cylinder(radius=r, height=h, sections=n); m.apply_transform(trimesh.geometry.align_vectors([0, 0, 1], axis_)); m.apply_translation(at)
    m = trimesh.graph.smooth_shade(m, angle=.7); return m


def dish(r, depth, at, n=48, rings=10, thick=.02):
    """포물면 접시, +z로 열림."""
    V = []; F = []
    for side in (0, 1):
        base = len(V)
        for i in range(rings + 1):
            q = max(i / rings, 1e-3)
            for k in range(n):
                a = 2 * np.pi * k / n; V.append((r * q * np.cos(a), r * q * np.sin(a), depth * q * q - side * thick))
        for i in range(rings):
            for k in range(n):
                a, b = base + i * n + k, base + i * n + (k + 1) % n; c, d = a + n, b + n
                F += [(a, c, b), (b, c, d)] if side else [(a, b, c), (b, d, c)]
    # 안쪽(위)은 +z를 보게
    m = trimesh.Trimesh(np.array(V), np.array(F), process=False); m.apply_translation(at)
    up = m.face_normals[0][2]
    if up < 0: m.invert()
    return m


def new_horizons():
    """세모난 몸통 + 2.1 m 안테나 + 원자력 전지 하나. +z = 안테나 쪽."""
    h = .69; a, b = 1.05, .55  # 세모꼴: 긴 쪽 2.1 m
    poly = np.array([(-1.05, -.65), (1.05, -.65), (1.05, -.2), (.3, 1.0), (-.3, 1.0), (-1.05, -.2)])
    import shapely.geometry as G
    body = flat(trimesh.creation.extrude_polygon(G.Polygon(poly), h)); body.apply_translation((0, 0, -h))
    it = [piece(body, GOLD), piece(dish(1.05, .33, (0, 0, .28)), WHITE), piece(cyl(.42, .26, (0, 0, .13)), GOLD)]
    for k in range(3):
        t = 2 * np.pi * k / 3 + .5; it.append(piece(rod((.72 * np.cos(t), .72 * np.sin(t), .42), (.1 * np.cos(t), .1 * np.sin(t), 1.1), .012), GREY))
    it += [piece(cyl(.17, .12, (0, 0, 1.12)), WHITE), piece(dish(.15, .05, (0, 0, 1.25)), WHITE), piece(rod((0, 0, 1.1), (0, 0, 1.32), .03), GREY)]
    # 원자력 전지 (몸통 뾰족한 쪽, 길이 1.14 m, 지느러미 8장)
    y0 = 1.15; it.append(piece(cyl(.13, 1.14, (0, y0 + .57, -.35), axis_=(0, 1, 0)), DARK))
    for k in range(8):
        t = np.pi / 4 * k; m = box((.012, 1.05, .12), (0, 0, .18)); m.apply_transform(trimesh.transformations.rotation_matrix(t, (0, 1, 0))); m.apply_translation((0, y0 + .57, -.35)); it.append(piece(m, DARK))
    it.append(piece(cyl(.2, .06, (0, 1.06, -.35), axis_=(0, 1, 0)), GREY))
    it += [piece(cyl(.12, .42, (-1.2, -.35, -.3), axis_=(1, 0, 0)), DARK), piece(cyl(.16, .3, (.55, -.8, -.35), axis_=(0, 1, 0)), DARK),
           piece(box((.35, .12, .3), (-.4, -.71, -.35)), GREY), piece(cyl(.1, .25, (.2, -.75, -.2), axis_=(0, 1, 0)), GREY)]
    for sx in (-1, 1):
        for sy in (-.55, -.2): it.append(piece(box((.1, .12, .12), (sx * 1.1, sy, -.1)), GREY))
    save("newhorizons", merge(it), [])


def danuri():
    """1.82 × 1.85 × 2.29 m 상자 몸통, 양쪽 태양 전지판 (끝에서 끝 6.3 m), 접시 안테나. +z = 전지판이 보는 쪽(태양)."""
    it = [piece(box((1.82, 2.29, 1.85), (0, 0, 0)), GOLD), piece(box((1.7, .06, 1.72), (0, 1.17, 0)), GREY), piece(box((1.7, .06, 1.72), (0, -1.17, 0)), GREY)]
    for s in (-1, 1):
        it.append(piece(rod((s * .9, 0, 0), (s * 1.15, 0, 0), .05), GREY))
        for k in range(2):
            x = s * (1.65 + k * 1.02); it.append(piece(box((.98, 1.75, .03), (x, 0, 0)), DARK))
            for i in range(4):
                for j in range(7): it.append(piece(box((.225, .235, .006), (x - .354 + i * .236, -.735 + j * .245, .02)), PANEL))
            it.append(piece(box((1.0, .03, .045), (x, .88, 0)), GREY)); it.append(piece(box((1.0, .03, .045), (x, -.88, 0)), GREY))
    it += [piece(rod((.5, 1.15, .3), (.7, 1.75, .5), .035), GREY), piece(dish(.45, .14, (.7, 1.8, .52)), WHITE), piece(rod((.7, 1.8, .52), (.7, 1.8, .9), .015), GREY),
           piece(cyl(.22, .35, (0, -1.35, -.2), axis_=(0, 1, 0)), DARK), piece(cyl(.17, .5, (-.4, -.3, -1.1)), DARK), piece(cyl(.12, .45, (.1, -.35, -1.1)), DARK),
           piece(box((.45, .5, .3), (.5, .3, -1.05)), WHITE), piece(cyl(.2, .12, (.5, -.55, -1.0)), GREY), piece(rod((-.6, 1.15, -.5), (-.6, 2.35, -.5), .02), GREY), piece(box((.1, .16, .1), (-.6, 2.4, -.5)), WHITE)]
    for x in (-.7, .7):
        for z in (-.7, .7): it.append(piece(cyl(.06, .14, (x, -1.27, z), axis_=(0, 1, 0)), GREY))
    save("danuri", merge(it), [])


if __name__ == "__main__":
    os.makedirs(OUT, exist_ok=True)
    for name in MODELS:
        if len(sys.argv) < 2 or name in sys.argv: convert(name)
    new_horizons(); danuri()
