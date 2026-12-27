using Godot;

namespace GuWheelMod.TianJi
{
    /// <summary>
    /// 天机层的键盘入口（R999）。
    ///
    /// 为什么必须补这一层：R976/R981/R999 三个面板都写好了 Open/Close，
    /// 但主树里**没有任何一处调用**——面板挂上去永远不亮，等于玩家一本账都翻不到。
    /// 这一层只做四件事：把四个键接到四个面板上，别的一概不管。
    ///
    ///   F1 推演流水（这一局干了什么）
    ///   F2 三志（冒险志/战志/系统志）
    ///   F3 日记本（万象写的私账）
    ///   F4 系统纪事（我自己的值班日志，跨局跨天）
    ///   F5 系统手记（我写给我自己的日记，一天一篇、会翻旧账）
    ///   F6 系统面板（R1036：它是谁——名字/编号/代次/脾气/在岗/最近三笔）
    ///
    /// 用 _UnhandledKeyInput：让游戏自己的 UI 先吃键，吃剩下的才归我们；
    /// 面板开着时面板自己的 _Input 先截（Esc/左右/R），所以这里不会抢翻页。
    /// </summary>
    public partial class GuTianJiHotkeys : Node
    {
        public const Key KRecords = Key.F1;
        public const Key KChronicle = Key.F2;
        public const Key KDiary = Key.F3;
        public const Key KSysLog = Key.F4;
        public const Key KSysNote = Key.F5;
        /// <summary>R1036：系统面板。F7/F8 也空着，但 F6 离 F5 最近，玩家一只手够得着。</summary>
        public const Key KSysPanel = Key.F6;

        public override void _Ready()
        {
            // 暂停菜单里也要能翻账：Always = 树暂停时照样收键
            ProcessMode = ProcessModeEnum.Always;
            Name = "GuTianJiHotkeys";
            GD.Print("[天机] 热键已挂：F1 账本 / F2 三志 / F3 日记 / F4 纪事 / F5 手记 / F6 系统面板");
        }

        public override void _UnhandledKeyInput(InputEvent e)
        {
            if (e is not InputEventKey k || !k.Pressed || k.Echo) return;

            int which = k.Keycode switch
            {
                KRecords => 0,
                KChronicle => 1,
                KDiary => 2,
                KSysLog => 3,
                KSysNote => 4,
                KSysPanel => 5,
                _ => -1,
            };
            if (which < 0) return;

            bool handled = false;
            try { handled = GuTianJiWiring.Hotkey(which); }
            catch { /* 面板开不出来不该影响战斗输入 */ }
            if (handled) GetViewport()?.SetInputAsHandled();
        }
    }
}
