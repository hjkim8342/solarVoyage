#!/bin/zsh
# 웹판 올리기: 빌드 → 묶기 → 공개 저장소 solarVoyage-launcher 의 릴리스 web-v<버전>-<내용> + web.json.
#   tools/web/release.sh <버전>
# 사이트(oldboyFront, selmenium.com/game/solar-voyage/play)가 web.json 을 보고 그 릴리스의 파일을 내보낸다.
set -euo pipefail
VERSION=$1
HERE=${0:A:h}
VERIFY=/Volumes/samsungSsd/dev/tools/verify
LAUNCHER_REPO=/Volumes/samsungSsd/dev/solarVoyage-launcher
OUT=$VERIFY/webout
$HERE/build.sh
mkdir -p $OUT
python3 $HERE/pack.py $VERSION $VERIFY/builds/Web/SolarVoyage ${HERE:h:h}/SolarVoyage/Assets/StreamingAssets/data $OUT
cp $HERE/index.html $OUT/   # 컴퓨터에서 확인할 때만 쓴다
DIR=$(python3 -c "import json;print(json.load(open('$OUT/latest.json'))['dir'])")
PUB=hjkim8342/solarVoyage-launcher
gh release create web-$DIR --repo $PUB --target main --latest=false --title "웹판 v$VERSION" \
  --notes "selmenium.com/game/solar-voyage/play 가 쓰는 파일입니다. 내려받아 쓰는 파일이 아닙니다." $OUT/$DIR/* $OUT/play.js
git -C $LAUNCHER_REPO pull -q --rebase origin main
cp $OUT/latest.json $LAUNCHER_REPO/web.json
git -C $LAUNCHER_REPO add web.json
git -C $LAUNCHER_REPO commit -q -m "Web v$VERSION"
git -C $LAUNCHER_REPO push -q origin main
echo "웹판 릴리스 완료: $DIR"
