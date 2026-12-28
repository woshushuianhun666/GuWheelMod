<#
.SYNOPSIS
    蛊界源码仓一键「看改动 → 提交 → 推送 → 回读校验」（git-workflow 技能配套脚本）

.DESCRIPTION
    只做安全动作，绝不执行 reset --hard / clean -fdx / push --force。
    流程：git status → git add -A → git commit → git push → git ls-remote 回读远端 sha 与本地比对。
    提示：本仓 .gitignore 已忽略 bin/ obj/ *.bak* _bak/ *.tmp *.log，保留 *.uid。

.PARAMETER Repo
    仓库绝对路径，默认 D:\DoubaoMod\kaijia_hd_build\cs

.PARAMETER Message
    提交信息，格式「类型: 说明」，类型见 SKILL.md §1.5。提交时必填。

.PARAMETER NoPush
    只提交不推送。

.PARAMETER CheckOnly
    只做只读体检（status / log / 本地与远端 sha 对比），不提交不推送。

.EXAMPLE
    pwsh -File .\提交推送.ps1 -CheckOnly

.EXAMPLE
    pwsh -File .\提交推送.ps1 -Message "fix: 炼化面板右键改用 GuiInput"
#>
[CmdletBinding()]
param(
    [string]$Repo = 'D:\DoubaoMod\kaijia_hd_build\cs',
    [string]$Message,
    [switch]$NoPush,
    [switch]$CheckOnly,
    [string]$Git = 'C:\Program Files\Git\cmd\git.exe'
)

$ErrorActionPreference = 'Stop'

if (-not (Test-Path -LiteralPath $Git)) { throw "找不到 git.exe：$Git" }
if (-not (Test-Path -LiteralPath $Repo)) { throw "仓库路径不存在：$Repo" }

Set-Location -LiteralPath $Repo
& $Git rev-parse --show-toplevel > $null 2>&1
if ($LASTEXITCODE -ne 0) { throw "$Repo 不是 git 仓库（先 git init 或改 -Repo）" }

function Show-State {
    Write-Output "=== 仓库 ==="
    Write-Output ("路径   : " + (Get-Location).Path)
    Write-Output ("分支   : " + (& $Git branch --show-current))
    Write-Output ("HEAD   : " + (& $Git rev-parse --short HEAD))
    Write-Output ("远程   : " + (& $Git remote get-url origin))
    Write-Output "=== 改动 ==="
    $st = & $Git status --short
    if ($st) { $st | ForEach-Object { Write-Output $_ } } else { Write-Output "（工作区干净）" }
    Write-Output ("=== 最近 3 次提交 ===")
    & $Git log --oneline -3 | ForEach-Object { Write-Output $_ }
    Write-Output "=== 远端比对 ==="
    $remoteLine = (& $Git ls-remote --heads origin main) -split "\s+" | Select-Object -First 1
    $local = & $Git rev-parse HEAD
    if ($remoteLine -eq $local) {
        Write-Output ("远端 main = 本地 HEAD : " + $local.Substring(0,7) + "  （一致）")
    } else {
        Write-Output ("远端 main : " + ($remoteLine -as [string]))
        Write-Output ("本地 HEAD : " + $local)
        Write-Output "→ 两边不一致（本地有未推送提交，或远端有新提交需先 pull）"
    }
}

if ($CheckOnly) { Show-State; exit 0 }

$st = & $Git status --short
if (-not $st) {
    Write-Output "工作区干净，无需提交。"
    if (-not $NoPush) {
        & $Git ls-remote --heads origin main | ForEach-Object { Write-Output ("远端 main: " + $_) }
    }
    exit 0
}

if ([string]::IsNullOrWhiteSpace($Message)) {
    & $Git status --short | ForEach-Object { Write-Output $_ }
    throw "有改动待提交，但没给 -Message。请用「类型: 说明」格式，例如 -Message 'fix: 修复炼化面板右键无响应'"
}

Write-Output "=== 提交前状态 ==="
& $Git status --short | ForEach-Object { Write-Output $_ }

& $Git add -A
& $Git commit -m $Message | ForEach-Object { Write-Output $_ }
if ($LASTEXITCODE -ne 0) { throw "提交失败，见上方输出" }

$newSha = & $Git rev-parse HEAD
Write-Output ("新提交: " + $newSha.Substring(0,7))

if ($NoPush) { Write-Output "按 -NoPush 要求，未推送。"; exit 0 }

# 本机常见情形：本地分支 master、远端主线叫 main，裸 git push 会报
# 「The upstream branch of your current branch does not match」→ 必须显式写 HEAD:<远端分支>
$track = (& $Git rev-parse --abbrev-ref --symbolic-full-name '@{u}' 2>$null)
if ($LASTEXITCODE -ne 0 -or [string]::IsNullOrWhiteSpace($track)) {
    & $Git push -u origin HEAD | ForEach-Object { Write-Output $_ }
    $remoteBranch = (& $Git rev-parse --abbrev-ref HEAD).Trim()
} else {
    $track = $track.Trim()
    $remoteBranch = $track.Substring($track.IndexOf('/') + 1)
    & $Git push origin ("HEAD:" + $remoteBranch) | ForEach-Object { Write-Output $_ }
}
if ($LASTEXITCODE -ne 0) { throw "推送失败，见上方输出（分支名不一致就用 git push origin HEAD:<远端分支>；SSH 问题先跑 ssh -T git@gitee.com）" }

$remoteSha = (& $Git ls-remote --heads origin main) -split "\s+" | Select-Object -First 1
if ($remoteSha -eq $newSha) {
    Write-Output ("推送校验通过：远端 main = " + $remoteSha)
} else {
    Write-Output ("警告：远端 " + $remoteSha + " 与本地 " + $newSha + " 不一致，请人工核对")
}
