// HopeGuArt.cs —— 希望蛊开窍演出的「可选贴图层」
//
// 背景：原作《蛊界永生》v0.4.14 的开窍演出用的是 5 张 webp：
//       cave（洞窟全景）、walker（主角背影）、flower_1..6（六朵希望花）、water（水面）。
//       本工程默认是纯程序化绘制，不依赖任何外部贴图（便于直接塞进模组）。
//       如果你想用原作素材做**本地对照/还原验证**，把图丢进下面的目录即可，代码会自动接管；
//       目录为空时行为与现在完全一致，不会报错。
//
// 素材来源与摆放（路径二选一）：
//       res://HopeGuArt/      —— 跟随模组目录
//       user://HopeGuArt/     —— 用户目录，不进包（推荐，避免把原作美术打进交付包）
//   需要的文件名（大小写敏感）：
//       cave.webp  walker.webp  flower_1.webp ... flower_6.webp  water.webp
//   取自 _analysis/gujie/art_extract/ 下同名文件，直接复制即可。
//
// 版权提醒：这些是《蛊界永生》原作美术，只能本地对照使用，不要随 STS2 模组分发。
//
// 依赖：Godot 4.x（C#）。关键 API：
//   Image.Load(string)             —— Godot 4.0+ 静态方法，可直接读 png/jpg/webp 原始文件
//   ImageTexture.CreateFromImage() —— Godot 4.0+
// 说明：当前 Linux 云主机无 dotnet SDK，本文件未编译验证。

using System;
using Godot;

namespace GuZhenRenWujiGuzhenrenChar
{
    /// <summary>
    /// 可选贴图装载器：找不到素材就返回 null，调用方回退到程序化绘制。
    /// 单例式使用，避免每次 _Draw 都去读盘。
    /// </summary>
    public static class HopeGuArt
    {
        private static readonly string[] Dirs = { "user://HopeGuArt", "res://HopeGuArt" };

        private static bool _tried;
        private static Texture2D _cave;
        private static Texture2D _walker;
        private static Texture2D _water;
        private static readonly Texture2D[] Flowers = new Texture2D[6];

        public static Texture2D Cave => Ensure() ? _cave : null;
        public static Texture2D Walker => Ensure() ? _walker : null;
        public static Texture2D Water => Ensure() ? _water : null;

        /// <summary>取第 i 朵花（0..5），没有则 null。</summary>
        public static Texture2D Flower(int i)
        {
            if (!Ensure() || i < 0 || i >= Flowers.Length) return null;
            return Flowers[i];
        }

        public static bool HasAny => Cave != null || Walker != null;

        private static bool Ensure()
        {
            if (_tried) return true;
            _tried = true;
            _cave = LoadFirst("cave.webp");
            _walker = LoadFirst("walker.webp");
            _water = LoadFirst("water.webp");
            for (int i = 0; i < 6; i++)
                Flowers[i] = LoadFirst($"flower_{i + 1}.webp");
            return true;
        }

        private static Texture2D LoadFirst(string file)
        {
            foreach (var dir in Dirs)
            {
                string path = $"{dir}/{file}";
                if (!FileAccess.FileExists(path)) continue;
                var img = new Image();
                // Image.Load 读的是磁盘上的原始图片文件（不经资源导入流程），webp 需引擎启用相应解码
                Error err = img.Load(path);
                if (err != Error.Ok)
                {
                    GD.PushWarning($"[HopeGuArt] 读取失败 {path}: {err}");
                    continue;
                }
                return ImageTexture.CreateFromImage(img);
            }
            return null;
        }

        /// <summary>
        /// 把 cave 铺满整个演出区域（覆盖层用，等比裁切铺满，避免拉伸变形）。
        /// 返回 false 表示没有素材，调用方应继续走程序化 DrawCave()。
        /// </summary>
        public static bool TryDrawCave(CanvasItem ci, Vector2 size, Color tint)
        {
            var t = Cave;
            if (t == null || size.X < 1f || size.Y < 1f) return false;

            float sc = Mathf.Max(size.X / t.GetWidth(), size.Y / t.GetHeight());   // cover
            float w = t.GetWidth() * sc, h = t.GetHeight() * sc;
            var rect = new Rect2((size.X - w) * 0.5f, (size.Y - h) * 0.5f, w, h);
            ci.DrawTextureRect(t, rect, false, tint);
            return true;
        }

        /// <summary>
        /// 画主角背影贴图：以脚底中心对齐 (x, footY)，身高按 u 换算。
        /// walker.webp 原图 620×1080，人物约占满高，所以贴图高取 0.98×u。
        /// </summary>
        public static bool TryDrawWalker(CanvasItem ci, float x, float footY, float u,
                                         float bob = 0f, float lean = 0f, Color? tint = null)
        {
            var t = Walker;
            if (t == null || u < 1f) return false;

            float h = u * 0.98f;
            float w = h * t.GetWidth() / Mathf.Max(1f, t.GetHeight());
            float cy = footY + bob;
            var rect = new Rect2(x - w * 0.5f, cy - h, w, h);

            // lean：轻微前倾/侧摆（弧度），围绕脚底旋转，保留"走路"的晃动感
            if (Mathf.Abs(lean) > 0.0005f)
            {
                ci.DrawSetTransform(new Vector2(x, cy), lean, Vector2.One);
                ci.DrawTextureRect(t, new Rect2(-w * 0.5f, -h, w, h), false, tint ?? Colors.White);
                ci.DrawSetTransform(Vector2.Zero, 0f, Vector2.One);
            }
            else
            {
                ci.DrawTextureRect(t, rect, false, tint ?? Colors.White);
            }
            return true;
        }

        /// <summary>画单朵花贴图：以 (x, 底部) 对齐，高按 u 换算，gone 控制未点亮时的压暗。</summary>
        public static bool TryDrawFlower(CanvasItem ci, int index, float x, float bottomY, float u, float dim)
        {
            var t = Flower(index);
            if (t == null || u < 1f) return false;
            float h = u * 0.52f;
            float w = h * t.GetWidth() / Mathf.Max(1f, t.GetHeight());
            var rect = new Rect2(x - w * 0.5f, bottomY - h, w, h);
            float k = Mathf.Clamp(1f - dim, 0f, 1f);                 // dim=1 时几乎透掉
            ci.DrawTextureRect(t, rect, false, new Color(k, k, k, k * 0.55f + 0.45f));
            return true;
        }
    }
}