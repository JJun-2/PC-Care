#!/usr/bin/env bash
# PC Care 빌드 (리눅스/맥/WSL)
#   ./build.sh            지금 버전 그대로 빌드
#   ./build.sh 1.0.1      버전을 1.0.1 로 올려서 빌드 + update.json 생성
#   BASE_URL=https://내서버/pccare ./build.sh 1.0.1   update.json 의 다운로드 주소 지정
set -euo pipefail
cd "$(dirname "$0")"

if [ "${1:-}" != "" ]; then
  sed -i.bak -E "s#<Version>[^<]+</Version>#<Version>$1</Version>#" PcCare.csproj && rm -f PcCare.csproj.bak
fi
VER=$(grep -oP '(?<=<Version>)[0-9.]+(?=</Version>)' PcCare.csproj | head -1)
echo "▶ PC Care v$VER 빌드"

rm -rf dist/PcCare
dotnet publish -c Release -o dist/PcCare

SHA=$(sha256sum dist/PcCare/PcCare.exe | cut -d' ' -f1 | tr a-z A-Z)
URL="${BASE_URL:-https://example.com/pccare}/PcCare.exe"
# 바뀐 점: CHANGELOG.md 에서 이번 버전 내용만 뽑아 JSON 문자열로
NOTES=$(python3 - "$VER" <<'PY' 2>/dev/null || echo '"CHANGELOG.md 참고"'
import json, re, sys
ver = sys.argv[1]
t = open("CHANGELOG.md", encoding="utf-8").read().replace("\r\n", "\n")
parts = re.split(r"(?m)^##\s*", t)
body = next((p for p in parts if p.startswith("v" + ver)), "")
print(json.dumps(body.strip(), ensure_ascii=False))
PY
)
cat > dist/PcCare/update.json <<JSON
{
  "version": "$VER",
  "url": "$URL",
  "sha256": "$SHA",
  "notes": $NOTES
}
JSON
echo "✔ 완료: dist/PcCare/PcCare.exe  (v$VER, SHA-256 $SHA)"
echo "  업데이트 배포: PcCare.exe 와 update.json 을 BASE_URL 위치에 올리면, 사용자 PC 가 하루 한 번 확인해서 업데이트합니다."
