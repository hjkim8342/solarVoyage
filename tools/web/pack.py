#!/usr/bin/env python3
"""웹 빌드를 올릴 모양으로 만든다: gzip으로 묶고 90MB씩 나눈다 (GitHub은 파일 하나가 100MB까지).

  tools/web/pack.py <버전> <빌드 폴더(…/Web/SolarVoyage)> <천체 자료 폴더> <결과 폴더> [mobile]

mobile = 폰판: 소행성은 밝은 것 15만 개만, 탐사선 항로는 빼고, 버전 정보는 latest-mobile.json.

결과: <결과>/play.js, <결과>/latest.json, <결과>/v<버전>-<내용>/…
"""
import hashlib, json, pathlib, shutil, subprocess, sys

PART = 90 * 1024 * 1024
version, build, data, out = sys.argv[1], *map(pathlib.Path, sys.argv[2:5])
here = pathlib.Path(__file__).parent
mobile = sys.argv[5:] == ["mobile"]
if mobile:
    import array, struct, tempfile
    light = pathlib.Path(tempfile.mkdtemp())
    for f in data.iterdir():
        if f.is_file() and not f.name.startswith("probes"):
            shutil.copy(f, light)
    raw = (data / "minor_planets.bin").read_bytes()
    n = struct.unpack_from("<i", raw, 4)[0]
    el = array.array("f", raw[16:16 + n * 28])
    keep = sorted(sorted(range(n), key=lambda i: el[i * 7 + 6])[:150_000])  # 절대 등급이 작은 = 큰 것부터
    out_el = array.array("f")
    for i in keep:
        out_el.extend(el[i * 7:i * 7 + 7])
    (light / "minor_planets.bin").write_bytes(raw[:4] + struct.pack("<i", len(keep)) + raw[8:16] + out_el.tobytes())
    data = light
# 같은 버전을 다시 만들어도 브라우저에 남은 옛 파일과 섞이지 않게 내용으로 이름을 정한다
digest = hashlib.sha256()
for f in [build / "Build/SolarVoyage.data", build / "Build/SolarVoyage.wasm", build / "Build/SolarVoyage.framework.js", *sorted(data.iterdir())]:
    if f.is_file():
        digest.update(f.read_bytes())
name = f"v{version}-{digest.hexdigest()[:8]}"
to = out / name
for old in out.glob("v*"):
    shutil.rmtree(old)  # 한 버전만 둔다 (GitHub Pages는 모두 1GB까지)
to.mkdir(parents=True)


def pack(src, name):
    raw = src.stat().st_size
    z = subprocess.run(["gzip", "-9", "-n", "-c", str(src)], check=True, capture_output=True).stdout
    parts = []
    for i in range(0, len(z), PART):
        part = f"{name}.gz.{i // PART}"
        (to / part).write_bytes(z[i:i + PART])
        parts.append(part)
    print(f"{name}: {raw / 1e6:.1f} MB → {len(z) / 1e6:.1f} MB, {len(parts)}개")
    return {"parts": parts, "size": len(z), "raw": raw}


b = build / "Build"
shutil.copy(b / "SolarVoyage.loader.js", to / "loader.js")
info = {
    "version": version,
    "dir": name,
    "loader": "loader.js",
    "framework": pack(b / "SolarVoyage.framework.js", "framework.js"),
    "code": pack(b / "SolarVoyage.wasm", "code.wasm"),
    "data": pack(b / "SolarVoyage.data", "game.data"),
    "files": {f.name: pack(f, f.name) for f in sorted(data.iterdir()) if f.is_file() and f.suffix in (".json", ".bin")},
}
info["size"] = sum(x["size"] for x in [info["framework"], info["code"], info["data"], *info["files"].values()])
(out / ("latest-mobile.json" if mobile else "latest.json")).write_text(json.dumps(info, ensure_ascii=False, indent=1))
shutil.copy(here / "play.js", out / "play.js")
print(f"모두 {info['size'] / 1e6:.0f} MB")
