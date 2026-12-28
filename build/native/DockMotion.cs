using System;
using System.Drawing;

namespace Launchpad
{
    struct DockMotionFrame
    {
        public double Progress;
        public int ClipHeight;
        public int OffsetY;
        public bool Complete;
        public double Scale;
        public double Opacity;
    }

    // 启动台从顶边「弹」下来的纯数学部分：先从一条细缝向下展开，带一点回弹后落定。
    // 不碰窗口句柄，便于用命令行逐帧检查；MainForm 只负责把帧应用到窗口。
    static class DockMotion
    {
        public const int DurationMs = 420;
        public const int RetractDurationMs = 280;
        public const int RegrowDurationMs = 240;
        public const double RetractMinScale = 0.035;
        public const double FadeStart = 0.55;
        // easeOutBack 的回弹量；0.62 时对 980px 高的窗口最多向下过冲约 13px，再弹回顶边。
        public const double Spring = 0.62;

        public static double ProgressAt(double elapsedMs)
        {
            if (elapsedMs <= 0) return 0;
            if (elapsedMs >= DurationMs) return 1;
            double t = elapsedMs / DurationMs;
            double u = t - 1.0;
            return 1.0 + (Spring + 1.0) * u * u * u + Spring * u * u;
        }

        public static DockMotionFrame Evaluate(Rectangle target, double elapsedMs)
        {
            var frame = new DockMotionFrame();
            frame.Scale = 1;
            frame.Opacity = 1;
            if (elapsedMs >= DurationMs || target.Height <= 0)
            {
                frame.Progress = 1;
                frame.ClipHeight = target.Height;
                frame.OffsetY = 0;
                frame.Complete = true;
                return frame;
            }

            double progress = ProgressAt(elapsedMs);
            frame.Progress = progress;
            // progress > 1 是回弹段：此时页面已完整露出，整扇窗轻轻向下过冲再回到顶边。
            frame.OffsetY = progress > 1.0
                ? (int)Math.Round((progress - 1.0) * target.Height)
                : 0;
            double shown = progress <= 0 ? 0 : (progress >= 1 ? 1 : progress);
            frame.ClipHeight = Math.Max(2, (int)Math.Round(target.Height * shown));
            if (frame.ClipHeight > target.Height) frame.ClipHeight = target.Height;
            return frame;
        }

        // 展开到一半时鼠标又回来：从当前已经露出的高度继续平滑展开，不能跳回 2px 细缝。
        public static DockMotionFrame EvaluateResume(Rectangle target, double elapsedMs, double fromClipHeight)
        {
            if (fromClipHeight <= 2.0) return Evaluate(target, elapsedMs);
            var frame = new DockMotionFrame();
            frame.Scale = 1;
            frame.Opacity = 1;
            if (elapsedMs >= DurationMs || target.Height <= 0)
            {
                frame.Progress = 1;
                frame.ClipHeight = target.Height;
                frame.OffsetY = 0;
                frame.Complete = true;
                return frame;
            }

            double progress = ProgressAt(elapsedMs);
            double start = Math.Max(2.0, Math.Min(target.Height, fromClipHeight));
            double shown = progress <= 0 ? 0 : (progress >= 1 ? 1 : progress);
            frame.Progress = progress;
            frame.OffsetY = progress > 1.0
                ? (int)Math.Round((progress - 1.0) * target.Height)
                : 0;
            frame.ClipHeight = (int)Math.Round(start + (target.Height - start) * shown);
            if (frame.ClipHeight < start) frame.ClipHeight = (int)Math.Round(start);
            if (frame.ClipHeight > target.Height) frame.ClipHeight = target.Height;
            return frame;
        }

        // 鼠标离开：不再只裁下边缘，而是让整块界面以顶部中心为锚点等比缩小，末段淡出后隐藏。
        // fromScale/fromOpacity 是当前帧的视觉状态，因此收回途中再被打断也能连续衔接。
        public static DockMotionFrame EvaluateRetract(Rectangle target, double elapsedMs, double fromScale, double fromOpacity)
        {
            var frame = new DockMotionFrame();
            double startScale = Math.Max(RetractMinScale, Math.Min(1.0, fromScale));
            double startOpacity = Clamp01(fromOpacity);
            if (elapsedMs >= RetractDurationMs || target.Height <= 0 || startScale <= RetractMinScale)
            {
                frame.Progress = 1;
                frame.Scale = RetractMinScale;
                frame.Opacity = 0;
                frame.ClipHeight = target.Height <= 0 ? 0 : Math.Max(1, (int)Math.Round(target.Height * RetractMinScale));
                frame.OffsetY = 0;
                frame.Complete = true;
                return frame;
            }

            double t = Math.Max(0.0, elapsedMs) / RetractDurationMs;
            if (t > 1.0) t = 1.0;
            double eased = t * t * (3.0 - 2.0 * t);
            frame.Progress = t;
            frame.OffsetY = 0;
            frame.Scale = RetractMinScale + (startScale - RetractMinScale) * (1.0 - eased);
            double fadeT = Clamp01((t - FadeStart) / (1.0 - FadeStart));
            double fade = fadeT * fadeT * (3.0 - 2.0 * fadeT);
            frame.Opacity = startOpacity * (1.0 - fade);
            frame.ClipHeight = Math.Max(1, (int)Math.Round(target.Height * frame.Scale));
            if (frame.ClipHeight > target.Height) frame.ClipHeight = target.Height;
            return frame;
        }

        // 缩到一半鼠标回来：从当前大小整体反向长回 1，不重新走裁切展开，也不跳回原始尺寸。
        public static DockMotionFrame EvaluateRegrow(Rectangle target, double elapsedMs, double fromScale, double fromOpacity)
        {
            var frame = new DockMotionFrame();
            frame.Scale = 1;
            frame.Opacity = 1;
            frame.OffsetY = 0;
            frame.Progress = 1;
            frame.ClipHeight = target.Height <= 0 ? 0 : target.Height;
            double startScale = Math.Max(RetractMinScale, Math.Min(1.0, fromScale));
            double startOpacity = Clamp01(fromOpacity);
            if (elapsedMs >= RegrowDurationMs || target.Height <= 0 || (startScale >= 1.0 && startOpacity >= 1.0))
            {
                frame.Complete = true;
                return frame;
            }

            double t = Math.Max(0.0, elapsedMs) / RegrowDurationMs;
            if (t > 1.0) t = 1.0;
            double eased = 1.0 - Math.Pow(1.0 - t, 3.0);
            frame.Progress = eased;
            frame.Scale = startScale + (1.0 - startScale) * eased;
            frame.Opacity = startOpacity + (1.0 - startOpacity) * eased;
            frame.ClipHeight = Math.Max(1, (int)Math.Round(target.Height * frame.Scale));
            if (frame.ClipHeight > target.Height) frame.ClipHeight = target.Height;
            return frame;
        }

        static double Clamp01(double value)
        {
            return value < 0 ? 0 : (value > 1 ? 1 : value);
        }
    }
}
