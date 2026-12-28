<#
  发版上传附件.ps1 —— 给 GitHub 仓库打版本并挂 Release 附件（pck / dll 这类超 100MB 的运行包）

  用途：仓库只放源码，运行包走 Release 附件。一次调用完成：建/复用 Release → 传附件 → 回读 size/state 核对。
  安全边界：只做「建 Release / 传附件 / 读校验」；不删仓库文件，不 force push，不动工作区。

  例：
    # 只体检：看这个 tag 有没有 Release、已挂了哪些附件
    & .\发版上传附件.ps1 -Tag v0.1.0 -CheckOnly

    # 建 Release 并传 pck + dll + json（已存在同名同尺寸的附件会跳过）
    & .\发版上传附件.ps1 -Tag v0.1.0 `
        -Files 'E:\...\mods\GuWheelMod\GuWheelMod.pck','E:\...\GuWheelMod.dll','E:\...\GuWheelMod.json' `
        -Title 'v0.1.0 源码首发' -Notes '首个公开版本'

    # 只建 Release 不传（先把 tag 留痕）
    & .\发版上传附件.ps1 -Tag v0.1.1 -Title 'v0.1.1' -NoUpload
#>
[CmdletBinding()]
param(
  [Parameter(Mandatory = $true)][string]$Tag,
  [string]$Title = '',
  [string]$Notes = '',
  [string[]]$Files = @(),
  [string]$Repo = 'D:\DoubaoMod\06_github\GuWheelMod',
  [string]$Owner = 'woshushuianhun666',
  [string]$RepoName = '',
  [switch]$Prerelease,
  [switch]$NoUpload,
  [switch]$CheckOnly
)

$ErrorActionPreference = 'Stop'
function Say($m) { Write-Host $m }

# ---- 1. 解析仓库名 ----
if (-not $RepoName) {
  $remote = (& git -C $Repo remote get-url origin) 2>$null
  if ($LASTEXITCODE -ne 0 -or -not $remote) { throw "取不到 $Repo 的 origin 远程地址，请用 -RepoName 指定仓库名" }
  if ($remote -match '[:/]([^/:]+)/([^/]+?)(\.git)?$') {
    $Owner = $Matches[1]; $RepoName = $Matches[2]
  } else { throw "无法从远程地址解析 owner/repo：$remote" }
}
Say "仓库：$Owner/$RepoName   版本：$Tag"

# ---- 2. 取令牌（GCM 已授权过就直接要，不需要再申请 PAT）----
$cred = ("protocol=https`nhost=github.com`n`n" | & git credential fill) 2>$null
$tok = ($cred | Where-Object { $_ -like 'password=*' }) -replace '^password=',''
if (-not $tok) { throw '凭据库没有 GitHub 令牌。先手动 push 一次完成 GCM 授权，或提供 PAT。' }
$H = @{ Authorization = "token $tok"; Accept = 'application/vnd.github+json' }
$api = "https://api.github.com/repos/$Owner/$RepoName"

# ---- 3. 查 Release 是否已存在 ----
$rel = $null
try {
  $rel = Invoke-RestMethod -Uri "$api/releases/tags/$Tag" -Headers $H
  Say "已存在 Release：$($rel.html_url)（id=$($rel.id)）"
} catch {
  $code = $_.Exception.Response.StatusCode.value__
  if ($code -ne 404) { throw }
  Say '该 tag 还没有 Release。'
}

if ($CheckOnly) {
  if ($rel) {
    $rel | Select-Object tag_name, name, prerelease, html_url | Format-List
    if ($rel.assets.Count -eq 0) { Say '（还没有附件）' }
    else { $rel.assets | Select-Object name, size, state | Format-Table -AutoSize | Out-String | Write-Host }
  }
  return
}

# ---- 4. 建 Release（不存在时）----
if (-not $rel) {
  if (-not $Title) { $Title = $Tag }
  $body = @{ tag_name = $Tag; name = $Title; body = $Notes; draft = $false; prerelease = [bool]$Prerelease } | ConvertTo-Json
  $rel = Invoke-RestMethod -Uri "$api/releases" -Method Post -Headers $H `
    -ContentType 'application/json; charset=utf-8' -Body ([Text.Encoding]::UTF8.GetBytes($body))
  Say "已建 Release：$($rel.html_url)（id=$($rel.id)）"
}

if ($NoUpload) { Say '按 -NoUpload 跳过附件上传。'; return }
if ($Files.Count -eq 0) { Say '没给 -Files，只建了 Release，没传附件。'; return }

# ---- 5. 传附件 ----
$curl = "$env:SystemRoot\System32\curl.exe"
if (-not (Test-Path $curl)) { throw "找不到 curl.exe：$curl" }
$existing = @{}
foreach ($a in $rel.assets) { $existing[$a.name] = $a.size }

foreach ($f in $Files) {
  if (-not (Test-Path -LiteralPath $f)) { Say "跳过（文件不存在）：$f"; continue }
  $item = Get-Item -LiteralPath $f
  $name = $item.Name
  if ($existing.ContainsKey($name) -and $existing[$name] -eq $item.Length) {
    Say "跳过（远端已有同名同尺寸）：$name  $($item.Length) B"; continue
  }
  $url = "https://uploads.github.com/repos/$Owner/$RepoName/releases/$($rel.id)/assets?name=$name"
  Say "上传中：$name  $($item.Length) B ..."
  $sw = [Diagnostics.Stopwatch]::StartNew()
  $out = & $curl -sS -o NUL -w "%{http_code}" -X POST `
    -H "Authorization: token $tok" -H "Content-Type: application/octet-stream" `
    --data-binary "@$($item.FullName)" --max-time 7200 $url 2>&1
  $sw.Stop()
  if ($out -ne '201') { Say "  失败：HTTP $out"; continue }
  Say ("  完成：HTTP 201，用时 {0:N1} s" -f $sw.Elapsed.TotalSeconds)
}

# ---- 6. 回读核对（字节数必须逐一相等）----
$rel2 = Invoke-RestMethod -Uri "$api/releases/$($rel.id)" -Headers $H
Say '--- 附件核对 ---'
$ok = $true
foreach ($a in $rel2.assets) {
  $localLen = $null
  $lf = $Files | Where-Object { (Get-Item -LiteralPath $_ -ErrorAction SilentlyContinue).Name -eq $a.name } | Select-Object -First 1
  if ($lf) { $localLen = (Get-Item -LiteralPath $lf).Length }
  $mark = if ($a.state -eq 'uploaded' -and (-not $localLen -or $localLen -eq $a.size)) { 'OK' } else { 'MISMATCH' }
  if ($mark -ne 'OK') { $ok = $false }
  "{0,-10} {1,-28} 远端 {2,12} B  本地 {3,12} B" -f $mark, $a.name, $a.size, ($localLen ?? '-')
}
if (-not $ok) { Write-Host '⚠️ 有附件尺寸不符或状态非 uploaded，必须复核，不要对外发布。' ; exit 1 }
Say '全部附件已核对通过。'
