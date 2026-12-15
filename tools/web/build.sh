#!/bin/zsh
# 웹 빌드 (따로 둔 프로젝트 사본에서 — 실행 파일 쪽 가져오기 결과를 다시 만들지 않게). 결과: verify/builds/Web/SolarVoyage
set -euo pipefail
REPO_ROOT=${0:A:h:h:h}
VERIFY=/Volumes/samsungSsd/dev/tools/verify
UNITY=/Volumes/samsungSsd/Applications/Unity/6000.3.29f1/Unity.app/Contents/MacOS/Unity
P=$VERIFY/SolarVoyageWeb
mkdir -p $P
for d in Assets ProjectSettings Packages; do rsync -a --delete $REPO_ROOT/SolarVoyage/$d/ $P/$d/; done
rm -rf $VERIFY/builds/Web
LOG=$VERIFY/logs/solar/build_Web.log
$UNITY -batchmode -nographics -quit -projectPath $P -buildTarget WebGL \
  -executeMethod SolarVoyage.EditorTools.BuildPlayers.Web -buildOut $VERIFY/builds -logFile $LOG || { grep -E "error CS|rror:|Exception|\[Build\]" $LOG | sort -u | head -30; exit 1; }
grep "\[Build\]" $LOG
ls -la $VERIFY/builds/Web/SolarVoyage/Build
