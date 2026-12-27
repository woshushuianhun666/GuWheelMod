using System;
using System.Collections.Generic;
using System.IO;
using Godot;
using HarmonyLib;
using MegaCrit.Sts2.Core.Models;

namespace GuWheelMod;

/// <summary>
/// R790：遗物 / Power 图标「磁盘兜底」。
///
/// 背景（日志实证，26 条 WARN）：
///   `AtlasResourceLoader: Missing sprite 'daai_xian_zun_relic' in relic_atlas (requested:
///    res://images/atlases/relic_atlas.sprites/daai_xian_zun_relic.tres)`
///   本体 10 件遗物（大爱/盗天/无极/星宿/乐土仙尊、蛊人定生天、蛊真人·空窍/仙台蛊、一口气、蛊界地图门）
///   在 `relic_atlas` / `relic_outline_atlas` 里没有 sprite；另有 1 个 Power（点用）在 `power_atlas` 缺图。
///   关键事实：`RelicModel.IconPath => PackedIconPath`，只认 atlas 的 `.tres`，**不吃** `images/relics/*.png` 回退；
///   `mods\<modid>\*.pck` 里**只有** `<modid>.pck` 会被挂载（额外 pck 一律不加载，实测 12:46 那次仍 20 条 WARN），
///   所以「单独打一个小 pck 塞图标」这条路走不通，只能改消费端或重写 975MB 整包。
///
/// 做法（全部只在「atlas 里确实没有」时才接管，有图一律放行本体）：
///   · RelicModel.get_Icon        → mods\GuWheelMod\RelicIcons\&lt;IconBaseName&gt;.png
///   · RelicModel.get_IconOutline → 用上面那张图的 alpha 现做白色剪影（本体 outline 就是这个用途）
///   · PowerModel.get_Icon        → mods\GuWheelMod\PowerIcons\&lt;id.entry 小写&gt;.png
///   内部全 try/catch：任何异常、读不到 key、图不存在 ⇒ return true 交回本体。
/// </summary>
internal static class GuIconDiskFallback
{
    private static readonly Dictionary<string, Texture2D?> IconCache = new();
    private static readonly Dictionary<string, Texture2D?> OutlineCache = new();
    private static readonly HashSet<string> Logged = new();
    /// <summary>已经打过「剪影跳过」日志的尺寸，避免同一张 2048² 反复刷屏。</summary>
    private static readonly HashSet<string> _silhouetteSkipped = new();
    private static System.Reflection.PropertyInfo? _relicBaseName;
    private static string? _modDir;

    private static string? ModDir()
    {
        if (_modDir != null)
        {
            return _modDir.Length == 0 ? null : _modDir;
        }
        try
        {
            var loc = typeof(GuIconDiskFallback).Assembly.Location;
            var d = string.IsNullOrEmpty(loc) ? null : Path.GetDirectoryName(loc);
            _modDir = d != null && Directory.Exists(d) ? d : "";
        }
        catch
        {
            _modDir = "";
        }
        return _modDir.Length == 0 ? null : _modDir;
    }

    /// <summary>
    /// ★R1121b 启动探针：直接对 3 个 seer 遗物取一次 `Icon`，把「补丁有没有被调到 / 拿到的尺寸」写进日志。
    /// 只读、只取 3 个，失败一律吞掉；用途是让验收不依赖人肉打开图鉴。
    /// </summary>
    internal static void ProbeSeerIcons()
    {
        if (_probeDone)
        {
            return;
        }
        // 每帧都会被调一次：前 150 帧（加载期）完全不碰，之后每 20 帧才试一次，
        // 找不到就静默重试，绝不刷屏。
        _probeTries++;
        if (_probeTries < 150)
        {
            return;
        }
        if (_probeTries % 20 != 0 && _probeTries > 200)
        {
            return;
        }
        List<MegaCrit.Sts2.Core.Models.RelicModel> picked = new();
        try
        {
            foreach (var r in MegaCrit.Sts2.Core.Models.ModelDb.AllRelics)
            {
                try
                {
                    var entry = r.Id.Entry ?? "";
                    if (entry.StartsWith("GU_SEER_ALL", StringComparison.OrdinalIgnoreCase))
                    {
                        picked.Add(r);
                        if (picked.Count >= 3)
                        {
                            break;
                        }
                    }
                }
                catch
                {
                    // 单个遗物读不到 id 就跳过
                }
            }
        }
        catch (Exception e)
        {
            if (_probeTries % 600 == 0)
            {
                GD.Print($"[遗物图标][探针] 取遗物表失败: {e.GetType().Name} {e.Message}");
            }
            return;
        }
        if (picked.Count == 0)
        {
            if (_probeTries % 600 == 0)
            {
                GD.Print("[遗物图标][探针] 未在 ModelDb 里找到 GU_SEER_ALL* 遗物（可能还没注册完）");
            }
            return;
        }
        _probeDone = true;
        int hitBefore = System.Threading.Interlocked.CompareExchange(ref _seerHits, 0, 0);
        GD.Print($"[遗物图标][探针] 找到 {picked.Count} 个样本，探针前 seer 前缀命中数={hitBefore}");
        foreach (var r in picked)
        {
            string entry;
            try
            {
                entry = r.Id.Entry ?? "?";
            }
            catch
            {
                entry = "?";
            }
            try
            {
                var t = r.Icon;
                GD.Print($"[遗物图标][探针] {entry} 类={r.GetType().Name} Icon={(t == null ? "null" : t.GetWidth() + "x" + t.GetHeight())}");
            }
            catch (Exception e)
            {
                GD.Print($"[遗物图标][探针] {entry} 取 Icon 抛异常: {e.GetType().Name} {e.Message}");
            }
        }
        GD.Print($"[遗物图标][探针] 探针后 seer 前缀命中数={System.Threading.Interlocked.CompareExchange(ref _seerHits, 0, 0)}（若仍为 0，说明 get_Icon 前缀根本没被调用）");
    }

    private static bool _probeDone;
    private static int _probeTries;
    /// <summary>seer 前缀真正执行到的次数（图鉴/卡牌界面都走过多少次）。</summary>
    internal static int _seerHits;

    /// <summary>
    /// ★R1121b：名字取不到就整条兜底链一起失效（实机证据：compendium 满屏 beta 占位、兜底日志 0 条）。
    /// 反射 `IconBaseName`（protected virtual）在某些运行时下会抛 MethodAccessException，
    /// 所以再留一条**不依赖反射**的兜底：从 public 虚属性 `PackedIconPath` 的尾段取文件名
    /// （`.../relic_atlas.sprites/seer_0017.tres` → `seer_0017`）。
    /// </summary>
    private static string? RelicBaseName(RelicModel model)
    {
        try
        {
            _relicBaseName ??= AccessTools.Property(typeof(RelicModel), "IconBaseName");
            var v = _relicBaseName?.GetValue(model) as string;
            if (!string.IsNullOrEmpty(v))
            {
                return v;
            }
        }
        catch
        {
            // 落到下面的路径解析
        }
        try
        {
            var p = model.PackedIconPath;
            if (!string.IsNullOrEmpty(p))
            {
                int slash = p.LastIndexOf('/');
                int dot = p.LastIndexOf('.');
                if (slash >= 0 && dot > slash + 1)
                {
                    return p.Substring(slash + 1, dot - slash - 1);
                }
            }
        }
        catch
        {
            // 两条都拿不到才放弃
        }
        return null;
    }

    /// <summary>
    /// ★R1121b：给 atlas 加载器用的 seer 贴图（带缓存；outline=true 时返回白色剪影）。
    /// 会被预载线程调用，所以只用 `Image.LoadPngFromBuffer`（纯 CPU 解码）+ 锁内缓存，
    /// 不碰场景树；出任何问题返回 null 让本体原样走。
    /// </summary>
    internal static Texture2D? SeerAtlasTexture(string name, bool outline)
    {
        string key = (outline ? "o:" : "i:") + name;
        if (SeerAtlasCache.TryGetValue(key, out var hit))
        {
            return hit;
        }
        lock (SeerAtlasLock)
        {
            if (SeerAtlasCache.TryGetValue(key, out hit))
            {
                return hit;
            }
            Texture2D? tex = LoadPng("RelicIcons", name);
            if (tex == null)
            {
                return null;
            }
            if (outline)
            {
                tex = Silhouette(tex) ?? tex;
            }
            SeerAtlasCache[key] = tex;
            System.Threading.Interlocked.Increment(ref _seerAtlasHits);
            if (_seerAtlasHits <= 6)
            {
                GD.Print($"[遗物图标] atlas 直供：{name}{(outline ? "（剪影）" : "")} {tex.GetWidth()}x{tex.GetHeight()}");
            }
            return tex;
        }
    }

    private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, Texture2D?> SeerAtlasCache = new();
    private static readonly object SeerAtlasLock = new();
    private static int _seerAtlasHits;

    private static Texture2D? LoadPng(string subdir, string name)
    {
        var root = ModDir();
        if (root == null || string.IsNullOrEmpty(name))
        {
            return null;
        }
        try
        {
            string png = Path.Combine(root, subdir, name + ".png");
            if (!File.Exists(png))
            {
                return null;
            }
            var img = new Image();
            using var _st = GuZhenRenWujiGuzhenrenChar.GuStallTrace.Scope("遗物图:" + name);
            if (img.LoadPngFromBuffer(File.ReadAllBytes(png)) != Error.Ok)
            {
                return null;
            }
            return ImageTexture.CreateFromImage(img);
        }
        catch (Exception e)
        {
            GD.Print($"[图标兜底] 读图异常 {subdir}/{name}: {e.GetType().Name} {e.Message}");
            return null;
        }
    }

    /// <summary>把任意纹理做成白色剪影（本体 relic_outline_atlas 的用途：卡面背后的高亮描边）。</summary>
    private static Texture2D? Silhouette(Texture2D? src)
    {
        if (src == null)
        {
            return null;
        }
        try
        {
            var img = src.GetImage();
            if (img == null)
            {
                return null;
            }
            // 先解压（atlas 图可能是 VRAM 压缩纹理），否则下面的 Convert(Rgba8) 是空操作、数据长度对不上
            if (img.IsCompressed())
            {
                img.Decompress();
            }
            img.Convert(Image.Format.Rgba8);
            int w = img.GetWidth(), h = img.GetHeight();
            var data = img.GetData();
            int n = w * h;
            // ★R836-3：真正原因就在这里。atlas 里的图是 VRAM 压缩纹理，`Convert(Rgba8)` 对压缩格式
            // 不一定成功（Godot 对某些压缩格式的 Convert 是空操作/失败返回），此时 GetData() 给的是
            // 压缩块字节，长度远小于 w*h*4，下面的 data[o+3] 直接抛 IndexOutOfRangeException。
            // 实测日志 1 条 `[图标兜底] 剪影异常: IndexOutOfRangeException`。
            // 处理：长度不够就不做剪影（返回 null 让上层退化成「用主图」），不再抛。
            if (data == null || data.Length < n * 4)
            {
                if (_silhouetteSkipped.Add(w + "x" + h))
                    GD.Print($"[图标兜底] 剪影跳过（纹理非 RGBA8 可读，{w}x{h}，data={data?.Length ?? -1}）");
                return null;
            }
            for (int i = 0; i < n; i++)
            {
                int o = i * 4;
                byte a = data[o + 3];
                data[o] = 255;
                data[o + 1] = 255;
                data[o + 2] = 255;
                data[o + 3] = (byte)(a < 40 ? 0 : a);
            }
            var outImg = Image.CreateFromData(w, h, false, Image.Format.Rgba8, data);
            return ImageTexture.CreateFromImage(outImg);
        }
        catch (Exception e)
        {
            GD.Print($"[图标兜底] 剪影异常: {e.GetType().Name} {e.Message}");
            return null;
        }
    }

    /// <summary>遗物主图标：atlas 有 ⇒ 放行；没有 ⇒ 磁盘图；再没有 ⇒ 放行。</summary>
    internal static bool TryRelicIcon(RelicModel model, out Texture2D tex)
    {
        tex = null!;
        string? name = RelicBaseName(model);
        if (name is not { Length: > 0 })
        {
            // ★R1121b 诊断：取不到 IconBaseName 时兜底链会整条静默失效，必须留痕（只打前 3 条）。
            if (Logged.Add("noname"))
            {
                GD.Print($"[遗物图标][诊断] 取不到 IconBaseName，兜底放弃：{model.GetType().Name} / {model.Id.Entry}");
            }
            return false;
        }
        if (Logged.Add("diag:" + name) && Logged.Count <= 6)
        {
            // 只在前几条上留一行诊断，确认补丁到底有没有被调用、磁盘图有没有找到
            GD.Print($"[遗物图标][诊断] 入口 name={name} 类={model.GetType().Name} 盘图={(File.Exists(Path.Combine(ModDir() ?? "", "RelicIcons", name + ".png")) ? "有" : "无")}");
        }
        if (IconCache.TryGetValue(name, out var cached))
        {
            if (cached == null)
            {
                return false;
            }
            tex = cached;
            return true;
        }
        // ★R1121：seer_ 系列（893 条复刻遗物）的 `PackedIconPath` 是
        //   `res://images/atlases/relic_atlas.sprites/seer_XXXX.tres`，走的是本体自定义
        //   AtlasResourceLoader；父图集存在，`ResourceLoader.Exists` 对它恒返回 true，
        //   于是下面这道「atlas 有图就放行」的闸把它全部放给了本体，最终落到 missing 图
        //   （日志实证：`Missing sprite 'seer_0064' in relic_atlas` + 一条兜底日志都没有）。
        //   这批遗物的图只由磁盘 `mods\<本模组>\RelicIcons\seer_XXXX.png` 提供，所以
        //   seer_ 前缀必须先读磁盘，命中即接管。
        if (name.StartsWith("seer_", StringComparison.Ordinal))
        {
            System.Threading.Interlocked.Increment(ref _seerHits);
            var seerTex = LoadPng("RelicIcons", name);
            IconCache[name] = seerTex;
            if (seerTex == null)
            {
                return false;
            }
            if (Logged.Add("r:" + name))
            {
                GD.Print($"[遗物图标] 磁盘兜底生效（seer 直读）：{name}");
            }
            tex = seerTex;
            return true;
        }
        if (GuZunzhePlaceholderArt.ExistsInRes(model.PackedIconPath))
        {
            IconCache[name] = null;
            return false;
        }
        var built = LoadPng("RelicIcons", name);
        IconCache[name] = built;
        if (built == null)
        {
            return false;
        }
        if (Logged.Add("r:" + name))
        {
            GD.Print($"[遗物图标] 磁盘兜底生效：{name}（atlas 无此 sprite）");
        }
        tex = built;
        return true;
    }

    /// <summary>遗物 outline：atlas 有 ⇒ 放行；没有 ⇒ 用主图标 alpha 做白色剪影。</summary>
    internal static bool TryRelicOutline(RelicModel model, out Texture2D tex)
    {
        tex = null!;
        string? name = RelicBaseName(model);
        if (name is not { Length: > 0 })
        {
            return false;
        }
        if (OutlineCache.TryGetValue(name, out var cached))
        {
            if (cached == null)
            {
                return false;
            }
            tex = cached;
            return true;
        }
        // ★R1121：seer_ 系列同 TryRelicIcon —— 它的 outline .tres 也被 AtlasResourceLoader
        // 判成「存在」，旧闸会放行到本体丢图；这里直接用磁盘主图现做剪影。
        if (name.StartsWith("seer_", StringComparison.Ordinal))
        {
            Texture2D? seerBase = TryRelicIcon(model, out var seerDisk) ? seerDisk : SafeSelfIcon(model);
            var seerOutline = Silhouette(seerBase);
            OutlineCache[name] = seerOutline;
            if (seerOutline == null)
            {
                return false;
            }
            if (Logged.Add("o:" + name))
            {
                GD.Print($"[遗物图标] outline 剪影生成（seer）：{name}");
            }
            tex = seerOutline;
            return true;
        }
        string outlinePath;
        try
        {
            var prop = AccessTools.Property(typeof(RelicModel), "PackedIconOutlinePath");
            outlinePath = prop?.GetValue(model) as string ?? "";
        }
        catch
        {
            outlinePath = "";
        }
        if (outlinePath.Length > 0 && GuZunzhePlaceholderArt.ExistsInRes(outlinePath))
        {
            OutlineCache[name] = null;
            return false;
        }
        Texture2D? baseTex = TryRelicIcon(model, out var diskTex) ? diskTex : SafeSelfIcon(model);
        var built = Silhouette(baseTex);
        OutlineCache[name] = built;
        if (built == null)
        {
            return false;
        }
        if (Logged.Add("o:" + name))
        {
            GD.Print($"[遗物图标] outline 剪影生成：{name}");
        }
        tex = built;
        return true;
    }

    private static Texture2D? SafeSelfIcon(RelicModel model)
    {
        try
        {
            return model.Icon;
        }
        catch
        {
            return null;
        }
    }

    /// <summary>
    /// 遗物大图（详情/卡面）：`BigIcon` 走 `ResolvedBigIconPath`，两条候选都不存在时**静默**回落
    /// `powers/missing_power.png`（日志里连警告都没有），所以只能自己判。
    /// 判据：`BigIconPath`（protected）与 `BigBetaIconPath`（private）都不存在 ⇒ 用磁盘 512 图。
    /// </summary>
    internal static bool TryRelicBigIcon(RelicModel model, out Texture2D tex)
    {
        tex = null!;
        string? name = RelicBaseName(model);
        if (name is not { Length: > 0 })
        {
            return false;
        }
        string cacheKey = "big:" + name;
        if (IconCache.TryGetValue(cacheKey, out var cached))
        {
            if (cached == null)
            {
                return false;
            }
            tex = cached;
            return true;
        }
        bool anyExists = false;
        foreach (var propName in new[] { "BigIconPath", "BigBetaIconPath" })
        {
            try
            {
                var pi = AccessTools.Property(typeof(RelicModel), propName);
                var p = pi?.GetValue(model) as string;
                if (!string.IsNullOrEmpty(p) && GuZunzhePlaceholderArt.ExistsInRes(p))
                {
                    anyExists = true;
                    break;
                }
            }
            catch
            {
                // 读不到就当作不存在，继续判下一条
            }
        }
        if (anyExists)
        {
            IconCache[cacheKey] = null;
            return false;
        }
        var built = LoadPng("RelicIconsBig", name) ?? LoadPng("RelicIcons", name);
        IconCache[cacheKey] = built;
        if (built == null)
        {
            return false;
        }
        if (Logged.Add(cacheKey))
        {
            GD.Print($"[遗物图标] 大图磁盘兜底生效：{name}（relics/*.png 与 beta 都不存在，原本回落 missing_power）");
        }
        tex = built;
        return true;
    }

    /// <summary>Power 图标：atlas 有 ⇒ 放行；没有 ⇒ mods\GuWheelMod\PowerIcons\&lt;entry&gt;.png。</summary>
    internal static bool TryPowerIcon(PowerModel model, out Texture2D tex)
    {
        tex = null!;
        string name;
        try
        {
            name = model.Id.Entry.ToLowerInvariant();
        }
        catch
        {
            return false;
        }
        if (string.IsNullOrEmpty(name))
        {
            return false;
        }
        if (IconCache.TryGetValue("p:" + name, out var cached))
        {
            if (cached == null)
            {
                return false;
            }
            tex = cached;
            return true;
        }
        bool exists;
        try
        {
            exists = GuZunzhePlaceholderArt.ExistsInRes(model.PackedIconPath);
        }
        catch
        {
            exists = true;
        }
        if (exists)
        {
            IconCache["p:" + name] = null;
            return false;
        }
        var built = LoadPng("PowerIcons", name);
        IconCache["p:" + name] = built;
        if (built == null)
        {
            return false;
        }
        if (Logged.Add("p:" + name))
        {
            GD.Print($"[Power图标] 磁盘兜底生效：{name}（atlas 无此 sprite）");
        }
        tex = built;
        return true;
    }
}

// ★R1121：Priority.Last —— ExampleMod.dll 里还有一份同功能的 RelicModel.get_Icon 前缀补丁
//   （它的磁盘目录指向 mods\ExampleMod\RelicIcons，盘上只有 25 张）。两个前缀都会执行，
//   谁后跑谁的结果生效，所以本模组的补丁必须排在最后，才能真正接管 seer_ 系列的图标。
// ── ★R1121b：在 ResourceFormatLoader 这一层接管 seer 的 atlas 精灵 ──
//   为什么非要在这一层：`RelicModel.Icon` 只是 `ResourceLoader.Load(PackedIconPath)` 的一层薄壳，
//   但「图标还没画出来」的那些路径（预载 / 图鉴整页预取 / PreloadManager 缓存 / 别的模组直接拿
//   `IconPath` 字符串去 Load）**根本不经过 get_Icon**，于是 get_Icon 前缀再对也压不住
//   `AtlasResourceLoader: Missing sprite 'seer_0860'`（实机实证：一页 1786 条缺口，get_Icon 前缀 0 命中）。
//   本体自己的 `AtlasResourceLoader._Load` 是所有 `.sprites/*.tres` 的唯一出口，在它最前面拦一道，
//   凡是 relic_atlas / relic_outline_atlas 下的 seer_* 一律用磁盘 PNG，图集缺不缺都无所谓。
[HarmonyPatch(typeof(MegaCrit.Sts2.Core.Assets.AtlasResourceLoader), "_Load")]
[HarmonyPriority(Priority.First)]
internal static class GuRelicAtlasSpritePatch
{
    private static bool Prefix(string __0, ref Variant __result)
    {
        try
        {
            string path = __0 ?? "";
            if (path.Length == 0 || !path.Contains(".sprites/"))
            {
                return true;
            }
            bool outline;
            if (path.Contains("relic_outline_atlas.sprites/"))
            {
                outline = true;
            }
            else if (path.Contains("relic_atlas.sprites/"))
            {
                outline = false;
            }
            else
            {
                return true;   // 只接 relic 两本图集，其余原样放行
            }
            int i = path.LastIndexOf(".sprites/", StringComparison.Ordinal) + 9;
            int j = path.LastIndexOf(".tres", StringComparison.Ordinal);
            if (j <= i)
            {
                return true;
            }
            string name = path.Substring(i, j - i);
            if (!name.StartsWith("seer_", StringComparison.Ordinal))
            {
                return true;
            }
            Texture2D? tex = GuIconDiskFallback.SeerAtlasTexture(name, outline);
            if (tex == null)
            {
                return true;
            }
            __result = tex;
            return false;   // 原方法不再跑 ⇒ 不会再打 Missing sprite
        }
        catch
        {
            return true;
        }
    }
}

[HarmonyPatch(typeof(RelicModel), "get_Icon")]
[HarmonyPriority(Priority.Last)]
internal static class GuRelicIconPatch
{
    private static bool Prefix(RelicModel __instance, ref Texture2D __result)
    {
        try
        {
            if (__instance != null && GuIconDiskFallback.TryRelicIcon(__instance, out var tex))
            {
                __result = tex;
                return false;
            }
        }
        catch (Exception e)
        {
            GD.Print($"[遗物图标] Icon 前缀异常（放行）: {e.GetType().Name} {e.Message}");
        }
        return true;
    }
}

[HarmonyPatch(typeof(RelicModel), "get_IconOutline")]
[HarmonyPriority(Priority.Last)]
internal static class GuRelicIconOutlinePatch
{
    private static bool Prefix(RelicModel __instance, ref Texture2D __result)
    {
        try
        {
            if (__instance != null && GuIconDiskFallback.TryRelicOutline(__instance, out var tex))
            {
                __result = tex;
                return false;
            }
        }
        catch (Exception e)
        {
            GD.Print($"[遗物图标] IconOutline 前缀异常（放行）: {e.GetType().Name} {e.Message}");
        }
        return true;
    }
}

[HarmonyPatch(typeof(RelicModel), "get_BigIcon")]
[HarmonyPriority(Priority.Last)]
internal static class GuRelicBigIconPatch
{
    private static bool Prefix(RelicModel __instance, ref Texture2D __result)
    {
        try
        {
            if (__instance != null && GuIconDiskFallback.TryRelicBigIcon(__instance, out var tex))
            {
                __result = tex;
                return false;
            }
        }
        catch (Exception e)
        {
            GD.Print($"[遗物图标] BigIcon 前缀异常（放行）: {e.GetType().Name} {e.Message}");
        }
        return true;
    }
}

[HarmonyPatch(typeof(PowerModel), "get_Icon")]
internal static class GuPowerIconPatch
{
    private static bool Prefix(PowerModel __instance, ref Texture2D __result)
    {
        try
        {
            if (__instance != null && GuIconDiskFallback.TryPowerIcon(__instance, out var tex))
            {
                __result = tex;
                return false;
            }
        }
        catch (Exception e)
        {
            GD.Print($"[Power图标] Icon 前缀异常（放行）: {e.GetType().Name} {e.Message}");
        }
        return true;
    }
}
