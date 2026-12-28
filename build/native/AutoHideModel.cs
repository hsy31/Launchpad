using System;
using System.Drawing;

namespace Launchpad
{
    enum DockMode
    {
        Hidden,
        Hint,
        Shown
    }

    // 顶部中间的热区、渐显的微光提示，以及「移出后缩回到完全隐藏」的时长。
    static class DockPolicy
    {
        public const int HotWidth = 240;
        public const int HotDepth = 10;
        public const int ApproachHalfWidth = 460;
        public const int ApproachDepth = 140;
        public const int LeaveDelayMs = 320;
        public const double MaxHintOpacity = 0.86;

        public static Rectangle HotZone(Rectangle workArea)
        {
            int w = Math.Min(HotWidth, workArea.Width);
            return new Rectangle(workArea.Left + (workArea.Width - w) / 2, workArea.Top, w, HotDepth);
        }

        public static bool InHotZone(Point cursor, Rectangle workArea)
        {
            return HotZone(workArea).Contains(cursor);
        }

        // 只有靠近顶部中间才亮；用椭圆距离做平滑的渐明/渐暗，没有阶跃。
        public static double HintOpacity(Point cursor, Rectangle workArea)
        {
            double dx = (cursor.X - (workArea.Left + workArea.Width / 2.0)) / ApproachHalfWidth;
            double dy = (cursor.Y - workArea.Top) / (double)ApproachDepth;
            if (dy < -0.12 || dy > 1.0 || Math.Abs(dx) > 1.0) return 0;
            double distance = Math.Sqrt(dx * dx + dy * dy);
            double strength = Clamp01((1.0 - distance - 0.12) / 0.88);
            if (strength <= 0) return 0;
            return MaxHintOpacity * Math.Pow(strength, 1.35);
        }

        public static Rectangle DockBounds(Rectangle screenBounds, Rectangle workArea)
        {
            int w = Math.Min(Math.Min(1520, workArea.Width), Math.Max(640, workArea.Width - 60));
            int h = Math.Min(Math.Min(980, workArea.Height), Math.Max(480, workArea.Height - 60));
            return new Rectangle(workArea.Left + (workArea.Width - w) / 2, workArea.Top, w, h);
        }

        static double Clamp01(double value)
        {
            return value < 0 ? 0 : (value > 1 ? 1 : value);
        }
    }

    // 纯状态机（不碰窗口或真实鼠标），可以由命令行测试逐帧喂入位置。
    sealed class AutoHideModel
    {
        bool _engaged;
        bool _seenInside;
        long _outsideSince = -1;

        public bool Active { get; private set; }
        public DockMode Mode { get; private set; }
        public double HintOpacity { get; private set; }
        // 光标已经离开窗口、正在等待/执行收回。界面收到这个信号会立刻开始向上缩回。
        public bool Leaving
        {
            get { return _engaged && _seenInside && _outsideSince >= 0; }
        }

        public void Activate()
        {
            Active = true;
            _engaged = false;
            _seenInside = false;
            _outsideSince = -1;
            Mode = DockMode.Hidden;
            HintOpacity = 0;
        }

        public void Deactivate()
        {
            Active = false;
            _engaged = false;
            _seenInside = false;
            _outsideSince = -1;
            Mode = DockMode.Hidden;
            HintOpacity = 0;
        }

        // 桌面快捷方式再次启动：即使光标不在窗口里也先显示，等它进来再离开才自动收起。
        public bool ForceShow(Point cursor, Rectangle dockBounds)
        {
            if (!Active) return false;
            _engaged = true;
            _seenInside = dockBounds.Contains(cursor);
            _outsideSince = -1;
            Mode = DockMode.Shown;
            HintOpacity = 0;
            return true;
        }

        public bool RequestHide()
        {
            bool wasShown = _engaged;
            _engaged = false;
            _seenInside = false;
            _outsideSince = -1;
            Mode = DockMode.Hidden;
            HintOpacity = 0;
            return wasShown;
        }

        public void Tick(Point cursor, Rectangle dockBounds, Rectangle workArea, long now)
        {
            if (!Active) return;
            if (_engaged)
            {
                if (dockBounds.Contains(cursor))
                {
                    _seenInside = true;
                    _outsideSince = -1;
                    Mode = DockMode.Shown;
                    HintOpacity = 0;
                    return;
                }
                if (!_seenInside)
                {
                    // 强制显示后，鼠标还没进来过：不发收起倒计时。
                    Mode = DockMode.Shown;
                    HintOpacity = 0;
                    return;
                }
                if (_outsideSince < 0) _outsideSince = now;
                if (now - _outsideSince < DockPolicy.LeaveDelayMs)
                {
                    Mode = DockMode.Shown;
                    HintOpacity = 0;
                    return;
                }
                _engaged = false;
                _seenInside = false;
                _outsideSince = -1;
            }

            Mode = DockMode.Hidden;
            HintOpacity = 0;
            if (DockPolicy.InHotZone(cursor, workArea))
            {
                _engaged = true;
                _seenInside = true;
                _outsideSince = -1;
                Mode = DockMode.Shown;
                return;
            }

            double opacity = DockPolicy.HintOpacity(cursor, workArea);
            if (opacity > 0)
            {
                Mode = DockMode.Hint;
                HintOpacity = opacity;
            }
        }
    }
}
