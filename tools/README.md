# 데이터 팩 만들기

`SolarVoyage/Assets/StreamingAssets/data/`의 파일은 공개 원본에서 `tools/build_data.py`로 만든다.
원본은 `_raw/`에 받는다 (저장소에는 넣지 않음).

| 파일 | 원본 | 받는 곳 |
|---|---|---|
| `MPCORB.DAT.gz` | MPC 소천체 궤도 (매일 갱신) | https://minorplanetcenter.net/iau/MPCORB/MPCORB.DAT.gz |
| `sats_elem.json` | JPL SSD 위성 평균 궤도 요소 | https://ssd.jpl.nasa.gov/sats/elem/ (HTML 표를 JSON으로) |
| `sats_phys.json` | JPL SSD 위성 물리량 | https://ssd.jpl.nasa.gov/sats/phys_par/ |
| `hip2b.tsv` | Hipparcos 새 축소판 (VizieR I/311/hip2) | `https://vizier.cfa.harvard.edu/viz-bin/asu-tsv?-source=I/311/hip2&-out=HIP,RArad,DErad,Hpmag,B-V&-out.max=unlimited` |
| `sbdb_comets.json` | JPL 소천체 데이터베이스 혜성 전체 (궤도 요소 · 핵 지름 · 자전 주기) | `https://ssd-api.jpl.nasa.gov/sbdb_query.api?sb-kind=c&fields=full_name,pdes,name,prefix,epoch,e,a,q,i,om,w,ma,n,tp,per_y,diameter,rot_per,albedo` |

```
python3 tools/build_data.py
```

만드는 것:
- `minor_planets.bin` — 소천체 약 159만 개 (a, e, i, Ω, ω, M0, H; 공통 기원으로 맞춤)
- `minor_named.json` — 이름 있는 소천체 22개 (세레스, 명왕성 등; 크기 · 자전은 스크립트 안 표)
- `minor_catalog.bin` — 이름 있는 소천체 약 2.6만 개 (번호, 이름, H, 궤도 요소). 게임에서 클릭해 고를 수 있는 것은 이것뿐이다 (`python3 tools/build_data.py catalog`로 이것만 만들 수 있다)
- `comet_catalog.bin` — 혜성 1,743개 (닫힌 궤도만, 사라진 D/ · 불확실한 X/ 제외). 목록의 "혜성" 묶음 (`python3 tools/build_data.py comets`)
- `satellites.json` — 위성 461개
- `stars.bin` — 별 약 11.8만 개

텍스처는 `SolarVoyage/Assets/_Game/Resources/Textures/` (출처: `Credits.md`).

# 소리 만들기

`SolarVoyage/Assets/_Game/Resources/Audio/`의 소리는 전부 `tools/make_sounds.py`가 합성한다 (numpy, ffmpeg 필요). 쓰는 법은 파일 맨 위 설명.
