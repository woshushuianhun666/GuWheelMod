# GuWheelMod · 蛊界（《杀戮尖塔2》自定义模组）

《杀戮尖塔2》的蛊真人题材大型自定义模组。包含尊者角色与皮肤、蛊虫卡牌体系、蛊界图站/控制台、进阶 1~30 阶机制、卡包与流派筛选、本命蛊自选、AI 队友等模块。

- 游戏：Slay the Spire 2（Godot 4 + C#，依赖 RitsuLib）
- ModId：`GuWheelMod`
- 运行环境：`…\Slay the Spire 2\mods\GuWheelMod\`（`GuWheelMod.dll` + `GuWheelMod.pck` + `GuWheelMod.json`）
- 当前版本：见 `mod_manifest.json`

## 仓库内容

| 路径 | 说明 |
|---|---|
| `cs/` | 全部 C# 源码（模组逻辑、Harmony 补丁、UI、卡牌与 Power 实现） |
| `GuWheelMod.csproj` | 工程文件（.NET 8 / Godot 4 C#） |
| `mod_manifest.json` | 模组清单（id、版本、依赖） |

> 美术资源、语音、`.pck`（约 975 MB）与编译产物不在本仓库：单个文件超过 GitHub 100 MB 硬上限。发布用它走 Steam 创意工坊或 GitHub Release 附件。

## 编译

需要 .NET SDK 8 与 Godot 4 的 C# 工程环境：

```powershell
dotnet build GuWheelMod.csproj -c Release
```

产物 `GuWheelMod.dll` 覆盖到游戏的 `mods\GuWheelMod\` 下即可（游戏运行中会锁文件，需先退出游戏）。

## 许可与声明

- 本模组为同人创作，蛊真人原作版权归原作者所有；《杀戮尖塔2》版权归 Mega Crit。
- 仓库内代码仅供学习交流，不含任何受版权保护的游戏本体文件或商业字体。
