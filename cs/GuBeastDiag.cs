// ─────────────────────────────────────────────────────────────
//  GuBeastDiag —— 荒兽池启动自检（R670）
//  目的：把"遭遇到底有没有进 ModelDb""常驻包能不能抽到"打成日志，
//        免得再出现"注册成功但整个池子静默不落地"的情况。
//  只打中性编号与统计，不打印外部模组名。
// ─────────────────────────────────────────────────────────────
#nullable enable
using System;
using MegaCrit.Sts2.Core.Models;

namespace GuZhenRenWujiGuzhenrenChar;

internal static class GuBeastDiag
{
    internal static void Run()
    {
        // 1) 三个池化遭遇是否已被 ModelDb 收录（收录了才能被 AllEncounters 注入）
        foreach (Type t in GuBeastPoolInject.AllTypes)
        {
            try
            {
                ModelId id = ModelDb.GetId(t);
                var e = ModelDb.GetByIdOrNull<EncounterModel>(id);
                // ★R744：这里只是**启动期快照**。此时本体还没扫完 EncounterModel，取不到属正常，
                // 不能当「没注册」的结论（E-656）。真正的判定在 GuBeastPoolInject.Fill 的 0/3 告警。
                Log.Info("[荒兽池] 启动快照 遭遇 " + t.Name + " id=" + id + " 此刻可取=" + (e is not null)
                         + "（取不到属正常，见进幕实测）");
            }
            catch (Exception ex)
            {
                Log.Info("[荒兽池] 遭遇 " + t.Name + " 探测异常: " + ex.GetType().Name + " " + ex.Message);
            }
        }

        // 2) 常驻条目池规模
        try
        {
            Log.Info("[荒兽池] 常驻池 " + GuBeastPassive.Pool.Length + " 条");
        }
        catch (Exception ex) { Log.Info("[荒兽池] 常驻池探测失败: " + ex.Message); }

        // 3) 抽 3 只看数据链路（编号 / 修为 / 皮肤 / 常驻包）
        for (int i = 0; i < 3 && i < GuBeastData.All.Length; i++)
        {
            try
            {
                var r = GuBeastData.All[i];
                string cls = "Bs_" + r.Entry.Substring(3);
                var pack = GuBeastPassive.PackFor(cls, r.Rank);
                Log.Info("[荒兽池] 抽样 " + r.Entry + "《" + r.Name + "》" + r.Rank + "转 档=" + r.Tier +
                         " 皮肤=" + r.Skin + " 常驻=" + (pack is null ? "无" : string.Join(",", pack)));
            }
            catch (Exception ex) { Log.Info("[荒兽池] 抽样失败: " + ex.Message); }
        }
    }
}
