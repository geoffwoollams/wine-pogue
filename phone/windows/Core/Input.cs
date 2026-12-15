// Input for Silverlight pages: the pointer (mouse or touch) hits an element and raises the mouse events, the
// phone's gestures (Tap, DoubleTap, Hold), manipulations and Touch.FrameReported; keys go to the focused control.
using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;

namespace System.Windows.Input
{
    public partial class MouseEventArgs : RoutedEventArgs
    {
        internal Point Screen;
        internal MouseEventArgs() { }
        internal MouseEventArgs(Point screen) { Screen = screen; }
        public StylusDevice StylusDevice => null;
        public Point GetPosition(UIElement relativeTo) => WinePogue.Phone.Input.Relative(Screen, relativeTo);
    }
    public sealed partial class MouseButtonEventArgs : MouseEventArgs
    {
        internal MouseButtonEventArgs(Point screen) : base(screen) { }
        public bool Handled { get; set; }
    }
    public sealed partial class MouseWheelEventArgs : MouseEventArgs
    {
        readonly int delta;
        internal MouseWheelEventArgs(Point screen, int delta) : base(screen) { this.delta = delta; }
        public int Delta => delta;
        public bool Handled { get; set; }
    }
    public sealed partial class GestureEventArgs : RoutedEventArgs
    {
        internal Point Screen;
        public GestureEventArgs() { }
        public bool Handled { get; set; }
        public Point GetPosition(UIElement relativeTo) => WinePogue.Phone.Input.Relative(Screen, relativeTo);
    }
    public sealed partial class KeyEventArgs : RoutedEventArgs
    {
        readonly Key key; readonly int code;
        internal KeyEventArgs(Key key, int code) { this.key = key; this.code = code; }
        public Key Key => key;
        public int PlatformKeyCode => code;
        public bool Handled { get; set; }
    }
    public sealed partial class TextComposition
    {
        readonly string text;
        internal TextComposition(string text) { this.text = text; }
        public string CompositionText => text;
    }
    public sealed partial class TextCompositionEventArgs : RoutedEventArgs
    {
        readonly string text;
        internal TextCompositionEventArgs(string text) { this.text = text; }
        public TextComposition TextComposition => new TextComposition(text);
        public string Text => text;
        public bool Handled { get; set; }
    }

    public sealed partial class ManipulationDelta : DependencyObject
    {
        readonly Point translation, scale;
        internal ManipulationDelta(Point t, Point s) { translation = t; scale = s; }
        public Point Translation => translation;
        public Point Scale => scale;
    }
    public sealed partial class ManipulationVelocities : DependencyObject
    {
        readonly Point linear;
        internal ManipulationVelocities(Point v) { linear = v; }
        public Point LinearVelocity => linear;
        public Point ExpansionVelocity => new Point(0, 0);
    }
    public sealed partial class ManipulationStartedEventArgs : RoutedEventArgs
    {
        Point origin; UIElement container;
        public ManipulationStartedEventArgs() { }
        internal ManipulationStartedEventArgs(UIElement c, Point o) { container = c; origin = o; }
        public Point ManipulationOrigin => origin;
        public UIElement ManipulationContainer { get => container; set => container = value; }
        public bool Handled { get; set; }
        internal bool Completed;
        public void Complete() => Completed = true;
    }
    public sealed partial class ManipulationDeltaEventArgs : RoutedEventArgs
    {
        Point origin; UIElement container; ManipulationDelta delta, total; ManipulationVelocities v;
        public ManipulationDeltaEventArgs() { }
        internal ManipulationDeltaEventArgs(UIElement c, Point o, ManipulationDelta d, ManipulationDelta t, ManipulationVelocities v)
        { container = c; origin = o; delta = d; total = t; this.v = v; }
        public PinchManipulation PinchManipulation => null;
        public Point ManipulationOrigin => origin;
        public ManipulationDelta DeltaManipulation => delta;
        public ManipulationDelta CumulativeManipulation => total;
        public bool IsInertial => false;
        public ManipulationVelocities Velocities => v;
        public bool Handled { get; set; }
        public UIElement ManipulationContainer => container;
        internal bool Completed;
        public void Complete() => Completed = true;
    }
    public sealed partial class ManipulationCompletedEventArgs : RoutedEventArgs
    {
        Point origin; UIElement container; ManipulationDelta total; ManipulationVelocities v;
        public ManipulationCompletedEventArgs() { }
        internal ManipulationCompletedEventArgs(UIElement c, Point o, ManipulationDelta t, ManipulationVelocities v) { container = c; origin = o; total = t; this.v = v; }
        public Point ManipulationOrigin => origin;
        public bool IsInertial => false;
        public ManipulationDelta TotalManipulation => total;
        public ManipulationVelocities FinalVelocities => v;
        public bool Handled { get; set; }
        public UIElement ManipulationContainer => container;
    }

    public static partial class Touch
    {
        public static event TouchFrameEventHandler FrameReported;
        internal static void Report(TouchFrameEventArgs e) => FrameReported?.Invoke(null, e);
    }
    public sealed partial class TouchFrameEventArgs : EventArgs
    {
        readonly int time;
        readonly List<(int id, Point screen, TouchAction action, UIElement over)> points;
        internal TouchFrameEventArgs(int time, List<(int, Point, TouchAction, UIElement)> points) { this.time = time; this.points = points; }
        public int Timestamp => time;
        public void SuspendMousePromotionUntilTouchUp() { }
        public TouchPointCollection GetTouchPoints(UIElement relativeTo)
        {
            var c = new TouchPointCollection();
            foreach (var p in points) c.Add(new TouchPoint(new TouchDevice(p.id, p.over), WinePogue.Phone.Input.Relative(p.screen, relativeTo), p.action));
            return c;
        }
        public TouchPoint GetPrimaryTouchPoint(UIElement relativeTo)
        {
            if (points.Count == 0) return null;
            var p = points[0];
            return new TouchPoint(new TouchDevice(p.id, p.over), WinePogue.Phone.Input.Relative(p.screen, relativeTo), p.action);
        }
    }
    public sealed partial class TouchPointCollection : PresentationFrameworkCollection<TouchPoint> { internal TouchPointCollection() { } }
    public sealed partial class TouchPoint : DependencyObject
    {
        readonly TouchDevice device; readonly Point position; readonly TouchAction action;
        public TouchPoint() { }
        internal TouchPoint(TouchDevice d, Point p, TouchAction a) { device = d; position = p; action = a; }
        public TouchDevice TouchDevice => device;
        public Point Position => position;
        public Size Size => new Size(1, 1);
        public TouchAction Action => action;
    }
    public sealed partial class TouchDevice : DependencyObject
    {
        readonly int id; readonly UIElement over;
        public TouchDevice() { }
        internal TouchDevice(int id, UIElement over) { this.id = id; this.over = over; }
        public int Id => id;
        public UIElement DirectlyOver => over;
    }
}

namespace System.Windows
{
    public sealed partial class SizeChangedEventArgs : RoutedEventArgs
    {
        readonly Size old, now;
        internal SizeChangedEventArgs(Size old, Size now) { this.old = old; this.now = now; }
        public Size PreviousSize => old;
        public Size NewSize => now;
    }
    public partial class RoutedPropertyChangedEventArgs<T> : RoutedEventArgs
    {
        readonly T oldValue, newValue;
        public RoutedPropertyChangedEventArgs(T oldValue, T newValue) { this.oldValue = oldValue; this.newValue = newValue; }
        public T OldValue => oldValue;
        public T NewValue => newValue;
    }
}

namespace WinePogue.Phone
{
    /* routed events: from the element up to the root; a control's own handling (OnXxx) first */
    public static class Input
    {
        internal static Point Relative(Point screen, UIElement to)
        {
            if (to == null) return screen;
            return to.ToRoot().TryInvert(out var inv) ? inv.Transform(screen) : screen;
        }
        static bool Handled(RoutedEventArgs a) => a switch
        {
            MouseButtonEventArgs m => m.Handled, MouseWheelEventArgs w => w.Handled, KeyEventArgs k => k.Handled, GestureEventArgs g => g.Handled,
            TextCompositionEventArgs t => t.Handled, ManipulationStartedEventArgs s => s.Handled, ManipulationDeltaEventArgs d => d.Handled,
            ManipulationCompletedEventArgs c => c.Handled, _ => false,
        };

        internal static void Raise(UIElement target, string name, RoutedEventArgs args)
        {
            if (target == null) return;
            if (args.OriginalSource == null) args.OriginalSource = target;
            for (UIElement e = target; e != null; e = e.VisualParent ?? (e.LogicalOwner as UIElement))
            {
                try
                {
                    if (e is System.Windows.Controls.Control c) c.Dispatch(name, args);
                    Events.Raise(e, Handled(args) ? name + "/handled" : name, e, args);
                }
                catch (Exception x) { if (!Application.ReportUnhandled(x)) throw; }
                if (name == "GotFocus" || name == "LostFocus" || name == "MouseEnter" || name == "MouseLeave") break;
            }
        }

        public static UIElement HitTest(Point screen)
        {
            for (int i = System.Windows.Controls.Primitives.Popup.Open.Count - 1; i >= 0; i--)
            {
                var p = System.Windows.Controls.Primitives.Popup.Open[i];
                var hit = p.Child?.HitTest(screen, p.PlacementMatrix(), screen);
                if (hit != null) return hit;
            }
            return Application.Current?.RootVisual?.HitTest(screen, Matrix.Identity, screen);
        }
    }

    /* pointers: the mouse (while its left button is down) and touches, in the root's coordinates */
    public static class PointerInput
    {
        public static UIElement Captured;
        sealed class Contact
        {
            public int Id; public Point Start, Last; public long StartTime, LastTime; public UIElement Down, Container;
            public bool Moved, Held, Manipulating; public Point Velocity;
        }
        static readonly Dictionary<int, Contact> contacts = new Dictionary<int, Contact>();
        static long lastTapTime; static Point lastTap; static UIElement lastTapElement;
        static int Now => Environment.TickCount;

        static void Frame(int id, Point p, TouchAction action, UIElement over)
            => Touch.Report(new TouchFrameEventArgs(Now, new List<(int, Point, TouchAction, UIElement)> { (id, p, action, over) }));

        public static void Down(int id, double x, double y)
        {
            var p = new Point(x, y);
            var hit = Input.HitTest(p);
            var c = new Contact { Id = id, Start = p, Last = p, StartTime = Environment.TickCount64, LastTime = Environment.TickCount64, Down = hit };
            bool primary = contacts.Count == 0;
            contacts[id] = c;
            Frame(id, p, TouchAction.Down, hit);
            if (!primary || hit == null) return;
            Input.Raise(hit, "MouseLeftButtonDown", new MouseButtonEventArgs(p));
            var started = new ManipulationStartedEventArgs(hit, Input.Relative(p, hit));
            Input.Raise(hit, "ManipulationStarted", started);
            c.Container = started.ManipulationContainer ?? hit;
            c.Manipulating = !started.Completed;
        }

        public static void Move(int id, double x, double y)
        {
            var p = new Point(x, y);
            if (!contacts.TryGetValue(id, out var c)) { Hover(p); return; }
            var hit = Input.HitTest(p);
            Frame(id, p, TouchAction.Move, hit);
            if (c.Down == null || !IsPrimary(id)) return;
            long now = Environment.TickCount64;
            var delta = new Point(p.X - c.Last.X, p.Y - c.Last.Y);
            double dt = Math.Max(1, now - c.LastTime) / 1000.0;
            c.Velocity = new Point(delta.X / dt, delta.Y / dt);
            if (Math.Abs(p.X - c.Start.X) > 12 || Math.Abs(p.Y - c.Start.Y) > 12) c.Moved = true;
            Input.Raise(Captured ?? hit ?? c.Down, "MouseMove", new MouseEventArgs(p));
            if (c.Manipulating && c.Moved && (delta.X != 0 || delta.Y != 0))
            {
                var d = new ManipulationDeltaEventArgs(c.Container, Input.Relative(p, c.Container), new ManipulationDelta(delta, new Point(1, 1)),
                    new ManipulationDelta(new Point(p.X - c.Start.X, p.Y - c.Start.Y), new Point(1, 1)), new ManipulationVelocities(c.Velocity));
                Input.Raise(c.Container, "ManipulationDelta", d);
                if (d.Completed) c.Manipulating = false;
            }
            c.Last = p; c.LastTime = now;
        }

        public static void Hover(double x, double y) => Hover(new Point(x, y));
        static void Hover(Point p)
        {
            var hit = Input.HitTest(p);
            if (hit != null || Captured != null) Input.Raise(Captured ?? hit, "MouseMove", new MouseEventArgs(p));
        }

        public static void Up(int id, double x, double y)
        {
            var p = new Point(x, y);
            if (!contacts.TryGetValue(id, out var c)) return;
            bool primary = IsPrimary(id);
            contacts.Remove(id);
            var hit = Input.HitTest(p);
            Frame(id, p, TouchAction.Up, hit);
            if (!primary || c.Down == null) return;
            var target = Captured ?? hit ?? c.Down;
            Input.Raise(target, "MouseLeftButtonUp", new MouseButtonEventArgs(p));
            if (Captured != null)
            {
                var lost = Captured;
                Captured = null;
                Input.Raise(lost, "LostMouseCapture", new MouseEventArgs(p));
            }
            if (c.Manipulating)
                Input.Raise(c.Container, "ManipulationCompleted", new ManipulationCompletedEventArgs(c.Container, Input.Relative(p, c.Container),
                    new ManipulationDelta(new Point(p.X - c.Start.X, p.Y - c.Start.Y), new Point(1, 1)), new ManipulationVelocities(c.Moved ? c.Velocity : new Point(0, 0))));
            long now = Environment.TickCount64;
            if (!c.Moved && !c.Held && hit != null && Within(hit, c.Down))
            {
                var tap = new GestureEventArgs { Screen = p };
                Input.Raise(c.Down, "Tap", tap);
                if (now - lastTapTime < 400 && Math.Abs(p.X - lastTap.X) < 30 && Math.Abs(p.Y - lastTap.Y) < 30 && lastTapElement == c.Down)
                {
                    Input.Raise(c.Down, "DoubleTap", new GestureEventArgs { Screen = p });
                    lastTapTime = 0;
                }
                else { lastTapTime = now; lastTap = p; lastTapElement = c.Down; }
            }
        }

        static bool IsPrimary(int id)
        {
            foreach (var k in contacts.Keys) return k == id || contacts.Count == 1;
            return true;
        }
        static bool Within(UIElement hit, UIElement down)
        {
            for (var e = hit; e != null; e = e.VisualParent) if (e == down) return true;
            for (var e = down; e != null; e = e.VisualParent) if (e == hit) return true;
            return false;
        }

        /* held still for a second: Hold (checked each frame) */
        public static void Tick()
        {
            long now = Environment.TickCount64;
            foreach (var c in contacts.Values)
                if (!c.Moved && !c.Held && c.Down != null && now - c.StartTime > 1000)
                {
                    c.Held = true;
                    Input.Raise(c.Down, "Hold", new GestureEventArgs { Screen = c.Start });
                }
        }

        public static void Wheel(double x, double y, int delta)
        {
            var p = new Point(x, y);
            var hit = Input.HitTest(p);
            if (hit != null) Input.Raise(hit, "MouseWheel", new MouseWheelEventArgs(p, delta));
        }

        /* a key (Windows virtual-key code) for the focused control, else the page */
        public static void KeyChanged(int vk, bool down)
        {
            var key = Map(vk);
            UIElement target = Focused.Element;
            if (target == null || !target.IsLoaded) target = KeyTarget?.Invoke() ?? Application.Current?.RootVisual;
            if (target == null) return;
            Input.Raise(target, down ? "KeyDown" : "KeyUp", new KeyEventArgs(key, vk));
        }
        /* the page the keys go to without a focused control */
        public static Func<UIElement> KeyTarget;

        public static void Character(char ch)
        {
            if (Focused.Element == null) return;
            Input.Raise(Focused.Element, "TextInput", new TextCompositionEventArgs(ch.ToString()));
        }

        static System.Windows.Input.Key Map(int vk)
        {
            if (vk >= 'A' && vk <= 'Z') return (System.Windows.Input.Key)((int)System.Windows.Input.Key.A + vk - 'A');
            if (vk >= '0' && vk <= '9') return (System.Windows.Input.Key)((int)System.Windows.Input.Key.D0 + vk - '0');
            if (vk >= 0x60 && vk <= 0x69) return (System.Windows.Input.Key)((int)System.Windows.Input.Key.NumPad0 + vk - 0x60);
            if (vk >= 0x70 && vk <= 0x7B) return (System.Windows.Input.Key)((int)System.Windows.Input.Key.F1 + vk - 0x70);
            return vk switch
            {
                0x08 => System.Windows.Input.Key.Back, 0x09 => System.Windows.Input.Key.Tab, 0x0D => System.Windows.Input.Key.Enter,
                0x10 => System.Windows.Input.Key.Shift, 0x11 => System.Windows.Input.Key.Ctrl, 0x12 => System.Windows.Input.Key.Alt,
                0x14 => System.Windows.Input.Key.CapsLock, 0x1B => System.Windows.Input.Key.Escape, 0x20 => System.Windows.Input.Key.Space,
                0x21 => System.Windows.Input.Key.PageUp, 0x22 => System.Windows.Input.Key.PageDown, 0x23 => System.Windows.Input.Key.End,
                0x24 => System.Windows.Input.Key.Home, 0x25 => System.Windows.Input.Key.Left, 0x26 => System.Windows.Input.Key.Up,
                0x27 => System.Windows.Input.Key.Right, 0x28 => System.Windows.Input.Key.Down, 0x2D => System.Windows.Input.Key.Insert,
                0x2E => System.Windows.Input.Key.Delete, 0x6A => System.Windows.Input.Key.Multiply, 0x6B => System.Windows.Input.Key.Add,
                0x6D => System.Windows.Input.Key.Subtract, 0x6E => System.Windows.Input.Key.Decimal, 0x6F => System.Windows.Input.Key.Divide,
                _ => System.Windows.Input.Key.Unknown,
            };
        }
    }
}
