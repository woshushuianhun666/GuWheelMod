// ★★R1068（2026-12-27）：皮肤切换器「体检 + 一键修」。
//
// 缘由（用户原话）：「并给玩家相应的问题疑问解答提示在我们 mod 设置界面，切换了皮肤容易产生的问题大汇总。
//   和如何解决和实现。」「我们的蛊界控制台遗物也要实现对应具体的功能。」
//
// 这个类是**唯一算法**：设置页「皮肤答疑」分区里的按钮、蛊界配置台遗物里的四个工具行，
// 都调这里的同一批函数 —— 一个事实只许一个算法，不要在 UI 里另写一份判断。
//
// 三条硬事实（都来自本机实测日志/实物，别凭印象改）：
//  ① 战斗立绘有两套机制并行：GuWheelMod 的「尊者手绘」（Harmony postfix 挂
//     CharacterModel.CreateVisuals）与 SkinSwitcher 的战斗帧皮（postfix 挂 NCreatureVisuals._Ready）。
//     顺序上手绘先建、SkinSwitcher 后覆盖 ⇒ 谁最后动手谁显形。
//  ② SkinSwitcher 的择优按「键名包含」打分（RoleOf 精确 4 / 节点名包含 3 / 祖先名包含 2），
//     所以 skin_choices.json 里一个角色键被写成 puni_1400211（target:"*" 只有 idle+hurt 两段）
//     就会把 36 帧手绘整条盖掉 —— 这是「进战斗变成谱尼/铁甲」的真因。
//  ③ 手绘读 mods\GuWheelMod\ZunzheFrames\<role>\*.png，要求存在 idle 段；
//     大爱（daai）曾经 png=0（只有 fx\ 特效目录），于是「继续用本体骨骼」。
using System;
using System.Collections.Generic;
using System.IO;
using Godot;

namespace GuZhenRenWujiGuzhenrenChar;

internal static class GuSkinDoctor
{
    private const string LogTag = "[皮肤体检] ";

    /// <summary>一位尊者的三套口径：游玩角色 ID / 手绘 role / 皮肤库里的 36 帧套 id。</summary>
    internal sealed class ZunSkin
    {
        internal string CharId = "";
        internal string Role = "";
        internal string SkinId = "";
        internal string Name = "";
    }

    /// <summary>12 位尊者。（Role=手绘目录名；SkinId=skin_choices.json 应当写成的值）</summary>
    internal static readonly ZunSkin[] Zuns = new ZunSkin[]
    {
        new() { CharId = "juyang_xian_zun_character",  Role = "juyang",   SkinId = "juyang_nianghua",  Name = "巨阳仙尊" },
        new() { CharId = "yuan_shi_xian_zun_character",Role = "yuanshi",  SkinId = "yuanshi_hand",     Name = "元始仙尊" },
        new() { CharId = "wuji_mo_zun_character",      Role = "wuji",     SkinId = "wuji_hand",        Name = "无极魔尊" },
        new() { CharId = "daotian_mo_zun_character",   Role = "daotian",  SkinId = "daotian_hand",     Name = "盗天魔尊" },
        new() { CharId = "kuangman_mo_zun_character",  Role = "kuangman", SkinId = "kuangman_hand",    Name = "狂蛮魔尊" },
        new() { CharId = "letu_xian_zun_character",    Role = "letu",     SkinId = "letu_hand",        Name = "乐土仙尊" },
        new() { CharId = "xingxiu_xian_zun_character", Role = "xingxiu",  SkinId = "xingxiu_nianghua", Name = "星宿仙尊" },
        new() { CharId = "yuanlian_xian_zun_character",Role = "yuanlian", SkinId = "yuanlian_hand",    Name = "元莲仙尊" },
        new() { CharId = "daai_xian_zun_character",    Role = "daai",     SkinId = "daai_nianghua",    Name = "大爱仙尊" },
        new() { CharId = "honglian_mo_zun_character",  Role = "honglian", SkinId = "honglian_v2",      Name = "红莲魔尊" },
        new() { CharId = "youhun_mo_zun_character",    Role = "youhun",   SkinId = "youhun_v2",        Name = "幽魂魔尊" },
        new() { CharId = "lian_tian_mo_zun_character", Role = "liantian", SkinId = "liantian_hand",    Name = "炼天魔尊" },
    };

    // ── 路径（与 GuCharArtIcon / GuCharArtSelectBg 同一口径：exe 目录 + mods）──
    internal static string ExeDir => Path.GetDirectoryName(OS.GetExecutablePath()) ?? ".";

    internal static string ModsDir => Path.Combine(ExeDir, "mods");

    internal static string SkinRoot => Path.Combine(ModsDir, "SkinSwitcher", "data", "skins");

    internal static string ChoicesFile =>
        Path.Combine(ModsDir, "SkinSwitcher", "data", "SkinSwitcher", "skin_choices.json");

    internal static string HandDrawnRoot => Path.Combine(ModsDir, "GuWheelMod", "ZunzheFrames");

    /// <summary>角色 ID → 皮肤键（去掉 _character，小写）。</summary>
    internal static string KeyOf(string charId)
    {
        string k = (charId ?? "").Trim().ToLowerInvariant();
        if (k.EndsWith("_character", StringComparison.Ordinal)) k = k.Substring(0, k.Length - 10);
        return k;
    }

    private static void Read(string path, out string text)
    {
        try { text = File.Exists(path) ? File.ReadAllText(path) : ""; }
        catch { text = ""; }
    }

    /// <summary>在 skin_choices.json 里找该键的 skinId（先精确键，再短键，最后通配 * 不算命中）。
    /// 注意：这是纯文本定位，不引 SkinSwitcher.dll —— 那份源码重建不动（45 个 cs 有 422 个编译错误，历史已知）。</summary>
    internal static string ChosenSkinId(string charId)
    {
        Read(ChoicesFile, out string raw);
        if (raw.Length == 0) return "";
        string k = KeyOf(charId);
        string v = FindChoice(raw, k);
        if (!string.IsNullOrEmpty(v)) return v;
        // 退一步：按 12 尊者的别名表逐个试（短键靠节点名包含得分 3，所以短键也算数）
        ZunSkin? hit = null;
        foreach (ZunSkin z in Zuns) if (KeyOf(z.CharId) == k) { hit = z; break; }
        if (hit != null)
            foreach (string alias in AliasesFor(hit.Role))
            {
                v = FindChoice(raw, alias);
                if (!string.IsNullOrEmpty(v)) return v;
            }
        // 再退：第一个下划线之前那段
        int cut = k.IndexOf('_');
        if (cut > 0)
        {
            v = FindChoice(raw, k.Substring(0, cut));
            if (!string.IsNullOrEmpty(v)) return v;
        }
        return "";
    }

    /// <summary>在 raw 里找 "key": { ... "skinId": "xxx" ... } —— 取该键所在对象里的 skinId。</summary>
    private static string FindChoice(string raw, string key)
    {
        if (string.IsNullOrEmpty(key)) return "";
        string pat = "\"" + key + "\"";
        int i = raw.IndexOf(pat, StringComparison.Ordinal);
        while (i >= 0)
        {
            int brace = raw.IndexOf('{', i + pat.Length);
            int close = brace >= 0 ? raw.IndexOf('}', brace) : -1;
            if (brace >= 0 && close > brace)
            {
                string body = raw.Substring(brace, close - brace + 1);
                int sid = body.IndexOf("\"skinId\"", StringComparison.Ordinal);
                if (sid >= 0)
                {
                    int c = body.IndexOf(':', sid);
                    int q1 = c >= 0 ? body.IndexOf('"', c) : -1;
                    int q2 = q1 >= 0 ? body.IndexOf('"', q1 + 1) : -1;
                    if (q1 >= 0 && q2 > q1) return body.Substring(q1 + 1, q2 - q1 - 1);
                }
            }
            i = raw.IndexOf(pat, i + pat.Length, StringComparison.Ordinal);
        }
        return "";
    }

    /// <summary>该皮肤的 kind（frames / spine / overlay / ""）。读 skins\&lt;id&gt;\skin.json。</summary>
    internal static string ChosenSkinKind(string charId)
    {
        string id = ChosenSkinId(charId);
        if (string.IsNullOrEmpty(id)) return "";
        return SkinKindOf(id);
    }

    internal static string SkinKindOf(string skinId)
    {
        try
        {
            string dir = Path.Combine(SkinRoot, skinId);
            string j = Path.Combine(dir, "skin.json");
            if (!File.Exists(j)) return "";
            string raw = File.ReadAllText(j);
            const string tag = "\"kind\"";
            int i = raw.IndexOf(tag, StringComparison.Ordinal);
            if (i < 0) return "";
            int q1 = raw.IndexOf('"', raw.IndexOf(':', i) + 1);
            int q2 = q1 >= 0 ? raw.IndexOf('"', q1 + 1) : -1;
            if (q1 < 0 || q2 <= q1) return "";
            return raw.Substring(q1 + 1, q2 - q1 - 1).Trim().ToLowerInvariant();
        }
        catch { return ""; }
    }

    private static int PngCount(string dir)
    {
        try
        {
            if (!Directory.Exists(dir)) return 0;
            return Directory.GetFiles(dir, "*.png", SearchOption.TopDirectoryOnly).Length;
        }
        catch { return 0; }
    }

    /// <summary>体检报告：玩家/我们自己看的那段文本（设置页与遗物面板共用）。</summary>
    internal static string Report()
    {
        var sb = new System.Text.StringBuilder();
        sb.AppendLine("蛊界皮肤体检（" + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + "）");
        sb.AppendLine("皮肤库：" + SkinRoot);
        sb.AppendLine("选择档：" + ChoicesFile);
        sb.AppendLine("手绘帧：" + HandDrawnRoot);

        int sets = 0, frameSets = 0;
        try
        {
            if (Directory.Exists(SkinRoot))
            {
                foreach (string d in Directory.GetDirectories(SkinRoot))
                {
                    if (!File.Exists(Path.Combine(d, "skin.json"))) continue;
                    sets++;
                    string id = Path.GetFileName(d);
                    if (SkinKindOf(id) == "frames") frameSets++;
                }
            }
        }
        catch { }
        sb.AppendLine();
        sb.AppendLine("① 皮肤库总量：" + sets + " 套（其中 kind=frames " + frameSets + " 套，kind=spine 见下）");

        int spine = 0;
        try
        {
            if (Directory.Exists(SkinRoot))
                foreach (string d in Directory.GetDirectories(SkinRoot))
                    if (File.Exists(Path.Combine(d, "skin.json")) && SkinKindOf(Path.GetFileName(d)) == "spine") spine++;
        }
        catch { }
        sb.AppendLine("   kind=spine（骨架/模型皮肤）套数 = " + spine +
                      (spine == 0 ? "　← 库里没有任何模型皮肤，所以「换模型」现在换不动（不是坏了）" : ""));

        sb.AppendLine();
        sb.AppendLine("② 十二尊者的选择档与手绘帧：");
        int badChoice = 0, badFrames = 0;
        foreach (ZunSkin z in Zuns)
        {
            string chosen = ChosenSkinId(z.CharId);
            string kind = string.IsNullOrEmpty(chosen) ? "" : SkinKindOf(chosen);
            int frames = PngCount(Path.Combine(HandDrawnRoot, z.Role));
            int skinFrames = PngCount(Path.Combine(SkinRoot, z.SkinId, "frames"));
            bool choiceOk = chosen == z.SkinId;
            bool framesOk = frames >= 30;
            if (!choiceOk) badChoice++;
            if (!framesOk) badFrames++;
            sb.AppendLine("   " + z.Name + "  role=" + z.Role +
                          "  选择=" + (string.IsNullOrEmpty(chosen) ? "(空)" : chosen) + (kind == "" ? "" : "/" + kind) +
                          (choiceOk ? " ✔" : " ✘应为 " + z.SkinId) +
                          "  手绘帧=" + frames + (framesOk ? " ✔" : " ✘缺失（皮肤套里有 " + skinFrames + " 张可补）"));
        }
        sb.AppendLine("   ⇒ 选择档不正确的：" + badChoice + " 位；手绘帧不足的：" + badFrames + " 位");
        sb.AppendLine("   点「一键修尊者皮肤」＝把 12 位的选择档写回各自 36 帧套（改前自动备份）；");
        sb.AppendLine("   点「一键补手绘帧」＝把皮肤套里的 36 张复制进 ZunzheFrames\\<role> 并改名 <role>_<动作>_<号>.png。");

        sb.AppendLine();
        sb.AppendLine("③ 常见现象对照（细节见模组设置页「皮肤答疑」分区）：");
        sb.AppendLine("   进战斗变成谱尼/铁甲 → 选择档被写成 puni_1400211（target:\"*\"，只有 idle+hurt 两段）→ 一键修尊者皮肤");
        sb.AppendLine("   战斗是本体骨骼、不是手绘 → ZunzheFrames 缺帧（大爱旧版 png=0）→ 一键补手绘帧");
        sb.AppendLine("   换肤没反应 → 面板要按「立即应用」，或该角色「身体跟随」被关（_body_<键>=false）");
        sb.AppendLine("   人物偏大/偏小/脚不落地 → skin.json 的 frames.height 建议 380~420（声明 700 会被按 384 落地）");
        sb.AppendLine("   换模型不生效 → 库里 0 套 spine；且被手绘接管的角色立绘节点是 Sprite2D 不是 SpineSprite（本轮已让手绘遇到 spine 皮肤自动让位）");

        GD.Print(LogTag + "报告已生成，行数=" + sb.Length);
        return sb.ToString();
    }

    /// <summary>把报告写到 user:// 与日志旁边，返回落盘路径（玩家可直接发给作者）。</summary>
    internal static string SaveReport()
    {
        string text = Report();
        string path = Path.Combine(OS.GetUserDataDir(), "gu_skin_doctor.txt");
        try { File.WriteAllText(path, text, new System.Text.UTF8Encoding(false)); }
        catch (Exception e) { GD.PrintErr(LogTag + "写报告失败: " + e.Message); }
        foreach (string line in text.Split('\n')) GD.Print(LogTag + line.TrimEnd('\r'));
        return path;
    }

    /// <summary>把 12 位尊者的选择档写回各自 36 帧套。返回改动键数。
    /// ★写档一律走 GuSkinBridge.SetSelected（SkinSwitcher 选择文件的唯一写入口），
    ///   这里只额外补 _body_ 身体跟随位（那批是 SkinSwitcher 的 meta 键，桥没有对应方法）。</summary>
    internal static int FixZunzheChoices()
    {
        string f = ChoicesFile;
        if (!File.Exists(f)) { GD.PrintErr(LogTag + "没找到 " + f); return 0; }
        try
        {
            File.Copy(f, f + ".bak_skindoctor_" + DateTime.Now.ToString("yyyyMMdd_HHmmss"), true);
        }
        catch { }

        int changed = 0;
        foreach (ZunSkin z in Zuns)
        {
            foreach (string k in AliasesFor(z.Role))
            {
                string cur = GuSkinBridge.GetSelected(k);
                if (cur == z.SkinId) continue;
                GuSkinBridge.SetSelected(k, z.SkinId);
                changed++;
            }
        }

        // 「身体跟随」对 12 位尊者打开（缺省是 true，但历史上被关过的要掰回来）
        try
        {
            string raw = File.ReadAllText(f);
            foreach (ZunSkin z in Zuns)
                foreach (string k in AliasesFor(z.Role))
                    raw = SetBoolFlag(raw, "_body_" + k, true);
            File.WriteAllText(f, raw, new System.Text.UTF8Encoding(false));
        }
        catch (Exception e) { GD.PrintErr(LogTag + "补身体跟随位失败: " + e.Message); }

        GD.Print(LogTag + "一键修尊者皮肤完成：改档 " + changed + " 个键，文件 " + f);
        return changed;
    }

    /// <summary>同一角色的所有键写法（短键 / 长键 / 中间带下划线的历史写法），改档时一起写。</summary>
    private static readonly Dictionary<string, string[]> AliasTable = new()
    {
        { "juyang",   new[] { "juyang", "juyang_xian_zun" } },
        { "yuanshi",  new[] { "yuanshi", "yuan_shi_xian_zun" } },
        { "wuji",     new[] { "wuji", "wuji_mo_zun", "wujimozun" } },
        { "daotian",  new[] { "daotian", "daotian_mo_zun", "dao_tian_mo_zun" } },
        { "kuangman", new[] { "kuangman", "kuangman_mo_zun" } },
        { "letu",     new[] { "letu", "letu_xian_zun" } },
        { "xingxiu",  new[] { "xingxiu", "xingxiu_xian_zun" } },
        { "yuanlian", new[] { "yuanlian", "yuanlian_xian_zun" } },
        { "daai",     new[] { "daai", "daai_xian_zun" } },
        { "honglian", new[] { "honglian", "honglian_mo_zun", "hong_lian_mo_zun" } },
        { "youhun",   new[] { "youhun", "youhun_mo_zun", "you_hun_mo_zun" } },
        { "liantian", new[] { "liantian", "liantian_mo_zun", "lian_tian_mo_zun" } },
    };

    internal static string[] AliasesFor(string role)
        => AliasTable.TryGetValue(role, out string[]? v) ? v : new[] { role };

    private static string SetBoolFlag(string raw, string key, bool value)
    {
        string pat = "\"" + key + "\":";
        int i = raw.IndexOf(pat, StringComparison.Ordinal);
        if (i < 0) return raw;
        int c = raw.IndexOf(':', i);
        if (c < 0) return raw;
        int p = c + 1;
        while (p < raw.Length && (raw[p] == ' ' || raw[p] == '\t' || raw[p] == '\r' || raw[p] == '\n')) p++;
        int end = p;
        while (end < raw.Length && (char.IsLetterOrDigit(raw[end]))) end++;
        if (end <= p) return raw;
        string cur = raw.Substring(p, end - p).ToLowerInvariant();
        string want = value ? "true" : "false";
        if (cur == want) return raw;
        if (cur != "true" && cur != "false") return raw;
        return raw.Substring(0, p) + want + raw.Substring(end);
    }

    /// <summary>把手绘帧目录补齐：从皮肤库里对应 36 帧套复制，并改名 &lt;role&gt;_&lt;动作&gt;_&lt;号&gt;.png。
    /// 手绘只要求「有 idle 段」，文件名前缀可有可无（BuildFramesFromDir 会剥 role_ 前缀）。</summary>
    internal static int FillHandDrawnFrames()
    {
        int copied = 0;
        foreach (ZunSkin z in Zuns)
        {
            try
            {
                string src = Path.Combine(SkinRoot, z.SkinId, "frames");
                string dst = Path.Combine(HandDrawnRoot, z.Role);
                if (!Directory.Exists(src)) continue;
                if (PngCount(dst) >= 30) continue;      // 已经齐了，不重复占空间
                Directory.CreateDirectory(dst);
                string backupNote = "";
                foreach (string file in Directory.GetFiles(src, "*.png", SearchOption.TopDirectoryOnly))
                {
                    string name = z.Role + "_" + Path.GetFileName(file);
                    string target = Path.Combine(dst, name);
                    if (File.Exists(target)) { backupNote = backupNote; continue; }
                    File.Copy(file, target, true);
                    copied++;
                }
                GD.Print(LogTag + "已补帧 " + z.Role + " ← " + src + "（" + copied + " 张）");
            }
            catch (Exception e) { GD.PrintErr(LogTag + "补帧失败 " + z.Role + ": " + e.Message); }
        }
        GD.Print(LogTag + "一键补手绘帧完成：共复制 " + copied + " 张 png");
        return copied;
    }

    /// <summary>打开皮肤库目录（给玩家看/自查用）。</summary>
    internal static void OpenSkinFolder()
    {
        try
        {
            string p = SkinRoot.Replace("\\", "/");
            OS.ShellOpen(p.StartsWith("/", StringComparison.Ordinal) ? "file://" + p : "file:///" + p);
            GD.Print(LogTag + "已请求打开皮肤库目录: " + SkinRoot);
        }
        catch (Exception e) { GD.PrintErr(LogTag + "打开目录失败: " + e.Message); }
    }
}
