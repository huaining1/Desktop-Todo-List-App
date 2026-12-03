using System;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Threading;

namespace StickyTodo
{
    public enum DockEdge
    {
        None = 0,
        Left = 1,
        Right = 2,
        Top = 3
    }

    public class EdgeDockController
    {
        public const double DefaultSnapThreshold = 16.0;
        public const double DefaultPeekSize = 8.0;

        private readonly Window _window;
        private readonly DispatcherTimer _pollTimer;
        private readonly DispatcherTimer _animTimer;

        private bool _isDragging;
        private bool _isModalOpen;
        private bool _isAnimating;
        private DateTime? _outsideSinceUtc;
        private DateTime _lastTypingUtc = DateTime.MinValue;

        private double _animStartLeft;
        private double _animStartTop;
        private double _animTargetLeft;
        private double _animTargetTop;
        private DateTime _animStartUtc;
        private const double AnimDurationMs = 170.0;

        public DockEdge CurrentEdge { get; private set; }
        public bool IsHidden { get; private set; }
        public bool IsAnimating { get { return _isAnimating; } }
        public double ExpandedLeft { get; private set; }
        public double ExpandedTop { get; private set; }

        public event Action DockStateChanged;

        [StructLayout(LayoutKind.Sequential)]
        private struct POINT
        {
            public int X;
            public int Y;
        }

        [DllImport("user32.dll")]
        private static extern bool GetCursorPos(out POINT lpPoint);

        public EdgeDockController(Window window)
        {
            _window = window;
            ExpandedLeft = window.Left;
            ExpandedTop = window.Top;

            _pollTimer = new DispatcherTimer
            {
                Interval = TimeSpan.FromMilliseconds(45)
            };
            _pollTimer.Tick += OnPollTick;

            _animTimer = new DispatcherTimer
            {
                Interval = TimeSpan.FromMilliseconds(15)
            };
            _animTimer.Tick += OnAnimTick;
        }

        public void InitializeFromSaved(DockEdge savedEdge)
        {
            if (savedEdge == DockEdge.None)
            {
                CurrentEdge = DockEdge.None;
                IsHidden = false;
                return;
            }

            Rect screenBounds = GetCurrentScreenBoundsInDips();
            Rect workingArea = GetCurrentWorkingAreaInDips();
            Rect winRect = new Rect(_window.Left, _window.Top, _window.Width, _window.Height);
            Point expanded = GetExpandedPosition(savedEdge, winRect, screenBounds, workingArea);

            CurrentEdge = savedEdge;
            ExpandedLeft = expanded.X;
            ExpandedTop = expanded.Y;
            _window.Left = expanded.X;
            _window.Top = expanded.Y;
            IsHidden = false;
            _outsideSinceUtc = null;
            _pollTimer.Start();
            NotifyDockStateChanged();
        }

        public void BeginDrag()
        {
            _isDragging = true;
            StopAnimation();
            _outsideSinceUtc = null;
        }

        public void EndDrag()
        {
            _isDragging = false;
            Rect screenBounds = GetCurrentScreenBoundsInDips();
            Rect workingArea = GetCurrentWorkingAreaInDips();
            Rect winRect = new Rect(_window.Left, _window.Top, _window.Width, _window.Height);

            DockEdge detected = DetectDockEdge(winRect, screenBounds, DefaultSnapThreshold);
            if (detected == DockEdge.None)
            {
                CurrentEdge = DockEdge.None;
                IsHidden = false;
                ExpandedLeft = _window.Left;
                ExpandedTop = _window.Top;
                _pollTimer.Stop();
                NotifyDockStateChanged();
                return;
            }

            CurrentEdge = detected;
            IsHidden = false;
            Point expanded = GetExpandedPosition(detected, winRect, screenBounds, workingArea);
            ExpandedLeft = expanded.X;
            ExpandedTop = expanded.Y;
            _outsideSinceUtc = null;

            StartAnimation(expanded.X, expanded.Y);
            _pollTimer.Start();
            NotifyDockStateChanged();
        }

        public void NotifyUserTyping()
        {
            _lastTypingUtc = DateTime.UtcNow;
            _outsideSinceUtc = null;
        }

        public void ClearTypingGrace()
        {
            _lastTypingUtc = DateTime.MinValue;
        }

        public void SetModalOpen(bool isOpen)
        {
            _isModalOpen = isOpen;
            if (isOpen)
            {
                _outsideSinceUtc = null;
                EnsureExpanded();
            }
        }

        public void EnsureExpanded()
        {
            if (CurrentEdge == DockEdge.None) return;
            _outsideSinceUtc = null;
            if (IsHidden)
            {
                SlideOut();
            }
        }

        public void UpdateExpandedBoundsAfterResize()
        {
            if (CurrentEdge == DockEdge.None || IsHidden || _isAnimating) return;

            Rect screenBounds = GetCurrentScreenBoundsInDips();
            Rect workingArea = GetCurrentWorkingAreaInDips();
            Rect winRect = new Rect(_window.Left, _window.Top, _window.Width, _window.Height);
            Point expanded = GetExpandedPosition(CurrentEdge, winRect, screenBounds, workingArea);
            ExpandedLeft = expanded.X;
            ExpandedTop = expanded.Y;
            _window.Left = expanded.X;
            _window.Top = expanded.Y;
        }

        public static DockEdge DetectDockEdge(Rect windowRect, Rect screenBounds, double snapThreshold)
        {
            double distLeft = windowRect.Left - screenBounds.Left;
            double distRight = screenBounds.Right - windowRect.Right;
            double distTop = windowRect.Top - screenBounds.Top;

            bool nearLeft = distLeft <= snapThreshold;
            bool nearRight = distRight <= snapThreshold;
            bool nearTop = distTop <= snapThreshold;

            if (!nearLeft && !nearRight && !nearTop)
            {
                return DockEdge.None;
            }

            // Pick the edge the window is closest to / pushed deepest into.
            DockEdge best = DockEdge.None;
            double minDist = double.MaxValue;

            if (nearTop && distTop < minDist)
            {
                minDist = distTop;
                best = DockEdge.Top;
            }
            if (nearLeft && distLeft < minDist)
            {
                minDist = distLeft;
                best = DockEdge.Left;
            }
            if (nearRight && distRight < minDist)
            {
                best = DockEdge.Right;
            }

            return best;
        }

        public static Point GetExpandedPosition(DockEdge edge, Rect windowRect, Rect screenBounds, Rect workingArea)
        {
            double left = windowRect.Left;
            double top = windowRect.Top;

            double minTop = workingArea.Top;
            double maxTop = Math.Max(minTop, workingArea.Bottom - windowRect.Height);
            double minLeft = workingArea.Left;
            double maxLeft = Math.Max(minLeft, workingArea.Right - windowRect.Width);

            switch (edge)
            {
                case DockEdge.Left:
                    left = screenBounds.Left;
                    top = Clamp(top, minTop, maxTop);
                    break;
                case DockEdge.Right:
                    left = screenBounds.Right - windowRect.Width;
                    top = Clamp(top, minTop, maxTop);
                    break;
                case DockEdge.Top:
                    top = screenBounds.Top;
                    left = Clamp(left, minLeft, maxLeft);
                    break;
            }

            return new Point(left, top);
        }

        public static Point GetHiddenPosition(DockEdge edge, Rect windowRect, Rect screenBounds, double peekSize)
        {
            double left = windowRect.Left;
            double top = windowRect.Top;

            switch (edge)
            {
                case DockEdge.Left:
                    left = screenBounds.Left - windowRect.Width + peekSize;
                    break;
                case DockEdge.Right:
                    left = screenBounds.Right - peekSize;
                    break;
                case DockEdge.Top:
                    top = screenBounds.Top - windowRect.Height + peekSize;
                    break;
            }

            return new Point(left, top);
        }

        public static bool IsCursorInTriggerZone(
            DockEdge edge,
            bool isHidden,
            Point cursor,
            Rect windowRect,
            Rect screenBounds,
            double peekSize)
        {
            if (edge == DockEdge.None) return false;

            if (!isHidden)
            {
                return cursor.X >= windowRect.Left - 4 &&
                       cursor.X <= windowRect.Right + 4 &&
                       cursor.Y >= windowRect.Top - 4 &&
                       cursor.Y <= windowRect.Bottom + 4;
            }

            // When hidden at the edge, touching the screen edge (or the exposed peeking strip)
            // within the window's span slides the sticky note smoothly back out.
            switch (edge)
            {
                case DockEdge.Left:
                    return cursor.X >= screenBounds.Left - 2 &&
                           cursor.X <= screenBounds.Left + peekSize + 4 &&
                           cursor.Y >= windowRect.Top - 2 &&
                           cursor.Y <= windowRect.Bottom + 2;
                case DockEdge.Right:
                    return cursor.X <= screenBounds.Right + 2 &&
                           cursor.X >= screenBounds.Right - peekSize - 4 &&
                           cursor.Y >= windowRect.Top - 2 &&
                           cursor.Y <= windowRect.Bottom + 2;
                case DockEdge.Top:
                    return cursor.Y >= screenBounds.Top - 2 &&
                           cursor.Y <= screenBounds.Top + peekSize + 4 &&
                           cursor.X >= windowRect.Left - 2 &&
                           cursor.X <= windowRect.Right + 2;
                default:
                    return false;
            }
        }

        private void OnPollTick(object sender, EventArgs e)
        {
            if (_isDragging || _isModalOpen || !_window.IsVisible || CurrentEdge == DockEdge.None || _window.WindowState == WindowState.Minimized)
            {
                return;
            }

            Point cursor = GetCursorPosInDips();
            Rect winRect = new Rect(_window.Left, _window.Top, _window.Width, _window.Height);
            Rect screenBounds = GetCurrentScreenBoundsInDips();

            if (IsHidden)
            {
                if (IsCursorInTriggerZone(CurrentEdge, true, cursor, winRect, screenBounds, DefaultPeekSize))
                {
                    SlideOut();
                }
                return;
            }

            bool cursorInside = IsCursorInTriggerZone(CurrentEdge, false, cursor, winRect, screenBounds, DefaultPeekSize);
            bool mousePressed = Mouse.LeftButton == MouseButtonState.Pressed;
            bool recentlyTyping = (DateTime.UtcNow - _lastTypingUtc).TotalMilliseconds < 1200;

            if (cursorInside || mousePressed || recentlyTyping)
            {
                _outsideSinceUtc = null;
                return;
            }

            if (_outsideSinceUtc == null)
            {
                _outsideSinceUtc = DateTime.UtcNow;
                return;
            }

            if ((DateTime.UtcNow - _outsideSinceUtc.Value).TotalMilliseconds >= 260)
            {
                SlideIn();
            }
        }

        private void SlideIn()
        {
            if (IsHidden && !_isAnimating) return;

            Rect screenBounds = GetCurrentScreenBoundsInDips();
            Rect workingArea = GetCurrentWorkingAreaInDips();
            Rect winRect = new Rect(_window.Left, _window.Top, _window.Width, _window.Height);
            Point expanded = GetExpandedPosition(CurrentEdge, winRect, screenBounds, workingArea);
            ExpandedLeft = expanded.X;
            ExpandedTop = expanded.Y;

            // Release text box focus so the cursor isn't trapped off-screen.
            Keyboard.ClearFocus();

            Point hidden = GetHiddenPosition(CurrentEdge, new Rect(expanded.X, expanded.Y, _window.Width, _window.Height), screenBounds, DefaultPeekSize);
            IsHidden = true;
            _outsideSinceUtc = null;
            StartAnimation(hidden.X, hidden.Y);
            NotifyDockStateChanged();
        }

        private void SlideOut()
        {
            if (!IsHidden && !_isAnimating) return;

            Rect screenBounds = GetCurrentScreenBoundsInDips();
            Rect workingArea = GetCurrentWorkingAreaInDips();
            Rect winRect = new Rect(_window.Left, _window.Top, _window.Width, _window.Height);
            Point expanded = GetExpandedPosition(CurrentEdge, winRect, screenBounds, workingArea);
            ExpandedLeft = expanded.X;
            ExpandedTop = expanded.Y;

            IsHidden = false;
            _outsideSinceUtc = null;
            StartAnimation(expanded.X, expanded.Y);
            NotifyDockStateChanged();
        }

        private void StartAnimation(double targetLeft, double targetTop)
        {
            _animStartLeft = _window.Left;
            _animStartTop = _window.Top;
            _animTargetLeft = targetLeft;
            _animTargetTop = targetTop;
            _animStartUtc = DateTime.UtcNow;
            _isAnimating = true;
            _animTimer.Start();
        }

        private void StopAnimation()
        {
            _animTimer.Stop();
            _isAnimating = false;
        }

        private void OnAnimTick(object sender, EventArgs e)
        {
            double elapsed = (DateTime.UtcNow - _animStartUtc).TotalMilliseconds;
            double progress = Math.Min(1.0, elapsed / AnimDurationMs);
            // Cubic ease-out
            double eased = 1.0 - Math.Pow(1.0 - progress, 3.0);

            _window.Left = _animStartLeft + (_animTargetLeft - _animStartLeft) * eased;
            _window.Top = _animStartTop + (_animTargetTop - _animStartTop) * eased;

            if (progress >= 1.0)
            {
                _window.Left = _animTargetLeft;
                _window.Top = _animTargetTop;
                StopAnimation();
            }
        }

        private void NotifyDockStateChanged()
        {
            var handler = DockStateChanged;
            if (handler != null)
            {
                handler();
            }
        }

        private Point GetDpiScale()
        {
            var source = PresentationSource.FromVisual(_window);
            if (source != null && source.CompositionTarget != null)
            {
                return new Point(
                    source.CompositionTarget.TransformToDevice.M11,
                    source.CompositionTarget.TransformToDevice.M22);
            }
            return new Point(1.0, 1.0);
        }

        private System.Windows.Forms.Screen GetCurrentScreen()
        {
            var handle = new WindowInteropHelper(_window).Handle;
            if (handle != IntPtr.Zero)
            {
                return System.Windows.Forms.Screen.FromHandle(handle);
            }

            Point scale = GetDpiScale();
            int cx = (int)Math.Round((_window.Left + _window.Width / 2.0) * scale.X);
            int cy = (int)Math.Round((_window.Top + _window.Height / 2.0) * scale.Y);
            return System.Windows.Forms.Screen.FromPoint(new System.Drawing.Point(cx, cy));
        }

        private Rect GetCurrentScreenBoundsInDips()
        {
            Point scale = GetDpiScale();
            var b = GetCurrentScreen().Bounds;
            return new Rect(b.Left / scale.X, b.Top / scale.Y, b.Width / scale.X, b.Height / scale.Y);
        }

        private Rect GetCurrentWorkingAreaInDips()
        {
            Point scale = GetDpiScale();
            var w = GetCurrentScreen().WorkingArea;
            return new Rect(w.Left / scale.X, w.Top / scale.Y, w.Width / scale.X, w.Height / scale.Y);
        }

        private Point GetCursorPosInDips()
        {
            POINT pt;
            GetCursorPos(out pt);
            Point scale = GetDpiScale();
            return new Point(pt.X / scale.X, pt.Y / scale.Y);
        }

        private static double Clamp(double value, double min, double max)
        {
            if (value < min) return min;
            if (value > max) return max;
            return value;
        }
    }
}
