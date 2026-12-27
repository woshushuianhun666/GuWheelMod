// R645（2026-12-21）仙窍 · 福地美术入游戏 + 火堆（休息处）背景轮换 · 立绘叠加扩展。
//
// 用户口径（本轮累计原话）：
//   「仙窍福地UI中的文件图片都可以是休息处的轮换背景，
//     我们尊者的所有皮肤资源还有我们模组的所有怪物皮肤资源都可以加入到这个休息背景轮换」
//   「这个（蓝黑漩涡星海图）也加入休息处的轮换背景，不要和星宿模组的一模一样」
//   「糊了就优化」「都做」
//
// ★为什么不改 ActModel.RestSiteBackgroundPath：
//   本体 NRestSiteRoom._Ready（反编译件 src/Core/Nodes/Rooms/NRestSiteRoom.cs:321-324）走的是
//       Control control = _runState.Act.CreateRestSiteBackground();
//       BgContainer.AddChildSafely(control); BgContainer.MoveChildSafely(control, 0);
//       _restSiteLighting = control.GetNode<Control>("%RestSiteLighting");
//   最后一行是**硬取唯一名节点**，替掉返回的 Control 而没有 RestSiteLighting 就会在这里抛异常
//   （这就是日志里那串 "Cannot get class ''" 的同源地带）。所以本文件不接管创建器，
//   只在 _Ready **之后**把图塞进 BgContainer 第 0 层、把原幕背景 control 置不可见。
//
// ★「糊了就优化」怎么落实的（R645）：
//   尊者帧与怪物立绘原本是 512×768 / 305×1007 的小图，铺满 1080p 会糊。所以不再拉伸铺满，
//   改成两层：仙窍场景图铺满打底 + 立绘按原始比例居中叠加（KeepAspectCentered，全程只缩不放）；
//   立绘源图在入包前已做「透明空白裁剪 + Lanczos 最高 2.2 倍重采样」，短边提到 700+ 像素。
#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using Godot;
using HarmonyLib;

namespace GuZhenRenWujiGuzhenrenChar;

/// <summary>休息处背景池条目：Bg 铺满层（可空），Overlay 立绘层（可空）。</summary>
internal sealed class GuRestBackdropEntry
{
    internal string? Bg;
    internal string? Overlay;
    internal string Tag = "";

    /// <summary>
    /// ★R746：Bg 用「完整居中显示」而不是「等比铺满裁切」。
    ///   竖图海报（如 zun_sel_* 773×1024）铺满会把上下裁掉大半，超宽卷轴（shuimo 2660×886）
    ///   铺满会把左右裁掉大半 —— 这两种要整张居中显示，两侧/上下用黑底补齐。
    /// </summary>
    internal bool Fit;

    /// <summary>
    /// ★R746：白底设定图/三视图。图片本身不透明、四角接近纯白，铺满或居中都会把整屏刷成刺眼的白。
    ///   这类缩成 72% 的「挂轴」放在黑底上，像墙上挂着的展品，观感才成立。
    /// </summary>
    internal bool Shrink;
}

/// <summary>休息处背景池：场景图铺满 + 尊者/怪物立绘叠加，抽到哪张只由轮换序号决定。</summary>
internal static class GuRestBackdrop
{
    /// <summary>素材目录（pck 内路径）。</summary>
    internal const string PoolDir = "res://images/xianqiao";

    // ★R758：磁盘图的路径前缀。池里 res:// 走 GD.Load，file: 走 Image.LoadFromFile。
    //   皮肤库（mods\SkinSwitcher\data\skins\*）不在 pck 里，只能读盘。
    internal const string FileScheme = "file:";

    /// <summary>
    /// 场景图清单。目录扫描在 pck 里偶尔拿不到 .import 之外的条目，所以清单是主路、扫描只用来补漏。
    /// 新增美术：把图丢进 godot/images/xianqiao/，重新导 ctex 后在这里补个名字（或让扫描兜到）。
    /// <para>★R648 起本清单同时作为「场景背景切换器」（GuRoomBackdrop）的图池，单一真值，别另抄一份。</para>
    /// </summary>
    internal static readonly string[] SceneNames =
    {
        "shenqiao-core.png",      // 仙窍本体：星云漩涡 + 山水城邦 + 金色光柱
        "wuyu-jiutian.png",       // 九天五域 · 敞开虚空
        "wuyu-jiutian-vault.png", // 九天五域 · 球壳
        "rest_vortex.png",        // 用户新给的蓝黑漩涡星海（与星宿模组那张不同）
        "aperture.png",           // 仙窍法阵（冷蓝紫）
        "aperture-violet.png",
        "aperture-blue.png",
        "aperture-cyan.png",
        "aperture-green.png",
        "aperture-yellow.png",
        "aperture-orange.png",
        "aperture-red.png",
        "refine.png",             // 炼化面板：双层反向旋涡
        "interior.png",           // 窍内（空）
        "interior-refining.png",  // 窍内炼化
        "fated.png",              // 宿命星网
        "garment.png",            // 衣装
        // ★R673：仙窍福地 UI「定尺 18 张」里剩下的两张 + 篝火本图，之前只靠目录扫描兜底，现改为显式登记。
        "leg.png",                // 地脉支脚（18 张之一）
        "merchant-atlas.png",     // 商人图集（18 张之一）
        "campfire_01.png",        // 篝火本图（自带火堆，比纯场景更像休息处）
    };

    /// <summary>
    /// 立绘清单：9 位尊者的待机帧 + 7 张本模组怪物立绘。
    /// 这些图是从 ZunzheFrames_dao_a.pck（尊者）与 GuZhenRen.pck（怪物）里把 ctex 解出来的，
    /// 落在本模组自己的 images/xianqiao/ 下，**不再跨包读别人的 res://**（跨包路径会被后挂载的包覆盖）。
    /// </summary>
    private static readonly string[] StandeeNames =
    {
        "char_tsc_3670.png",
        "char_xwh_3826.png",
        "char_tj_4007.png",
        "char_yh_3823.png",
        "char_bqf_4753.png",
        "char_sqq_4284.png",
        "char_lyjs_4686.png",
        "char_tx_4200.png",
        "char_dpk_4525.png",
        "monster_LongGong.png",
        "monster_LongGongPlaceholder.png",
        "monster_LongMen.png",
        "monster_LongQi.png",
        "monster_LongQiComposite.png",
        "monster_QiQiang.png",
        "monster_YouLongQiQiang.png",
    };

    /// <summary>轮换游标：每次进休息处 +1，保证连续两次不重样。</summary>
    private static int _cursor = -1;

    // ★R673：洗牌队列。顺序轮转的问题很实在——一局只进三四次火堆，
    //   _cursor 每次启动都从 -1 开始，玩家永远只看得到池子头几格，274 格里其余 269 格永远露不出来。
    //   改成「开局把下标洗一遍，按洗好的序走；走完一轮再洗」，一次运行内不重复、每次启动不一样。
    private static readonly Random _rng = new();
    private static int[]? _order;
    private static int _pos = -1;

    // ★R758：分层洗牌序。池里 793 格是皮肤库立绘、284 格是场景类，
    //   混在一个序里 73% 的休息处会出人物立绘。拆两条独立序，按场景/皮肤交替取。
    private static int[]? _orderScene;
    private static int[]? _orderSkin;
    private static int _posScene = -1;
    private static int _posSkin = -1;
    private static int _flip = -1;

    /// <summary>★R785：场景侧的「欠账」累加器，配合 bd_rest_scene_ratio 均匀铺开（见 NextEntry）。</summary>
    private static int _sceneDebt = 0;

    private static int[] Shuffled(int n)
    {
        var a = new int[n];
        for (int i = 0; i < n; i++) a[i] = i;
        for (int i = n - 1; i > 0; i--)
        {
            int j = _rng.Next(i + 1);
            (a[i], a[j]) = (a[j], a[i]);
        }
        return a;
    }

    /// <summary>
    /// ★R673：工程目录里留着的废图（源素材本身全透明，或与另一张完全同图）。
    /// 不删文件（删了会被工具链重新导出反而更乱），改在扫描时直接跳过。
    /// </summary>
    private static readonly HashSet<string> SkipFiles = new(StringComparer.OrdinalIgnoreCase)
    {
        "stand_wuji_wuji_xiuluo_kaijia.png",            // 修罗铠甲 4K 演出帧解包后是空图（1473 B）
        "banner_wuji_wuji_xiuluo_kaijia.png",           // 同上
        "banner_xiuluo_kaijia_xiuluo_kaijia_official.png", // 同上
        "stand_wuji_zun_bg_wuji.png",                   // 与 stand_wuji_zun_static_wuji.png 完全同图
    };

    private static List<GuRestBackdropEntry>? _pool;

    internal static List<GuRestBackdropEntry> Pool
    {
        get
        {
            if (_pool is not null) return _pool;

            // 场景清单 + 目录扫描补漏
            var scenes = new List<string>();
            foreach (var n in SceneNames) scenes.Add(PoolDir + "/" + n);
            // ★R650：扫描到的 stand_*.png 自动并入「立绘叠加层」，不铺满当背景。
            //   皮肤库里的立绘是竖图，铺满会被裁掉大半，叠在场景上才自然。
            var extraStandees = new List<string>();
            try
            {
                using var da = DirAccess.Open(PoolDir);
                if (da is not null)
                {
                    foreach (var f in da.GetFiles())
                    {
                        var lower = f.ToLowerInvariant();
                        if (!lower.EndsWith(".png") && !lower.EndsWith(".jpg") && !lower.EndsWith(".webp")) continue;
                        if (SkipFiles.Contains(f)) continue;
                        if (lower.StartsWith("char_") || lower.StartsWith("monster_")) continue; // 立绘单独走叠加层
                        var full = PoolDir + "/" + f;
                        // ★R673：banner_* 是「横构图皮肤」（3D 模型选人图 / 铠甲全身图等），比例 >1.2，
                        //   叠成就立绘会被裁，按横幅进场景池铺满。
                        if (lower.StartsWith("banner_"))
                        {
                            if (!scenes.Contains(full)) scenes.Add(full);
                            continue;
                        }
                        if (lower.StartsWith("stand_"))
                        {
                            // ★R651：水墨三视图是 2660×886 的横构图（宽高比 3.0），叠成立绘会糊成一条横带，
                            //   改判进场景池当横幅背景；其余立绘（竖构图）照旧叠在场景上。
                            if (lower.Contains("_shuimo_"))
                            {
                                if (!scenes.Contains(full)) scenes.Add(full);
                                continue;
                            }
                            if (!extraStandees.Contains(full)) extraStandees.Add(full);
                            continue;
                        }
                        if (!scenes.Contains(full)) scenes.Add(full);
                    }
                }
            }
            catch (Exception e)
            {
                GD.PrintErr("[仙窍·背景] 目录扫描失败（改用清单）: " + e.Message);
            }

            // 立绘名单 = 硬编码 16 张 + 扫描到的 stand_*
            var standees = new List<string>();
            foreach (var n in StandeeNames) standees.Add(PoolDir + "/" + n);
            foreach (var s in extraStandees) if (!standees.Contains(s)) standees.Add(s);

            // ★R673：合并代码生成的兜底清单（Godot 在 pck 里有时列不全目录，见 GuRestBackdropSeed.g.cs）
            foreach (var n in GuRestBackdropSeed.SeedScenes)
            {
                var full = PoolDir + "/" + n;
                if (!scenes.Contains(full)) scenes.Add(full);
            }
            foreach (var n in GuRestBackdropSeed.SeedStandees)
            {
                var full = PoolDir + "/" + n;
                if (!standees.Contains(full)) standees.Add(full);
            }

            // ★R746：第三堆——「完整居中显示」的整图海报。
            //   这批图**不透明**（自己的背景会盖住别的东西），而且宽高比要么 ≥1.2 的横图铺满会裁边、
            //   要么是 2660×886 的超宽卷轴铺满会裁掉大半。它们只当背景用，且用 KeepAspectCentered。
            //   判定是离线做的（inspect_alpha.py 量透明像素占比 + 四角 alpha），见 gen_rest_seed.py 注释。
            var fitScenes = new List<string>();
            foreach (var n in GuRestBackdropSeed.SeedFitScenes)
            {
                var full = PoolDir + "/" + n;
                if (!fitScenes.Contains(full)) fitScenes.Add(full);
            }

            // ★R746：第四类——白底设定图/三视图。缩成挂轴居中，别把整屏刷白。
            var whiteFits = new List<string>();
            foreach (var n in GuRestBackdropSeed.SeedWhiteFit)
            {
                var full = PoolDir + "/" + n;
                if (!whiteFits.Contains(full)) whiteFits.Add(full);
            }

            // ★R746 的池编排（顺序即洗牌前的顺序，洗牌后随机）：
            //   ① 每张透明立绘配一格（场景铺满 + 立绘叠加）
            //   ② 每张居中海报单独一格（不再叠立绘，避免和人物抢中心）
            //   ③ 剩下的纯场景格补满
            //   交错写法保证连续进两次火堆就能见到一张立绘。
            var list = new List<GuRestBackdropEntry>();
            int si = 0;
            int fi = 0;
            for (int i = 0; i < standees.Count; i++)
            {
                if (scenes.Count > 0)
                {
                    list.Add(new GuRestBackdropEntry { Bg = scenes[si % scenes.Count], Tag = "场景" });
                    si++;
                }
                // 立绘的底图取下一张场景，避免和上一格重复
                string bgForStandee = scenes.Count > 0 ? scenes[si % scenes.Count] : "";
                list.Add(new GuRestBackdropEntry
                {
                    Bg = string.IsNullOrEmpty(bgForStandee) ? null : bgForStandee,
                    Overlay = standees[i],
                    Tag = "立绘",
                });
            }
            for (int i = si; i < scenes.Count; i++)
                list.Add(new GuRestBackdropEntry { Bg = scenes[i], Tag = "场景" });

            // 居中海报：夹在中间，避免全堆在末尾
            foreach (var f in fitScenes)
            {
                int at = list.Count == 0 ? 0 : (fi * 3) % (list.Count + 1);
                list.Insert(Math.Min(at, list.Count), new GuRestBackdropEntry { Bg = f, Fit = true, Tag = "居中" });
                fi++;
            }

            // ★R746 白底挂轴：同样居中，但缩到 72%，两侧留黑边像挂在墙上
            int wi = 0;
            foreach (var f in whiteFits)
            {
                int at = list.Count == 0 ? 0 : (wi * 5) % (list.Count + 1);
                list.Insert(Math.Min(at, list.Count),
                    new GuRestBackdropEntry { Bg = f, Fit = true, Shrink = true, Tag = "挂轴" });
                wi++;
            }

            // ★R758：皮肤库立绘（SkinSwitcher 的 40 张 selectportrait）也进池。
            //   它们不在 pck 里，用 file: 前缀走磁盘读取；底图仍取场景图，叠加方式与透明立绘一致。
            //   用户口径：「所有尊者皮肤资源还有所有怪物皮肤资源都可以加入这个休息背景轮换」。
            var skinOv = SkinOverlays();
            for (int i = 0; i < skinOv.Count; i++)
            {
                string bgForSkin = scenes.Count > 0 ? scenes[(si + i) % scenes.Count] : "";
                list.Add(new GuRestBackdropEntry
                {
                    Bg = string.IsNullOrEmpty(bgForSkin) ? null : bgForSkin,
                    Overlay = skinOv[i],
                    Tag = "皮肤",
                });
            }

            _pool = list;
            _order = null;   // 池子重建，洗牌序作废
            _pos = -1;
            // ★分层序也必须一起清：池子重建后旧索引会越界
            _orderScene = null;
            _orderSkin = null;
            _posScene = -1;
            _posSkin = -1;
            _flip = -1;
            _sceneDebt = 0;
            GD.Print("[仙窍·背景] 轮换池 " + list.Count + " 格（场景 " + scenes.Count
                + " 张 + 居中 " + fitScenes.Count + " 张 + 挂轴 " + whiteFits.Count
                + " 张 + 立绘 " + standees.Count
                + " 张 + 皮肤库 " + skinOv.Count
                + " 张，其中扫描补充 " + extraStandees.Count + " 张）");
            return _pool;
        }
    }

    /// <summary>预热：只构建清单、不加载任何纹理，成本可忽略。启动时调用一次便于核对池规模。</summary>
    internal static void Warmup()
    {
        try
        {
            var pool = Pool;
            int imgs = 0;
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var e in pool)
            {
                if (!string.IsNullOrEmpty(e.Bg) && seen.Add(e.Bg!)) imgs++;
                if (!string.IsNullOrEmpty(e.Overlay) && seen.Add(e.Overlay!)) imgs++;
            }
            GD.Print("[仙窍·背景] 预热完成：池 " + pool.Count + " 格，引用 " + imgs + " 张图");
        }
        catch (Exception e)
        {
            GD.PrintErr("[仙窍·背景] 预热失败: " + e.Message);
        }
    }

    /// <summary>取下一格（洗牌队列：一轮内不重复，走完一轮重新洗牌再走）。</summary>
    internal static GuRestBackdropEntry? NextEntry()
    {
        var pool = Pool;
        if (pool.Count == 0) return null;

        // ★分层交替：池子里 917 格是人物图（皮肤 793 + 立绘 124）、160 格是场景类（场景/居中/挂轴），
        //   混在一个洗牌序里的话 85% 的休息处都会出人物图，场景图几乎见不到。
        //   这里拆成两个独立洗牌序，按「场景 → 皮肤 → 场景 → 皮肤」交替取；
        //   哪一边走完了就全让另一边补上，不会出现空档。
        if (_orderScene == null || _orderSkin == null)
            BuildLayeredOrders(pool);

        for (int attempt = 0; attempt < pool.Count; attempt++)
        {
            _flip++;
            // ★R785：比例由 bd_rest_scene_ratio 控制（0–100，默认 50＝1:1）。
            //   Bresenham 累加：每取一格给场景侧记 ratio 分，攒够 100 就取场景侧并扣 100。
            //   ratio=50 → 严格交替；ratio=70 → 每 10 格 7 场景 3 人物，均匀不成片。
            int ratio = GuModSettings.RestSceneRatio;
            bool wantScene;
            if (ratio <= 0) { wantScene = false; _sceneDebt = 0; }
            else if (ratio >= 100) { wantScene = true; _sceneDebt = 0; }
            else
            {
                _sceneDebt += ratio;
                if (_sceneDebt >= 100) { wantScene = true; _sceneDebt -= 100; }
                else wantScene = false;
            }
            int cursor = wantScene ? TakeFrom(ref _orderScene!, ref _posScene) : TakeFrom(ref _orderSkin!, ref _posSkin);
            if (cursor < 0)
                cursor = wantScene ? TakeFrom(ref _orderSkin!, ref _posSkin) : TakeFrom(ref _orderScene!, ref _posScene);
            if (cursor < 0) return null;

            _cursor = cursor;
            var e = pool[cursor];
            if (CanLoad(e.Bg) || CanLoad(e.Overlay))
            {
                GD.Print("[仙窍·背景] 本轮休息处背景 = " + e.Tag + " / " + (e.Overlay ?? e.Bg)
                    + "（分层序 场景 " + (_posScene + 1) + "/" + _orderScene!.Length
                    + " · 皮肤 " + (_posSkin + 1) + "/" + _orderSkin!.Length
                    + " · 场景占比 " + GuModSettings.RestSceneRatio + "%）");
                return e;
            }
            GD.PrintErr("[仙窍·背景] 该格两层都载不到，跳过: " + (e.Overlay ?? e.Bg));
        }
        return null;
    }

    /// <summary>分层洗牌序：索引表按 Tag 拆成「场景类」与「皮肤库」两条。返回 false 表示池为空。</summary>
    private static bool BuildLayeredOrders(List<GuRestBackdropEntry> pool)
    {
        var scenes = new List<int>();
        var skins = new List<int>();
        for (int i = 0; i < pool.Count; i++)
        {
            // Tag 的实际取值见池构建处：场景 / 居中 / 挂轴 / 立绘 / 皮肤。
            // 「立绘」是 json 里配的 static 槽人物图（124 张），跟 SkinSwitcher 的「皮肤」（793 张）
            // 一样都是一个人站在画面中间 —— 归到人物侧，否则场景图会被这两类挤掉。
            string tag = pool[i].Tag;
            if (tag == "皮肤" || tag == "立绘") skins.Add(i);
            else scenes.Add(i);
        }
        _orderScene = ShuffledIndices(scenes);
        _orderSkin = ShuffledIndices(skins);
        _posScene = _posSkin = -1;
        return true;
    }

    /// <summary>从一条序里取下一个索引；走完一轮自动重洗。空序返回 -1。</summary>
    private static int TakeFrom(ref int[] order, ref int pos)
    {
        if (order.Length == 0) return -1;
        pos++;
        if (pos >= order.Length)
        {
            order = ShuffledIndices(order.ToList());
            if (order.Length == 0) return -1;
            pos = 0;
        }
        return order[pos];
    }

    /// <summary>把一组索引洗成数组。</summary>
    private static int[] ShuffledIndices(List<int> src)
    {
        var arr = src.ToArray();
        for (int i = arr.Length - 1; i > 0; i--)
        {
            int j = Random.Shared.Next(i + 1);
            (arr[i], arr[j]) = (arr[j], arr[i]);
        }
        return arr;
    }

    private static bool CanLoad(string? res)
    {
        if (string.IsNullOrEmpty(res)) return false;
        try
        {
            if (res!.StartsWith(FileScheme, StringComparison.Ordinal))
                return File.Exists(res.Substring(FileScheme.Length));
            return GD.Load<Texture2D>(res!) is not null;
        }
        catch
        {
            return false;
        }
    }

    /// <summary>
    /// ★R758：打皮肤库的立绘清单。809 个皮肤里：
    /// <list type="bullet">
    ///   <item>40 个 kind=selectportrait 带真图（image 指向文件）</item>
    ///   <item>763 个 kind=frames —— 其中 <b>753 个</b>能取到 frames.dir 下的 idle 首帧（423 个正好 512×768 竖立绘）。
    ///         注意：frames.data 指向的 sprites/*.tres 在工程和 pck 里都不存在，别走 data，只走 dir。</item>
    ///   <item>其余 2 overlay / 2 selectbg / 1 pck / 1 空 —— 本函数不取。</item>
    /// </list>
    /// 实测合计 <b>793 张</b>。按 target 分：<b>689 张是人物/怪物立绘</b>（target 形如 <c>an_3591</c>，
    /// 就是 GuPersonData 里的《蛊真人》人物与怪物池）、46 张具名角色/尊者、18 张 target=<c>*</c> 通用。
    /// 扫不到就返回空表，绝不影响其余轮换。
    /// </summary>
    private static List<string> SkinOverlays()
    {
        var outp = new List<string>();
        int nCode = 0, nNamed = 0, nAny = 0;
        try
        {
            string exe = OS.GetExecutablePath();
            string root = Path.Combine(Path.GetDirectoryName(exe) ?? ".", "mods", "SkinSwitcher", "data", "skins");
            if (!Directory.Exists(root))
            {
                GD.Print("[仙窍·背景] 无 SkinSwitcher 皮肤库，跳过皮肤立绘");
                return outp;
            }
            // ★R952：这一段（③b-2 休息处轮换池）实测独占 6,924ms，根因是**整棵皮肤库要扫一遍**：
            //   19 万+ png 目录树，不管用 GetFiles(AllDirectories,"skin.json") 还是
            //   EnumerateDirectories(AllDirectories)，纯 .NET 实测都是 4.5~6 秒
            //   （离线基准：GetFiles 4,568ms / 目录枚举 5,987ms，都是 809 个 skin.json），
            //   换写法没用。所以改成「扫一次落盘，之后走缓存」：
            //   缓存键 = 皮肤库顶层目录的个数 + 这些目录里最新的修改时间（顶层扫描约 500 次 stat，几十毫秒）。
            //   顶层加/删一套皮肤、或 SkinSwitcher 改写某个皮肤目录，键就变，自动重扫。
            //   要强制重扫：删掉 user://gu_rest_skin_overlays.txt 即可（或放一个 gu_rest_pool_rebuild.txt）。
            string cacheFile = "";
            string stamp = "";
            try
            {
                cacheFile = ProjectSettings.GlobalizePath("user://gu_rest_skin_overlays.txt");
                stamp = TopStamp(root);
                bool force = false;
                try { force = File.Exists(ProjectSettings.GlobalizePath("user://gu_rest_pool_rebuild.txt")); } catch { }
                if (!force && cacheFile.Length > 0 && File.Exists(cacheFile))
                {
                    var lines = File.ReadAllLines(cacheFile);
                    if (lines.Length > 0 && lines[0] == stamp)
                    {
                        for (int i = 1; i < lines.Length; i++)
                        {
                            string p = lines[i];
                            if (p.Length == 0) continue;
                            outp.Add(p.StartsWith(FileScheme, StringComparison.Ordinal) ? p : FileScheme + p);
                        }
                        if (outp.Count > 0)
                        {
                            GD.Print("[仙窍·背景] 皮肤库立绘 " + outp.Count + " 张（缓存命中，跳过 " + root + " 全树扫描）");
                            return outp;
                        }
                    }
                    else GD.Print("[仙窍·背景] 皮肤库变过了（键 " + lines[0] + " → " + stamp + "），重扫");
                }
            }
            catch (Exception e) { GD.PrintErr("[仙窍·背景] 皮肤库缓存读取失败（不影响本次扫描）: " + e.Message); }

            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var sjList = new List<string>();
            {
                string self = Path.Combine(root, "skin.json");
                if (File.Exists(self)) sjList.Add(self);
            }
            try
            {
                foreach (var d in Directory.EnumerateDirectories(root, "*", SearchOption.AllDirectories))
                {
                    string sj = Path.Combine(d, "skin.json");
                    if (File.Exists(sj)) sjList.Add(sj);
                }
            }
            catch (Exception e) { GD.PrintErr("[仙窍·背景] 皮肤库目录枚举中断: " + e.Message); }
            foreach (var sj in sjList)
            {
                try
                {
                    using var doc = JsonDocument.Parse(File.ReadAllText(sj));
                    var r = doc.RootElement;
                    if (r.ValueKind != JsonValueKind.Object) continue;
                    string kind = r.TryGetProperty("kind", out var k) ? (k.GetString() ?? "") : "";
                    string? got = null;
                    if (string.Equals(kind, "selectportrait", StringComparison.OrdinalIgnoreCase))
                    {
                        string img = r.TryGetProperty("image", out var im) ? (im.GetString() ?? "") : "";
                        if (string.IsNullOrEmpty(img)) continue;
                        string p = Path.IsPathRooted(img) ? img : Path.Combine(Path.GetDirectoryName(sj)!, img);
                        if (File.Exists(p)) got = p;
                    }
                    else if (string.Equals(kind, "frames", StringComparison.OrdinalIgnoreCase))
                    {
                        // ★R758：763 个 frames 皮肤里有 753 个带 idle 首帧（423 个正好是 512×768 竖立绘）。
                        //   取 frames.dir 下的 idle_01.png（兜底按名字排序取第一个 idle*）。
                        string? sub = null;
                        if (r.TryGetProperty("frames", out var fr) && fr.ValueKind == JsonValueKind.Object
                            && fr.TryGetProperty("dir", out var dd)) sub = dd.GetString();
                        if (string.IsNullOrEmpty(sub)) continue;
                        string fdir = Path.Combine(Path.GetDirectoryName(sj)!, sub!.Replace('/', Path.DirectorySeparatorChar));
                        if (!Directory.Exists(fdir)) continue;
                        foreach (var nm in new[] { "idle_01.png", "idle_1.png", "idle01.png" })
                        {
                            string t = Path.Combine(fdir, nm);
                            if (File.Exists(t)) { got = t; break; }
                        }
                        if (got is null)
                        {
                            var g = Directory.GetFiles(fdir, "idle*.png");
                            if (g.Length > 0) { Array.Sort(g, StringComparer.Ordinal); got = g[0]; }
                        }
                    }
                    else continue;
                    if (got is null) continue;
                    string full = Path.GetFullPath(got);
                    if (!seen.Add(full)) continue;
                    // ★R758：按 target 分三类计数（实机日志里能直接看出池的构成）
                    string tgt = r.TryGetProperty("target", out var tg) ? (tg.GetString() ?? "") : "";
                    if (tgt == "*") nAny++;
                    else if (IsCodeTarget(tgt)) nCode++;
                    else nNamed++;
                    outp.Add(FileScheme + full);
                }
                catch { /* 单个皮肤坏了不影响别的 */ }
            }
            GD.Print("[仙窍·背景] 皮肤库立绘 " + outp.Count + " 张（人物/怪物代号 " + nCode
                     + " + 具名角色 " + nNamed + " + 通用 * " + nAny + "）");
            // 落盘缓存：首行是键，后面一行一个路径（不带 file: 前缀，加载时补）
            try
            {
                if (cacheFile.Length > 0 && outp.Count > 0)
                {
                    var sb = new System.Text.StringBuilder(outp.Count * 80 + 64);
                    sb.Append(stamp).Append('\n');
                    foreach (var o in outp)
                        sb.Append(o.StartsWith(FileScheme, StringComparison.Ordinal) ? o.Substring(FileScheme.Length) : o).Append('\n');
                    File.WriteAllText(cacheFile, sb.ToString());
                }
            }
            catch (Exception e) { GD.PrintErr("[仙窍·背景] 皮肤库缓存写入失败（下次还会重扫）: " + e.Message); }
        }
        catch (Exception e)
        {
            GD.PrintErr("[仙窍·背景] 皮肤库扫描失败（不影响其余轮换）: " + e.Message);
        }
        return outp;
    }

    /// <summary>
    /// target 是不是 <c>an_3591</c> 这种「人物/怪物代号」（GuPersonData / 怪物池的 id 形如 <c>xx_1234</c>）。
    /// 只为日志分类，不参与筛选。
    /// </summary>
    private static bool IsCodeTarget(string t)
    {
        int us = t.LastIndexOf('_');
        if (us <= 0 || us >= t.Length - 1) return false;
        int digitLen = t.Length - us - 1;
        if (digitLen < 3 || digitLen > 5) return false;
        for (int i = 0; i < us; i++)
        {
            char c = t[i];
            if (!(char.IsLetterOrDigit(c) && c < 128)) return false;
        }
        for (int i = us + 1; i < t.Length; i++)
            if (t[i] < '0' || t[i] > '9') return false;
        return true;
    }

    /// <summary>
    /// 皮肤库「变化键」：只扫顶层目录（约 500 个，几十毫秒），取目录个数 + 最新修改时间。
    /// 顶层加/删一套皮肤、或 SkinSwitcher 重写某个皮肤目录，键都会变 → 缓存失效自动重扫。
    /// 故意不做全树 stat：那正是要避开的那 6 秒。
    /// </summary>
    private static string TopStamp(string root)
    {
        try
        {
            int n = 0;
            long maxTicks = 0;
            foreach (var d in Directory.EnumerateDirectories(root))
            {
                n++;
                try
                {
                    long t = Directory.GetLastWriteTimeUtc(d).Ticks;
                    if (t > maxTicks) maxTicks = t;
                }
                catch { }
            }
            return "v1|" + n + "|" + maxTicks;
        }
        catch (Exception e) { return "v1|err|" + e.GetType().Name; }
    }

    /// <summary>把轮换背景铺到休息处最底层，并把原幕背景隐藏。</summary>
    internal static void Apply(Control room)
    {
        // R648：接入设置页的「休息处背景」模式（rotate / fixed / off）。
        //   off = 一行不做，原版幕背景照旧；fixed = 永远用池子第一格。
        string mode = GuModSettings.BdMode("rest");
        if (string.Equals(mode, "off", StringComparison.OrdinalIgnoreCase)) return;

        var bgc = room.GetNodeOrNull<Control>("BgContainer");
        if (bgc is null)
        {
            GD.PrintErr("[仙窍·背景] 找不到 BgContainer，跳过（原版绘制不受影响）");
            return;
        }

        // 0) ★R746：先清掉上一轮自己挂的图层。
        //   原来只「跳过不隐藏」，同一场景实例被重复 Apply（重进火堆 / 界面重建）时会一层层叠上去。
        foreach (var child in bgc.GetChildren())
        {
            if (child is Node n && n.Name.ToString().StartsWith("GuXianQiao", StringComparison.Ordinal))
            {
                bgc.RemoveChild(n);
                n.QueueFree();
            }
        }

        // 1) 原幕背景 = BgContainer 里第一个不以 Character_ 开头的子节点
        var hidden = new List<Control>();
        foreach (var child in bgc.GetChildren())
        {
            if (child is not Control c) continue;
            var name = c.Name.ToString();
            if (name.StartsWith("Character_", StringComparison.Ordinal)) continue;
            if (name.StartsWith("GuXianQiao", StringComparison.Ordinal)) continue;
            c.Visible = false;
            hidden.Add(c);
        }

        var entry = string.Equals(mode, "fixed", StringComparison.OrdinalIgnoreCase)
            ? (Pool.Count > 0 ? Pool[0] : null)
            : NextEntry();
        if (entry is null)
        {
            Restore(hidden);
            GD.PrintErr("[仙窍·背景] 没有可用图，保留原版背景");
            return;
        }

        int slot = 0;
        bool laid = false;

        // 2) 底图层：铺满 / 完整居中
        var bgTex = LoadTex(entry.Bg);
        if (bgTex is not null)
        {
            // ★R746 Fit 模式：先把整屏刷黑，contain 之后的留白才是黑的（否则会漏出房间底色）
            if (entry.Fit)
            {
                var pad = new ColorRect
                {
                    Name = "GuXianQiaoRestFitPad",
                    Color = new Color(0f, 0f, 0f, 1f),
                    MouseFilter = Control.MouseFilterEnum.Ignore,
                };
                pad.SetAnchorsPreset(Control.LayoutPreset.FullRect);
                bgc.AddChild(pad);
                bgc.MoveChild(pad, slot++);
            }

            var bgRect = new TextureRect
            {
                Name = "GuXianQiaoRestBackdrop",
                Texture = bgTex,
                ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
                StretchMode = entry.Fit
                    ? TextureRect.StretchModeEnum.KeepAspectCentered   // 整张装进去，不裁
                    : TextureRect.StretchModeEnum.KeepAspectCovered,   // 铺满裁切
                MouseFilter = Control.MouseFilterEnum.Ignore,
            };
            bgRect.SetAnchorsPreset(Control.LayoutPreset.FullRect);
            if (entry.Shrink)
            {
                // ★R746 挂轴：四周各收进一点，白底设定图缩成「墙上挂的展品」，不刷满整屏
                bgRect.AnchorLeft = 0.13f;
                bgRect.AnchorTop = 0.09f;
                bgRect.AnchorRight = 0.87f;
                bgRect.AnchorBottom = 0.91f;
                bgRect.OffsetLeft = bgRect.OffsetTop = bgRect.OffsetRight = bgRect.OffsetBottom = 0f;
                bgRect.Modulate = new Color(0.86f, 0.86f, 0.86f);   // 白底再压一档，别刺眼
            }
            bgc.AddChild(bgRect);
            bgc.MoveChild(bgRect, slot++);
            laid = true;
        }

        // 3) 立绘层：等比居中，只缩不放（图已按 1400 高裁紧重采样，1080p 下必然是缩小）
        var standeeTex = LoadTex(entry.Overlay);
        // ★R758：皮肤库的 frames 皮肤里混着横构图（2660×886 水墨卷轴、三维选人图等），
        //   等比居中后变成一条横带，很难看。这里只让竖图/方图当立绘，横图丢弃（底图还在）。
        if (standeeTex is not null && standeeTex.GetHeight() > 0)
        {
            float ar = (float)standeeTex.GetWidth() / standeeTex.GetHeight();
            if (ar > 1.15f)
            {
                GD.Print("[仙窍·背景] 横构图不叠加: " + entry.Overlay + " (" + standeeTex.GetWidth() + "x" + standeeTex.GetHeight() + ")");
                standeeTex = null;
            }
        }
        if (standeeTex is not null)
        {
            var rect = new TextureRect
            {
                Name = "GuXianQiaoRestStandee",
                Texture = standeeTex,
                ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
                StretchMode = TextureRect.StretchModeEnum.KeepAspectCentered,
                MouseFilter = Control.MouseFilterEnum.Ignore,
            };
            rect.SetAnchorsPreset(Control.LayoutPreset.FullRect);
            bgc.AddChild(rect);
            bgc.MoveChild(rect, slot++);
            laid = true;

            // ★R673：立绘微动（淡入 + 呼吸起伏）。纯演出，关掉就是一张静止图。
            if (GuModSettings.RestAnimEnabled)
            {
                rect.Modulate = new Color(1f, 1f, 1f, 0f);
                // 轴心放在人物脚部偏上，缩放起伏才像呼吸而不是整屏推拉
                void FixPivot() => rect.PivotOffset = new Vector2(rect.Size.X * 0.5f, rect.Size.Y * 0.78f);
                rect.Resized += FixPivot;
                FixPivot();

                var fade = rect.CreateTween();
                fade.SetTrans(Tween.TransitionType.Sine).SetEase(Tween.EaseType.Out);
                fade.TweenProperty(rect, "modulate:a", 1.0f, 0.75f);

                var breathe = rect.CreateTween().SetLoops();
                breathe.SetTrans(Tween.TransitionType.Sine).SetEase(Tween.EaseType.InOut);
                breathe.TweenProperty(rect, "scale", new Vector2(1.015f, 1.018f), 2.25f);
                breathe.TweenProperty(rect, "scale", Vector2.One, 2.25f);
            }
        }

        if (!laid)
        {
            Restore(hidden);
            GD.PrintErr("[仙窍·背景] 本格两层都加载失败，恢复原版背景");
            return;
        }

        // 4) 压暗，保证火堆选项与角色姿势可读（0.22 只做氛围，不糊图）
        var dim = new ColorRect
        {
            Name = "GuXianQiaoRestDim",
            Color = new Color(0f, 0f, 0f, 0.22f),
            MouseFilter = Control.MouseFilterEnum.Ignore,
        };
        dim.SetAnchorsPreset(Control.LayoutPreset.FullRect);
        bgc.AddChild(dim);
        bgc.MoveChild(dim, slot);
    }

    private static Texture2D? LoadTex(string? res)
    {
        if (string.IsNullOrEmpty(res)) return null;
        try
        {
            // ★R758：磁盘图（皮肤库）走 Image.LoadFromFile，pck 里的仍走 GD.Load
            if (res!.StartsWith(FileScheme, StringComparison.Ordinal))
            {
                string path = res.Substring(FileScheme.Length);
                var img = Image.LoadFromFile(path);
                if (img is null)
                {
                    GD.PrintErr("[仙窍·背景] 磁盘图载入失败: " + path);
                    return null;
                }
                return ImageTexture.CreateFromImage(img);
            }
            return GD.Load<Texture2D>(res!);
        }
        catch (Exception e)
        {
            GD.PrintErr("[仙窍·背景] 载入失败: " + res + " -> " + e.Message);
            return null;
        }
    }

    private static void Restore(List<Control> hidden)
    {
        foreach (var c in hidden)
        {
            if (GodotObject.IsInstanceValid(c)) c.Visible = true;
        }
    }
}

/// <summary>
/// 挂点与 GuLianQuotaResetPatch 同一个方法（NRestSiteRoom._Ready，无参 override），
/// 但**只在 Postfix 里加背景节点**，与它互不干扰（Harmony 允许同方法多个 Postfix）。
/// 不登记进 ModEntry 的 Group1 = 一次都不会装。
/// </summary>
[HarmonyPatch(typeof(MegaCrit.Sts2.Core.Nodes.Rooms.NRestSiteRoom), "_Ready", new System.Type[0])]
internal static class GuXianQiaoRestBackdropPatch
{
    [HarmonyPostfix]
    private static void AfterReady(MegaCrit.Sts2.Core.Nodes.Rooms.NRestSiteRoom __instance)
    {
        try
        {
            GuRestBackdrop.Apply(__instance);
        }
        catch (Exception e)
        {
            GD.PrintErr("[仙窍·背景] 铺背景失败（不影响火堆本身）: " + e.Message);
        }
    }
}
