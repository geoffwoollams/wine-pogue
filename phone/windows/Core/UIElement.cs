// The visual tree: elements with a parent and children, measured and arranged (Silverlight's layout), drawn by the
// renderer and hit by the pointer.
using System;
using System.Collections.Generic;
using System.Windows.Media;
using WinePogue.Phone;

namespace System.Windows
{
    public sealed partial class RoutedEvent
    {
        internal readonly string Name;
        internal RoutedEvent(string name) { Name = name; }
        public override string ToString() => Name;
    }

    public partial class RoutedEventArgs : EventArgs
    {
        object source;
        public RoutedEventArgs() { }
        public object OriginalSource { get => source; internal set => source = value; }
    }

    public abstract partial class UIElement : DependencyObject
    {
        public static readonly RoutedEvent KeyDownEvent = new RoutedEvent("KeyDown");
        public static readonly RoutedEvent KeyUpEvent = new RoutedEvent("KeyUp");
        public static readonly RoutedEvent MouseLeftButtonDownEvent = new RoutedEvent("MouseLeftButtonDown");
        public static readonly RoutedEvent MouseLeftButtonUpEvent = new RoutedEvent("MouseLeftButtonUp");
        public static readonly RoutedEvent MouseWheelEvent = new RoutedEvent("MouseWheel");
        public static readonly RoutedEvent TextInputEvent = new RoutedEvent("TextInput");
        public static readonly RoutedEvent TextInputStartEvent = new RoutedEvent("TextInputStart");
        public static readonly RoutedEvent TextInputUpdateEvent = new RoutedEvent("TextInputUpdate");
        public static readonly RoutedEvent ManipulationStartedEvent = new RoutedEvent("ManipulationStarted");
        public static readonly RoutedEvent ManipulationDeltaEvent = new RoutedEvent("ManipulationDelta");
        public static readonly RoutedEvent ManipulationCompletedEvent = new RoutedEvent("ManipulationCompleted");
        public static readonly RoutedEvent TapEvent = new RoutedEvent("Tap");
        public static readonly RoutedEvent DoubleTapEvent = new RoutedEvent("DoubleTap");
        public static readonly RoutedEvent HoldEvent = new RoutedEvent("Hold");

        internal UIElement VisualParent;
        internal Size desired, renderSize;
        internal Point VisualOffset;            // where the parent put it
        internal bool IsLoaded, measureValid, arrangeValid;
        Size lastAvailable; Rect lastFinal;

        internal UIElement() { }

        public Size DesiredSize => Visibility == Visibility.Collapsed ? new Size(0, 0) : desired;
        public Size RenderSize => renderSize;

        internal override DependencyObject InheritanceParent => VisualParent ?? LogicalOwner;
        /* the element a popup's child or a template's root belongs to */
        internal DependencyObject LogicalOwner;

        internal void SetVisualParent(UIElement p)
        {
            if (VisualParent == p) return;
            VisualParent = p;
            if (p == null) Layout.Disconnected(this);
            InvalidateMeasure();
        }
        /* the children it draws, in drawing order */
        internal virtual IEnumerable<UIElement> VisualChildren => Array.Empty<UIElement>();

        internal override void OnPropertyChanged(DependencyProperty dp, object oldValue, object newValue)
        {
            if (dp.AffectsMeasure) InvalidateMeasure();
            if (dp == VisibilityProperty) { InvalidateMeasure(); VisualParent?.InvalidateMeasure(); }
            Layout.Redraw();
        }

        public void InvalidateMeasure() { measureValid = false; arrangeValid = false; for (var p = VisualParent; p != null && p.measureValid; p = p.VisualParent) { p.measureValid = false; p.arrangeValid = false; } Layout.Dirty(); }
        public void InvalidateArrange() { arrangeValid = false; for (var p = VisualParent; p != null && p.arrangeValid; p = p.VisualParent) p.arrangeValid = false; Layout.Dirty(); }
        public void UpdateLayout() => Layout.Update();

        public void Measure(Size availableSize)
        {
            if (Visibility == Visibility.Collapsed) { desired = new Size(0, 0); measureValid = true; lastAvailable = availableSize; return; }
            if (measureValid && lastAvailable == availableSize) return;
            lastAvailable = availableSize;
            var d = MeasureCore(availableSize);
            desired = new Size(Clean(d.Width), Clean(d.Height));
            measureValid = true;
        }
        static double Clean(double v) => double.IsNaN(v) || double.IsInfinity(v) || v < 0 ? 0 : v;

        public void Arrange(Rect finalRect)
        {
            if (!measureValid) Measure(new Size(finalRect.Width, finalRect.Height));
            if (arrangeValid && lastFinal == finalRect) return;
            lastFinal = finalRect;
            if (Visibility == Visibility.Collapsed) { renderSize = new Size(0, 0); arrangeValid = true; return; }
            ArrangeCore(finalRect);
            arrangeValid = true;
        }

        internal virtual Size MeasureCore(Size available) => new Size(0, 0);
        internal virtual void ArrangeCore(Rect final)
        {
            VisualOffset = new Point(final.X, final.Y);
            renderSize = new Size(final.Width, final.Height);
        }

        /* drawing its own content (its children are drawn after it) */
        internal virtual void Render(DrawingContext dc) { }

        /* its place: from its own space to its parent's */
        internal Matrix LocalMatrix()
        {
            var m = Matrix.Translation(VisualOffset.X, VisualOffset.Y);
            var t = RenderTransform;
            if (t != null)
            {
                var o = RenderTransformOrigin;
                double ox = o.X * renderSize.Width, oy = o.Y * renderSize.Height;
                m = Matrix.Translation(-ox, -oy).Then(t.Mat).Then(Matrix.Translation(ox, oy)).Then(m);
            }
            return m;
        }
        /* from its own space to the screen's (the root's) */
        internal Matrix ToRoot()
        {
            var m = Matrix.Identity;
            for (UIElement e = this; e != null; )
            {
                m = m.Then(e.LocalMatrix());
                if (e.VisualParent != null) { e = e.VisualParent; continue; }
                if (e.LogicalOwner is Controls.Primitives.Popup p) m = m.Then(p.PlacementMatrix());
                break;
            }
            return m;
        }

        public GeneralTransform TransformToVisual(UIElement visual)
        {
            var m = ToRoot();
            if (visual != null && visual.ToRoot().TryInvert(out var inv)) m = m.Then(inv);
            return new MatrixTransform { Matrix = m };
        }

        /* the element under point p (in its parent's space), or null */
        internal virtual UIElement HitTest(Point p, Matrix parentToScreen, Point screen)
        {
            if (Visibility != Visibility.Visible || Opacity <= 0) return null;
            var m = LocalMatrix().Then(parentToScreen);
            foreach (var c in Reverse(VisualChildren))
            {
                var hit = c.HitTest(p, m, screen);
                if (hit != null) return hit;
            }
            if (!IsHitTestVisible || !HitsSelf()) return null;
            if (!m.TryInvert(out var inv)) return null;
            var local = inv.Transform(screen);
            return local.X >= 0 && local.Y >= 0 && local.X < renderSize.Width && local.Y < renderSize.Height ? this : null;
        }
        static IEnumerable<UIElement> Reverse(IEnumerable<UIElement> list) { var l = new List<UIElement>(list); l.Reverse(); return l; }
        /* whether it can be hit where it has no hit child: where it draws something (a background, text, a picture) */
        internal virtual bool HitsSelf() => false;

        public bool CaptureMouse() { PointerInput.Captured = this; return true; }
        public void ReleaseMouseCapture() { if (PointerInput.Captured == this) PointerInput.Captured = null; }

        public void AddHandler(RoutedEvent routedEvent, Delegate handler, bool handledEventsToo)
        {
            if (routedEvent == null || handler == null) throw new ArgumentNullException();
            Events.Add(this, routedEvent.Name, handler);
            if (handledEventsToo) Events.Add(this, routedEvent.Name + "/handled", handler);
        }
        public void RemoveHandler(RoutedEvent routedEvent, Delegate handler)
        {
            if (routedEvent == null || handler == null) return;
            Events.Remove(this, routedEvent.Name, handler);
            Events.Remove(this, routedEvent.Name + "/handled", handler);
        }

        protected virtual System.Windows.Automation.Peers.AutomationPeer OnCreateAutomationPeer() => null;
    }

    public abstract partial class FrameworkElement : UIElement
    {
        ResourceDictionary resources;
        internal NameScope Names;              // set on the root of a XAML document
        internal FrameworkElement TemplatedParent;
        Size lastSize;

        protected FrameworkElement() { }

        public ResourceDictionary Resources { get => resources ??= new ResourceDictionary(); set => resources = value; }
        internal ResourceDictionary ResourcesIfAny => resources;
        public DependencyObject Parent => (DependencyObject)VisualParent ?? LogicalOwner;
        public TriggerCollection Triggers => triggers ??= new TriggerCollection();
        TriggerCollection triggers;

        public object FindName(string name)
        {
            if (string.IsNullOrEmpty(name)) return null;
            // the name scope of the XAML document this element came from, then those above it
            for (DependencyObject e = this; e != null; e = (e as UIElement)?.InheritanceParent)
            {
                if (e is FrameworkElement fe && fe.Names != null && fe.Names.TryGet(name, out var found)) return found;
            }
            return Find(this, name);
        }
        static object Find(UIElement e, string name)
        {
            if (e is FrameworkElement fe && fe.Name == name) return e;
            foreach (var c in e.VisualChildren) { var r = Find(c, name); if (r != null) return r; }
            return null;
        }

        protected virtual Size MeasureOverride(Size availableSize)
        {
            var size = new Size(0, 0);
            foreach (var c in VisualChildren)
            {
                c.Measure(availableSize);
                size = new Size(Math.Max(size.Width, c.DesiredSize.Width), Math.Max(size.Height, c.DesiredSize.Height));
            }
            return size;
        }
        protected virtual Size ArrangeOverride(Size finalSize)
        {
            foreach (var c in VisualChildren) c.Arrange(new Rect(0, 0, finalSize.Width, finalSize.Height));
            return finalSize;
        }
        public virtual void OnApplyTemplate() { }
        internal virtual void ApplyTemplateIfAny() { }

        (double min, double max) Range(double min, double max, double set)
        {
            if (!double.IsNaN(set)) { max = Math.Max(Math.Min(set, max), min); min = max; }
            return (min, Math.Max(min, max));
        }

        internal override Size MeasureCore(Size available)
        {
            ApplyTemplateIfAny();
            var m = Margin;
            double mw = m.Left + m.Right, mh = m.Top + m.Bottom;
            var (minW, maxW) = Range(MinWidth, MaxWidth, Width);
            var (minH, maxH) = Range(MinHeight, MaxHeight, Height);
            double aw = Math.Max(0, available.Width - mw), ah = Math.Max(0, available.Height - mh);
            aw = Math.Max(minW, Math.Min(aw, maxW));
            ah = Math.Max(minH, Math.Min(ah, maxH));
            var s = MeasureOverride(new Size(aw, ah));
            double w = Math.Max(minW, Math.Min(s.Width, maxW)), h = Math.Max(minH, Math.Min(s.Height, maxH));
            double rw = w + mw, rh = h + mh;
            if (!double.IsInfinity(available.Width)) rw = Math.Min(rw, Math.Max(0, available.Width));
            if (!double.IsInfinity(available.Height)) rh = Math.Min(rh, Math.Max(0, available.Height));
            return new Size(rw, rh);
        }

        internal override void ArrangeCore(Rect final)
        {
            var m = Margin;
            double aw = Math.Max(0, final.Width - m.Left - m.Right), ah = Math.Max(0, final.Height - m.Top - m.Bottom);
            var (minW, maxW) = Range(MinWidth, MaxWidth, Width);
            var (minH, maxH) = Range(MinHeight, MaxHeight, Height);
            var ds = desired;
            double dw = Math.Max(0, ds.Width - m.Left - m.Right), dh = Math.Max(0, ds.Height - m.Top - m.Bottom);
            var ha = HorizontalAlignment; var va = VerticalAlignment;
            double w = ha == HorizontalAlignment.Stretch && double.IsNaN(Width) ? aw : Math.Min(dw, aw);
            double h = va == VerticalAlignment.Stretch && double.IsNaN(Height) ? ah : Math.Min(dh, ah);
            w = Math.Max(minW, Math.Min(w, maxW));
            h = Math.Max(minH, Math.Min(h, maxH));
            var size = ArrangeOverride(new Size(w, h));
            w = Math.Max(minW, Math.Min(size.Width, maxW));
            h = Math.Max(minH, Math.Min(size.Height, maxH));
            double x = final.X + m.Left, y = final.Y + m.Top;
            if (ha == HorizontalAlignment.Center || ha == HorizontalAlignment.Stretch) x += (aw - w) / 2;
            else if (ha == HorizontalAlignment.Right) x += aw - w;
            if (va == VerticalAlignment.Center || va == VerticalAlignment.Stretch) y += (ah - h) / 2;
            else if (va == VerticalAlignment.Bottom) y += ah - h;
            if (UseLayoutRounding) { x = Math.Round(x); y = Math.Round(y); }
            VisualOffset = new Point(x, y);
            renderSize = new Size(w, h);
            SetQuiet(ActualWidthProperty, w);
            SetQuiet(ActualHeightProperty, h);
            if (lastSize != renderSize)
            {
                var old = lastSize;
                lastSize = renderSize;
                Layout.SizeChanged(this, old, renderSize);
            }
        }

        /* a style's setters (the element's own, else an implicit style for its type) */
        internal override bool TryGetStyleValue(DependencyProperty dp, out object v)
        {
            if (dp == StyleProperty) { v = null; return false; }
            for (var s = (ReadLocalValue(StyleProperty) as Style) ?? ImplicitStyle; s != null; s = s.BasedOn)
                if (s.TryGet(dp, out v)) return true;
            v = null;
            return false;
        }
        internal Style ImplicitStyle;

        public Data.BindingExpressionBase SetBinding(DependencyProperty dp, Data.Binding binding) => base.SetBinding(dp, binding);
        public Data.BindingExpression GetBindingExpression(DependencyProperty dp) => GetBinding(dp);

        /* a resource by key: this element's, then its parents', then the application's, then the phone's theme */
        internal object FindResource(object key)
        {
            for (DependencyObject e = this; e != null; e = (e as UIElement)?.InheritanceParent)
                if (e is FrameworkElement fe && fe.resources != null && fe.resources.TryFind(key, out var v)) return v;
            return Application.FindAppResource(key);
        }
    }

    public partial class TriggerCollection : PresentationFrameworkCollection<TriggerBase> { internal TriggerCollection() { } }

    /* the names given in one XAML document (x:Name), found by FindName */
    internal sealed class NameScope
    {
        readonly Dictionary<string, object> names = new Dictionary<string, object>();
        public void Register(string name, object o) => names[name] = o;
        public bool TryGet(string name, out object o) => names.TryGetValue(name, out o);
    }
}

namespace WinePogue.Phone
{
    /* the layout pass of the whole tree, run before each frame is drawn, and Loaded / SizeChanged */
    public static class Layout
    {
        static bool dirty = true, redraw = true;
        static readonly List<(System.Windows.FrameworkElement e, System.Windows.Size old, System.Windows.Size now)> resized = new();
        public static System.Windows.Size Screen = new System.Windows.Size(480, 800);
        public static bool NeedsDrawing => redraw || dirty;

        internal static void Dirty() { dirty = true; redraw = true; }
        public static void Redraw() { redraw = true; }
        internal static void Drawn() { redraw = false; }
        internal static void SizeChanged(System.Windows.FrameworkElement e, System.Windows.Size old, System.Windows.Size now) => resized.Add((e, old, now));
        internal static void Disconnected(System.Windows.UIElement e)
        {
            if (!e.IsLoaded) return;
            e.IsLoaded = false;
            Events.Raise(e, "Unloaded", e, new System.Windows.RoutedEventArgs { OriginalSource = e });
            foreach (var c in e.VisualChildren) Disconnected(c);
        }

        /* measures and arranges what changed, then raises SizeChanged, Loaded and LayoutUpdated */
        public static void Update()
        {
            var roots = Roots();
            for (int pass = 0; pass < 4 && dirty; pass++)
            {
                dirty = false;
                foreach (var (root, rect) in roots)
                {
                    root.Measure(new System.Windows.Size(rect.Width, rect.Height));
                    root.Arrange(rect);
                }
                if (resized.Count > 0)
                {
                    var list = resized.ToArray();
                    resized.Clear();
                    foreach (var (e, old, now) in list)
                        Events.Raise(e, "SizeChanged", e, new System.Windows.SizeChangedEventArgs(old, now) { OriginalSource = e });
                }
                foreach (var (root, _) in roots) Load(root);
            }
        }
        static List<(System.Windows.UIElement, System.Windows.Rect)> Roots()
        {
            var l = new List<(System.Windows.UIElement, System.Windows.Rect)>();
            var r = System.Windows.Application.Current?.RootVisual;
            if (r != null) l.Add((r, new System.Windows.Rect(0, 0, Screen.Width, Screen.Height)));
            foreach (var p in System.Windows.Controls.Primitives.Popup.Open)
                if (p.Child != null) l.Add((p.Child, new System.Windows.Rect(0, 0, Screen.Width, Screen.Height)));
            return l;
        }
        // parents first, as Silverlight does
        static void Load(System.Windows.UIElement e)
        {
            if (!e.IsLoaded)
            {
                e.IsLoaded = true;
                if (e is System.Windows.FrameworkElement fe)
                {
                    try { Events.Raise(fe, "Loaded", fe, new System.Windows.RoutedEventArgs { OriginalSource = fe }); }
                    catch (Exception x) { if (!System.Windows.Application.ReportUnhandled(x)) throw; }
                }
            }
            foreach (var c in new List<System.Windows.UIElement>(e.VisualChildren)) Load(c);
        }
    }
}
