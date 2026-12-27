// ─────────────────────────────────────────────────────────────
//  GuMonsterLoc —— 怪物名运行时注入（R579 · 2026-12-20）
//  ⚠ 本文件由 04_工具\生成_怪物名注入.py 生成，改请改脚本或改源表后重跑。
//  源表：D:\DoubaoMod\99_日志与交接\盘点_20261219_R528_54皮肤名统一.md
//
//  为什么要在运行时注入，而不是只靠 pck 里的 monsters.json：
//    ① loc 表在切语言时会被整体重建，注入能覆盖"切语言后名字变回 key"；
//    ② pck 里 monsters.json 只要漏一条，怪物头顶就显示 `TIAN_3914` 这种 Entry 或英文原名，
//       玩家看到的就是"名字是代码/英文"；
//    ③ MergeWith 是本体公开 API（GuLianPanel 同款），不动 784MB 的 pck。
//
//  口径：默认「人物名」（乐土仙尊·天道，与皮肤面板 R528 的 game 内怪物名一致）；
//        想改成「人物名（精灵名）」（乐土仙尊·天道（天使之佑·朝颜））
//        ⇒ 在 %APPDATA%\SlayTheSpire2\ 下建空文件 gu_monster_name_full.txt 后重启游戏。
// ─────────────────────────────────────────────────────────────
#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using Godot;
using MegaCrit.Sts2.Core.Localization;

namespace GuZhenRenWujiGuzhenrenChar;

/// <summary>把 54 修士 + 10 尊者 + 古人/蛊化兽 的中文名注入本体 monsters 表（幂等、失败不外抛）。</summary>
internal static class GuMonsterLoc
{
    private const string Tag = "[怪物名] ";
    private const string Table = "monsters";
    private const string FullFlag = "gu_monster_name_full.txt";
    /// <summary>用一条一定会被查的名字做探针：存在即说明注入生效。</summary>
    private const string ProbeKey = "TIAN_3914.name";

    private static int _state;   // 0 未试 / 1 成功 / 2 失败
    private static bool _full;

    /// <summary>注入是否已生效。</summary>
    internal static bool Ready => _state == 1;

    /// <summary>幂等注入。切语言重建表后探针会失效 ⇒ 自动重注入。</summary>
    internal static void EnsureInjected()
    {
        try
        {
            LocManager? lm = LocManager.Instance;
            if (lm is null) return;

            bool full = false;
            try { full = File.Exists(ProjectSettings.GlobalizePath("user://" + FullFlag)); } catch { }

            if (_state == 1 && _full == full && LocString.Exists(Table, ProbeKey)) return;

            Dictionary<string, string> dict = full ? FullTable() : PlainTable();
            lm.GetTable(Table).MergeWith(dict);
            _full = full;

            bool ok = LocString.Exists(Table, ProbeKey);
            _state = ok ? 1 : 2;
            GD.Print(Tag + "注入 " + dict.Count + " 条，生效=" + ok
                     + "，口径=" + (full ? "人物名（精灵名）" : "人物名"));
        }
        catch (Exception e)
        {
            _state = 2;
            GD.PrintErr(Tag + "注入失败: " + e.Message);
        }
    }

    /// <summary>
    /// 按裸 ID 查中文名：传 <c>zhou_4219</c> / <c>ZHOU_4219</c> 都行（大小写不敏感，自动补 <c>.name</c>）。
    /// 查不到返回空串，不抛异常。给设置页「皮肤包 · 角色换肤」把拼音 target 键显示成中文用（R1052）。
    /// </summary>
    internal static string CnNameOf(string id)
    {
        if (string.IsNullOrWhiteSpace(id)) return "";
        try
        {
            Dictionary<string, string> t = PlainTable();
            string k = id.Trim().ToUpperInvariant() + ".name";
            return t.TryGetValue(k, out string? v) && !string.IsNullOrWhiteSpace(v) ? v : "";
        }
        catch
        {
            return "";
        }
    }

    /// <summary>「人物名」口径（默认）。</summary>
    private static Dictionary<string, string> PlainTable() => new Dictionary<string, string>
    {
            ["GU_DAO_TIAN_ZUN_MONSTER.name"] = "盗天魔尊",
            ["GU_HONG_LIAN_ZUN_MONSTER.name"] = "红莲魔尊",
            ["GU_JU_YANG_ZUN_MONSTER.name"] = "巨阳仙尊",
            ["GU_KUANG_MAN_ZUN_MONSTER.name"] = "狂蛮魔尊",
            ["GU_LE_TU_ZUN_MONSTER.name"] = "乐土仙尊",
            ["GU_WU_JI_ZUN_MONSTER.name"] = "无极魔尊",
            ["GU_XING_XIU_ZUN_MONSTER.name"] = "星宿仙尊",
            ["GU_YOU_HUN_ZUN_MONSTER.name"] = "幽魂魔尊",
            ["GU_YUAN_LIAN_ZUN_MONSTER.name"] = "元莲仙尊",
            ["GU_YUAN_SHI_ZUN_MONSTER.name"] = "元始仙尊",
            ["GU_GUREN_PET.name"] = "古人",
            ["GU_YAO_SHOU_MONSTER.name"] = "蛊化兽",
            ["TIAN_3914.name"] = "乐土仙尊·天道",
            ["REN_4840.name"] = "沈伤",
            ["YU_3808.name"] = "盗天魔尊·宇道",
            ["ZHOU_4219.name"] = "红莲魔尊",
            ["LV_4209.name"] = "无极魔尊",
            ["JIN_4643.name"] = "陶铸",
            ["HUAN_4208.name"] = "七幻魔仙",
            ["MENG_4442.name"] = "大梦仙尊",
            ["ZHI_3465.name"] = "星宿仙尊·智道",
            ["XING_4677.name"] = "星宿仙尊·星道",
            ["YUE_3227.name"] = "傲雪、凌梅",
            ["MEI_4372.name"] = "章丽",
            ["QING_3816.name"] = "情道蛊仙",
            ["XIN_4221.name"] = "华语老仙",
            ["ZHEN_3459.name"] = "乐土仙尊·阵道",
            ["SHA_4412.name"] = "肥娘子",
            ["LIAN_4484.name"] = "古月方源",
            ["JIN_3858.name"] = "秦鼎菱",
            ["MU_4635.name"] = "元莲仙尊·木道",
            ["SHUI_3942.name"] = "水妮",
            ["TU_4345.name"] = "乐土仙尊·土道",
            ["YAN_4908.name"] = "厉煌",
            ["YUN_3866.name"] = "华彩云",
            ["BING_3437.name"] = "冰晶仙王",
            ["XUE_4823.name"] = "雪胡老祖",
            ["LEI_4706.name"] = "雷鬼真君",
            ["FENG_4969.name"] = "武庸",
            ["YIN_4462.name"] = "凤九歌",
            ["HUA_4603.name"] = "元莲仙尊·画道",
            ["TOU_2724.name"] = "盗天魔尊·偷道",
            ["YUNSHU_4599.name"] = "巨阳仙尊·运道",
            ["QI_4061.name"] = "元始仙尊·气道",
            ["NU_4433.name"] = "元始仙尊·奴道",
            ["XUEYE_4593.name"] = "巨阳仙尊·血道",
            ["GU_3343.name"] = "沈桀骜",
            ["HUN_3488.name"] = "幽魂魔尊·魂道",
            ["LI_3267.name"] = "狂蛮魔尊·力道",
            ["BIANHUA_4247.name"] = "狂蛮魔尊·变化道",
            ["SHA_3932.name"] = "幽魂魔尊·杀道",
            ["JIAN_4388.name"] = "薄青、林剑行",
            ["DAO9_4081.name"] = "刀九郎",
            ["QIANG_3487.name"] = "袁让尊",
            ["BING_3247.name"] = "车尾",
            ["DAN_4173.name"] = "阮丹",
            ["SHI_4863.name"] = "幽魂魔尊、龙鳄兽人",
            ["DU_4053.name"] = "容婆",
            ["GUANG_3456.name"] = "佑天光、光帝君",
            ["AN_3591.name"] = "左夜灰",
            ["YING_3623.name"] = "李君影",
            ["XU_3865.name"] = "不真子",
            ["FEIXING_3380.name"] = "陈振翅、步飞烟",
            ["YINYANG_4872.name"] = "巨阳仙尊·阴阳道",
            ["SHENGSI_4482.name"] = "生死仙窍",
            ["CHENGBAI_4915.name"] = "不败福地",
            ["TIAN_3914.moves.SEER_54_TURN.title"] = "修士连招",
            ["REN_4840.moves.SEER_54_TURN.title"] = "修士连招",
            ["YU_3808.moves.SEER_54_TURN.title"] = "修士连招",
            ["ZHOU_4219.moves.SEER_54_TURN.title"] = "修士连招",
            ["LV_4209.moves.SEER_54_TURN.title"] = "修士连招",
            ["JIN_4643.moves.SEER_54_TURN.title"] = "修士连招",
            ["HUAN_4208.moves.SEER_54_TURN.title"] = "修士连招",
            ["MENG_4442.moves.SEER_54_TURN.title"] = "修士连招",
            ["ZHI_3465.moves.SEER_54_TURN.title"] = "修士连招",
            ["XING_4677.moves.SEER_54_TURN.title"] = "修士连招",
            ["YUE_3227.moves.SEER_54_TURN.title"] = "修士连招",
            ["MEI_4372.moves.SEER_54_TURN.title"] = "修士连招",
            ["QING_3816.moves.SEER_54_TURN.title"] = "修士连招",
            ["XIN_4221.moves.SEER_54_TURN.title"] = "修士连招",
            ["ZHEN_3459.moves.SEER_54_TURN.title"] = "修士连招",
            ["SHA_4412.moves.SEER_54_TURN.title"] = "修士连招",
            ["LIAN_4484.moves.SEER_54_TURN.title"] = "修士连招",
            ["JIN_3858.moves.SEER_54_TURN.title"] = "修士连招",
            ["MU_4635.moves.SEER_54_TURN.title"] = "修士连招",
            ["SHUI_3942.moves.SEER_54_TURN.title"] = "修士连招",
            ["TU_4345.moves.SEER_54_TURN.title"] = "修士连招",
            ["YAN_4908.moves.SEER_54_TURN.title"] = "修士连招",
            ["YUN_3866.moves.SEER_54_TURN.title"] = "修士连招",
            ["BING_3437.moves.SEER_54_TURN.title"] = "修士连招",
            ["XUE_4823.moves.SEER_54_TURN.title"] = "修士连招",
            ["LEI_4706.moves.SEER_54_TURN.title"] = "修士连招",
            ["FENG_4969.moves.SEER_54_TURN.title"] = "修士连招",
            ["YIN_4462.moves.SEER_54_TURN.title"] = "修士连招",
            ["HUA_4603.moves.SEER_54_TURN.title"] = "修士连招",
            ["TOU_2724.moves.SEER_54_TURN.title"] = "修士连招",
            ["YUNSHU_4599.moves.SEER_54_TURN.title"] = "修士连招",
            ["QI_4061.moves.SEER_54_TURN.title"] = "修士连招",
            ["NU_4433.moves.SEER_54_TURN.title"] = "修士连招",
            ["XUEYE_4593.moves.SEER_54_TURN.title"] = "修士连招",
            ["GU_3343.moves.SEER_54_TURN.title"] = "修士连招",
            ["HUN_3488.moves.SEER_54_TURN.title"] = "修士连招",
            ["LI_3267.moves.SEER_54_TURN.title"] = "修士连招",
            ["BIANHUA_4247.moves.SEER_54_TURN.title"] = "修士连招",
            ["SHA_3932.moves.SEER_54_TURN.title"] = "修士连招",
            ["JIAN_4388.moves.SEER_54_TURN.title"] = "修士连招",
            ["DAO9_4081.moves.SEER_54_TURN.title"] = "修士连招",
            ["QIANG_3487.moves.SEER_54_TURN.title"] = "修士连招",
            ["BING_3247.moves.SEER_54_TURN.title"] = "修士连招",
            ["DAN_4173.moves.SEER_54_TURN.title"] = "修士连招",
            ["SHI_4863.moves.SEER_54_TURN.title"] = "修士连招",
            ["DU_4053.moves.SEER_54_TURN.title"] = "修士连招",
            ["GUANG_3456.moves.SEER_54_TURN.title"] = "修士连招",
            ["AN_3591.moves.SEER_54_TURN.title"] = "修士连招",
            ["YING_3623.moves.SEER_54_TURN.title"] = "修士连招",
            ["XU_3865.moves.SEER_54_TURN.title"] = "修士连招",
            ["FEIXING_3380.moves.SEER_54_TURN.title"] = "修士连招",
            ["YINYANG_4872.moves.SEER_54_TURN.title"] = "修士连招",
            ["SHENGSI_4482.moves.SEER_54_TURN.title"] = "修士连招",
            ["CHENGBAI_4915.moves.SEER_54_TURN.title"] = "修士连招",
    };

    /// <summary>「人物名（精灵名）」口径（user://gu_monster_name_full.txt 存在时）。</summary>
    private static Dictionary<string, string> FullTable() => new Dictionary<string, string>
    {
            ["GU_DAO_TIAN_ZUN_MONSTER.name"] = "盗天魔尊",
            ["GU_HONG_LIAN_ZUN_MONSTER.name"] = "红莲魔尊",
            ["GU_JU_YANG_ZUN_MONSTER.name"] = "巨阳仙尊",
            ["GU_KUANG_MAN_ZUN_MONSTER.name"] = "狂蛮魔尊",
            ["GU_LE_TU_ZUN_MONSTER.name"] = "乐土仙尊",
            ["GU_WU_JI_ZUN_MONSTER.name"] = "无极魔尊",
            ["GU_XING_XIU_ZUN_MONSTER.name"] = "星宿仙尊",
            ["GU_YOU_HUN_ZUN_MONSTER.name"] = "幽魂魔尊",
            ["GU_YUAN_LIAN_ZUN_MONSTER.name"] = "元莲仙尊",
            ["GU_YUAN_SHI_ZUN_MONSTER.name"] = "元始仙尊",
            ["GU_GUREN_PET.name"] = "古人",
            ["GU_YAO_SHOU_MONSTER.name"] = "蛊化兽",
            ["TIAN_3914.name"] = "乐土仙尊·天道（天使之佑·朝颜）",
            ["REN_4840.name"] = "沈伤（珍珠泡泡·星礼）",
            ["YU_3808.name"] = "盗天魔尊·宇道（祈愿之心·镜瑶）",
            ["ZHOU_4219.name"] = "红莲魔尊（汐梦·安卡）",
            ["LV_4209.name"] = "无极魔尊（破界次元·莉姿）",
            ["JIN_4643.name"] = "陶铸（朔星·蓓丽安特）",
            ["HUAN_4208.name"] = "七幻魔仙（未来封锁·舞）",
            ["MENG_4442.name"] = "大梦仙尊（浪漫荒野·玛缇娜）",
            ["ZHI_3465.name"] = "星宿仙尊·智道（美味盛典·缪斯）",
            ["XING_4677.name"] = "星宿仙尊·星道（群星低语时·天启星魂）",
            ["YUE_3227.name"] = "傲雪、凌梅（天月翔龙·奇拉美）",
            ["MEI_4372.name"] = "章丽（候月胭脂·苏璃）",
            ["QING_3816.name"] = "情道蛊仙（祈幻之灵）",
            ["XIN_4221.name"] = "华语老仙（幻灭泡影·元瑶）",
            ["ZHEN_3459.name"] = "乐土仙尊·阵道（街头霸王·恩菲）",
            ["SHA_4412.name"] = "肥娘子（绿野仙踪·沙娅）",
            ["LIAN_4484.name"] = "古月方源（森野之息·卡莎）",
            ["JIN_3858.name"] = "秦鼎菱（蔚蓝神枪·黛西）",
            ["MU_4635.name"] = "元莲仙尊·木道（孤屿信笺·西叶）",
            ["SHUI_3942.name"] = "水妮（蝶衣·丽娜菲）",
            ["TU_4345.name"] = "乐土仙尊·土道（瑞雪映灯·卡托娜）",
            ["YAN_4908.name"] = "厉煌（偶像叛客·蕊沃尔）",
            ["YUN_3866.name"] = "华彩云（仙境奇缘·月照星魂）",
            ["BING_3437.name"] = "冰晶仙王（星际领航员·艾欧丽娅）",
            ["XUE_4823.name"] = "雪胡老祖（冬日礼装·雪璞）",
            ["LEI_4706.name"] = "雷鬼真君（拂晓·奥菲利娅）",
            ["FENG_4969.name"] = "武庸（星际信使·米铃娜）",
            ["YIN_4462.name"] = "凤九歌（月圆之夜·月华）",
            ["HUA_4603.name"] = "元莲仙尊·画道（不渝咏叹·贾斯）",
            ["TOU_2724.name"] = "盗天魔尊·偷道（破灭之拥·幻影蝶）",
            ["YUNSHU_4599.name"] = "巨阳仙尊·运道（幻夜独行·索杰德尔）",
            ["QI_4061.name"] = "元始仙尊·气道（图书委员·法莉）",
            ["NU_4433.name"] = "元始仙尊·奴道（溃朽之心·谧娜）",
            ["XUEYE_4593.name"] = "巨阳仙尊·血道（炽焰双刃·血刎剑姬）",
            ["GU_3343.name"] = "沈桀骜（白魂妖姬）",
            ["HUN_3488.name"] = "幽魂魔尊·魂道（黄泉秘影·阴灵魂姬）",
            ["LI_3267.name"] = "狂蛮魔尊·力道（黑暗圣枪·克劳蒂雅）",
            ["BIANHUA_4247.name"] = "狂蛮魔尊·变化道（惰落女巫·森娅）",
            ["SHA_3932.name"] = "幽魂魔尊·杀道（仙境奇缘·墨影星魂）",
            ["JIAN_4388.name"] = "薄青、林剑行（初心之唤·阿琳）",
            ["DAO9_4081.name"] = "刀九郎（钢之红镰·卡娜）",
            ["QIANG_3487.name"] = "袁让尊（神莲之剪·希娅）",
            ["BING_3247.name"] = "车尾（红莲重炮·纱娜）",
            ["DAN_4173.name"] = "阮丹（星火逐梦·茜尔）",
            ["SHI_4863.name"] = "幽魂魔尊、龙鳄兽人（温暖回想·艾莉安娜）",
            ["DU_4053.name"] = "容婆（青碧魅影·蒂娜）",
            ["GUANG_3456.name"] = "佑天光、光帝君（玉龙贺岁·斯嘉丽）",
            ["AN_3591.name"] = "左夜灰（紫魅暗香·影黛）",
            ["YING_3623.name"] = "李君影（喋血魅影·鬼面幽蝶）",
            ["XU_3865.name"] = "不真子（死神契约·希瓦）",
            ["FEIXING_3380.name"] = "陈振翅、步飞烟（流光蝶影·莉尔）",
            ["YINYANG_4872.name"] = "巨阳仙尊·阴阳道（历世天母·妙时天女）",
            ["SHENGSI_4482.name"] = "生死仙窍（幽色番长·冥霞）",
            ["CHENGBAI_4915.name"] = "不败福地（古典艺术·西曼德妮）",
            ["TIAN_3914.moves.SEER_54_TURN.title"] = "修士连招",
            ["REN_4840.moves.SEER_54_TURN.title"] = "修士连招",
            ["YU_3808.moves.SEER_54_TURN.title"] = "修士连招",
            ["ZHOU_4219.moves.SEER_54_TURN.title"] = "修士连招",
            ["LV_4209.moves.SEER_54_TURN.title"] = "修士连招",
            ["JIN_4643.moves.SEER_54_TURN.title"] = "修士连招",
            ["HUAN_4208.moves.SEER_54_TURN.title"] = "修士连招",
            ["MENG_4442.moves.SEER_54_TURN.title"] = "修士连招",
            ["ZHI_3465.moves.SEER_54_TURN.title"] = "修士连招",
            ["XING_4677.moves.SEER_54_TURN.title"] = "修士连招",
            ["YUE_3227.moves.SEER_54_TURN.title"] = "修士连招",
            ["MEI_4372.moves.SEER_54_TURN.title"] = "修士连招",
            ["QING_3816.moves.SEER_54_TURN.title"] = "修士连招",
            ["XIN_4221.moves.SEER_54_TURN.title"] = "修士连招",
            ["ZHEN_3459.moves.SEER_54_TURN.title"] = "修士连招",
            ["SHA_4412.moves.SEER_54_TURN.title"] = "修士连招",
            ["LIAN_4484.moves.SEER_54_TURN.title"] = "修士连招",
            ["JIN_3858.moves.SEER_54_TURN.title"] = "修士连招",
            ["MU_4635.moves.SEER_54_TURN.title"] = "修士连招",
            ["SHUI_3942.moves.SEER_54_TURN.title"] = "修士连招",
            ["TU_4345.moves.SEER_54_TURN.title"] = "修士连招",
            ["YAN_4908.moves.SEER_54_TURN.title"] = "修士连招",
            ["YUN_3866.moves.SEER_54_TURN.title"] = "修士连招",
            ["BING_3437.moves.SEER_54_TURN.title"] = "修士连招",
            ["XUE_4823.moves.SEER_54_TURN.title"] = "修士连招",
            ["LEI_4706.moves.SEER_54_TURN.title"] = "修士连招",
            ["FENG_4969.moves.SEER_54_TURN.title"] = "修士连招",
            ["YIN_4462.moves.SEER_54_TURN.title"] = "修士连招",
            ["HUA_4603.moves.SEER_54_TURN.title"] = "修士连招",
            ["TOU_2724.moves.SEER_54_TURN.title"] = "修士连招",
            ["YUNSHU_4599.moves.SEER_54_TURN.title"] = "修士连招",
            ["QI_4061.moves.SEER_54_TURN.title"] = "修士连招",
            ["NU_4433.moves.SEER_54_TURN.title"] = "修士连招",
            ["XUEYE_4593.moves.SEER_54_TURN.title"] = "修士连招",
            ["GU_3343.moves.SEER_54_TURN.title"] = "修士连招",
            ["HUN_3488.moves.SEER_54_TURN.title"] = "修士连招",
            ["LI_3267.moves.SEER_54_TURN.title"] = "修士连招",
            ["BIANHUA_4247.moves.SEER_54_TURN.title"] = "修士连招",
            ["SHA_3932.moves.SEER_54_TURN.title"] = "修士连招",
            ["JIAN_4388.moves.SEER_54_TURN.title"] = "修士连招",
            ["DAO9_4081.moves.SEER_54_TURN.title"] = "修士连招",
            ["QIANG_3487.moves.SEER_54_TURN.title"] = "修士连招",
            ["BING_3247.moves.SEER_54_TURN.title"] = "修士连招",
            ["DAN_4173.moves.SEER_54_TURN.title"] = "修士连招",
            ["SHI_4863.moves.SEER_54_TURN.title"] = "修士连招",
            ["DU_4053.moves.SEER_54_TURN.title"] = "修士连招",
            ["GUANG_3456.moves.SEER_54_TURN.title"] = "修士连招",
            ["AN_3591.moves.SEER_54_TURN.title"] = "修士连招",
            ["YING_3623.moves.SEER_54_TURN.title"] = "修士连招",
            ["XU_3865.moves.SEER_54_TURN.title"] = "修士连招",
            ["FEIXING_3380.moves.SEER_54_TURN.title"] = "修士连招",
            ["YINYANG_4872.moves.SEER_54_TURN.title"] = "修士连招",
            ["SHENGSI_4482.moves.SEER_54_TURN.title"] = "修士连招",
            ["CHENGBAI_4915.moves.SEER_54_TURN.title"] = "修士连招",
    };
}

/// <summary>
/// 战斗开场把名字表重新注入一遍（切语言会重建 loc 表，只靠启动注入会漏）。
/// ★必须登记进 ModEntry 的 Group1 白名单，否则静默 skip。
/// </summary>
[HarmonyLib.HarmonyPatch(typeof(MegaCrit.Sts2.Core.Hooks.Hook), "BeforeCombatStart")]
public static class GuMonsterLocPatch
{
    [HarmonyLib.HarmonyPostfix]
    public static void Postfix()
    {
        try { GuMonsterLoc.EnsureInjected(); }
        catch (Exception e) { GD.PrintErr("[怪物名] 开场注入异常: " + e.Message); }
        // R584：顺带补 powers/relics 里那 7 条缺键（同一次开场点，切语言后同样能自愈）
        try { GuLocInject.EnsureInjected(); }
        catch (Exception e) { GD.PrintErr("[loc补漏] 开场注入异常: " + e.Message); }
    }
}
