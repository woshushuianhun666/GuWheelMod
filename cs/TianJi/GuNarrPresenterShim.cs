// GuNarrPresenterShim —— 把 Router 的「类别 + 参数」交给 GuNarrator（演员），再交给气泡。
//
// 这是唯一一处「路由层」和「叙事层」的接缝，做成单独文件是为了两边各自能测：
//   · GuHookRouter 不需要知道台词表长什么样；
//   · GuNarrator 不需要知道事件从哪来。
//
// 主树 Init 里只需要：
//   GuNarrPresenterShim.Attach(narrator, new GuHookRouter(msg => GD.Print(msg)));
//   GuNarrBridge.IsOurHost = p => GuWheelChars.IsWuji(p);   // 只让我们的角色有系统
// 之后所有 patch 自动开始说话；未 Attach 时全静默。

using System;
using GuTianJi.Route;
using GuWheelMod.GuSystem;

namespace GuWheelMod.TianJi
{
    public static class GuNarrPresenterShim
    {
        private static GuNarrator? _narr;
        private static int _said;

        /// <summary>接上演员。重复调用以最后一次为准（读档会重建演员）。</summary>
        public static void Attach(GuNarrator narrator, GuHookRouter router)
        {
            _narr = narrator;
            GuNarrBridge.Router = router;
            GuNarrBridge.Say = Say;
        }

        public static void Detach()
        {
            _narr = null;
            GuNarrBridge.Say = null;
        }

        /// <summary>已说出多少句（看门狗用：长时间为 0 说明接线断了）。</summary>
        public static int SaidCount => _said;

        private static void Say(SayReq req)
        {
            var n = _narr;
            if (n is null) return;
            // 绑定完成前不抢开场白：开场五步必须按顺序走完，插一句旁白就毁了「第一次见面」。
            if (!n.Bound) return;
            string line = n.Speak(req.Category, req.Args);
            if (line.Length > 0) _said++;
        }
    }
}

