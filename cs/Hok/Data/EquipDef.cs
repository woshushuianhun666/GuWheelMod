using System.Collections.Generic;

namespace GuZhenRenWujiGuzhenrenChar.Hok.Data
{
    public enum EquipCat { Atk, Mage, Def, Move, Jungle, Support }

    /// <summary>
    /// 王者荣耀原始属性（不换算）。换算规则集中在 Core/HokStats.cs，改口径只改那一处。
    /// </summary>
    public sealed class EquipStats
    {
        public int Ad;          // 物理攻击
        public int Ap;          // 法术强度
        public int Hp;          // 最大生命
        public int Mp;          // 最大法力
        public int Armor;       // 物理防御
        public int Mr;          // 法术防御
        public int As;          // 攻击速度 %
        public int Crit;        // 暴击率 %
        public int Lifesteal;   // 吸血 %
        public int Cdr;         // 冷却缩减 %
        public int Ms;          // 移动速度
        public int Pen;         // 护甲/法穿 %
        public int FlatPen;     // 固定穿透
        public int Tenacity;    // 韧性
        public int HpRegen;     // 每 5 秒回血
        public int GoldRate;    // 金币获取 %
    }

    public sealed class EquipDef
    {
        public string Id = "";
        public string Name = "";
        public EquipCat Cat;
        public int Tier;              // 1 基础 / 2 二级 / 3 三级
        public int Price;             // 王者荣耀金币价
        public EquipStats Stats = new EquipStats();
        public string[] From = System.Array.Empty<string>();
        public string Passive = "";
        public string Active = "";
        public int ActiveCd;
        public string ActiveDesc = "";

        public bool IsActive => !string.IsNullOrEmpty(Active);
        public string CatName => Cat switch
        {
            EquipCat.Atk => "攻击",
            EquipCat.Mage => "法术",
            EquipCat.Def => "防御",
            EquipCat.Move => "移动",
            EquipCat.Jungle => "打野",
            EquipCat.Support => "辅助",
            _ => "其他"
        };
    }

    public static class EquipIndex
    {
        private static Dictionary<string, EquipDef> _byId;

        public static IReadOnlyDictionary<string, EquipDef> ById
        {
            get
            {
                if (_byId == null)
                {
                    _byId = new Dictionary<string, EquipDef>();
                    foreach (var d in EquipCatalog.All) _byId[d.Id] = d;
                }
                return _byId;
            }
        }

        public static EquipDef Get(string id) =>
            id != null && ById.TryGetValue(id, out var d) ? d : null;
    }
}