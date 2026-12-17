#!/bin/zsh
# 웹 빌드 (따로 둔 프로젝트 사본에서 — 실행 파일 쪽 가져오기 결과를 다시 만들지 않게).
#   tools/web/build.sh          PC 브라우저판 → verify/builds/Web/SolarVoyage
#   tools/web/build.sh mobile   폰 브라우저판 → verify/builds/WebMobile/Web/SolarVoyage (SV_MOBILE, 11 문서)
set -euo pipefail
REPO_ROOT=${0:A:h:h:h}
VERIFY=/Volumes/samsungSsd/dev/tools/verify
UNITY=/Volumes/samsungSsd/Applications/Unity/6000.3.29f1/Unity.app/Contents/MacOS/Unity
KIND=${1:-}
if [[ $KIND == mobile ]]; then P=$VERIFY/SolarVoyageWebMobile; OUT=$VERIFY/builds/WebMobile; LOG=$VERIFY/logs/solar/build_WebMobile.log
else P=$VERIFY/SolarVoyageWeb; OUT=$VERIFY/builds; LOG=$VERIFY/logs/solar/build_Web.log; fi
mkdir -p $P $OUT
rsync -a --delete $REPO_ROOT/SolarVoyage/Packages/ $P/Packages/
rsync -a --delete $REPO_ROOT/SolarVoyage/ProjectSettings/ $P/ProjectSettings/
if [[ $KIND == mobile ]]; then
  # 폰판에는 탐사선 재현이 없다: 탐사선 모양 · 항로를 넣지 않는다. 텍스처 규칙 · 코드는 SV_MOBILE로 갈린다
  rsync -a --delete --delete-excluded --exclude '/_Game/Resources/Probes' --exclude '/_Game/Resources/Probes.meta' $REPO_ROOT/SolarVoyage/Assets/ $P/Assets/
  python3 - $P/ProjectSettings/ProjectSettings.asset <<'PY'
import sys
p = sys.argv[1]; s = open(p).read()
a = "  scriptingDefineSymbols:\n    Standalone: \n"
assert a in s, "scriptingDefineSymbols"
open(p, "w").write(s.replace(a, a + "    WebGL: SV_MOBILE\n"))
PY
else
  rsync -a --delete $REPO_ROOT/SolarVoyage/Assets/ $P/Assets/
fi
rm -rf $OUT/Web
$UNITY -batchmode -nographics -quit -projectPath $P -buildTarget WebGL \
  -executeMethod SolarVoyage.EditorTools.BuildPlayers.Web -buildOut $OUT -logFile $LOG || { grep -E "error CS|rror:|Exception|\[Build\]" $LOG | sort -u | head -30; exit 1; }
grep "\[Build\]" $LOG
ls -la $OUT/Web/SolarVoyage/Build
