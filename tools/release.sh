#!/bin/zsh
# 게임 릴리스: Mac · Windows 빌드 → zip → GitHub 릴리스 두 곳 + 런처 manifest.
#   tools/release.sh <버전> <소식 파일>
#   예) tools/release.sh 0.1.8 /tmp/notes.txt     (소식 파일: 한 줄에 하나)
# 1) 비공개 저장소 hjkim8342/solarVoyage 에 v<버전> 릴리스
# 2) 공개 저장소 hjkim8342/solarVoyage-launcher 에 game-v<버전> 릴리스 (런처가 여기서 받는다)
# 3) 공개 저장소 manifest.json 의 game · history 를 고쳐 푸시 → 켜져 있는 런처가 업데이트를 알린다
set -euo pipefail
VERSION=$1
NOTES=$2
REPO_ROOT=${0:A:h:h}
VERIFY=/Volumes/samsungSsd/dev/tools/verify
LAUNCHER_REPO=/Volumes/samsungSsd/dev/solarVoyage-launcher
UNITY=/Volumes/samsungSsd/Applications/Unity/6000.3.29f1/Unity.app/Contents/MacOS/Unity
SHA=$(git -C $REPO_ROOT rev-parse HEAD)
[[ -z $(git -C $REPO_ROOT status --porcelain) ]] || { echo "커밋 안 된 변경이 있습니다"; exit 1; }

rsync -a --delete $REPO_ROOT/SolarVoyage/Assets/ $VERIFY/SolarVoyage/Assets/
rsync -a $REPO_ROOT/SolarVoyage/ProjectSettings/ $VERIFY/SolarVoyage/ProjectSettings/
rsync -a $REPO_ROOT/SolarVoyage/Packages/ $VERIFY/SolarVoyage/Packages/
B=$VERIFY/builds
rm -rf $B/macOS $B/Windows $B/SolarVoyage-macOS.zip $B/SolarVoyage-Windows.zip
for t in Mac Windows; do
  $UNITY -batchmode -nographics -quit -projectPath $VERIFY/SolarVoyage \
    -executeMethod SolarVoyage.EditorTools.BuildPlayers.$t -buildOut $B -logFile $VERIFY/logs/solar/build_$t.log
done
rm -rf $B/Windows/*_BurstDebugInformation_DoNotShip(N)   # 디버그 정보: 배포에는 필요 없다
(cd $B && ditto -c -k --norsrc --noextattr --keepParent macOS/SolarVoyage.app SolarVoyage-macOS.zip)
(cd $B/Windows && ditto -c -k --norsrc --noextattr --keepParent . ../SolarVoyage-Windows.zip)
ls -l $B/*.zip

BODY=$(sed 's/^/- /' $NOTES)
gh release create v$VERSION --repo hjkim8342/solarVoyage --target $SHA --title "v$VERSION" \
  --notes "$BODY

macOS: SolarVoyage-macOS.zip / Windows: SolarVoyage-Windows.zip" $B/SolarVoyage-macOS.zip $B/SolarVoyage-Windows.zip

PUB=hjkim8342/solarVoyage-launcher
TAG=game-v$VERSION
git -C $LAUNCHER_REPO pull -q --rebase origin main
gh release create $TAG --repo $PUB --target main --title "태양계 둘러보기 v$VERSION" \
  --notes "$BODY

런처를 쓰면 자동으로 설치 · 업데이트됩니다. 직접 받으려면 아래 zip." $B/SolarVoyage-macOS.zip $B/SolarVoyage-Windows.zip
URL=https://github.com/$PUB/releases/download/$TAG
python3 $LAUNCHER_REPO/tools/manifest.py game $VERSION $B/SolarVoyage-macOS.zip $B/SolarVoyage-Windows.zip \
  $URL/SolarVoyage-macOS.zip $URL/SolarVoyage-Windows.zip $NOTES
git -C $LAUNCHER_REPO add manifest.json
git -C $LAUNCHER_REPO commit -q -m "Game v$VERSION"
git -C $LAUNCHER_REPO push -q origin main
# 4) itch.io (https://denzel8342.itch.io/solar-voyage). 로그인은 butler login 으로 한 번 해 둔다
BUTLER=/Volumes/samsungSsd/dev/tools/butler/butler
$BUTLER push $B/SolarVoyage-Windows.zip denzel8342/solar-voyage:windows --userversion $VERSION
$BUTLER push $B/macOS/SolarVoyage.app denzel8342/solar-voyage:osx --userversion $VERSION
# 5) 웹판 (selmenium.com/game/solar-voyage/play)
$REPO_ROOT/tools/web/release.sh $VERSION
echo "릴리스 완료: v$VERSION"
