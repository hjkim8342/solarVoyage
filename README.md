# 태양계 둘러보기 (solarVoyage)

실제 크기의 태양계를 날아다니는 여행 · 탐험 게임 (Unity 6, URP). 화면에 보이는 제목은 **태양계 둘러보기**, 영문 · 파일 · 저장소 이름은 solarVoyage.

## 받기 — 런처 (권장)

공개 저장소 [solarVoyage-launcher](https://github.com/hjkim8342/solarVoyage-launcher)의 런처를 받아 켜면 게임을 설치하고, 새 버전이 나오면 업데이트한다 (런처 자신도 스스로 업데이트). 자세한 설치 방법은 그 저장소의 README.

## 받기 — zip 직접

[Releases](https://github.com/hjkim8342/solarVoyage/releases)에서 최신 버전의 zip을 받는다.

| 파일 | 실행 |
|---|---|
| `SolarVoyage-macOS.zip` | 압축을 풀고 `SolarVoyage.app`을 **오른쪽 클릭 → 열기** (서명이 없어 처음 한 번은 이렇게 열어야 한다). Apple Silicon · Intel 모두 |
| `SolarVoyage-Windows.zip` | 압축을 풀고 `SolarVoyage.exe` 실행 (64비트). "Windows의 PC 보호" 창이 뜨면 **추가 정보 → 실행** |

실행 파일은 용량이 커서(각 약 350 MB) 저장소가 아니라 Releases에 붙인다.

## 릴리스 만들기

```
tools/release.sh <버전> <소식 파일>     # 예: tools/release.sh 0.1.8 notes.txt (한 줄에 소식 하나)
```

Mac · Windows를 빌드해 이 저장소 릴리스 `v<버전>`과 공개 저장소 릴리스 `game-v<버전>`에 올리고, 공개 저장소 `manifest.json`을 고쳐 푸시한다 → 켜져 있는 런처가 업데이트를 알린다. 런처 자체 배포는 공개 저장소의 `tools/publish_launcher.sh`.

## 직접 빌드

```
Unity -batchmode -quit -projectPath SolarVoyage -executeMethod SolarVoyage.EditorTools.BuildPlayers.Mac -buildOut Builds
Unity -batchmode -quit -projectPath SolarVoyage -executeMethod SolarVoyage.EditorTools.BuildPlayers.Windows -buildOut Builds
```

에디터 메뉴 **SolarVoyage → Build**로도 만들 수 있다.

## 문서

`docs/`의 HTML (기획, 조작법, 구현 등). 데이터 만들기는 `tools/README.md`.
