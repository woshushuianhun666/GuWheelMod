---
name: git-workflow
description: 在本机（Windows）或云主机（Linux）上用 git 做版本管理时先读本技能。覆盖首次配置、仓库初始化、提交规范、分支合并与变基、冲突处理、撤销与回滚、远程推送（Gitee 走 SSH、GitHub 走 HTTPS+GCM）、GitHub Release 大附件上传（pck 超 100MB 的唯一解）、大文件（pck/真图包）处理，以及 D:\DoubaoMod 数百 GB 工程的安全边界。触发语：提交一下、推上去、传 GitHub、传 Gitee、发个版本/挂附件、回滚到某个版本、打标签、看历史、git 报错、连不上 github、误删文件找回、这个月改了什么。
---

# git 使用技能（本机 + 云主机）

## 0. 环境事实（已核实，勿凭记忆）
- 本机 Windows：`C:\Program Files\Git\cmd\git.exe`，git **2.56.1.windows.2**，git-lfs **3.8.1**，shell 用 pwsh 7.6.4。
- 云主机：Debian，`/usr/bin/git`，git **2.34.1**，apt 可用，**无 pwsh**（`.ps1` 跑不了，用 `scripts/提交推送.sh`）。2026-12-28 已补全局 `user.name=我是扎啤`、`user.email=3029190538@qq.com`、`init.defaultBranch=main`、`core.quotepath=false`、`pull.rebase=false`、`push.default=simple`，并在临时仓实测 commit 通过。
- 本机全局配置已设：`init.defaultBranch=main`、`core.autocrlf=false`、`core.safecrlf=false`、`core.quotepath=false`、`core.longpaths=true`、`pull.rebase=false`、`push.default=simple`、`core.editor=notepad`、`credential.helper=manager`、`user.name=我是扎啤`、`user.email=3029190538@qq.com`（2026-12-28 已补齐，commit 可直跑）。
- 认证走 **SSH** 的仓：Gitee（公钥 `WOSHISHUI-PC` 已注册）；认证走 **HTTPS + GCM** 的仓：GitHub（授权一次后缓存在 Windows 凭据库）。gitee 上若用 HTTPS + GCM 会 `Unauthorized`，别在原地重试。
- GitHub 域名坑（本机已修）：`github.com` 原生解析到 `20.205.243.166`（被墙），已在 hosts 锁到 `140.82.112.3`；`api.github.com` / `uploads.github.com` / `ssh.github.com:443` 本来就通。详见 §14.2。
- 技能自身的机器可读附属件：`scripts\提交推送.ps1`（见 §13）。本技能同时装在本机与云主机两处 `.user_skills\git-workflow`，改动要两端同步。

## 1. 铁律（先看这条，违反会毁工作区）
1. 任何 git 操作前先跑 `git status --short; git branch --show-current`，把结果读到再动手，不要盲写命令。
2. 未经用户明确同意，禁止执行：`git reset --hard`、`git clean -fdx`、`git push --force`、`git filter-repo`、删除 `.git`、`git checkout -- .`。这些一条就能抹掉未提交的工作。
3. 破坏性操作前先留退路，任选：`git stash create` 拿到 sha、`git commit -m "wip: 操作前快照"`、或把 `.git` 复制到 `03_中间产物\备份_<时间>_git前`。
4. **D:\DoubaoMod 默认不 init 整树**。该工程数百 GB，含 `ExampleMod.pck`（GB 级）、`_backup` 真图包（837MB+）、`04_工具` 里几十个 portable 运行时。要版本化只对 `cs\`（C# 源码）、`docs\`、脚本目录单独建仓，或先问用户要版本化哪一层。
5. 提交信息用中文，一行标题≤50 字，格式 `类型: 说明`。类型：`feat` 新功能 / `fix` 修 bug / `asset` 资源与贴图 / `loc` 本地化文案 / `docs` 文档 / `refactor` 重构 / `chore` 杂务 / `port` 复刻移植 / `wip` 临时快照。正文写「为什么」，不写「改了什么」（diff 已经说明改了什么）。
6. 报告结论必须带证据：贴 `git status` / `git log --oneline -5` / commit sha，不空口说「已提交」。

## 2. 新仓库起手（三条命令）
```powershell
git init
git add -A
git commit -m "chore: 初始化仓库"
```
先写 `.gitignore` 再 add，否则会把 `bin/`、`obj/`、`*.pck` 一把扫进去。模板见 §7。

## 3. 日常五步
```powershell
git status --short          # 看脏了什么
git diff                    # 看具体改动，确认没有误改
git add <具体路径>           # 少用 git add -A，避免把临时产物带进去
git commit -m "fix: 炼化面板右键改用 GuInput" 
git log --oneline -3        # 回读确认
```

## 4. 分支 / 合并 / 变基
```powershell
git switch -c feat/refine-panel     # 开分支（老版 git 用 checkout -b）
git switch main                     # 切回
git merge feat/refine-panel         # 合并；本机默认不 rebase
git rebase main                     # 仅在自己独占的分支上用，共享分支禁用
```
冲突处理：`git status` 列出的 `both modified` 文件逐个改 → `git add <file>` → `git commit`（rebase 中用 `git rebase --continue`）。放弃本次合并：`git merge --abort`。

## 5. 撤销矩阵（改错了怎么退）
| 场景 | 命令 | 是否安全 |
|---|---|---|
| 只想撤某个文件的未暂存改动 | `git restore <file>` | 安全，改动丢失不可恢复 |
| 想把已 add 的撤出暂存区 | `git restore --staged <file>` | 安全，工作区保留 |
| 想撤最近一次提交但保留改动 | `git reset --soft HEAD~1` | 安全 |
| 想撤最近一次提交且不要改动 | `git reset --hard HEAD~1` | **危险，需用户同意** |
| 已提交并推送，想反向抵消 | `git revert <sha>` | 安全，新增一条反向提交 |
| 误删已提交文件 | `git checkout <sha> -- <path>` | 安全 |
| 找回刚丢的提交 | `git reflog` 找到 sha → `git cherry-pick <sha>` | 安全 |
| 想临时收起当前改动 | `git stash push -m "说明"` / `git stash pop` | 安全 |

## 6. 大文件与 LFS
- `ExampleMod.pck`、`ExampleModLoc.pck`、真图 zip 这类 ≥10MB 的二进制，**要么不进 git，要么走 LFS**：
```powershell
git lfs install              # 本机已装 lfs 3.8.1
git lfs track "*.pck"
git add .gitattributes
```
- 一旦大文件进了普通提交，事后清理要 `filter-repo` 重写历史 —— 属于红线操作，先跟用户确认。
- 只想要「哪天改了什么」的留痕而不想带二进制：用 `git add` 只加源码与文本，pck 靠文件时间戳+md5 台账管理（本工程已有轮次台账体系）。

## 7. .gitignore 模板（STS2 模组 / .NET / Godot 通用）
```gitignore
# 构建产物
bin/
obj/
*.user
*.suo
.vs/

# 游戏与本工程大件
*.pck
*.bak*
*.bak_*
_backup/
03_中间产物/
node_modules/

# 临时
*.log
*.tmp
Thumbs.db
.DS_Store
```
注：若决定把 pck 纳入版本管理，删掉 `*.pck` 一行并改用 LFS，两件事必须同时做，不能只删忽略。

## 8. Windows 特有坑（本机已按此配置）
- **CRLF**：`core.autocrlf=false` + `core.safecrlf=false`，换行按字节原样存。本工程已有「python 通读通写把 CRLF 改 LF」的踩坑记录，git 侧不能再自动转换，否则 diff 全变。
- **中文文件名不乱码**：`core.quotepath=false`，`git status` 直接显示中文路径。
- **长路径**：`core.longpaths=true`，否则 `kaijia_hd_build` 下深层路径会报 `Filename too long`。
- **pwsh 引号**：含空格路径加双引号；提交信息里有中文标点用双引号包住整串，别用单引号混 `$`。
- **不要用 `git add -A` 在工程根**：会扫进 portable python、dotnet SDK 十几万文件。

## 9. 只读体检：这个月到底动了多少 git
```powershell
$since = (Get-Date).AddDays(-31)
$repos = Get-ChildItem D:\,C:\Users\15821\DoubaoWork -Directory -Filter .git -Recurse -Depth 4 -Force -ErrorAction SilentlyContinue
foreach($r in $repos){
  $log = Join-Path $r.FullName 'logs\HEAD'
  if(-not (Test-Path $log)){ continue }
  $hits = Select-String -LiteralPath $log -Pattern '> (\d{10}) ' | ForEach-Object {
    [pscustomobject]@{ T = [DateTimeOffset]::FromUnixTimeSeconds([int64]$_.Matches[0].Groups[1].Value).LocalDateTime }
  } | Where-Object { $_.T -ge $since }
  if($hits){ "{0}  {1} 次  最近 {2}" -f $r.FullName.Replace('\.git',''), $hits.Count, ($hits.T | Sort-Object -Descending | Select-Object -First 1) }
}
```
reflog 记录的是**引用变动**（commit/checkout/reset/merge），等于「真实 git 操作次数」，比看文件 mtime 准。

## 10. 常见报错 → 处置
| 报错 | 原因 | 处置 |
|---|---|---|
| `Please tell me who you are` | 缺 user.name/email | `git config --global user.email "you@example.com"` |
| `fatal: not a git repository` | 不在仓库内或 `.git` 被删 | `git rev-parse --show-toplevel` 定位；确需重建才 init |
| `error: Your local changes would be overwritten` | 目标文件有未提交改动 | 先 `git stash push -m`，操作完 `git stash pop` |
| `Filename too long` | Windows 路径限制 | 确认 `core.longpaths=true` |
| `index.lock` 存在 | 上次 git 被强杀 | 确认无 git 进程后删 `.git\index.lock` |
| `Permission denied (publickey)` | SSH 密钥未配 | 改用 HTTPS + credential.manager，或配 `ssh-keygen` 后贴公钥 |
| `fatal: refusing to merge unrelated histories` | 两边历史独立 | 确认后 `git merge --allow-unrelated-histories` |
| 提交里全是大文件 | 忽略规则没写 | 见 §6/§7，别硬删，先商量 |

## 11. 用户可直接说的话（触发语）
- 「给这个目录建个 git 仓库，忽略 bin/obj 和大文件」
- 「把这次改动提交了，说明写清楚改了什么」
- 「我刚删错了文件 / 提交错了，帮我退回去」（会先给方案，动 hard reset 前问你）
- 「看看这个月我都动了哪些 git 操作」
- 「拉一下远程，有冲突就列出来别乱改」
- 「打个标签 v1.0.0 并说明」
- 「把 cs 目录单独版本化，pck 不进 git」

## 12. 本机既有仓库（2026-12-28 已建，勿重复 init）
| 项 | 值 |
|---|---|
| 本地路径 | `D:\DoubaoMod\kaijia_hd_build\cs`（就是主工程源码目录，仓库根在此） |
| 远程 | `git@gitee.com:woshizhapinibushi/gujie-mod-src.git`（Gitee **私有**） |
| 分支 | `main`，已 `-u` 绑定 origin |
| 首个提交 | `169b64b`「chore: 蛊界模组 C# 源码初始快照」，2760 文件 / 3.7 MB |
| 提交身份 | `user.name=我是扎啤`（全局）、`user.email=3029190538@qq.com`（Gitee 提交邮箱） |
| 认证 | SSH ed25519：`C:\Users\15821\.ssh\id_ed25519`，公钥标题 `WOSHISHUI-PC`，已在 Gitee SSH 公钥页加好 |
| 忽略规则 | `bin/ obj/ *.bak* _bak/ *.tmp *.log` 等；`*.uid` **故意不忽略**（Godot 资源引用要用） |

日常就这么用：
```powershell
cd D:\DoubaoMod\kaijia_hd_build\cs
git status --short        # 改了啥
git add -A; git commit -m "fix: 说明"
git push                  # 已绑定，无需再写 origin main
```
回退到这一版：`git reset --hard 169b64b`（危险，先确认没有想要保留的未提交改动）。
SSH 自检：`ssh -T git@gitee.com` 应回 `Hi woshushuianhun666(@woshizhapinibushi)!`。

### 12.2 仓库二：工程文本层（2026-12-28 建，**只有本地，远程待建**）
| 项 | 值 |
|---|---|
| 本地路径 | `D:\DoubaoMod\kaijia_hd_build`（仓库根在工程根，`cs/` 被 ignore，两个仓互不嵌套） |
| 收录 | `ExampleMod.csproj`、`mod_manifest.json`、`nuget.config`、`tools/`（171 个 py/ps1 脚本）、`DaoHenIcons/`、`StarBoard/` |
| 首个提交 | `afe3dff`「chore: 蛊界工程文本层初始快照」，238 文件 / 4.64 MB（.git 4.3 MB） |
| 排除 | `cs/`（仓库一）、`KaijiaAssets/`（76.8 MB 图音素材，暂不进 git）、`bin/ obj/ build/ out_r*/ libs/ NuGet/ .nugetcache/`、`*.pck *.bak* *.log` 与几份构建日志 txt |
| 远程 | **未建**：Gitee 第二个私有仓还没创建（2026-12-28 桌面接管超时两次），拿到地址后 `git remote add origin <ssh>` + `git push -u origin main` |

注意：在 `kaijia_hd_build` 根跑 `git status` 得到的是**仓库二**，要看源码仓必须 `cd cs`。一键脚本默认 `-Repo` 指向 `cs`，操作仓库二时显式传 `-Repo 'D:\DoubaoMod\kaijia_hd_build'`。
把 `KaijiaAssets` 纳入版本管理需要 LFS（136 个 wav + 168 png + 136 webp），属于要单独商量的事。


## 13. 一键脚本（本技能自带，优先用它）
位置：`...\agent_mode\workspace\.user_skills\git-workflow\scripts\提交推送.ps1`

```powershell
# 只读体检：分支 / HEAD / 远程 / 改动 / 最近 3 次提交 / 本地与远端 sha 是否一致
pwsh -File "C:\Users\15821\AppData\Local\DoubaoWork\User Data\Default\.doubaowork\agent_mode\workspace\.user_skills\git-workflow\scripts\提交推送.ps1" -CheckOnly

# 提交并推送（默认仓 D:\DoubaoMod\kaijia_hd_build\cs）
& "...\提交推送.ps1" -Message "fix: 说明改了什么"

# 只提交不推
& "...\提交推送.ps1" -Message "wip: 临时快照" -NoPush

# 换仓
& "...\提交推送.ps1" -Repo 'D:\别的目录' -Message "chore: 说明"
```

脚本内建安全边界：不碰 `reset --hard` / `clean -fdx` / `push --force`；无改动直接退出；没给 `-Message` 只列改动不提交；推送后回读 `ls-remote` 与本地 sha 比对，不一致会显式告警。
用户说「提交一下」「推上去」「看一眼仓库状态」，直接跑这个脚本，不要临时手搓一串命令。

**云主机（Linux，无 pwsh）用同目录的 `提交推送.sh`**，参数一一对应：
```bash
bash ~/.doubao/agent_mode/workspace/.user_skills/git-workflow/scripts/提交推送.sh --check
bash .../提交推送.sh -m "fix: 说明"                 # 提交并推
bash .../提交推送.sh -m "wip: 快照" --no-push        # 只提交
bash .../提交推送.sh -r /path/to/repo -m "chore: 说明"
```
已在本机临时仓实测：`--check` 正常、`-m` 提交成功、缺 `-m` 时被拦（exit 2）。

**两个脚本都内建分支推导**（2026-12-28 实测踩到）：本机暂存仓常是本地分支 `master` 跟踪远端 `main`，裸 `git push` 会报 `fatal: The upstream branch of your current branch does not match the name of your current branch`。脚本现在先读 `@{u}` 取远端分支名，再发 `git push origin HEAD:<远端分支>`；无上游时才 `push -u origin HEAD`。手动推同样写法：`git push origin HEAD:main`。

**GitHub 的 HTTPS 推送会偶发 502 / 长时间无输出**（同一条 `ls-remote` 重试第三次就能通）：脚本报推送失败时先原样重跑一次，别急着改配置；本机 `git` 不在 PATH 里（`(Get-Command git).Source` 报 not recognized），走 `Start-Process` 时必须写全路径 `C:\Program Files\Git\cmd\git.exe`。

## 14. GitHub 上传（2026-12-28 全流程实测，含两个真坑）

### 14.1 已有仓库（勿重复建）
| 项 | 值 |
|---|---|
| 仓库 | https://github.com/woshushuianhun666/GuWheelMod（**public**） |
| 本地暂存仓 | `D:\DoubaoMod\06_github\GuWheelMod`（不是主工程树，是专为上传准备的瘦身副本） |
| remote | `https://github.com/woshushuianhun666/GuWheelMod.git`，分支 `main` |
| 首个提交 | `3418a44`「蛊界模组 GuWheelMod：首次上传 C# 源码（483 个 .cs + 工程文件 + 清单）」，487 文件 / 8,680,844 B |
| 远端实测 | 树 500 条目 = 487 文件 + 13 目录，`cs/` 下 483 个 `.cs` |
| 凭据 | Git Credential Manager（`credential.helper=manager`），授权一次后缓存在 Windows 凭据库 |
| Release | `v0.1.0`：`GuWheelMod.pck` 975,379,168 B（上传耗时 305.97 s）、`GuWheelMod.dll` 5,227,520 B、`GuWheelMod.json` 642 B |

仓库内容边界：**只放源码与工程文件**（`cs/`、`*.csproj`、`mod_manifest.json`、`README.md`、`.gitignore`）。
`GuWheelMod.pck`（975 MB）、`GuWheelMod.dll`、`Voice/`、`godot/`、`libs/`、`build/`、`.godot/` 一律不进仓库，pck/dll 走 **Release 附件**（用户 2026-12-28 定 A 方案）。

### 14.2 坑一：github.com 域名解析被墙，git 报连不上
本机 DNS 把 `github.com` 解析到 `20.205.243.166`，该 IP 的 443 **TCP 直接超时**；`140.82.112.3 / 140.82.113.3 / 20.27.177.113` 都通。表现是：
```
fatal: unable to access 'https://github.com/...': Failed to connect to github.com:443 after 21142 ms
```
但 `api.github.com`、`uploads.github.com`、`ssh.github.com:443` 都正常 —— 所以「MCP 能用、git 不能用」不是凭据问题，是域名落到了坏 IP。

处置（已在本机落地，需管理员）：往 `C:\Windows\System32\drivers\etc\hosts` 加一行，再刷 DNS：
```powershell
$cmd = "Add-Content -LiteralPath 'C:\Windows\System32\drivers\etc\hosts' -Value '140.82.112.3 github.com' -Encoding ASCII; ipconfig /flushdns | Out-Null"
Start-Process -FilePath 'powershell.exe' -Verb RunAs -ArgumentList '-NoProfile','-WindowStyle','Hidden','-Command',$cmd -Wait
```
验证：`Test-NetConnection github.com -Port 443 -InformationLevel Quiet` → `True`；`Resolve-DnsName github.com -Type A` → `140.82.112.3`。
不要用 `http.sslVerify=false` +「远程地址写 IP」这种绕法，会把证书校验关掉；hosts + SNI 正常才是干净解。

### 14.3 坑二：GCM 弹窗授权（一次就够）
`git push` 首次会弹「Connect to GitHub」→ 浏览器授权页点 `Authorize git-credential-manager`；成功后凭据进 Windows 凭据库，**后续 push 不再弹窗**。
- 无 TTY 的 `git-credential-manager github login --no-ui` 会 `fatal: Cannot prompt because user interactivity has been disabled`，别试。
- 重试多次会叠出多份 `git.exe` + `git-credential-manager.exe` 在等授权。清理：`Get-Process git,git-credential-manager | Stop-Process -Force`，再**只跑一条** push（`Start-Process git -ArgumentList 'push','-u','origin','HEAD:main' -WorkingDirectory <仓> -RedirectStandardError <日志>`）。
- 判断 push 成功看日志出现 `* [new branch]      HEAD -> main`，别只看进程退出。

### 14.4 走 API 需要一个令牌：从凭据库直接取
已经有 GCM 授权后，不必再要 PAT，直接问凭据库要（返回的 password 就是 token，本机实测 40 字符）：
```powershell
$cred = ("protocol=https`nhost=github.com`n`n" | git credential fill) 2>$null
$tok  = ($cred | Where-Object { $_ -like 'password=*' }) -replace '^password=',''
```
拿到后即可走 REST（建 Release、查树、传附件），头是 `Authorization: token $tok`。

### 14.5 Release 大附件上传（100 MB 单文件上限的唯一解）
- 仓库里单文件硬上限 **100 MB**；Release 资产上限 **2 GB**，所以 pck 走 Release。
- 建 Release：`POST https://api.github.com/repos/{owner}/{repo}/releases`，body `{tag_name,name,body,draft,prerelease}`，返回体的 `upload_url` 是模板。
- 传附件：`POST https://uploads.github.com/repos/{owner}/{repo}/releases/{id}/assets?name=<文件名>`，`Content-Type: application/octet-stream`，二进制直接 `curl --data-binary @文件`。实测 975 MB 用 306 s 传完，返回 201。
- 可读证据：`GET /repos/{owner}/{repo}/releases/{id}` 里 `assets[].size/state`，`state` 必须 `uploaded` 且 `size` 与本地字节数逐字节相等。
- 一键脚本：`scripts\发版上传附件.ps1`（见 §13）。

### 14.6 回滚 / 版本留痕怎么用（用户要的核心用途）
| 想做的事 | 做法 |
|---|---|
| 记住某一版能跑 | 打 tag + 建 Release：`git tag -a v0.1.0 -m "说明"; git push origin v0.1.0`，再挂 pck/dll 附件 |
| 看某版改了什么 | `git log --oneline v0.1.0..HEAD`、`git diff v0.1.0 HEAD -- cs/` |
| 单文件回到某版 | `git checkout v0.1.0 -- cs/xxx.cs`（安全，只覆盖该文件） |
| 整体退回某版 | 优先 `git revert`（留反向提交）；`git reset --hard v0.1.0` 属红线，须用户明确同意且先 stash/快照 |
| 找回被覆盖的提交 | `git reflog` → `git cherry-pick <sha>` |
| 旧运行包还能下 | Release 资产不会因新提交消失，按 tag 分别挂 pck/dll，玩家可回退旧版 |

每次要「给这一版留个档」，顺序固定：先 `git status` 干净 → `git add` 具体路径 → commit（中文 `类型: 说明`）→ `git push` → 打 tag → 建 Release 挂附件 → 回读 assets 的 size/state 贴给用户。

### 14.7 dll 体积忽大忽小 ≠ 构建坏了（2026-12-28 实测，勿再当事故查）
GuWheelMod 的 dll 在两档之间跳：**5.2 MB 一档**、**44.9~45.2 MB 一档**（历史备份 `GuWheelMod.dll.bak_R1129_*` 45,235,200 B / `bak_R1085c_装前` 44,904,448 B）。差出来的 ~40 MB 就是「把运行时程序集内嵌进模组」那一步（任务 #8）的体积；改成不内嵌、依赖外部 RitsuLib 之后，dll 自然回落到 5.2 MB。**体积回落不是构建失败**。

判「这一版到底能不能用」按下面三条查，别按文件大小猜：
1. `[Reflection.AssemblyName]::GetAssemblyName($f)` 比对程序集标识，两档都是 `GuWheelMod, Version=1.0.0.0, Culture=neutral, PublicKeyToken=null` → 是同一个模组，不是误装。
2. 看 `%APPDATA%\SlayTheSpire2\logs\godot.log` 里本组诊断：出现 `[INFO] GuWheelMod [诊断] 本组装载清单: <几百条 Patch 名>` 且随后 `Loaded Mods: 850`（数字随环境变），说明这版 dll 真被游戏加载并打了补丁 → 它才是现役可用构建。
3. 文件时间线：新 dll 的 `LastWriteTime` 晚于日志启动时间，才算「日志验证的是这一版」。

结论口径：Release 里挂的那一版与装机现役 dll 字节一致就**不要替换成旧的内嵌版**——拿 44.9 MB 盖回去等于回退到带内嵌的旧构建。要判断某档是否该留，只写「内嵌/不内嵌，程序集标识相同，日志已加载」这种可复算说法，不写「疑似损坏」。

## 15. 本技能的维护规则
- 改本技能（含脚本）后**两端同步**，共 6 个文件：`SKILL.md`、`提示词速查.md`、`scripts` 下 `提交推送.ps1/.sh` 与 `发版上传附件.ps1/.sh`（Windows 用 .ps1，Linux 用 .sh）。本机在 `C:\Users\15821\AppData\Local\DoubaoWork\User Data\Default\.doubaowork\agent_mode\workspace\.user_skills\git-workflow\`，云主机在 `/home/user/.doubao/agent_mode/workspace/.user_skills/git-workflow/`，同步后比对字节数一致。
- 只写「已核实」的环境事实（版本号、路径、远程地址），不确定的标 `待核实`，不写猜的。
- 新增坑与处置请回流到 §8 / §10，不要只留在对话里。

