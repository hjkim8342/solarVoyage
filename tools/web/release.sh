#!/bin/zsh
# 웹판 올리기: 빌드 → 묶기 → 공개 저장소 solarVoyage-launcher 의 릴리스 web-v<버전>-<내용> + web.json (폰판은 web-mobile.json).
#   tools/web/release.sh <버전>           PC 브라우저판과 폰 브라우저판
#   tools/web/release.sh <버전> mobile    폰 브라우저판만
# 사이트(oldboyFront, selmenium.com/game/solar-voyage/play)가 두 파일을 보고 그 릴리스의 파일을 내보낸다.
# play.js는 PC판 릴리스의 것을 쓴다. 폰판만 올려도 play.js는 그 자리에 새로 넣는다.
set -euo pipefail
VERSION=$1
HERE=${0:A:h}
VERIFY=/Volumes/samsungSsd/dev/tools/verify
LAUNCHER_REPO=/Volumes/samsungSsd/dev/solarVoyage-launcher
PUB=hjkim8342/solarVoyage-launcher

up() { # up <web|mobile>
  local kind=$1 build out info
  if [[ $kind == mobile ]]; then build=$VERIFY/builds/WebMobile/Web/SolarVoyage; out=$VERIFY/webout-mobile; info=latest-mobile.json
  else build=$VERIFY/builds/Web/SolarVoyage; out=$VERIFY/webout; info=latest.json; fi
  [[ ${SKIP_BUILD:-} ]] || $HERE/build.sh ${kind:#web}
  mkdir -p $out
  python3 $HERE/pack.py $VERSION $build ${HERE:h:h}/SolarVoyage/Assets/StreamingAssets/data $out ${kind:#web}
  cp $HERE/index.html $out/   # 컴퓨터에서 확인할 때만 쓴다 (폰판은 주소에 ?mobile)
  local dir=$(python3 -c "import json;print(json.load(open('$out/$info'))['dir'])")
  gh release create web-$dir --repo $PUB --target main --latest=false --title "웹판 v$VERSION${${kind:#web}:+ (폰)}" \
    --notes "selmenium.com/game/solar-voyage/play 가 쓰는 파일입니다. 내려받아 쓰는 파일이 아닙니다." $out/$dir/* $out/play.js
  git -C $LAUNCHER_REPO pull -q --rebase origin main
  cp $out/$info $LAUNCHER_REPO/web${${kind:#web}:+-mobile}.json
  git -C $LAUNCHER_REPO add web.json web-mobile.json 2>/dev/null || git -C $LAUNCHER_REPO add web.json
  git -C $LAUNCHER_REPO commit -q -m "Web v$VERSION${${kind:#web}:+ (phone)}"
  git -C $LAUNCHER_REPO push -q origin main
  echo "웹판 릴리스 완료: $dir"
}

if [[ ${2:-} == mobile ]]; then
  up mobile
  gh release upload web-$(python3 -c "import json;print(json.load(open('$LAUNCHER_REPO/web.json'))['dir'])") $HERE/play.js --repo $PUB --clobber
else
  up web
  up mobile
fi
