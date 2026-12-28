#!/usr/bin/env bash
# 发版上传附件.sh —— 云主机（Linux）版：给 GitHub 仓库建 Release 并挂大附件（pck/dll）
# 与 Windows 版 发版上传附件.ps1 一一对应。安全边界：只建 Release / 传附件 / 读校验，不改工作区、不 force push。
#
# 用法：
#   bash 发版上传附件.sh -t v0.1.0 -c                      # 只体检
#   bash 发版上传附件.sh -t v0.1.1 -n 'v0.1.1' -m '说明' \
#        -f /path/GuWheelMod.pck,/path/GuWheelMod.dll      # 建 Release 并传附件
#   bash 发版上传附件.sh -t v0.1.2 -n 'v0.1.2' --no-upload # 只建 Release
# 需要：GITHUB_TOKEN 环境变量（本机为 GCM，云主机走 PAT）
set -euo pipefail

TAG=""; TITLE=""; NOTES=""; FILES=""; OWNER="${OWNER:-woshushuianhun666}"; REPO_NAME="${REPO_NAME:-GuWheelMod}"
CHECK=0; NO_UPLOAD=0; PRERELEASE=0

while [[ $# -gt 0 ]]; do
  case "$1" in
    -t|--tag) TAG="$2"; shift 2;;
    -n|--title) TITLE="$2"; shift 2;;
    -m|--notes) NOTES="$2"; shift 2;;
    -f|--files) FILES="$2"; shift 2;;
    -o|--owner) OWNER="$2"; shift 2;;
    -r|--repo) REPO_NAME="$2"; shift 2;;
    -c|--check) CHECK=1; shift;;
    --no-upload) NO_UPLOAD=1; shift;;
    --prerelease) PRERELEASE=1; shift;;
    *) echo "未知参数：$1"; exit 2;;
  esac
done
[[ -n "$TAG" ]] || { echo "必须给 -t <tag>"; exit 2; }
[[ -n "${GITHUB_TOKEN:-}" ]] || { echo "缺 GITHUB_TOKEN"; exit 2; }

API="https://api.github.com/repos/$OWNER/$REPO_NAME"
AUTH=(-H "Authorization: token $GITHUB_TOKEN" -H "Accept: application/vnd.github+json")
echo "仓库：$OWNER/$REPO_NAME   版本：$TAG"

REL_JSON=$(curl -sS "${AUTH[@]}" "$API/releases/tags/$TAG" || true)
REL_ID=$(printf '%s' "$REL_JSON" | grep -o '"id": *[0-9]*' | head -1 | grep -o '[0-9]*' || true)

if [[ $CHECK -eq 1 ]]; then
  if [[ -z "$REL_ID" ]]; then echo "该 tag 还没有 Release"; exit 0; fi
  echo "Release id=$REL_ID"
  printf '%s' "$REL_JSON" | grep -o '"name": *"[^"]*"' | tail -n +1 | head -20
  curl -sS "${AUTH[@]}" "$API/releases/$REL_ID/assets" \
    | grep -o '"name": *"[^"]*"\|"size": *[0-9]*\|"state": *"[^"]*"'
  exit 0
fi

if [[ -z "$REL_ID" ]]; then
  [[ -n "$TITLE" ]] || TITLE="$TAG"
  PRE="false"; [[ $PRERELEASE -eq 1 ]] && PRE="true"
  BODY=$(python3 - "$TAG" "$TITLE" "$NOTES" "$PRE" <<'PY'
import json,sys
tag,title,notes,pre=sys.argv[1:5]
print(json.dumps({"tag_name":tag,"name":title,"body":notes,"draft":False,"prerelease":pre=="true"},ensure_ascii=False))
PY
)
  REL_JSON=$(curl -sS "${AUTH[@]}" -X POST -H 'Content-Type: application/json; charset=utf-8' -d "$BODY" "$API/releases")
  REL_ID=$(printf '%s' "$REL_JSON" | grep -o '"id": *[0-9]*' | head -1 | grep -o '[0-9]*')
  [[ -n "$REL_ID" ]] || { echo "建 Release 失败：$REL_JSON"; exit 1; }
  echo "已建 Release id=$REL_ID"
fi

[[ $NO_UPLOAD -eq 1 ]] && { echo "按 --no-upload 跳过上传"; exit 0; }
[[ -n "$FILES" ]] || { echo "没给 -f，只建了 Release"; exit 0; }

IFS=',' read -r -a ARR <<< "$FILES"
for f in "${ARR[@]}"; do
  [[ -f "$f" ]] || { echo "跳过（不存在）：$f"; continue; }
  name=$(basename "$f"); size=$(stat -c%s "$f")
  dup=$(curl -sS "${AUTH[@]}" "$API/releases/$REL_ID/assets" | grep -o "\"name\": *\"$name\"" || true)
  if [[ -n "$dup" ]]; then echo "跳过（远端已有同名）：$name"; continue; fi
  echo "上传中：$name  $size B ..."
  code=$(curl -sS -o /dev/null -w '%{http_code}' -X POST \
    -H "Authorization: token $GITHUB_TOKEN" -H 'Content-Type: application/octet-stream' \
    --data-binary "@$f" --max-time 7200 \
    "https://uploads.github.com/repos/$OWNER/$REPO_NAME/releases/$REL_ID/assets?name=$name")
  echo "  HTTP $code"
done

echo '--- 附件核对 ---'
curl -sS "${AUTH[@]}" "$API/releases/$REL_ID/assets" \
  | python3 -c 'import json,sys;[print(f"{a[\"state\"]:<10}{a[\"name\"]:<28}{a[\"size\"]:>14} B") for a in json.load(sys.stdin)]'
