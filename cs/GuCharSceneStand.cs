using System;
using System.Collections.Generic;
using System.IO;
using Godot;
using HarmonyLib;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Nodes.RestSite;
using MegaCrit.Sts2.Core.Nodes.Rooms;
using MegaCrit.Sts2.Core.Nodes.Screens.Shops;

namespace GuZhenRenWujiGuzhenrenChar;

/// <summary>
/// 静态立绘槽（<see cref="GuCharArt.SlotStatic"/>）的场景接管：篝火 + 商店。
///
/// <para>为什么只能"盖"不能"换"：本体这两处的角色是 Spine 骨骼动画
/// （<c>NRestSiteCharacter</c> / <c>NMerchantCharacter</c>，子节点 <c>GetClass()=="SpineSprite"</c>），
/// 我们没有原始 .skel/.atlas，也就无法替换骨骼数据。可行做法是把 SpineSprite 节点
/// <c>Visible=false</c>（不删、不动树结构，随时可逆），再挂一张自己的 <see cref="Sprite2D"/>。</para>
///
/// <para>为什么默认关：立绘要"站在地上"取决于锚点。锚点是我们按「底边中心对齐原点」
/// 假设出来的，实际可能偏，所以高度/XY 都做成配置项，先用默认值试，再按画面微调。</para>
/// </summary>
internal static class GuCharSceneStand
{
    private const string LogTag = "[角色美术·静态立绘] ";
    private const string NodeName = "__gu_stand";

    private static readonly Dictionary<string, Texture2D?> Cache = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// 动画帧缓存，键是 <c>role|action</c>。28 帧 × 256 宽约 11 MB，
    /// 连续进两次篝火不必重读盘；<see cref="Invalidate"/> 会一起清掉。
    /// </summary>
    private static readonly Dictionary<string, List<Texture2D>> FrameCache = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>FrameCache 的 LRU 顺序（头＝最近用过，尾＝最该淘汰）。见 <see cref="MaxFrameCacheEntries"/>。</summary>
    private static readonly LinkedList<string> FrameCacheOrder = new();

    /// <summary>
    /// 帧缓存条目上限。一个条目是一次「角色 × 动作」的全套帧，256 宽下 6~8 帧约 2.5~3.2 MB，
    /// 48 条封顶约 120~150 MB。为什么要有上限：商店一屏能同时站 4 个角色，玩家来回换动作、
    /// 换角色、反复进出商店/篝火，键是 <c>role|action</c>，不同组合会一直往里塞而旧条目永不释放，
    /// 长时间游玩会把内存慢慢吃满。淘汰时只丢引用不 Dispose——纹理可能正被 GuAnimSprite 播着，
    /// 交给 Godot 的引用计数回收才安全。
    /// </summary>
    private const int MaxFrameCacheEntries = 48;

    private static readonly HashSet<string> Warned = new(StringComparer.OrdinalIgnoreCase);

    private static bool FrameCacheTryGet(string key, out List<Texture2D>? frames)
    {
        if (FrameCache.TryGetValue(key, out frames))
        {
            // 命中就挪到表头（最近使用）
            if (FrameCacheOrder.Remove(key)) FrameCacheOrder.AddFirst(key);
            else FrameCacheOrder.AddFirst(key);
            return true;
        }
        frames = null;
        return false;
    }

    private static void FrameCachePut(string key, List<Texture2D>? frames)
    {
        if (frames == null) return;
        FrameCache[key] = frames;
        FrameCacheOrder.Remove(key);
        FrameCacheOrder.AddFirst(key);

        while (FrameCacheOrder.Count > MaxFrameCacheEntries)
        {
            string? stale = FrameCacheOrder.Last?.Value;
            if (string.IsNullOrEmpty(stale)) break;
            FrameCacheOrder.RemoveLast();
            FrameCache.Remove(stale!);
        }
    }

    /// <summary>总开关：关着就什么都不做，连图都不找。</summary>
    internal static bool Enabled => GuModSettings.CharArtStaticEnabled;

    /// <summary>
    /// 在 <paramref name="host"/> 里接管角色立绘。命中返回 true（调用方可用于打日志）。
    /// <paramref name="idEntry"/> 是角色 Id.Entry 长名（如 <c>wuji_mo_zun_character</c>），
    /// 内部会归一成 slug（<c>wuji</c>）。
    /// </summary>
    internal static bool TryApply(Node2D? host, string? idEntry, string sceneTag)
    {
        if (!Enabled) return false;
        if (host == null || !GodotObject.IsInstanceValid(host)) return false;

        string role = GuCharArt.NormalizeRoleKey(idEntry);
            string roleRaw = GuCharArt.NormalizeRoleKeyKeepUnderscore(idEntry);
            if (roleRaw.Length == 0) roleRaw = role;
        if (role.Length == 0) return false;

        try
        {
            // 动画优先：ca_anim_fps > 0 且帧目录里 idle 有多帧，就走循环播片，不再用单张静止图
            if (GuModSettings.CharArtAnimFps > 0 && TryAnimate(host, roleRaw, role, sceneTag)) return true;

            Texture2D? tex = Resolve(role, roleRaw);
            if (tex == null) return false;

            // 重复进场景保护：已经挂过就直接更新贴图/几何，不再隐藏第二次、不再重复 AddChild
            if (host.GetNodeOrNull<Sprite2D>(NodeName) is Sprite2D exist && GodotObject.IsInstanceValid(exist))
            {
                exist.Texture = tex;
                ApplyGeometry(host, exist, tex);
                return true;
            }

            int hidden = 0;
            foreach (Node child in host.GetChildren())
            {
                if (child is Node2D n2 && n2.GetClass() == "SpineSprite" && n2.Visible)
                {
                    n2.Visible = false;
                    hidden++;
                }
            }

            var sp = new Sprite2D
            {
                Name = NodeName,
                Texture = tex,
                Centered = false,        // 自己按「底边中心 = 原点」摆，不靠引擎居中
                ZIndex = 1,
            };
            host.AddChild(sp);
            ApplyGeometry(host, sp, tex);

            if (Warned.Add("applied:" + sceneTag + ":" + role))
                GD.Print(LogTag + sceneTag + " 接管 " + role + "（隐藏 Spine " + hidden
                         + " 个，贴图 " + tex.GetWidth() + "×" + tex.GetHeight()
                         + "，目标高 " + GuModSettings.CharArtStaticHeight + "）");
            return true;
        }
        catch (Exception e)
        {
            if (Warned.Add("err:" + role))
                GD.PrintErr(LogTag + sceneTag + " 接管失败（" + role + "）：" + e.Message);
            return false;
        }
    }

    /// <summary>
    /// 按「底边中心锚在原点」摆放：等比缩放到目标高度，水平居中。
    ///
    /// <para>高度优先用场景自带的 <c>%Hitbox</c> 量出来（那是本体给角色划的可点击区，
    /// 天然等于"角色在画面里占地多大"），量不到才退回配置项 <c>ca_static_h</c>。
    /// 用户把 <c>ca_static_h</c> 调离默认 260，说明他手动指定了，尊重手动值。</para>
    /// </summary>
    private static void ApplyGeometry(Node2D host, Sprite2D sp, Texture2D tex)
    {
        Vector2 size = tex.GetSize();
        if (size.Y <= 0f) return;

        float target = GuModSettings.CharArtStaticHeight;
        float anchorX = 0f;
        float anchorY = 0f;

        bool userTouched = target > 0.5f && Mathf.Abs(target - DefaultHeight) > 0.5f;
        if (!userTouched)
        {
            if (MeasureHitbox(host, out float w, out float h, out float cx, out float bottom)
                && h >= 120f && h <= 900f)
            {
                target = h;
                anchorX = cx;
                anchorY = bottom;
                if (Warned.Add("measure:" + host.GetInstanceId()))
                    GD.Print(LogTag + "按 %Hitbox 量到 w=" + Mathf.Round(w) + " h=" + Mathf.Round(h)
                             + " 中心x=" + Mathf.Round(cx) + " 底y=" + Mathf.Round(bottom)
                             + " → 目标高 " + Mathf.Round(target));
            }
            else if (Warned.Add("nomeasure:" + host.GetInstanceId()))
            {
                // 商店的 NMerchantCharacter 是裸 Node2D（反编译 131 行，只有 PlayAnimation 和 GetChild(0) 的 Spine），
                // 没有 %Hitbox / ControlRoot，量不到尺寸。这时退回默认高、贴到节点原点。
                // 位置准不准取决于该场景把原点放在脚下还是中心 —— 不准就用 ca_static_x / ca_static_y 微调。
                GD.Print(LogTag + "量不到 %Hitbox（" + host.GetClass() + " 无 Hitbox/ControlRoot 子节点），"
                         + "退回默认高 " + Mathf.Round(DefaultHeight) + "、贴节点原点；位置偏了用 ca_static_x/y 调");
            }
        }

        // ★R1049：Z 轴（缩放）。X/Y 是位移，Z 是整体放大缩小，玩家在本体设置界面「皮肤调节」页自调。
        //   以底边中心为锚，所以放大/缩小后人仍然站在地上，不会飘起来。
        float z = GuModSettings.CharArtStaticZ / 100f;
        if (z <= 0.01f) z = 1f;

        float k = target / size.Y * z;
        sp.Scale = new Vector2(k, k);
        sp.Position = new Vector2(
            anchorX - size.X * k * 0.5f + GuModSettings.CharArtStaticX,
            anchorY - size.Y * k + GuModSettings.CharArtStaticY);
    }

    /// <summary>配置项默认值（与 GuModSettings / 配置台 / 设置页三处保持一致）。</summary>
    private const float DefaultHeight = 260f;

    /// <summary>
    /// 量场景自带的可点击区：篝火是 <c>%Hitbox</c>，商店是 <c>%Hitbox</c> 或 <c>ControlRoot</c>。
    /// 只读 rect，不改任何属性。
    /// </summary>
    private static bool MeasureHitbox(Node2D host, out float w, out float h, out float cx, out float bottom)
    {
        w = h = cx = bottom = 0f;
        try
        {
            Control? box = host.GetNodeOrNull<Control>("%Hitbox")
                           ?? host.GetNodeOrNull<Control>("Hitbox")
                           ?? host.GetNodeOrNull<Control>("%ControlRoot")
                           ?? host.GetNodeOrNull<Control>("ControlRoot");
            if (box == null) return false;

            Rect2 r = new(box.Position, box.Size);
            if (r.Size.X <= 1f || r.Size.Y <= 1f) return false;

            w = r.Size.X;
            h = r.Size.Y;
            cx = r.Position.X + r.Size.X * 0.5f;
            bottom = r.Position.Y + r.Size.Y;
            return true;
        }
        catch
        {
            return false;
        }
    }

    /// <summary>
    /// 三级阶梯找图：
    /// ① guwheel_char_art.json 的 <c>static</c> 槽（用户显式指定，优先）
    /// ② ZunzheFrames\&lt;role&gt;\idle 首帧（65 个角色都有，两种命名都兼容）
    /// ③ char_icons\&lt;role&gt;.png（256×256 方图，糊但一定有）
    /// </summary>
    /// <summary>
    /// 在 <c>ZunzheFrames</c> 下找角色目录，按可靠性依次试三个名字：
    /// <list type="number">
    ///   <item><c>roleRaw</c>（只去后缀、保留下划线）—— 对 <c>an_3591</c> / <c>daotian</c> 都成立</item>
    ///   <item><c>role</c>（下划线也删掉）—— 对 json 的 slug 风格目录成立</item>
    ///   <item><c>roleRaw</c> 的第一段 —— 兜住 idEntry 带 <c>_mo_zun</c> / <c>_xian_zun</c> 但没带 <c>_character</c> 的情况</item>
    /// </list>
    /// 三个都不存在返回 null。
    /// </summary>
    private static string? FindFramesDir(string modDir, string roleRaw, string role)
    {
        string root = Path.Combine(modDir, "ZunzheFrames");
        if (!Directory.Exists(root)) return null;

        foreach (string name in new[] { roleRaw, role, roleRaw.Split('_')[0] })
        {
            if (string.IsNullOrEmpty(name)) continue;
            string d = Path.Combine(root, name);
            if (Directory.Exists(d)) return d;
        }

        // 最后兜底：目录名前缀匹配（找 ZunzheFrames 下以 roleRaw 开头的那一个）
        try
        {
            foreach (string d in Directory.GetDirectories(root))
            {
                string leaf = Path.GetFileName(d).ToLowerInvariant();
                if (leaf.StartsWith(roleRaw, StringComparison.Ordinal) || roleRaw.StartsWith(leaf, StringComparison.Ordinal))
                {
                    GD.Print(LogTag + "帧目录按前缀匹配到 " + leaf + "（roleRaw=" + roleRaw + "）");
                    return d;
                }
            }
        }
        catch { }

        return null;
    }

    private static Texture2D? Resolve(string role, string roleRaw)
    {
        // ① json 槽
        string? p = GuCharArt.TryGet(role, GuCharArt.SkinOf(role), GuCharArt.SlotStatic);
        if (!string.IsNullOrEmpty(p))
        {
            p = GuCharArt.Normalize(p);
            Texture2D? byJson = Load(p);
            if (byJson != null) return byJson;
        }

        string modDir = Path.Combine(Path.GetDirectoryName(OS.GetExecutablePath()) ?? ".", "mods", "GuWheelMod");

        // ② ZunzheFrames\<role>\idle 首帧
        string? framesDir = FindFramesDir(modDir, roleRaw, role);
        if (framesDir != null)
        {
            string? first = FirstIdleFrame(framesDir, roleRaw);
            if (!string.IsNullOrEmpty(first))
            {
                Texture2D? byFrame = Load("file:" + first);
                if (byFrame != null) return byFrame;
            }
        }

        // ③ char_icons\<role>.png
        //    ★这一步只接受「竖图」。char_icons 里绝大多数是 256×256 的头像，方形图拉到 260 高
        //    会变成一张糊脸贴在篝火旁，很难看。所以加一道长宽比闸门：宽/高 > 0.9 一律不认。
        string icon = Path.Combine(modDir, "char_icons", roleRaw + ".png");
        if (File.Exists(icon))
        {
            Texture2D? byIcon = Load("file:" + icon);
            if (byIcon != null)
            {
                int w = byIcon.GetWidth(), h = byIcon.GetHeight();
                if (h > 0 && (double)w / h <= 0.9) return byIcon;
                if (Warned.Add("sq:" + role))
                    GD.Print(LogTag + roleRaw + " char_icons 那张是 " + w + "×" + h + "（宽高比 "
                             + Math.Round((double)w / h, 2) + " > 0.9，按方形头像处理），不当立绘用");
            }
        }

        if (Warned.Add("miss:" + role))
            GD.Print(LogTag + role + " 三级阶梯都没找到图（json static 槽 / ZunzheFrames / char_icons 均缺）");
        return null;
    }

    /// <summary>
    /// 动画接管：把帧目录里 idle 的全部帧读进来，挂一个 <see cref="GuAnimSprite"/> 循环播。
    /// 帧数 &lt; 2 或目录不存在返回 false，让调用方回落到静止图。
    /// </summary>
    private static bool TryAnimate(Node2D host, string roleRaw, string role, string sceneTag)
    {
        string modDir = Path.Combine(Path.GetDirectoryName(OS.GetExecutablePath()) ?? ".", "mods", "GuWheelMod");
        string? dir = FindFramesDir(modDir, roleRaw, role);
        if (dir == null) return false;

        string action = GuModSettings.CharArtAnimAction;
        string cacheKey = roleRaw + "|" + action;
        if (!FrameCacheTryGet(cacheKey, out List<Texture2D>? frames))
        {
            List<string> paths = FramesOf(dir, roleRaw, action);
            // 选的这个动作该角色没有帧（比如普通角色没有 cast / ult），回落 idle
            if (paths.Count < 2 && !action.Equals("idle", StringComparison.OrdinalIgnoreCase))
            {
                cacheKey = roleRaw + "|idle";
                if (!FrameCacheTryGet(cacheKey, out frames))
                {
                    paths = FramesOf(dir, roleRaw, "idle");
                    frames = LoadFrames(paths, 256);
                    FrameCachePut(cacheKey, frames);
                }
            }
            else
            {
                frames = LoadFrames(paths, 256);
                FrameCachePut(cacheKey, frames);
            }
        }
        if (frames == null || frames.Count < 2) return false;

        // 已经在播就只更新速度，不重建
        if (host.GetNodeOrNull<GuAnimSprite>(NodeName) is GuAnimSprite exist && GodotObject.IsInstanceValid(exist))
        {
            exist.Fps = GuModSettings.CharArtAnimFpsEffective;
            ApplyGeometry(host, exist, exist.Texture);
            return true;
        }

        int hidden = 0;
        foreach (Node child in host.GetChildren())
        {
            if (child is Node2D n2 && n2.GetClass() == "SpineSprite" && n2.Visible)
            {
                n2.Visible = false;
                hidden++;
            }
        }

        var sp = new GuAnimSprite
        {
            Name = NodeName,
            Centered = false,
            ZIndex = 1,
            Fps = GuModSettings.CharArtAnimFpsEffective,
        };
        sp.SetFrames(frames);
        host.AddChild(sp);
        ApplyGeometry(host, sp, frames[0]);

        if (Warned.Add("anim:" + sceneTag + ":" + role))
            GD.Print(LogTag + sceneTag + " 接管 " + role + "（动画 " + frames.Count + " 帧 @ "
                     + GuModSettings.CharArtAnimFpsEffective + " fps，动作 " + action + "，隐藏 Spine " + hidden
                     + " 个，约 " + Math.Round(frames.Count * (double)frames[0].GetWidth() * frames[0].GetHeight() * 4 / 1048576.0, 1)
                     + " MB/角色）");
        return true;
    }

    /// <summary>
    /// 在帧目录里找出某个动作的全部帧，按帧号升序。兼容 <c>idle_01.png</c> 与 <c>&lt;role&gt;_idle_01.png</c> 两种命名。
    /// 帧目录里普通角色是 <c>idle</c>/<c>attack1</c>/<c>attack2</c> 三套，尊者多一套 <c>&lt;role&gt;_idle</c> 前缀。
    /// </summary>
    private static List<string> FramesOf(string dir, string role, string action)
    {
        var found = new List<(int idx, string path)>();
        try
        {
            foreach (string f in Directory.GetFiles(dir, "*.png", SearchOption.TopDirectoryOnly))
            {
                string stem = Path.GetFileNameWithoutExtension(f);
                string body = stem.StartsWith(role + "_", StringComparison.OrdinalIgnoreCase)
                    ? stem.Substring(role.Length + 1)
                    : stem;

                int cut = body.LastIndexOf('_');
                if (cut <= 0) continue;

                string act = body.Substring(0, cut);
                if (!act.Equals(action, StringComparison.OrdinalIgnoreCase)) continue;
                if (!int.TryParse(body.Substring(cut + 1), out int idx)) continue;

                found.Add((idx, f));
            }
            found.Sort((a, b) => a.idx.CompareTo(b.idx));
        }
        catch (Exception e)
        {
            if (Warned.Add("frames:" + dir)) GD.PrintErr(LogTag + "扫帧目录失败 " + dir + "：" + e.Message);
        }

        var paths = new List<string>(found.Count);
        foreach ((int _, string p) in found) paths.Add(p);
        return paths;
    }

    /// <summary>
    /// 把一串帧路径读成贴图。动画模式下降采样到宽度 ≤ <paramref name="maxW"/>：
    /// 512×768 的原帧一张就 1.5 MB，28 帧 42 MB，商店 4 人同时在场会把内存吃满，
    /// 缩到 256 宽后一张约 0.4 MB，画面上看不出差别（目标显示高本来才 260 px）。
    /// </summary>
    private static List<Texture2D> LoadFrames(List<string> paths, int maxW)
    {
        // 帧多的时候再降一档：attack1 最多 108 帧，256 宽一张约 393 KB，
        // 108 帧就是 42 MB；商店一次可能同时站 4 个玩家，必须压到 128 宽（约 10 MB/人）。
        if (paths.Count > 40) maxW = Math.Min(maxW, 128);

        var list = new List<Texture2D>(paths.Count);
        foreach (string p in paths)
        {
            try
            {
                Image? img = Image.LoadFromFile(p);
                if (img == null) continue;

                if (img.GetWidth() > maxW && img.GetWidth() > 0)
                {
                    int nw = maxW;
                    int nh = Math.Max(1, (int)Math.Round(img.GetHeight() * (double)maxW / img.GetWidth()));
                    img.Resize(nw, nh, Image.Interpolation.Bilinear);
                }
                list.Add(ImageTexture.CreateFromImage(img));
            }
            catch (Exception e)
            {
                if (Warned.Add("frame:" + p)) GD.PrintErr(LogTag + "读帧失败 " + p + "：" + e.Message);
            }
        }
        return list;
    }

    /// <summary>在帧目录里找 idle 动作的第 1 帧，兼容 <c>idle_01.png</c> 与 <c>&lt;role&gt;_idle_01.png</c>。</summary>
    private static string? FirstIdleFrame(string dir, string role)
    {
        try
        {
            string[] files = Directory.GetFiles(dir, "*.png", SearchOption.TopDirectoryOnly);
            string? best = null;
            int bestFrame = int.MaxValue;

            foreach (string f in files)
            {
                string stem = Path.GetFileNameWithoutExtension(f);
                string body = stem.StartsWith(role + "_", StringComparison.OrdinalIgnoreCase)
                    ? stem.Substring(role.Length + 1)
                    : stem;

                int cut = body.LastIndexOf('_');
                if (cut <= 0) continue;

                string action = body.Substring(0, cut);
                if (!action.Equals("idle", StringComparison.OrdinalIgnoreCase)) continue;

                string numPart = body.Substring(cut + 1);
                if (!int.TryParse(numPart, out int idx)) continue;

                if (idx < bestFrame) { bestFrame = idx; best = f; }
            }
            return best;
        }
        catch (Exception e)
        {
            if (Warned.Add("scan:" + dir)) GD.PrintErr(LogTag + "扫帧目录失败 " + dir + "：" + e.Message);
            return null;
        }
    }

    /// <summary>支持三种前缀：<c>res://</c>（pck 内）、<c>icon:</c>（char_icons 目录）、<c>file:</c>（任意绝对路径）。</summary>
    private static Texture2D? Load(string path)
    {
        if (string.IsNullOrWhiteSpace(path)) return null;
        if (Cache.TryGetValue(path, out Texture2D? cached)) return cached;

        Texture2D? tex = null;
        try
        {
            if (path.StartsWith("res://", StringComparison.Ordinal))
            {
                if (ResourceLoader.Exists(path)) tex = GD.Load<Texture2D>(path);
            }
            else
            {
                // 按实际前缀切，不写死 5（"icon:" / "file:" 都恰好 5 字符只是巧合）
                int sc = path.IndexOf(':');
                string body = sc >= 0 ? path.Substring(sc + 1) : path;
                string fp;
                if (path.StartsWith("icon:", StringComparison.Ordinal))
                    fp = Path.Combine(Path.GetDirectoryName(OS.GetExecutablePath()) ?? ".", "mods", "GuWheelMod", "char_icons", body);
                else if (path.StartsWith("file:", StringComparison.Ordinal))
                    fp = body;
                else
                    fp = path;   // 裸绝对路径也认

                if (File.Exists(fp))
                {
                    Image? img = Image.LoadFromFile(fp);
                    if (img != null) tex = ImageTexture.CreateFromImage(img);
                }
                else if (Warned.Add(path))
                {
                    GD.PrintErr(LogTag + "文件不存在：" + fp);
                }
            }
        }
        catch (Exception e)
        {
            if (Warned.Add("load:" + path)) GD.PrintErr(LogTag + "加载失败 " + path + "：" + e.Message);
        }

        Cache[path] = tex;
        return tex;
    }

    /// <summary>丢掉缓存（改完 json 热重载用）。</summary>
    internal static void Invalidate()
    {
        Cache.Clear();
        FrameCache.Clear();
        FrameCacheOrder.Clear();
        Warned.Clear();
    }
}

/// <summary>
/// 会自己播片的 Sprite2D。帧全部预先读进内存（已降采样到 256 宽，一张约 0.4 MB），
/// <see cref="_Process"/> 里按 <see cref="Fps"/> 推进，到头回绕。
///
/// <para>为什么不直接改 <c>Texture</c> 而是继承：Godot 的 C# 节点要收 <c>_Process</c>
/// 必须自己有这个方法，往已有 Sprite2D 上挂脚本在纯 C# 里做不到。</para>
/// </summary>
internal partial class GuAnimSprite : Sprite2D
{
    internal float Fps = 0f;

    private List<Texture2D> _frames = new();
    private int _i;
    private float _acc;

    internal void SetFrames(List<Texture2D> frames)
    {
        _frames = frames ?? new List<Texture2D>();
        _i = 0;
        _acc = 0f;
        if (_frames.Count > 0) Texture = _frames[0];
    }

    public override void _Process(double delta)
    {
        if (_frames.Count < 2 || Fps <= 0f) return;

        float step = 1f / Fps;
        _acc += (float)delta;
        if (_acc < step) return;

        _acc -= step;
        if (_acc > step * 3f) _acc = 0f;   // 卡顿后别追帧
        _i = (_i + 1) % _frames.Count;
        Texture = _frames[_i];
    }
}

/// <summary>
/// 篝火：<c>NRestSiteCharacter._Ready</c> 之后接管。<c>Player</c> 是 public 属性，直接取 Id.Entry。
/// </summary>
[HarmonyPatch(typeof(NRestSiteCharacter), "_Ready")]
internal static class GuRestSiteStandPatch
{
    private static void Postfix(NRestSiteCharacter __instance)
    {
        try
        {
            if (__instance == null) return;
            GuCharSceneStand.TryApply(__instance, __instance.Player?.Character?.Id.Entry, "篝火");
        }
        catch (Exception e)
        {
            GD.PrintErr("[角色美术·静态立绘] 篝火补丁异常（已忽略）：" + e.Message);
        }
    }
}

/// <summary>
/// 商店：<c>NMerchantRoom.AfterRoomIsLoaded</c> 之后接管。
/// 这个方法里按 <c>_players</c> 顺序创建 <c>NMerchantCharacter</c> 并填进 <c>PlayerVisuals</c>，
/// 所以下标天然一一对应；<c>_players</c> 是 protected readonly，用 Harmony 的字段引用读。
/// </summary>
[HarmonyPatch(typeof(NMerchantRoom), "AfterRoomIsLoaded")]
internal static class GuMerchantStandPatch
{
    private static readonly AccessTools.FieldRef<NMerchantRoom, List<Player>> PlayersRef =
        AccessTools.FieldRefAccess<NMerchantRoom, List<Player>>("_players");

    private static void Postfix(NMerchantRoom __instance)
    {
        try
        {
            if (__instance == null) return;
            if (!GuCharSceneStand.Enabled) return;

            List<Player>? players = PlayersRef(__instance);
            IReadOnlyList<NMerchantCharacter> visuals = __instance.PlayerVisuals;
            if (players == null || visuals == null) return;

            int n = Math.Min(players.Count, visuals.Count);
            for (int i = 0; i < n; i++)
            {
                NMerchantCharacter? mc = visuals[i];
                Player? pl = players[i];
                if (mc == null || pl == null) continue;
                GuCharSceneStand.TryApply(mc, pl.Character?.Id.Entry, "商店");
            }
        }
        catch (Exception e)
        {
            GD.PrintErr("[角色美术·静态立绘] 商店补丁异常（已忽略）：" + e.Message);
        }
    }
}
