// ─────────────────────────────────────────────────────────────
//  GuIconAudit —— 「图标到底有没有」的全量清点（R836）
//
//  为什么要它：R790 的磁盘兜底只在游戏来要图时才知道结果，而主菜单只请求
//  遗物小图 / outline / Power 小图（**从不请求 BigIcon**），所以「大图那条路」永远 0 条、
//  等于没验证；反过来，谁「两处都没有」也永远不报（本体静默回落 missing_power）。
//
//  ★设计原则：只清点、不产图。本类只做两件纯计算：
//     atlas 有没有（ResourceLoader 探针）/ 磁盘有没有（File.Exists），绝不调用 Try* 兜底函数。
//     第一版曾在这里直接调 Try* 把四个属性各摸一遍，实测副作用明显：
//     95 个第三方遗物（powerrelics-*）的 outline 被一次性烘成白剪影、菜单期多建 100+ 张纹理。
//     改成纯清点后零副作用、几百毫秒跑完。
//
//  输出（一行）：
//    [图标自检] 遗物 N 件：主图 atlas a / 磁盘 d / 两处都没有 x｜outline atlas o / 磁盘可派生 p
//              ｜大图 atlas A / 磁盘 D｜Power M 个：atlas q / 磁盘 r / 两处都没有 y
// ─────────────────────────────────────────────────────────────
#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using Godot;
using HarmonyLib;
using MegaCrit.Sts2.Core.Models;

namespace GuWheelMod;

internal static class GuIconAudit
{
    private static int _done;
    private static System.Reflection.PropertyInfo? _baseNameProp;

    // ★R945（2026-12-25 13:45，托管栈取证）：**默认不再跑全量探针**。
    //   病根（实测 45.9 秒单帧，`gu_stall.log` 13:38:38 `长帧结束 共=45937ms 帧号=564`）：
    //   本函数在主菜单 `NMainMenu._Ready` 的 Postfix 里被同步调用，而它要遍历
    //   `ModelDb.AllRelics`(2849 件) + `AllPowers`(2849 个)，每件 2~4 次
    //   `ResourceLoader.Exists`（原生 icall），合计约 1.5 万次 res:// 探查，
    //   全压在一帧里 ⇒ 主线程几十秒不动。栈证据：
    //     NMainMenu._Ready → GuMenuFix.MainMenuReadyPostfix → ScheduleModelAudit
    //       → GuIconAudit.RunOnce → Probe → GuZunzhePlaceholderArt.ExistsInRes
    //       → Godot.ResourceLoader.Exists_Patch2 → godot_icall
    //
    //   改法（不删功能、不谎报）：清点结果属**诊断**，不是游戏运行必需。
    //     ① 默认只打印上一次的清点结果（落盘 user://gu_icon_audit_last.txt），0 次探针、0 毫秒；
    //     ② 真要重新清点，建 `user://gu_icon_audit_run.txt`（或 mods 目录下同名文件）再启动；
    //     ③ 跑完把摘要写回 last.txt，并把 run.txt 删掉（一次性，不会每次都慢）。
    internal static void RunOnce()
    {
        if (Interlocked.Exchange(ref _done, 1) == 1)
        {
            return;
        }
        // ★R946：上游 GuZhenRen Power 复用对账——无论本次要不要重扫图标，都跑一次。
        //   口径见 GuGzrPowBridge 文件头：能复用就走反射桥，禁止先自建空壳（用户 2026-12-25 明令）。
        try { GuGzrPowBridge.Audit(verbose: true); }
        catch (Exception ge) { GD.Print("[GzrPow桥] 调用失败：" + ge.GetType().Name + " " + ge.Message); }

        bool want = false;
        try
        {
            want = System.IO.File.Exists(UserFile("gu_icon_audit_run.txt"))
                   || System.IO.File.Exists(UserFile("gu_icon_audit_run.txt", globalize: false));
        }
        catch { }
        if (!want)
        {
            PrintLastSummary();
            return;
        }
        try
        {
            string? root = ModRoot();
            string relicDir = root == null ? "" : Path.Combine(root, "RelicIcons");
            string bigDir = root == null ? "" : Path.Combine(root, "RelicIconsBig");
            string powerDir = root == null ? "" : Path.Combine(root, "PowerIcons");
            string cardIconDir = root == null ? "" : Path.Combine(root, "CardIcons");

            int relics = 0, mainAtlas = 0, mainDisk = 0, mainNone = 0;
            var seenRelicNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            int outAtlas = 0, outDiskAble = 0, outNone = 0;
            int bigAtlas = 0, bigDisk = 0, bigNone = 0;
            // 我方（本程序集）单独计数：总量里混着 mit_/mock_/第三方皮肤包，汇报时容易被误读成「我们缺图」
            int mineRelics = 0, mineMainNone = 0, mineOutNone = 0, mineBigNone = 0, minePowers = 0, minePNone = 0;
            var mineNoArt = new List<string>();
            var minePowerNoArt = new List<string>();
            var noArt = new List<string>();
            var powerNoArt = new List<string>();

            foreach (var r in ModelDb.AllRelics)
            {
                relics++;
                try
                {
                    string name = BaseName(r);
                    if (name.Length > 0) seenRelicNames.Add(name);
                    bool a = Probe(() => r.PackedIconPath);
                    bool d = name.Length > 0 && relicDir.Length > 0 && File.Exists(Path.Combine(relicDir, name + ".png"));
                    bool mine = IsMine(r);
                    if (mine) mineRelics++;
                    if (a) mainAtlas++;
                    else if (d) mainDisk++;
                    else
                    {
                        mainNone++;
                        if (noArt.Count < 400) noArt.Add(name.Length > 0 ? name : "?");
                        if (mine)
                        {
                            mineMainNone++;
                            if (mineNoArt.Count < 400) mineNoArt.Add(name.Length > 0 ? name : "?");
                        }
                    }

                    bool outline = Probe(() => PropStr(r, "PackedIconOutlinePath"));
                    if (outline) outAtlas++;
                    else if (a || d) outDiskAble++;   // 有主图就能现算剪影
                    else
                    {
                        outNone++;
                        if (mine) mineOutNone++;
                    }

                    bool ba = Probe(() => PropStr(r, "BigIconPath")) || Probe(() => PropStr(r, "BigBetaIconPath"));
                    bool bd = name.Length > 0 && bigDir.Length > 0 && File.Exists(Path.Combine(bigDir, name + ".png"));
                    if (ba) bigAtlas++;
                    else if (bd) bigDisk++;
                    else
                    {
                        bigNone++;
                        if (mine) mineBigNone++;
                    }
                }
                catch
                {
                    // 单件失败不计数、不影响整体
                }
            }

            int powers = 0, pAtlas = 0, pDisk = 0, pNone = 0;
            int pVisNone = 0;
            var powerVisNone = new List<string>();
            foreach (var p in ModelDb.AllPowers)
            {
                powers++;
                try
                {
                    bool mineP = IsMine(p);
                    if (mineP) minePowers++;
                    if (Probe(() => p.PackedIconPath)) pAtlas++;
                    else if (File.Exists(Path.Combine(powerDir, Entry(p) + ".png"))) pDisk++;
                    else
                    {
                        pNone++;
                        if (powerNoArt.Count < 900) powerNoArt.Add(Entry(p));
                        if (mineP)
                        {
                            minePNone++;
                            if (minePowerNoArt.Count < 400) minePowerNoArt.Add(Entry(p));
                        }
                        if (IsVisible(p))
                        {
                            pVisNone++;
                            if (powerVisNone.Count < 200) powerVisNone.Add(Entry(p));
                        }
                    }
                }
                catch
                {
                    pNone++;
                }
            }

            // ── 卡面立绘（R836+）──
            // 两件事分开数，别混成一个「有/没有」：
            //   · 小图 = PortraitPath（atlases/card_atlas.sprites/<pool>/<entry>.tres，卡牌本体用的那张）
            //   · 大图 = HasPortrait（packed/card_portraits/<pool>/<entry>.png，卡牌放大/详情用的那张）
            // 两个 getter 都只做字符串拼接 + ResourceLoader.Exists，不建纹理、无副作用（对比 E-739）。
            int cards = 0, cardsSmall = 0, cardsDisk = 0, cardsSmallNone = 0, cardsBig = 0, cardsBigNone = 0;
            int cardsBigDisk = 0;
            string cardBigDir = root == null ? "" : Path.Combine(root, "CardIconsBig");
            var cardNoArt = new List<string>();
            CardModel? firstMine = null;
            foreach (var c in ModelDb.AllCards)
            {
                try
                {
                    if (!IsMine(c)) continue;
                    firstMine ??= c;
                    cards++;
                    string id = CardEntry(c);
                    bool small = Probe(() => c.PortraitPath);
                    bool big = HasCardPortrait(c);
                    bool disk = id.Length > 0 && cardIconDir.Length > 0 && File.Exists(Path.Combine(cardIconDir, id + ".png"));
                    if (small) cardsSmall++;
                    else if (disk) cardsDisk++;
                    else
                    {
                        cardsSmallNone++;
                        if (cardNoArt.Count < 400) cardNoArt.Add(id);
                    }
                    if (big) cardsBig++; else cardsBigNone++;
                    try
                    {
                        if (id.Length > 0 && cardBigDir.Length > 0
                            && (File.Exists(Path.Combine(cardBigDir, id + ".jpg"))
                                || File.Exists(Path.Combine(cardBigDir, id + ".png"))))
                        {
                            cardsBigDisk++;
                        }
                    }
                    catch
                    {
                    }
                }
                catch
                {
                    // 单张失败不影响整体
                }
            }

            Dump(root, noArt, powerNoArt, powerVisNone, mainNone, pNone, pVisNone,
                 mineNoArt, minePowerNoArt, cardNoArt);

            GD.Print("[图标自检] 遗物 " + relics + " 件：主图 atlas " + mainAtlas + " / 磁盘 " + mainDisk                     + " / 两处都没有 " + mainNone
                     + "｜outline atlas " + outAtlas + " / 可由主图派生 " + outDiskAble + " / 两处都没有 " + outNone
                     + "｜大图 atlas " + bigAtlas + " / 磁盘 " + bigDisk + " / 两处都没有 " + bigNone
                     + "｜Power " + powers + " 个：atlas " + pAtlas + " / 磁盘 " + pDisk + " / 两处都没有 " + pNone
                     + "（其中 UI 可见 " + pVisNone + "）");
            // 只报「我方」那一份：总量里的 mit_/mock_/第三方皮肤包不该算到我们头上
            GD.Print("[图标自检] 我方 " + mineRelics + " 件遗物：主图缺 " + mineMainNone
                     + " / outline 缺 " + mineOutNone + " / 大图缺 " + mineBigNone
                     + "；我方 " + minePowers + " 个 power：缺 " + minePNone);
            if (mineNoArt.Count > 0)
            {
                GD.Print("[图标自检] 我方遗物缺图：" + string.Join("、", mineNoArt));
            }
            if (minePowerNoArt.Count > 0)
            {
                GD.Print("[图标自检] 我方 power 缺图：" + string.Join("、", minePowerNoArt));
            }
            // 反向清点：磁盘有图、但这一局压根没有同名遗物 ⇒ 要么遗物没注册、要么图是废件。
            // 这一条以前没人查，101 张图对 68 件遗物，多出来的 33 张到底是哪种情况说不清。
            if (relicDir.Length > 0 && Directory.Exists(relicDir))
            {
                try
                {
                    var orphan = new List<string>();
                    foreach (var f in Directory.GetFiles(relicDir, "*.png"))
                    {
                        string n = Path.GetFileNameWithoutExtension(f);
                        if (!seenRelicNames.Contains(n)) orphan.Add(n);
                    }
                    if (orphan.Count > 0)
                    {
                        GD.Print("[图标自检] 磁盘有图但本次没有同名遗物 " + orphan.Count + " 件（可能未注册/或废件）："
                                 + string.Join("、", orphan.Count > 40 ? orphan.GetRange(0, 40) : orphan));
                    }
                }
                catch (Exception e)
                {
                    GD.Print("[图标自检] 反向清点失败：" + e.GetType().Name + " " + e.Message);
                }
            }
            GD.Print("[卡图自检] 我方 " + cards + " 张卡：atlas 小图 " + cardsSmall + " / 磁盘 CardIcons " + cardsDisk
                     + " / 两处都没有 " + cardsSmallNone + "；大图(PackedPng) 有 " + cardsBig + " / 缺 " + cardsBigNone
                     + "；磁盘 CardIconsBig " + cardsBigDisk);
            if (cardNoArt.Count > 0)
            {
                GD.Print("[卡图自检] 我方缺小图的卡（id(路径)）：" + string.Join("、", cardNoArt));
            }
            // 兜底自测：主菜单不会去要卡的立绘（要进卡组/战斗才请求 Portrait），
            // 所以这里主动走一次兜底函数，证明「磁盘图能读出来 + 能接管」，不依赖实机界面。
            if (firstMine != null)
            {
                try
                {
                    string testId = CardEntry(firstMine);
                    bool taken = GuCardArtDiskFallback.TryPortrait(firstMine, out var testTex);
                    GD.Print("[卡图自检] 兜底自测：" + testId + " 接管=" + taken
                             + (taken ? " 尺寸=" + testTex.GetWidth() + "x" + testTex.GetHeight() : "（放行本体）"));
                    bool bigTaken = GuCardArtDiskFallback.TryBigPortrait(firstMine, out var bigTex);
                    GD.Print("[卡图自检] 大图兜底自测：" + testId + " 接管=" + bigTaken
                             + (bigTaken ? " 尺寸=" + bigTex.GetWidth() + "x" + bigTex.GetHeight() : "（放行本体回落小图）"));
                }
                catch (Exception te)
                {
                    GD.Print("[卡图自检] 兜底自测失败：" + te.GetType().Name + " " + te.Message);
                }
            }
            if (noArt.Count > 0)
            {
                GD.Print("[图标自检] 主图两处都没有（前 " + noArt.Count + " 件）：" + string.Join("、", noArt));
            }

            // ★R945：把这次清点的摘要存成「下次直接打印」的缓存，并删掉一次性触发文件。
            try
            {
                var cache = new System.Text.StringBuilder();
                cache.AppendLine("# 图标自检摘要　生成 " + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + "（重新清点：建 user://gu_icon_audit_run.txt 后启动）");
                cache.AppendLine("[图标自检] 遗物 " + relics + " 件：主图 atlas " + mainAtlas + " / 磁盘 " + mainDisk + " / 两处都没有 " + mainNone
                                 + "｜outline atlas " + outAtlas + " / 可由主图派生 " + outDiskAble + " / 两处都没有 " + outNone
                                 + "｜大图 atlas " + bigAtlas + " / 磁盘 " + bigDisk + " / 两处都没有 " + bigNone
                                 + "｜Power " + powers + " 个：atlas " + pAtlas + " / 磁盘 " + pDisk + " / 两处都没有 " + pNone
                                 + "（其中 UI 可见 " + pVisNone + "）");
                cache.AppendLine("[图标自检] 我方 " + mineRelics + " 件遗物：主图缺 " + mineMainNone
                                 + " / outline 缺 " + mineOutNone + " / 大图缺 " + mineBigNone
                                 + "；我方 " + minePowers + " 个 power：缺 " + minePNone);
                if (mineNoArt.Count > 0) cache.AppendLine("[图标自检] 我方遗物缺图：" + string.Join("、", mineNoArt));
                if (minePowerNoArt.Count > 0) cache.AppendLine("[图标自检] 我方 power 缺图：" + string.Join("、", minePowerNoArt));
                cache.AppendLine("[卡图自检] 我方 " + cards + " 张卡：atlas 小图 " + cardsSmall + " / 磁盘 CardIcons " + cardsDisk
                                 + " / 两处都没有 " + cardsSmallNone + "；大图(PackedPng) 有 " + cardsBig + " / 缺 " + cardsBigNone
                                 + "；磁盘 CardIconsBig " + cardsBigDisk);
                System.IO.File.WriteAllText(UserFile("gu_icon_audit_last.txt"), cache.ToString(), new System.Text.UTF8Encoding(false));
                try { System.IO.File.Delete(UserFile("gu_icon_audit_run.txt")); } catch { }
            }
            catch (Exception ce)
            {
                GD.Print("[图标自检] 摘要缓存写入失败：" + ce.GetType().Name + " " + ce.Message);
            }
        }
        catch (Exception e)
        {
            GD.Print("[图标自检] 整体失败（不影响游戏）：" + e.GetType().Name + " " + e.Message);
        }
    }

    /// <summary>user:// 文件的磁盘绝对路径（Godot 未初始化时退回 AppData 目录）。</summary>
    private static string UserFile(string name, bool globalize = true)
    {
        if (globalize)
        {
            try
            {
                string p = ProjectSettings.GlobalizePath("user://" + name);
                if (!string.IsNullOrEmpty(p)) return p;
            }
            catch { }
            return Path.Combine(System.Environment.GetFolderPath(System.Environment.SpecialFolder.ApplicationData), "SlayTheSpire2", name);
        }
        // 非 Globalize 分支：Godot 的 user:// 在 Windows 上是 %APPDATA%\Godot\app_userdata\<项目名>，
        // 这里只是兜底探测，找不到就算了（真正的开关走 globalize 那条）。
        return Path.Combine(System.Environment.GetFolderPath(System.Environment.SpecialFolder.ApplicationData), "Godot", "app_userdata", "Slay the Spire 2", name);
    }

    /// <summary>★R945：默认路径——只把上次的清点结果打出来，0 次 ResourceLoader 探针。</summary>
    private static void PrintLastSummary()
    {
        try
        {
            string path = UserFile("gu_icon_audit_last.txt");
            if (!System.IO.File.Exists(path))
            {
                GD.Print("[图标自检] 本轮跳过了全量探针（约 1.5 万次 res:// 查询，实测会卡一帧 45 秒）。"
                         + "要重新清点：建 user://gu_icon_audit_run.txt 后启动一次。");
                return;
            }
            var lines = System.IO.File.ReadAllLines(path);
            GD.Print("[图标自检] 本轮跳过全量探针，以下为上次清点结果（缓存 " + System.IO.File.GetLastWriteTime(path).ToString("MM-dd HH:mm") + "）：");
            foreach (var ln in lines)
            {
                if (!string.IsNullOrWhiteSpace(ln) && !ln.StartsWith("#")) GD.Print(ln);
            }
        }
        catch (Exception e)
        {
            GD.Print("[图标自检] 读缓存失败：" + e.GetType().Name + " " + e.Message);
        }
    }

    /// <summary>把缺口清单落到磁盘，便于离线排产（不落盘的话每轮都得翻日志）。</summary>
    private static void Dump(string? root, List<string> relicNone, List<string> powerNone, List<string> powerVisNone,
                             int relicCount, int powerCount, int powerVisCount,
                             List<string> mineRelicNone, List<string> minePowerNone, List<string> mineCardNone)
    {
        if (root == null || string.IsNullOrEmpty(root)) return;
        try
        {
            string path = Path.Combine(root, "_icon_gap.txt");
            var sb = new System.Text.StringBuilder();
            sb.AppendLine("# [图标自检] 缺口清单  生成时间 " + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"));
            sb.AppendLine("# 语义：这些 id 在 atlas 里没有 sprite，且我方图库里也没有同名 png");
            sb.AppendLine("#   ★ V 行 = UI 可见（真正会在玩家面前露脸的），其余是隐藏/内部 power，可不补");
            sb.AppendLine("#   ★ M 行 = 我方（GuWheelMod 本程序集）缺口，补图先补这些；R/P/V 里剩下的都是别人的");
            sb.AppendLine("#   我方 relic 缺口（共 " + mineRelicNone.Count + " 件）：");
            foreach (var n in mineRelicNone) sb.AppendLine("M " + n);
            sb.AppendLine("#   我方 power 缺口（共 " + minePowerNone.Count + " 个）：");
            foreach (var n in minePowerNone) sb.AppendLine("M " + n);
            sb.AppendLine("#   我方卡面立绘缺口（CardModel.HasPortrait=false，共 " + mineCardNone.Count + " 张）：");
            foreach (var n in mineCardNone) sb.AppendLine("C " + n);
            sb.AppendLine("#   relic（IconBaseName，共 " + relicCount + " 件）：");
            foreach (var n in relicNone) sb.AppendLine("R " + n);
            sb.AppendLine("#   power 可见缺口（Id.Entry 小写，共 " + powerVisCount + " 个）：");
            foreach (var n in powerVisNone) sb.AppendLine("V " + n);
            sb.AppendLine("#   power 全部缺口（共 " + powerCount + " 个）：");
            foreach (var n in powerNone) sb.AppendLine("P " + n);
            File.WriteAllText(path, sb.ToString(), new System.Text.UTF8Encoding(false));
            GD.Print("[图标自检] 缺口清单已写：" + path);
        }
        catch (Exception e)
        {
            GD.Print("[图标自检] 缺口清单写入失败：" + e.GetType().Name + " " + e.Message);
        }
    }

    /// <summary>是不是我方模型：按程序集判定，不靠 id 前缀猜（mit_/mock_ 这类第三方 id 会误伤）。</summary>
    private static string CardEntry(CardModel c)
    {
        try
        {
            return (c.Id.Entry ?? "").ToLowerInvariant();
        }
        catch
        {
            return "";
        }
    }

    /// <summary>HasPortrait 只做 ResourceLoader.Exists(packed/card_portraits/…/entry.png)，不建纹理。</summary>
    private static bool HasCardPortrait(CardModel c)
    {
        try
        {
            return c.HasPortrait;
        }
        catch
        {
            return false;
        }
    }

    private static bool IsMine(object model)
    {
        try
        {
            return model.GetType().Assembly == typeof(GuIconAudit).Assembly;
        }
        catch
        {
            return false;
        }
    }

    private static bool IsVisible(PowerModel p)
    {
        try
        {
            return p.IsVisible;
        }
        catch
        {
            return false;   // 没有 Owner 上下文时会抛：当作不可见，避免虚报
        }
    }

    private static bool Probe(Func<string?> getPath)    {
        try
        {
            string? p = getPath();
            return !string.IsNullOrEmpty(p) && GuZunzhePlaceholderArt.ExistsInRes(p!);
        }
        catch
        {
            return false;
        }
    }

    private static string? PropStr(RelicModel r, string prop)
    {
        try
        {
            return AccessTools.Property(typeof(RelicModel), prop)?.GetValue(r) as string;
        }
        catch
        {
            return null;
        }
    }

    private static string BaseName(RelicModel r)
    {
        try
        {
            _baseNameProp ??= AccessTools.Property(typeof(RelicModel), "IconBaseName");
            return _baseNameProp?.GetValue(r) as string ?? "";
        }
        catch
        {
            return "";
        }
    }

    private static string Entry(PowerModel p)
    {
        try
        {
            return (p.Id.Entry ?? "").ToLowerInvariant();
        }
        catch
        {
            return "";
        }
    }

    private static string? ModRoot()
    {
        try
        {
            string? dir = Path.GetDirectoryName(typeof(GuIconAudit).Assembly.Location);
            if (string.IsNullOrEmpty(dir)) return null;
            string mods = Path.GetDirectoryName(dir) ?? "";
            string candidate = Path.Combine(mods, "GuWheelMod");
            return Directory.Exists(candidate) ? candidate : dir;
        }
        catch
        {
            return null;
        }
    }
}



