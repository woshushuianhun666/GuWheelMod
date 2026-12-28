#!/usr/bin/env bash
# 蛊界源码仓一键「看改动 → 提交 → 推送 → 回读校验」（云主机 / Linux 版，对应 提交推送.ps1）
# 只做安全动作：绝不执行 reset --hard / clean -fdx / push --force
# 用法：
#   ./提交推送.sh --check                 # 只读体检
#   ./提交推送.sh -m "fix: 说明"           # 提交并推送
#   ./提交推送.sh -m "wip: 快照" --no-push # 只提交
#   ./提交推送.sh -r /path/to/repo -m "chore: 说明"
set -uo pipefail

REPO="${REPO:-$PWD}"
MSG=""
NOPUSH=0
CHECK=0
GIT="${GIT:-git}"

while [ $# -gt 0 ]; do
  case "$1" in
    -r|--repo) REPO="$2"; shift 2 ;;
    -m|--message) MSG="$2"; shift 2 ;;
    --no-push) NOPUSH=1; shift ;;
    --check) CHECK=1; shift ;;
    -h|--help) sed -n '2,9p' "$0"; exit 0 ;;
    *) echo "未知参数：$1" >&2; exit 2 ;;
  esac
done

[ -d "$REPO" ] || { echo "仓库路径不存在：$REPO" >&2; exit 1; }
cd "$REPO" || exit 1
"$GIT" rev-parse --show-toplevel >/dev/null 2>&1 || { echo "$REPO 不是 git 仓库" >&2; exit 1; }

show_state() {
  echo "=== 仓库 ==="
  echo "路径   : $(pwd)"
  echo "分支   : $("$GIT" branch --show-current)"
  echo "HEAD   : $("$GIT" rev-parse --short HEAD)"
  echo "远程   : $("$GIT" remote get-url origin 2>/dev/null || echo '(无 origin)')"
  echo "=== 改动 ==="
  local st; st="$("$GIT" status --short)"
  if [ -n "$st" ]; then echo "$st"; else echo "（工作区干净）"; fi
  echo "=== 最近 3 次提交 ==="
  "$GIT" log --oneline -3
  echo "=== 远端比对 ==="
  local remote local_sha
  remote="$("$GIT" ls-remote --heads origin main 2>/dev/null | awk '{print $1}' | head -1)"
  local_sha="$("$GIT" rev-parse HEAD)"
  if [ "$remote" = "$local_sha" ]; then
    echo "远端 main = 本地 HEAD : ${local_sha:0:7}  （一致）"
  else
    echo "远端 main : ${remote:-（取不到）}"
    echo "本地 HEAD : $local_sha"
    echo "→ 两边不一致（本地有未推送提交，或远端有新提交需先 pull）"
  fi
}

if [ "$CHECK" = "1" ]; then show_state; exit 0; fi

if [ -z "$("$GIT" status --porcelain)" ]; then
  echo "工作区干净，无需提交。"
  exit 0
fi

if [ -z "$MSG" ]; then
  "$GIT" status --short
  echo "有改动待提交，但没给 -m。请用「类型: 说明」格式，例如 -m 'fix: 修复炼化面板右键无响应'" >&2
  exit 2
fi

echo "=== 提交前状态 ==="
"$GIT" status --short
"$GIT" add -A
"$GIT" commit -m "$MSG" || { echo "提交失败，见上方输出" >&2; exit 1; }
NEW="$("$GIT" rev-parse HEAD)"
echo "新提交: ${NEW:0:7}"

if [ "$NOPUSH" = "1" ]; then echo "按 --no-push 要求，未推送。"; exit 0; fi

# 本地分支常叫 master、远端主线叫 main，裸 git push 会报「upstream branch does not match」
TRACK="$("$GIT" rev-parse --abbrev-ref --symbolic-full-name '@{u}' 2>/dev/null)"
if [ -z "$TRACK" ]; then
  "$GIT" push -u origin HEAD || { echo "推送失败（SSH 问题先跑 ssh -T git@gitee.com）" >&2; exit 1; }
  RB="$("$GIT" rev-parse --abbrev-ref HEAD)"
else
  RB="${TRACK#origin/}"
  "$GIT" push origin "HEAD:$RB" || { echo "推送失败（分支名不一致就用 git push origin HEAD:<远端分支>；SSH 问题先跑 ssh -T git@gitee.com）" >&2; exit 1; }
fi
REMOTE="$("$GIT" ls-remote --heads origin "$RB" | awk '{print $1}' | head -1)"
if [ "$REMOTE" = "$NEW" ]; then
  echo "推送校验通过：远端 $RB = $REMOTE"
else
  echo "警告：远端 $REMOTE 与本地 $NEW 不一致，请人工核对"
fi
